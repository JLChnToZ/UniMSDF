using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using UnityEngine;
using UnityEngine.Pool;
using UnityEngine.Experimental.Rendering;
using Unity.Mathematics;
using Unity.Collections;
using UniMSDF.MSDFGenCSharp;

using static Unity.Mathematics.math;

namespace UniMSDF {
    
    public static class MSDFGenerator {
        public static Texture2D Generate(GeneratorConfig config, string svgData) =>
            GenerateWithLayout(config, svgData).texture;

        public static MSDFGenerationResult GenerateWithLayout(GeneratorConfig config, string svgData) {
            ValidateConfig(config);
            using var shape = SVGToShapeConverter.Convert(svgData, out var originalSize, Allocator.TempJob);
            if (!all(isfinite(originalSize)) || !all(originalSize > 0f))
                throw new InvalidOperationException("SVG does not define a valid positive size. Provide width/height or a valid viewBox.");

            float2 scaledSize = originalSize * config.scale;
            var sourceTextureSize = new Vector2Int(
                Mathf.CeilToInt(scaledSize.x),
                Mathf.CeilToInt(scaledSize.y));
            if (sourceTextureSize.x <= 0 || sourceTextureSize.y <= 0)
                throw new InvalidOperationException("Resolved texture size must be greater than 0.");

            switch (config.powerOfTwoStrategy) {
                case PowerOfTwoStrategy.NextWithPadding:
                    sourceTextureSize.x = Mathf.NextPowerOfTwo(sourceTextureSize.x);
                    sourceTextureSize.y = Mathf.NextPowerOfTwo(sourceTextureSize.y);
                    break;
                case PowerOfTwoStrategy.NextStretch:
                    sourceTextureSize.x = Mathf.NextPowerOfTwo(sourceTextureSize.x);
                    sourceTextureSize.y = Mathf.NextPowerOfTwo(sourceTextureSize.y);
                    // Applied when constructing the base projection below.
                    break;
            }
            if (sourceTextureSize.x > SystemInfo.maxTextureSize || sourceTextureSize.y > SystemInfo.maxTextureSize)
                throw new InvalidOperationException(
                    $"Resolved texture size {sourceTextureSize.x}x{sourceTextureSize.y} exceeds this platform's maximum of {SystemInfo.maxTextureSize}.");
            var textureSize = ResolveOutputSize(
                sourceTextureSize, config.maxTextureSize, config.powerOfTwoStrategy);
            float2 outputScaleVector = new float2(textureSize.x, textureSize.y) /
                new float2(sourceTextureSize.x, sourceTextureSize.y);
            float outputScale = cmin(outputScaleVector);
            float2 imageScale = config.powerOfTwoStrategy == PowerOfTwoStrategy.NextStretch ?
                new float2(sourceTextureSize.x, sourceTextureSize.y) / originalSize :
                float2(config.scale);
            var baseProjection = new Projection(
                imageScale,
                config.powerOfTwoStrategy == PowerOfTwoStrategy.NextWithPadding ?
                    0.5f * (new float2(sourceTextureSize.x, sourceTextureSize.y) - scaledSize) :
                    float2(0));
            Rect viewportRect = new Rect(
                baseProjection.translate.x * textureSize.x / sourceTextureSize.x,
                baseProjection.translate.y * textureSize.y / sourceTextureSize.y,
                originalSize.x * imageScale.x * textureSize.x / sourceTextureSize.x,
                originalSize.y * imageScale.y * textureSize.y / sourceTextureSize.y);
            ClampRectToTexture(ref viewportRect, textureSize);
            var baseTextureSize = textureSize;
            SDFMipFilter mipmapFilter = config.mipmapFilter == SDFMipFilter.None && config.mipmap ?
                SDFMipFilter.Box : config.mipmapFilter;
            var graphicsFormat = GraphicsFormatUtility.GetLinearFormat(config.graphicsFormat);
            MSDFBitmapPacker.ValidateFormat(graphicsFormat, RequiredChannelCount(config.sdfType));
            if (graphicsFormat == GraphicsFormat.R16G16B16_UNorm) {
                Debug.LogWarning("UniMSDF: RGB48 is not portable for GPU sampling; generating RGBA64 instead.");
                graphicsFormat = GraphicsFormat.R16G16B16A16_UNorm;
            }
            bool generateMipmaps = mipmapFilter != SDFMipFilter.None;
            bool ignoreMipmapLimit = generateMipmaps && config.ignoreMipmapLimit;
            string mipmapLimitGroup = generateMipmaps ? config.mipmapLimitGroup ?? "" : "";
            int mipCount = generateMipmaps ? Texture.GenerateAllMips : 1;
            TextureCreationFlags flags = generateMipmaps ? TextureCreationFlags.MipChain : TextureCreationFlags.None;
            if (ignoreMipmapLimit)
                flags |= TextureCreationFlags.IgnoreMipmapLimit;
            Texture2D texture;
            // Unity can upload RGB24 on GPUs that cannot sample its GraphicsFormat directly.
            if (graphicsFormat == GraphicsFormatUtility.GetGraphicsFormat(TextureFormat.RGB24, false)) {
                texture = new Texture2D(
                    textureSize.x, textureSize.y, TextureFormat.RGB24, mipCount, true, false,
                    ignoreMipmapLimit, mipmapLimitGroup);
            } else {
                texture = new Texture2D(
                    textureSize.x,
                    textureSize.y,
                    graphicsFormat,
                    mipCount,
                    mipmapLimitGroup,
                    flags);
            }
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Bilinear;
            try {
                int mipLevel = 0;
                while (true) {
                    bool resizingBase = mipLevel == 0 &&
                        (textureSize != sourceTextureSize);
                    bool filteringMip = mipLevel > 0 && mipmapFilter != SDFMipFilter.None;
                    var generationSize = resizingBase ?
                        sourceTextureSize :
                        filteringMip ?
                            new Vector2Int(
                                max(1, texture.width >> (mipLevel - 1)),
                                max(1, texture.height >> (mipLevel - 1))) :
                            textureSize;
                    float2 mipFactor = new float2(
                        (float)generationSize.x / sourceTextureSize.x,
                        (float)generationSize.y / sourceTextureSize.y);
                    var projection = new Projection(
                        baseProjection.scale * mipFactor,
                        baseProjection.translate * mipFactor);
                    var transformation = new SDFTransformation(projection, config.distanceRange);
                    using var bmp = new NativeFloatBitmap(
                        generationSize.x,
                        generationSize.y,
                        RequiredChannelCount(config.sdfType),
                        Allocator.TempJob
                    );
                    switch (config.sdfType) {
                        case SDFType.SDF: MsdfGen.ScheduleGenerateSDF(bmp, shape, transformation, config.ToSdfConfig()).Complete(); break;
                        case SDFType.PSDF: MsdfGen.ScheduleGeneratePSDF(bmp, shape, transformation, config.ToSdfConfig()).Complete(); break;
                        case SDFType.MSDF: MsdfGen.ScheduleGenerateMSDF(bmp, shape, transformation, config.ToMsdfConfig(config.edgeColoringSeed)).Complete(); break;
                        case SDFType.MTSDF: MsdfGen.ScheduleGenerateMTSDF(bmp, shape, transformation, config.ToMsdfConfig(config.edgeColoringSeed)).Complete(); break;
                    }
                    NativeFloatBitmap resized = default;
                    bool ownsResized = false;
                    try {
                        NativeFloatBitmap pixels = bmp;
                        if (resizingBase) {
                            resized = MSDFBitmapPacker.Resize(
                                bmp, textureSize.x, textureSize.y, config.resizeAlgorithm);
                            pixels = resized;
                            ownsResized = true;
                        } else if (filteringMip) {
                            resized = MSDFBitmapPacker.ResizeMip(
                                bmp, textureSize.x, textureSize.y, mipmapFilter);
                            pixels = resized;
                            ownsResized = true;
                        }
                        MSDFBitmapPacker.SetPixels(texture, pixels, mipLevel);
                    } finally {
                        if (ownsResized) resized.Dispose();
                    }
                    if (mipmapFilter == SDFMipFilter.None || mipLevel + 1 >= texture.mipmapCount) break;
                    textureSize.x = max(1, textureSize.x >> 1);
                    textureSize.y = max(1, textureSize.y >> 1);
                    ++mipLevel;
                }
                texture.Apply(false, false);
                return new MSDFGenerationResult(
                    texture, originalSize, baseTextureSize, viewportRect, outputScale);
            } catch {
                DestroyImmediate(texture);
                throw;
            }
        }

