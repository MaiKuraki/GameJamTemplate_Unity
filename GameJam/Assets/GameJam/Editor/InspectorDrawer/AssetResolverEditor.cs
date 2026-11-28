using GameJam.AssetManagement;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace GameJam.AssetManagement.Editor
{
    [CustomEditor(typeof(AssetResolver))]
    public class AssetResolverEditor : UnityEditor.Editor
    {
        private const float HeaderHeight = 38f;
        private const float SectionGap = 6f;

        private SerializedProperty _listProp;
        private SerializedProperty _waitForDelayedProp;
        private ReorderableList _entriesList;
        private ValidationResult _validationCache;
        private bool _validationDirty = true;

        private static GUIStyle s_CardStyle;
        private static GUIStyle s_HeaderStyle;
        private static GUIStyle s_SubtitleStyle;
        private static GUIStyle s_SectionStyle;
        private static GUIStyle s_PillStyle;
        private static GUIStyle s_PillLightStyle;
        private static GUIStyle s_MiniWarningStyle;
        private static bool s_StylesInitialized;

        private static readonly GUIContent s_PrefabLabel = new GUIContent("Prefab");
        private static readonly GUIContent s_DisplayLabel = new GUIContent("Display Name");
        private static readonly GUIContent s_PreloadLabel = new GUIContent("Preload");
        private static readonly GUIContent s_ModeLabel = new GUIContent("Mode");
        private static readonly GUIContent s_DelayLabel = new GUIContent("Delay");
        private static readonly GUIContent s_DelayStartLabel = new GUIContent("Delay Start");
        private static readonly GUIContent s_EntryIdLabel = new GUIContent("Entry Id");
        private static readonly GUIContent s_DependsOnLabel = new GUIContent("Depends On");
        private static readonly GUIContent s_DependencyModeLabel = new GUIContent("Require");
        private static readonly GUIContent s_AutoDependencyLabel = new GUIContent("Auto Instantiate");
        private static readonly GUIContent s_DependencyWaitLabel = new GUIContent("Wait Timeout");
        private static readonly GUIContent s_DependencyMissingLabel = new GUIContent("Missing Policy");
        private static readonly GUIContent s_WaitForDelayedLabel = new GUIContent("Wait For Delayed Entries");

        private static readonly Color HeaderBg = new Color(0.18f, 0.22f, 0.25f, 1f);
        private static readonly Color CardBg = new Color(0.17f, 0.17f, 0.17f, 0.28f);
        private static readonly Color OkColor = new Color(0.26f, 0.62f, 0.36f, 1f);
        private static readonly Color WarnColor = new Color(0.9f, 0.62f, 0.2f, 1f);
        private static readonly Color ErrorColor = new Color(0.85f, 0.28f, 0.28f, 1f);
        private static readonly Color InfoColor = new Color(0.28f, 0.5f, 0.78f, 1f);
        private static readonly Color ManualColor = new Color(0.55f, 0.45f, 0.8f, 1f);

        private void OnEnable()
        {
            _listProp = serializedObject.FindProperty("entries");
            _waitForDelayedProp = serializedObject.FindProperty("waitForDelayedEntries");
            _entriesList = BuildEntriesList(_listProp);
            _validationDirty = true;
        }

        public override void OnInspectorGUI()
        {
            EnsureStyles();

            serializedObject.Update();
            RefreshValidationIfNeeded();

            EditorGUI.BeginChangeCheck();

            DrawOverview(_validationCache);

            EditorGUILayout.Space(6f);
            DrawBootstrapSettings();

            EditorGUILayout.Space(6f);
            bool batchChanged = DrawBatchTools();

            EditorGUILayout.Space(4f);
            _entriesList.DoLayoutList();

            bool changed = EditorGUI.EndChangeCheck();
            serializedObject.ApplyModifiedProperties();

            if (changed || batchChanged)
            {
                _validationCache = ValidateEntries(_listProp);
                _validationDirty = false;
            }

            DrawValidationReport(_validationCache);
        }

        private void RefreshValidationIfNeeded()
        {
            if (!_validationDirty && _validationCache != null)
                return;

            _validationCache = ValidateEntries(_listProp);
            _validationDirty = false;
        }

        private static void EnsureStyles()
        {
            if (s_StylesInitialized)
                return;

            s_CardStyle = new GUIStyle(EditorStyles.helpBox)
            {
                padding = new RectOffset(8, 8, 7, 7),
                margin = new RectOffset(0, 0, 3, 3)
            };

            s_HeaderStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 13,
                alignment = TextAnchor.MiddleLeft,
                normal = { textColor = EditorGUIUtility.isProSkin ? Color.white : new Color(0.12f, 0.12f, 0.12f) }
            };

            s_SubtitleStyle = new GUIStyle(EditorStyles.miniLabel)
            {
                alignment = TextAnchor.MiddleLeft,
                normal = { textColor = EditorGUIUtility.isProSkin ? new Color(0.76f, 0.8f, 0.84f) : new Color(0.35f, 0.35f, 0.35f) }
            };

            s_SectionStyle = new GUIStyle(EditorStyles.miniBoldLabel)
            {
                normal = { textColor = EditorGUIUtility.isProSkin ? new Color(0.72f, 0.78f, 0.86f) : new Color(0.28f, 0.36f, 0.45f) }
            };

            s_PillStyle = new GUIStyle(EditorStyles.miniBoldLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = Color.white },
                padding = new RectOffset(5, 5, 1, 1)
            };

            s_PillLightStyle = new GUIStyle(s_PillStyle)
            {
                normal = { textColor = EditorGUIUtility.isProSkin ? Color.white : new Color(0.14f, 0.14f, 0.14f) }
            };

            s_MiniWarningStyle = new GUIStyle(EditorStyles.miniLabel)
            {
                wordWrap = true,
                normal = { textColor = WarnColor }
            };

            s_StylesInitialized = true;
        }

        private void DrawOverview(ValidationResult validation)
        {
            var metrics = BuildMetrics(_listProp, validation);
            Rect rect = EditorGUILayout.BeginVertical(s_CardStyle);
            EditorGUI.DrawRect(rect, EditorGUIUtility.isProSkin ? new Color(0.12f, 0.14f, 0.16f, 0.45f) : new Color(0.76f, 0.8f, 0.84f, 0.22f));

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Asset Resolver", s_HeaderStyle);
            GUILayout.FlexibleSpace();
            DrawStatusPill(validation.ErrorCount > 0 ? "ERROR" : validation.WarningCount > 0 ? "WARN" : "READY",
                validation.ErrorCount > 0 ? ErrorColor : validation.WarningCount > 0 ? WarnColor : OkColor,
                64f);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.LabelField("Bootstraps persistent prefabs from the active asset package.", s_SubtitleStyle);
            EditorGUILayout.Space(6f);

            EditorGUILayout.BeginHorizontal();
            DrawMetric("Total", metrics.Total.ToString(), InfoColor);
            DrawMetric("Immediate", metrics.Immediate.ToString(), OkColor);
            DrawMetric("Delayed", metrics.Delayed.ToString(), WarnColor);
            DrawMetric("Manual", metrics.Manual.ToString(), ManualColor);
            DrawMetric("Issues", $"{validation.ErrorCount}/{validation.WarningCount}", validation.ErrorCount > 0 ? ErrorColor : validation.WarningCount > 0 ? WarnColor : OkColor);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.EndVertical();
        }

        private void DrawBootstrapSettings()
        {
            Rect rect = EditorGUILayout.BeginVertical(s_CardStyle);
            EditorGUI.DrawRect(rect, CardBg);

            EditorGUILayout.LabelField("Bootstrap", s_SectionStyle);
            if (_waitForDelayedProp != null)
            {
                EditorGUILayout.PropertyField(_waitForDelayedProp, s_WaitForDelayedLabel);
            }

            EditorGUILayout.HelpBox(
                "Dependencies use Entry Id values separated by comma or semicolon. Manual entries are loaded during InitializeAsync and instantiated by explicit calls unless a wait-all call includes manual entries.",
                MessageType.None);

            EditorGUILayout.EndVertical();
        }

        private ReorderableList BuildEntriesList(SerializedProperty listProp)
        {
            var reorderableList = new ReorderableList(listProp.serializedObject, listProp, true, true, true, true);

            reorderableList.drawHeaderCallback = rect =>
            {
                EditorGUI.LabelField(rect, $"Persistent Prefabs ({listProp.arraySize})", EditorStyles.boldLabel);
            };

            reorderableList.elementHeightCallback = index =>
            {
                var entryProp = listProp.GetArrayElementAtIndex(index);
                var modeProp = entryProp.FindPropertyRelative("InstantiationMode");

                float line = EditorGUIUtility.singleLineHeight;
                float spacing = EditorGUIUtility.standardVerticalSpacing;
                bool showDelay = modeProp != null && modeProp.enumValueIndex == (int)AssetResolverInstantiationMode.Delayed;
                bool hasIssues = _validationCache != null && _validationCache.HasIssue(index);

                int rows = showDelay ? 18 : 16;
                if (hasIssues)
                    rows += 1;

                return HeaderHeight + rows * line + (rows + 6) * spacing + SectionGap;
            };

            reorderableList.drawElementCallback = DrawEntryElement;

            reorderableList.onAddCallback = list =>
            {
                int index = list.serializedProperty.arraySize;
                list.serializedProperty.InsertArrayElementAtIndex(index);

                var entryProp = list.serializedProperty.GetArrayElementAtIndex(index);
                entryProp.FindPropertyRelative("EntryId").stringValue = string.Empty;
                entryProp.FindPropertyRelative("DisplayName").stringValue = string.Empty;

                var prefabProp = entryProp.FindPropertyRelative("Prefab");
                prefabProp.FindPropertyRelative("m_Location").stringValue = string.Empty;
                prefabProp.FindPropertyRelative("m_GUID").stringValue = string.Empty;

                entryProp.FindPropertyRelative("PreloadOnInitialize").boolValue = true;
                entryProp.FindPropertyRelative("InstantiationMode").enumValueIndex = (int)AssetResolverInstantiationMode.Immediate;
                entryProp.FindPropertyRelative("DelaySeconds").floatValue = 0f;
                entryProp.FindPropertyRelative("DelayStartMode").enumValueIndex = (int)AssetDelayStartMode.BeforeDependencies;
                entryProp.FindPropertyRelative("DependsOnIds").stringValue = string.Empty;
                entryProp.FindPropertyRelative("DependencyMode").enumValueIndex = (int)AssetDependencyMode.All;
                entryProp.FindPropertyRelative("AutoInstantiateDependencies").boolValue = true;
                entryProp.FindPropertyRelative("DependencyWaitTimeoutSeconds").floatValue = 0f;
                entryProp.FindPropertyRelative("DependencyMissingPolicy").enumValueIndex = (int)AssetDependencyMissingPolicy.Skip;
                _validationDirty = true;
            };

            reorderableList.onReorderCallback = list =>
            {
                _validationDirty = true;
            };

            return reorderableList;
        }

        private void DrawEntryElement(Rect rect, int index, bool isActive, bool isFocused)
        {
            var entryProp = _listProp.GetArrayElementAtIndex(index);
            var displayNameProp = entryProp.FindPropertyRelative("DisplayName");
            var prefabProp = entryProp.FindPropertyRelative("Prefab");
            var preloadProp = entryProp.FindPropertyRelative("PreloadOnInitialize");
            var modeProp = entryProp.FindPropertyRelative("InstantiationMode");
            var delayProp = entryProp.FindPropertyRelative("DelaySeconds");
            var delayStartProp = entryProp.FindPropertyRelative("DelayStartMode");
            var entryIdProp = entryProp.FindPropertyRelative("EntryId");
            var dependsOnProp = entryProp.FindPropertyRelative("DependsOnIds");
            var dependencyModeProp = entryProp.FindPropertyRelative("DependencyMode");
            var autoDependencyProp = entryProp.FindPropertyRelative("AutoInstantiateDependencies");
            var dependencyWaitProp = entryProp.FindPropertyRelative("DependencyWaitTimeoutSeconds");
            var dependencyMissingProp = entryProp.FindPropertyRelative("DependencyMissingPolicy");

            AutoFillMetadataFromPrefab(_listProp, index, entryProp);

            float line = EditorGUIUtility.singleLineHeight;
            float spacing = EditorGUIUtility.standardVerticalSpacing;
            rect.y += spacing;
            rect.x += 2f;
            rect.width -= 4f;

            var headerRect = new Rect(rect.x, rect.y, rect.width, HeaderHeight);
            DrawEntryHeader(headerRect, index, displayNameProp, entryIdProp, prefabProp, modeProp, dependsOnProp);

            rect.y += HeaderHeight + spacing + 2f;
            rect.height = line;

            DrawSectionLabel(ref rect, "Identity");
            DrawWideProperty(rect, entryIdProp, s_EntryIdLabel);

            rect.y += line + spacing;
            DrawWideProperty(rect, displayNameProp, s_DisplayLabel);

            rect.y += line + spacing;
            rect.height = line * 2f + spacing;
            var guidProp = prefabProp.FindPropertyRelative("m_GUID");
            var locationProp = prefabProp.FindPropertyRelative("m_Location");
            string guidBefore = guidProp.stringValue;
            string locationBefore = locationProp.stringValue;
            string previousAutoLocation = string.IsNullOrEmpty(guidBefore)
                ? string.Empty
                : AssetDatabase.GUIDToAssetPath(guidBefore);

            DrawWideProperty(rect, prefabProp, s_PrefabLabel);
            rect.height = line;

            // Fill the runtime location only when the prefab changed and the value still looks untouched.
            if (guidProp.stringValue != guidBefore && !string.IsNullOrEmpty(guidProp.stringValue))
            {
                bool untouched = string.IsNullOrEmpty(locationBefore) || locationBefore == previousAutoLocation;
                if (untouched)
                {
                    locationProp.stringValue = AssetDatabase.GUIDToAssetPath(guidProp.stringValue);
                }
            }

            rect.y += line * 2f + spacing + SectionGap;
            DrawSectionLabel(ref rect, "Loading");
            DrawWideProperty(rect, preloadProp, s_PreloadLabel);

            rect.y += line + spacing;
            DrawWideProperty(rect, modeProp, s_ModeLabel);

            if (modeProp.enumValueIndex == (int)AssetResolverInstantiationMode.Delayed)
            {
                rect.y += line + spacing;
                DrawWideProperty(rect, delayProp, s_DelayLabel);

                rect.y += line + spacing;
                DrawWideProperty(rect, delayStartProp, s_DelayStartLabel);
            }

            rect.y += line + spacing + SectionGap;
            DrawSectionLabel(ref rect, "Dependencies");
            EditorGUI.PropertyField(rect, dependsOnProp, s_DependsOnLabel);

            rect.y += line + spacing;
            DrawDependencyButtons(rect, _listProp, index, dependsOnProp);

            rect.y += line + spacing;
            DrawWideProperty(rect, dependencyModeProp, s_DependencyModeLabel);

            rect.y += line + spacing;
            DrawWideProperty(rect, autoDependencyProp, s_AutoDependencyLabel);

            rect.y += line + spacing;
            DrawWideProperty(rect, dependencyWaitProp, s_DependencyWaitLabel);

            rect.y += line + spacing;
            DrawWideProperty(rect, dependencyMissingProp, s_DependencyMissingLabel);

            if (_validationCache != null && _validationCache.TryGetEntrySummary(index, out string summary, out MessageType type))
            {
                rect.y += line + spacing;
                DrawInlineIssue(rect, summary, type);
            }
        }

        private void DrawEntryHeader(
            Rect rect,
            int index,
            SerializedProperty displayNameProp,
            SerializedProperty entryIdProp,
            SerializedProperty prefabProp,
            SerializedProperty modeProp,
            SerializedProperty dependsOnProp)
        {
            MessageType issueType = MessageType.None;
            if (_validationCache != null)
            {
                issueType = _validationCache.GetIssueType(index);
            }

            Color bg = issueType == MessageType.Error ? new Color(0.36f, 0.12f, 0.12f, 0.95f)
                : issueType == MessageType.Warning ? new Color(0.36f, 0.26f, 0.08f, 0.95f)
                : HeaderBg;
            EditorGUI.DrawRect(rect, bg);

            float right = rect.xMax - 8f;
            int depCount = ParseDependencyIds(dependsOnProp.stringValue).Count;
            right -= DrawHeaderPill(right, rect.y + 10f, depCount == 0 ? "No deps" : $"Deps {depCount}", depCount == 0 ? new Color(0.45f, 0.48f, 0.5f, 1f) : InfoColor, 62f);

            bool prefabValid = IsPrefabReferenceAssigned(prefabProp);
            right -= DrawHeaderPill(right, rect.y + 10f, prefabValid ? "Prefab" : "No prefab", prefabValid ? OkColor : WarnColor, 70f);

            string modeName = modeProp.enumDisplayNames[modeProp.enumValueIndex];
            Color modeColor = modeProp.enumValueIndex == (int)AssetResolverInstantiationMode.Immediate ? OkColor
                : modeProp.enumValueIndex == (int)AssetResolverInstantiationMode.Delayed ? WarnColor
                : ManualColor;
            right -= DrawHeaderPill(right, rect.y + 10f, modeName, modeColor, 78f);

            float x = rect.x + 10f;
            float titleWidth = Mathf.Max(120f, right - x - 8f);
            var titleRect = new Rect(x, rect.y + 5f, titleWidth, EditorGUIUtility.singleLineHeight);
            string title = string.IsNullOrWhiteSpace(displayNameProp.stringValue)
                ? $"Entry #{index}"
                : $"#{index}  {displayNameProp.stringValue}";
            EditorGUI.LabelField(titleRect, title, s_HeaderStyle);

            string id = entryIdProp.stringValue?.Trim();
            string sub = string.IsNullOrEmpty(id) ? "Entry Id missing" : id;
            var subtitleRect = new Rect(x, rect.y + 22f, titleWidth, EditorGUIUtility.singleLineHeight);
            EditorGUI.LabelField(subtitleRect, sub, s_SubtitleStyle);
        }

        private static float DrawHeaderPill(float right, float y, string text, Color color, float width)
        {
            var rect = new Rect(right - width, y, width, 17f);
            EditorGUI.DrawRect(rect, color);
            GUI.Label(rect, text, s_PillStyle);
            return width + 5f;
        }

        private static void DrawStatusPill(string text, Color color, float width)
        {
            Rect rect = GUILayoutUtility.GetRect(width, 18f, GUILayout.Width(width), GUILayout.Height(18f));
            EditorGUI.DrawRect(rect, color);
            GUI.Label(rect, text, s_PillStyle);
        }

        private static void DrawMetric(string label, string value, Color color)
        {
            Rect rect = GUILayoutUtility.GetRect(68f, 34f, GUILayout.MinWidth(62f), GUILayout.Height(34f));
            EditorGUI.DrawRect(rect, new Color(color.r, color.g, color.b, EditorGUIUtility.isProSkin ? 0.34f : 0.2f));
            GUI.Label(new Rect(rect.x, rect.y + 3f, rect.width, 15f), value, s_PillLightStyle);
            GUI.Label(new Rect(rect.x, rect.y + 17f, rect.width, 14f), label, s_SubtitleStyle);
        }

        private static void DrawSectionLabel(ref Rect rect, string label)
        {
            EditorGUI.LabelField(rect, label, s_SectionStyle);
            rect.y += EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;
        }

        private static void DrawWideProperty(Rect rect, SerializedProperty property, GUIContent label)
        {
            float oldLabelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = Mathf.Min(128f, rect.width * 0.36f);
            EditorGUI.PropertyField(rect, property, label);
            EditorGUIUtility.labelWidth = oldLabelWidth;
        }

        private static void DrawDependencyButtons(Rect rect, SerializedProperty listProp, int index, SerializedProperty dependsOnProp)
        {
            float clearWidth = 58f;
            float normalizeWidth = 84f;
            float gap = 6f;
            float pickWidth = rect.width - clearWidth - normalizeWidth - gap * 2f;
            var pickRect = new Rect(rect.x, rect.y, pickWidth, rect.height);
            var normalizeRect = new Rect(pickRect.xMax + gap, rect.y, normalizeWidth, rect.height);
            var clearRect = new Rect(normalizeRect.xMax + gap, rect.y, clearWidth, rect.height);

            if (GUI.Button(pickRect, BuildDependencyButtonText(dependsOnProp.stringValue)))
            {
                ShowDependencyPicker(listProp, index, dependsOnProp);
            }

            if (GUI.Button(normalizeRect, "Normalize"))
            {
                var ids = ParseDependencyIds(dependsOnProp.stringValue);
                dependsOnProp.stringValue = string.Join(", ", ids);
            }

            if (GUI.Button(clearRect, "Clear"))
            {
                dependsOnProp.stringValue = string.Empty;
            }
        }

        private static string BuildDependencyButtonText(string raw)
        {
            var ids = ParseDependencyIds(raw);
            if (ids.Count == 0)
                return "Add Existing Dependency";

            string joined = string.Join(", ", ids);
            if (joined.Length > 44)
            {
                joined = joined.Substring(0, 41) + "...";
            }

            return $"Edit Dependencies ({ids.Count}): {joined}";
        }

        private static void DrawInlineIssue(Rect rect, string summary, MessageType type)
        {
            Color color = type == MessageType.Error ? ErrorColor : WarnColor;
            EditorGUI.DrawRect(new Rect(rect.x, rect.y + 2f, 4f, rect.height - 4f), color);
            var textRect = new Rect(rect.x + 8f, rect.y, rect.width - 8f, rect.height);
            EditorGUI.LabelField(textRect, summary, type == MessageType.Error ? EditorStyles.miniBoldLabel : s_MiniWarningStyle);
        }

        private static void ShowDependencyPicker(SerializedProperty listProp, int index, SerializedProperty dependsOnProp)
        {
            var selected = new HashSet<string>(ParseDependencyIds(dependsOnProp.stringValue), System.StringComparer.OrdinalIgnoreCase);
            var menu = new GenericMenu();

            bool hasOption = false;
            for (int i = 0; i < listProp.arraySize; i++)
            {
                if (i == index)
                    continue;

                var entry = listProp.GetArrayElementAtIndex(i);
                string id = entry.FindPropertyRelative("EntryId").stringValue?.Trim();
                if (string.IsNullOrEmpty(id))
                    continue;

                string displayName = entry.FindPropertyRelative("DisplayName").stringValue;
                string itemLabel = string.IsNullOrEmpty(displayName)
                    ? id
                    : $"{id} ({displayName})";

                hasOption = true;
                bool isSelected = selected.Contains(id);
                string propertyPath = dependsOnProp.propertyPath;
                var serializedObject = listProp.serializedObject;
                menu.AddItem(new GUIContent(itemLabel), isSelected, () =>
                {
                    ToggleDependencySelection(serializedObject, propertyPath, id);
                });
            }

            if (hasOption)
            {
                menu.AddSeparator(string.Empty);
                string clearPath = dependsOnProp.propertyPath;
                var so = listProp.serializedObject;
                menu.AddItem(new GUIContent("Clear All"), false, () =>
                {
                    so.Update();
                    var prop = so.FindProperty(clearPath);
                    if (prop != null)
                    {
                        prop.stringValue = string.Empty;
                        so.ApplyModifiedProperties();
                    }
                });
            }
            else
            {
                menu.AddDisabledItem(new GUIContent("No other EntryId available"));
            }

            menu.ShowAsContext();
        }

        private static void ToggleDependencySelection(SerializedObject serializedObject, string propertyPath, string dependencyId)
        {
            serializedObject.Update();

            var dependsProp = serializedObject.FindProperty(propertyPath);
            if (dependsProp == null)
            {
                return;
            }

            var ids = ParseDependencyIds(dependsProp.stringValue);
            int existingIndex = ids.FindIndex(x => string.Equals(x, dependencyId, System.StringComparison.OrdinalIgnoreCase));
            if (existingIndex >= 0)
            {
                ids.RemoveAt(existingIndex);
            }
            else
            {
                ids.Add(dependencyId);
            }

            dependsProp.stringValue = string.Join(", ", ids);
            serializedObject.ApplyModifiedProperties();
        }

        private bool DrawBatchTools()
        {
            bool changed = false;
            Rect rect = EditorGUILayout.BeginVertical(s_CardStyle);
            EditorGUI.DrawRect(rect, CardBg);

            EditorGUILayout.LabelField("Tools", s_SectionStyle);
            EditorGUILayout.BeginHorizontal();

            if (GUILayout.Button("Auto Fill Missing Entry Id"))
            {
                AutoFillEntryIds(_listProp, overwrite: false);
                changed = true;
            }

            if (GUILayout.Button("Auto Fill Names", GUILayout.Width(112f)))
            {
                AutoFillEntryNames(_listProp, overwrite: false);
                changed = true;
            }

            if (GUILayout.Button("Normalize Depends On Ids"))
            {
                NormalizeDependencyIds(_listProp);
                changed = true;
            }

            if (GUILayout.Button("Validate Now", GUILayout.Width(96f)))
            {
                _validationCache = ValidateEntries(_listProp);
                _validationDirty = false;
            }

            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndVertical();
            return changed;
        }

        private static void DrawValidationReport(ValidationResult validation)
        {
            if (validation == null)
                return;

            if (validation.ErrorCount == 0 && validation.WarningCount == 0)
            {
                EditorGUILayout.HelpBox("Dependency validation passed.", MessageType.Info);
                return;
            }

            var builder = new StringBuilder();
            builder.Append($"Validation: {validation.ErrorCount} error(s), {validation.WarningCount} warning(s)");

            int showCount = Mathf.Min(8, validation.Messages.Count);
            for (int i = 0; i < showCount; i++)
            {
                builder.Append('\n');
                builder.Append("- ");
                builder.Append(validation.Messages[i]);
            }

            if (validation.Messages.Count > showCount)
            {
                builder.Append('\n');
                builder.Append($"- ... and {validation.Messages.Count - showCount} more");
            }

            var messageType = validation.ErrorCount > 0 ? MessageType.Error : MessageType.Warning;
            EditorGUILayout.HelpBox(builder.ToString(), messageType);
        }

        private static EntryMetrics BuildMetrics(SerializedProperty listProp, ValidationResult validation)
        {
            var metrics = new EntryMetrics();
            metrics.Total = listProp.arraySize;

            for (int i = 0; i < listProp.arraySize; i++)
            {
                var entry = listProp.GetArrayElementAtIndex(i);
                var mode = entry.FindPropertyRelative("InstantiationMode");
                switch ((AssetResolverInstantiationMode)mode.enumValueIndex)
                {
                    case AssetResolverInstantiationMode.Delayed:
                        metrics.Delayed++;
                        break;
                    case AssetResolverInstantiationMode.Manual:
                        metrics.Manual++;
                        break;
                    default:
                        metrics.Immediate++;
                        break;
                }
            }

            metrics.Errors = validation?.ErrorCount ?? 0;
            metrics.Warnings = validation?.WarningCount ?? 0;
            return metrics;
        }

        private static void AutoFillEntryIds(SerializedProperty listProp, bool overwrite)
        {
            var used = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < listProp.arraySize; i++)
            {
                var entry = listProp.GetArrayElementAtIndex(i);
                var idProp = entry.FindPropertyRelative("EntryId");
                string current = idProp.stringValue?.Trim();

                if (!overwrite && !string.IsNullOrEmpty(current))
                {
                    used.Add(current);
                    continue;
                }

                string baseId = BuildEntryIdBase(entry, i);
                string candidate = MakeUniqueId(baseId, used);
                idProp.stringValue = candidate;
                used.Add(candidate);
            }
        }

        private static void AutoFillEntryNames(SerializedProperty listProp, bool overwrite)
        {
            var used = CollectUsedEntryIds(listProp, -1);

            for (int i = 0; i < listProp.arraySize; i++)
            {
                var entry = listProp.GetArrayElementAtIndex(i);
                var displayNameProp = entry.FindPropertyRelative("DisplayName");
                var entryIdProp = entry.FindPropertyRelative("EntryId");
                var prefabProp = entry.FindPropertyRelative("Prefab");

                string suggestedName = BuildDisplayNameBase(prefabProp);
                if (string.IsNullOrEmpty(suggestedName))
                    suggestedName = $"Entry {i + 1}";

                if (overwrite || string.IsNullOrWhiteSpace(displayNameProp.stringValue))
                {
                    displayNameProp.stringValue = suggestedName;
                }

                if (overwrite || string.IsNullOrWhiteSpace(entryIdProp.stringValue))
                {
                    used.Remove(entryIdProp.stringValue?.Trim());
                    string candidate = MakeUniqueId(SanitizeId(displayNameProp.stringValue), used);
                    entryIdProp.stringValue = candidate;
                    used.Add(candidate);
                }
            }
        }

        private static void AutoFillMetadataFromPrefab(SerializedProperty listProp, int index, SerializedProperty entry)
        {
            var displayNameProp = entry.FindPropertyRelative("DisplayName");
            var entryIdProp = entry.FindPropertyRelative("EntryId");
            var prefabProp = entry.FindPropertyRelative("Prefab");

            string suggestedName = BuildDisplayNameBase(prefabProp);
            if (string.IsNullOrEmpty(suggestedName))
                return;

            if (string.IsNullOrWhiteSpace(displayNameProp.stringValue))
            {
                displayNameProp.stringValue = suggestedName;
            }

            if (string.IsNullOrWhiteSpace(entryIdProp.stringValue))
            {
                var used = CollectUsedEntryIds(listProp, index);
                string candidate = MakeUniqueId(SanitizeId(displayNameProp.stringValue), used);
                entryIdProp.stringValue = candidate;
            }
        }

        private static string BuildEntryIdBase(SerializedProperty entry, int index)
        {
            var displayNameProp = entry.FindPropertyRelative("DisplayName");
            var prefabProp = entry.FindPropertyRelative("Prefab");

            string baseId = SanitizeId(displayNameProp.stringValue);
            if (!string.IsNullOrEmpty(baseId))
                return baseId;

            baseId = SanitizeId(BuildDisplayNameBase(prefabProp));
            if (!string.IsNullOrEmpty(baseId))
                return baseId;

            return $"entry_{index + 1}";
        }

        private static HashSet<string> CollectUsedEntryIds(SerializedProperty listProp, int skipIndex)
        {
            var used = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < listProp.arraySize; i++)
            {
                if (i == skipIndex)
                    continue;

                var entry = listProp.GetArrayElementAtIndex(i);
                string id = entry.FindPropertyRelative("EntryId").stringValue?.Trim();
                if (!string.IsNullOrEmpty(id))
                {
                    used.Add(id);
                }
            }

            return used;
        }

        private static string BuildDisplayNameBase(SerializedProperty prefabProp)
        {
            string assetPath = GetPrefabAssetPath(prefabProp);
            if (string.IsNullOrEmpty(assetPath))
                return string.Empty;

            string prefabName = System.IO.Path.GetFileNameWithoutExtension(assetPath);
            string componentName = GetPrimaryPrefabComponentName(assetPath);

            if (IsGenericPrefabName(prefabName) && !string.IsNullOrEmpty(componentName))
                return componentName;

            return string.IsNullOrEmpty(prefabName) ? componentName : prefabName;
        }

        private static string GetPrefabAssetPath(SerializedProperty prefabProp)
        {
            if (prefabProp == null)
                return string.Empty;

            var guidProp = prefabProp.FindPropertyRelative("m_GUID");
            string guid = guidProp?.stringValue;
            if (!string.IsNullOrEmpty(guid))
            {
                string assetPath = AssetDatabase.GUIDToAssetPath(guid);
                if (!string.IsNullOrEmpty(assetPath))
                    return assetPath;
            }

            var locationProp = prefabProp.FindPropertyRelative("m_Location");
            return locationProp?.stringValue ?? string.Empty;
        }

        private static string GetPrimaryPrefabComponentName(string assetPath)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            if (prefab == null)
                return string.Empty;

            Component fallback = null;
            var components = prefab.GetComponents<Component>();
            for (int i = 0; i < components.Length; i++)
            {
                var component = components[i];
                if (component == null || component is Transform)
                    continue;

                fallback ??= component;
                if (component is MonoBehaviour)
                    return component.GetType().Name;
            }

            return fallback != null ? fallback.GetType().Name : string.Empty;
        }

        private static bool IsGenericPrefabName(string prefabName)
        {
            if (string.IsNullOrWhiteSpace(prefabName))
                return true;

            return string.Equals(prefabName, "GameObject", System.StringComparison.OrdinalIgnoreCase)
                   || string.Equals(prefabName, "Prefab", System.StringComparison.OrdinalIgnoreCase)
                   || prefabName.StartsWith("New ", System.StringComparison.OrdinalIgnoreCase);
        }

        private static string MakeUniqueId(string baseId, HashSet<string> used)
        {
            string seed = string.IsNullOrEmpty(baseId) ? "entry" : baseId;
            if (!used.Contains(seed))
                return seed;

            int suffix = 2;
            string candidate;
            do
            {
                candidate = $"{seed}_{suffix}";
                suffix++;
            }
            while (used.Contains(candidate));

            return candidate;
        }

        private static string SanitizeId(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return string.Empty;

            raw = raw.Trim().ToLowerInvariant();
            var builder = new StringBuilder(raw.Length);
            bool lastUnderscore = false;

            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (char.IsLetterOrDigit(c) || c == '-')
                {
                    builder.Append(c);
                    lastUnderscore = false;
                    continue;
                }

                if (char.IsWhiteSpace(c) || c == '_' || c == '.' || c == '/')
                {
                    if (!lastUnderscore)
                    {
                        builder.Append('_');
                        lastUnderscore = true;
                    }
                }
            }

            return builder.ToString().Trim('_');
        }

        private static void NormalizeDependencyIds(SerializedProperty listProp)
        {
            for (int i = 0; i < listProp.arraySize; i++)
            {
                var entry = listProp.GetArrayElementAtIndex(i);
                var dependsProp = entry.FindPropertyRelative("DependsOnIds");
                var ids = ParseDependencyIds(dependsProp.stringValue);
                dependsProp.stringValue = string.Join(", ", ids);
            }
        }

        private static ValidationResult ValidateEntries(SerializedProperty listProp)
        {
            var result = new ValidationResult();
            var idToIndex = new Dictionary<string, int>(System.StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < listProp.arraySize; i++)
            {
                var entry = listProp.GetArrayElementAtIndex(i);
                string id = entry.FindPropertyRelative("EntryId").stringValue?.Trim();
                var prefabProp = entry.FindPropertyRelative("Prefab");

                if (!IsPrefabReferenceAssigned(prefabProp))
                {
                    result.AddWarning(i, $"Entry #{i} has no prefab reference.");
                }

                if (string.IsNullOrEmpty(id))
                {
                    result.AddWarning(i, $"Entry #{i} is missing Entry Id.");
                    continue;
                }

                if (idToIndex.TryGetValue(id, out int firstIndex))
                {
                    result.AddError(firstIndex, $"Duplicate Entry Id '{id}' also appears on entry #{i}.");
                    result.AddError(i, $"Duplicate Entry Id '{id}' already appears on entry #{firstIndex}.");
                    continue;
                }

                idToIndex.Add(id, i);
            }

            var graph = new Dictionary<int, List<int>>();

            for (int i = 0; i < listProp.arraySize; i++)
            {
                var entry = listProp.GetArrayElementAtIndex(i);
                string id = entry.FindPropertyRelative("EntryId").stringValue?.Trim();
                var dependsProp = entry.FindPropertyRelative("DependsOnIds");

                var depIds = ParseDependencyIds(dependsProp.stringValue);
                if (!graph.ContainsKey(i))
                    graph[i] = new List<int>();

                if (depIds.Count == 0)
                    continue;

                for (int d = 0; d < depIds.Count; d++)
                {
                    string depId = depIds[d];
                    if (!string.IsNullOrEmpty(id) && string.Equals(depId, id, System.StringComparison.OrdinalIgnoreCase))
                    {
                        result.AddError(i, $"Entry '{id}' depends on itself.");
                        continue;
                    }

                    if (!idToIndex.TryGetValue(depId, out var depIndex))
                    {
                        result.AddWarning(i, $"Entry #{i} references missing dependency '{depId}'.");
                        continue;
                    }

                    graph[i].Add(depIndex);
                }
            }

            DetectCycles(graph, idToIndex, result);
            return result;
        }

        private static void DetectCycles(Dictionary<int, List<int>> graph, Dictionary<string, int> idToIndex, ValidationResult result)
        {
            var state = new Dictionary<int, int>();
            var stack = new List<int>();
            var indexToId = new Dictionary<int, string>();

            foreach (var pair in idToIndex)
            {
                if (!indexToId.ContainsKey(pair.Value))
                {
                    indexToId.Add(pair.Value, pair.Key);
                }
            }

            foreach (var node in graph.Keys)
            {
                if (state.TryGetValue(node, out var mark) && mark != 0)
                    continue;

                DfsCycle(node, graph, indexToId, state, stack, result);
            }
        }

        private static void DfsCycle(
            int node,
            Dictionary<int, List<int>> graph,
            Dictionary<int, string> indexToId,
            Dictionary<int, int> state,
            List<int> stack,
            ValidationResult result)
        {
            state[node] = 1;
            stack.Add(node);

            if (graph.TryGetValue(node, out var nextList))
            {
                for (int i = 0; i < nextList.Count; i++)
                {
                    int next = nextList[i];
                    state.TryGetValue(next, out var nextState);

                    if (nextState == 0)
                    {
                        DfsCycle(next, graph, indexToId, state, stack, result);
                        continue;
                    }

                    if (nextState == 1)
                    {
                        int start = stack.IndexOf(next);
                        if (start >= 0)
                        {
                            var cycleBuilder = new StringBuilder("Circular dependency: ");
                            for (int s = start; s < stack.Count; s++)
                            {
                                cycleBuilder.Append(GetNodeLabel(stack[s], indexToId));
                                cycleBuilder.Append(" -> ");
                            }
                            cycleBuilder.Append(GetNodeLabel(next, indexToId));

                            string message = cycleBuilder.ToString();
                            for (int s = start; s < stack.Count; s++)
                            {
                                result.AddError(stack[s], message);
                            }
                        }
                    }
                }
            }

            stack.RemoveAt(stack.Count - 1);
            state[node] = 2;
        }

        private static string GetNodeLabel(int index, Dictionary<int, string> indexToId)
        {
            if (indexToId.TryGetValue(index, out var id) && !string.IsNullOrEmpty(id))
            {
                return id;
            }

            return $"#{index}";
        }

        private static List<string> ParseDependencyIds(string raw)
        {
            var ids = new List<string>();
            if (string.IsNullOrWhiteSpace(raw))
                return ids;

            var unique = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
            var chunks = raw.Split(new[] { ',', ';' }, System.StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < chunks.Length; i++)
            {
                string id = chunks[i].Trim();
                if (string.IsNullOrEmpty(id))
                    continue;

                if (unique.Add(id))
                    ids.Add(id);
            }

            return ids;
        }

        private static bool IsPrefabReferenceAssigned(SerializedProperty prefabProp)
        {
            return !string.IsNullOrEmpty(GetPrefabAssetPath(prefabProp));
        }

        private struct EntryMetrics
        {
            public int Total;
            public int Immediate;
            public int Delayed;
            public int Manual;
            public int Errors;
            public int Warnings;
        }

        private sealed class EntryIssue
        {
            public int ErrorCount;
            public int WarningCount;
            public readonly List<string> Messages = new List<string>();
        }

        private sealed class ValidationResult
        {
            private readonly Dictionary<int, EntryIssue> _entryIssues = new Dictionary<int, EntryIssue>();

            public int ErrorCount { get; private set; }
            public int WarningCount { get; private set; }
            public List<string> Messages { get; } = new List<string>();

            public void AddError(int index, string message)
            {
                ErrorCount++;
                Messages.Add("[Error] " + message);
                AddEntryIssue(index, message, true);
            }

            public void AddWarning(int index, string message)
            {
                WarningCount++;
                Messages.Add("[Warn] " + message);
                AddEntryIssue(index, message, false);
            }

            public bool HasIssue(int index)
            {
                return _entryIssues.ContainsKey(index);
            }

            public MessageType GetIssueType(int index)
            {
                if (!_entryIssues.TryGetValue(index, out var issue))
                    return MessageType.None;

                return issue.ErrorCount > 0 ? MessageType.Error : MessageType.Warning;
            }

            public bool TryGetEntrySummary(int index, out string summary, out MessageType type)
            {
                summary = null;
                type = MessageType.None;

                if (!_entryIssues.TryGetValue(index, out var issue))
                    return false;

                type = issue.ErrorCount > 0 ? MessageType.Error : MessageType.Warning;
                string prefix = issue.ErrorCount > 0
                    ? $"{issue.ErrorCount} error(s)"
                    : $"{issue.WarningCount} warning(s)";
                summary = $"{prefix}: {issue.Messages[0]}";
                return true;
            }

            private void AddEntryIssue(int index, string message, bool isError)
            {
                if (!_entryIssues.TryGetValue(index, out var issue))
                {
                    issue = new EntryIssue();
                    _entryIssues.Add(index, issue);
                }

                if (isError)
                    issue.ErrorCount++;
                else
                    issue.WarningCount++;

                issue.Messages.Add(message);
            }
        }
    }
}
