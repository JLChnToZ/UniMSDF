using NUnit.Framework;
using UniMSDF.MSDFGenCSharp;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.TestTools;
using DistanceRange = UniMSDF.MSDFGenCSharp.Range;

namespace UniMSDF.Tests {
    public sealed class MSDFGeneratorTests {
        private const string Svg =
            "<svg xmlns='http://www.w3.org/2000/svg' width='8' height='8'>" +
            "<path d='M1 1H7V7H1Z'/></svg>";

        [TestCase(SDFType.SDF)]
        [TestCase(SDFType.PSDF)]
        [TestCase(SDFType.MSDF)]
        [TestCase(SDFType.MTSDF)]
        public void Generate_ProducesFiniteLinearTexture(SDFType type) {
            Texture2D texture = MSDFGenerator.Generate(CreateConfig(type), Svg);
            try {
                Assert.That(texture.width, Is.EqualTo(8));
                Assert.That(texture.height, Is.EqualTo(8));
                Assert.That(texture.mipmapCount, Is.EqualTo(1));
                Assert.That(texture.graphicsFormat, Is.EqualTo(GraphicsFormat.R8G8B8A8_UNorm));

                foreach (Color pixel in texture.GetPixels()) {
                    Assert.That(float.IsFinite(pixel.r), Is.True);
                    Assert.That(float.IsFinite(pixel.g), Is.True);
                    Assert.That(float.IsFinite(pixel.b), Is.True);
                    Assert.That(float.IsFinite(pixel.a), Is.True);
                    Assert.That(pixel.r, Is.InRange(0f, 1f));
                    Assert.That(pixel.g, Is.InRange(0f, 1f));
                    Assert.That(pixel.b, Is.InRange(0f, 1f));
                    Assert.That(pixel.a, Is.InRange(0f, 1f));
                }
            } finally {
                Object.DestroyImmediate(texture);
            }
        }

        [TestCase(SDFMipFilter.Box)]
        [TestCase(SDFMipFilter.Kaiser)]
        public void Generate_CreatesFilteredMipsAtExpectedDimensions(SDFMipFilter filter) {
            GeneratorConfig config = CreateConfig(SDFType.MSDF);
            config.mipmapFilter = filter;

            Texture2D texture = MSDFGenerator.Generate(config, Svg);
            try {
                Assert.That(texture.mipmapCount, Is.EqualTo(4));
                for (int mip = 0; mip < texture.mipmapCount; ++mip) {
                    int expected = Mathf.Max(1, 8 >> mip);
                    Assert.That(texture.GetPixelData<byte>(mip).Length,
                        Is.EqualTo(expected * expected * 4));
                }
            } finally {
                Object.DestroyImmediate(texture);
            }
        }

        [TestCase(TextureFormat.RGB24, false)]
        [TestCase(TextureFormat.RGB24, true)]
        [TestCase(TextureFormat.RGBA32, false)]
        [TestCase(TextureFormat.RGBA32, true)]
        public void Generate_AppliesMipmapLimitSettings(TextureFormat format, bool ignoreLimit) {
            const string missingGroup = "UniMSDF-test-missing-group";
            Assert.That(TextureMipmapLimitGroups.HasGroup(missingGroup), Is.False);
            GeneratorConfig config = CreateConfig(SDFType.MSDF);
            config.graphicsFormat = GraphicsFormatUtility.GetGraphicsFormat(format, false);
            config.mipmapFilter = SDFMipFilter.Box;
            config.ignoreMipmapLimit = ignoreLimit;
            config.mipmapLimitGroup = missingGroup;

            Texture2D texture = MSDFGenerator.Generate(config, Svg);
            try {
                Assert.That(texture.format, Is.EqualTo(format));
                Assert.That(texture.ignoreMipmapLimit, Is.EqualTo(ignoreLimit));
                Assert.That(texture.mipmapLimitGroup, Is.EqualTo(missingGroup));
                Assert.That(texture.mipmapCount, Is.EqualTo(4));
                Assert.That(texture.GetPixelData<byte>(3).Length,
                    Is.EqualTo(format == TextureFormat.RGB24 ? 3 : 4));
                Assert.That(texture.streamingMipmaps, Is.False);
            } finally {
                Object.DestroyImmediate(texture);
            }
        }

