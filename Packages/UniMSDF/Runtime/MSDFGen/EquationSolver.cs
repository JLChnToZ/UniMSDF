using System;
using static Unity.Mathematics.math;

namespace UniMSDF.MSDFGenCSharp {
    internal static class EquationSolver {
        /// <summary>Solves ax² + bx + c = 0. Returns the number of real solutions written to x.</summary>
        public static int SolveQuadratic(Span<float> x, float a, float b, float c) {
            if (a == 0 || abs(b) > 1e12f * abs(a)) {
                if (b == 0) {
                    if (c == 0) return -1;
                    return 0;
                }
                x[0] = -c / b;
                return 1;
            }
            float dscr = b * b - 4 * a * c;
            if (dscr > 0) {
                dscr = sqrt(dscr);
                x[0] = (-b + dscr) / (2 * a);
                x[1] = (-b - dscr) / (2 * a);
                return 2;
            } else if (dscr == 0) {
                x[0] = -b / (2 * a);
                return 1;
            }
            return 0;
        }

        /// <summary>Solves ax² + bx + c = 0 without array allocation. Returns the number of real solutions.</summary>
        public static int SolveQuadratic(out float x0, out float x1, float a, float b, float c) {
            x0 = x1 = 0;
            if (a == 0 || abs(b) > 1e12f * abs(a)) {
                if (b == 0) return c == 0 ? -1 : 0;
                x0 = -c / b;
                return 1;
            }
            float dscr = b * b - 4 * a * c;
            if (dscr > 0) {
                dscr = sqrt(dscr);
                x0 = (-b + dscr) / (2 * a);
                x1 = (-b - dscr) / (2 * a);
                return 2;
            } else if (dscr == 0) {
                x0 = -b / (2 * a);
                return 1;
            }
            return 0;
        }

        private static int SolveCubicNormed(Span<float> x, float a, float b, float c) {
            float a2 = a * a;
            float q = (1f / 9f) * (a2 - 3 * b);
            float r = (1f / 54f) * (a * (2 * a2 - 9 * b) + 27 * c);
            float r2 = r * r;
            float q3 = q * q * q;
            a *= 1f / 3f;

            if (r2 < q3) {
                float t = r * rsqrt(q3);
                t = clamp(t, -1f, 1f);
                t = acos(t);
                q = -2 * sqrt(q);
                x[0] = q * cos(1f / 3f * t) - a;
                x[1] = q * cos(1f / 3f * (t + 2 * PI)) - a;
                x[2] = q * cos(1f / 3f * (t - 2 * PI)) - a;
                return 3;
            } else {
                float u = (r < 0 ? 1 : -1) * pow(abs(r) + sqrt(r2 - q3), 1F / 3F);
                float v = u == 0 ? 0 : q / u;
                x[0] = (u + v) - a;
                if (u == v || abs(u - v) < 1e-12f * abs(u + v)) {
                    x[1] = -0.5f * (u + v) - a;
                    return 2;
                }
                return 1;
            }
        }

        private static int SolveCubicNormedOut(out float x0, out float x1, out float x2, float a, float b, float c) {
            x0 = x1 = x2 = 0;
            float a2 = a * a;
            float q = (1f / 9f) * (a2 - 3 * b);
            float r = (1f / 54f) * (a * (2 * a2 - 9 * b) + 27 * c);
            float r2 = r * r;
            float q3 = q * q * q;
            a *= 1f / 3f;

            if (r2 < q3) {
                float t = r * rsqrt(q3);
                t = clamp(t, -1f, 1f);
                t = acos(t);
                float qq = -2 * sqrt(q);
                x0 = qq * cos(1f / 3f * t) - a;
                x1 = qq * cos(1f / 3f * (t + 2 * PI)) - a;
                x2 = qq * cos(1f / 3f * (t - 2 * PI)) - a;
                return 3;
            } else {
                float u = (r < 0 ? 1 : -1) * pow(abs(r) + sqrt(r2 - q3), 1F / 3F);
                float v = u == 0 ? 0 : q / u;
                x0 = (u + v) - a;
                if (u == v || abs(u - v) < 1e-12f * abs(u + v)) {
                    x1 = -0.5f * (u + v) - a;
                    return 2;
                }
                return 1;
            }
        }

        /// <summary>Solves ax³ + bx² + cx + d = 0. Returns the number of real solutions written to x.</summary>
        public static int SolveCubic(Span<float> x, float a, float b, float c, float d) {
            if (a != 0) {
                float bn = b / a, cn = c / a, dn = d / a;
                if (abs(bn) >= 1e6f) return SolveQuadratic(x, b, c, d);
                return SolveCubicNormed(x, bn, cn, dn);
            }
            return SolveQuadratic(x, b, c, d);
        }

        /// <summary>Solves ax³ + bx² + cx + d = 0 without array allocation. Returns the number of real solutions.</summary>
        public static int SolveCubic(out float x0, out float x1, out float x2, float a, float b, float c, float d) {
            if (a != 0) {
                float bn = b / a, cn = c / a, dn = d / a;
                if (abs(bn) < 1e6f) return SolveCubicNormedOut(out x0, out x1, out x2, bn, cn, dn);
            }
            x2 = 0;
            return SolveQuadratic(out x0, out x1, b, c, d);
        }
    }
}
