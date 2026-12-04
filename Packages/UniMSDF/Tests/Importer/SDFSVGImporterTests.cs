using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UniMSDF.MSDFGenCSharp;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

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
                Assert.That(importer.ignoreMipmapLimit, Is.False);
                Assert.That(importer.mipmapLimitGroup, Is.Empty);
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

        [TestCase(6, 3, 1f, PowerOfTwoStrategy.NextStretch, 2048, 8, 4, 133.33333f)]
        [TestCase(6, 5, 1f, PowerOfTwoStrategy.NextStretch, 2048, 8, 8, 146.05935f)]
        [TestCase(6, 5, 2f, PowerOfTwoStrategy.NextStretch, 2048, 16, 16, 146.05935f)]
        [TestCase(48, 40, 1f, PowerOfTwoStrategy.NextStretch, 32, 32, 32, 73.02967f)]
        [TestCase(48, 40, 1f, PowerOfTwoStrategy.None, 32, 32, 26, 100f)]
        [TestCase(48, 40, 1f, PowerOfTwoStrategy.NextWithPadding, 32, 32, 32, 100f)]
        public void ImportAsset_SpritePixelsPerUnitAccountsForStretch(
            int width, int height, float scale, PowerOfTwoStrategy strategy,
            int maxSize, int expectedWidth, int expectedHeight, float expectedPpu) {
            string svg = $"<svg xmlns='http://www.w3.org/2000/svg' width='{width}' height='{height}'>" +
                $"<path d='M1 1H{width - 1}V{height - 1}H1Z'/></svg>";
            string fileName = $"UniMSDFSpriteStretch-{Guid.NewGuid():N}.sdf.svg";
            string assetPath = $"Assets/{fileName}";
            string fullPath = Path.Combine(Application.dataPath, fileName);
            File.WriteAllText(fullPath, svg);
            try {
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
                var importer = (SDFSVGImporter)AssetImporter.GetAtPath(assetPath);
                foreach (var profile in importer.platformSettings)
                    profile.maxTextureSize = maxSize;
                importer.scale = scale;
                importer.powerOfTwoStrategy = strategy;
                importer.sprite.createSprite = true;
                importer.sprite.pixelsPerUnit = 100f;
                importer.sprite.meshType = SpriteMeshType.FullRect;
                importer.sprite.alignment = SpriteAlignment.Custom;
                importer.sprite.customPivot = new Vector2(0.25f, 0.75f);
                importer.sprite.border = new Vector4(1f, 2f, 1f, 1f);
                importer.sprite.generateFallbackPhysicsShape = false;
                EditorUtility.SetDirty(importer);
                importer.SaveAndReimport();

                var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
                var sprite = Array.Find(
                    AssetDatabase.LoadAllAssetsAtPath(assetPath), IsSprite) as Sprite;
                Assert.That(texture.width, Is.EqualTo(expectedWidth));
                Assert.That(texture.height, Is.EqualTo(expectedHeight));
                Assert.That(sprite, Is.Not.Null);
                Assert.That(sprite.texture, Is.EqualTo(texture));
                Assert.That(sprite.pixelsPerUnit, Is.EqualTo(expectedPpu).Within(0.0001f));
                Assert.That(sprite.border, Is.EqualTo(new Vector4(1f, 2f, 1f, 1f)));
                Assert.That(sprite.pivot.x, Is.EqualTo(sprite.rect.width * 0.25f).Within(0.0001f));
                Assert.That(sprite.pivot.y, Is.EqualTo(sprite.rect.height * 0.75f).Within(0.0001f));
                if (strategy == PowerOfTwoStrategy.NextStretch) {
                    float spriteArea = sprite.bounds.size.x * sprite.bounds.size.y;
                    float originalArea = width * scale * height * scale / (100f * 100f);
                    Assert.That(spriteArea, Is.EqualTo(originalArea).Within(0.0001f));
                }

                importer = (SDFSVGImporter)AssetImporter.GetAtPath(assetPath);
                Assert.That(importer.sprite.pixelsPerUnit, Is.EqualTo(100f));
                importer.SaveAndReimport();
                sprite = Array.Find(
                    AssetDatabase.LoadAllAssetsAtPath(assetPath), IsSprite) as Sprite;
                Assert.That(sprite.pixelsPerUnit, Is.EqualTo(expectedPpu).Within(0.0001f));
                importer = (SDFSVGImporter)AssetImporter.GetAtPath(assetPath);
                Assert.That(importer.sprite.pixelsPerUnit, Is.EqualTo(100f));
            } finally {
                AssetDatabase.DeleteAsset(assetPath);
                if (File.Exists(fullPath))
                    File.Delete(fullPath);
                if (File.Exists(fullPath + ".meta"))
                    File.Delete(fullPath + ".meta");
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ImportAsset_PreservesMipmapLimitSettingsAndSprite(bool compressed) {
            if (compressed && SDFSVGTextureSettingsResolver.GetPlatformName(EditorUserBuildSettings.activeBuildTarget) !=
                SDFSVGTextureSettingsResolver.StandalonePlatform)
                Assert.Ignore("The DXT1 import test requires a Standalone active build target.");
            const string svg =
                "<svg xmlns='http://www.w3.org/2000/svg' width='8' height='8'>" +
                "<path d='M1 1H7V7H1Z'/></svg>";
            const string missingGroup = "UniMSDF-test-missing-group";
            Assert.That(TextureMipmapLimitGroups.HasGroup(missingGroup), Is.False);
            string fileName = $"UniMSDFMipmapLimit-{Guid.NewGuid():N}.msdf.svg";
            string assetPath = $"Assets/{fileName}";
            string fullPath = Path.Combine(Application.dataPath, fileName);
            File.WriteAllText(fullPath, svg);
            try {
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
                var importer = (SDFSVGImporter)AssetImporter.GetAtPath(assetPath);
                if (compressed) {
                    var profile = SDFSVGTextureSettingsResolver.FindProfile(
                        importer.platformSettings, SDFSVGTextureSettingsResolver.StandalonePlatform);
                    profile.overridden = true;
                    profile.format = TextureImporterFormat.DXT1;
                }
                importer.mipmap = true;
                importer.mipmapFilter = SDFMipFilter.None;
                importer.mipmapLimitGroup = missingGroup;
                importer.sprite.createSprite = true;
                EditorUtility.SetDirty(importer);
                importer.SaveAndReimport();

                var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
                Assert.That(texture.mipmapCount, Is.EqualTo(4));
                Assert.That(texture.ignoreMipmapLimit, Is.False);
                Assert.That(texture.mipmapLimitGroup, Is.EqualTo(missingGroup));
                if (compressed)
                    Assert.That(texture.format, Is.EqualTo(TextureFormat.DXT1));
                var sprite = Array.Find(
                    AssetDatabase.LoadAllAssetsAtPath(assetPath), IsSprite) as Sprite;
                Assert.That(sprite, Is.Not.Null);
                Assert.That(sprite.texture, Is.EqualTo(texture));
                Assert.That(sprite.rect, Is.EqualTo(new Rect(0, 0, 8, 8)));

                importer = (SDFSVGImporter)AssetImporter.GetAtPath(assetPath);
                importer.mipmap = false;
                importer.mipmapFilter = SDFMipFilter.Box;
                importer.ignoreMipmapLimit = true;
                EditorUtility.SetDirty(importer);
                importer.SaveAndReimport();
                texture = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
                Assert.That(texture.ignoreMipmapLimit, Is.True);
                Assert.That(texture.mipmapLimitGroup, Is.EqualTo(missingGroup));

                importer = (SDFSVGImporter)AssetImporter.GetAtPath(assetPath);
                importer.mipmapFilter = SDFMipFilter.None;
                EditorUtility.SetDirty(importer);
                importer.SaveAndReimport();
                importer = (SDFSVGImporter)AssetImporter.GetAtPath(assetPath);
                Assert.That(importer.ignoreMipmapLimit, Is.True);
                Assert.That(importer.mipmapLimitGroup, Is.EqualTo(missingGroup));
                texture = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
                Assert.That(texture.mipmapCount, Is.EqualTo(1));

                importer.mipmapFilter = SDFMipFilter.Box;
                importer.ignoreMipmapLimit = false;
                EditorUtility.SetDirty(importer);
                importer.SaveAndReimport();
                texture = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
                Assert.That(texture.mipmapLimitGroup, Is.EqualTo(missingGroup));
                Assert.That(texture.ignoreMipmapLimit, Is.False);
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

        [Test]
        public void ImportAsset_ModeChangeFallsBackFromIncompatibleSavedFormat() {
            const string svg =
                "<svg xmlns='http://www.w3.org/2000/svg' width='8' height='8'>" +
                "<path d='M1 1H7V7H1Z'/></svg>";
            string fileName = $"UniMSDFFallback-{Guid.NewGuid():N}.msdf.svg";
            string assetPath = $"Assets/{fileName}";
            string fullPath = Path.Combine(Application.dataPath, fileName);
            File.WriteAllText(fullPath, svg);
            try {
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
                var importer = (SDFSVGImporter)AssetImporter.GetAtPath(assetPath);
                var profile = SDFSVGTextureSettingsResolver.FindProfile(
                    importer.platformSettings, SDFSVGTextureSettingsResolver.DefaultPlatform);
                profile.format = TextureImporterFormat.R8;
                importer.useSuffixDefault = false;
                importer.sdfType = SDFType.MTSDF;
                EditorUtility.SetDirty(importer);
                LogAssert.Expect(LogType.Warning, new Regex("UniMSDF: Format R8 .*using Automatic"));
                importer.SaveAndReimport();

                Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
                Assert.That(texture, Is.Not.Null);
                Assert.That(texture.format, Is.EqualTo(TextureFormat.RGBA32));
                Assert.That(texture.GetPixel(4, 4).a, Is.GreaterThan(0.5f));
                importer = (SDFSVGImporter)AssetImporter.GetAtPath(assetPath);
                Assert.That(SDFSVGTextureSettingsResolver.FindProfile(
                    importer.platformSettings, SDFSVGTextureSettingsResolver.DefaultPlatform).format,
                    Is.EqualTo(TextureImporterFormat.R8));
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

        [TestCase(BuildTarget.StandaloneWindows64, SDFType.SDF, false, TextureFormat.R8, TextureFormat.BC4)]
        [TestCase(BuildTarget.Android, SDFType.PSDF, false, TextureFormat.R8, TextureFormat.EAC_R)]
        [TestCase(BuildTarget.StandaloneWindows64, SDFType.SDF, true, TextureFormat.RGBA32, TextureFormat.DXT1Crunched)]
        [TestCase(BuildTarget.iOS, SDFType.PSDF, false, TextureFormat.RGBA32, TextureFormat.PVRTC_RGBA4)]
        public void Resolve_SingleChannelCompressionStagesColorOnlyWhenNeeded(
            BuildTarget target, SDFType type, bool crunch, TextureFormat generation, TextureFormat compression) {
            var profiles = CreateProfiles();
            var profile = SDFSVGTextureSettingsResolver.FindProfile(
                profiles, SDFSVGTextureSettingsResolver.GetPlatformName(target));
            profile.overridden = true;
            profile.format = TextureImporterFormat.Automatic;
            profile.textureCompression = TextureImporterCompression.Compressed;
            profile.crunchedCompression = crunch;

            var resolved = SDFSVGTextureSettingsResolver.Resolve(profiles, target, type);

            Assert.That(resolved.generationFormat, Is.EqualTo(generation));
            Assert.That(resolved.compressionFormat, Is.EqualTo(compression));
        }

        [TestCase(TextureImporterFormat.BC4, TextureFormat.R8, TextureFormat.BC4)]
        [TestCase(TextureImporterFormat.BC5, TextureFormat.RGBA32, TextureFormat.BC5)]
        [TestCase(TextureImporterFormat.DXT1, TextureFormat.RGBA32, TextureFormat.DXT1)]
        public void Resolve_ExplicitCompressedFormatUsesMatchingSingleChannelStaging(
            TextureImporterFormat format, TextureFormat generation, TextureFormat compression) {
            var profiles = CreateProfiles();
            var profile = SDFSVGTextureSettingsResolver.FindProfile(
                profiles, SDFSVGTextureSettingsResolver.StandalonePlatform);
            profile.overridden = true;
            profile.format = format;

            var resolved = SDFSVGTextureSettingsResolver.Resolve(
                profiles, BuildTarget.StandaloneWindows64, SDFType.SDF);

            Assert.That(resolved.warning, Is.Null);
            Assert.That(resolved.generationFormat, Is.EqualTo(generation));
            Assert.That(resolved.compressionFormat, Is.EqualTo(compression));
        }

        [Test]
        public void Resolve_CompressedAlphaReceivesSingleChannelDistance() {
            var profiles = CreateProfiles();
            var profile = SDFSVGTextureSettingsResolver.FindProfile(
                profiles, SDFSVGTextureSettingsResolver.IPhonePlatform);
            profile.overridden = true;
            profile.format = TextureImporterFormat.RGB24;
            profile.textureCompression = TextureImporterCompression.Compressed;

            var resolved = SDFSVGTextureSettingsResolver.Resolve(
                profiles, BuildTarget.iOS, SDFType.SDF);

            Assert.That(resolved.generationFormat, Is.EqualTo(TextureFormat.RGBA32));
            Assert.That(resolved.compressionFormat, Is.EqualTo(TextureFormat.PVRTC_RGBA4));
        }

        [TestCase(SDFType.SDF, TextureImporterFormat.RGB48)]
        [TestCase(SDFType.PSDF, TextureImporterFormat.RGB48)]
        [TestCase(SDFType.MSDF, (TextureImporterFormat)(-2))]
        public void ImportAsset_Rgb48UsesGpuSafe16BitStorage(SDFType type, TextureImporterFormat format) {
            const string svg =
                "<svg xmlns='http://www.w3.org/2000/svg' width='8' height='8'>" +
                "<path d='M1 1H7V7H1Z'/></svg>";
            string fileName = $"UniMSDFRgb48-{Guid.NewGuid():N}.sdf.svg";
            string assetPath = $"Assets/{fileName}";
            string fullPath = Path.Combine(Application.dataPath, fileName);
            File.WriteAllText(fullPath, svg);
            try {
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
                var importer = (SDFSVGImporter)AssetImporter.GetAtPath(assetPath);
                var profile = SDFSVGTextureSettingsResolver.FindProfile(
                    importer.platformSettings, SDFSVGTextureSettingsResolver.DefaultPlatform);
                profile.format = format;
                importer.useSuffixDefault = false;
                importer.sdfType = type;
                EditorUtility.SetDirty(importer);
                LogAssert.Expect(LogType.Warning, "UniMSDF: RGB48 is not portable for GPU sampling; using RGBA64 instead.");
                importer.SaveAndReimport();

                var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
                Assert.That(texture.format, Is.EqualTo(TextureFormat.RGBA64));
                var pixels = texture.GetPixelData<ushort>(0);
                for (int i = 0; i < pixels.Length; i += 4) {
                    if (type == SDFType.MSDF)
                        Assert.That(pixels[i + 3], Is.EqualTo(65535));
                    else {
                        Assert.That(pixels[i + 1], Is.EqualTo(pixels[i]));
                        Assert.That(pixels[i + 2], Is.EqualTo(pixels[i]));
                        Assert.That(pixels[i + 3], Is.EqualTo(pixels[i]));
                    }
                }
                importer = (SDFSVGImporter)AssetImporter.GetAtPath(assetPath);
                Assert.That(SDFSVGTextureSettingsResolver.FindProfile(
                    importer.platformSettings, SDFSVGTextureSettingsResolver.DefaultPlatform).format,
                    Is.EqualTo(format));
            } finally {
                AssetDatabase.DeleteAsset(assetPath);
                if (File.Exists(fullPath))
                    File.Delete(fullPath);
                if (File.Exists(fullPath + ".meta"))
                    File.Delete(fullPath + ".meta");
            }
        }

        [TestCase(SDFType.SDF)]
        [TestCase(SDFType.PSDF)]
        public void ImportAsset_ExplicitColorFormatReplicatesDistance(SDFType type) {
            const string svg =
                "<svg xmlns='http://www.w3.org/2000/svg' width='8' height='8'>" +
                "<path d='M1 1H7V7H1Z'/></svg>";
            string fileName = $"UniMSDFColor-{Guid.NewGuid():N}.sdf.svg";
            string assetPath = $"Assets/{fileName}";
            string fullPath = Path.Combine(Application.dataPath, fileName);
            File.WriteAllText(fullPath, svg);
            try {
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
                var importer = (SDFSVGImporter)AssetImporter.GetAtPath(assetPath);
                var profile = SDFSVGTextureSettingsResolver.FindProfile(
                    importer.platformSettings, SDFSVGTextureSettingsResolver.DefaultPlatform);
                profile.format = TextureImporterFormat.RGBA32;
                importer.useSuffixDefault = false;
                importer.sdfType = type;
                EditorUtility.SetDirty(importer);
                importer.SaveAndReimport();

                var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
                Assert.That(texture.format, Is.EqualTo(TextureFormat.RGBA32));
                foreach (Color pixel in texture.GetPixels()) {
                    Assert.That(pixel.g, Is.EqualTo(pixel.r));
                    Assert.That(pixel.b, Is.EqualTo(pixel.r));
                    Assert.That(pixel.a, Is.EqualTo(pixel.r));
                }
            } finally {
                AssetDatabase.DeleteAsset(assetPath);
                if (File.Exists(fullPath))
                    File.Delete(fullPath);
                if (File.Exists(fullPath + ".meta"))
                    File.Delete(fullPath + ".meta");
            }
        }

        [TestCase(TextureImporterFormat.DXT1, TextureFormat.DXT1, false)]
        [TestCase(TextureImporterFormat.DXT5, TextureFormat.DXT5, true)]
        public void ImportAsset_CompressedColorFormatReplicatesDistanceBeforeCompression(
            TextureImporterFormat importerFormat, TextureFormat expectedFormat, bool hasAlpha) {
            if (SDFSVGTextureSettingsResolver.GetPlatformName(EditorUserBuildSettings.activeBuildTarget) !=
                SDFSVGTextureSettingsResolver.StandalonePlatform)
                Assert.Ignore("The DXT1 import test requires a Standalone active build target.");
            const string svg =
                "<svg xmlns='http://www.w3.org/2000/svg' width='8' height='8'>" +
                "<path d='M1 1H7V7H1Z'/></svg>";
            string fileName = $"UniMSDFCompressedColor-{Guid.NewGuid():N}.sdf.svg";
            string assetPath = $"Assets/{fileName}";
            string fullPath = Path.Combine(Application.dataPath, fileName);
            File.WriteAllText(fullPath, svg);
            try {
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
                var importer = (SDFSVGImporter)AssetImporter.GetAtPath(assetPath);
                var profile = SDFSVGTextureSettingsResolver.FindProfile(
                    importer.platformSettings, SDFSVGTextureSettingsResolver.StandalonePlatform);
                profile.overridden = true;
                profile.format = importerFormat;
                EditorUtility.SetDirty(importer);
                importer.SaveAndReimport();

                var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
                Assert.That(texture.format, Is.EqualTo(expectedFormat));
                var renderTexture = RenderTexture.GetTemporary(
                    texture.width, texture.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                var previous = RenderTexture.active;
                var readable = new Texture2D(texture.width, texture.height, TextureFormat.RGBA32, false, true);
                try {
                    Graphics.Blit(texture, renderTexture);
                    RenderTexture.active = renderTexture;
                    readable.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
                    readable.Apply();
                    float minimum = 1f, maximum = 0f;
                    foreach (Color pixel in readable.GetPixels()) {
                        Assert.That(pixel.g, Is.EqualTo(pixel.r).Within(0.08f));
                        Assert.That(pixel.b, Is.EqualTo(pixel.r).Within(0.08f));
                        if (hasAlpha)
                            Assert.That(pixel.a, Is.EqualTo(pixel.r).Within(0.08f));
                        minimum = Mathf.Min(minimum, pixel.r);
                        maximum = Mathf.Max(maximum, pixel.r);
                    }
                    Assert.That(maximum - minimum, Is.GreaterThan(0.1f));
                } finally {
                    RenderTexture.active = previous;
                    RenderTexture.ReleaseTemporary(renderTexture);
                    UnityEngine.Object.DestroyImmediate(readable);
                }
            } finally {
                AssetDatabase.DeleteAsset(assetPath);
                if (File.Exists(fullPath))
                    File.Delete(fullPath);
                if (File.Exists(fullPath + ".meta"))
                    File.Delete(fullPath + ".meta");
            }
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

        [TestCase(TextureImporterFormat.R8, SDFType.MSDF, false)]
        [TestCase(TextureImporterFormat.Alpha8, SDFType.SDF, false)]
        [TestCase(TextureImporterFormat.RGB16, SDFType.MSDF, false)]
        [TestCase(TextureImporterFormat.RGB24, SDFType.MTSDF, false)]
        [TestCase(TextureImporterFormat.RGBA32, SDFType.MTSDF, true)]
        [TestCase(TextureImporterFormat.DXT1, SDFType.MTSDF, false)]
        [TestCase(TextureImporterFormat.BC4, SDFType.MSDF, false)]
        [TestCase(TextureImporterFormat.Automatic, SDFType.MTSDF, true)]
        public void IsFormatCompatible_RequiresCorrectLayoutAndChannels(
            TextureImporterFormat format, SDFType type, bool expected) {
            Assert.That(SDFSVGTextureSettingsResolver.IsFormatCompatible(
                format, SDFSVGTextureSettingsResolver.StandalonePlatform, type), Is.EqualTo(expected));
        }

        [Test]
        public void IsFormatCompatible_FiltersPlatformsAndUnknownValues() {
            Assert.That(SDFSVGTextureSettingsResolver.IsFormatCompatible(
                TextureImporterFormat.DXT1, SDFSVGTextureSettingsResolver.StandalonePlatform, SDFType.MSDF), Is.True);
            Assert.That(SDFSVGTextureSettingsResolver.IsFormatCompatible(
                TextureImporterFormat.DXT1, SDFSVGTextureSettingsResolver.DefaultPlatform, SDFType.MSDF), Is.False);
            Assert.That(SDFSVGTextureSettingsResolver.IsFormatCompatible(
                (TextureImporterFormat)123456, SDFSVGTextureSettingsResolver.StandalonePlatform, SDFType.SDF), Is.False);
        }

        [Test]
        public void Resolve_IncompatibleSavedFormatFallsBackWithoutChangingProfile() {
            var profiles = CreateProfiles();
            var profile = SDFSVGTextureSettingsResolver.FindProfile(
                profiles, SDFSVGTextureSettingsResolver.DefaultPlatform);
            profile.format = TextureImporterFormat.R8;

            var resolved = SDFSVGTextureSettingsResolver.Resolve(
                profiles, BuildTarget.StandaloneWindows64, SDFType.MTSDF);

            Assert.That(resolved.generationFormat, Is.EqualTo(TextureFormat.RGBA32));
            Assert.That(resolved.compressionFormat, Is.Null);
            Assert.That(resolved.warning, Does.Contain("R8").And.Contain("Automatic"));
            Assert.That(profile.format, Is.EqualTo(TextureImporterFormat.R8));
        }

        [TestCase(TextureFormat.DXT1, 6, 8, true, false)]
        [TestCase(TextureFormat.DXT1, 6, 8, false, true)]
        [TestCase(TextureFormat.BC4, 6, 8, true, true)]
        [TestCase(TextureFormat.PVRTC_RGB4, 8, 4, false, false)]
        [TestCase(TextureFormat.PVRTC_RGB4, 8, 8, true, true)]
        public void CanCompressDimensions_RespectsUnityRestrictions(
            TextureFormat format, int width, int height, bool mipmaps, bool expected) {
            Assert.That(SDFSVGTextureSettingsResolver.CanCompressDimensions(
                format, width, height, mipmaps), Is.EqualTo(expected));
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
                    new CreateSpriteInvocation(texture, settings).Invoke);

                settings.pixelsPerUnit = 100f;
                settings.border = new Vector4(9f, 0f, 0f, 0f);
                Assert.Throws<ArgumentOutOfRangeException>(
                    new CreateSpriteInvocation(texture, settings).Invoke);
            } finally {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        [TestCase("Assets/Icon.sdf.svg", "Icon")]
        [TestCase("Assets/Icon.msdf.svg", "Icon")]
        [TestCase("Assets/Icon.svg", "Icon")]
        public void GetSpriteName_StripsCompoundSuffix(string path, string expected) {
            Assert.That(SDFSVGImporter.GetAssetName(path), Is.EqualTo(expected));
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

        private static bool IsSprite(UnityEngine.Object asset) => asset is Sprite;

        private sealed class CreateSpriteInvocation {
            private readonly Texture2D texture;
            private readonly SDFSVGSpriteSettings settings;

            public CreateSpriteInvocation(Texture2D texture, SDFSVGSpriteSettings settings) {
                this.texture = texture;
                this.settings = settings;
            }

            public void Invoke() {
                Sprite sprite = SDFSVGSpriteFactory.Create(
                    texture, new Rect(0f, 0f, 8f, 8f), "Icon", settings);
                UnityEngine.Object.DestroyImmediate(sprite);
            }
        }
    }
}