        [Test]
        public void Generate_DisabledMipmapsDoNotApplySavedLimitSettings() {
            GeneratorConfig config = CreateConfig(SDFType.SDF);
            config.ignoreMipmapLimit = true;
            config.mipmapLimitGroup = "UniMSDF-test-missing-group";

            Texture2D texture = MSDFGenerator.Generate(config, Svg);
            try {
                Assert.That(texture.mipmapCount, Is.EqualTo(1));
                Assert.That(texture.ignoreMipmapLimit, Is.False);
                Assert.That(texture.mipmapLimitGroup, Is.Empty);
            } finally {
                Object.DestroyImmediate(texture);
            }
        }

        [TestCase(TextureFormat.RGB24, TextureFormat.RGB24, 3)]
        [TestCase(TextureFormat.RGB48, TextureFormat.RGBA64, 8)]
        public void Generate_MsdfUsesGpuSafeStorageWithMipmaps(
            TextureFormat format, TextureFormat expectedFormat,
            int bytesPerPixel) {
            GeneratorConfig config = CreateConfig(SDFType.MSDF);
            config.graphicsFormat = GraphicsFormatUtility.GetGraphicsFormat(format, false);
            config.mipmapFilter = SDFMipFilter.Box;

            if (format == TextureFormat.RGB48)
                LogAssert.Expect(LogType.Warning, "UniMSDF: RGB48 is not portable for GPU sampling; generating RGBA64 instead.");
            Texture2D texture = MSDFGenerator.Generate(config, Svg);
            try {
                Assert.That(texture.format, Is.EqualTo(expectedFormat));
                Assert.That(texture.mipmapCount, Is.EqualTo(4));
                for (int mip = 0; mip < texture.mipmapCount; ++mip) {
                    int size = Mathf.Max(1, 8 >> mip);
                    Assert.That(texture.GetPixelData<byte>(mip).Length,
                        Is.EqualTo(size * size * bytesPerPixel));
                }
            } finally {
                Object.DestroyImmediate(texture);
            }
        }

        [TestCase(SDFType.SDF)]
        [TestCase(SDFType.PSDF)]
        [TestCase(SDFType.MSDF)]
        public void Generate_Rgb48RequestPreservesChannelsWhenSampled(SDFType type) {
            if (!SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBFloat))
                Assert.Ignore("Floating-point render textures are unavailable.");
            GeneratorConfig config = CreateConfig(type);
            config.graphicsFormat = GraphicsFormatUtility.GetGraphicsFormat(TextureFormat.RGB48, false);
            config.mipmapFilter = SDFMipFilter.Box;
            LogAssert.Expect(LogType.Warning, "UniMSDF: RGB48 is not portable for GPU sampling; generating RGBA64 instead.");
            Texture2D texture = MSDFGenerator.Generate(config, Svg);
            var renderTexture = RenderTexture.GetTemporary(
                texture.width, texture.height, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var previous = RenderTexture.active;
            var readable = new Texture2D(texture.width, texture.height, TextureFormat.RGBAFloat, false, true);
            try {
                Assert.That(texture.format, Is.EqualTo(TextureFormat.RGBA64));
                Assert.That(texture.mipmapCount, Is.EqualTo(4));
                for (int mip = 0; mip < texture.mipmapCount; ++mip) {
                    var pixels = texture.GetPixelData<ushort>(mip);
                    for (int i = 0; i < pixels.Length; i += 4) {
                        if (type != SDFType.MSDF) {
                            Assert.That(pixels[i + 1], Is.EqualTo(pixels[i]));
                            Assert.That(pixels[i + 2], Is.EqualTo(pixels[i]));
                            Assert.That(pixels[i + 3], Is.EqualTo(pixels[i]));
                        } else {
                            Assert.That(pixels[i + 3], Is.EqualTo(65535));
                        }
                    }
                }
                texture.filterMode = FilterMode.Point;
                Graphics.Blit(texture, renderTexture);
                RenderTexture.active = renderTexture;
                readable.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
                readable.Apply();
                var gpu = readable.GetPixels();
                var cpu = texture.GetPixels();
                for (int i = 0; i < gpu.Length; ++i) {
                    Assert.That(gpu[i].r, Is.EqualTo(cpu[i].r).Within(0.0001f), $"Red pixel {i}");
                    Assert.That(gpu[i].g, Is.EqualTo(cpu[i].g).Within(0.0001f), $"Green pixel {i}");
                    Assert.That(gpu[i].b, Is.EqualTo(cpu[i].b).Within(0.0001f), $"Blue pixel {i}");
                    Assert.That(gpu[i].a, Is.EqualTo(cpu[i].a).Within(0.0001f), $"Alpha pixel {i}");
                }
            } finally {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(renderTexture);
                Object.DestroyImmediate(readable);
                Object.DestroyImmediate(texture);
            }
        }

