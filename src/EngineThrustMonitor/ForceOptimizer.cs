using System;

public static class ForceOptimizer
{
    private const double DefaultTorqueToleranceFactor = 1e-3;
    private const double DefaultReferenceLength = 1.0;

    /// <summary>
    /// Returns coefficients using the plugin's default torque tolerance and reference length.
    /// </summary>
    public static double[] MaxForceZeroTorque(double[][] P, double[][] F)
    {
        return MaxForceZeroTorque(P, F, DefaultTorqueToleranceFactor, DefaultReferenceLength);
    }

    /// <summary>
    /// Returns coefficients a[i] in [0,1] maximizing |sum a[i]*F[i]| subject to a small allowed
    /// residual torque about the origin: |sum a[i]*(P[i] x F[i])| <= torqueTolFactor * refLength * sum|F[i]|
    /// Intended for nearly parallel forces (none opposing). P[i], F[i] are double[3].
    /// </summary>
    public static double[] MaxForceZeroTorque(double[][] P, double[][] F,
        double torqueTolFactor, double refLength)
    {
        int n = P.Length;
        if (n == 0) return new double[0];

        double totalThrust = 0;
        for (int i = 0; i < n; i++) totalThrust += Norm(F[i]);
        double tolTotal = torqueTolFactor * refLength * totalThrust;
        double tolComp = tolTotal / Math.Sqrt(3.0);      // per-component box inside the norm limit

        // Torques tau[r][i] = (P_i x F_i)_r, scaled to unit max (tolerance is scaled the same way).
        var tau = new double[3][];
        for (int r = 0; r < 3; r++) tau[r] = new double[n];
        double maxT = 0;
        for (int i = 0; i < n; i++)
        {
            double[] p = P[i], f = F[i];
            tau[0][i] = p[1] * f[2] - p[2] * f[1];
            tau[1][i] = p[2] * f[0] - p[0] * f[2];
            tau[2][i] = p[0] * f[1] - p[1] * f[0];
            for (int r = 0; r < 3; r++) maxT = Math.Max(maxT, Math.Abs(tau[r][i]));
        }
        double scale = maxT > 0 ? maxT : 1.0;
        for (int r = 0; r < 3; r++)
            for (int i = 0; i < n; i++) tau[r][i] /= scale;
        double slackBound = tolComp / scale;

        // Start direction: sum of all forces.
        double[] u = new double[3];
        for (int i = 0; i < n; i++)
            for (int r = 0; r < 3; r++) u[r] += F[i][r];
        double un = Norm(u);
        if (un < 1e-60) { u[0] = 0; u[1] = 0; u[2] = 1; } else for (int r = 0; r < 3; r++) u[r] /= un;

        double[] bestA = new double[n];
        double bestVal = 0;
        var c = new double[n];

        for (int iter = 0; iter < 20; iter++)
        {
            for (int i = 0; i < n; i++)
                c[i] = u[0] * F[i][0] + u[1] * F[i][1] + u[2] * F[i][2];

            double[] a = SolveLp(c, tau, n, slackBound);

            double[] v = new double[3];
            for (int i = 0; i < n; i++)
                for (int r = 0; r < 3; r++) v[r] += a[i] * F[i][r];
            double nv = Norm(v);

            if (nv <= bestVal * (1 + 1e-9) + 1e-60) break;   // no further improvement
            bestVal = nv;
            bestA = a;
            for (int r = 0; r < 3; r++) u[r] = v[r] / nv;      // re-linearize around new direction
        }
        return bestA;
    }