        public static int RequiredChannelCount(SDFType type) => type switch {
            SDFType.SDF or SDFType.PSDF => 1,
            SDFType.MSDF => 3,
            SDFType.MTSDF => 4,
            _ => throw new ArgumentOutOfRangeException(nameof(type)),
        };

        private static void ValidateConfig(GeneratorConfig config) {
            if (config == null) throw new ArgumentNullException(nameof(config));
            if (!isfinite(config.scale) || config.scale <= 0f)
                throw new ArgumentOutOfRangeException(nameof(config.scale), "Scale must be finite and greater than 0.");
            if (!isfinite(config.distanceRange.lower) || !isfinite(config.distanceRange.upper) ||
                config.distanceRange.upper <= config.distanceRange.lower)
                throw new ArgumentOutOfRangeException(nameof(config.distanceRange), "Distance range must be finite and have upper > lower.");
            if (!isfinite(config.edgeColoringAngleThreshold))
                throw new ArgumentOutOfRangeException(nameof(config.edgeColoringAngleThreshold));
            if (config.maxTextureSize < 0)
                throw new ArgumentOutOfRangeException(
                    nameof(config.maxTextureSize), "Maximum texture size cannot be negative.");
            if (!Enum.IsDefined(typeof(SDFMipFilter), config.mipmapFilter))
                throw new ArgumentOutOfRangeException(nameof(config.mipmapFilter));
        }