        [TestCase(SDFType.MSDF, EdgeColoringStrategy.Simple, false)]
        [TestCase(SDFType.MSDF, EdgeColoringStrategy.ByDistance, false)]
        [TestCase(SDFType.MSDF, EdgeColoringStrategy.InkTrap, false)]
        [TestCase(SDFType.MTSDF, EdgeColoringStrategy.Simple, false)]
        [TestCase(SDFType.MTSDF, EdgeColoringStrategy.ByDistance, false)]
        [TestCase(SDFType.MTSDF, EdgeColoringStrategy.InkTrap, false)]
        [TestCase(SDFType.MSDF, EdgeColoringStrategy.Simple, true)]
        [TestCase(SDFType.MSDF, EdgeColoringStrategy.ByDistance, true)]
        [TestCase(SDFType.MSDF, EdgeColoringStrategy.InkTrap, true)]
        public void ScheduleGenerate_ColoringJobsMatchSynchronousGeneration(
            SDFType type,
            EdgeColoringStrategy strategy,
            bool splitEdges) {
            const string teardrop =
                "<svg xmlns='http://www.w3.org/2000/svg' width='8' height='8'>" +
                "<path d='M4 1 C1 1 1 7 4 7 C4 4 7 1 4 1 Z'/></svg>";
            string svg = splitEdges ? teardrop : Svg;
            using var expectedShape = SVGToShapeConverter.Convert(svg, out _, Allocator.TempJob);
            using var actualShape = SVGToShapeConverter.Convert(svg, out _, Allocator.TempJob);
            int channels = MSDFGenerator.RequiredChannelCount(type);
            using var expected = new NativeFloatBitmap(8, 8, channels, Allocator.TempJob);
            using var actual = new NativeFloatBitmap(8, 8, channels, Allocator.TempJob);
            var range = new DistanceRange(-2f, 2f);
            var scale = new float2(1f);
            var translate = float2.zero;
            var transformation = new SDFTransformation(new Projection(scale, translate), range);
            var config = new MSDFGeneratorConfig(
                edgeColoring: strategy, edgeColoringSeed: 1);

            if (type == SDFType.MSDF) {
                MsdfGen.GenerateMSDF(expected, expectedShape, range, scale, translate, config);
                MsdfGen.ScheduleGenerateMSDF(actual, actualShape, transformation, config).Complete();
            } else {
                MsdfGen.GenerateMTSDF(expected, expectedShape, range, scale, translate, config);
                MsdfGen.ScheduleGenerateMTSDF(actual, actualShape, transformation, config).Complete();
            }

            if (splitEdges) {
                Assert.That(expectedShape.contours[0].edges.Length, Is.EqualTo(6));
                Assert.That(actualShape.contours[0].edges.Length, Is.EqualTo(6));
            }
            for (int i = 0; i < expected.data.Length; ++i)
                Assert.That(actual.data[i], Is.EqualTo(expected.data[i]).Within(0.00001f), $"Pixel component {i}");
        }

        [Test]
        public void Generate_BoxAndKaiserProduceDifferentMipPixels() {
            GeneratorConfig boxConfig = CreateConfig(SDFType.SDF);
            boxConfig.mipmapFilter = SDFMipFilter.Box;
            GeneratorConfig kaiserConfig = CreateConfig(SDFType.SDF);
            kaiserConfig.mipmapFilter = SDFMipFilter.Kaiser;

            Texture2D boxTexture = MSDFGenerator.Generate(boxConfig, Svg);
            Texture2D kaiserTexture = MSDFGenerator.Generate(kaiserConfig, Svg);
            try {
                CollectionAssert.AreNotEqual(
                    boxTexture.GetPixels(1),
                    kaiserTexture.GetPixels(1));
            } finally {
                Object.DestroyImmediate(boxTexture);
                Object.DestroyImmediate(kaiserTexture);
            }
        }

