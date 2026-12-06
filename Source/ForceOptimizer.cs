// ForceOptimizer: bounded-simplex LP, picks a[i] in [0,1] maximizing |sum a[i]*F[i]| with zero net torque.
// Provided by the project owner; MaxForceGivenTorques() was split out of MaxForceZeroTorque() for this mod.
namespace EngineThrustMonitor
{
    using System;

    public static class ForceOptimizer
    {
        /// <summary>
        /// Returns coefficients a[i] in [0,1] maximizing |sum a[i]*F[i]| subject to
        /// zero total torque about the origin, sum a[i]*(P[i] x F[i]) = 0.
        /// Intended for nearly parallel forces (none opposing). Accuracy ~1e-5 or better.
        /// P[i], F[i] are double[3].
        /// </summary>
        public static double[] MaxForceZeroTorque(double[][] P, double[][] F)
        {
            int n = P.Length;
            var T = new double[n][];
            for (int i = 0; i < n; i++)
            {
                double[] p = P[i], f = F[i];
                T[i] = new[] { p[1] * f[2] - p[2] * f[1], p[2] * f[0] - p[0] * f[2], p[0] * f[1] - p[1] * f[0] };
            }
            return MaxForceGivenTorques(T, F);
        }

        /// <summary>
        /// Same as MaxForceZeroTorque, but takes each force's torque vector T[i] about the origin directly.
        /// Use this when one "force" is really the sum of several forces applied at different points
        /// (e.g. an engine with several thrust transforms that share one limiter).
        /// </summary>
        public static double[] MaxForceGivenTorques(double[][] T, double[][] F)
        {
            int n = F.Length;
            if (n == 0) return new double[0];

            // tau[r][i] = T[i][r], scaled to unit max (the RHS is 0, so scaling is safe).
            var tau = new double[3][];
            for (int r = 0; r < 3; r++) tau[r] = new double[n];
            double maxT = 0;
            for (int i = 0; i < n; i++)
                for (int r = 0; r < 3; r++)
                {
                    tau[r][i] = T[i][r];
                    maxT = Math.Max(maxT, Math.Abs(tau[r][i]));
                }
            if (maxT > 0)
                for (int r = 0; r < 3; r++)
                    for (int i = 0; i < n; i++) tau[r][i] /= maxT;

            // Start direction: sum of all forces.
            double[] u = new double[3];
            for (int i = 0; i < n; i++)
                for (int r = 0; r < 3; r++) u[r] += F[i][r];
            double un = Norm(u);
            if (un < 1e-300) { u[0] = 0; u[1] = 0; u[2] = 1; } else for (int r = 0; r < 3; r++) u[r] /= un;

            double[] bestA = new double[n];
            double bestVal = 0;
            var c = new double[n];

            for (int iter = 0; iter < 20; iter++)
            {
                for (int i = 0; i < n; i++)
                    c[i] = u[0] * F[i][0] + u[1] * F[i][1] + u[2] * F[i][2];

                double[] a = SolveLp(c, tau, n);

                double[] v = new double[3];
                for (int i = 0; i < n; i++)
                    for (int r = 0; r < 3; r++) v[r] += a[i] * F[i][r];
                double nv = Norm(v);

                if (nv <= bestVal * (1 + 1e-9) + 1e-300) break;   // no further improvement
                bestVal = nv;
                bestA = a;
                for (int r = 0; r < 3; r++) u[r] = v[r] / nv;      // re-linearize around new direction
            }
            return bestA;
        }

        // maximize c.a  s.t.  tau * a = 0,  0 <= a <= 1   (bounded simplex, 3 rows)
        private static double[] SolveLp(double[] c, double[][] tau, int n)
        {
            const double eps = 1e-9, piv = 1e-9;
            int N = n + 3;                          // n real + 3 artificial (fixed at 0)
            var x = new double[N];                  // all start at lower bound 0 -> feasible
            var isBasic = new bool[N];
            var basis = new int[] { n, n + 1, n + 2 };
            for (int k = 0; k < 3; k++) isBasic[basis[k]] = true;

            double[,] B = new double[3, 3];
            double[,] Binv = new double[3, 3];
            double[] y = new double[3], w = new double[3];
            int degenerate = 0;
            int maxIter = 50 * N + 1000;

            for (int it = 0; it < maxIter; it++)
            {
                for (int k = 0; k < 3; k++)
                    for (int r = 0; r < 3; r++)
                        B[r, k] = basis[k] < n ? tau[r][basis[k]] : (basis[k] - n == r ? 1.0 : 0.0);
                if (!Invert3(B, Binv)) break;

                // duals y = cB^T * Binv
                for (int k = 0; k < 3; k++)
                {
                    double s = 0;
                    for (int i = 0; i < 3; i++)
                        s += (basis[i] < n ? c[basis[i]] : 0.0) * Binv[i, k];
                    y[k] = s;
                }

                // choose entering variable (Dantzig; Bland if stalling)
                bool bland = degenerate > 50;
                int enter = -1; double dir = 0, bestScore = eps;
                for (int j = 0; j < n; j++)
                {
                    if (isBasic[j]) continue;
                    double d = c[j] - (y[0] * tau[0][j] + y[1] * tau[1][j] + y[2] * tau[2][j]);
                    double score; double dj;
                    if (x[j] < 0.5) { if (d <= eps) continue; score = d; dj = 1; }
                    else { if (d >= -eps) continue; score = -d; dj = -1; }
                    if (bland) { enter = j; dir = dj; break; }
                    if (score > bestScore) { bestScore = score; enter = j; dir = dj; }
                }
                if (enter < 0) break;               // optimal

                // w = Binv * A_enter
                for (int i = 0; i < 3; i++)
                    w[i] = Binv[i, 0] * tau[0][enter] + Binv[i, 1] * tau[1][enter] + Binv[i, 2] * tau[2][enter];

                // ratio test: x_B(t) = x_B - dir * t * w
                double tMin = 1.0;                  // entering variable's own bound flip
                int leave = -1; bool leaveToUpper = false; double leavePiv = 0;
                for (int i = 0; i < 3; i++)
                {
                    double rate = -dir * w[i];
                    if (Math.Abs(rate) <= piv) continue;
                    int bi = basis[i];
                    double hi = bi < n ? 1.0 : 0.0;
                    double t; bool toUpper;
                    if (rate > 0) { t = (hi - x[bi]) / rate; toUpper = true; }
                    else { t = (0.0 - x[bi]) / rate; toUpper = false; }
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
                    x[enter] = dir > 0 ? 1.0 : 0.0; // bound flip, basis unchanged
                }
                else
                {
                    int lv = basis[leave];
                    x[lv] = leaveToUpper ? (lv < n ? 1.0 : 0.0) : 0.0;
                    isBasic[lv] = false;
                    isBasic[enter] = true;
                    basis[leave] = enter;
                }
            }

            // Polish: recompute basic values exactly from the nonbasic (0/1) values -> torque ~ 0.
            for (int k = 0; k < 3; k++)
                for (int r = 0; r < 3; r++)
                    B[r, k] = basis[k] < n ? tau[r][basis[k]] : (basis[k] - n == r ? 1.0 : 0.0);
            if (Invert3(B, Binv))
            {
                double[] rhs = new double[3];
                for (int j = 0; j < n; j++)
                    if (!isBasic[j] && x[j] != 0)
                        for (int r = 0; r < 3; r++) rhs[r] -= tau[r][j] * x[j];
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
                if (v < 1e-12) v = 0; else if (v > 1 - 1e-12) v = 1;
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
}
