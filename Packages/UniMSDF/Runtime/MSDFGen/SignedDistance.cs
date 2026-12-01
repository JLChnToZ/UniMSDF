using static Unity.Mathematics.math;

namespace UniMSDF.MSDFGenCSharp {
    /// <summary>
    /// Represents a signed distance and alignment, which together uniquely determine the closest edge segment.
    /// </summary>
    public struct SignedDistance {
        public static readonly SignedDistance negativeInfinity = new SignedDistance(float.NegativeInfinity, 0f);

        public float distance;
        public float dot;

        public SignedDistance(float distance, float dot) {
            this.distance = distance;
            this.dot = dot;
        }

        /// <summary>Returns true if a is closer (has smaller absolute distance) than b.</summary>
        public static bool operator <(SignedDistance a, SignedDistance b) =>
            abs(a.distance) < abs(b.distance) ||
            (abs(a.distance) == abs(b.distance) && a.dot < b.dot);

        /// <summary>Returns true if a is farther (has larger absolute distance) than b.</summary>
        public static bool operator >(SignedDistance a, SignedDistance b) =>
            abs(a.distance) > abs(b.distance) ||
            (abs(a.distance) == abs(b.distance) && a.dot > b.dot);

        public static bool operator <=(SignedDistance a, SignedDistance b) =>
            abs(a.distance) < abs(b.distance) ||
            (abs(a.distance) == abs(b.distance) && a.dot <= b.dot);

        public static bool operator >=(SignedDistance a, SignedDistance b) =>
            abs(a.distance) > abs(b.distance) ||
            (abs(a.distance) == abs(b.distance) && a.dot >= b.dot);
    }
}
