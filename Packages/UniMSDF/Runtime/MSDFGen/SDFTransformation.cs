using Unity.Mathematics;

namespace UniMSDF.MSDFGenCSharp {
    /// <summary>
    /// Full signed distance field transformation specifying both spatial (Projection)
    /// and distance value (DistanceMapping) transformations.
    /// </summary>
    public struct SDFTransformation {
        public Projection projection;
        public DistanceMapping distanceMapping;

        public SDFTransformation(Projection projection, DistanceMapping distanceMapping) {
            this.projection = projection;
            this.distanceMapping = distanceMapping;
        }

        public SDFTransformation(Projection projection, Range distanceRange) {
            this.projection = projection;
            distanceMapping = new DistanceMapping(distanceRange);
        }

        // Forwarding methods delegating to embedded Projection
        public readonly float2 Project(float2 coord) => projection.Project(coord);
        public readonly float2 Unproject(float2 coord) => projection.Unproject(coord);
        public readonly float2 ProjectVector(float2 vector) => projection.ProjectVector(vector);
        public readonly float2 UnprojectVector(float2 vector) => projection.UnprojectVector(vector);
        public readonly float ProjectX(float x) => projection.ProjectX(x);
        public readonly float ProjectY(float y) => projection.ProjectY(y);
        public readonly float UnprojectX(float x) => projection.UnprojectX(x);
        public readonly float UnprojectY(float y) => projection.UnprojectY(y);
    }
}
