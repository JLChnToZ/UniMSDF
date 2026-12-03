using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UniMSDF.MSDFGenCSharp;
using UnityEditor;
using UnityEngine;

namespace UniMSDF.Tests {
    public sealed class SDFSVGImporterTests {
        [Test]
        public void ImportAsset_UsesReferenceDefaultsAndViewportFraming() {
            const string svg =
                "<svg xmlns='http://www.w3.org/2000/svg' width='6' height='3'>" +
                "<path d='M0 0H6V3H0Z'/></svg>";
            string fileName = $"UniMSDFImporterDefaults-{Guid.NewGuid():N}.sdf.svg";
            string assetPath = $"Assets/{fileName}";
            string fullPath = Path.Combine(Application.dataPath, fileName);
            File.WriteAllText(fullPath, svg);
            try {
                AssetDatabase.ImportAsset(
                    assetPath, ImportAssetOptions.ForceSynchronousImport);
                var importer = AssetImporter.GetAtPath(assetPath) as SDFSVGImporter;
                Assert.That(importer, Is.Not.Null);
                Assert.That(importer.useSuffixDefault, Is.True);
                Assert.That(importer.distanceRangeLower, Is.EqualTo(-1f));
                Assert.That(importer.distanceRangeUpper, Is.EqualTo(1f));
                Assert.That(importer.scale, Is.EqualTo(1f));
                Assert.That(importer.mipmap, Is.False);
                Assert.That(importer.mipmapFilter, Is.EqualTo(SDFMipFilter.None));
                Assert.That(importer.powerOfTwoStrategy,
                    Is.EqualTo(PowerOfTwoStrategy.None));
                Assert.That(importer.overlapSupport, Is.True);
                Assert.That(importer.errorCorrection,
                    Is.EqualTo(ErrorCorrectionConfig.Default));
                Assert.That(importer.edgeColoring,
                    Is.EqualTo(EdgeColoringStrategy.Simple));
                Assert.That(importer.edgeColoringAngleThreshold,
                    Is.EqualTo(3f));
                Assert.That(importer.edgeColoringSeed, Is.Zero);

                Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
                Assert.That(texture, Is.Not.Null);
                Assert.That(texture.width, Is.EqualTo(6));
                Assert.That(texture.height, Is.EqualTo(3));
            } finally {
                AssetDatabase.DeleteAsset(assetPath);
                if (File.Exists(fullPath))
                    File.Delete(fullPath);
                if (File.Exists(fullPath + ".meta"))
                    File.Delete(fullPath + ".meta");
            }
        }