        [TestCase(SDFType.SDF)]
        [TestCase(SDFType.PSDF)]
        public void Generate_PacksSingleChannelDistanceIntoAlpha(SDFType type) {
            Texture2D texture = MSDFGenerator.Generate(CreateConfig(type), Svg);
            try {
                foreach (Color pixel in texture.GetPixels()) {
                    Assert.That(pixel.a, Is.EqualTo(pixel.r));
                }
            } finally {
                Object.DestroyImmediate(texture);
            }
        }

        [TestCase(SDFType.SDF, TextureFormat.RGB24)]
        [TestCase(SDFType.PSDF, TextureFormat.RGB24)]
        [TestCase(SDFType.SDF, TextureFormat.RGBA32)]
        [TestCase(SDFType.PSDF, TextureFormat.RGBA32)]
        public void Generate_SingleChannelDistanceReplicatesAcrossColorMips(
            SDFType type, TextureFormat format) {
            GeneratorConfig config = CreateConfig(type);
            config.graphicsFormat = GraphicsFormatUtility.GetGraphicsFormat(format, false);
            config.mipmapFilter = SDFMipFilter.Box;
            Texture2D texture = MSDFGenerator.Generate(config, Svg);
            try {
                Assert.That(texture.mipmapCount, Is.EqualTo(4));
                int components = format == TextureFormat.RGB24 ? 3 : 4;
                for (int mip = 0; mip < texture.mipmapCount; ++mip) {
                    var pixels = texture.GetPixelData<byte>(mip);
                    for (int i = 0; i < pixels.Length; i += components) {
                        Assert.That(pixels[i + 1], Is.EqualTo(pixels[i]), $"Green, mip {mip}");
                        Assert.That(pixels[i + 2], Is.EqualTo(pixels[i]), $"Blue, mip {mip}");
                        if (components == 4)
                            Assert.That(pixels[i + 3], Is.EqualTo(pixels[i]), $"Alpha, mip {mip}");
                    }
                }
            } finally {
                Object.DestroyImmediate(texture);
            }
        }

        [TestCase(TextureFormat.RG16)]
        [TestCase(TextureFormat.RGBA64)]
        [TestCase(TextureFormat.RGBAHalf)]
        [TestCase(TextureFormat.RGBAFloat)]
        public void SetPixels_ReplicatesSingleChannelAcrossAvailableColorComponents(TextureFormat format) {
            using var bitmap = new NativeFloatBitmap(1, 1, 1, Allocator.Temp);
            bitmap[0, 0, 0] = format == TextureFormat.RGBAFloat ? -0.5f : 0.25f;
            var texture = new Texture2D(1, 1, format, false, true);
            try {
                MSDFBitmapPacker.SetPixels(texture, bitmap);
                if (format == TextureFormat.RG16) {
                    var pixels = texture.GetPixelData<byte>(0);
                    Assert.That(pixels[1], Is.EqualTo(pixels[0]));
                    Assert.That(pixels[0], Is.EqualTo(64));
                } else if (format == TextureFormat.RGBAFloat) {
                    var pixels = texture.GetPixelData<float>(0);
                    Assert.That(pixels[0], Is.EqualTo(-0.5f));
                    Assert.That(pixels[1], Is.EqualTo(pixels[0]));
                    Assert.That(pixels[2], Is.EqualTo(pixels[0]));
                    Assert.That(pixels[3], Is.EqualTo(pixels[0]));
                } else {
                    var pixels = texture.GetPixelData<ushort>(0);
                    Assert.That(pixels[0], Is.EqualTo(format == TextureFormat.RGBAHalf ? 0x3400 : 16384));
                    Assert.That(pixels[1], Is.EqualTo(pixels[0]));
                    Assert.That(pixels[2], Is.EqualTo(pixels[0]));
                    Assert.That(pixels[3], Is.EqualTo(pixels[0]));
                }
            } finally {
                Object.DestroyImmediate(texture);
            }
        }

