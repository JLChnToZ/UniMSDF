using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace UniMSDF.MSDFGenCSharp {

    /// <summary>
    /// Main API for generating signed distance fields from shape data.
    /// </summary>
    public static class MsdfGen {
        // ── New primary API (SDFTransformation) ────────────────────────────────────

        /// <summary>Generates a single-channel SDF.</summary>
        public static void GenerateSDF(NativeFloatBitmap output, Shape shape, SDFTransformation transformation, SDFGeneratorConfig? config = null) {
            if (output.channels != 1) throw new System.ArgumentException("SDF output must have exactly 1 channel.", nameof(output));
            if (!config.HasValue || config.Value.overlapSupport)
                GenerateDistanceField<OverlappingContourCombiner<TrueDistanceSelector, float>, TrueDistanceSelector, float, SDFPixelWriter>(
                    output, shape, transformation);
            else
                GenerateDistanceField<SimpleContourCombiner<TrueDistanceSelector, float>, TrueDistanceSelector, float, SDFPixelWriter>(
                    output, shape, transformation);
        }

        /// <summary>Generates a single-channel perpendicular SDF.</summary>
        public static void GeneratePSDF(NativeFloatBitmap output, Shape shape, SDFTransformation transformation, SDFGeneratorConfig? config = null) {
            if (output.channels != 1) throw new System.ArgumentException("PSDF output must have exactly 1 channel.", nameof(output));
            if (!config.HasValue || config.Value.overlapSupport)
                GenerateDistanceField<OverlappingContourCombiner<PerpendicularDistanceSelector, float>, PerpendicularDistanceSelector, float, SDFPixelWriter>(
                    output, shape, transformation);
            else
                GenerateDistanceField<SimpleContourCombiner<PerpendicularDistanceSelector, float>, PerpendicularDistanceSelector, float, SDFPixelWriter>(
                    output, shape, transformation);
        }

        /// <summary>Generates a multi-channel SDF. Edge colors must be assigned first.</summary>
        public static void GenerateMSDF(NativeFloatBitmap output, Shape shape, SDFTransformation transformation, MSDFGeneratorConfig? config = null) {
            if (output.channels != 3) throw new System.ArgumentException("MSDF output must have exactly 3 channels.", nameof(output));
            if (!config.HasValue || config.Value.overlapSupport)
                GenerateDistanceField<OverlappingContourCombiner<MultiDistanceSelector, float3>, MultiDistanceSelector, float3, MSDFPixelWriter>(
                    output, shape, transformation);
            else
                GenerateDistanceField<SimpleContourCombiner<MultiDistanceSelector, float3>, MultiDistanceSelector, float3, MSDFPixelWriter>(
                    output, shape, transformation);
            MsdfErrorCorrection.ApplyToShape(ref output, shape, transformation, config);
        }

        /// <summary>Generates a multi-channel SDF with true distance in alpha. Edge colors must be assigned first.</summary>
        public static void GenerateMTSDF(NativeFloatBitmap output, Shape shape, SDFTransformation transformation, MSDFGeneratorConfig? config = null) {
            if (output.channels != 4) throw new System.ArgumentException("MTSDF output must have exactly 4 channels.", nameof(output));
            if (!config.HasValue || config.Value.overlapSupport)
                GenerateDistanceField<OverlappingContourCombiner<MultiAndTrueDistanceSelector, float4>, MultiAndTrueDistanceSelector, float4, MTSDFPixelWriter>(
                    output, shape, transformation);
            else
                GenerateDistanceField<SimpleContourCombiner<MultiAndTrueDistanceSelector, float4>, MultiAndTrueDistanceSelector, float4, MTSDFPixelWriter>(
                    output, shape, transformation);
            MsdfErrorCorrection.ApplyToShape(ref output, shape, transformation, config);
        }

        // ── Legacy API (Range + scale + translate) ─────────────────────────────────

        /// <summary>Generates a conventional single-channel signed distance field into <paramref name="output"/>.</summary>
        public static void GenerateSDF(NativeFloatBitmap output, Shape shape, Range range, float2 scale, float2 translate, SDFGeneratorConfig? config = null) {
            var transformation = new SDFTransformation(new Projection(scale, translate), range);
            GenerateSDF(output, shape, transformation, config);
        }

        /// <summary>Generates a single-channel signed perpendicular distance field into <paramref name="output"/>.</summary>
        public static void GeneratePSDF(NativeFloatBitmap output, Shape shape, Range range, float2 scale, float2 translate, SDFGeneratorConfig? config = null) {
            var transformation = new SDFTransformation(new Projection(scale, translate), range);
            GeneratePSDF(output, shape, transformation, config);
        }

        /// <summary>Generates a multi-channel signed distance field into <paramref name="output"/>.</summary>
        public static void GenerateMSDF(NativeFloatBitmap output, Shape shape, Range range, float2 scale, float2 translate, MSDFGeneratorConfig? config = null) {
            var transformation = new SDFTransformation(new Projection(scale, translate), range);
            var mappedConfig = config ?? MSDFGeneratorConfig.Default;
            GenerateColor(in shape, in mappedConfig);
            GenerateMSDF(output, shape, transformation, mappedConfig);
        }

        /// <summary>Generates a multi-channel signed distance field with true distance in alpha.</summary>
        public static void GenerateMTSDF(NativeFloatBitmap output, Shape shape, Range range, float2 scale, float2 translate, MSDFGeneratorConfig? config = null) {
            var transformation = new SDFTransformation(new Projection(scale, translate), range);
            var mappedConfig = config ?? MSDFGeneratorConfig.Default;
            GenerateColor(in shape, in mappedConfig);
            GenerateMTSDF(output, shape, transformation, mappedConfig);
        }

        // ── Convenience factory overloads ──────────────────────────────────────────

        /// <summary>Generates an SDF and returns the result as a new <see cref="NativeFloatBitmap"/>. Caller must dispose.</summary>
        public static NativeFloatBitmap GenerateSDF(Shape shape, int width, int height, Range range, float2 scale, float2 translate, Allocator allocator = Allocator.Temp, SDFGeneratorConfig? config = null) {
            var output = new NativeFloatBitmap(width, height, 1, allocator);
            try {
                GenerateSDF(output, shape, range, scale, translate, config);
                return output;
            } catch {
                output.Dispose();
                throw;
            }
        }

        /// <summary>Generates a PSDF and returns the result as a new <see cref="NativeFloatBitmap"/>. Caller must dispose.</summary>
        public static NativeFloatBitmap GeneratePSDF(Shape shape, int width, int height, Range range, float2 scale, float2 translate, Allocator allocator = Allocator.Temp, SDFGeneratorConfig? config = null) {
            var output = new NativeFloatBitmap(width, height, 1, allocator);
            try {
                GeneratePSDF(output, shape, range, scale, translate, config);
                return output;
            } catch {
                output.Dispose();
                throw;
            }
        }

        /// <summary>Generates an MSDF and returns the result as a new <see cref="NativeFloatBitmap"/>. Caller must dispose.</summary>
        public static NativeFloatBitmap GenerateMSDF(Shape shape, int width, int height, Range range, float2 scale, float2 translate, Allocator allocator = Allocator.Temp, MSDFGeneratorConfig? config = null) {
            var output = new NativeFloatBitmap(width, height, 3, allocator);
            var mappedConfig = config ?? MSDFGeneratorConfig.Default;
            try {
                GenerateMSDF(output, shape, range, scale, translate, mappedConfig);
                return output;
            } catch {
                output.Dispose();
                throw;
            }
        }

        /// <summary>Generates an MTSDF and returns the result as a new <see cref="NativeFloatBitmap"/>. Caller must dispose.</summary>
        public static NativeFloatBitmap GenerateMTSDF(Shape shape, int width, int height, Range range, float2 scale, float2 translate, Allocator allocator = Allocator.Temp, MSDFGeneratorConfig? config = null) {
            var output = new NativeFloatBitmap(width, height, 4, allocator);
            var mappedConfig = config ?? MSDFGeneratorConfig.Default;
            try {
                GenerateMTSDF(output, shape, range, scale, translate, mappedConfig);
                return output;
            } catch {
                output.Dispose();
                throw;
            }
        }

        // ── Async Schedule API (returns JobHandle) ────────────────────────────────

        /// <summary>
        /// Schedules parallel SDF generation. Returns a <see cref="JobHandle"/> that completes when the bitmap is ready.
        /// </summary>
        public static JobHandle ScheduleGenerateSDF(NativeFloatBitmap output, Shape shape, SDFTransformation transformation, SDFGeneratorConfig? config = null, JobHandle dependsOn = default) {
            if (output.channels != 1) throw new System.ArgumentException("SDF output must have exactly 1 channel.", nameof(output));
            bool overlap = !config.HasValue || config.Value.overlapSupport;
            if (overlap)
                return new MsdfGenerateJob<OverlappingContourCombiner<TrueDistanceSelector, float>, TrueDistanceSelector, float, SDFPixelWriter>(
                    shape, output.data, output.width, output.height, output.channels, transformation
                ).Schedule(output.height, 1, dependsOn);
            return new MsdfGenerateJob<SimpleContourCombiner<TrueDistanceSelector, float>, TrueDistanceSelector, float, SDFPixelWriter>(
                shape, output.data, output.width, output.height, output.channels, transformation
            ).Schedule(output.height, 1, dependsOn);
        }

        /// <summary>
        /// Schedules parallel PSDF generation. Returns a <see cref="JobHandle"/> that completes when the bitmap is ready.
        /// </summary>
        public static JobHandle ScheduleGeneratePSDF(NativeFloatBitmap output, Shape shape, SDFTransformation transformation, SDFGeneratorConfig? config = null, JobHandle dependsOn = default) {
            if (output.channels != 1) throw new System.ArgumentException("PSDF output must have exactly 1 channel.", nameof(output));
            bool overlap = !config.HasValue || config.Value.overlapSupport;
            if (overlap)
                return new MsdfGenerateJob<OverlappingContourCombiner<PerpendicularDistanceSelector, float>, PerpendicularDistanceSelector, float, SDFPixelWriter>(
                    shape, output.data, output.width, output.height, output.channels, transformation
                ).Schedule(output.height, 1, dependsOn);
            return new MsdfGenerateJob<SimpleContourCombiner<PerpendicularDistanceSelector, float>, PerpendicularDistanceSelector, float, SDFPixelWriter>(
                shape, output.data, output.width, output.height, output.channels, transformation
            ).Schedule(output.height, 1, dependsOn);
        }

        /// <summary>
        /// Schedules parallel MSDF generation followed by error correction.
        /// Returns a <see cref="JobHandle"/> that completes when the bitmap is ready.
        /// The shape and its nested containers must remain alive and must not be accessed
        /// by other work until the returned handle completes. Any prior work using the
        /// shape must be included in <paramref name="dependsOn"/>.
        /// </summary>
        public static JobHandle ScheduleGenerateMSDF(NativeFloatBitmap output, Shape shape, SDFTransformation transformation, MSDFGeneratorConfig? config = null, JobHandle dependsOn = default) {
            if (output.channels != 3) throw new System.ArgumentException("MSDF output must have exactly 3 channels.", nameof(output));
            var mappedConfig = config ?? MSDFGeneratorConfig.Default;
            dependsOn = GenerateColorJob(in shape, in mappedConfig, dependsOn);
            if (mappedConfig.overlapSupport)
                dependsOn = new MsdfGenerateJob<OverlappingContourCombiner<MultiDistanceSelector, float3>, MultiDistanceSelector, float3, MSDFPixelWriter>(
                    shape, output.data, output.width, output.height, output.channels, transformation
                ).Schedule(output.height, 1, dependsOn);
            else
                dependsOn = new MsdfGenerateJob<SimpleContourCombiner<MultiDistanceSelector, float3>, MultiDistanceSelector, float3, MSDFPixelWriter>(
                    shape, output.data, output.width, output.height, output.channels, transformation
                ).Schedule(output.height, 1, dependsOn);
            return new MsdfErrorCorrectionJob(
                shape, output.data, output.width, output.height,
                output.channels, transformation, mappedConfig
            ).Schedule(dependsOn);
        }

        /// <summary>
        /// Schedules parallel MTSDF generation followed by error correction.
        /// Returns a <see cref="JobHandle"/> that completes when the bitmap is ready.
        /// The shape and its nested containers must remain alive and must not be accessed
        /// by other work until the returned handle completes. Any prior work using the
        /// shape must be included in <paramref name="dependsOn"/>.
        /// </summary>
        public static JobHandle ScheduleGenerateMTSDF(NativeFloatBitmap output, Shape shape, SDFTransformation transformation, MSDFGeneratorConfig? config = null, JobHandle dependsOn = default) {
            if (output.channels != 4) throw new System.ArgumentException("MTSDF output must have exactly 4 channels.", nameof(output));
            var mappedConfig = config ?? MSDFGeneratorConfig.Default;
            dependsOn = GenerateColorJob(in shape, in mappedConfig, dependsOn);
            if (mappedConfig.overlapSupport)
                dependsOn = new MsdfGenerateJob<OverlappingContourCombiner<MultiAndTrueDistanceSelector, float4>, MultiAndTrueDistanceSelector, float4, MTSDFPixelWriter>(
                    shape, output.data, output.width, output.height, output.channels, transformation
                ).Schedule(output.height, 1, dependsOn);
            else
                dependsOn = new MsdfGenerateJob<SimpleContourCombiner<MultiAndTrueDistanceSelector, float4>, MultiAndTrueDistanceSelector, float4, MTSDFPixelWriter>(
                    shape, output.data, output.width, output.height, output.channels, transformation
                ).Schedule(output.height, 1, dependsOn);
            return new MsdfErrorCorrectionJob(
                shape, output.data, output.width, output.height,
                output.channels, transformation, mappedConfig
            ).Schedule(dependsOn);
        }

        private static void GenerateColor(in Shape shape, in MSDFGeneratorConfig config) {
            switch (config.edgeColoring) {
                case EdgeColoringStrategy.Simple:
                    EdgeColoring.EdgeColoringSimple(in shape, config.edgeColoringAngleThreshold, config.edgeColoringSeed);
                    break;
                case EdgeColoringStrategy.ByDistance:
                    EdgeColoring.EdgeColoringByDistance(in shape, config.edgeColoringAngleThreshold, config.edgeColoringSeed);
                    break;
                case EdgeColoringStrategy.InkTrap:
                    EdgeColoring.EdgeColoringInkTrap(in shape, config.edgeColoringAngleThreshold, config.edgeColoringSeed);
                    break;
            }
        }

        private static JobHandle GenerateColorJob(in Shape shape, in MSDFGeneratorConfig config, JobHandle dependsOn) => config.edgeColoring switch {
            EdgeColoringStrategy.Simple => new EdgeColoringSimpleJob(shape, config.edgeColoringAngleThreshold, config.edgeColoringSeed).Schedule(dependsOn),
            EdgeColoringStrategy.ByDistance => new EdgeColoringByDistanceJob(shape, config.edgeColoringAngleThreshold, config.edgeColoringSeed).Schedule(dependsOn),
            EdgeColoringStrategy.InkTrap => new EdgeColoringInkTrapJob(shape, config.edgeColoringAngleThreshold, config.edgeColoringSeed).Schedule(dependsOn),
            _ => dependsOn,
        };

        // ── Generic boustrophedon distance field generator ─────────────────────────

        private static void GenerateDistanceField<TCombiner, TSelector, TDist, TWriter>(
            NativeFloatBitmap output, in Shape shape, in SDFTransformation transformation)
            where TCombiner : unmanaged, IContourCombiner<TSelector, TDist>
            where TSelector : unmanaged, IEdgeSelector<TSelector, TDist>
            where TWriter : unmanaged, IPixelWriter<TDist> 
            where TDist : unmanaged {
            using var finder = new ShapeDistanceFinder<TCombiner, TSelector, TDist>(in shape);
            TWriter writer = default;
            bool invY = shape.inverseYAxis;
            int width = output.width;
            int height = output.height;
            int xDir = 1;
            for (int y = 0; y < height; y++) {
                int physRow = invY ? height - 1 - y : y;
                int x = xDir < 0 ? width - 1 : 0;
                for (int col = 0; col < width; col++) {
                    var p = transformation.Unproject(float2(x + 0.5f, y + 0.5f));
                    writer.Write(output, x, physRow, finder.Distance(p), transformation.distanceMapping);
                    x += xDir;
                }
                xDir = -xDir;
            }
        }
    }
}

