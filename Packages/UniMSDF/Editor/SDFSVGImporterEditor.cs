using System;
using System.Collections.Generic;
using System.Text;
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
            Array.ConvertAll(MaxTextureSizes, MaxTextureSizeToString);

        private static GUIContent[] PlatformContent;
        private static readonly GUIContent reusableContent = new GUIContent();
        private int selectedPlatform;
        private GUIContent activeTargetSummary;
        private ResolvedSDFSVGTextureSettings? lastResolvedSettings;
        private readonly List<SDFType> selectedTypes = new List<SDFType>();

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

            EditorGUILayout.LabelField("Main Configuration", EditorStyles.boldLabel);
            bool usesMultichannelMode = DrawGenerationMode();
            Property(nameof(SDFSVGImporter.scale), "Scale");
            Property(nameof(SDFSVGImporter.powerOfTwoStrategy), "Power-of-Two Sizing");
            DrawDistanceRange();

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Generation Quality", EditorStyles.boldLabel);
            Property(nameof(SDFSVGImporter.overlapSupport), "Overlap Support");
            if (usesMultichannelMode) {
                DrawErrorCorrectionSettings();
                DrawEdgeColoringSettings();
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Texture", EditorStyles.boldLabel);
            DrawPlatformSettings();
            DrawMipmapFilter();

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Sprite", EditorStyles.boldLabel);
            DrawSpriteSettings();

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
            selectedTypes.Clear();
            foreach (UnityEngine.Object targetObject in targets) {
                var importer = (SDFSVGImporter)targetObject;
                SDFType resolvedType = importer.ResolveType(importer.assetPath);
                selectedTypes.Add(resolvedType);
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
                Content("Generation Mode", "Defaults to SDF for .sdf.svg or MSDF for .msdf.svg. Selecting a different mode overrides the filename default."),
                selectedType
            );
            EditorGUI.showMixedValue = false;
            if (EditorGUI.EndChangeCheck()) {
                selectedTypes.Clear();
                selectedTypes.Add(selectedType);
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
                !mipmapFilter.hasMultipleDifferentValues &&
                mipmap.boolValue &&
                mipmapFilter.enumValueIndex == (int)SDFMipFilter.None) {
                mipmapFilter.enumValueIndex = (int)SDFMipFilter.Box;
                mipmap.boolValue = false;
            }
            EditorGUI.BeginChangeCheck();
            EditorGUILayout.PropertyField(
                mipmapFilter,
                Content("Mipmap Filter", "None disables mipmaps. Box and Kaiser generate mip levels with the selected downsampling filter.")
            );
            if (EditorGUI.EndChangeCheck())
                mipmap.boolValue = false;
            if (!mipmapFilter.hasMultipleDifferentValues &&
                !mipmap.hasMultipleDifferentValues &&
                mipmapFilter.enumValueIndex == (int)SDFMipFilter.None &&
                !mipmap.boolValue)
                return;

            SerializedProperty ignoreLimit = serializedObject.FindProperty(
                nameof(SDFSVGImporter.ignoreMipmapLimit));
            SerializedProperty limitGroup = serializedObject.FindProperty(
                nameof(SDFSVGImporter.mipmapLimitGroup));
            EditorGUILayout.PropertyField(
                ignoreLimit,
                Content("Ignore Mipmap Limit", "Ignore global and group mipmap limits for this texture."));

            string currentGroup = limitGroup.stringValue ?? "";
            var groupNames = new List<string> { "" };
            groupNames.AddRange(TextureMipmapLimitGroups.GetGroups());
            int currentIndex = groupNames.IndexOf(currentGroup);
            if (currentIndex < 0) {
                currentIndex = groupNames.Count;
                groupNames.Add(currentGroup);
            }
            var groupLabels = new string[groupNames.Count];
            groupLabels[0] = "None (Global)";
            for (int i = 1; i < groupNames.Count; ++i)
                groupLabels[i] = TextureMipmapLimitGroups.HasGroup(groupNames[i])
                    ? groupNames[i] : $"Missing: {groupNames[i]}";

            using (new EditorGUI.DisabledScope(!ignoreLimit.hasMultipleDifferentValues && ignoreLimit.boolValue)) {
                EditorGUI.BeginChangeCheck();
                EditorGUI.showMixedValue = limitGroup.hasMultipleDifferentValues;
                int selectedIndex = EditorGUILayout.Popup(
                    Content("Mipmap Limit Group", "Select an existing mipmap limit group, or use the global limit."),
                    currentIndex, groupLabels);
                EditorGUI.showMixedValue = false;
                if (EditorGUI.EndChangeCheck())
                    limitGroup.stringValue = groupNames[selectedIndex];
            }

            bool missingGroup = !limitGroup.hasMultipleDifferentValues &&
                !string.IsNullOrEmpty(limitGroup.stringValue) &&
                !TextureMipmapLimitGroups.HasGroup(limitGroup.stringValue);
            if (limitGroup.hasMultipleDifferentValues) {
                foreach (UnityEngine.Object targetObject in targets) {
                    string name = ((SDFSVGImporter)targetObject).mipmapLimitGroup;
                    if (!string.IsNullOrEmpty(name) && !TextureMipmapLimitGroups.HasGroup(name)) {
                        missingGroup = true;
                        break;
                    }
                }
            }
            if (missingGroup)
                EditorGUILayout.HelpBox(
                    "A saved mipmap limit group is missing. Unless limits are ignored, Unity uses the global limit until the group exists.",
                    MessageType.Warning);
        }

        private void DrawSpriteSettings() {
            SerializedProperty sprite = serializedObject.FindProperty(
                nameof(SDFSVGImporter.sprite));
            SerializedProperty createSprite = sprite.FindPropertyRelative(
                nameof(SDFSVGSpriteSettings.createSprite));
            EditorGUILayout.PropertyField(
                createSprite, Content("Create Sprite"));
            if (createSprite.boolValue || createSprite.hasMultipleDifferentValues) {
                EditorGUILayout.PropertyField(
                    sprite.FindPropertyRelative(nameof(SDFSVGSpriteSettings.pixelsPerUnit)),
                    Content("Pixels Per Unit", "For power-of-two stretch, the generated sprite's PPU is adjusted for the geometric mean of the final horizontal and vertical scales.")
                );
                EditorGUILayout.PropertyField(
                    sprite.FindPropertyRelative(nameof(SDFSVGSpriteSettings.meshType)),
                    Content("Mesh Type")
                );
                EditorGUILayout.IntSlider(
                    sprite.FindPropertyRelative(nameof(SDFSVGSpriteSettings.extrude)),
                    0, 32, Content("Extrude Edges")
                );
                SerializedProperty alignment = sprite.FindPropertyRelative(nameof(SDFSVGSpriteSettings.alignment));
                EditorGUILayout.PropertyField(alignment, Content("Pivot"));
                if (alignment.hasMultipleDifferentValues ||
                    (SpriteAlignment)alignment.intValue == SpriteAlignment.Custom)
                    EditorGUILayout.PropertyField(
                        sprite.FindPropertyRelative(nameof(SDFSVGSpriteSettings.customPivot)),
                        Content("Custom Pivot")
                    );
                DrawSpriteBorder(sprite.FindPropertyRelative(nameof(SDFSVGSpriteSettings.border)));
                EditorGUILayout.PropertyField(
                    sprite.FindPropertyRelative(nameof(SDFSVGSpriteSettings.generateFallbackPhysicsShape)),
                    Content("Generate Physics Shape")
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
                EditorGUILayout.PropertyField(overridden, Content($"Override for {names[selectedPlatform]}"));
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
                EditorGUILayout.HelpBox($"Platform settings are being edited for {targets.Length} selected assets.", MessageType.None);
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
            int selectedMaxSize = EditorGUILayout.IntPopup("Max Size", maxSize.intValue, MaxTextureSizeLabels, MaxTextureSizes);
            EditorGUI.showMixedValue = false;
            if (EditorGUI.EndChangeCheck())
                maxSize.intValue = selectedMaxSize;

            EditorGUILayout.PropertyField(
                profile.FindPropertyRelative(nameof(SDFSVGTexturePlatformSettings.resizeAlgorithm)),
                Content("Resize Algorithm")
            );
            DrawFormat(profile);
            SerializedProperty compression = profile.FindPropertyRelative(nameof(SDFSVGTexturePlatformSettings.textureCompression));
            EditorGUILayout.PropertyField(compression, Content("Compression"));
            bool compressionEnabled =
                compression.hasMultipleDifferentValues ||
                compression.intValue != (int)TextureImporterCompression.Uncompressed ||
                IsExplicitCompressedFormat(profile);
            if (compressionEnabled) {
                EditorGUILayout.IntSlider(
                    profile.FindPropertyRelative(nameof(SDFSVGTexturePlatformSettings.compressionQuality)),
                    0, 100, Content("Compressor Quality")
                );
                EditorGUILayout.PropertyField(
                    profile.FindPropertyRelative(nameof(SDFSVGTexturePlatformSettings.crunchedCompression)),
                    Content("Use Crunch Compression")
                );
            }
        }

        private void DrawFormat(SerializedProperty profile) {
            SerializedProperty format = profile.FindPropertyRelative(nameof(SDFSVGTexturePlatformSettings.format));
            string platformName = profile.FindPropertyRelative(nameof(SDFSVGTexturePlatformSettings.name)).stringValue;
            var values = new List<int>();
            var labels = new List<string>();
            foreach (TextureImporterFormat candidate in Enum.GetValues(typeof(TextureImporterFormat))) {
                if ((int)candidate == -3 || values.Contains((int)candidate))
                    continue;
                bool compatible = true;
                foreach (SDFType type in selectedTypes)
                    compatible &= SDFSVGTextureSettingsResolver.IsFormatCompatible(candidate, platformName, type);
                if (!compatible)
                    continue;
                values.Add((int)candidate);
                labels.Add((int)candidate switch {
                    -1 => "Automatic",
                    -2 => "Automatic (16-bit UNorm source)",
                    -6 => "Automatic (32-bit float source)",
                    (int)TextureImporterFormat.RGB48 => "RGB48 (RGBA64 source)",
                    _ => ObjectNames.NicifyVariableName(candidate.ToString()),
                });
            }
            int current = values.IndexOf(format.intValue == -3 ?
                (int)TextureImporterFormat.Automatic : format.intValue);
            EditorGUI.BeginChangeCheck();
            EditorGUI.showMixedValue = format.hasMultipleDifferentValues;
            int selected = EditorGUILayout.Popup(Content("Format"), current, labels.ToArray());
            EditorGUI.showMixedValue = false;
            if (EditorGUI.EndChangeCheck() && selected >= 0)
                format.intValue = values[selected];
            else if (current < 0 && !format.hasMultipleDifferentValues)
                EditorGUILayout.HelpBox(
                    $"Saved format {(TextureImporterFormat)format.intValue} is incompatible with the selected mode or platform. Automatic will be used until you select a compatible format.",
                    MessageType.Warning);
            else if (format.hasMultipleDifferentValues) {
                for (int i = 0; i < targets.Length; ++i) {
                    var importer = (SDFSVGImporter)targets[i];
                    var savedProfile = SDFSVGTextureSettingsResolver.FindProfile(importer.platformSettings, platformName);
                    SDFType type = selectedTypes.Count == 1 ? selectedTypes[0] : selectedTypes[i];
                    if (SDFSVGTextureSettingsResolver.IsFormatCompatible(savedProfile.format, platformName, type))
                        continue;
                    EditorGUILayout.HelpBox(
                        "At least one saved format is incompatible with its selected mode or platform. Automatic will be used for affected assets.",
                        MessageType.Warning);
                    break;
                }
            }
        }

        private void DrawErrorCorrectionSettings() {
            SerializedProperty errorCorrection = serializedObject.FindProperty(
                nameof(SDFSVGImporter.errorCorrection));
            SerializedProperty mode = errorCorrection.FindPropertyRelative(
                nameof(ErrorCorrectionConfig.errorCorrectionMode));
            SerializedProperty distanceCheck = errorCorrection.FindPropertyRelative(
                nameof(ErrorCorrectionConfig.distCheck));
            EditorGUILayout.LabelField(Content("Error Correction"), EditorStyles.boldLabel);
            using (new EditorGUI.IndentLevelScope()) {
                EditorGUILayout.PropertyField(mode, Content("Mode", "How aggressively generated MSDF pixels are protected before correcting artifacts."));

                bool hasEnabledMode =
                    mode.hasMultipleDifferentValues ||
                    mode.enumValueIndex != (int)ErrorCorrectionConfig.Mode.Disabled;
                if (!hasEnabledMode)
                    return;

                EditorGUILayout.PropertyField(distanceCheck, Content("Distance Check", "Checks samples in generated distance space, shape distance space, or both."));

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
                        errorCorrection.FindPropertyRelative(nameof(ErrorCorrectionConfig.minDeviationRatio)),
                        Content("Minimum Deviation", "Minimum deviation from the neighboring median before a generated-distance artifact is corrected."));
                if (checkShapeDistance)
                    EditorGUILayout.PropertyField(
                        errorCorrection.FindPropertyRelative(nameof(ErrorCorrectionConfig.minImproveRatio)),
                        Content("Minimum Improvement", "Required improvement ratio when replacing a sample based on the source shape distance."));
            }
        }

        private void DrawEdgeColoringSettings() {
            SerializedProperty strategy = serializedObject.FindProperty(
                nameof(SDFSVGImporter.edgeColoring));
            EditorGUILayout.LabelField(
                Content("Edge Coloring"),
                EditorStyles.boldLabel);
            using (new EditorGUI.IndentLevelScope()) {
                EditorGUILayout.PropertyField(
                    strategy,
                    Content("Strategy", "How to assign alternating colors to edges for MSDF and MTSDF generation."));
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
            EditorGUILayout.LabelField(Content("Distance Range", "Lower and upper bounds for the distance field."));
            float labelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = labelWidth * 0.5F;
            using (new EditorGUI.IndentLevelScope())
            using (new EditorGUILayout.HorizontalScope())
            using (new EditorGUI.IndentLevelScope(1 - EditorGUI.indentLevel)) {
                using var distanceRangeLower = serializedObject.FindProperty(nameof(SDFSVGImporter.distanceRangeLower));
                using var distanceRangeUpper = serializedObject.FindProperty(nameof(SDFSVGImporter.distanceRangeUpper));
                EditorGUILayout.PropertyField(distanceRangeLower, Content("Min"));
                EditorGUILayout.PropertyField(distanceRangeUpper, Content("Max"));
            }
            EditorGUIUtility.labelWidth = labelWidth;
        }

        private void DrawSpriteBorder(SerializedProperty border) {
            Vector4 value = border.vector4Value;
            EditorGUILayout.LabelField(Content("Border", "Nine-slice border in cropped texture pixels."));
            float labelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = labelWidth * 0.5F;
            EditorGUI.BeginChangeCheck();
            EditorGUI.showMixedValue = border.hasMultipleDifferentValues;
            using (new EditorGUI.IndentLevelScope()) {
                using (new EditorGUILayout.HorizontalScope())
                using (new EditorGUI.IndentLevelScope(1 - EditorGUI.indentLevel)) {
                    value.x = EditorGUILayout.FloatField(Content("Left"), value.x);
                    value.z = EditorGUILayout.FloatField(Content("Right"), value.z);
                }
                using (new EditorGUILayout.HorizontalScope())
                using (new EditorGUI.IndentLevelScope(1 - EditorGUI.indentLevel)) {
                    value.y = EditorGUILayout.FloatField(Content("Bottom"), value.y);
                    value.w = EditorGUILayout.FloatField(Content("Top"), value.w);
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
            EditorGUILayout.PropertyField(property, Content(label, property.tooltip));
        }

        private void UpdateActiveTargetSummary(
            ResolvedSDFSVGTextureSettings settings) {
            if (activeTargetSummary != null && lastResolvedSettings.HasValue && AreEqual(lastResolvedSettings.Value, settings))
                return;
            var sb = new StringBuilder();
            sb.Append($"Active target resolves to {settings.platformName}: {settings.generationFormat}{(settings.compressionFormat.HasValue ? $" compressed as {settings.compressionFormat.Value}" : " uncompressed")}, max {settings.maxTextureSize}px.");
            if (!string.IsNullOrEmpty(settings.warning))
                sb.Append($"\n{settings.warning}");
            activeTargetSummary ??= new GUIContent();
            activeTargetSummary.text = sb.ToString();
            lastResolvedSettings = settings;
        }

        private static bool AreEqual(ResolvedSDFSVGTextureSettings left, ResolvedSDFSVGTextureSettings right) =>
            left.platformName == right.platformName &&
            left.generationFormat == right.generationFormat &&
            left.compressionFormat == right.compressionFormat &&
            left.maxTextureSize == right.maxTextureSize &&
            left.resizeAlgorithm == right.resizeAlgorithm &&
            left.compressionQuality == right.compressionQuality &&
            left.crunchedCompression == right.crunchedCompression &&
            left.warning == right.warning;

        private static string MaxTextureSizeToString(int value) => value.ToString();

        private static GUIContent Content(string text, string tooltip = null) {
            reusableContent.text = text;
            reusableContent.tooltip = tooltip;
            return reusableContent;
        }

        private static bool UsesMultichannelMode(SDFType type) =>
            type == SDFType.MSDF || type == SDFType.MTSDF;
    }
}
