using CycloneGames.UIFramework.Editor;
using GameJam.Rendering;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEngine;

namespace GameJam.EditorTools
{
    [CustomEditor(typeof(SceneLightingContext))]
    public sealed class SceneLightingContextEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var context = (SceneLightingContext)target;

            SerializedProperty presetProp = serializedObject.FindProperty("preset");
            SerializedProperty guidProp = presetProp.FindPropertyRelative("m_GUID");
            SerializedProperty locationProp = presetProp.FindPropertyRelative("m_Location");

            // Keep AssetRef.Runtime Location automatically aligned with the selected asset's Addressables address.
            string currentGuid = guidProp.stringValue ?? string.Empty;
            string currentPath = string.IsNullOrWhiteSpace(currentGuid) ? string.Empty : AssetDatabase.GUIDToAssetPath(currentGuid);
            if (!string.IsNullOrEmpty(currentPath))
            {
                string expectedLocation = ResolvePresetAddress(currentGuid, currentPath);
                if (!string.Equals(locationProp.stringValue, expectedLocation, System.StringComparison.Ordinal))
                    locationProp.stringValue = expectedLocation;
            }

            string locationText = locationProp.stringValue ?? string.Empty;
            bool bound = !string.IsNullOrWhiteSpace(locationText);

            InspectorUiUtility.DrawInspectorTitle(
                "Scene Lighting Context",
                "Binds this scene activation to a LightingPreset (applied and cleaned by lifecycle)",
                InspectorUiUtility.SetupColor,
                bound ? "BOUND" : "UNSET",
                bound ? InspectorUiUtility.SuccessColor : InspectorUiUtility.NeutralColor);

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            // Single LightingPreset ObjectField. Auto-writes both AssetRef GUID and Runtime Location on change.
            float h = EditorGUIUtility.singleLineHeight;
            Rect objectRect = EditorGUILayout.GetControlRect(false, h);
            var objectContent = new GUIContent("Lighting Preset", "Pick or drop a LightingPreset asset. Runtime Location (Addressables key) is filled automatically from this asset and kept in sync if the asset is moved or renamed.");

            LightingPreset currentAsset = LoadPresetAsset(currentGuid, locationText);
            EditorGUI.BeginChangeCheck();
            var newAsset = (LightingPreset)EditorGUI.ObjectField(objectRect, objectContent, currentAsset, typeof(LightingPreset), false);
            if (EditorGUI.EndChangeCheck())
            {
                if (newAsset != null)
                {
                    string path = AssetDatabase.GetAssetPath(newAsset);
                    string guid = AssetDatabase.AssetPathToGUID(path);
                    guidProp.stringValue = guid ?? string.Empty;
                    locationProp.stringValue = ResolvePresetAddress(guid, path);
                    currentAsset = newAsset;
                    currentGuid = guidProp.stringValue;
                    locationText = locationProp.stringValue;
                }
                else
                {
                    guidProp.stringValue = string.Empty;
                    locationProp.stringValue = string.Empty;
                    currentAsset = null;
                    currentGuid = string.Empty;
                    locationText = string.Empty;
                }
            }

            // Read-only selectable Runtime Address row (cannot be typed into).
            string currentLocation = locationProp.stringValue ?? string.Empty;
            string displayAddress = !string.IsNullOrWhiteSpace(currentLocation) ? currentLocation : "(select a Lighting Preset above)";
            var readOnlyStyle = new GUIStyle(EditorStyles.wordWrappedLabel) { richText = false };
            var addressContent = new GUIContent(displayAddress, currentLocation);

            float valueWidth = Mathf.Max(60f, EditorGUIUtility.currentViewWidth - EditorGUIUtility.labelWidth - 40f);
            float rowHeight = Mathf.Max(h, readOnlyStyle.CalcHeight(addressContent, valueWidth));
            Rect addressRow = EditorGUILayout.GetControlRect(false, rowHeight);
            Rect labelRect = new Rect(addressRow.x, addressRow.y, EditorGUIUtility.labelWidth, h);
            Rect valueRect = new Rect(labelRect.xMax + 4f, addressRow.y, Mathf.Max(40f, addressRow.width - EditorGUIUtility.labelWidth - 4f), rowHeight);