        [TestCase(3)]
        [TestCase(4)]
        public void SetPixels_MultichannelDistanceKeepsDistinctValues(int channels) {
            using var bitmap = new NativeFloatBitmap(1, 1, channels, Allocator.Temp);
            bitmap[0, 0, 0] = 0.25f;
            bitmap[0, 0, 1] = 0.5f;
            bitmap[0, 0, 2] = 0.75f;
            if (channels == 4)
                bitmap[0, 0, 3] = 0.125f;
            var texture = new Texture2D(1, 1, TextureFormat.RGBA32, false, true);
            try {
                MSDFBitmapPacker.SetPixels(texture, bitmap);
                var pixels = texture.GetPixelData<byte>(0);
                Assert.That(pixels[0], Is.EqualTo(64));
                Assert.That(pixels[1], Is.EqualTo(127));
                Assert.That(pixels[2], Is.EqualTo(191));
                Assert.That(pixels[3], Is.EqualTo(channels == 4 ? 32 : 255));
            } finally {
                Object.DestroyImmediate(texture);
            }
        }

        [Test]
        public void SetPixels_UsesReferenceFloatToByteQuantization() {
            using var bitmap = new NativeFloatBitmap(3, 1, 1, Unity.Collections.Allocator.Temp);
            bitmap[0, 0, 0] = 0f;
            bitmap[1, 0, 0] = 0.5f;
            bitmap[2, 0, 0] = 1f;
            var texture = new Texture2D(3, 1, GraphicsFormat.R8_UNorm, TextureCreationFlags.None);
            try {
                MSDFBitmapPacker.SetPixels(texture, bitmap);

                var pixels = texture.GetPixelData<byte>(0);
                Assert.That(pixels[0], Is.Zero);
                Assert.That(pixels[1], Is.EqualTo(127));
                Assert.That(pixels[2], Is.EqualTo(255));
            } finally {
                Object.DestroyImmediate(texture);
            }
        }

        [TestCase(0f)]
        [TestCase(-1f)]
        [TestCase(float.NaN)]
        public void Generate_RejectsInvalidScale(float scale) {
            GeneratorConfig config = CreateConfig(SDFType.SDF);
            config.scale = scale;

            Assert.Throws<System.ArgumentOutOfRangeException>(
                new GenerateInvocation(config, Svg).Invoke);
        }

        [Test]
        public void Generate_RejectsSvgWithoutPositiveDimensions() {
            const string svg =
                "<svg xmlns='http://www.w3.org/2000/svg'>" +
                "<path d='M0 0H1V1H0Z'/></svg>";

            Assert.Throws<System.InvalidOperationException>(
                new GenerateInvocation(CreateConfig(SDFType.SDF), svg).Invoke);
        }

        [Test]
        public void Generate_RejectsFormatWithoutRequiredChannels() {
            GeneratorConfig config = CreateConfig(SDFType.MSDF);
            config.graphicsFormat = GraphicsFormat.R8_UNorm;

            Assert.Throws<System.ArgumentException>(
                new GenerateInvocation(config, Svg).Invoke);
        }

        [TestCase(GraphicsFormat.R8G8B8A8_UNorm, 4, true)]
        [TestCase(GraphicsFormat.R16G16B16A16_SFloat, 4, true)]
        [TestCase(GraphicsFormat.R8_UNorm, 3, false)]
        [TestCase(GraphicsFormat.B8G8R8A8_UNorm, 4, false)]
        [TestCase(GraphicsFormat.R8G8B8A8_SNorm, 4, false)]
        [TestCase(GraphicsFormat.R5G6B5_UNormPack16, 3, false)]
        public void CanPack_OnlyAcceptsCorrectlyEncodedChannelLayouts(
            GraphicsFormat format, int channels, bool expected) {
            Assert.That(MSDFBitmapPacker.CanPack(format, channels), Is.EqualTo(expected));
        }

        [TestCase(MSDFResizeAlgorithm.Bilinear)]
        [TestCase(MSDFResizeAlgorithm.Mitchell)]
        public void Generate_MaxTextureSizePreservesAspectRatio(
            MSDFResizeAlgorithm resizeAlgorithm) {
            const string largeSvg =
                "<svg xmlns='http://www.w3.org/2000/svg' width='64' height='32'>" +
                "<path d='M4 4H60V28H4Z'/></svg>";
            GeneratorConfig config = CreateConfig(SDFType.MSDF);
            config.maxTextureSize = 16;
            config.resizeAlgorithm = resizeAlgorithm;

            Texture2D texture = MSDFGenerator.Generate(config, largeSvg);
            try {
                Assert.That(texture.width, Is.EqualTo(16));
                Assert.That(texture.height, Is.EqualTo(8));
                Assert.That(texture.GetPixels(), Has.All.Matches<Color>(
                    IsFinitePixel));
            } finally {
                Object.DestroyImmediate(texture);
            }
        }