        private static Vector2Int ResolveOutputSize(
            Vector2Int sourceSize,
            int maxTextureSize,
            PowerOfTwoStrategy powerOfTwoStrategy) {
            if (maxTextureSize <= 0 ||
                (sourceSize.x <= maxTextureSize && sourceSize.y <= maxTextureSize))
                return sourceSize;
            float factor = min(1f, (float)maxTextureSize / max(sourceSize.x, sourceSize.y));
            int2 outputSize = max(1, (int2)floor(factor * new float2(sourceSize.x, sourceSize.y)));
            if (powerOfTwoStrategy != PowerOfTwoStrategy.None) {
                outputSize = int2(
                    PreviousPowerOfTwo(min(outputSize.x, maxTextureSize)),
                    PreviousPowerOfTwo(min(outputSize.y, maxTextureSize)));
            }
            return new Vector2Int(outputSize.x, outputSize.y);
        }

        private static int PreviousPowerOfTwo(int value) {
            value = max(1, value);
            int result = Mathf.NextPowerOfTwo(value);
            return result > value ? result >> 1 : result;
        }

        private static void ClampRectToTexture(ref Rect rect, Vector2Int textureSize) {
            float2 lower = clamp(float2(rect.xMin, rect.yMin), 0f,
                float2(textureSize.x, textureSize.y));
            float2 upper = clamp(float2(rect.xMax, rect.yMax), lower,
                float2(textureSize.x, textureSize.y));
            float2 size = upper - lower;
            rect = new Rect(lower.x, lower.y, size.x, size.y);
        }

        private static void DestroyImmediate(Texture2D texture) => UnityEngine.Object.DestroyImmediate(texture);
    }

    public enum PowerOfTwoStrategy {
        None,
        NextWithPadding,
        NextStretch,
    }

    public enum SDFType {
        SDF,
        PSDF,
        MSDF,
        MTSDF,
    }

    public enum MSDFResizeAlgorithm {
        Bilinear,
        Mitchell,
    }

    public enum SDFMipFilter {
        None,
        Box,
        Kaiser,
    }

    public readonly struct MSDFGenerationResult {
        public readonly Texture2D texture;
        public readonly float2 originalViewportSize;
        public readonly Vector2Int textureSize;
        public readonly Rect viewportRect;
        public readonly float outputScale;

        public MSDFGenerationResult(
            Texture2D texture,
            float2 originalViewportSize,
            Vector2Int textureSize,
            Rect viewportRect,
            float outputScale) {
            this.texture = texture;
            this.originalViewportSize = originalViewportSize;
            this.textureSize = textureSize;
            this.viewportRect = viewportRect;
            this.outputScale = outputScale;
        }
    }

    public class GeneratorConfig {
        public SDFType sdfType;
        public GraphicsFormat graphicsFormat;
        public float scale;
        /// <summary>Signed distances, in shape coordinates, mapped to normalized texture values.</summary>
        public UniMSDF.MSDFGenCSharp.Range distanceRange = new UniMSDF.MSDFGenCSharp.Range(4f);
        public SDFMipFilter mipmapFilter;
        // Retained for callers compiled against the earlier boolean mipmap setting.
        public bool mipmap;
        public bool ignoreMipmapLimit;
        public string mipmapLimitGroup = "";
        public int maxTextureSize;
        public MSDFResizeAlgorithm resizeAlgorithm = MSDFResizeAlgorithm.Mitchell;
        public PowerOfTwoStrategy powerOfTwoStrategy;
        public bool overlapSupport;
        public ErrorCorrectionConfig errorCorrection;
        public EdgeColoringStrategy edgeColoring;
        public float edgeColoringAngleThreshold;
        public ulong edgeColoringSeed;

        internal MSDFGeneratorConfig ToMsdfConfig(ulong seed) => new MSDFGeneratorConfig(
            overlapSupport,
            errorCorrection,
            edgeColoring,
            edgeColoringAngleThreshold,
            seed
        );

        internal SDFGeneratorConfig ToSdfConfig() => new SDFGeneratorConfig(overlapSupport);
    }
}