            EditorGUI.LabelField(labelRect, new GUIContent("Runtime Address", "Read-only runtime key (AssetRef.Location) passed to Addressables. Auto-synced from the selected preset asset."));
            EditorGUI.LabelField(valueRect, addressContent, readOnlyStyle);

            DrawField(serializedObject.FindProperty("blendDurationSeconds"),
                "Lighting Blend Duration", "Seconds to blend lighting parameters (directional lights, skybox, ambient, fog, Volume) to this preset on scene entry. 0 = apply instantly under cover. Does not affect the screen transition animation.");

            string summary = BuildSummary(currentAsset, locationText);
            if (!string.IsNullOrEmpty(summary))
                InspectorUiUtility.DrawMutedText(summary);

            EditorGUILayout.EndVertical();

            InspectorUiUtility.DrawNotice(
                "No MonoBehaviour callbacks mutate lighting: StreamingSceneLifecycleBase applies this preset under the transition cover after SubScenes load and clears it on exit. Put local point/spot lights, probes, and non-global Volumes in this SubScene freely; preset directional lights are pooled and owned by LightingService.",
                InspectorUiUtility.SetupColor);

            serializedObject.ApplyModifiedProperties();
        }

        private static LightingPreset LoadPresetAsset(string guid, string location)
        {
            if (!string.IsNullOrWhiteSpace(guid))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!string.IsNullOrEmpty(path))
                {
                    var byGuid = AssetDatabase.LoadAssetAtPath<LightingPreset>(path);
                    if (byGuid != null) return byGuid;
                }
            }

            if (!string.IsNullOrWhiteSpace(location) && location.StartsWith("Assets/", System.StringComparison.Ordinal))
                return AssetDatabase.LoadAssetAtPath<LightingPreset>(location);

            return null;
        }

        private static string ResolvePresetAddress(string guid, string assetPath)
        {
            if (string.IsNullOrWhiteSpace(guid)) return string.Empty;
            try
            {
                var settings = AddressableAssetSettingsDefaultObject.Settings;
                if (settings != null)
                {
                    var entry = settings.FindAssetEntry(guid, true);
                    if (entry != null && !string.IsNullOrWhiteSpace(entry.address))
                        return entry.address;
                }
            }
            catch
            {
                // Fall back to asset path if settings unavailable.
            }
            return assetPath ?? string.Empty;
        }

        private static string BuildSummary(LightingPreset preset, string location)
        {
            if (preset == null)
                return string.IsNullOrWhiteSpace(location)
                    ? "No preset selected. Pick or drop a LightingPreset above."
                    : "Preset asset is not found at location: " + location;

            string sky = preset.SkyboxMaterial != null ? preset.SkyboxMaterial.name : "None";
            string fog = preset.FogEnabled ? preset.FogMode.ToString() : "Off";
            string vol = preset.VolumeProfile != null ? preset.VolumeProfile.name : "None";
            int total = preset.DirectionalLights != null ? preset.DirectionalLights.Count : 0;
            int enabled = 0;
            if (preset.DirectionalLights != null)
            {
                for (int i = 0; i < preset.DirectionalLights.Count; i++)
                    if (preset.DirectionalLights[i] != null && preset.DirectionalLights[i].Enabled) enabled++;
            }
            return $"Summary  |  Skybox: {sky}  •  Dir Lights: {enabled}/{total}  •  Fog: {fog}  •  Volume: {vol}";
        }

        private static void DrawField(SerializedProperty prop, string label, string tooltip)
        {
            if (prop == null) return;
            var content = new GUIContent(label, tooltip);
            float height = EditorGUI.GetPropertyHeight(prop, content, true);
            Rect rect = EditorGUILayout.GetControlRect(false, height);
            EditorGUI.PropertyField(rect, prop, content, true);
        }
    }
}
