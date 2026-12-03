using System;
using System.Collections.Generic;
using UniMSDF.MSDFGenCSharp;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace UniMSDF {
    [CustomEditor(typeof(SDFSVGImporter), true)]
    [CanEditMultipleObjects]
    public sealed class SDFSVGImporterEditor : ScriptedImporterEditor {
        private static readonly Dictionary<string, GUIContent> CachedContent =
            new Dictionary<string, GUIContent>(StringComparer.Ordinal);
        private static readonly int[] MaxTextureSizes =
            { 32, 64, 128, 256, 512, 1024, 2048, 4096, 8192, 16384 };
        private static readonly string[] MaxTextureSizeLabels =
            Array.ConvertAll(MaxTextureSizes, value => value.ToString());

        private static GUIContent[] PlatformContent;
        private int selectedPlatform;
        private GUIContent activeTargetSummary;
        private ResolvedSDFSVGTextureSettings? lastResolvedSettings;

        public override void OnEnable() {
            base.OnEnable();
            foreach (UnityEngine.Object importer in targets)
                ((SDFSVGImporter)importer).EnsurePlatformSettings();
            PlatformContent = new GUIContent[SDFSVGTextureSettingsResolver.PlatformNames.Length];
            PlatformContent[0] = new GUIContent(SDFSVGTextureSettingsResolver.PlatformNames[0]);
            for (int i = 1; i < SDFSVGTextureSettingsResolver.PlatformNames.Length; i++)
                PlatformContent[i] = new GUIContent(EditorGUIUtility.IconContent($"BuildSettings.{SDFSVGTextureSettingsResolver.PlatformNames[i]}.Small"));
        }

        public override void OnInspectorGUI() {
            serializedObject.Update();

            EditorGUILayout.HelpBox(
                "UniMSDF claims only compound .sdf.svg and .msdf.svg assets. The filename selects the default generation mode; choose another mode below to override it.",
                MessageType.Info
            );
            bool usesMultichannelMode = DrawGenerationMode();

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
            if (usesMultichannelMode) {
                DrawErrorCorrectionSettings();
                DrawEdgeColoringSettings();
            }

            EditorGUILayout.HelpBox(
                "Texture data is linear. SDF/PSDF require one channel; MSDF requires RGB and MTSDF requires RGBA. Compressed targets are produced from an appropriate uncompressed texture after generation.",
                MessageType.None
            );

            serializedObject.ApplyModifiedProperties();
            ApplyRevertGUI();
        }

        private bool DrawGenerationMode() {
            SerializedProperty useSuffixDefault = serializedObject.FindProperty(
                nameof(SDFSVGImporter.useSuffixDefault));
            SerializedProperty sdfType = serializedObject.FindProperty(
                nameof(SDFSVGImporter.sdfType));
            bool hasResolvedType = false;
            bool hasMixedResolvedTypes = false;
            bool hasMultichannelType = false;
            SDFType selectedType = SDFType.SDF;
            foreach (UnityEngine.Object targetObject in targets) {
                var importer = (SDFSVGImporter)targetObject;
                SDFType resolvedType = importer.ResolveType(importer.assetPath);
                if (!hasResolvedType) {
                    selectedType = resolvedType;
                    hasResolvedType = true;
                } else if (resolvedType != selectedType) {
                    hasMixedResolvedTypes = true;
                }
                hasMultichannelType |= UsesMultichannelMode(resolvedType);
            }

            EditorGUI.BeginChangeCheck();
            EditorGUI.showMixedValue = hasMixedResolvedTypes;
            selectedType = (SDFType)EditorGUILayout.EnumPopup(
                Content(
                    "generationMode",
                    "Generation Mode",
                    "Defaults to SDF for .sdf.svg or MSDF for .msdf.svg. Selecting a different mode overrides the filename default."),
                selectedType
            );
            EditorGUI.showMixedValue = false;
            if (EditorGUI.EndChangeCheck()) {
                sdfType.enumValueIndex = (int)selectedType;
                bool allDefaultsMatch = true;
                foreach (UnityEngine.Object targetObject in targets) {
                    var importer = (SDFSVGImporter)targetObject;
                    allDefaultsMatch &= SDFSVGImporter.ResolveType(
                        true, SDFType.MSDF, importer.assetPath) == selectedType;
                }
                useSuffixDefault.boolValue = allDefaultsMatch;
                return UsesMultichannelMode(selectedType);
            }
            return hasMultichannelType;
        }

        private void DrawMipmapFilter() {
            SerializedProperty mipmap = serializedObject.FindProperty(
                nameof(SDFSVGImporter.mipmap));
            SerializedProperty mipmapFilter = serializedObject.FindProperty(
                nameof(SDFSVGImporter.mipmapFilter));
            if (!mipmap.hasMultipleDifferentValues &&
                mipmap.boolValue &&
                mipmapFilter.enumValueIndex == (int)SDFMipFilter.None) {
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
            if (createSprite.boolValue || createSprite.hasMultipleDifferentValues) {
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
                if (alignment.hasMultipleDifferentValues ||
                    (SpriteAlignment)alignment.intValue == SpriteAlignment.Custom)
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

            string[] names = SDFSVGTextureSettingsResolver.PlatformNames;
            selectedPlatform = GUILayout.Toolbar(selectedPlatform, PlatformContent);
            SerializedProperty profile = FindProfile(profiles, names[selectedPlatform]);
            if (profile == null)
                return;

            bool isDefault = selectedPlatform == 0;
            SerializedProperty overridden = profile.FindPropertyRelative(
                nameof(SDFSVGTexturePlatformSettings.overridden));
            if (!isDefault)
                EditorGUILayout.PropertyField(
                    overridden,
                    Content($"platformOverride{selectedPlatform}", $"Override for {names[selectedPlatform]}")
                );
            else
                EditorGUILayout.HelpBox("These settings apply when a build target does not have an active override.", MessageType.None);

            using (new EditorGUI.DisabledScope(
                !isDefault &&
                !overridden.boolValue &&
                !overridden.hasMultipleDifferentValues))
                DrawProfile(profile);

            if (targets.Length == 1) {
                var importer = (SDFSVGImporter)target;
                ResolvedSDFSVGTextureSettings resolved =
                    SDFSVGTextureSettingsResolver.Resolve(
                        importer.platformSettings,
                        EditorUserBuildSettings.activeBuildTarget,
                        importer.ResolveType(importer.assetPath));
                UpdateActiveTargetSummary(resolved);
                EditorGUILayout.HelpBox(activeTargetSummary.text, MessageType.None);
            } else {
                EditorGUILayout.HelpBox(
                    $"Platform settings are being edited for {targets.Length} selected assets.",
                    MessageType.None);
            }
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
            EditorGUI.BeginChangeCheck();
            EditorGUI.showMixedValue = maxSize.hasMultipleDifferentValues;
            int selectedMaxSize = EditorGUILayout.IntPopup(
                "Max Size", maxSize.intValue, MaxTextureSizeLabels, MaxTextureSizes);
            EditorGUI.showMixedValue = false;
            if (EditorGUI.EndChangeCheck())
                maxSize.intValue = selectedMaxSize;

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
                compression.hasMultipleDifferentValues ||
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

        private void DrawErrorCorrectionSettings() {
            SerializedProperty errorCorrection = serializedObject.FindProperty(
                nameof(SDFSVGImporter.errorCorrection));
            SerializedProperty mode = errorCorrection.FindPropertyRelative(
                nameof(ErrorCorrectionConfig.errorCorrectionMode));
            SerializedProperty distanceCheck = errorCorrection.FindPropertyRelative(
                nameof(ErrorCorrectionConfig.distCheck));
            EditorGUILayout.LabelField(
                Content("errorCorrection", "Error Correction"),
                EditorStyles.boldLabel);
            using (new EditorGUI.IndentLevelScope()) {
                EditorGUILayout.PropertyField(
                    mode,
                    Content(
                        "errorCorrectionMode",
                        "Mode",
                        "How aggressively generated MSDF pixels are protected before correcting artifacts."));

                bool hasEnabledMode =
                    mode.hasMultipleDifferentValues ||
                    mode.enumValueIndex != (int)ErrorCorrectionConfig.Mode.Disabled;
                if (!hasEnabledMode)
                    return;

                EditorGUILayout.PropertyField(
                    distanceCheck,
                    Content(
                        "errorCorrectionDistanceCheck",
                        "Distance Check",
                        "Checks samples in generated distance space, shape distance space, or both."));

                ErrorCorrectionConfig.DistanceCheckMode selectedDistanceCheck =
                    (ErrorCorrectionConfig.DistanceCheckMode)distanceCheck.enumValueIndex;
                bool checkGeneratedDistance =
                    distanceCheck.hasMultipleDifferentValues ||
                    selectedDistanceCheck == ErrorCorrectionConfig.DistanceCheckMode.DoNotCheckDistance ||
                    (selectedDistanceCheck == ErrorCorrectionConfig.DistanceCheckMode.CheckDistanceAtEdge &&
                        (mode.hasMultipleDifferentValues ||
                         mode.enumValueIndex != (int)ErrorCorrectionConfig.Mode.EdgeOnly));
                bool checkShapeDistance =
                    distanceCheck.hasMultipleDifferentValues ||
                    selectedDistanceCheck == ErrorCorrectionConfig.DistanceCheckMode.CheckDistanceAtEdge ||
                    selectedDistanceCheck == ErrorCorrectionConfig.DistanceCheckMode.AlwaysCheckDistance;

                if (checkGeneratedDistance)
                    EditorGUILayout.PropertyField(
                        errorCorrection.FindPropertyRelative(
                            nameof(ErrorCorrectionConfig.minDeviationRatio)),
                        Content(
                            "errorCorrectionMinDeviation",
                            "Minimum Deviation",
                            "Minimum deviation from the neighboring median before a generated-distance artifact is corrected."));
                if (checkShapeDistance)
                    EditorGUILayout.PropertyField(
                        errorCorrection.FindPropertyRelative(
                            nameof(ErrorCorrectionConfig.minImproveRatio)),
                        Content(
                            "errorCorrectionMinImprovement",
                            "Minimum Improvement",
                            "Required improvement ratio when replacing a sample based on the source shape distance."));
            }
        }

        private void DrawEdgeColoringSettings() {
            SerializedProperty strategy = serializedObject.FindProperty(
                nameof(SDFSVGImporter.edgeColoring));
            EditorGUILayout.LabelField(
                Content("edgeColoringGroup", "Edge Coloring"),
                EditorStyles.boldLabel);
            using (new EditorGUI.IndentLevelScope()) {
                EditorGUILayout.PropertyField(
                    strategy,
                    Content(
                        "edgeColoringStrategy",
                        "Strategy",
                        "How to assign alternating colors to edges for MSDF and MTSDF generation."));
                if (strategy.hasMultipleDifferentValues ||
                    strategy.enumValueIndex != (int)EdgeColoringStrategy.Manual) {
                    Property(
                        nameof(SDFSVGImporter.edgeColoringAngleThreshold),
                        "Corner Angle (Radians)");
                    Property(
                        nameof(SDFSVGImporter.edgeColoringSeed),
                        "Random Seed");
                }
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
            EditorGUI.showMixedValue = border.hasMultipleDifferentValues;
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
            EditorGUI.showMixedValue = false;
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

        private static bool UsesMultichannelMode(SDFType type) =>
            type == SDFType.MSDF || type == SDFType.MTSDF;
    }
}
