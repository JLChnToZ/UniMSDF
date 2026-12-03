using System;
using System.Collections.Generic;
using System.IO;
using UniMSDF.MSDFGenCSharp;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace UniMSDF {
    [ScriptedImporter(7, "sdf.svg", AllowCaching = true)]
    public class SDFSVGImporter : ScriptedImporter {
        internal const TextureFormat NoLegacyTextureFormat = (TextureFormat)(-1);
        static Shader previewShader;
        static Material previewMaterial;

        [HideInInspector]
        [Tooltip("Legacy serialization for filename-default mode and explicit generation-mode overrides.")]
        public bool useSuffixDefault = true;

        [Tooltip("Generation mode override. The filename selects the default mode unless a different mode is selected in the inspector.")]
        public SDFType sdfType = SDFType.MSDF;

        [Tooltip("Uncompressed distance texture format, or a block-compressed target to apply after valid distance data has been generated.")]
        public TextureFormat textureFormat = NoLegacyTextureFormat;

        [Tooltip("Lower signed-distance limit in source units. It must be finite and smaller than the upper limit.")]
        public float distanceRangeLower = -1f;

        [Tooltip("Upper signed-distance limit in source units. It must be finite and greater than the lower limit.")]
        public float distanceRangeUpper = 1f;

        [Min(0.0001f)]
        [Tooltip("Texture texels per SVG source-coordinate unit, before power-of-two framing.")]
        public float scale = 1;

        [HideInInspector]
        // Retained to migrate importer settings serialized before the filter dropdown.
        public bool mipmap;

        [Tooltip("Mipmap generation and downsampling filter. None disables mipmaps.")]
        public SDFMipFilter mipmapFilter = SDFMipFilter.None;

        [Tooltip("How dimensions rounded to power-of-two values affect geometry.")]
        public PowerOfTwoStrategy powerOfTwoStrategy = PowerOfTwoStrategy.None;

        [Tooltip("Combine overlapping contours while resolving the signed distance.")]
        public bool overlapSupport = true;

        [Tooltip("MSDF/MTSDF error-correction configuration.")]
        public ErrorCorrectionConfig errorCorrection = ErrorCorrectionConfig.Default;

        [Tooltip("Strategy used to assign alternating edge colors.")]
        public EdgeColoringStrategy edgeColoring = EdgeColoringStrategy.Simple;

        [Tooltip("Angle threshold in radians used by edge-coloring strategies. The reference default is 3 radians.")]
        public float edgeColoringAngleThreshold = 3.0f;

        [Tooltip("Deterministic MSDF edge-coloring seed. Zero selects the generator's stable default.")]
        public ulong edgeColoringSeed = 0;

        [Range(0, 100)]
        [Tooltip("Quality used when compressing the generated uncompressed texture.")]
        public int compressionQuality = 50;

        [HideInInspector]
        public List<SDFSVGTexturePlatformSettings> platformSettings;

        [Tooltip("Create one Sprite sub-asset cropped to the original SVG viewport.")]
        public SDFSVGSpriteSettings sprite = new SDFSVGSpriteSettings();

        public override void OnImportAsset(AssetImportContext ctx) {
            Texture2D texture = null, thumb = null;
            Sprite spriteAsset = null;
            try {
                if (!File.Exists(ctx.assetPath)) {
                    ctx.LogImportError($"UniMSDF import failed: source file not found at '{ctx.assetPath}'.");
                    return;
                }

                EnsurePlatformSettings();
                SDFType resolvedType = ResolveType(ctx.assetPath);
                ResolvedSDFSVGTextureSettings textureSettings =
                    SDFSVGTextureSettingsResolver.Resolve(
                        platformSettings, ctx.selectedBuildTarget, resolvedType);
                MSDFGenerationResult result = MSDFGenerator.GenerateWithLayout(new GeneratorConfig {
                    sdfType = resolvedType,
                    graphicsFormat = GraphicsFormatUtility.GetGraphicsFormat(
                        textureSettings.generationFormat, false),
                    distanceRange = new UniMSDF.MSDFGenCSharp.Range(distanceRangeLower, distanceRangeUpper),
                    maxTextureSize = textureSettings.maxTextureSize,
                    resizeAlgorithm = ToResizeAlgorithm(textureSettings.resizeAlgorithm),
                    scale = scale,
                    mipmapFilter = ResolveMipFilter(mipmap, mipmapFilter),
                    powerOfTwoStrategy = powerOfTwoStrategy,
                    overlapSupport = overlapSupport,
                    errorCorrection = errorCorrection,
                    edgeColoring = edgeColoring,
                    edgeColoringAngleThreshold = edgeColoringAngleThreshold,
                    edgeColoringSeed = edgeColoringSeed,
                }, File.ReadAllText(ctx.assetPath));
                texture = result.texture;

                texture.name = Path.GetFileNameWithoutExtension(ctx.assetPath);
                if (textureSettings.compressionFormat.HasValue) {
                    EditorUtility.CompressTexture(
                        texture,
                        textureSettings.compressionFormat.Value,
                        textureSettings.compressionQuality);
                }

                thumb = GenerateThumb(texture, result.viewportRect);
                ctx.AddObjectToAsset("MainTexture", texture, thumb);
                ctx.SetMainObject(texture);

                if (sprite != null && sprite.createSprite) {
                    spriteAsset = SDFSVGSpriteFactory.Create(
                        texture,
                        result.viewportRect,
                        GetSpriteName(ctx.assetPath),
                        sprite
                    );
                    ctx.AddObjectToAsset("MainSprite", spriteAsset);
                }
            } catch (Exception ex) {
                if (spriteAsset != null) DestroyImmediate(spriteAsset);
                if (texture != null) DestroyImmediate(texture);
                if (thumb != null) DestroyImmediate(thumb);
                ctx.LogImportError(
                    $"UniMSDF failed to import '{ctx.assetPath}' as distance texture: " +
                    $"{ex.GetType().Name}: {ex.Message}");
            }
        }

        internal SDFType ResolveType(string assetPath) =>
            ResolveType(useSuffixDefault, sdfType, assetPath);

        public static SDFMipFilter ResolveMipFilter(
            bool legacyMipmap,
            SDFMipFilter selectedFilter) =>
            selectedFilter == SDFMipFilter.None && legacyMipmap ?
                SDFMipFilter.Box : selectedFilter;

        public static SDFType ResolveType(bool useSuffix, SDFType explicitType, string assetPath) {
            if (!useSuffix)
                return explicitType;
            if (assetPath.EndsWith(".sdf.svg", StringComparison.OrdinalIgnoreCase))
                return SDFType.SDF;
            if (assetPath.EndsWith(".msdf.svg", StringComparison.OrdinalIgnoreCase))
                return SDFType.MSDF;
            throw new ArgumentException(
                $"'{assetPath}' is not a compound UniMSDF asset. Rename it to .sdf.svg or .msdf.svg.",
                nameof(assetPath));
        }

        public static bool IsSupportedPath(string assetPath) =>
            assetPath.EndsWith(".sdf.svg", StringComparison.OrdinalIgnoreCase) ||
            assetPath.EndsWith(".msdf.svg", StringComparison.OrdinalIgnoreCase);

        public static string GetSpriteName(string assetPath) {
            string name = Path.GetFileName(assetPath);
            const string sdfSuffix = ".sdf.svg";
            const string msdfSuffix = ".msdf.svg";
            if (name.EndsWith(sdfSuffix, StringComparison.OrdinalIgnoreCase))
                return name.Substring(0, name.Length - sdfSuffix.Length);
            if (name.EndsWith(msdfSuffix, StringComparison.OrdinalIgnoreCase))
                return name.Substring(0, name.Length - msdfSuffix.Length);
            return Path.GetFileNameWithoutExtension(name);
        }

        internal static TextureFormat GetGenerationFormat(TextureFormat requestedFormat, SDFType type) {
            if (!GraphicsFormatUtility.IsCompressedFormat(requestedFormat))
                return requestedFormat;

            return MSDFGenerator.RequiredChannelCount(type) == 1 ? TextureFormat.R8 : TextureFormat.RGBA32;
        }

        internal void EnsurePlatformSettings() =>
            SDFSVGTextureSettingsResolver.EnsureProfiles(ref platformSettings, textureFormat, compressionQuality);

        private static MSDFResizeAlgorithm ToResizeAlgorithm(TextureResizeAlgorithm algorithm) =>
            algorithm == TextureResizeAlgorithm.Bilinear ? MSDFResizeAlgorithm.Bilinear : MSDFResizeAlgorithm.Mitchell;

        private static Texture2D GenerateThumb(Texture2D source, Rect rect) {
            const int thumbSize = 16;
            if (previewMaterial == null) {
                if (previewShader == null) previewShader = Shader.Find("Unlit/MSDF Preview");
                previewMaterial = new Material(previewShader);
            }
            var material = previewMaterial;
            float width = rect.width;
            float height = rect.height;
            if (width > height) {
                height *= thumbSize / width;
                width = thumbSize;
            } else {
                width *= thumbSize / height;
                height = thumbSize;
            }
            float scaleX = width / rect.width;
            float scaleY = height / rect.height;
            var renderTexture = RenderTexture.GetTemporary(Mathf.CeilToInt(source.width * scaleX), Mathf.CeilToInt(source.height * scaleY));
            var previous = RenderTexture.active;
            RenderTexture.active = renderTexture;
            Graphics.Blit(source, renderTexture, material);
            var result = new Texture2D(Mathf.CeilToInt(width), Mathf.CeilToInt(height), TextureFormat.RGBA32, false);
            result.ReadPixels(new Rect(rect.x * scaleX, rect.y * scaleY, width, height), 0, 0);
            result.Apply();
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(renderTexture);
            return result;
        }
    }
}
