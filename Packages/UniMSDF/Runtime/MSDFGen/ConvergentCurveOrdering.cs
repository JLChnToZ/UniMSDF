using System;
using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace UniMSDF.MSDFGenCSharp {
    internal static class ConvergentCurveOrdering {
        private const float DeconvergeOvershoot = 1.11111111111111111f;
        internal const float CornerDotEpsilon = 0.000001f;

        private static void SimplifyDegenerateCurve(Span<float2> pts, int offset, ref EdgeSegmentType order) {
            if (order == EdgeSegmentType.Cubic &&
                (pts[offset + 1].Equals(pts[offset + 0]) || pts[offset + 1].Equals(pts[offset + 3])) &&
                (pts[offset + 2].Equals(pts[offset + 0]) || pts[offset + 2].Equals(pts[offset + 3]))) {
                pts[offset + 1] = pts[offset + 3];
                order = EdgeSegmentType.Linear;
            }
            if (order == EdgeSegmentType.Quadratic && (pts[offset + 1].Equals(pts[offset + 0]) || pts[offset + 1].Equals(pts[offset + 2]))) {
                pts[offset + 1] = pts[offset + 2];
                order = EdgeSegmentType.Linear;
            }
            if (order == EdgeSegmentType.Linear && pts[offset + 0].Equals(pts[offset + 1]))
                order = EdgeSegmentType.Invalid;
        }

        /// <summary>
        /// Computes the convergent curve ordering using derivatives at the corner.
        /// pts[cornerIdx] is the corner point; pts[cornerIdx-before..cornerIdx-1] are A's control points;
        /// pts[cornerIdx+1..cornerIdx+after] are B's control points.
        /// </summary>
        private static int Compute(Span<float2> pts, int ci, EdgeSegmentType before, EdgeSegmentType after) {
            if (before <= EdgeSegmentType.Invalid ||
                after <= EdgeSegmentType.Invalid)
                return 0;

            float2 a1 = pts[ci - 1] - pts[ci], a2 = default, a3 = default;
            float2 b1 = pts[ci + 1] - pts[ci], b2 = default, b3 = default;

            if (before >= EdgeSegmentType.Quadratic)
                a2 = pts[ci - 2] - pts[ci - 1] - a1;
            if (after >= EdgeSegmentType.Quadratic)
                b2 = pts[ci + 2] - pts[ci + 1] - b1;

            if (before >= EdgeSegmentType.Cubic) {
                a3 = pts[ci - 3] - pts[ci - 2] - (pts[ci - 2] - pts[ci - 1]) - a2;
                a2 *= 3;
            }
            if (after >= EdgeSegmentType.Cubic) {
                b3 = pts[ci + 3] - pts[ci + 2] - (pts[ci + 2] - pts[ci + 1]) - b2;
                b2 *= 3;
            }

            a1 *= (int)before;
            b1 *= (int)after;
            int result;

            // Non-degenerate case
            if (!a1.IsZero() && !b1.IsZero()) {
                float as_ = length(a1);
                float bs_ = length(b1);
                return ReturnSignIfNotZero(as_ * MathUtils.Cross(a1, b2) + bs_ * MathUtils.Cross(a2, b1), out result) ||
                    ReturnSignIfNotZero(as_ * as_ * MathUtils.Cross(a1, b3) + as_ * bs_ * MathUtils.Cross(a2, b2) + bs_ * bs_ * MathUtils.Cross(a3, b1), out result) ||
                    ReturnSignIfNotZero(as_ * MathUtils.Cross(a2, b3) + bs_ * MathUtils.Cross(a3, b2), out result) ? result :
                    MathUtils.SignToInt(MathUtils.Cross(a3, b3));
            }

            int s = 1;
            if (!a1.IsZero()) {
                (b1, a2, b2, a3, b3) = (a1, b2, a2, b3, a3);
                s = -1;
            }

            return b1.IsZero() ?
                ReturnSignIfNotZero(sqrt(length(a2)) * MathUtils.Cross(a2, b3) + sqrt(length(b2)) * MathUtils.Cross(a3, b2), out result) ? result :  
                MathUtils.SignToInt(MathUtils.Cross(a3, b3)) : (
                    ReturnSignIfNotZero(MathUtils.Cross(a3, b1), out result) ||
                    ReturnSignIfNotZero(MathUtils.Cross(a2, b2), out result) ||
                    ReturnSignIfNotZero(MathUtils.Cross(a3, b2), out result) ||
                    ReturnSignIfNotZero(MathUtils.Cross(a2, b3), out result) ? result :
                    MathUtils.SignToInt(MathUtils.Cross(a3, b3))
                ) * s;
        }

        private static bool ReturnSignIfNotZero(float d, out int result) {
            if (d != 0) {
                result = MathUtils.SignToInt(d);
                return true;
            }
            result = 0;
            return false;
        }

        /// <summary>
        /// Returns the convergent curve ordering for edge segments a and b sharing an endpoint.
        /// Returns -1, 0, or +1, or 0 if not applicable.
        /// </summary>
        private static void CopyControlPoints(Span<float2> pts, int offset, EdgeSegment seg) {
            pts[offset] = seg.p0;
            pts[offset + 1] = seg.p1;
            if (seg.type >= EdgeSegmentType.Quadratic) pts[offset + 2] = seg.p2;
            if (seg.type >= EdgeSegmentType.Cubic) pts[offset + 3] = seg.p3;
        }

        public static int Order(EdgeSegment a, EdgeSegment b) {
            Span<float2> pts = stackalloc float2[12];
            const int ci = 4;
            const int aTmp = 8;

            var aOrder = a.type;
            var bOrder = b.type;
            if (aOrder < EdgeSegmentType.Linear ||
                aOrder > EdgeSegmentType.Cubic ||
                bOrder < EdgeSegmentType.Linear ||
                bOrder > EdgeSegmentType.Cubic)
                return 0;

            CopyControlPoints(pts, aTmp, a);
            CopyControlPoints(pts, ci, b);

            if (!pts[aTmp + (int)aOrder].Equals(pts[ci])) return 0;

            SimplifyDegenerateCurve(pts, aTmp, ref aOrder);
            SimplifyDegenerateCurve(pts, ci, ref bOrder);

            for (int i = 0; i < (int)aOrder; i++)
                pts[ci - (int)aOrder + i] = pts[aTmp + i];

            return Compute(pts, ci, aOrder, bOrder);
        }
    }
}