        [Test]
        public void Generate_MaxTextureSizeAppliesBeforeMipmapGeneration() {
            const string largeSvg =
                "<svg xmlns='http://www.w3.org/2000/svg' width='32' height='32'>" +
                "<path d='M2 2H30V30H2Z'/></svg>";
            GeneratorConfig config = CreateConfig(SDFType.MSDF);
            config.maxTextureSize = 8;
            config.mipmapFilter = SDFMipFilter.Box;

            Texture2D texture = MSDFGenerator.Generate(config, largeSvg);
            try {
                Assert.That(texture.width, Is.EqualTo(8));
                Assert.That(texture.height, Is.EqualTo(8));
                Assert.That(texture.mipmapCount, Is.EqualTo(4));
            } finally {
                Object.DestroyImmediate(texture);
            }
        }

        private sealed class GenerateInvocation {
            private readonly GeneratorConfig config;
            private readonly string svg;

            public GenerateInvocation(GeneratorConfig config, string svg) {
                this.config = config;
                this.svg = svg;
            }

            public void Invoke() {
                Texture2D texture = MSDFGenerator.Generate(config, svg);
                Object.DestroyImmediate(texture);
            }
        }

        private static bool IsFinitePixel(Color pixel) =>
            float.IsFinite(pixel.r) &&
            float.IsFinite(pixel.g) &&
            float.IsFinite(pixel.b) &&
            float.IsFinite(pixel.a);

        [Test]
        public void GenerateWithLayout_ViewportRectExcludesPotPadding() {
            const string svg =
                "<svg xmlns='http://www.w3.org/2000/svg' width='6' height='3'>" +
                "<path d='M0 0H6V3H0Z'/></svg>";
            GeneratorConfig config = CreateConfig(SDFType.SDF);
            config.scale = 2f;
            config.powerOfTwoStrategy = PowerOfTwoStrategy.NextWithPadding;

            MSDFGenerationResult result =
                MSDFGenerator.GenerateWithLayout(config, svg);
            try {
                Assert.That(result.textureSize, Is.EqualTo(new Vector2Int(16, 8)));
                Assert.That(result.viewportRect.x, Is.EqualTo(2f).Within(0.001f));
                Assert.That(result.viewportRect.y, Is.EqualTo(1f).Within(0.001f));
                Assert.That(result.viewportRect.width, Is.EqualTo(12f).Within(0.001f));
                Assert.That(result.viewportRect.height, Is.EqualTo(6f).Within(0.001f));
            } finally {
                Object.DestroyImmediate(result.texture);
            }
        }

        [Test]
        public void GenerateWithLayout_ViewportRectScalesWithMaxSize() {
            const string svg =
                "<svg xmlns='http://www.w3.org/2000/svg' width='64' height='32'>" +
                "<path d='M4 4H60V28H4Z'/></svg>";
            GeneratorConfig config = CreateConfig(SDFType.SDF);
            config.maxTextureSize = 16;
            config.powerOfTwoStrategy = PowerOfTwoStrategy.None;

            MSDFGenerationResult result =
                MSDFGenerator.GenerateWithLayout(config, svg);
            try {
                Assert.That(result.viewportRect,
                    Is.EqualTo(new Rect(0f, 0f, 16f, 8f)));
            } finally {
                Object.DestroyImmediate(result.texture);
            }
        }

        private static GeneratorConfig CreateConfig(SDFType type) => new GeneratorConfig {
            sdfType = type,
            graphicsFormat = GraphicsFormat.R8G8B8A8_UNorm,
            distanceRange = new DistanceRange(-2f, 2f),
            scale = 1f,
            mipmapFilter = SDFMipFilter.None,
            maxTextureSize = 0,
            powerOfTwoStrategy = PowerOfTwoStrategy.None,
            overlapSupport = true,
            errorCorrection = ErrorCorrectionConfig.Default,
            edgeColoring = EdgeColoringStrategy.Simple,
            edgeColoringAngleThreshold = 3f,
            edgeColoringSeed = 1,
        };
    }
}