    // maximize c.a  s.t.  tau*a + s = 0,  0 <= a <= 1,  -sb <= s <= sb   (bounded simplex, 3 rows).
    // The slacks s are columns n..n+2; they are the starting basis (a = 0, s = 0 is feasible).
    private static double[] SolveLp(double[] c, double[][] tau, int n, double sb)
    {
        const double piv = 1e-9;
        int N = n + 3;
        var lo = new double[N];
        var hi = new double[N];
        for (int j = 0; j < n; j++) hi[j] = 1.0;
        for (int k = 0; k < 3; k++) { lo[n + k] = -sb; hi[n + k] = sb; }

        double cmax = 0;
        for (int j = 0; j < n; j++) cmax = Math.Max(cmax, Math.Abs(c[j]));
        double eps = 1e-10 * cmax;

        var x = new double[N];                  // all start at 0: feasible
        var isBasic = new bool[N];
        var basis = new int[] { n, n + 1, n + 2 };
        for (int k = 0; k < 3; k++) isBasic[basis[k]] = true;

        double[,] B = new double[3, 3];
        double[,] Binv = new double[3, 3];
        double[] y = new double[3], w = new double[3];
        int degenerate = 0;
        int maxIter = 50 * N + 1000;

        double Col(int j, int r) => j < n ? tau[r][j] : (j - n == r ? 1.0 : 0.0);

        for (int it = 0; it < maxIter; it++)
        {
            for (int k = 0; k < 3; k++)
                for (int r = 0; r < 3; r++) B[r, k] = Col(basis[k], r);
            if (!Invert3(B, Binv)) break;

            // duals y = cB^T * Binv
            for (int k = 0; k < 3; k++)
            {
                double s = 0;
                for (int i = 0; i < 3; i++)
                    s += (basis[i] < n ? c[basis[i]] : 0.0) * Binv[i, k];
                y[k] = s;
            }

            // entering variable (Dantzig; Bland if stalling)
            bool bland = degenerate > 50;
            int enter = -1; double dir = 0, bestScore = eps;
            for (int j = 0; j < N; j++)
            {
                if (isBasic[j] || hi[j] - lo[j] <= 0) continue;
                double d = (j < n ? c[j] : 0.0) - (y[0] * Col(j, 0) + y[1] * Col(j, 1) + y[2] * Col(j, 2));
                bool atUpper = x[j] > 0.5 * (lo[j] + hi[j]);
                double score, dj;
                if (!atUpper) { if (d <= eps) continue; score = d; dj = 1; }
                else { if (d >= -eps) continue; score = -d; dj = -1; }
                if (bland) { enter = j; dir = dj; break; }
                if (score > bestScore) { bestScore = score; enter = j; dir = dj; }
            }
            if (enter < 0) break;               // optimal

            for (int i = 0; i < 3; i++)
                w[i] = Binv[i, 0] * Col(enter, 0) + Binv[i, 1] * Col(enter, 1) + Binv[i, 2] * Col(enter, 2);

            // ratio test: x_B(t) = x_B - dir * t * w
            double tMin = hi[enter] - lo[enter];  // entering variable's own bound flip
            int leave = -1; bool leaveToUpper = false; double leavePiv = 0;
            for (int i = 0; i < 3; i++)
            {
                double rate = -dir * w[i];
                if (Math.Abs(rate) <= piv) continue;
                int bi = basis[i];
                bool toUpper = rate > 0;
                double t = ((toUpper ? hi[bi] : lo[bi]) - x[bi]) / rate;
                if (t < 0) t = 0;
                if (t < tMin - 1e-12 || (Math.Abs(t - tMin) <= 1e-12 && leave >= 0 && Math.Abs(w[i]) > leavePiv))
                {
                    tMin = t; leave = i; leaveToUpper = toUpper; leavePiv = Math.Abs(w[i]);
                }
            }

            degenerate = tMin < 1e-12 ? degenerate + 1 : 0;

            for (int i = 0; i < 3; i++) x[basis[i]] -= dir * tMin * w[i];
            x[enter] += dir * tMin;

            if (leave < 0)
            {
                x[enter] = dir > 0 ? hi[enter] : lo[enter];   // bound flip, basis unchanged
            }
            else
            {
                int lv = basis[leave];
                x[lv] = leaveToUpper ? hi[lv] : lo[lv];
                isBasic[lv] = false;
                isBasic[enter] = true;
                basis[leave] = enter;
            }
        }

        // Polish: recompute basic values exactly from the nonbasic (bound) values.
        for (int k = 0; k < 3; k++)
            for (int r = 0; r < 3; r++) B[r, k] = Col(basis[k], r);
        if (Invert3(B, Binv))
        {
            double[] rhs = new double[3];
            for (int j = 0; j < N; j++)
                if (!isBasic[j] && x[j] != 0)
                    for (int r = 0; r < 3; r++) rhs[r] -= Col(j, r) * x[j];
            for (int i = 0; i < 3; i++)
            {
                double s = 0;
                for (int k = 0; k < 3; k++) s += Binv[i, k] * rhs[k];
                x[basis[i]] = s;
            }
        }

        var a = new double[n];
        for (int j = 0; j < n; j++)
        {
            double v = x[j];
            if (v < 1e-2) v = 0; else if (v > 1 - 1e-2) v = 1;
            a[j] = Math.Min(1.0, Math.Max(0.0, v));
        }
        return a;
    }

    private static bool Invert3(double[,] m, double[,] inv)
    {
        double a = m[0, 0], b = m[0, 1], c = m[0, 2];
        double d = m[1, 0], e = m[1, 1], f = m[1, 2];
        double g = m[2, 0], h = m[2, 1], i = m[2, 2];
        double A = e * i - f * h, Bc = -(d * i - f * g), C = d * h - e * g;
        double det = a * A + b * Bc + c * C;
        if (Math.Abs(det) < 1e-13) return false;
        double id = 1.0 / det;
        inv[0, 0] = A * id;               inv[0, 1] = -(b * i - c * h) * id; inv[0, 2] = (b * f - c * e) * id;
        inv[1, 0] = Bc * id;              inv[1, 1] = (a * i - c * g) * id;  inv[1, 2] = -(a * f - c * d) * id;
        inv[2, 0] = C * id;               inv[2, 1] = -(a * h - b * g) * id; inv[2, 2] = (a * e - b * d) * id;
        return true;
    }

    private static double Norm(double[] v) => Math.Sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2]);
}
