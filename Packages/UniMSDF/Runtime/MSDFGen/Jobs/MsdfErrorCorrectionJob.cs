using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

namespace UniMSDF.MSDFGenCSharp {
    /// <summary>
    /// Serial job that runs the MSDF error-correction pass after
    /// <see cref="MsdfGenerateJob{TCombiner,TSelector,TDist,TWriter}"/> completes.
    /// Schedule this as a dependent job using the generate job's <c>JobHandle</c>.
    /// </summary>
    [BurstCompile]
    public struct MsdfErrorCorrectionJob : IJob {
        /// <summary>Shape used to identify corner and edge texels. Must not be written during execution.</summary>
        [NativeDisableContainerSafetyRestriction]
        public Shape shape;

        /// <summary>Flat pixel buffer written by the preceding generate job.</summary>
        [NativeDisableParallelForRestriction]
        public NativeArray<float> sdfData;

        public int sdfWidth;
        public int sdfHeight;
        public int sdfChannels;
        public SDFTransformation transformation;

        /// <summary>Whether <see cref="config"/> is valid.</summary>
        public bool hasConfig;
        public MSDFGeneratorConfig config;

        public MsdfErrorCorrectionJob(Shape shape, NativeArray<float> sdfData, int sdfWidth, int sdfHeight, int sdfChannels, SDFTransformation transformation, MSDFGeneratorConfig? config = null) {
            this.shape = shape;
            this.sdfData = sdfData;
            this.sdfWidth = sdfWidth;
            this.sdfHeight = sdfHeight;
            this.sdfChannels = sdfChannels;
            this.transformation = transformation;
            if (config.HasValue) {
                this.config = config.Value;
                hasConfig = true;
            } else {
                this.config = default;
                hasConfig = false;
            }
        }

        public void Execute() {
            // Create a non-owning view – do NOT dispose it.
            var sdf = new NativeFloatBitmap(sdfWidth, sdfHeight, sdfChannels, sdfData);
            MsdfErrorCorrection.ApplyToShape(
                ref sdf,
                shape,
                transformation,
                hasConfig ? config : null,
                Allocator.Temp
            );
        }
    }
}
