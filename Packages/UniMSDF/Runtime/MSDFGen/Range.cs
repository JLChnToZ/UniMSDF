using System;

namespace UniMSDF.MSDFGenCSharp {
    /// <summary>Represents the range between two real values, e.g. the range of representable signed distances.</summary>
    public struct Range {
        public float lower, upper;

        public Range(float symmetricalWidth = 1f) {
            if (float.IsNaN(symmetricalWidth) || float.IsInfinity(symmetricalWidth) || symmetricalWidth <= 0f)
                throw new ArgumentException("Symmetrical range width must be finite and greater than 0.");
            lower = -0.5f * symmetricalWidth;
            upper = 0.5f * symmetricalWidth;
        }

        public Range(float lower, float upper) {
            this.lower = lower;
            this.upper = upper;
            if (float.IsNaN(lower) || float.IsInfinity(lower) ||
                float.IsNaN(upper) || float.IsInfinity(upper) || upper <= lower)
                throw new ArgumentException("Range must contain finite values and have upper > lower.");
        }

        public static Range operator *(Range r, float factor) => new Range(r.lower * factor, r.upper * factor);
        public static Range operator *(float factor, Range r) => new Range(factor * r.lower, factor * r.upper);
        public static Range operator /(Range r, float divisor) => new Range(r.lower / divisor, r.upper / divisor);
    }
}
