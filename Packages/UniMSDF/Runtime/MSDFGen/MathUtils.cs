using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace UniMSDF.MSDFGenCSharp {
    internal static class MathUtils {
        public static float Median(float a, float b, float c) => max(min(a, b), min(max(a, b), c));

        public static int SignToInt(float n) => (int)sign(n);

        public static int NonZeroSign(float n) => 2 * (n > 0f ? 1 : 0) - 1;

        public static float4 Bound() => float4(
            float.PositiveInfinity,
            float.PositiveInfinity,
            float.NegativeInfinity,
            float.NegativeInfinity
        );

        public static float4 Bound(float4 bound, float2 point) {
            bound.xy = min(bound.xy, point);
            bound.zw = max(bound.zw, point);
            return bound;
        }

        /// <summary>Returns true if both components are zero.</summary>
        public static bool IsZero(this float2 v) => all(v == 0);

        /// <summary>
        /// Returns the normalized vector.
        /// </summary>
        public static float2 NormalizeAllowZero(this float2 v) {
            float lenSq = lengthsq(v);
            return lenSq != 0f ? v * rsqrt(lenSq) : float2(0f);
        }

        public static float2 NormalizeNoZero(this float2 v) {
            float lenSq = lengthsq(v);
            if (lenSq != 0f) return v * rsqrt(lenSq);
            return float2(0f, 1f);
        }

        /// <summary>Returns an orthogonal vector (90° rotation).</summary>
        public static float2 GetOrthogonal(this float2 v, bool polarity = true) =>
            polarity ? float2(-v.y, v.x) : float2(v.y, -v.x);

        /// <summary>Returns a unit-length orthogonal vector.</summary>
        public static float2 GetOrthonormal(this float2 v, bool polarity = true, bool allowZero = false) {
            float lenSq = lengthsq(v);
            if (lenSq != 0f) return (polarity ? float2(-v.y, v.x) : float2(v.y, -v.x)) * rsqrt(lenSq);
            return polarity ? float2(0f, allowZero ? 0f : 1f) : float2(0f, allowZero ? 0f : -1f);
        }

        /// <summary>2D cross product (scalar).</summary>
        public static float Cross(float2 a, float2 b) => a.x * b.y - a.y * b.x;

        public static float Shoelace(float2 a, float2 b) => (b.x - a.x) * (a.y + b.y);
    }
}