        [Test]
        public void ImportAsset_AutomaticFormatUsesRgbForMsdfAndRgbaForMtsdf() {
            const string svg =
                "<svg xmlns='http://www.w3.org/2000/svg' width='6' height='3'>" +
                "<path d='M0 0H6V3H0Z'/></svg>";
            string fileName = $"UniMSDFImporterFormats-{Guid.NewGuid():N}.msdf.svg";
            string assetPath = $"Assets/{fileName}";
            string fullPath = Path.Combine(Application.dataPath, fileName);
            File.WriteAllText(fullPath, svg);
            try {
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
                var importer = (SDFSVGImporter)AssetImporter.GetAtPath(assetPath);
                var profile = SDFSVGTextureSettingsResolver.FindProfile(
                    importer.platformSettings, SDFSVGTextureSettingsResolver.DefaultPlatform);
                Assert.That(profile.format, Is.EqualTo(TextureImporterFormat.Automatic));
                Assert.That(
                    AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath).format,
                    Is.EqualTo(TextureFormat.RGB24));

                var settings = new SerializedObject(importer);
                settings.FindProperty(nameof(SDFSVGImporter.useSuffixDefault)).boolValue = false;
                settings.FindProperty(nameof(SDFSVGImporter.sdfType)).enumValueIndex = (int)SDFType.MTSDF;
                settings.ApplyModifiedProperties();
                importer.SaveAndReimport();
                Assert.That(
                    AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath).format,
                    Is.EqualTo(TextureFormat.RGBA32));
            } finally {
                AssetDatabase.DeleteAsset(assetPath);
                if (File.Exists(fullPath))
                    File.Delete(fullPath);
                if (File.Exists(fullPath + ".meta"))
                    File.Delete(fullPath + ".meta");
            }
        }

        [TestCase("icon.sdf.svg", SDFType.SDF)]
        [TestCase("icon.SDF.SVG", SDFType.SDF)]
        [TestCase("icon.msdf.svg", SDFType.MSDF)]
        [TestCase("icon.MSDF.SVG", SDFType.MSDF)]
        public void ResolveType_UsesCompoundSuffix(string path, SDFType expected) {
            Assert.That(
                SDFSVGImporter.ResolveType(true, SDFType.MTSDF, path),
                Is.EqualTo(expected));
        }

        [Test]
        public void ResolveType_UsesExplicitModeWhenSuffixDefaultIsDisabled() {
            Assert.That(
                SDFSVGImporter.ResolveType(false, SDFType.PSDF, "icon.svg"),
                Is.EqualTo(SDFType.PSDF));
        }

        [Test]
        public void ResolveMipFilter_MapsLegacyEnabledMipmapsToBox() {
            Assert.That(
                SDFSVGImporter.ResolveMipFilter(true, SDFMipFilter.None),
                Is.EqualTo(SDFMipFilter.Box));
            Assert.That(
                SDFSVGImporter.ResolveMipFilter(true, SDFMipFilter.Kaiser),
                Is.EqualTo(SDFMipFilter.Kaiser));
        }

        [TestCase("icon.svg")]
        [TestCase("icon.sdf.png")]
        [TestCase("icon.msdf")]
        public void ResolveType_RejectsUnsupportedPaths(string path) {
            Assert.Throws<ArgumentException>(
                () => SDFSVGImporter.ResolveType(true, SDFType.SDF, path));
        }

        [TestCase("icon.sdf.svg", true)]
        [TestCase("icon.msdf.svg", true)]
        [TestCase("icon.svg", false)]
        public void IsSupportedPath_OnlyClaimsCompoundNames(string path, bool expected) {
            Assert.That(SDFSVGImporter.IsSupportedPath(path), Is.EqualTo(expected));
        }

        [TestCase(SDFType.SDF, 1)]
        [TestCase(SDFType.PSDF, 1)]
        [TestCase(SDFType.MSDF, 3)]
        [TestCase(SDFType.MTSDF, 4)]
        public void RequiredChannelCount_MatchesGeneratorMode(SDFType type, int expected) {
            Assert.That(MSDFGenerator.RequiredChannelCount(type), Is.EqualTo(expected));
        }

        [Test]
        public void EnsureProfiles_MigratesLegacyFormatAndQuality() {
            List<SDFSVGTexturePlatformSettings> profiles = null;

            SDFSVGTextureSettingsResolver.EnsureProfiles(
                ref profiles, TextureFormat.RGBA32, 73);

            Assert.That(profiles, Has.Count.EqualTo(4));
            SDFSVGTexturePlatformSettings defaultProfile =
                SDFSVGTextureSettingsResolver.FindProfile(
                    profiles, SDFSVGTextureSettingsResolver.DefaultPlatform);
            Assert.That(defaultProfile.format, Is.EqualTo(TextureImporterFormat.RGBA32));
            Assert.That(defaultProfile.compressionQuality, Is.EqualTo(73));
            Assert.That(defaultProfile.overridden, Is.True);
            Assert.That(SDFSVGTextureSettingsResolver.FindProfile(
                profiles, SDFSVGTextureSettingsResolver.AndroidPlatform).overridden, Is.False);
        }

        [TestCase(BuildTarget.StandaloneWindows, SDFSVGTextureSettingsResolver.StandalonePlatform)]
        [TestCase(BuildTarget.StandaloneWindows64, SDFSVGTextureSettingsResolver.StandalonePlatform)]
        [TestCase(BuildTarget.StandaloneOSX, SDFSVGTextureSettingsResolver.StandalonePlatform)]
        [TestCase(BuildTarget.StandaloneLinux64, SDFSVGTextureSettingsResolver.StandalonePlatform)]
        [TestCase(BuildTarget.Android, SDFSVGTextureSettingsResolver.AndroidPlatform)]
        [TestCase(BuildTarget.iOS, SDFSVGTextureSettingsResolver.IPhonePlatform)]
        [TestCase(BuildTarget.NoTarget, SDFSVGTextureSettingsResolver.DefaultPlatform)]
        public void GetPlatformName_MapsBuildTarget(BuildTarget target, string expected) {
            Assert.That(SDFSVGTextureSettingsResolver.GetPlatformName(target), Is.EqualTo(expected));
        }

        [Test]
        public void ResolveProfile_UsesOverrideOrDefaultFallback() {
            List<SDFSVGTexturePlatformSettings> profiles = CreateProfiles();
            SDFSVGTexturePlatformSettings defaultProfile =
                SDFSVGTextureSettingsResolver.FindProfile(
                    profiles, SDFSVGTextureSettingsResolver.DefaultPlatform);
            SDFSVGTexturePlatformSettings androidProfile =
                SDFSVGTextureSettingsResolver.FindProfile(
                    profiles, SDFSVGTextureSettingsResolver.AndroidPlatform);
            androidProfile.overridden = true;
            androidProfile.format = TextureImporterFormat.RGBA32;

            Assert.That(
                SDFSVGTextureSettingsResolver.ResolveProfile(
                    profiles, BuildTarget.Android),
                Is.SameAs(androidProfile));

            androidProfile.overridden = false;
            Assert.That(
                SDFSVGTextureSettingsResolver.ResolveProfile(
                    profiles, BuildTarget.Android),
                Is.SameAs(defaultProfile));
            Assert.That(
                SDFSVGTextureSettingsResolver.ResolveProfile(
                    profiles, BuildTarget.WebGL),
                Is.SameAs(defaultProfile));
        }

        [TestCase(BuildTarget.StandaloneWindows64, SDFType.MSDF, TextureFormat.RGB24, TextureFormat.DXT1)]
        [TestCase(BuildTarget.Android, SDFType.MSDF, TextureFormat.RGB24, TextureFormat.ETC2_RGB)]
        [TestCase(BuildTarget.iOS, SDFType.MSDF, TextureFormat.RGB24, TextureFormat.PVRTC_RGB4)]
        [TestCase(BuildTarget.StandaloneWindows64, SDFType.MTSDF, TextureFormat.RGBA32, TextureFormat.BC7)]
        [TestCase(BuildTarget.Android, SDFType.MTSDF, TextureFormat.RGBA32, TextureFormat.ETC2_RGBA8)]
        [TestCase(BuildTarget.iOS, SDFType.MTSDF, TextureFormat.RGBA32, TextureFormat.PVRTC_RGBA4)]
        public void Resolve_AutomaticCompressionUsesTargetFormat(
            BuildTarget target,
            SDFType type,
            TextureFormat expectedGeneration,
            TextureFormat expectedCompression) {
            List<SDFSVGTexturePlatformSettings> profiles = CreateProfiles();
            string name = SDFSVGTextureSettingsResolver.GetPlatformName(target);
            SDFSVGTexturePlatformSettings profile =
                SDFSVGTextureSettingsResolver.FindProfile(profiles, name);
            profile.overridden = true;
            profile.format = TextureImporterFormat.Automatic;
            profile.textureCompression = TextureImporterCompression.Compressed;

            ResolvedSDFSVGTextureSettings resolved =
                SDFSVGTextureSettingsResolver.Resolve(
                    profiles, target, type);

            Assert.That(resolved.generationFormat, Is.EqualTo(expectedGeneration));
            Assert.That(resolved.compressionFormat, Is.EqualTo(expectedCompression));
        }

        [TestCase(BuildTarget.StandaloneWindows64, TextureFormat.DXT1Crunched)]
        [TestCase(BuildTarget.Android, TextureFormat.ETC_RGB4Crunched)]
        public void Resolve_AutomaticCrunchedMsdfUsesRgbFormat(
            BuildTarget target,
            TextureFormat expected) {
            List<SDFSVGTexturePlatformSettings> profiles = CreateProfiles();
            SDFSVGTexturePlatformSettings profile = SDFSVGTextureSettingsResolver.FindProfile(
                profiles, SDFSVGTextureSettingsResolver.GetPlatformName(target));
            profile.overridden = true;
            profile.format = TextureImporterFormat.Automatic;
            profile.textureCompression = TextureImporterCompression.Compressed;
            profile.crunchedCompression = true;

            var resolved = SDFSVGTextureSettingsResolver.Resolve(profiles, target, SDFType.MSDF);

            Assert.That(resolved.compressionFormat, Is.EqualTo(expected));
            Assert.That(resolved.crunchedCompression, Is.True);
        }

        [Test]
        public void Resolve_ExplicitRgbaFormatIsPreservedForMsdf() {
            List<SDFSVGTexturePlatformSettings> profiles = CreateProfiles();
            SDFSVGTextureSettingsResolver.FindProfile(
                profiles, SDFSVGTextureSettingsResolver.DefaultPlatform).format =
                TextureImporterFormat.RGBA32;

            var resolved = SDFSVGTextureSettingsResolver.Resolve(
                profiles, BuildTarget.NoTarget, SDFType.MSDF);

            Assert.That(resolved.generationFormat, Is.EqualTo(TextureFormat.RGBA32));
        }

        [Test]
        public void Resolve_UsesAutomaticSingleChannelFormat() {
            List<SDFSVGTexturePlatformSettings> profiles = CreateProfiles();

            ResolvedSDFSVGTextureSettings resolved =
                SDFSVGTextureSettingsResolver.Resolve(
                    profiles, BuildTarget.NoTarget, SDFType.SDF);

            Assert.That(resolved.generationFormat, Is.EqualTo(TextureFormat.R8));
            Assert.That(resolved.compressionFormat, Is.Null);
        }

        [TestCase(TextureImporterCompression.CompressedLQ, 25)]
        [TestCase(TextureImporterCompression.CompressedHQ, 90)]
        public void Resolve_MapsCompressionPresetToQuality(
            TextureImporterCompression compression,
            int expected) {
            List<SDFSVGTexturePlatformSettings> profiles = CreateProfiles();
            SDFSVGTexturePlatformSettings defaultProfile =
                SDFSVGTextureSettingsResolver.FindProfile(
                    profiles, SDFSVGTextureSettingsResolver.DefaultPlatform);
            defaultProfile.textureCompression = compression;

            ResolvedSDFSVGTextureSettings resolved =
                SDFSVGTextureSettingsResolver.Resolve(
                    profiles, BuildTarget.NoTarget, SDFType.MSDF);

            Assert.That(resolved.compressionQuality, Is.EqualTo(expected));
        }

        [TestCase(SpriteAlignment.Center, 0.5f, 0.5f)]
        [TestCase(SpriteAlignment.TopLeft, 0f, 1f)]
        [TestCase(SpriteAlignment.BottomRight, 1f, 0f)]
        [TestCase(SpriteAlignment.RightCenter, 1f, 0.5f)]
        public void SpriteFactory_ResolvesPresetPivot(
            SpriteAlignment alignment,
            float x,
            float y) {
            Assert.That(
                SDFSVGSpriteFactory.GetPivot(alignment, Vector2.zero),
                Is.EqualTo(new Vector2(x, y)));
        }

        [Test]
        public void SpriteFactory_CreatesViewportCroppedSprite() {
            var texture = new Texture2D(16, 8, TextureFormat.RGBA32, false);
            try {
                var settings = new SDFSVGSpriteSettings {
                    pixelsPerUnit = 32f,
                    meshType = SpriteMeshType.FullRect,
                    extrude = 2,
                    alignment = SpriteAlignment.Center,
                    border = new Vector4(1f, 1f, 2f, 2f),
                };

                Sprite sprite = SDFSVGSpriteFactory.Create(
                    texture, new Rect(2f, 1f, 12f, 6f), "Icon", settings);
                try {
                    Assert.That(sprite.name, Is.EqualTo("Icon"));
                    Assert.That(sprite.texture, Is.SameAs(texture));
                    Assert.That(sprite.rect, Is.EqualTo(new Rect(2f, 1f, 12f, 6f)));
                    Assert.That(sprite.pixelsPerUnit, Is.EqualTo(32f));
                    Assert.That(sprite.border, Is.EqualTo(settings.border));
                    Assert.That(sprite.pivot, Is.EqualTo(new Vector2(6f, 3f)));
                } finally {
                    UnityEngine.Object.DestroyImmediate(sprite);
                }
            } finally {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        [Test]
        public void SpriteFactory_RejectsInvalidPpuAndBorder() {
            var texture = new Texture2D(8, 8, TextureFormat.RGBA32, false);
            try {
                var settings = new SDFSVGSpriteSettings { pixelsPerUnit = 0f };
                Assert.Throws<ArgumentOutOfRangeException>(
                    () => SDFSVGSpriteFactory.Create(
                        texture, new Rect(0f, 0f, 8f, 8f), "Icon", settings));

                settings.pixelsPerUnit = 100f;
                settings.border = new Vector4(9f, 0f, 0f, 0f);
                Assert.Throws<ArgumentOutOfRangeException>(
                    () => SDFSVGSpriteFactory.Create(
                        texture, new Rect(0f, 0f, 8f, 8f), "Icon", settings));
            } finally {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        [TestCase("Assets/Icon.sdf.svg", "Icon")]
        [TestCase("Assets/Icon.msdf.svg", "Icon")]
        [TestCase("Assets/Icon.svg", "Icon")]
        public void GetSpriteName_StripsCompoundSuffix(string path, string expected) {
            Assert.That(SDFSVGImporter.GetSpriteName(path), Is.EqualTo(expected));
        }

        private static List<SDFSVGTexturePlatformSettings> CreateProfiles() {
            List<SDFSVGTexturePlatformSettings> profiles = null;
            SDFSVGTextureSettingsResolver.EnsureProfiles(
                ref profiles, TextureFormat.RGBA32, 50);
            SDFSVGTexturePlatformSettings defaultProfile =
                SDFSVGTextureSettingsResolver.FindProfile(
                    profiles, SDFSVGTextureSettingsResolver.DefaultPlatform);
            defaultProfile.format = TextureImporterFormat.Automatic;
            defaultProfile.textureCompression = TextureImporterCompression.Uncompressed;
            return profiles;
        }
    }
}
