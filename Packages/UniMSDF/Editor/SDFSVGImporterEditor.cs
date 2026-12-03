using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace UniMSDF {
    [CustomEditor(typeof(SDFSVGImporter), true)]
    public sealed class SDFSVGImporterEditor : ScriptedImporterEditor {
        private static readonly Dictionary<string, GUIContent> CachedContent =
            new Dictionary<string, GUIContent>(StringComparer.Ordinal);
        private static readonly int[] MaxTextureSizes =
            { 32, 64, 128, 256, 512, 1024, 2048, 4096, 8192, 16384 };
        private static readonly string[] MaxTextureSizeLabels =
            Array.ConvertAll(MaxTextureSizes, value => value.ToString());
        private int selectedPlatform;
        private GUIContent activeTargetSummary;
        private ResolvedSDFSVGTextureSettings? lastResolvedSettings;

        public override void OnEnable() {
            base.OnEnable();
            ((SDFSVGImporter)target).EnsurePlatformSettings();
        }

        public override void OnInspectorGUI() {
            serializedObject.Update();

            var importer = (SDFSVGImporter)target;
            EditorGUILayout.HelpBox(
                "UniMSDF claims only compound .sdf.svg and .msdf.svg assets. The filename selects the default generation mode; choose another mode below to override it.",
                MessageType.Info
            );
            DrawGenerationMode(importer);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Distance Texture", EditorStyles.boldLabel);
            DrawPlatformSettings();
            DrawDistanceRange();
            Property(nameof(SDFSVGImporter.scale), "Scale");
            Property(nameof(SDFSVGImporter.powerOfTwoStrategy), "Power-of-Two Sizing");
            DrawMipmapFilter();

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Sprite", EditorStyles.boldLabel);
            DrawSpriteSettings();

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Generation Quality", EditorStyles.boldLabel);
            Property(nameof(SDFSVGImporter.overlapSupport), "Overlap Support");
            Property(nameof(SDFSVGImporter.errorCorrection), "Error Correction");
            Property(nameof(SDFSVGImporter.edgeColoring), "Edge Coloring");
            Property(nameof(SDFSVGImporter.edgeColoringAngleThreshold), "Edge Coloring Angle (Radians)");
            Property(nameof(SDFSVGImporter.edgeColoringSeed), "Edge Coloring Seed");

            EditorGUILayout.HelpBox(
                "Texture data is linear. SDF/PSDF require one channel; MSDF requires RGB and MTSDF requires RGBA. Compressed targets are produced from an appropriate uncompressed texture after generation.",
                MessageType.None
            );

            serializedObject.ApplyModifiedProperties();
            ApplyRevertGUI();
        }

        private void DrawGenerationMode(SDFSVGImporter importer) {
            SerializedProperty useSuffixDefault = serializedObject.FindProperty(
                nameof(SDFSVGImporter.useSuffixDefault));
            SerializedProperty sdfType = serializedObject.FindProperty(
                nameof(SDFSVGImporter.sdfType));
            SDFType defaultType = SDFSVGImporter.ResolveType(
                true, SDFType.MSDF, importer.assetPath);
            SDFType selectedType = useSuffixDefault.boolValue ?
                defaultType : (SDFType)sdfType.enumValueIndex;

            EditorGUI.BeginChangeCheck();
            selectedType = (SDFType)EditorGUILayout.EnumPopup(
                Content(
                    "generationMode",
                    "Generation Mode",
                    "Defaults to SDF for .sdf.svg or MSDF for .msdf.svg. Selecting a different mode overrides the filename default."),
                selectedType
            );
            if (EditorGUI.EndChangeCheck()) {
                sdfType.enumValueIndex = (int)selectedType;
                useSuffixDefault.boolValue = selectedType == defaultType;
            }
        }

        private void DrawMipmapFilter() {
            SerializedProperty mipmap = serializedObject.FindProperty(
                nameof(SDFSVGImporter.mipmap));
            SerializedProperty mipmapFilter = serializedObject.FindProperty(
                nameof(SDFSVGImporter.mipmapFilter));
            if (mipmap.boolValue && mipmapFilter.enumValueIndex == (int)SDFMipFilter.None) {
                mipmapFilter.enumValueIndex = (int)SDFMipFilter.Box;
                mipmap.boolValue = false;
            }
            EditorGUILayout.PropertyField(
                mipmapFilter,
                Content(
                    "mipmapFilter",
                    "Mipmap Filter",
                    "None disables mipmaps. Box and Kaiser generate mip levels with the selected downsampling filter.")
            );
        }

        private void DrawSpriteSettings() {
            SerializedProperty sprite = serializedObject.FindProperty(
                nameof(SDFSVGImporter.sprite));
            SerializedProperty createSprite = sprite.FindPropertyRelative(
                nameof(SDFSVGSpriteSettings.createSprite));
            EditorGUILayout.PropertyField(
                createSprite, Content("createSprite", "Create Sprite"));
            if (createSprite.boolValue) {
                EditorGUILayout.PropertyField(
                    sprite.FindPropertyRelative(nameof(SDFSVGSpriteSettings.pixelsPerUnit)),
                    Content("spritePpu", "Pixels Per Unit")
                );
                EditorGUILayout.PropertyField(
                    sprite.FindPropertyRelative(nameof(SDFSVGSpriteSettings.meshType)),
                    Content("spriteMeshType", "Mesh Type")
                );
                EditorGUILayout.IntSlider(
                    sprite.FindPropertyRelative(nameof(SDFSVGSpriteSettings.extrude)),
                    0, 32, Content("spriteExtrude", "Extrude Edges")
                );
                SerializedProperty alignment = sprite.FindPropertyRelative(nameof(SDFSVGSpriteSettings.alignment));
                EditorGUILayout.PropertyField(alignment, Content("spriteAlignment", "Pivot"));
                if ((SpriteAlignment)alignment.intValue == SpriteAlignment.Custom)
                    EditorGUILayout.PropertyField(
                        sprite.FindPropertyRelative(nameof(SDFSVGSpriteSettings.customPivot)),
                        Content("spriteCustomPivot", "Custom Pivot")
                    );
                DrawSpriteBorder(sprite.FindPropertyRelative(nameof(SDFSVGSpriteSettings.border)));
                EditorGUILayout.PropertyField(
                    sprite.FindPropertyRelative(nameof(SDFSVGSpriteSettings.generateFallbackPhysicsShape)),
                    Content("spritePhysics", "Generate Physics Shape")
                );
                EditorGUILayout.HelpBox(
                    "Single mode only. The Sprite is automatically cropped to the original SVG viewport; " +
                    "power-of-two and platform padding remains on the Texture sub-asset.",
                    MessageType.Info
                );
            }
        }

        private void DrawPlatformSettings() {
            SerializedProperty profiles = serializedObject.FindProperty(
                nameof(SDFSVGImporter.platformSettings));
            if (profiles == null || profiles.arraySize == 0) {
                EditorGUILayout.HelpBox(
                    "Platform settings are unavailable. Reimport the asset to migrate legacy settings.",
                    MessageType.Warning
                );
                return;
            }

            string[] labels = SDFSVGTextureSettingsResolver.PlatformNames;
            selectedPlatform = GUILayout.Toolbar(selectedPlatform, labels);
            SerializedProperty profile = FindProfile(profiles, labels[selectedPlatform]);
            if (profile == null)
                return;

            bool isDefault = selectedPlatform == 0;
            SerializedProperty overridden = profile.FindPropertyRelative(
                nameof(SDFSVGTexturePlatformSettings.overridden));
            if (!isDefault)
                EditorGUILayout.PropertyField(
                    overridden,
                    Content($"platformOverride{selectedPlatform}", $"Override for {labels[selectedPlatform]}")
                );
            else
                EditorGUILayout.HelpBox("These settings apply when a build target does not have an active override.", MessageType.None);

            using (new EditorGUI.DisabledScope(!isDefault && !overridden.boolValue))
                DrawProfile(profile);

            ResolvedSDFSVGTextureSettings resolved = SDFSVGTextureSettingsResolver.Resolve(
                ((SDFSVGImporter)target).platformSettings,
                EditorUserBuildSettings.activeBuildTarget,
                ((SDFSVGImporter)target).ResolveType(((SDFSVGImporter)target).assetPath)
            );
            UpdateActiveTargetSummary(resolved);
            EditorGUILayout.HelpBox(activeTargetSummary.text, MessageType.None);
        }

        private static SerializedProperty FindProfile(SerializedProperty profiles, string name) {
            for (int i = 0; i < profiles.arraySize; ++i) {
                SerializedProperty profile = profiles.GetArrayElementAtIndex(i);
                if (string.Equals(
                    profile.FindPropertyRelative(nameof(SDFSVGTexturePlatformSettings.name)).stringValue,
                    name,
                    StringComparison.OrdinalIgnoreCase)
                ) return profile;
            }
            return null;
        }

        private void DrawProfile(SerializedProperty profile) {
            SerializedProperty maxSize = profile.FindPropertyRelative(nameof(SDFSVGTexturePlatformSettings.maxTextureSize));
            maxSize.intValue = EditorGUILayout.IntPopup(
                "Max Size",
                maxSize.intValue,
                MaxTextureSizeLabels,
                MaxTextureSizes);

            EditorGUILayout.PropertyField(
                profile.FindPropertyRelative(nameof(SDFSVGTexturePlatformSettings.resizeAlgorithm)),
                Content("resizeAlgorithm", "Resize Algorithm")
            );
            EditorGUILayout.PropertyField(
                profile.FindPropertyRelative(nameof(SDFSVGTexturePlatformSettings.format)),
                Content("textureFormat", "Format")
            );
            SerializedProperty compression = profile.FindPropertyRelative(nameof(SDFSVGTexturePlatformSettings.textureCompression));
            EditorGUILayout.PropertyField(
                compression, Content("textureCompression", "Compression"));
            bool compressionEnabled =
                compression.intValue != (int)TextureImporterCompression.Uncompressed ||
                IsExplicitCompressedFormat(profile);
            if (compressionEnabled) {
                EditorGUILayout.IntSlider(
                    profile.FindPropertyRelative(nameof(SDFSVGTexturePlatformSettings.compressionQuality)),
                    0, 100, Content("compressorQuality", "Compressor Quality")
                );
                EditorGUILayout.PropertyField(
                    profile.FindPropertyRelative(nameof(SDFSVGTexturePlatformSettings.crunchedCompression)),
                    Content("crunchCompression", "Use Crunch Compression")
                );
            }
        }

        private static bool IsExplicitCompressedFormat(SerializedProperty profile) {
            var format = (TextureImporterFormat)profile.FindPropertyRelative(
                nameof(SDFSVGTexturePlatformSettings.format)).intValue;
            return format != TextureImporterFormat.Automatic &&
                Enum.TryParse(format.ToString(), out TextureFormat textureFormat) &&
                GraphicsFormatUtility.IsCompressedFormat(textureFormat);
        }

        private void DrawDistanceRange() {
            EditorGUILayout.LabelField(Content("distanceRange", "Distance Range", "Lower and upper bounds for the distance field."));
            float labelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = labelWidth * 0.5F;
            using (new EditorGUI.IndentLevelScope())
            using (new EditorGUILayout.HorizontalScope())
            using (new EditorGUI.IndentLevelScope(1 - EditorGUI.indentLevel)) {
                using var distanceRangeLower = serializedObject.FindProperty(nameof(SDFSVGImporter.distanceRangeLower));
                using var distanceRangeUpper = serializedObject.FindProperty(nameof(SDFSVGImporter.distanceRangeUpper));
                EditorGUILayout.PropertyField(distanceRangeLower, Content("distanceRangeLower", "Min"));
                EditorGUILayout.PropertyField(distanceRangeUpper, Content("distanceRangeUpper", "Max"));
            }
            EditorGUIUtility.labelWidth = labelWidth;
        }

        private void DrawSpriteBorder(SerializedProperty border) {
            Vector4 value = border.vector4Value;
            EditorGUILayout.LabelField(Content("spriteBorder", "Border", "Nine-slice border in cropped texture pixels."));
            float labelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = labelWidth * 0.5F;
            EditorGUI.BeginChangeCheck();
            using (new EditorGUI.IndentLevelScope()) {
                using (new EditorGUILayout.HorizontalScope())
                using (new EditorGUI.IndentLevelScope(1 - EditorGUI.indentLevel)) {
                    value.x = EditorGUILayout.FloatField(
                        Content("spriteBorderLeft", "Left"), value.x
                    );
                    value.z = EditorGUILayout.FloatField(
                        Content("spriteBorderRight", "Right"), value.z
                    );
                }
                using (new EditorGUILayout.HorizontalScope())
                using (new EditorGUI.IndentLevelScope(1 - EditorGUI.indentLevel)) {
                    value.y = EditorGUILayout.FloatField(
                        Content("spriteBorderBottom", "Bottom"), value.y
                    );
                    value.w = EditorGUILayout.FloatField(
                        Content("spriteBorderTop", "Top"), value.w
                    );
                }
            }
            if (EditorGUI.EndChangeCheck()) {
                border.vector4Value = new Vector4(
                    Mathf.Max(0f, value.x),
                    Mathf.Max(0f, value.y),
                    Mathf.Max(0f, value.z),
                    Mathf.Max(0f, value.w));
            }
            EditorGUIUtility.labelWidth = labelWidth;
        }

        private void Property(string name, string label) {
            using var property = serializedObject.FindProperty(name);
            string cacheKey = "property." + name;
            EditorGUILayout.PropertyField(
                property,
                Content(cacheKey, label, property.tooltip));
        }

        private void UpdateActiveTargetSummary(
            ResolvedSDFSVGTextureSettings settings) {
            if (activeTargetSummary != null && lastResolvedSettings.HasValue && AreEqual(lastResolvedSettings.Value, settings))
                return;
            string text = $"Active target resolves to {settings.platformName}: {settings.generationFormat}{(settings.compressionFormat.HasValue ? $" compressed as {settings.compressionFormat.Value}" : " uncompressed")}, max {settings.maxTextureSize}px.";
            activeTargetSummary ??= new GUIContent();
            activeTargetSummary.text = text;
            lastResolvedSettings = settings;
        }

        private static bool AreEqual(ResolvedSDFSVGTextureSettings left, ResolvedSDFSVGTextureSettings right) =>
            left.platformName == right.platformName &&
            left.generationFormat == right.generationFormat &&
            left.compressionFormat == right.compressionFormat &&
            left.maxTextureSize == right.maxTextureSize &&
            left.resizeAlgorithm == right.resizeAlgorithm &&
            left.compressionQuality == right.compressionQuality &&
            left.crunchedCompression == right.crunchedCompression;

        private static GUIContent Content(string key, string text, string tooltip = null) {
            if (!CachedContent.TryGetValue(key, out GUIContent content)) {
                content = new GUIContent(text, tooltip);
                CachedContent.Add(key, content);
            }
            return content;
        }
    }
}
