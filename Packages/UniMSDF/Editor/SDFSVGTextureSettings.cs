using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace UniMSDF {
    [Serializable]
    public sealed class SDFSVGTexturePlatformSettings {
        public string name = "Default";
        public bool overridden;
        public int maxTextureSize = 2048;
        public TextureResizeAlgorithm resizeAlgorithm = TextureResizeAlgorithm.Mitchell;
        public TextureImporterFormat format = TextureImporterFormat.Automatic;
        public TextureImporterCompression textureCompression = TextureImporterCompression.Uncompressed;
        [Range(0, 100)] public int compressionQuality = 50;
        public bool crunchedCompression;

        public SDFSVGTexturePlatformSettings() { }

        public SDFSVGTexturePlatformSettings(string name, bool overridden, TextureFormat legacyFormat, int legacyQuality) {
            this.name = name;
            this.overridden = overridden;
            format = legacyFormat == SDFSVGImporter.NoLegacyTextureFormat ?
                TextureImporterFormat.Automatic : ToImporterFormat(legacyFormat);
            compressionQuality = legacyQuality;
            textureCompression = legacyFormat != SDFSVGImporter.NoLegacyTextureFormat &&
                GraphicsFormatUtility.IsCompressedFormat(legacyFormat) ?
                TextureImporterCompression.Compressed :
                TextureImporterCompression.Uncompressed;
        }

        public SDFSVGTexturePlatformSettings Copy() => new SDFSVGTexturePlatformSettings {
            name = name,
            overridden = overridden,
            maxTextureSize = maxTextureSize,
            resizeAlgorithm = resizeAlgorithm,
            format = format,
            textureCompression = textureCompression,
            compressionQuality = compressionQuality,
            crunchedCompression = crunchedCompression,
        };

        private static TextureImporterFormat ToImporterFormat(TextureFormat format) =>
            Enum.TryParse(format.ToString(), out TextureImporterFormat result) ? result : TextureImporterFormat.Automatic;
    }

    public readonly struct ResolvedSDFSVGTextureSettings {
        public readonly string platformName;
        public readonly TextureFormat generationFormat;
        public readonly TextureFormat? compressionFormat;
        public readonly int maxTextureSize;
        public readonly TextureResizeAlgorithm resizeAlgorithm;
        public readonly int compressionQuality;
        public readonly bool crunchedCompression;

        public ResolvedSDFSVGTextureSettings(
            string platformName,
            TextureFormat generationFormat,
            TextureFormat? compressionFormat,
            int maxTextureSize,
            TextureResizeAlgorithm resizeAlgorithm,
            int compressionQuality,
            bool crunchedCompression) {
            this.platformName = platformName;
            this.generationFormat = generationFormat;
            this.compressionFormat = compressionFormat;
            this.maxTextureSize = maxTextureSize;
            this.resizeAlgorithm = resizeAlgorithm;
            this.compressionQuality = compressionQuality;
            this.crunchedCompression = crunchedCompression;
        }
    }

    public static class SDFSVGTextureSettingsResolver {
        public const string DefaultPlatform = "Default";
        public const string StandalonePlatform = "Standalone";
        public const string AndroidPlatform = "Android";
        public const string IPhonePlatform = "iPhone";
        public static readonly string[] PlatformNames = {
            DefaultPlatform,
            StandalonePlatform,
            AndroidPlatform,
            IPhonePlatform,
        };

        public static void EnsureProfiles(ref List<SDFSVGTexturePlatformSettings> profiles, TextureFormat legacyFormat, int legacyQuality) {
            bool isNewCollection = profiles == null || profiles.Count == 0;
            profiles ??= new List<SDFSVGTexturePlatformSettings>();
            foreach (string name in PlatformNames) {
                bool found = false;
                foreach (SDFSVGTexturePlatformSettings profile in profiles) {
                    if (string.Equals(profile.name, name, StringComparison.OrdinalIgnoreCase)) {
                        found = true;
                        break;
                    }
                }
                if (!found)
                    profiles.Add(new SDFSVGTexturePlatformSettings(
                        name, name == DefaultPlatform, legacyFormat, legacyQuality));
            }
            SDFSVGTexturePlatformSettings defaultProfile = FindProfile(profiles, DefaultPlatform);
            if (isNewCollection) {
                // A newly added collection is the old single-profile asset migration.
                if (legacyFormat != SDFSVGImporter.NoLegacyTextureFormat)
                    defaultProfile.format = ToImporterFormat(legacyFormat, defaultProfile.format);
                defaultProfile.compressionQuality = Mathf.Clamp(legacyQuality, 0, 100);
            }
            defaultProfile.overridden = true;
        }

        public static SDFSVGTexturePlatformSettings FindProfile(IList<SDFSVGTexturePlatformSettings> profiles, string platformName) {
            foreach (SDFSVGTexturePlatformSettings profile in profiles)
                if (string.Equals(profile.name, platformName, StringComparison.OrdinalIgnoreCase))
                    return profile;
            throw new ArgumentException($"Unknown UniMSDF texture platform '{platformName}'.", nameof(platformName));
        }

        public static string GetPlatformName(BuildTarget buildTarget) => buildTarget switch {
            BuildTarget.StandaloneWindows or
            BuildTarget.StandaloneWindows64 or
            BuildTarget.StandaloneOSX or
            BuildTarget.StandaloneLinux64 => StandalonePlatform,
            BuildTarget.Android => AndroidPlatform,
            BuildTarget.iOS => IPhonePlatform,
            _ => DefaultPlatform,
        };

        public static SDFSVGTexturePlatformSettings ResolveProfile(IList<SDFSVGTexturePlatformSettings> profiles, BuildTarget buildTarget) {
            string platformName = GetPlatformName(buildTarget);
            if (platformName != DefaultPlatform) {
                SDFSVGTexturePlatformSettings platform = FindProfile(profiles, platformName);
                if (platform.overridden)
                    return platform;
            }
            return FindProfile(profiles, DefaultPlatform);
        }

        public static ResolvedSDFSVGTextureSettings Resolve(IList<SDFSVGTexturePlatformSettings> profiles, BuildTarget buildTarget, SDFType sdfType) {
            SDFSVGTexturePlatformSettings profile = ResolveProfile(profiles, buildTarget);
            string platformName = GetPlatformName(buildTarget);
            int channels = MSDFGenerator.RequiredChannelCount(sdfType);
            TextureFormat generationFormat = GetUncompressedFormat(profile.format, channels);
            TextureFormat? compressionFormat = GetCompressionFormat(
                profile, platformName, channels, generationFormat);
            int compressionQuality = profile.textureCompression switch {
                TextureImporterCompression.CompressedLQ => 25,
                TextureImporterCompression.CompressedHQ => 90,
                _ => Mathf.Clamp(profile.compressionQuality, 0, 100),
            };
            return new ResolvedSDFSVGTextureSettings(
                platformName,
                generationFormat,
                compressionFormat,
                profile.maxTextureSize,
                profile.resizeAlgorithm,
                compressionQuality,
                profile.crunchedCompression && compressionFormat.HasValue);
        }

        internal static TextureFormat GetUncompressedFormat(TextureImporterFormat importerFormat, int channels) {
            int automaticValue = (int)importerFormat;
            if (automaticValue == -2)
                return channels switch {
                    1 => TextureFormat.R16,
                    3 => TextureFormat.RGB48,
                    4 => TextureFormat.RGBA64,
                    _ => throw new ArgumentOutOfRangeException(nameof(channels)),
                };
            if (automaticValue == -6 || automaticValue == -7)
                return channels == 1 ? TextureFormat.RFloat : TextureFormat.RGBAFloat;
            if (IsAutomaticFormat(importerFormat))
                return GetPortableFormat(channels);
            if (!GraphicsFormatUtility.IsCompressedFormat(MapFormat(importerFormat)))
                return MapFormat(importerFormat);
            return GetPortableFormat(channels);
        }

        private static TextureFormat? GetCompressionFormat(SDFSVGTexturePlatformSettings profile, string platformName, int channels, TextureFormat generationFormat) {
            TextureFormat explicitFormat = IsAutomaticFormat(profile.format) ?
                generationFormat :
                MapFormat(profile.format);
            if (GraphicsFormatUtility.IsCompressedFormat(explicitFormat))
                return explicitFormat;
            if (profile.textureCompression == TextureImporterCompression.Uncompressed &&
                (int)profile.format != -5 &&
                (int)profile.format != -7)
                return null;
            return GetAutomaticCompressedFormat(
                platformName,
                channels,
                profile.crunchedCompression ||
                (int)profile.format == -5);
        }

        private static bool IsAutomaticFormat(TextureImporterFormat format) =>
            (int)format < 0;

        private static TextureFormat GetPortableFormat(int channels) => channels switch {
            1 => TextureFormat.R8,
            3 => TextureFormat.RGB24,
            4 => TextureFormat.RGBA32,
            _ => throw new ArgumentOutOfRangeException(nameof(channels)),
        };

        private static TextureFormat GetAutomaticCompressedFormat(string platformName, int channels, bool crunched) =>
            platformName switch {
            AndroidPlatform when channels == 3 => crunched ?
                TextureFormat.ETC_RGB4Crunched : TextureFormat.ETC2_RGB,
            AndroidPlatform => crunched && channels > 1 ?
                TextureFormat.ETC2_RGBA8Crunched :
                channels == 1 ? TextureFormat.EAC_R : TextureFormat.ETC2_RGBA8,
            IPhonePlatform => channels == 3 ? TextureFormat.PVRTC_RGB4 : TextureFormat.PVRTC_RGBA4,
            StandalonePlatform or _ when channels == 3 => crunched ?
                TextureFormat.DXT1Crunched : TextureFormat.DXT1,
            StandalonePlatform or _ => crunched ?
                channels == 1 ? TextureFormat.DXT1Crunched : TextureFormat.DXT5Crunched :
                channels == 1 ? TextureFormat.BC4 : TextureFormat.BC7,
        };

        private static TextureFormat MapFormat(TextureImporterFormat format) {
            if (Enum.TryParse(format.ToString(), out TextureFormat result))
                return result;
            return TextureFormat.RGBA32;
        }

        private static TextureImporterFormat ToImporterFormat(TextureFormat legacyFormat, TextureImporterFormat fallback) =>
            Enum.TryParse(legacyFormat.ToString(), out TextureImporterFormat result) ? result : fallback;
    }
}
