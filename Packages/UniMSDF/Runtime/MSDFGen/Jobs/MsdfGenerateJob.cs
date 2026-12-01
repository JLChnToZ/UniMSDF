using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace UniMSDF.MSDFGenCSharp {
    /// <summary>
    /// Parallel job that generates one row of a distance field per work item.
    /// Schedule with <c>IJobParallelFor.Schedule(height, 1, dependsOn)</c>.
    /// </summary>
    /// <typeparam name="TCombiner">Contour combiner strategy (e.g. OverlappingContourCombiner).</typeparam>
    /// <typeparam name="TSelector">Edge selector type that matches the combiner.</typeparam>
    /// <typeparam name="TDist">Distance type (float, float3, float4).</typeparam>
    /// <typeparam name="TWriter">Zero-size struct implementing <see cref="IPixelWriter{TDist}"/>.</typeparam>
    [BurstCompile]
    public struct MsdfGenerateJob<TCombiner, TSelector, TDist, TWriter> : IJobParallelFor
        where TCombiner : unmanaged, IContourCombiner<TSelector, TDist>
        where TSelector : unmanaged, IEdgeSelector<TSelector, TDist>
        where TWriter : unmanaged, IPixelWriter<TDist>
        where TDist : unmanaged {

        /// <summary>
        /// Read-only shape. The caller must ensure the Shape and all its Contour/EdgeSegment data are
        /// not written to while this job is running.
        /// </summary>
        [NativeDisableContainerSafetyRestriction]
        public Shape shape;

        /// <summary>
        /// Flat pixel buffer shared across all row workers. Rows are non-overlapping, so parallel
        /// writes are safe despite the per-element restriction being disabled.
        /// </summary>
        [NativeDisableParallelForRestriction]
        public NativeArray<float> outputData;

        public int outputWidth;
        public int outputHeight;
        public int outputChannels;
        public SDFTransformation transformation;

        public MsdfGenerateJob(Shape shape, NativeArray<float> outputData, int outputWidth, int outputHeight, int outputChannels, SDFTransformation transformation) {
            this.shape = shape;
            this.outputData = outputData;
            this.outputWidth = outputWidth;
            this.outputHeight = outputHeight;
            this.outputChannels = outputChannels;
            this.transformation = transformation;
        }

        /// <summary>Called once per logical row index <paramref name="logY"/>.</summary>
        public void Execute(int logY) {
            bool invY = shape.inverseYAxis;
            int physRow = invY ? outputHeight - 1 - logY : logY;

            // Create a non-owning view – do NOT dispose it.
            var bitmap = new NativeFloatBitmap(outputWidth, outputHeight, outputChannels, outputData);

            // Job-created containers must use Temp and remain within this Execute call.
            using var finder = new ShapeDistanceFinder<TCombiner, TSelector, TDist>(shape, Allocator.Temp);
            TWriter writer = default;

            for (int x = 0; x < outputWidth; x++) {
                float2 p = transformation.Unproject(float2(x + 0.5f, logY + 0.5f));
                writer.Write(bitmap, x, physRow, finder.Distance(p), transformation.distanceMapping);
            }
        }
    }
}
