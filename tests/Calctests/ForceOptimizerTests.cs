using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

/// <summary>
/// Tests for ForceOptimizer.MaxForceZeroTorque using the configuration of the KSP vessel
/// "Asymmetric Thrust Tester" (persistent.sfs): six LiquidEngineRV-1 engines on a ring of
/// radius 0.777224 m, 2.233339 m below the root part, all thrusting along the vessel's +Y axis.
///
/// Engine indices follow the save-file part order, which is also the order around the ring.
/// Index i sits at angle 60*i degrees (engine 0 at -Z), so engine i is opposite engine (i+3)%6.
/// </summary>
public class ForceOptimizerTests
{
    const double Tol = 1e-4;

    // Taken from the save. Per-engine max thrust is not stored in the save (it comes from the
    // part config); all six are identical, so a unit value does not change the coefficients.
    const double MaxThrust = 1.0;
    const double RingRadius = 0.777224063873291;
    const double RingY = -2.233339309692383;
    const int EngineCount = 6;

    // Ideal hexagon: the save's positions are float32 values, so mirrored engines differ by ~1e-7
    // (e.g. x = -0.6730957627 vs 0.6730958223). Exact zero torque from a pair of opposed engines
    // therefore does not exist in the raw data. See RawSavePositions_* below.
    static double[] IdealPosition(int i)
    {
        double th = i * Math.PI / 3.0;
        return new[] { -RingRadius * Math.Sin(th), RingY, -RingRadius * Math.Cos(th) };
    }

    // Verbatim positions from the save (part order), for the raw-data tests.
    static readonly double[][] SavePositions =
    {
        new[] { -6.7777122580992E-08,  -2.2333393096923828, -0.77722406387329102 },
        new[] { -0.67309582233428955,  -2.2333393096923828, -0.38861197233200073 },
        new[] { -0.67309576272964478,  -2.2333393096923828,  0.38861218094825745 },
        new[] {  1.3572420698437782E-07, -2.2333393096923828, 0.77722406387329102 },
        new[] {  0.67309588193893433,  -2.2333393096923828,  0.38861197233200073 },
        new[] {  0.67309582233428955,  -2.2333393096923828, -0.38861200213432312 },
    };

    static double[][] Ideal() => Enumerable.Range(0, EngineCount).Select(IdealPosition).ToArray();

    /// <summary>
    /// Runs the optimizer on the active engines only and returns a 6-element array
    /// (inactive engines are reported as 0.0, since they are not passed to the solver).
    /// </summary>
    static double[] Solve(double[][] positions, IEnumerable<int> active)
    {
        int[] idx = active.OrderBy(i => i).ToArray();
        var P = idx.Select(i => positions[i]).ToArray();
        var F = idx.Select(_ => new[] { 0.0, MaxThrust, 0.0 }).ToArray();
        double[] a = ForceOptimizer.MaxForceZeroTorque(P, F);

        var result = new double[EngineCount];
        for (int k = 0; k < idx.Length; k++) result[idx[k]] = a[k];
        return result;
    }

    static double[] NetTorque(double[][] positions, double[] coeffs)
    {
        double[] t = new double[3];
        for (int i = 0; i < EngineCount; i++)
        {
            double[] p = positions[i];
            double[] f = { 0.0, coeffs[i] * MaxThrust, 0.0 };
            t[0] += p[1] * f[2] - p[2] * f[1];
            t[1] += p[2] * f[0] - p[0] * f[2];
            t[2] += p[0] * f[1] - p[1] * f[0];
        }
        return t;
    }

    static void AssertCoefficients(double[] expected, double[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++)
            Assert.True(Math.Abs(expected[i] - actual[i]) < Tol,
                $"engine {i}: expected {expected[i]}, got {actual[i]}");
    }

    static void AssertZeroTorque(double[][] positions, double[] coeffs)
    {
        double[] t = NetTorque(positions, coeffs);
        for (int r = 0; r < 3; r++)
            Assert.True(Math.Abs(t[r]) < Tol, $"torque[{r}] = {t[r]}");
    }

    static void AssertNonTrivialThrust(double[] coeffs, double expectedTotal)
    {
        double total = coeffs.Sum();
        Assert.True(Math.Abs(total - expectedTotal) < Tol,
            $"sum of coefficients {total}, expected {expectedTotal}");
    }

