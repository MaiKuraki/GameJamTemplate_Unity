using System;
using System.Collections.Generic;
using CycloneGames.UIFramework.Editor;
using GameJam.Rendering;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace GameJam.EditorTools
{
    /// <summary>
    /// Extensible inspector for LightingPreset (applies to subclasses via isEditorForChildClasses).
    /// Subclasses can override individual Draw*Section methods, PresetTitle / AccentColor, CreatePreviewValues,
    /// extend CacheProperties for extra serialized fields, or append modules in DrawExtraSections.
    /// </summary>
    [CustomEditor(typeof(LightingPreset), true)]
    public class LightingPresetEditor : Editor
    {
        private bool _showSkyAmbient = true;
        private bool _showDirectionalLights = true;
        private bool _showFog;
        private bool _showVolume;

        private bool[] _lightCardExpanded = Array.Empty<bool>();
        private int _pendingLightIndex = -1;
        private LightListAction _pendingLightAction;

        private bool _previewing;
        private GameObject _previewRoot;
        private readonly List<Light> _previewLights = new List<Light>();
        private LightingApplyContext _previewApplyContext;
        private LightingApplyContext _previewBackupContext;
        private LightingPresetValues _previewBackup;

        private enum LightListAction
        {
            None = 0,
            MoveUp = 1,
            MoveDown = 2,
            Remove = 3,
        }

        protected SerializedProperty DirectionalLightsProp;

        protected SerializedProperty SkyboxProp;
        protected SerializedProperty AmbientModeProp;
        protected SerializedProperty AmbientIntensityProp;
        protected SerializedProperty AmbientFlatProp;
        protected SerializedProperty AmbientSkyProp;
        protected SerializedProperty AmbientEquatorProp;
        protected SerializedProperty AmbientGroundProp;
        protected SerializedProperty DefaultReflectionModeProp;
        protected SerializedProperty ReflectionIntensityProp;

        protected SerializedProperty FogEnabledProp;
        protected SerializedProperty FogColorProp;
        protected SerializedProperty FogModeProp;
        protected SerializedProperty FogDensityProp;
        protected SerializedProperty FogStartProp;
        protected SerializedProperty FogEndProp;

        protected SerializedProperty VolumeProfileProp;
        protected SerializedProperty VolumeWeightProp;
        protected SerializedProperty VolumePriorityProp;

        protected virtual string PresetTitle => "Lighting Preset";
        protected virtual Color AccentColor => InspectorUiUtility.SetupColor;

        protected virtual void CacheProperties()
        {
            DirectionalLightsProp = serializedObject.FindProperty("directionalLights");

            SkyboxProp = serializedObject.FindProperty("skyboxMaterial");
            AmbientModeProp = serializedObject.FindProperty("ambientMode");
            AmbientIntensityProp = serializedObject.FindProperty("ambientIntensity");
            AmbientFlatProp = serializedObject.FindProperty("ambientLight");
            AmbientSkyProp = serializedObject.FindProperty("ambientSkyColor");
            AmbientEquatorProp = serializedObject.FindProperty("ambientEquatorColor");
            AmbientGroundProp = serializedObject.FindProperty("ambientGroundColor");
            DefaultReflectionModeProp = serializedObject.FindProperty("defaultReflectionMode");
            ReflectionIntensityProp = serializedObject.FindProperty("reflectionIntensity");

            FogEnabledProp = serializedObject.FindProperty("fogEnabled");
            FogColorProp = serializedObject.FindProperty("fogColor");
            FogModeProp = serializedObject.FindProperty("fogMode");
            FogDensityProp = serializedObject.FindProperty("fogDensity");
            FogStartProp = serializedObject.FindProperty("fogStartDistance");
            FogEndProp = serializedObject.FindProperty("fogEndDistance");

            VolumeProfileProp = serializedObject.FindProperty("volumeProfile");
            VolumeWeightProp = serializedObject.FindProperty("volumeWeight");
            VolumePriorityProp = serializedObject.FindProperty("volumePriority");
        }

        private void OnDisable()
        {
            StopPreview();
        }

        public override void OnInspectorGUI()
        {
            if (DirectionalLightsProp == null || DirectionalLightsProp.serializedObject != serializedObject)
                CacheProperties();

            serializedObject.Update();
            var preset = (LightingPreset)target;

            Color titleBadgeColor = _previewing ? InspectorUiUtility.WarningColor : AccentColor;
            string titleBadge = _previewing ? "PREVIEW" : ((AmbientMode)AmbientModeProp.intValue).ToString();
            InspectorUiUtility.DrawInspectorTitle(PresetTitle, BuildSubtitle(), AccentColor, titleBadge, titleBadgeColor);

            DrawToolbar(preset);
            DrawIssues(preset);

            using (new LabelWidthScope(ResolveLabelWidth()))
            {
                DrawSections();
            }

            bool changed = serializedObject.ApplyModifiedProperties();
            if (changed && _previewing) ApplyPreviewValues(preset);
        }

        protected virtual string BuildSubtitle()
        {
            var preset = (LightingPreset)target;
            IReadOnlyList<DirectionalLightSetting> lights = preset.DirectionalLights;
            int total = lights != null ? lights.Count : 0;
            int enabledCount = CountEnabledLights(lights);
            string fogText = preset.FogEnabled ? "Fog On" : "Fog Off";
            string volText = preset.VolumeProfile != null ? preset.VolumeProfile.name : "No Volume";
            return $"{enabledCount}/{total} Dir Lights  •  {fogText}  •  {volText}";
        }

        private void DrawToolbar(LightingPreset preset)
        {
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(new GUIContent("Expand All", "Expand all sections."), EditorStyles.miniButton, GUILayout.Width(74f), GUILayout.Height(20f)))
                SetAllSections(true);
            if (GUILayout.Button(new GUIContent("Collapse All", "Collapse all sections."), EditorStyles.miniButton, GUILayout.Width(80f), GUILayout.Height(20f)))
                SetAllSections(false);

            GUILayout.FlexibleSpace();

            if (!_previewing)
            {
                if (GUILayout.Button(new GUIContent("Preview", "Preview this preset in the Scene view using the full preset (before hardware quality-tier caps). Original RenderSettings are restored on Stop Preview or when closing this Inspector."), EditorStyles.miniButton, GUILayout.Width(84f), GUILayout.Height(20f)))
                    StartPreview();
            }
            else
            {
                if (GUILayout.Button(new GUIContent("Refresh", "Re-apply current preview values."), EditorStyles.miniButton, GUILayout.Width(70f), GUILayout.Height(20f)))
                    ApplyPreviewValues(preset);
                if (GUILayout.Button(new GUIContent("Stop & Restore", "Stop preview, destroy preview lights/volume, and restore the original RenderSettings."), EditorStyles.miniButton, GUILayout.Width(106f), GUILayout.Height(20f)))
                    StopPreview();
            }
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.Space(2f);
        }

        private void DrawIssues(LightingPreset preset)
        {
            if (preset.AmbientMode == AmbientMode.Skybox && preset.SkyboxMaterial == null)
            {
                InspectorUiUtility.DrawNotice(
                    "Ambient Mode is Skybox, but Skybox Material is empty. Sky and skybox-based ambient will render dark until a skybox material is assigned.",
                    InspectorUiUtility.WarningColor);
            }

            if (preset.FogEnabled && preset.FogMode == FogMode.Linear && preset.FogEndDistance <= preset.FogStartDistance)
            {
                InspectorUiUtility.DrawNotice(
                    "Linear Fog End Distance should be greater than Start Distance so fog blends visibly across distance.",
                    InspectorUiUtility.WarningColor);
            }

            IReadOnlyList<DirectionalLightSetting> lights = preset.DirectionalLights;
            int total = lights != null ? lights.Count : 0;
            int enabledCount = CountEnabledLights(lights);
            if (total > 0 && enabledCount == 0)
            {
                InspectorUiUtility.DrawMutedText("All directional lights are disabled in this preset (suitable for interiors/caves). Non-pool scene lights are untouched.");
            }

            for (int i = 0; i < total; i++)
            {
                DirectionalLightSetting light = lights[i];
                if (light == null || !light.Enabled) continue;
                if (light.RenderingLayerMask == 0)
                {
                    InspectorUiUtility.DrawNotice(
                        $"Directional light #{i} ({light.Label}) has Rendering Layer Mask = 0, so it affects no rendering layers. Use 1 for layer 0 (default).",
                        InspectorUiUtility.WarningColor);
                }
            }
        }

        protected virtual void DrawSections()
        {
            DrawDirectionalLightsSection();
            DrawSkyAndAmbientSection();
            DrawFogSection();
            DrawVolumeSection();
            DrawExtraSections();
        }

        /// <summary>Override to append custom sections for a LightingPreset subclass without replacing built-ins.</summary>
        protected virtual void DrawExtraSections()
        {
        }

        protected virtual void DrawDirectionalLightsSection()
        {
            int count = DirectionalLightsProp.arraySize;
            EnsureLightCardExpandedSize(count);
            int enabledCount = 0;
            for (int i = 0; i < count; i++)
            {
                SerializedProperty enabledProp = DirectionalLightsProp.GetArrayElementAtIndex(i).FindPropertyRelative("enabled");
                if (enabledProp != null && enabledProp.boolValue) enabledCount++;
            }

            _showDirectionalLights = InspectorUiUtility.DrawFoldoutHeader(
                "Directional Lights", _showDirectionalLights, InspectorUiUtility.AssetColor,
                $"{enabledCount}/{count} ON",
                enabledCount > 0 ? InspectorUiUtility.SuccessColor : InspectorUiUtility.NeutralColor,
                "Pool-backed directional lights owned by LightingService. Index order determines pool slot: first enabled light becomes RenderSettings.sun (URP main light), later enabled lights become URP additional directional lights.");

            if (!_showDirectionalLights) return;

            using (PanelScope.Begin())
            {
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button(new GUIContent("+ Add Light", "Append a directional light initialized with default Key Light settings (Rendering Layer Mask = 1)."), EditorStyles.miniButton, GUILayout.Width(86f), GUILayout.Height(20f)))
                {
                    int newIndex = DirectionalLightsProp.arraySize;
                    DirectionalLightsProp.arraySize = newIndex + 1;
                    InitializeLightElement(DirectionalLightsProp.GetArrayElementAtIndex(newIndex), newIndex == 0 ? "Key Light" : $"Light {newIndex + 1}");
                    EnsureLightCardExpandedSize(DirectionalLightsProp.arraySize);
                    _lightCardExpanded[newIndex] = true;
                }

                if (GUILayout.Button(new GUIContent("Single Key Light", "Replace the list with one default Key Light entry (Undo supported)."), EditorStyles.miniButton, GUILayout.Width(104f), GUILayout.Height(20f)))
                {
                    DirectionalLightsProp.arraySize = 1;
                    InitializeLightElement(DirectionalLightsProp.GetArrayElementAtIndex(0), "Key Light");
                    EnsureLightCardExpandedSize(1);
                    _lightCardExpanded[0] = true;
                }
                GUILayout.FlexibleSpace();
                EditorGUILayout.EndHorizontal();

                if (DirectionalLightsProp.arraySize == 0)
                {
                    InspectorUiUtility.DrawMutedText("No preset directional lights. Applying this preset disables LightingService's pool lights (local point/spot lights and probes in SubScenes are unaffected).");
                }

                for (int i = 0; i < DirectionalLightsProp.arraySize; i++)
                {
                    SerializedProperty element = DirectionalLightsProp.GetArrayElementAtIndex(i);
                    DrawLightCard(element, i, DirectionalLightsProp.arraySize);
                }

                ApplyPendingLightAction();
            }
        }

        protected virtual void DrawLightCard(SerializedProperty element, int index, int count)
        {
            if (element == null) return;
            SerializedProperty labelProp = element.FindPropertyRelative("label");
            SerializedProperty enabledProp = element.FindPropertyRelative("enabled");
            SerializedProperty intensityProp = element.FindPropertyRelative("intensity");
            SerializedProperty shadowsProp = element.FindPropertyRelative("shadows");

            string lightLabel = labelProp != null && !string.IsNullOrEmpty(labelProp.stringValue) ? labelProp.stringValue : $"Light {index + 1}";
            bool enabled = enabledProp != null && enabledProp.boolValue;
            float intensity = intensityProp != null ? intensityProp.floatValue : 0f;
            var shadows = (LightShadows)(shadowsProp != null ? shadowsProp.intValue : 0);

            using (InspectorUiUtility.BeginNestedFoldout(
                $"#{index}  {lightLabel}",
                ref _lightCardExpanded[index],
                enabled ? "ON" : "OFF",
                enabled ? InspectorUiUtility.SuccessColor : InspectorUiUtility.NeutralColor,
                $"Intensity {intensity:0.##}  •  {shadows}",
                index == 0 ? "Slot 0: if enabled (and within hardware tier budget), this light becomes RenderSettings.sun (URP main light)." : $"Pool slot {index}. First enabled slot becomes the URP main light."))
            {
                if (!_lightCardExpanded[index]) return;

                EditorGUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(index == 0))
                {
                    if (GUILayout.Button(new GUIContent("Up", "Move this light one slot earlier (earlier slot has priority for RenderSettings.sun)."), EditorStyles.miniButton, GUILayout.Width(32f)))
                        QueueLightAction(index, LightListAction.MoveUp);
                }
                using (new EditorGUI.DisabledScope(index >= count - 1))
                {
                    if (GUILayout.Button(new GUIContent("Down", "Move this light one slot later."), EditorStyles.miniButton, GUILayout.Width(40f)))
                        QueueLightAction(index, LightListAction.MoveDown);
                }
                if (GUILayout.Button(new GUIContent("Remove", "Remove this directional light entry."), EditorStyles.miniButton, GUILayout.Width(56f)))
                    QueueLightAction(index, LightListAction.Remove);
                EditorGUILayout.EndHorizontal();

                DrawLightCardFields(element, index);
            }
        }

        protected virtual void DrawLightCardFields(SerializedProperty element, int index)
        {
            DrawField(element.FindPropertyRelative("label"), "Label", "Inspector note only (e.g. Key Sun, Moon Fill). Pool slot is the list index, not this label.");
            SerializedProperty enabledProp = element.FindPropertyRelative("enabled");
            DrawField(enabledProp, "Enabled", "Whether this directional light participates in the preset (subject to quality-tier light budget).");

            using (new EditorGUI.DisabledScope(enabledProp != null && !enabledProp.boolValue))
            {
                DrawField(element.FindPropertyRelative("color"), "Color", "Directional light RGB tint. Blended linearly (Color.Lerp) during transitions.");
                DrawField(element.FindPropertyRelative("intensity"), "Intensity", "Directional light intensity. Fading a light in/out interpolates effective intensity smoothly.");
                DrawField(element.FindPropertyRelative("eulerAngles"), "Rotation", "Euler angles (pitch X, yaw Y, roll Z). Blended via Quaternion.Slerp to avoid angle wrap-around flips.");

                SerializedProperty shadowsProp = element.FindPropertyRelative("shadows");
                DrawField(shadowsProp, "Shadows", "Shadow mode for this light. Only the URP main light (first enabled pool slot) casts main light shadows; low quality tiers can force shadows off.");
                if (shadowsProp != null && (LightShadows)shadowsProp.intValue != LightShadows.None)
                    DrawField(element.FindPropertyRelative("shadowStrength"), "Shadow Strength", "Shadow darkness multiplier between 0 and 1.");

                SerializedProperty tempProp = element.FindPropertyRelative("useColorTemperature");
                DrawField(tempProp, "Use Color Temperature", "Enable physical color temperature in Kelvin instead of plain RGB tint.");
                if (tempProp != null && tempProp.boolValue)
                    DrawField(element.FindPropertyRelative("colorTemperature"), "Color Temperature (K)", "Physical color temperature (6570K daylight, 3200K tungsten, 10000K cool moonlight).");

                DrawField(element.FindPropertyRelative("renderingLayerMask"), "Rendering Layer Mask", "Bitfield of URP rendering layers this light affects (1 = layer 0 only, 3 = layers 0 and 1, 255 = layers 0-7). 0 affects nothing.");
            }
        }

        protected virtual void DrawSkyAndAmbientSection()
        {
            _showSkyAmbient = InspectorUiUtility.DrawFoldoutHeader(
                "Sky, Ambient & Reflections", _showSkyAmbient, InspectorUiUtility.SetupColor,
                ((AmbientMode)AmbientModeProp.intValue).ToString(), InspectorUiUtility.SetupColor,
                "Global skybox, ambient lighting and default reflection settings applied to RenderSettings.");

            if (!_showSkyAmbient) return;

            using (PanelScope.Begin())
            {
                DrawField(SkyboxProp, "Skybox Material", "Skybox material asset applied to RenderSettings.skybox.");
                DrawField(AmbientModeProp, "Ambient Mode", "Select which ambient colors apply below.");

                var mode = (AmbientMode)AmbientModeProp.intValue;
                if (mode == AmbientMode.Skybox)
                {
                    DrawField(AmbientIntensityProp, "Ambient Intensity", "Skybox ambient intensity multiplier (applies only when Ambient Mode is Skybox).");
                }
                else if (mode == AmbientMode.Flat)
                {
                    DrawField(AmbientFlatProp, "Ambient Color", "Flat ambient color used when Ambient Mode is Flat.");
                }
                else if (mode == AmbientMode.Trilight)
                {
                    DrawField(AmbientSkyProp, "Ambient Sky Color", "Upper hemisphere ambient color (Trilight mode).");
                    DrawField(AmbientEquatorProp, "Ambient Equator Color", "Horizon ambient color (Trilight mode).");
                    DrawField(AmbientGroundProp, "Ambient Ground Color", "Lower hemisphere ambient color (Trilight mode).");
                }

                DrawField(DefaultReflectionModeProp, "Default Reflection Mode", "Skybox uses reflections from the skybox; Custom uses the scene's custom reflection cubemap setting.");
                DrawField(ReflectionIntensityProp, "Reflection Intensity", "Intensity multiplier for default environment reflections.");
            }
        }

        protected virtual void DrawFogSection()
        {
            _showFog = InspectorUiUtility.DrawFoldoutHeader(
                "Fog", _showFog, InspectorUiUtility.RuntimeColor,
                FogEnabledProp.boolValue ? "ON" : "OFF",
                FogEnabledProp.boolValue ? InspectorUiUtility.WarningColor : InspectorUiUtility.NeutralColor,
                "Global fog parameters written to RenderSettings (supported by URP built-in shaders).");

            if (!_showFog) return;
            using (PanelScope.Begin())
            {
                DrawField(FogEnabledProp, "Enable Fog", "Enable global fog on RenderSettings.");
                using (new EditorGUI.DisabledScope(!FogEnabledProp.boolValue))
                {
                    DrawField(FogColorProp, "Fog Color", "Fog color tint.");
                    var mode = (FogMode)FogModeProp.intValue;
                    DrawField(FogModeProp, "Fog Mode", "Linear, Exponential, or ExponentialSquared.");
                    if (mode == FogMode.Linear)
                    {
                        DrawField(FogStartProp, "Start Distance", "Distance where linear fog begins.");
                        DrawField(FogEndProp, "End Distance", "Distance where linear fog reaches full density.");
                    }
                    else
                    {
                        DrawField(FogDensityProp, "Fog Density", "Exponential fog density.");
                    }
                }
            }
        }

        protected virtual void DrawVolumeSection()
        {
            _showVolume = InspectorUiUtility.DrawFoldoutHeader(
                "Global Volume", _showVolume, InspectorUiUtility.KeyColor,
                VolumeProfileProp.objectReferenceValue != null ? "PROFILE" : "NONE",
                VolumeProfileProp.objectReferenceValue != null ? InspectorUiUtility.SuccessColor : InspectorUiUtility.NeutralColor,
                "Global URP VolumeProfile applied through sharedProfile on the global environment Volume.");

            if (!_showVolume) return;
            using (PanelScope.Begin())
            {
                DrawField(VolumeProfileProp, "Volume Profile", "URP VolumeProfile asset. Assigned via sharedProfile so no runtime profile clone is created.");
                if (VolumeProfileProp.objectReferenceValue != null)
                {
                    DrawField(VolumeWeightProp, "Volume Weight", "Blend weight of this global VolumeProfile (0 to 1). Cross-fades smoothly when switching between different profiles.");
                    DrawField(VolumePriorityProp, "Volume Priority", "Global Volume priority relative to other global volumes in loaded scenes. During Editor preview, scene volumes with higher priority can still override local overrides.");
                }
                else
                {
                    InspectorUiUtility.DrawMutedText("No Volume Profile assigned: the global environment Volume weight is set to 0 when this preset is applied.");
                }
            }
        }

        /// <summary>Override to build custom snapshot values for Scene view preview (defaults to polymorphic preset.CreateValues()).</summary>
        protected virtual LightingPresetValues CreatePreviewValues(LightingPreset preset)
        {
            return preset.CreateValues();
        }

        private void SetAllSections(bool expanded)
        {
            _showSkyAmbient = expanded;
            _showDirectionalLights = expanded;
            _showFog = expanded;
            _showVolume = expanded;
        }

        private static int CountEnabledLights(IReadOnlyList<DirectionalLightSetting> lights)
        {
            if (lights == null) return 0;
            int count = 0;
            for (int i = 0; i < lights.Count; i++)
                if (lights[i] != null && lights[i].Enabled) count++;
            return count;
        }

        private void EnsureLightCardExpandedSize(int required)
        {
            if (_lightCardExpanded.Length >= required) return;
            int oldLength = _lightCardExpanded.Length;
            Array.Resize(ref _lightCardExpanded, Mathf.Max(required, Mathf.Max(8, oldLength * 2)));
            for (int i = oldLength; i < _lightCardExpanded.Length; i++)
                _lightCardExpanded[i] = true;
        }

        private static void InitializeLightElement(SerializedProperty element, string label)
        {
            if (element == null) return;
            element.FindPropertyRelative("label").stringValue = label;
            element.FindPropertyRelative("enabled").boolValue = true;
            element.FindPropertyRelative("color").colorValue = Color.white;
            element.FindPropertyRelative("intensity").floatValue = 1f;
            element.FindPropertyRelative("eulerAngles").vector3Value = new Vector3(50f, -30f, 0f);
            element.FindPropertyRelative("shadows").intValue = (int)LightShadows.None;
            element.FindPropertyRelative("shadowStrength").floatValue = 0.85f;
            element.FindPropertyRelative("useColorTemperature").boolValue = false;
            element.FindPropertyRelative("colorTemperature").floatValue = 6570f;
            element.FindPropertyRelative("renderingLayerMask").intValue = 1;
        }

        private void QueueLightAction(int index, LightListAction action)
        {
            if (_pendingLightAction != LightListAction.None) return;
            _pendingLightIndex = index;
            _pendingLightAction = action;
        }

        private void ApplyPendingLightAction()
        {
            if (_pendingLightAction == LightListAction.None || _pendingLightIndex < 0)
            {
                _pendingLightAction = LightListAction.None;
                _pendingLightIndex = -1;
                return;
            }

            int index = _pendingLightIndex;
            LightListAction action = _pendingLightAction;
            _pendingLightIndex = -1;
            _pendingLightAction = LightListAction.None;

            int count = DirectionalLightsProp.arraySize;
            if (index >= count) return;

            switch (action)
            {
                case LightListAction.MoveUp when index > 0:
                    DirectionalLightsProp.MoveArrayElement(index, index - 1);
                    SwapExpanded(index, index - 1);
                    break;
                case LightListAction.MoveDown when index < count - 1:
                    DirectionalLightsProp.MoveArrayElement(index, index + 1);
                    SwapExpanded(index, index + 1);
                    break;
                case LightListAction.Remove:
                    SerializedProperty element = DirectionalLightsProp.GetArrayElementAtIndex(index);
                    bool isObjectReference = element.propertyType == SerializedPropertyType.ObjectReference;
                    DirectionalLightsProp.DeleteArrayElementAtIndex(index);
                    if (isObjectReference) DirectionalLightsProp.DeleteArrayElementAtIndex(index);
                    break;
            }
        }

        private void SwapExpanded(int a, int b)
        {
            EnsureLightCardExpandedSize(Mathf.Max(a, b) + 1);
            bool tmp = _lightCardExpanded[a];
            _lightCardExpanded[a] = _lightCardExpanded[b];
            _lightCardExpanded[b] = tmp;
        }

        private void StartPreview()
        {
            if (_previewing) return;

            // Backup RenderSettings with a context that owns no pool lights so ApplyTo restores RenderSettings.sun
            // via SunReference and never mutates any scene light component.
            _previewBackup = new LightingPresetValues();
            _previewBackupContext = new LightingApplyContext
            {
                Pool = Array.Empty<Light>(),
                PoolCount = 0,
                Volume = null,
                Limits = LightingPerformanceLimits.Unrestricted
            };
            _previewBackup.CaptureFromLive(_previewBackupContext);

            _previewRoot = new GameObject("[LightingPresetEditorPreview]")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            _previewRoot.transform.localRotation = Quaternion.identity;

            var volumeObject = new GameObject("Preview Global Volume") { hideFlags = HideFlags.HideAndDontSave };
            volumeObject.transform.SetParent(_previewRoot.transform, false);
            var volume = volumeObject.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 50f;
            volume.weight = 0f;
            volume.sharedProfile = null;

            _previewApplyContext = new LightingApplyContext
            {
                Volume = volume,
                Limits = LightingPerformanceLimits.Unrestricted
            };
            _previewLights.Clear();
            EnsurePreviewPoolCapacity(4);
            _previewApplyContext.PoolCount = _previewLights.Count;

            _previewing = true;
            ApplyPreviewValues((LightingPreset)target);
        }

        private void ApplyPreviewValues(LightingPreset preset)
        {
            if (!_previewing || preset == null || _previewApplyContext == null) return;
            LightingPresetValues values = CreatePreviewValues(preset);
            if (values == null) return;

            EnsurePreviewPoolCapacity(values.LightCount);
            values.ApplyTo(_previewApplyContext);

            DynamicGI.UpdateEnvironment();
            SceneView.RepaintAll();
        }

        private void EnsurePreviewPoolCapacity(int required)
        {
            if (required <= _previewLights.Count)
            {
                _previewApplyContext.PoolCount = _previewLights.Count;
                return;
            }

            for (int i = _previewLights.Count; i < required; i++)
            {
                var lightObject = new GameObject($"Preview Directional Light {i}") { hideFlags = HideFlags.HideAndDontSave };
                lightObject.transform.SetParent(_previewRoot.transform, false);
                lightObject.transform.localRotation = Quaternion.identity;
                Light light = lightObject.AddComponent<Light>();
                light.type = LightType.Directional;
                light.enabled = false;
                light.shadows = LightShadows.None;
                _previewLights.Add(light);
            }

            _previewApplyContext.EnsurePoolCapacity(_previewLights.Count);
            for (int i = 0; i < _previewLights.Count; i++)
                _previewApplyContext.Pool[i] = _previewLights[i];
            _previewApplyContext.PoolCount = _previewLights.Count;
        }

        private void StopPreview()
        {
            if (!_previewing) return;
            _previewing = false;

            if (_previewBackup != null && _previewBackupContext != null)
            {
                try { _previewBackup.ApplyTo(_previewBackupContext); }
                catch (Exception exception) { Debug.LogWarning($"Lighting preview restore warning: {exception.Message}"); }
            }

            if (_previewRoot != null)
            {
                UnityEngine.Object.DestroyImmediate(_previewRoot);
                _previewRoot = null;
            }

            _previewLights.Clear();
            _previewApplyContext = null;
            _previewBackup = null;
            _previewBackupContext = null;

            DynamicGI.UpdateEnvironment();
            SceneView.RepaintAll();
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
            if (viewWidth < 320f) return 108f;
            if (viewWidth < 420f) return 136f;
            return 152f;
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
