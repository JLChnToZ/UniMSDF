using System;
using System.Collections.Generic;
using UniMSDF.MSDFGenCSharp;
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
        public readonly string warning;

        public ResolvedSDFSVGTextureSettings(
            string platformName,
            TextureFormat generationFormat,
            TextureFormat? compressionFormat,
            int maxTextureSize,
            TextureResizeAlgorithm resizeAlgorithm,
            int compressionQuality,
            bool crunchedCompression,
            string warning = null) {
            this.platformName = platformName;
            this.generationFormat = generationFormat;
            this.compressionFormat = compressionFormat;
            this.maxTextureSize = maxTextureSize;
            this.resizeAlgorithm = resizeAlgorithm;
            this.compressionQuality = compressionQuality;
            this.crunchedCompression = crunchedCompression;
            this.warning = warning;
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
            TextureImporterFormat selectedFormat = profile.format;
            string warning = null;
            if (!IsFormatCompatible(selectedFormat, profile.name, sdfType)) {
                warning = $"Format {selectedFormat} is incompatible with {sdfType} on {profile.name}; using Automatic.";
                selectedFormat = TextureImporterFormat.Automatic;
            }
            TextureFormat generationFormat = GetUncompressedFormat(selectedFormat, channels);
            if (generationFormat == TextureFormat.RGB48) {
                generationFormat = TextureFormat.RGBA64;
                warning = "RGB48 is not portable for GPU sampling; using RGBA64 instead.";
            }
            TextureFormat? compressionFormat = GetCompressionFormat(
                profile, selectedFormat, platformName, channels, generationFormat);
            if (channels == 1 && compressionFormat.HasValue) {
                int compressedChannels = CompressedChannelCount(compressionFormat.Value);
                int sourceChannels = (int)GraphicsFormatUtility.GetComponentCount(
                    GraphicsFormatUtility.GetGraphicsFormat(generationFormat, false));
                if (sourceChannels < compressedChannels)
                    generationFormat = TextureFormat.RGBA32;
            }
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
                profile.crunchedCompression && compressionFormat.HasValue,
                warning);
        }

        public static bool IsFormatCompatible(TextureImporterFormat format, string platformName, SDFType type) {
            int channels = MSDFGenerator.RequiredChannelCount(type);
            if (IsAutomaticFormat(format)) {
                if (!Enum.IsDefined(typeof(TextureImporterFormat), format) || (int)format == -7)
                    return false;
                if ((int)format == -5 &&
                    (platformName == DefaultPlatform || platformName == IPhonePlatform ||
                    (platformName == AndroidPlatform && channels == 1)))
                    return false;
                return true;
            }
            if (!TryMapFormat(format, out TextureFormat textureFormat))
                return false;
            if (!IsPlatformFormatValid(format, platformName))
                return false;
            if (!GraphicsFormatUtility.IsCompressedFormat(textureFormat))
                return MSDFBitmapPacker.CanPack(
                    GraphicsFormatUtility.GetLinearFormat(GraphicsFormatUtility.GetGraphicsFormat(textureFormat, false)),
                    channels);
            return CompressedChannelCount(textureFormat) >= channels;
        }

        private static bool IsPlatformFormatValid(TextureImporterFormat format, string platformName) {
            if (platformName == DefaultPlatform)
                return IsPlatformFormatValid(format, StandalonePlatform) &&
                    IsPlatformFormatValid(format, AndroidPlatform) &&
                    IsPlatformFormatValid(format, IPhonePlatform);
            if (platformName == StandalonePlatform)
                return TextureImporter.IsPlatformTextureFormatValid(TextureImporterType.Default, BuildTarget.StandaloneWindows64, format) &&
                    TextureImporter.IsPlatformTextureFormatValid(TextureImporterType.Default, BuildTarget.StandaloneOSX, format) &&
                    TextureImporter.IsPlatformTextureFormatValid(TextureImporterType.Default, BuildTarget.StandaloneLinux64, format);
            BuildTarget target = platformName switch {
                AndroidPlatform => BuildTarget.Android,
                IPhonePlatform => BuildTarget.iOS,
                _ => BuildTarget.NoTarget,
            };
            return target != BuildTarget.NoTarget &&
                TextureImporter.IsPlatformTextureFormatValid(TextureImporterType.Default, target, format);
        }

        private static int CompressedChannelCount(TextureFormat format) => format switch {
            TextureFormat.BC4 or TextureFormat.EAC_R => 1,
            TextureFormat.BC5 or TextureFormat.EAC_RG => 2,
            TextureFormat.DXT1 or TextureFormat.DXT1Crunched or
            TextureFormat.ETC_RGB4 or TextureFormat.ETC_RGB4Crunched or
            TextureFormat.ETC2_RGB or TextureFormat.PVRTC_RGB2 or TextureFormat.PVRTC_RGB4 => 3,
            TextureFormat.DXT5 or TextureFormat.DXT5Crunched or TextureFormat.BC7 or
            TextureFormat.ETC2_RGBA8 or TextureFormat.ETC2_RGBA8Crunched or
            TextureFormat.PVRTC_RGBA2 or TextureFormat.PVRTC_RGBA4 or
            TextureFormat.ASTC_4x4 or TextureFormat.ASTC_5x5 or TextureFormat.ASTC_6x6 or
            TextureFormat.ASTC_8x8 or TextureFormat.ASTC_10x10 or TextureFormat.ASTC_12x12 => 4,
            _ => 0,
        };

        public static bool CanCompressDimensions(TextureFormat format, int width, int height, bool mipmaps) {
            bool powerOfTwo = Mathf.IsPowerOfTwo(width) && Mathf.IsPowerOfTwo(height);
            if (format == TextureFormat.PVRTC_RGB2 || format == TextureFormat.PVRTC_RGBA2 ||
                format == TextureFormat.PVRTC_RGB4 || format == TextureFormat.PVRTC_RGBA4)
                return powerOfTwo && width == height;
            if (!mipmaps || powerOfTwo)
                return true;
            return format == TextureFormat.BC4 || format == TextureFormat.BC5 ||
                format == TextureFormat.DXT1Crunched || format == TextureFormat.DXT5Crunched ||
                format == TextureFormat.ETC_RGB4Crunched || format == TextureFormat.ETC2_RGBA8Crunched ||
                format == TextureFormat.ASTC_4x4 || format == TextureFormat.ASTC_5x5 ||
                format == TextureFormat.ASTC_6x6 || format == TextureFormat.ASTC_8x8 ||
                format == TextureFormat.ASTC_10x10 || format == TextureFormat.ASTC_12x12;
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
            if (TryMapFormat(importerFormat, out TextureFormat mapped) &&
                !GraphicsFormatUtility.IsCompressedFormat(mapped))
                return mapped;
            return GetPortableFormat(channels);
        }

        private static TextureFormat? GetCompressionFormat(SDFSVGTexturePlatformSettings profile, TextureImporterFormat selectedFormat, string platformName, int channels, TextureFormat generationFormat) {
            TextureFormat explicitFormat = IsAutomaticFormat(selectedFormat) ?
                generationFormat :
                TryMapFormat(selectedFormat, out TextureFormat mapped) ? mapped : generationFormat;
            if (GraphicsFormatUtility.IsCompressedFormat(explicitFormat))
                return explicitFormat;
            if (profile.textureCompression == TextureImporterCompression.Uncompressed &&
                (int)selectedFormat != -5 &&
                (int)selectedFormat != -7)
                return null;
            return GetAutomaticCompressedFormat(
                platformName,
                channels,
                profile.crunchedCompression ||
                (int)selectedFormat == -5);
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

        private static bool TryMapFormat(TextureImporterFormat format, out TextureFormat result) {
            result = default;
            if (format == TextureImporterFormat.ETC2_RGB4) {
                result = TextureFormat.ETC2_RGB;
                return true;
            }
            return Enum.IsDefined(typeof(TextureImporterFormat), format) &&
                Enum.TryParse(format.ToString(), out result) &&
                Enum.IsDefined(typeof(TextureFormat), result);
        }

        private static TextureImporterFormat ToImporterFormat(TextureFormat legacyFormat, TextureImporterFormat fallback) =>
            Enum.TryParse(legacyFormat.ToString(), out TextureImporterFormat result) ? result : fallback;
    }
}
