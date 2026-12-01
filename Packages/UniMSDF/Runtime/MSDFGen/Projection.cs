using Unity.Mathematics;

namespace UniMSDF.MSDFGenCSharp {
    /// <summary>A spatial transformation from shape coordinates to pixel coordinates.</summary>
    public struct Projection {
        public float2 scale;
        public float2 translate;

        public Projection(float2 scale, float2 translate) {
            this.scale = scale;
            this.translate = translate;
        }

        public readonly float2 Project(float2 coord) => scale * coord + translate;
        public readonly float2 Unproject(float2 coord) => (coord - translate) / scale;
        public readonly float2 ProjectVector(float2 vector) => scale * vector;
        public readonly float2 UnprojectVector(float2 vector) => vector / scale;

        public readonly float ProjectX(float x) => scale.x * x + translate.x;
        public readonly float ProjectY(float y) => scale.y * y + translate.y;
        public readonly float UnprojectX(float x) => (x - translate.x) / scale.x;
        public readonly float UnprojectY(float y) => (y - translate.y) / scale.y;
    }
}
