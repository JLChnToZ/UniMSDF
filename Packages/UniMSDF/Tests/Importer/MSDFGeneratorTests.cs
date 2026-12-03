using NUnit.Framework;
using UniMSDF.MSDFGenCSharp;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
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

        [Test]
        public void Generate_PacksUnusedSingleChannelAlphaAsOpaque() {
            Texture2D texture = MSDFGenerator.Generate(CreateConfig(SDFType.SDF), Svg);
            try {
                foreach (Color pixel in texture.GetPixels()) {
                    Assert.That(pixel.a, Is.EqualTo(1f).Within(1f / 255f));
                }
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
                () => MSDFGenerator.Generate(config, Svg));
        }

        [Test]
        public void Generate_RejectsSvgWithoutPositiveDimensions() {
            const string svg =
                "<svg xmlns='http://www.w3.org/2000/svg'>" +
                "<path d='M0 0H1V1H0Z'/></svg>";

            Assert.Throws<System.InvalidOperationException>(
                () => MSDFGenerator.Generate(CreateConfig(SDFType.SDF), svg));
        }

        [Test]
        public void Generate_RejectsFormatWithoutRequiredChannels() {
            GeneratorConfig config = CreateConfig(SDFType.MSDF);
            config.graphicsFormat = GraphicsFormat.R8_UNorm;

            Assert.Throws<System.ArgumentException>(
                () => MSDFGenerator.Generate(config, Svg));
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
                    pixel => float.IsFinite(pixel.r) &&
                        float.IsFinite(pixel.g) &&
                        float.IsFinite(pixel.b) &&
                        float.IsFinite(pixel.a)));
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
