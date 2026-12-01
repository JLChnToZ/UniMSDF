using System;

namespace UniMSDF.MSDFGenCSharp {
    /// <summary>Linear transformation of signed distance values.</summary>
    public readonly struct DistanceMapping {
        private readonly float scale;
        private readonly float translate;

        public static DistanceMapping Inverse(in Range range) {
            float rangeWidth = range.upper - range.lower;
            ValidateRange(range.lower, range.upper);
            return new DistanceMapping(rangeWidth, range.lower / rangeWidth);
        }

        public DistanceMapping(in Range range) {
            ValidateRange(range.lower, range.upper);
            scale = 1f / (range.upper - range.lower);
            translate = -range.lower;
        }

        private DistanceMapping(float scale, float translate) {
            this.scale = scale;
            this.translate = translate;
        }

        public float Map(float d) {
            // A readonly field-only struct cannot initialize instance fields for its
            // C# default value. Match msdfgen's parameterless identity mapping.
            bool identity = scale == 0f && translate == 0f;
            return identity ? d : scale * (d + translate);
        }

        public float MapDelta(float delta) => scale == 0f && translate == 0f ? delta : scale * delta;

        public DistanceMapping Inverse() {
            bool identity = scale == 0f && translate == 0f;
            return identity ? this : new DistanceMapping(1f / scale, -scale * translate);
        }

        private static void ValidateRange(float lower, float upper) {
            if (float.IsNaN(lower) || float.IsInfinity(lower) ||
                float.IsNaN(upper) || float.IsInfinity(upper) || upper <= lower)
                throw new ArgumentException("Distance range must contain finite values and have upper > lower.");
        }
    }
}
