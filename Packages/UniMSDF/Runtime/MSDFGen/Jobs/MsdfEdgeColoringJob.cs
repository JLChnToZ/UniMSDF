using Unity.Burst;
using Unity.Jobs;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace UniMSDF.MSDFGenCSharp {
    [BurstCompile]
    public struct EdgeColoringByDistanceJob : IJob {
        [NativeDisableContainerSafetyRestriction]
        public Shape shape;
        public float angleThreshold;
        public ulong seed;

        public EdgeColoringByDistanceJob(Shape shape, float angleThreshold, ulong seed = 0) {
            this.shape = shape;
            this.angleThreshold = angleThreshold;
            this.seed = seed;
        }

        public void Execute() => EdgeColoring.EdgeColoringByDistance(in shape, angleThreshold, seed, Allocator.Temp);
    }

    [BurstCompile]
    public struct EdgeColoringSimpleJob : IJob {
        [NativeDisableContainerSafetyRestriction]
        public Shape shape;
        public float angleThreshold;
        public ulong seed;

        public EdgeColoringSimpleJob(Shape shape, float angleThreshold, ulong seed = 0) {
            this.shape = shape;
            this.angleThreshold = angleThreshold;
            this.seed = seed;
        }

        public void Execute() => EdgeColoring.EdgeColoringSimple(in shape, angleThreshold, seed, Allocator.Temp);
    }

    [BurstCompile]
    public struct EdgeColoringInkTrapJob : IJob {
        [NativeDisableContainerSafetyRestriction]
        public Shape shape;
        public float angleThreshold;
        public ulong seed;

        public EdgeColoringInkTrapJob(Shape shape, float angleThreshold, ulong seed = 0) {
            this.shape = shape;
            this.angleThreshold = angleThreshold;
            this.seed = seed;
        }

        public void Execute() => EdgeColoring.EdgeColoringInkTrap(in shape, angleThreshold, seed, Allocator.Temp);
    }
}
