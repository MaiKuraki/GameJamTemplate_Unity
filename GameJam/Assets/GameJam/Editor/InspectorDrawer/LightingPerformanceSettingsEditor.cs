using System;
using CycloneGames.UIFramework.Editor;
using GameJam.Rendering;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace GameJam.EditorTools
{
    /// <summary>
    /// Inspector for LightingPerformanceSettings. Maps Unity QualitySettings indices to inline lighting tier caps
    /// applied at write time by LightingService without reloading presets or mutating preset assets.
    /// Non-sealed with virtual section hooks so projects can extend it for custom tiers.
    /// </summary>
    [CustomEditor(typeof(LightingPerformanceSettings), true)]
    public class LightingPerformanceSettingsEditor : Editor
    {
        private bool _showBindings = true;
        private bool _showFallback = true;
        private bool[] _bindingExpanded = Array.Empty<bool>();
        private int _pendingIndex = -1;
        private BindingAction _pendingAction;

        private enum BindingAction
        {
            None = 0,
            MoveUp = 1,
            MoveDown = 2,
            Remove = 3,
        }

        protected SerializedProperty QualityBindingsProp;
        protected SerializedProperty FallbackProfileProp;

        protected virtual Color AccentColor => InspectorUiUtility.RuntimeColor;

        protected virtual void CacheProperties()
        {
            QualityBindingsProp = serializedObject.FindProperty("qualityBindings");
            FallbackProfileProp = serializedObject.FindProperty("fallbackProfile");
        }

        public override void OnInspectorGUI()
        {
            if (QualityBindingsProp == null || QualityBindingsProp.serializedObject != serializedObject)
                CacheProperties();

            serializedObject.Update();
            var settings = (LightingPerformanceSettings)target;

            InspectorUiUtility.DrawInspectorTitle(
                "Lighting Performance Settings",
                BuildHeaderSubtitle(settings),
                AccentColor,
                $"{QualityBindingsProp.arraySize} TIERS",
                AccentColor);

            DrawToolbar(settings);
            DrawAssetBindingInfo(settings);
            DrawIssues(settings);
            DrawCurrentTierSummary(settings);

            using (new LabelWidthScope(ResolveLabelWidth()))
            {
                DrawSections(settings);
            }

            serializedObject.ApplyModifiedProperties();
        }

        protected virtual void DrawExtraSections(LightingPerformanceSettings settings)
        {
        }

        protected virtual void DrawSections(LightingPerformanceSettings settings)
        {
            DrawBindingsSection();
            DrawFallbackSection();
            DrawExtraSections(settings);
        }

        protected virtual void DrawBindingsSection()
        {
            int count = QualityBindingsProp.arraySize;
            EnsureExpandedSize(count);

            _showBindings = InspectorUiUtility.DrawFoldoutHeader(
                "Quality Level Bindings",
                _showBindings,
                InspectorUiUtility.SetupColor,
                $"{count} MAPPED",
                count > 0 ? InspectorUiUtility.SuccessColor : InspectorUiUtility.WarningColor,
                "Maps Unity QualitySettings quality level indices (0 = Performant, 1 = Balanced, 2 = High Fidelity in this project) to lighting caps.");

            if (!_showBindings) return;

            using (PanelScope.Begin())
            {
                string[] qualityNames = QualitySettings.names;
                for (int i = 0; i < QualityBindingsProp.arraySize; i++)
                {
                    DrawBindingCard(QualityBindingsProp.GetArrayElementAtIndex(i), i, QualityBindingsProp.arraySize, qualityNames);
                }

                ApplyPendingAction();

                if (GUILayout.Button(new GUIContent("+ Add Quality Binding", "Append a binding for a QualitySettings level."), EditorStyles.miniButton, GUILayout.Width(150f), GUILayout.Height(21f)))
                {
                    int index = QualityBindingsProp.arraySize;
                    QualityBindingsProp.arraySize = index + 1;
                    SerializedProperty element = QualityBindingsProp.GetArrayElementAtIndex(index);
                    int defaultQuality = index < qualityNames.Length ? index : 0;
                    InitializeBindingElement(element, defaultQuality);
                    EnsureExpandedSize(index + 1);
                    _bindingExpanded[index] = true;
                }
            }
        }

        protected virtual void DrawBindingCard(SerializedProperty element, int index, int count, string[] qualityNames)
        {
            if (element == null) return;
            SerializedProperty qualityProp = element.FindPropertyRelative("qualityLevel");
            SerializedProperty profileProp = element.FindPropertyRelative("profile");
            SerializedProperty tierNameProp = profileProp?.FindPropertyRelative("tierName");
            SerializedProperty maxLightsProp = profileProp?.FindPropertyRelative("maxEnabledDirectionalLights");
            SerializedProperty shadowProp = profileProp?.FindPropertyRelative("shadowPolicy");

            int quality = qualityProp != null ? qualityProp.intValue : 0;
            string qualityLabel = quality >= 0 && quality < qualityNames.Length ? qualityNames[quality] : $"Invalid ({quality})";
            string tierName = tierNameProp != null ? tierNameProp.stringValue : "Tier";
            int maxLights = maxLightsProp != null ? maxLightsProp.intValue : 0;
            string shadowLabel = shadowProp != null && shadowProp.intValue == (int)LightingShadowPolicy.ForceDisableShadows ? "Shadows Off" : "Shadows Preset";

            using (InspectorUiUtility.BeginNestedFoldout(
                $"{qualityLabel}  •  {tierName}",
                ref _bindingExpanded[index],
                $"Q{quality}",
                InspectorUiUtility.AssetColor,
                $"{maxLights} lights max  •  {shadowLabel}",
                $"QualitySettings index {quality} ({qualityLabel})"))
            {
                if (!_bindingExpanded[index]) return;

                EditorGUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(index == 0))
                {
                    if (GUILayout.Button(new GUIContent("Up", "Move this binding up (display order only; lookup is by Quality Level index)."), EditorStyles.miniButton, GUILayout.Width(32f)))
                        QueueAction(index, BindingAction.MoveUp);
                }
                using (new EditorGUI.DisabledScope(index >= count - 1))
                {
                    if (GUILayout.Button(new GUIContent("Down", "Move this binding down."), EditorStyles.miniButton, GUILayout.Width(40f)))
                        QueueAction(index, BindingAction.MoveDown);
                }
                if (GUILayout.Button(new GUIContent("Remove", "Remove this quality level binding (that quality level will then use Fallback Profile)."), EditorStyles.miniButton, GUILayout.Width(56f)))
                    QueueAction(index, BindingAction.Remove);
                EditorGUILayout.EndHorizontal();

                DrawQualityLevelPopup(qualityProp, qualityNames);
                DrawTierProfileFields(profileProp);
                DrawPipelineCapabilityHint(quality, maxLights);
            }
        }

        private static void DrawPipelineCapabilityHint(int quality, int configuredMaxLights)
        {
            if (quality < 0 || quality >= QualitySettings.names.Length) return;
            RenderPipelineAsset pipelineAsset = QualitySettings.GetRenderPipelineAssetAt(quality);
            if (pipelineAsset == null) return;
            if (!(pipelineAsset is UniversalRenderPipelineAsset urp))
            {
                DrawWrappedText($"Pipeline for Q{quality} is '{pipelineAsset.name}' ({pipelineAsset.GetType().Name}), not a URP asset.");
                return;
            }

            LightRenderingMode mainMode = urp.mainLightRenderingMode;
            LightRenderingMode addMode = urp.additionalLightsRenderingMode;
            int addLimit = urp.maxAdditionalLightsCount;
            int effectiveMain = mainMode == LightRenderingMode.PerPixel ? 1 : 0;
            int effectiveAdditional = addMode != LightRenderingMode.Disabled ? addLimit : 0;
            int effectiveCapacity = effectiveMain + effectiveAdditional;

            DrawWrappedText(
                $"URP [{quality}] {pipelineAsset.name}: Main={mainMode} ({(urp.supportsMainLightShadows ? "shadow on" : "shadow off")}, {urp.mainLightShadowmapResolution}), " +
                $"Additional={addMode} (limit {addLimit}/obj) -> effective per-object directional capacity = {effectiveCapacity}.");

            if (mainMode != LightRenderingMode.PerPixel && configuredMaxLights > 0)
            {
                DrawWrappedText(
                    $"Main light mode is {mainMode} on this URP asset: RenderSettings.sun does not run a main-light pass; preset directional lights shade objects through Additional Lights ({addMode}).");
            }

            if (configuredMaxLights > effectiveCapacity)
            {
                InspectorUiUtility.DrawNotice(
                    $"Max Directional Lights ({configuredMaxLights}) exceeds this quality level's URP effective per-object directional capacity ({effectiveCapacity}). Lights beyond that budget still cost culling and visible-light setup without shading objects. Raise the URP asset's Additional Lights Per Object Limit or lower this cap.",
                    InspectorUiUtility.WarningColor);
            }
        }

        private static void DrawWrappedText(string text)
        {
            var content = new GUIContent(text, text);
            float width = Mathf.Max(120f, EditorGUIUtility.currentViewWidth - 48f);
            float height = EditorStyles.wordWrappedLabel.CalcHeight(content, width);
            EditorGUILayout.LabelField(content, EditorStyles.wordWrappedLabel, GUILayout.Height(Mathf.Max(EditorGUIUtility.singleLineHeight, height)));
        }

        protected virtual void DrawFallbackSection()
        {
            _showFallback = InspectorUiUtility.DrawFoldoutHeader(
                "Fallback Profile",
                _showFallback,
                InspectorUiUtility.KeyColor,
                "DEFAULT",
                InspectorUiUtility.NeutralColor,
                "Used for any QualitySettings level that has no explicit binding above (and as the last-resort policy if a profile reference is null).");

            if (!_showFallback) return;
            using (PanelScope.Begin())
            {
                InspectorUiUtility.DrawMutedText("Fallback Profile applies to any unmapped QualitySettings index. For strict mobile/low-end safety, keep Fallback close to your lowest tier if you only map a subset of levels.");
                DrawTierProfileFields(FallbackProfileProp);
            }
        }

        protected virtual void DrawTierProfileFields(SerializedProperty profileProp)
        {
            if (profileProp == null) return;
            DrawField(profileProp.FindPropertyRelative("tierName"), "Tier Name", "Human-readable label (e.g. Low / Medium / High). Shown in LightingService.ActiveTierName for debugging.");

            SerializedProperty maxLightsProp = profileProp.FindPropertyRelative("maxEnabledDirectionalLights");
            DrawField(maxLightsProp, "Max Directional Lights", "Maximum number of enabled directional lights from presets simultaneously allowed on this tier (0 disables all preset directional lights). Extra pool slots stay disabled without property writes.");

            SerializedProperty shadowProp = profileProp.FindPropertyRelative("shadowPolicy");
            DrawField(shadowProp, "Shadow Policy", "UsePreset keeps each preset light's shadow mode; ForceDisableShadows forces LightShadows.None for preset pool lights on this tier.");

            DrawField(profileProp.FindPropertyRelative("applyVolumeProfile"), "Apply Volume Profile", "When disabled, preset VolumeProfile overrides are skipped (weight forced to 0) to save post-processing passes.");
            DrawField(profileProp.FindPropertyRelative("allowDynamicGIUpdate"), "Allow DynamicGI Update", "When disabled, skips DynamicGI.UpdateEnvironment() rebakes to avoid CPU environment-probe sampling spikes on low-end devices.");
        }

        private void DrawToolbar(LightingPerformanceSettings settings)
        {
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(new GUIContent("Expand All", "Expand all sections."), EditorStyles.miniButton, GUILayout.Width(74f), GUILayout.Height(20f)))
            {
                _showBindings = true;
                _showFallback = true;
            }
            if (GUILayout.Button(new GUIContent("Collapse All", "Collapse all sections."), EditorStyles.miniButton, GUILayout.Width(80f), GUILayout.Height(20f)))
            {
                _showBindings = false;
                _showFallback = false;
            }

            GUILayout.FlexibleSpace();

            if (GUILayout.Button(new GUIContent("Reset To Project Defaults", "Replace all quality bindings and Fallback Profile with project defaults mapped to Performant (0), Balanced (1), High Fidelity (2). Supports Undo."), EditorStyles.miniButton, GUILayout.Width(174f), GUILayout.Height(20f)))
            {
                serializedObject.ApplyModifiedProperties();
                Undo.RecordObject(settings, "Reset Lighting Performance Tiers");
                settings.ResetToDefaultTiers();
                EditorUtility.SetDirty(settings);
                serializedObject.Update();
                EnsureExpandedSize(QualityBindingsProp.arraySize);
            }
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.Space(2f);
        }

        private void DrawAssetBindingInfo(LightingPerformanceSettings settings)
        {
            using (PanelScope.Begin())
            {
                string address = LightingPerformanceSettings.DefaultAssetLocation;
                var addressContent = new GUIContent(address, "LightingService automatically loads this settings asset from this Addressables address during GameRuntime initialization.");
                var readOnlyStyle = new GUIStyle(EditorStyles.wordWrappedLabel) { richText = false };
                float labelWidth = EditorGUIUtility.labelWidth;
                float h = EditorGUIUtility.singleLineHeight;
                float valueWidth = Mathf.Max(60f, EditorGUIUtility.currentViewWidth - labelWidth - 40f);
                float rowHeight = Mathf.Max(h, readOnlyStyle.CalcHeight(addressContent, valueWidth));

                Rect row = EditorGUILayout.GetControlRect(false, rowHeight);
                Rect labelRect = new Rect(row.x, row.y, labelWidth, h);
                Rect valueRect = new Rect(labelRect.xMax + 4f, row.y, Mathf.Max(40f, row.width - labelWidth - 4f), rowHeight);
                EditorGUI.LabelField(labelRect, new GUIContent("Runtime Address", addressContent.tooltip));
                EditorGUI.LabelField(valueRect, addressContent, readOnlyStyle);
            }
        }

        private void DrawIssues(LightingPerformanceSettings settings)
        {
            string path = AssetDatabase.GetAssetPath(settings);
            if (!string.Equals(path, LightingPerformanceSettings.DefaultAssetLocation, StringComparison.Ordinal))
            {
                InspectorUiUtility.DrawNotice(
                    $"LightingService loads automatically from '{LightingPerformanceSettings.DefaultAssetLocation}'. This asset is at '{path}' and will NOT be loaded unless you move it there or change DefaultAssetLocation.",
                    InspectorUiUtility.WarningColor);
            }

            string[] qualityNames = QualitySettings.names;
            int bindingCount = QualityBindingsProp.arraySize;

            // Duplicate quality indices (O(n^2) over a handful of bindings, Editor-only).
            bool duplicateFound = false;
            for (int i = 0; i < bindingCount && !duplicateFound; i++)
            {
                int qi = ReadBindingQuality(QualityBindingsProp.GetArrayElementAtIndex(i));
                for (int j = i + 1; j < bindingCount; j++)
                {
                    if (qi == ReadBindingQuality(QualityBindingsProp.GetArrayElementAtIndex(j)))
                    {
                        string name = qi >= 0 && qi < qualityNames.Length ? qualityNames[qi] : qi.ToString();
                        InspectorUiUtility.DrawNotice(
                            $"Duplicate Quality Level binding for {name} (index {qi}). Only the first matching entry in the list is used by ResolveTier.",
                            InspectorUiUtility.WarningColor);
                        duplicateFound = true;
                        break;
                    }
                }
            }

            // Unmapped quality levels fall back to FallbackProfile.
            string missingText = null;
            for (int q = 0; q < qualityNames.Length; q++)
            {
                bool mapped = false;
                for (int i = 0; i < bindingCount; i++)
                {
                    if (ReadBindingQuality(QualityBindingsProp.GetArrayElementAtIndex(i)) == q)
                    {
                        mapped = true;
                        break;
                    }
                }
                if (!mapped) missingText = missingText == null ? $"{qualityNames[q]} ({q})" : $"{missingText}, {qualityNames[q]} ({q})";
            }
            if (missingText != null)
            {
                InspectorUiUtility.DrawNotice(
                    $"Unmapped QualitySettings levels use Fallback Profile: {missingText}. Add bindings for them if Fallback is higher than intended.",
                    InspectorUiUtility.SetupColor);
            }
        }

        private void DrawCurrentTierSummary(LightingPerformanceSettings settings)
        {
            int activeQuality = QualitySettings.GetQualityLevel();
            string[] names = QualitySettings.names;
            string qualityName = activeQuality >= 0 && activeQuality < names.Length ? names[activeQuality] : activeQuality.ToString();
            LightingTierProfile tier = settings.ResolveTier(activeQuality);
            string summary = tier != null
                ? $"{tier.TierName}  |  Lights <= {tier.MaxEnabledDirectionalLights}  •  {(tier.ShadowPolicy == LightingShadowPolicy.ForceDisableShadows ? "Shadows Off" : "Preset Shadows")}  •  Volume {(tier.ApplyVolumeProfile ? "On" : "Off")}  •  GI {(tier.AllowDynamicGIUpdate ? "On" : "Off")}"
                : "None";
            InspectorUiUtility.DrawMutedText($"Active now in Editor: [{activeQuality}] {qualityName}  ->  {summary}");
        }

        private static void DrawQualityLevelPopup(SerializedProperty prop, string[] qualityNames)
        {
            if (prop == null) return;
            int value = prop.intValue;
            int selected = value >= 0 && value < qualityNames.Length ? value : 0;

            Rect rect = EditorGUILayout.GetControlRect(false, EditorGUIUtility.singleLineHeight);
            Rect labelRect = new Rect(rect.x, rect.y, EditorGUIUtility.labelWidth, rect.height);
            Rect fieldRect = new Rect(rect.x + EditorGUIUtility.labelWidth + 4f, rect.y, Mathf.Max(40f, rect.width - EditorGUIUtility.labelWidth - 4f), rect.height);
            EditorGUI.LabelField(labelRect, new GUIContent("Quality Level", "Unity QualitySettings quality level index (dropdown shows QualitySettings.names)."));

            EditorGUI.BeginChangeCheck();
            // Official 3-argument overload: Popup(Rect, int, string[]).
            int next = EditorGUI.Popup(fieldRect, selected, qualityNames);
            if (EditorGUI.EndChangeCheck()) prop.intValue = next;

            if (value != selected)
            {
                EditorGUILayout.LabelField(new GUIContent($"Index {value} is outside current platform's QualitySettings; picking from the dropdown above replaces it."), EditorStyles.miniLabel);
            }
        }

        private static int ReadBindingQuality(SerializedProperty element)
        {
            SerializedProperty qualityProp = element?.FindPropertyRelative("qualityLevel");
            return qualityProp != null ? qualityProp.intValue : -1;
        }

        private static void InitializeBindingElement(SerializedProperty element, int qualityLevel)
        {
            if (element == null) return;
            element.FindPropertyRelative("qualityLevel").intValue = qualityLevel;
            SerializedProperty profile = element.FindPropertyRelative("profile");
            if (profile == null) return;
            profile.FindPropertyRelative("tierName").stringValue = "New Tier";
            profile.FindPropertyRelative("maxEnabledDirectionalLights").intValue = 2;
            profile.FindPropertyRelative("shadowPolicy").intValue = (int)LightingShadowPolicy.UsePreset;
            profile.FindPropertyRelative("applyVolumeProfile").boolValue = true;
            profile.FindPropertyRelative("allowDynamicGIUpdate").boolValue = true;
        }

        private void EnsureExpandedSize(int required)
        {
            if (_bindingExpanded.Length >= required) return;
            int oldLength = _bindingExpanded.Length;
            Array.Resize(ref _bindingExpanded, Mathf.Max(required, Mathf.Max(8, oldLength * 2)));
            for (int i = oldLength; i < _bindingExpanded.Length; i++)
                _bindingExpanded[i] = true;
        }

        private void QueueAction(int index, BindingAction action)
        {
            if (_pendingAction != BindingAction.None) return;
            _pendingIndex = index;
            _pendingAction = action;
        }

        private void ApplyPendingAction()
        {
            if (_pendingAction == BindingAction.None || _pendingIndex < 0)
            {
                _pendingAction = BindingAction.None;
                _pendingIndex = -1;
                return;
            }

            int index = _pendingIndex;
            BindingAction action = _pendingAction;
            _pendingIndex = -1;
            _pendingAction = BindingAction.None;

            int count = QualityBindingsProp.arraySize;
            if (index >= count) return;

            switch (action)
            {
                case BindingAction.MoveUp when index > 0:
                    QualityBindingsProp.MoveArrayElement(index, index - 1);
                    SwapExpanded(index, index - 1);
                    break;
                case BindingAction.MoveDown when index < count - 1:
                    QualityBindingsProp.MoveArrayElement(index, index + 1);
                    SwapExpanded(index, index + 1);
                    break;
                case BindingAction.Remove:
                    QualityBindingsProp.DeleteArrayElementAtIndex(index);
                    break;
            }
        }

        private void SwapExpanded(int a, int b)
        {
            EnsureExpandedSize(Mathf.Max(a, b) + 1);
            bool tmp = _bindingExpanded[a];
            _bindingExpanded[a] = _bindingExpanded[b];
            _bindingExpanded[b] = tmp;
        }

        private static string BuildHeaderSubtitle(LightingPerformanceSettings settings)
        {
            int mappedCount = settings.QualityBindings != null ? settings.QualityBindings.Count : 0;
            return $"Maps QualitySettings indices to lighting caps  •  {mappedCount} explicit mappings";
        }

        private static void DrawField(SerializedProperty prop, string label, string tooltip)
        {
            if (prop == null) return;
            var content = new GUIContent(label, tooltip);
            float height = EditorGUI.GetPropertyHeight(prop, content, true);
            Rect rect = EditorGUILayout.GetControlRect(false, height);
            EditorGUI.PropertyField(rect, prop, content, true);
        }

        private static float ResolveLabelWidth()
        {
            float viewWidth = EditorGUIUtility.currentViewWidth;
            if (viewWidth < 320f) return 114f;
            if (viewWidth < 420f) return 138f;
            return 156f;
        }

        private readonly struct LabelWidthScope : IDisposable
        {
            private readonly float _previous;

            internal LabelWidthScope(float width)
            {
                _previous = EditorGUIUtility.labelWidth;
                EditorGUIUtility.labelWidth = width;
            }

            public void Dispose()
            {
                EditorGUIUtility.labelWidth = _previous;
            }
        }

        private struct PanelScope : IDisposable
        {
            private bool _disposed;

            private PanelScope(bool open)
            {
                if (open) InspectorUiUtility.BeginPanel();
                _disposed = false;
            }

            internal static PanelScope Begin()
            {
                return new PanelScope(true);
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                InspectorUiUtility.EndPanel();
            }
        }
    }
}