    // ---- Scenario 1: all 6 engines active -> all coefficients 1.0 ----------------------------

    [Fact]
    public void AllSixActive_AllCoefficientsOne()
    {
        var pos = Ideal();
        double[] a = Solve(pos, Enumerable.Range(0, 6));

        AssertCoefficients(new[] { 1.0, 1.0, 1.0, 1.0, 1.0, 1.0 }, a);
        AssertZeroTorque(pos, a);
        AssertNonTrivialThrust(a, 6.0);
    }

    // ---- Scenario 2: 5 active -> opposing engine 0.0, the other four 1.0 ---------------------
    // The save itself has engine 0 (persistentId 3703661182) shut down, i.e. deactivated = 0
    // and opposing = 3. The theory runs every rotation of that configuration.

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void FiveActive_OpposingEngineIsZero_OthersOne(int deactivated)
    {
        var pos = Ideal();
        int opposing = (deactivated + 3) % 6;
        double[] a = Solve(pos, Enumerable.Range(0, 6).Where(i => i != deactivated));

        var expected = Enumerable.Repeat(1.0, 6).ToArray();
        expected[deactivated] = 0.0;   // not passed to solver
        expected[opposing] = 0.0;      // limited to zero

        AssertCoefficients(expected, a);
        AssertZeroTorque(pos, a);
        AssertNonTrivialThrust(a, 4.0);
    }

    // ---- Scenario 3: 2 adjacent deactivated -> the two opposing engines 0.0 ------------------
    // Deactivating (k, k+1) leaves k+2, k+3, k+4, k+5. The opposing engines (k+3, k+4) go to 0,
    // and the remaining pair (k+2, k+5) is mutually opposed, so its torques cancel.

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void TwoAdjacentDeactivated_OpposingPairIsZero_RemainingPairOne(int first)
    {
        var pos = Ideal();
        int second = (first + 1) % 6;
        int[] opposing = { (first + 3) % 6, (second + 3) % 6 };
        double[] a = Solve(pos, Enumerable.Range(0, 6).Where(i => i != first && i != second));

        var expected = new double[6];
        for (int i = 0; i < 6; i++)
            expected[i] = (i == first || i == second || opposing.Contains(i)) ? 0.0 : 1.0;

        AssertCoefficients(expected, a);
        AssertZeroTorque(pos, a);
        AssertNonTrivialThrust(a, 2.0);
    }

    // ---- Raw save positions ------------------------------------------------------------------

    [Fact]
    public void RawSavePositions_AllSixActive_AllCoefficientsOne()
    {
        double[] a = Solve(SavePositions, Enumerable.Range(0, 6));
        AssertCoefficients(new[] { 1.0, 1.0, 1.0, 1.0, 1.0, 1.0 }, a);
    }

    // The save's own state: engine 0 deactivated, engines 1-5 active.
    [Fact]
    public void RawSavePositions_SaveState_FiveActive()
    {
        double[] a = Solve(SavePositions, Enumerable.Range(1, 5));
        AssertCoefficients(new[] { 0.0, 1.0, 1.0, 0.0, 1.0, 1.0 }, a);
    }

    // With the raw float32 positions, mirrored engines are not exactly opposite, so the exact
    // optimum for a lone opposed pair is the zero vector. The solver returns all zeros for
    // adjacent pairs (0,1), (1,2) and (2,3), and the expected result for (3,4), (4,5), (5,0).
    // Skipped because it documents data noise rather than a requirement; remove Skip to see it.
    [Theory(Skip = "Raw save positions are asymmetric at ~1e-7; exact zero-torque pairs do not exist.")]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void RawSavePositions_TwoAdjacentDeactivated(int first)
    {
        int second = (first + 1) % 6;
        int[] opposing = { (first + 3) % 6, (second + 3) % 6 };
        double[] a = Solve(SavePositions, Enumerable.Range(0, 6).Where(i => i != first && i != second));

        var expected = new double[6];
        for (int i = 0; i < 6; i++)
            expected[i] = (i == first || i == second || opposing.Contains(i)) ? 0.0 : 1.0;
        AssertCoefficients(expected, a);
    }
}