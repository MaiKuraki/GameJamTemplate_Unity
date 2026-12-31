using System;
using System.Collections.Generic;
using CycloneGames.AssetManagement.Editor;
using CycloneGames.UIFramework.Editor;
using GameJam.AOT;
using GameJam.Bridge;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEngine;
using Handles = UnityEditor.Handles;

namespace GameJam.EditorTools
{
    [CustomEditor(typeof(GameBootstrapConfig))]
    public sealed class GameBootstrapConfigEditor : Editor
    {
        private const string DefaultHotUpdateAssemblyName = "GameJam.HotUpdate";
        private const string DefaultHotUpdateEntryTypeName = "GameJam.HotUpdate.Entry.GameJamApplicationEntry";
        private const string DefaultUIWindowFolder = "Assets/GameJam/LiveContent/Prefabs/UI/Window";

        // Editor-only foldout state. Kept off SerializedProperty so toggling cards never dirties the asset.
        private bool _showSceneFlow = true;
        private bool _showTransition;
        private bool _showFoundation;
        private bool _showUIWindowOverrides;
        private bool _showHotUpdateAndMemory;
        private bool _showSceneRoutesList;
        private bool _defaultCardExpanded;
        private bool _defaultSubDetailExpanded;

        private readonly Dictionary<string, bool> _cardFoldouts = new Dictionary<string, bool>(StringComparer.Ordinal);
        private SceneAsset _quickAddScene;
        private readonly Dictionary<string, bool> _subFoldouts = new Dictionary<string, bool>(StringComparer.Ordinal);

        private static GUIStyle s_sectionTitleStyle;
        private static GUIStyle s_statusValueRightStyle;
        private static GUIStyle s_statusValueLeftStyle;
        private static GUIStyle s_flowNodeTitleStyle;
        private static GUIStyle s_flowNodeSubStyle;
        private static readonly Vector3[] ArrowPoints = new Vector3[3];

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            GameBootstrapConfigAnalysis analysis = GameBootstrapConfigValidator.Analyze(serializedObject);

            using (new LabelWidthScope(ResolveLabelWidth()))
            {
                DrawHeaderAndToolbar(analysis);
                DrawSceneFlowSection(analysis);
                DrawTransitionSection(analysis);
                DrawFoundationSection(analysis);
                DrawUIWindowOverridesSection(analysis);
                DrawHotUpdateAndMemorySection(analysis);
            }

            serializedObject.ApplyModifiedProperties();
        }

        private void DrawHeaderAndToolbar(GameBootstrapConfigAnalysis analysis)
        {
            string badge;
            Color badgeColor;
            if (analysis.ErrorCount > 0)
            {
                badge = $"{analysis.ErrorCount} ERROR{(analysis.ErrorCount == 1 ? string.Empty : "S")}";
                badgeColor = InspectorUiUtility.ErrorColor;
            }
            else if (analysis.WarningCount > 0)
            {
                badge = $"{analysis.WarningCount} WARN{(analysis.WarningCount == 1 ? string.Empty : "S")}";
                badgeColor = InspectorUiUtility.WarningColor;
            }
            else
            {
                badge = "VALID";
                badgeColor = InspectorUiUtility.SuccessColor;
            }

            SerializedProperty foundationProp = serializedObject.FindProperty("foundationEntries");
            int foundationCount = foundationProp != null ? foundationProp.arraySize : 0;
            int enabledStages = CountEnabledLaunchStages(analysis);
            string subtitle = $"{analysis.LaunchStages.Count} Launch Stages ({enabledStages} enabled)  •  {analysis.Routes.Count} Routes  •  {foundationCount} Foundations";

            InspectorUiUtility.DrawInspectorTitle(
                "Game Bootstrap Config",
                subtitle,
                InspectorUiUtility.SetupColor,
                badge,
                badgeColor);

            EditorGUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(new GUIContent("Expand All", "Expand all modules and item cards."), EditorStyles.miniButton, GUILayout.Width(82f), GUILayout.Height(20f)))
            {
                SetAllFoldouts(true);
            }

            if (GUILayout.Button(new GUIContent("Collapse All", "Collapse all modules and item cards."), EditorStyles.miniButton, GUILayout.Width(86f), GUILayout.Height(20f)))
            {
                SetAllFoldouts(false);
            }
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.Space(2f);
        }

        private void DrawSceneFlowSection(GameBootstrapConfigAnalysis analysis)
        {
            _showSceneFlow = DrawModuleHeader(
                "Scene Flow",
                _showSceneFlow,
                InspectorUiUtility.SetupColor,
                $"{CountEnabledLaunchStages(analysis)} STAGES",
                analysis,
                BootstrapSection.SceneFlow,
                "Ordered launch pipeline, core navigation roles, and the scene route catalog.");

            if (!_showSceneFlow) return;
            using (PanelScope.Begin())
            {
                DrawIssues(analysis.Issues, BootstrapSection.SceneFlow, BootstrapItemGroup.None, -1);

                DrawSubsectionLabel("Launch Pipeline", addTopSpacing: false);
                DrawLaunchFlowPreview(analysis);

                SerializedProperty stagesProp = serializedObject.FindProperty("launchStages");
                DrawLaunchStagesList(analysis, stagesProp);

                DrawSubsectionLabel("Core Navigation Roles");
                DrawSceneIdField(serializedObject.FindProperty("titleSceneID"), "Title Scene ID",
                    "Used by ReturnToTitleAsync and automatic recovery when a scene switch fails after unloading the previous scene. Not part of launch stage ordering.",
                    analysis.EnabledMainRouteIDs, includeNoneOption: false);
                DrawSceneIdField(serializedObject.FindProperty("gameplaySceneID"), "Gameplay Scene ID",
                    "Target of StartGameAsync and key for GameplaySceneLifecycle registration.",
                    analysis.EnabledMainRouteIDs, includeNoneOption: false);
                InspectorUiUtility.DrawMutedText("Core role IDs are runtime navigation targets (flow buttons and failure recovery), not launch steps.");

                DrawSubsectionLabel("Splash Presentation");
                DrawField(serializedObject.FindProperty("splashDurationSeconds"),
                    new GUIContent("Duration (Seconds)", "Minimum Splash presentation duration in seconds."));
                DrawField(serializedObject.FindProperty("splashSkippable"),
                    new GUIContent("Skippable", "Whether UI_Confirm input can skip Splash early."));
                if (!HasEnabledSplashStage(analysis))
                    InspectorUiUtility.DrawMutedText("No enabled Splash stage in Launch Stages, so Splash timing is not used during startup.");

                DrawSceneRoutesList(analysis);
            }
        }

        private void DrawLaunchFlowPreview(GameBootstrapConfigAnalysis analysis)
        {
            EnsureFlowStyles();

            var titles = new List<string>();
            var subtitles = new List<string>();
            var accents = new List<Color>();
            var dimmed = new List<bool>();

            titles.Add("Start");
            subtitles.Add("Scene_Launch");
            accents.Add(InspectorUiUtility.NeutralColor);
            dimmed.Add(false);

            string lastEnabledScene = string.Empty;
            for (int i = 0; i < analysis.LaunchStages.Count; i++)
            {
                LaunchStageSnapshot stage = analysis.LaunchStages[i];
                string sceneText = string.IsNullOrWhiteSpace(stage.SceneID) ? "(empty)" : stage.SceneID;
                bool splash = stage.Kind == GameLaunchStageKind.Splash;
                string title = splash ? "Splash" : "Switch";
                if (!stage.IsEnabled) title += " (off)";

                titles.Add(title);
                subtitles.Add(sceneText);
                accents.Add(splash ? InspectorUiUtility.SetupColor : InspectorUiUtility.AssetColor);
                dimmed.Add(!stage.IsEnabled);

                if (stage.IsEnabled && !string.IsNullOrWhiteSpace(stage.SceneID))
                    lastEnabledScene = stage.SceneID;
            }

            titles.Add("Ready");
            subtitles.Add(string.IsNullOrWhiteSpace(lastEnabledScene) ? "(no stage)" : "Ends on " + lastEnabledScene);
            accents.Add(InspectorUiUtility.SuccessColor);
            dimmed.Add(false);

            // Pass 1: conservative width estimate to reserve enough GUILayout height (reserved >= needed).
            float estimatedInnerWidth = Mathf.Max(160f, EditorGUIUtility.currentViewWidth - 56f);
            LayoutFlowChips(titles.Count, estimatedInnerWidth, out _, out float reservedHeight, out _);

            Rect outer = EditorGUILayout.GetControlRect(false, reservedHeight);

            // Pass 2: exact placement against real container width returned by GUILayout.
            LayoutFlowChips(titles.Count, outer.width, out List<Rect> localRects, out float contentHeight, out bool isVertical);

            bool pro = EditorGUIUtility.isProSkin;
            Color arrowColor = pro ? new Color(0.72f, 0.76f, 0.82f, 1f) : new Color(0.32f, 0.35f, 0.4f, 1f);
            Rect box = new Rect(outer.x, outer.y, outer.width, contentHeight);
            EditorGUI.DrawRect(box, pro ? new Color(0.12f, 0.13f, 0.15f, 0.95f) : new Color(0.78f, 0.8f, 0.83f, 1f));


            for (int i = 0; i < localRects.Count; i++)
            {
                Rect chip = ToWorldRect(localRects[i], outer);
                Color accent = accents[i];
                bool isDimmed = dimmed[i];
                Color chipBg = pro
                    ? Color.Lerp(new Color(0.2f, 0.21f, 0.24f, 1f), accent, isDimmed ? 0.05f : 0.24f)
                    : Color.Lerp(Color.white, accent, isDimmed ? 0.06f : 0.22f);
                EditorGUI.DrawRect(chip, chipBg);
                EditorGUI.DrawRect(new Rect(chip.x, chip.y, 3f, chip.height), isDimmed ? InspectorUiUtility.NeutralColor : accent);

                s_flowNodeTitleStyle.normal.textColor = isDimmed ? new Color(0.7f, 0.72f, 0.76f) : (pro ? Color.white : Color.black);
                EditorGUI.LabelField(new Rect(chip.x + 8f, chip.y + 2f, chip.width - 11f, 17f), titles[i], s_flowNodeTitleStyle);
                EditorGUI.LabelField(new Rect(chip.x + 8f, chip.y + 19f, chip.width - 11f, 16f), subtitles[i], s_flowNodeSubStyle);
            }

            for (int i = 1; i < localRects.Count; i++)
            {
                Rect prev = ToWorldRect(localRects[i - 1], outer);
                Rect next = ToWorldRect(localRects[i], outer);

                if (isVertical)
                {
                    float cx = prev.center.x - 5f;
                    DrawDownArrow(new Rect(cx, prev.yMax + 2f, 10f, Mathf.Max(8f, next.yMin - prev.yMax - 4f)), arrowColor);
                }
                else if (Mathf.Abs(next.y - prev.y) < 1f)
                {
                    float arrowLeft = prev.xMax + 3f;
                    float arrowWidth = Mathf.Max(8f, next.xMin - prev.xMax - 6f);
                    DrawRightArrow(new Rect(arrowLeft, prev.center.y - 5f, arrowWidth, 10f), arrowColor);
                }
                else
                {
                    // Wrapped onto a new row: trailing arrow out of previous row, leading arrow into next row.
                    DrawRightArrow(new Rect(prev.xMax + 3f, prev.center.y - 5f, 13f, 10f), arrowColor);
                    float leadingLeft = outer.x + 9f;
                    DrawRightArrow(new Rect(leadingLeft, next.center.y - 5f, Mathf.Max(8f, next.xMin - leadingLeft - 2f), 10f), arrowColor);
                }
            }

            EditorGUILayout.Space(2f);
        }

        private const float FlowChipWidth = 116f;
        private const float FlowChipHeight = 38f;
        private const float FlowArrowSlot = 22f;

        private static void LayoutFlowChips(int count, float availableWidth, out List<Rect> localRects, out float contentHeight, out bool isVertical)
        {
            const float pad = 8f;
            const float rowGap = 18f;
            const float verticalGap = 16f;
            const float trailingReserve = 18f;

            localRects = new List<Rect>(count);
            float minTwoPerRowWidth = FlowChipWidth * 2f + FlowArrowSlot + pad * 2f + trailingReserve;
            isVertical = availableWidth < minTwoPerRowWidth;

            if (isVertical)
            {
                float curY = pad;
                for (int i = 0; i < count; i++)
                {
                    localRects.Add(new Rect(pad, curY, FlowChipWidth, FlowChipHeight));
                    curY += FlowChipHeight + verticalGap;
                }
                contentHeight = curY - verticalGap + pad;
                return;
            }

            float innerRight = Mathf.Max(pad + FlowChipWidth, availableWidth - pad);
            float x = pad;
            float y = pad;
            for (int i = 0; i < count; i++)
            {
                if (i > 0)
                {
                    if (x + FlowArrowSlot + FlowChipWidth > innerRight - trailingReserve)
                    {
                        y += FlowChipHeight + rowGap;
                        x = pad + FlowArrowSlot; // Space reserved at left for leading continuation arrow.
                    }
                    else
                    {
                        x += FlowArrowSlot;
                    }
                }

                localRects.Add(new Rect(x, y, FlowChipWidth, FlowChipHeight));
                x += FlowChipWidth;
            }

            contentHeight = y + FlowChipHeight + pad;
        }

        private static Rect ToWorldRect(Rect local, Rect container)
        {
            return new Rect(container.x + local.x, container.y + local.y, local.width, local.height);
        }

        private static void DrawRightArrow(Rect rect, Color color)
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            float halfH = rect.height * 0.5f;
            ArrowPoints[0] = new Vector3(rect.x, rect.center.y - halfH);
            ArrowPoints[1] = new Vector3(rect.xMax, rect.center.y);
            ArrowPoints[2] = new Vector3(rect.x, rect.center.y + halfH);

            DrawPolygonWithHandles(color);
        }

        private static void DrawDownArrow(Rect rect, Color color)
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            float halfW = rect.width * 0.5f;
            ArrowPoints[0] = new Vector3(rect.center.x - halfW, rect.y);
            ArrowPoints[1] = new Vector3(rect.center.x + halfW, rect.y);
            ArrowPoints[2] = new Vector3(rect.center.x, rect.yMax);

            DrawPolygonWithHandles(color);
        }

        private static void DrawPolygonWithHandles(Color color)
        {
            Handles.BeginGUI();
            Color previous = Handles.color;
            Handles.color = color;
            Handles.DrawAAConvexPolygon(ArrowPoints);
            Handles.color = previous;
            Handles.EndGUI();
        }

        private void DrawLaunchStagesList(GameBootstrapConfigAnalysis analysis, SerializedProperty stagesProp)
        {
            if (stagesProp == null) return;
            int count = stagesProp.arraySize;
            bool expanded = _defaultCardExpanded; // Default follows Expand All / Collapse All unless toggled below.
            string listKey = "launchStagesList";
            if (_cardFoldouts.TryGetValue(listKey, out bool stored)) expanded = stored;

            using (InspectorFoldoutScope foldout = InspectorUiUtility.BeginNestedFoldout(
                       "Launch Stages",
                       ref expanded,
                       badge: count.ToString(),
                       badgeColor: InspectorUiUtility.SetupColor,
                       summary: $"{CountEnabledLaunchStages(analysis)} enabled",
                       tooltip: "Editable launch stage list. Stages run in this exact order through GameLaunchPipeline."))
            {
                _cardFoldouts[listKey] = foldout.Expanded;
                if (!foldout.Expanded) return;

                InspectorUiUtility.DrawMutedText(
                    "Stages run sequentially in GameLaunchPipeline. Splash stages switch with transition None and run Splash presentation; Switch stages call GameFlowService.SwitchToAsync. Disable a stage to skip it (use this to jump straight to Gameplay during development).");

                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button(new GUIContent("+ Add Splash", "Append a Splash stage."), EditorStyles.miniButton, GUILayout.Width(96f)))
                {
                    int idx = stagesProp.arraySize;
                    AddLaunchStage(stagesProp, GameLaunchStageKind.Splash);
                    _cardFoldouts["stage:" + idx] = true;
                }

                if (GUILayout.Button(new GUIContent("+ Add Switch", "Append a Switch Scene stage."), EditorStyles.miniButton, GUILayout.Width(96f)))
                {
                    int idx = stagesProp.arraySize;
                    AddLaunchStage(stagesProp, GameLaunchStageKind.SwitchScene);
                    _cardFoldouts["stage:" + idx] = true;
                }

                if (GUILayout.Button(
                        new GUIContent("Reset Default", "Replace with default [Splash] -> [Switch: Title (Simple)] stages (Undo supported)."),
                        EditorStyles.miniButton,
                        GUILayout.Width(96f)))
                {
                    bool confirmed = stagesProp.arraySize == 0 || EditorUtility.DisplayDialog(
                        "Reset Launch Stages",
                        "Replace Launch Stages with the default Splash -> Title pipeline? You can undo this with Ctrl+Z.",
                        "Reset",
                        "Cancel");
                    if (confirmed)
                    {
                        WriteDefaultLaunchStages(stagesProp);
                    }
                }
                GUILayout.FlexibleSpace();
                EditorGUILayout.EndHorizontal();

                int moveFrom = -1;
                int moveTo = -1;
                int removeIndex = -1;
                for (int i = 0; i < stagesProp.arraySize; i++)
                {
                    SerializedProperty element = stagesProp.GetArrayElementAtIndex(i);
                    var kind = (GameLaunchStageKind)element.FindPropertyRelative("kind").intValue;
                    string id = element.FindPropertyRelative("sceneID").stringValue ?? string.Empty;
                    bool isEnabled = element.FindPropertyRelative("isEnabled").boolValue;
                    string styleName = ((SceneTransitionStyle)element.FindPropertyRelative("transitionStyle").intValue).ToString();

                    string displayID = string.IsNullOrWhiteSpace(id) ? "(no scene)" : id;
                    string kindLabel = kind == GameLaunchStageKind.Splash ? "Splash" : "Switch";
                    string title = $"#{i + 1} {kindLabel}: {displayID}";
                    string summary = kind == GameLaunchStageKind.Splash ? "Splash timing applies" : $"{styleName} transition";

                    int errors = analysis.CountItemIssues(BootstrapItemGroup.LaunchStage, i, BootstrapIssueSeverity.Error);
                    int warnings = analysis.CountItemIssues(BootstrapItemGroup.LaunchStage, i, BootstrapIssueSeverity.Warning);
                    string badge;
                    Color badgeColor;
                    if (errors > 0)
                    {
                        badge = "ERROR";
                        badgeColor = InspectorUiUtility.ErrorColor;
                    }
                    else if (warnings > 0)
                    {
                        badge = "WARN";
                        badgeColor = InspectorUiUtility.WarningColor;
                    }
                    else if (!isEnabled)
                    {
                        badge = "Skipped";
                        badgeColor = InspectorUiUtility.NeutralColor;
                    }
                    else if (kind == GameLaunchStageKind.Splash)
                    {
                        badge = "Splash";
                        badgeColor = InspectorUiUtility.AssetColor;
                    }
                    else
                    {
                        badge = "Switch";
                        badgeColor = InspectorUiUtility.SuccessColor;
                    }

                    string key = "stage:" + i;
                    bool cardExpanded = GetCardFoldout(key);
                    using (InspectorFoldoutScope card = InspectorUiUtility.BeginNestedFoldout(
                               title, ref cardExpanded, badge, badgeColor, summary,
                               tooltip: "Configure this launch pipeline stage."))
                    {
                        _cardFoldouts[key] = card.Expanded;
                        if (!card.Expanded) continue;

                        using (new LabelWidthScope(ResolveCardLabelWidth()))
                        {
                            DrawIssues(analysis.Issues, BootstrapSection.SceneFlow, BootstrapItemGroup.LaunchStage, i);
                            DrawField(element.FindPropertyRelative("kind"),
                                new GUIContent("Stage Kind", "Splash: SplashLaunchStage. SwitchScene: SceneSwitchLaunchStage."));
                            DrawSceneIdField(element.FindPropertyRelative("sceneID"),
                                new GUIContent("Scene ID", "Logical route ID from Scene Routes (must be an enabled StreamingScene, not a SubScene)."),
                                analysis.EnabledMainRouteIDs);

                            if (kind == GameLaunchStageKind.SwitchScene)
                            {
                                DrawField(element.FindPropertyRelative("transitionStyle"),
                                    new GUIContent("Transition Style", "Transition cover for this switch. Default uses the route's transitionStyle (or Simple when route is also Default)."));
                            }
                            else
                            {
                                InspectorUiUtility.DrawMutedText("Splash stages always switch with transition None, then run Splash presentation duration / skip.");
                            }

                            DrawField(element.FindPropertyRelative("isEnabled"),
                                new GUIContent("Is Enabled", "When unchecked, GameLaunchPipeline logs Stage skipped and moves to the next stage."));

                            DrawCardFooter(
                                i,
                                stagesProp.arraySize,
                                onUp: () => { moveFrom = i; moveTo = i - 1; },
                                onDown: () => { moveFrom = i; moveTo = i + 1; },
                                onRemove: () => { removeIndex = i; });
                        }
                    }
                }

                ApplyArrayAction(stagesProp, removeIndex, moveFrom, moveTo);
            }
        }

        private void DrawSceneRoutesList(GameBootstrapConfigAnalysis analysis)
        {
            SerializedProperty routesProp = serializedObject.FindProperty("sceneRoutes");
            if (routesProp == null) return;
            int count = routesProp.arraySize;

            bool expanded = _showSceneRoutesList;
            using (InspectorFoldoutScope foldout = InspectorUiUtility.BeginNestedFoldout(
                       "Scene Routes",
                       ref expanded,
                       badge: count.ToString(),
                       badgeColor: InspectorUiUtility.SetupColor,
                       summary: $"{analysis.EnabledMainRouteIDs.Count} main / {analysis.EnabledSubRouteIDs.Count} sub enabled",
                       tooltip: "Complete scene catalog used by GameSceneCatalog at runtime."))
            {
                _showSceneRoutesList = foldout.Expanded;
                if (!foldout.Expanded) return;

                InspectorUiUtility.DrawNotice(
                    "Scene Routes is the single source of truth for GameSceneCatalog. Pick a Scene in a route card (or drop one into Quick Add below) to auto-fill Runtime Location and a suggested Scene ID. Load Built-in Defaults fills the starter template.",
                    InspectorUiUtility.SetupColor);

                DrawQuickAddSceneField(routesProp);

                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button(new GUIContent("+ Add Route", "Append a new scene route."), EditorStyles.miniButton, GUILayout.Width(86f)))
                {
                    int newIndex = routesProp.arraySize;
                    AddBlankSceneRoute(routesProp);
                    _cardFoldouts["route:" + newIndex] = true;
                }

                if (GUILayout.Button(
                        new GUIContent("Load Built-in Defaults", "Replace this list with the built-in template routes (GameSceneDefaults.CreateSceneRoutes(), Undo supported)."),
                        EditorStyles.miniButton,
                        GUILayout.Width(148f)))
                {
                    bool confirmed = routesProp.arraySize == 0 || EditorUtility.DisplayDialog(
                        "Replace Scene Routes",
                        "Replace all Scene Routes with the built-in template routes? You can undo this with Ctrl+Z.",
                        "Replace",
                        "Cancel");
                    if (confirmed)
                    {
                        WriteDefaultSceneRoutes(routesProp);
                    }
                }
                GUILayout.FlexibleSpace();
                EditorGUILayout.EndHorizontal();

                int moveFrom = -1;
                int moveTo = -1;
                int removeIndex = -1;
                for (int i = 0; i < routesProp.arraySize; i++)
                {
                    SerializedProperty element = routesProp.GetArrayElementAtIndex(i);
                    string id = element.FindPropertyRelative("sceneID").stringValue ?? string.Empty;
                    string sceneLocation = element.FindPropertyRelative("scene")?.FindPropertyRelative("m_Location")?.stringValue;
                    bool isEnabled = element.FindPropertyRelative("isEnabled").boolValue;
                    bool isSubScene = element.FindPropertyRelative("isSubScene").boolValue;
                    string styleName = ((SceneTransitionStyle)element.FindPropertyRelative("transitionStyle").intValue).ToString();

                    string title = string.IsNullOrWhiteSpace(id) ? $"Route {i + 1}" : id;
                    string summary;
                    if (isSubScene)
                    {
                        string parents = analysis.GetSubSceneParentsSummary(id);
                        summary = string.IsNullOrEmpty(parents) ? "SubScene (unreferenced)" : "used by: " + parents;
                    }
                    else
                    {
                        summary = string.IsNullOrWhiteSpace(sceneLocation) ? "Empty Runtime Location" : ShortLocation(sceneLocation, ".unity");
                    }

                    int errors = analysis.CountItemIssues(BootstrapItemGroup.SceneRoute, i, BootstrapIssueSeverity.Error);
                    int warnings = analysis.CountItemIssues(BootstrapItemGroup.SceneRoute, i, BootstrapIssueSeverity.Warning);
                    string badge;
                    Color badgeColor;
                    if (errors > 0)
                    {
                        badge = "ERROR";
                        badgeColor = InspectorUiUtility.ErrorColor;
                    }
                    else if (warnings > 0)
                    {
                        badge = "WARN";
                        badgeColor = InspectorUiUtility.WarningColor;
                    }
                    else if (!isEnabled)
                    {
                        badge = "Disabled";
                        badgeColor = InspectorUiUtility.NeutralColor;
                    }
                    else if (isSubScene)
                    {
                        badge = "SubScene";
                        badgeColor = InspectorUiUtility.RuntimeColor;
                    }
                    else
                    {
                        badge = styleName;
                        badgeColor = InspectorUiUtility.SuccessColor;
                    }

                    string key = "route:" + i;
                    bool cardExpanded = GetCardFoldout(key);
                    using (InspectorFoldoutScope card = InspectorUiUtility.BeginNestedFoldout(
                               title, ref cardExpanded, badge, badgeColor, summary,
                               tooltip: $"Transition style: {styleName}. Slot index {i}."))
                    {
                        _cardFoldouts[key] = card.Expanded;
                        if (!card.Expanded) continue;

                        using (new LabelWidthScope(ResolveCardLabelWidth()))
                        {
                            DrawIssues(analysis.Issues, BootstrapSection.SceneFlow, BootstrapItemGroup.SceneRoute, i);

                            SerializedProperty sceneProp = element.FindPropertyRelative("scene");
                            SerializedProperty sceneIDProp = element.FindPropertyRelative("sceneID");

                            // Picking a SceneAsset in the package drawer writes GUID and clears Location by design;
                            // re-sync Location immediately via the package location resolver, and suggest Scene ID if empty.
                            EditorGUI.BeginChangeCheck();
                            DrawField(sceneProp,
                                new GUIContent("Scene", "Select the SceneAsset. Runtime Location is auto-filled from the Addressables resolver on selection; you can still edit it manually."));
                            if (EditorGUI.EndChangeCheck())
                            {
                                SyncSceneLocationAndSuggestedID(sceneProp, sceneIDProp, routesProp, i);
                            }

                            string currentGuid = sceneProp.FindPropertyRelative("m_GUID").stringValue ?? string.Empty;
                            DrawFieldWithAction(
                                sceneIDProp,
                                new GUIContent("Scene ID", "Logical ID referenced by launch stages, code, and SubScene lists."),
                                new GUIContent("Suggest", "Generate Scene ID from the selected Scene asset filename (e.g. Scene_Level1 -> level1), avoiding duplicates."),
                                buttonEnabled: !string.IsNullOrWhiteSpace(currentGuid),
                                buttonWidth: 64f,
                                onClick: () =>
                                {
                                    string path = AssetDatabase.GUIDToAssetPath(currentGuid);
                                    sceneIDProp.stringValue = MakeUniqueSceneID(SuggestSceneIDFromPath(path), routesProp, i);
                                });

                            DrawField(element.FindPropertyRelative("isEnabled"),
                                new GUIContent("Is Enabled", "Disabled routes stay out of SceneCatalog active lookup."));
                            DrawField(element.FindPropertyRelative("isSubScene"),
                                new GUIContent("Is SubScene", "SubScenes are loaded additively by a parent StreamingScene lifecycle and never switched to directly."));
                            bool isSubSceneNow = element.FindPropertyRelative("isSubScene").boolValue;

                            using (new EditorGUI.DisabledScope(isSubSceneNow))
                            {
                                DrawField(element.FindPropertyRelative("transitionStyle"),
                                    new GUIContent("Transition Style", "Default transition style when switching to this StreamingScene."));
                            }
                            if (isSubSceneNow)
                                InspectorUiUtility.DrawMutedText("SubScenes are loaded additively by their parent lifecycle and do not use SceneFlow transition styles.");

                            DrawBoundLifecycleStatus(id, isEnabled, isSubSceneNow, analysis);

                            string subDetailKey = "routeDetail:" + i;
                            bool detailExpanded = GetSubFoldout(subDetailKey);
                            SerializedProperty subIDsProp = element.FindPropertyRelative("subSceneIDs");
                            SerializedProperty preloadProp = element.FindPropertyRelative("preloadLocations");
                            using (InspectorFoldoutScope detail = InspectorUiUtility.BeginNestedFoldout(
                                       "Load Labels & Preload",
                                       ref detailExpanded,
                                       badge: null,
                                       summary: $"{subIDsProp.arraySize} sub / {preloadProp.arraySize} preload",
                                       tooltip: "Optional asset load labels, child SubScene routes, and asset preloads for this route."))
                            {
                                _subFoldouts[subDetailKey] = detail.Expanded;
                                if (detail.Expanded)
                                {
                                    DrawField(element.FindPropertyRelative("bucket"),
                                        new GUIContent("Bucket", "Asset load bucket label. Leave empty to default to Scene.<SceneID>."));
                                    DrawField(element.FindPropertyRelative("tag"),
                                        new GUIContent("Tag", "Asset load tag label. Leave empty to pass no tag."));
                                    DrawField(element.FindPropertyRelative("owner"),
                                        new GUIContent("Owner", "Asset load owner label. Leave empty to default to SceneFlow.<SceneID>."));

                                    string bVal = element.FindPropertyRelative("bucket").stringValue;
                                    string tVal = element.FindPropertyRelative("tag").stringValue;
                                    string oVal = element.FindPropertyRelative("owner").stringValue;
                                    string effB = string.IsNullOrWhiteSpace(bVal) ? "Scene." + id : bVal;
                                    string effT = string.IsNullOrWhiteSpace(tVal) ? "none" : tVal;
                                    string effO = string.IsNullOrWhiteSpace(oVal) ? "SceneFlow." + id : oVal;
                                    DrawStatusLine("Effective Labels", $"bucket={effB}, tag={effT}, owner={effO}", InspectorUiUtility.SetupColor,
                                        "Effective labels passed to scene loading after applying fallbacks.");

                                    DrawSubSceneIdList(subIDsProp, analysis);
                                    DrawPreloadLocationList(preloadProp);
                                }
                            }

                            DrawCardFooter(
                                i,
                                routesProp.arraySize,
                                onUp: () => { moveFrom = i; moveTo = i - 1; },
                                onDown: () => { moveFrom = i; moveTo = i + 1; },
                                onRemove: () => { removeIndex = i; });
                        }
                    }
                }

                ApplyArrayAction(routesProp, removeIndex, moveFrom, moveTo);
            }
        }

        private void DrawBoundLifecycleStatus(string sceneID, bool isEnabled, bool isSubScene, GameBootstrapConfigAnalysis analysis)
        {
            string label;
            Color color;
            string tooltip;

            if (!isEnabled)
            {
                label = "None (route disabled)";
                color = InspectorUiUtility.NeutralColor;
                tooltip = "Disabled routes are not in SceneCatalog active lookup and do not get bound on switch.";
            }
            else if (isSubScene)
            {
                label = "Loaded by parent (SubScene lease)";
                color = InspectorUiUtility.RuntimeColor;
                tooltip = "SubScene routes load via the parent lifecycle's SceneLeases.LoadAsync, bypassing SceneFlow lifecycle binding.";
            }
            else
            {
                string titleID = serializedObject.FindProperty("titleSceneID").stringValue;
                string gameplayID = serializedObject.FindProperty("gameplaySceneID").stringValue;

                if (string.Equals(sceneID, titleID, StringComparison.Ordinal))
                {
                    label = "TitleSceneLifecycle (built-in)";
                    color = InspectorUiUtility.SuccessColor;
                    tooltip = "Matches Title Scene ID: GameRuntime registers TitleSceneLifecycle (opens Title UI on activation; used for failure recovery).";
                }
                else if (string.Equals(sceneID, gameplayID, StringComparison.Ordinal))
                {
                    label = "GameplaySceneLifecycle (built-in)";
                    color = InspectorUiUtility.SuccessColor;
                    tooltip = "Matches Gameplay Scene ID: GameRuntime registers GameplaySceneLifecycle (requires GameplayWorldHost in scene, opens HUD/BattleInfo, runs intro video/dialogue).";
                }
                else
                {
                    bool matchedSplashStage = false;
                    for (int i = 0; i < analysis.LaunchStages.Count; i++)
                    {
                        LaunchStageSnapshot stage = analysis.LaunchStages[i];
                        if (stage.Kind == GameLaunchStageKind.Splash && string.Equals(stage.SceneID, sceneID, StringComparison.Ordinal))
                        {
                            matchedSplashStage = true;
                            break;
                        }
                    }

                    if (matchedSplashStage)
                    {
                        label = "SplashSceneLifecycle (via Splash stage)";
                        color = InspectorUiUtility.AssetColor;
                        tooltip = "Scene ID matches a Splash stage in Launch Stages: GameRuntime registers SplashSceneLifecycle for this ID (Splash presentation runs when switched by a Splash launch stage).";
                    }
                    else
                    {
                        label = "DefaultSceneLifecycle (auto-bound)";
                        color = InspectorUiUtility.SetupColor;
                        tooltip = "Custom Scene ID: EnsureLifecycleForRoute auto-binds DefaultSceneLifecycle on first switch (loads SubScene IDs and Preload Locations only; opens no built-in windows).";
                    }
                }
            }

            DrawStatusLine("Lifecycle Binding", label, color, tooltip);
        }

        private void DrawQuickAddSceneField(SerializedProperty routesProp)
        {
            float h = EditorGUIUtility.singleLineHeight;
            Rect row = EditorGUILayout.GetControlRect(false, h + 2f);
            Rect fieldRect = new Rect(row.x, row.y, row.width, h);

            EditorGUI.BeginChangeCheck();
            _quickAddScene = (SceneAsset)EditorGUI.ObjectField(
                fieldRect,
                new GUIContent("Quick Add Scene", "Drop or pick a SceneAsset here to append a complete route (Scene, Runtime Location, and a unique Scene ID) in one step."),
                _quickAddScene,
                typeof(SceneAsset),
                false);

            if (EditorGUI.EndChangeCheck() && _quickAddScene != null)
            {
                string path = AssetDatabase.GetAssetPath(_quickAddScene);
                int newIndex = routesProp.arraySize;
                AddBlankSceneRoute(routesProp);

                SerializedProperty added = routesProp.GetArrayElementAtIndex(newIndex);
                SerializedProperty sceneProp = added.FindPropertyRelative("scene");
                string guid = AssetDatabase.AssetPathToGUID(path);
                sceneProp.FindPropertyRelative("m_GUID").stringValue = guid ?? string.Empty;
                sceneProp.FindPropertyRelative("m_Location").stringValue = ResolveProviderLocation(guid, path);
                added.FindPropertyRelative("sceneID").stringValue = MakeUniqueSceneID(SuggestSceneIDFromPath(path), routesProp, newIndex);
                added.FindPropertyRelative("transitionStyle").intValue = (int)SceneTransitionStyle.Default;

                _quickAddScene = null;
                _cardFoldouts["route:" + newIndex] = true;
            }
        }

        private static void SyncSceneLocationAndSuggestedID(SerializedProperty sceneProp, SerializedProperty sceneIDProp, SerializedProperty routesProp, int excludeIndex)
        {
            string guid = sceneProp.FindPropertyRelative("m_GUID").stringValue ?? string.Empty;
            string path = string.IsNullOrWhiteSpace(guid) ? string.Empty : AssetDatabase.GUIDToAssetPath(guid);
            SerializedProperty locationProp = sceneProp.FindPropertyRelative("m_Location");
            locationProp.stringValue = ResolveProviderLocation(guid, path);

            if (sceneIDProp != null && string.IsNullOrWhiteSpace(sceneIDProp.stringValue) && !string.IsNullOrWhiteSpace(path))
            {
                sceneIDProp.stringValue = MakeUniqueSceneID(SuggestSceneIDFromPath(path), routesProp, excludeIndex);
            }
        }

        private static string ResolveProviderLocation(string guid, string assetPath)
        {
            if (string.IsNullOrWhiteSpace(guid)) return string.Empty;
            try
            {
                var settings = AddressableAssetSettingsDefaultObject.Settings;
                if (settings != null)
                {
                    // includeImplicit: true covers scenes nested inside subfolders of Addressables folder entries.
                    var entry = settings.FindAssetEntry(guid, true);
                    if (entry != null && !string.IsNullOrWhiteSpace(entry.address))
                        return entry.address;
                }

                string resolved = AssetRefLocationResolverRegistry.Resolve(guid, assetPath);
                if (!string.IsNullOrWhiteSpace(resolved)) return resolved;
            }
            catch
            {
                // Resolver or settings failures never block the inspector; fall back to asset path.
            }
            return assetPath ?? string.Empty;
        }

        private static string SuggestSceneIDFromPath(string assetPath)
        {
            if (string.IsNullOrWhiteSpace(assetPath)) return string.Empty;
            int slash = assetPath.LastIndexOf('/');
            string name = slash >= 0 && slash + 1 < assetPath.Length ? assetPath.Substring(slash + 1) : assetPath;
            int dot = name.LastIndexOf('.');
            if (dot > 0) name = name.Substring(0, dot);
            if (name.StartsWith("Scene_", StringComparison.OrdinalIgnoreCase)) name = name.Substring("Scene_".Length);
            return string.IsNullOrWhiteSpace(name) ? "scene" : name.ToLowerInvariant();
        }

        private static string MakeUniqueSceneID(string candidate, SerializedProperty routesProp, int excludeIndex)
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < routesProp.arraySize; i++)
            {
                if (i == excludeIndex) continue;
                string id = routesProp.GetArrayElementAtIndex(i).FindPropertyRelative("sceneID").stringValue;
                if (!string.IsNullOrWhiteSpace(id)) used.Add(id.Trim());
            }

            string root = string.IsNullOrWhiteSpace(candidate) ? "scene" : candidate.Trim().ToLowerInvariant();
            if (!used.Contains(root)) return root;

            for (int suffix = 2; suffix < 1000; suffix++)
            {
                string next = root + "_" + suffix.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (!used.Contains(next)) return next;
            }
            return root;
        }

        private static void DrawSubSceneIdList(SerializedProperty arrayProp, GameBootstrapConfigAnalysis analysis)
        {
            float h = EditorGUIUtility.singleLineHeight;
            string firstUnused = FindFirstUnusedString(arrayProp, analysis.EnabledSubRouteIDs);

            Rect header = EditorGUILayout.GetControlRect(false, h + 4f);
            Rect labelRect = new Rect(header.x, header.y, header.width - 64f, h);
            EditorGUI.LabelField(labelRect,
                new GUIContent("SubScene IDs", "Child SubScene routes loaded additively with this StreamingScene. Pick from enabled Is SubScene routes."),
                EditorStyles.label);

            Rect addRect = new Rect(header.xMax - 56f, header.y, 56f, h);
            using (new EditorGUI.DisabledScope(firstUnused == null))
            {
                string tip = firstUnused != null ? "Append the next available enabled SubScene route." : "No more enabled SubScene routes available to add (mark routes as Is SubScene in Scene Routes first).";
                if (GUI.Button(addRect, new GUIContent("+ Add", tip), EditorStyles.miniButton) && firstUnused != null)
                {
                    int newIndex = arrayProp.arraySize;
                    arrayProp.InsertArrayElementAtIndex(newIndex);
                    arrayProp.GetArrayElementAtIndex(newIndex).stringValue = firstUnused;
                }
            }

            if (arrayProp.arraySize == 0)
            {
                InspectorUiUtility.DrawMutedText("No SubScenes attached.");
                return;
            }

            int removeAt = -1;
            float inset = Mathf.Min(EditorGUIUtility.labelWidth, 150f);
            for (int i = 0; i < arrayProp.arraySize; i++)
            {
                SerializedProperty element = arrayProp.GetArrayElementAtIndex(i);
                string current = element.stringValue ?? string.Empty;

                var values = new List<string> { string.Empty };
                var labels = new List<string> { "(Select SubScene)" };
                for (int c = 0; c < analysis.EnabledSubRouteIDs.Count; c++)
                {
                    string candidate = analysis.EnabledSubRouteIDs[c];
                    values.Add(candidate);
                    labels.Add(candidate);
                }

                if (!string.IsNullOrEmpty(current) && !values.Contains(current))
                {
                    values.Insert(1, current);
                    labels.Insert(1, current + " (invalid)");
                }

                int currentIndex = values.IndexOf(current);
                if (currentIndex < 0) currentIndex = 0;

                Rect row = EditorGUILayout.GetControlRect(false, h);
                float effectiveInset = Mathf.Min(inset, Mathf.Max(0f, row.width * 0.4f));
                Rect popupRect = new Rect(row.x + effectiveInset, row.y, row.width - effectiveInset - 32f, row.height);
                Rect removeRect = new Rect(popupRect.xMax + 6f, row.y, 26f, row.height);

                int selected = EditorGUI.Popup(popupRect, currentIndex, labels.ToArray());
                if (selected >= 0 && selected != currentIndex)
                    element.stringValue = values[selected];

                if (GUI.Button(removeRect, new GUIContent("-", "Remove this SubScene entry."), EditorStyles.miniButton))
                    removeAt = i;
            }

            if (removeAt >= 0) arrayProp.DeleteArrayElementAtIndex(removeAt);
        }

        private static void DrawPreloadLocationList(SerializedProperty arrayProp)
        {
            float h = EditorGUIUtility.singleLineHeight;
            Rect header = EditorGUILayout.GetControlRect(false, h + 4f);
            Rect labelRect = new Rect(header.x, header.y, header.width - 64f, h);
            EditorGUI.LabelField(labelRect,
                new GUIContent("Preload Locations", "Asset addresses preloaded under the transition cover during scene initialization (optional)."),
                EditorStyles.label);

            Rect addRect = new Rect(header.xMax - 56f, header.y, 56f, h);
            if (GUI.Button(addRect, new GUIContent("+ Add", "Append a preload asset location row."), EditorStyles.miniButton))
            {
                int newIndex = arrayProp.arraySize;
                arrayProp.InsertArrayElementAtIndex(newIndex);
                arrayProp.GetArrayElementAtIndex(newIndex).stringValue = string.Empty;
            }

            if (arrayProp.arraySize == 0)
            {
                InspectorUiUtility.DrawMutedText("No preload locations (optional).");
                return;
            }

            int removeAt = -1;
            for (int i = 0; i < arrayProp.arraySize; i++)
            {
                SerializedProperty element = arrayProp.GetArrayElementAtIndex(i);
                Rect row = EditorGUILayout.GetControlRect(false, h);
                float effectiveInset = Mathf.Min(EditorGUIUtility.labelWidth, Mathf.Max(0f, row.width * 0.4f));
                Rect fieldRect = new Rect(row.x + effectiveInset, row.y, row.width - effectiveInset - 32f, row.height);
                Rect removeRect = new Rect(fieldRect.xMax + 6f, row.y, 26f, row.height);

                EditorGUI.PropertyField(fieldRect, element, GUIContent.none, false);
                if (GUI.Button(removeRect, new GUIContent("-", "Remove this preload location."), EditorStyles.miniButton))
                    removeAt = i;
            }

            if (removeAt >= 0) arrayProp.DeleteArrayElementAtIndex(removeAt);
        }

        private static string FindFirstUnusedString(SerializedProperty arrayProp, List<string> candidates)
        {
            var used = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < arrayProp.arraySize; i++)
                used.Add(arrayProp.GetArrayElementAtIndex(i).stringValue ?? string.Empty);

            for (int i = 0; i < candidates.Count; i++)
            {
                if (!used.Contains(candidates[i])) return candidates[i];
            }
            return null;
        }

        private void DrawTransitionSection(GameBootstrapConfigAnalysis analysis)
        {
            int sortingOrder = serializedObject.FindProperty("transitionSortingOrder").intValue;
            bool orderValid = sortingOrder > 0 && sortingOrder < GameBootstrapConfig.MaxTransitionSortingOrderExclusive;

            _showTransition = DrawModuleHeader(
                "Transition Presentation",
                _showTransition,
                InspectorUiUtility.AssetColor,
                $"ORDER {sortingOrder}",
                analysis,
                BootstrapSection.Transition,
                "Overlay prefab locations, cover durations, and shared Canvas sortingOrder.",
                moduleStatusColor: orderValid ? InspectorUiUtility.SuccessColor : InspectorUiUtility.WarningColor);

            if (!_showTransition) return;
            using (PanelScope.Begin())
            {
                DrawIssues(analysis.Issues, BootstrapSection.Transition, BootstrapItemGroup.None, -1);
                DrawField(serializedObject.FindProperty("simpleTransitionPrefab"),
                    new GUIContent("Simple Transition Prefab", "Prefab location for the simple fade/overlay cover."));
                DrawField(serializedObject.FindProperty("gridWipeTransitionPrefab"),
                    new GUIContent("GridWipe Transition Prefab", "Prefab location for the grid wipe overlay cover (must contain a GridWipeTransitionBehaviour and Canvas)."));

                DrawSubsectionLabel("Timing (Seconds)");
                DrawField(serializedObject.FindProperty("simpleEnterDuration"), new GUIContent("Simple Enter Duration", "Simple cover fade-in duration."));
                DrawField(serializedObject.FindProperty("simpleExitDuration"), new GUIContent("Simple Exit Duration", "Simple cover fade-out duration."));
                DrawField(serializedObject.FindProperty("gridWipeEnterDuration"), new GUIContent("GridWipe Enter Duration", "GridWipe tile cover duration (minimum 0.01s)."));
                DrawField(serializedObject.FindProperty("gridWipeExitDuration"), new GUIContent("GridWipe Exit Duration", "GridWipe tile reveal duration (minimum 0.01s)."));
                DrawField(serializedObject.FindProperty("gridWipeLoadingDelay"), new GUIContent("GridWipe Loading Delay", "Minimum hold time on the covered screen before reveal."));

                DrawSubsectionLabel("Overlay Sorting");
                DrawFieldWithAction(
                    serializedObject.FindProperty("transitionSortingOrder"),
                    new GUIContent("Transition Sorting Order", "Shared root Canvas sortingOrder for Simple and GridWipe. Keep 0 < value < 10000."),
                    new GUIContent("Reset", "Reset to 9000."),
                    buttonEnabled: sortingOrder != GameBootstrapConfig.DefaultTransitionSortingOrder,
                    buttonWidth: 56f,
                    onClick: () =>
                    {
                        serializedObject.FindProperty("transitionSortingOrder").intValue = GameBootstrapConfig.DefaultTransitionSortingOrder;
                    });

                string layerText = $"0 (Business UI) < {sortingOrder} < {GameBootstrapConfig.MaxTransitionSortingOrderExclusive} (Debug Tools)";
                DrawStatusLine("Overlay Layer Range", layerText, orderValid ? InspectorUiUtility.SuccessColor : InspectorUiUtility.WarningColor);
                InspectorUiUtility.DrawMutedText("Simple and GridWipe are mutually exclusive and share this sortingOrder on their persistent Canvas.");
            }
        }

        private void DrawFoundationSection(GameBootstrapConfigAnalysis analysis)
        {
            SerializedProperty entriesProp = serializedObject.FindProperty("foundationEntries");
            int count = entriesProp != null ? entriesProp.arraySize : 0;

            _showFoundation = DrawModuleHeader(
                "Foundation Roots",
                _showFoundation,
                InspectorUiUtility.RuntimeColor,
                $"{count} ENTRIES",
                analysis,
                BootstrapSection.Foundation,
                "Persistent root prefabs instantiated in dependency order and moved into the persistent scene.");

            if (!_showFoundation) return;
            using (PanelScope.Begin())
            {
                DrawStatusLine(
                    "Editor ENABLE_CHEAT",
                    analysis.CheatDefineInEditor ? "Defined (Cheat entries active)" : "Not Defined (Cheat entries skipped)",
                    analysis.CheatDefineInEditor ? InspectorUiUtility.SuccessColor : InspectorUiUtility.NeutralColor,
                    "Current Editor scripting define state. Packaged players are controlled by BuildProfile.CheatBuildMode.");
                InspectorUiUtility.DrawMutedText(
                    "Entries instantiate in topological order of Depends On IDs (comma or semicolon separated), not array order. Required entries abort startup on failure or missing dependencies; optional entries are skipped with a warning.");
                DrawIssues(analysis.Issues, BootstrapSection.Foundation, BootstrapItemGroup.None, -1);

                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button(new GUIContent("+ Add Entry", "Append a new foundation root entry."), EditorStyles.miniButton, GUILayout.Width(92f)))
                {
                    AddBlankFoundationEntry(entriesProp);
                    _cardFoldouts["foundation:" + count] = true;
                }

                if (GUILayout.Button(
                        new GUIContent("Load Built-in Defaults", "Replace Foundation Entries with GameSceneDefaults.CreateFoundationEntries() (Undo supported)."),
                        EditorStyles.miniButton,
                        GUILayout.Width(148f)))
                {
                    bool confirmed = entriesProp.arraySize == 0 || EditorUtility.DisplayDialog(
                        "Replace Foundation Entries",
                        "Replace all Foundation Roots entries with the built-in default entries? You can undo this with Ctrl+Z.",
                        "Replace",
                        "Cancel");
                    if (confirmed)
                    {
                        WriteDefaultFoundationEntries(entriesProp);
                        _cardFoldouts.Clear();
                    }
                }
                GUILayout.FlexibleSpace();
                EditorGUILayout.EndHorizontal();

                int moveFrom = -1;
                int moveTo = -1;
                int removeIndex = -1;
                for (int i = 0; i < entriesProp.arraySize; i++)
                {
                    SerializedProperty element = entriesProp.GetArrayElementAtIndex(i);
                    string id = element.FindPropertyRelative("entryID").stringValue ?? string.Empty;
                    string deps = element.FindPropertyRelative("dependsOnIDs").stringValue ?? string.Empty;
                    bool isEnabled = element.FindPropertyRelative("isEnabled").boolValue;
                    bool required = element.FindPropertyRelative("required").boolValue;
                    bool requiresCheat = element.FindPropertyRelative("requiresCheat").boolValue;
                    bool sortActive = isEnabled && (!requiresCheat || analysis.CheatDefineInEditor) && !string.IsNullOrWhiteSpace(id);
                    string prefabLocation = element.FindPropertyRelative("prefab")?.FindPropertyRelative("m_Location")?.stringValue;

                    string title = string.IsNullOrWhiteSpace(id) ? $"Entry {i + 1} (unnamed)" : id;
                    string summary = !string.IsNullOrWhiteSpace(deps) ? "deps: " + deps : ShortLocation(prefabLocation, ".prefab");

                    int errors = analysis.CountItemIssues(BootstrapItemGroup.FoundationEntry, i, BootstrapIssueSeverity.Error);
                    int warnings = analysis.CountItemIssues(BootstrapItemGroup.FoundationEntry, i, BootstrapIssueSeverity.Warning);
                    string badge;
                    Color badgeColor;
                    if (errors > 0)
                    {
                        badge = "ERROR";
                        badgeColor = InspectorUiUtility.ErrorColor;
                    }
                    else if (warnings > 0)
                    {
                        badge = "WARN";
                        badgeColor = InspectorUiUtility.WarningColor;
                    }
                    else if (!sortActive)
                    {
                        badge = "Inactive";
                        badgeColor = InspectorUiUtility.NeutralColor;
                    }
                    else if (requiresCheat)
                    {
                        badge = "Cheat";
                        badgeColor = InspectorUiUtility.AssetColor;
                    }
                    else
                    {
                        badge = required ? "Required" : "Optional";
                        badgeColor = required ? InspectorUiUtility.SuccessColor : InspectorUiUtility.SetupColor;
                    }

                    string key = "foundation:" + i;
                    bool cardExpanded = GetCardFoldout(key);
                    using (InspectorFoldoutScope card = InspectorUiUtility.BeginNestedFoldout(
                               title, ref cardExpanded, badge, badgeColor, summary,
                               tooltip: sortActive ? "Included by GameFoundationHost filter." : "Filtered out by GameFoundationHost before topological sort."))
                    {
                        _cardFoldouts[key] = card.Expanded;
                        if (!card.Expanded) continue;

                        using (new LabelWidthScope(ResolveCardLabelWidth()))
                        {
                            DrawIssues(analysis.Issues, BootstrapSection.Foundation, BootstrapItemGroup.FoundationEntry, i);
                            DrawField(element.FindPropertyRelative("entryID"),
                                new GUIContent("Entry ID", "Stable identifier used by other entries in Depends On IDs and by GameFoundationHost.TryGetInstance."));
                            DrawField(element.FindPropertyRelative("prefab"),
                                new GUIContent("Prefab", "Persistent root prefab reference. Runtime Location is loaded through the asset package."));

                            SerializedProperty depsProp = element.FindPropertyRelative("dependsOnIDs");
                            DrawFieldWithAction(
                                depsProp,
                                new GUIContent("Depends On IDs", "Comma- or semicolon-separated Entry IDs this root requires before instantiation."),
                                new GUIContent("Pick", "Append dependency IDs from existing entries."),
                                buttonEnabled: true,
                                buttonWidth: 50f,
                                onClick: () =>
                                {
                                    var candidates = new List<string>();
                                    foreach (string candidateID in analysis.FoundationEntryIDs)
                                    {
                                        if (!string.Equals(candidateID, id, StringComparison.Ordinal) && !candidates.Contains(candidateID))
                                            candidates.Add(candidateID);
                                    }
                                    ShowAppendDependencyMenu(depsProp, candidates);
                                });

                            DrawField(element.FindPropertyRelative("isEnabled"), new GUIContent("Is Enabled", "Master switch for this foundation entry."));
                            DrawField(element.FindPropertyRelative("required"), new GUIContent("Required", "True: missing dependencies or load failure abort startup. False: skip this entry with a warning."));
                            DrawField(element.FindPropertyRelative("requiresCheat"), new GUIContent("Requires Cheat", "Only instantiate when ENABLE_CHEAT is defined."));

                            string filterState = sortActive ? "Included by filter" : "Skipped by filter";
                            Color filterColor = sortActive ? InspectorUiUtility.SuccessColor : InspectorUiUtility.NeutralColor;
                            string filterReason = sortActive
                                ? "Passes Is Enabled and Cheat gating. Dependency availability is checked during instantiation."
                                : "Is Enabled is false, or Requires Cheat is on while ENABLE_CHEAT is not defined, or Entry ID is empty.";
                            DrawStatusLine("Startup Filter State", filterState, filterColor, filterReason);

                            DrawCardFooter(
                                i,
                                entriesProp.arraySize,
                                onUp: () => { moveFrom = i; moveTo = i - 1; },
                                onDown: () => { moveFrom = i; moveTo = i + 1; },
                                onRemove: () => { removeIndex = i; });
                        }
                    }
                }

                ApplyArrayAction(entriesProp, removeIndex, moveFrom, moveTo);
            }
        }

        private void DrawUIWindowOverridesSection(GameBootstrapConfigAnalysis analysis)
        {
            SerializedProperty arrayProp = serializedObject.FindProperty("uiWindowLocationOverrides");
            int count = arrayProp != null ? arrayProp.arraySize : 0;

            _showUIWindowOverrides = DrawModuleHeader(
                "UI Window Overrides",
                _showUIWindowOverrides,
                InspectorUiUtility.KeyColor,
                $"{count} OVERRIDES",
                analysis,
                BootstrapSection.UIWindowOverrides,
                "Optional window configuration address overrides read by GameUIConfigurationPathBuilder.");

            if (!_showUIWindowOverrides) return;
            using (PanelScope.Begin())
            {
                InspectorUiUtility.DrawNotice(
                    $"Default resolution: {DefaultUIWindowFolder}/{{windowID}}_Config.asset. Only override windows that live outside this folder. Empty fields are ignored; on duplicate Window IDs the last entry wins.",
                    InspectorUiUtility.SetupColor);

                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button(new GUIContent("+ Add Override", "Add a window configuration location override."), EditorStyles.miniButton, GUILayout.Width(106f)))
                {
                    int newIndex = arrayProp.arraySize;
                    arrayProp.InsertArrayElementAtIndex(newIndex);
                    SerializedProperty added = arrayProp.GetArrayElementAtIndex(newIndex);
                    added.FindPropertyRelative("windowID").stringValue = string.Empty;
                    added.FindPropertyRelative("configurationLocation").stringValue = string.Empty;
                    _cardFoldouts["uiOverride:" + newIndex] = true;
                }
                GUILayout.FlexibleSpace();
                EditorGUILayout.EndHorizontal();

                if (count == 0)
                {
                    InspectorUiUtility.DrawMutedText("No overrides. All windows resolve through the default path convention above.");
                    return;
                }

                int moveFrom = -1;
                int moveTo = -1;
                int removeIndex = -1;
                for (int i = 0; i < arrayProp.arraySize; i++)
                {
                    SerializedProperty element = arrayProp.GetArrayElementAtIndex(i);
                    string windowID = element.FindPropertyRelative("windowID").stringValue ?? string.Empty;
                    string location = element.FindPropertyRelative("configurationLocation").stringValue ?? string.Empty;

                    string title = string.IsNullOrWhiteSpace(windowID) ? $"Override {i + 1}" : windowID;
                    string effectiveLocation = !string.IsNullOrWhiteSpace(windowID) && !string.IsNullOrWhiteSpace(location)
                        ? location
                        : (!string.IsNullOrWhiteSpace(windowID) ? $"{DefaultUIWindowFolder}/{windowID}_Config.asset" : string.Empty);
                    string summary = !string.IsNullOrWhiteSpace(effectiveLocation) ? ShortLocation(effectiveLocation, ".asset") : "Unused entry";

                    int warnings = analysis.CountItemIssues(BootstrapItemGroup.WindowOverride, i, BootstrapIssueSeverity.Warning);
                    string badge = warnings > 0 ? "WARN" : "Override";
                    Color badgeColor = warnings > 0 ? InspectorUiUtility.WarningColor : InspectorUiUtility.KeyColor;

                    string key = "uiOverride:" + i;
                    bool cardExpanded = GetCardFoldout(key);
                    using (InspectorFoldoutScope card = InspectorUiUtility.BeginNestedFoldout(
                               title, ref cardExpanded, badge, badgeColor, summary,
                               tooltip: "Window ID to configuration asset location mapping."))
                    {
                        _cardFoldouts[key] = card.Expanded;
                        if (!card.Expanded) continue;

                        using (new LabelWidthScope(ResolveCardLabelWidth()))
                        {
                            DrawIssues(analysis.Issues, BootstrapSection.UIWindowOverrides, BootstrapItemGroup.WindowOverride, i);
                            DrawField(element.FindPropertyRelative("windowID"),
                                new GUIContent("Window ID", "Window ID string (usually the Prefab / UIWindowName constant, e.g. UIWindowSettings)."));
                            DrawField(element.FindPropertyRelative("configurationLocation"),
                                new GUIContent("Configuration Location", "Address or asset path of the UIWindowConfiguration ScriptableObject."));

                            string resolved = !string.IsNullOrWhiteSpace(windowID) && !string.IsNullOrWhiteSpace(location)
                                ? location
                                : (!string.IsNullOrWhiteSpace(windowID) ? $"{DefaultUIWindowFolder}/{windowID}_Config.asset (fallback)" : "(ignored)");
                            DrawStatusLine("Effective Address", resolved, InspectorUiUtility.SetupColor, resolved);

                            DrawCardFooter(
                                i,
                                arrayProp.arraySize,
                                onUp: () => { moveFrom = i; moveTo = i - 1; },
                                onDown: () => { moveFrom = i; moveTo = i + 1; },
                                onRemove: () => { removeIndex = i; });
                        }
                    }
                }

                ApplyArrayAction(arrayProp, removeIndex, moveFrom, moveTo);
            }
        }

        private void DrawHotUpdateAndMemorySection(GameBootstrapConfigAnalysis analysis)
        {
            _showHotUpdateAndMemory = DrawModuleHeader(
                "Hot Update & Memory",
                _showHotUpdateAndMemory,
                InspectorUiUtility.NeutralColor,
                "ENTRY & GC",
                analysis,
                BootstrapSection.HotUpdateAndMemory,
                "Hot update entry seam and transition memory reclaim cadence.");

            if (!_showHotUpdateAndMemory) return;
            using (PanelScope.Begin())
            {
                DrawIssues(analysis.Issues, BootstrapSection.HotUpdateAndMemory, BootstrapItemGroup.None, -1);

                DrawSubsectionLabel("Hot Update Entry Seam", addTopSpacing: false);
                SerializedProperty assemblyProp = serializedObject.FindProperty("hotUpdateAssemblyName");
                SerializedProperty entryProp = serializedObject.FindProperty("hotUpdateEntryTypeName");
                DrawField(assemblyProp,
                    new GUIContent("Assembly Name", "Hot update assembly name passed to IHotUpdateAssemblyLoader. Also auto-filled when picking an Entry Type via Pick."));
                DrawFieldWithAction(
                    entryProp,
                    new GUIContent("Entry Type Name", "Full type name (including namespace, case-sensitive) of the IGameApplication entry class. Manual entry supports hot-update DLLs not yet loaded in Editor."),
                    new GUIContent("Pick", "Pick a locally loaded IGameApplication implementation to fill both Assembly Name and Entry Type Name together."),
                    buttonEnabled: true,
                    buttonWidth: 50f,
                    onClick: () => ShowHotUpdateEntryTypeMenu(assemblyProp, entryProp));

                HotUpdateEntryInspection inspection = GameBootstrapConfigValidator.InspectHotUpdateEntry(assemblyProp.stringValue, entryProp.stringValue);
                string checkLabel;
                Color checkColor;
                switch (inspection.Status)
                {
                    case HotUpdateEntryCheckStatus.ValidLoaded:
                        checkLabel = "Verified in loaded assembly";
                        checkColor = InspectorUiUtility.SuccessColor;
                        break;
                    case HotUpdateEntryCheckStatus.AssemblyNotLoaded:
                        checkLabel = "Not loaded in Editor (checked at runtime)";
                        checkColor = InspectorUiUtility.NeutralColor;
                        break;
                    default:
                        checkLabel = "Invalid (see message above)";
                        checkColor = InspectorUiUtility.ErrorColor;
                        break;
                }
                DrawStatusLine("Entry Type Check", checkLabel, checkColor,
                    $"{assemblyProp.stringValue} :: {entryProp.stringValue}" + (string.IsNullOrEmpty(inspection.Message) ? string.Empty : "\n" + inspection.Message));

                bool canReset = !string.Equals(assemblyProp.stringValue, DefaultHotUpdateAssemblyName, StringComparison.Ordinal)
                    || !string.Equals(entryProp.stringValue, DefaultHotUpdateEntryTypeName, StringComparison.Ordinal);
                using (new EditorGUI.DisabledScope(!canReset))
                {
                    EditorGUILayout.BeginHorizontal();
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button(new GUIContent("Reset Entry Defaults", "Restore GameJam.HotUpdate / GameJam.HotUpdate.Entry.GameJamApplicationEntry."), EditorStyles.miniButton, GUILayout.Width(150f)))
                    {
                        assemblyProp.stringValue = DefaultHotUpdateAssemblyName;
                        entryProp.stringValue = DefaultHotUpdateEntryTypeName;
                    }
                    EditorGUILayout.EndHorizontal();
                }

                InspectorUiUtility.DrawMutedText(
                    "GameBootstrap loads this assembly via IHotUpdateAssemblyLoader and instantiates the entry type with Activator.CreateInstance. The type must implement GameJam.Bridge.IGameApplication. Verify type names carefully when renaming namespaces.");

                DrawSubsectionLabel("Memory Reclaim");
                SerializedProperty reclaimProp = serializedObject.FindProperty("reclaimUnusedAssetsEveryTransitions");
                DrawField(reclaimProp, new GUIContent("Unload Unused Every", "Resources.UnloadUnusedAssets runs every N scene transitions (minimum 1)."));
                int interval = Mathf.Max(1, reclaimProp.intValue);
                DrawStatusLine("Reclaim Cadence", $"Every {interval} transition{(interval == 1 ? string.Empty : "s")}", InspectorUiUtility.SetupColor);
                InspectorUiUtility.DrawMutedText("Idle asset handles are trimmed on every transition; heavier Resources.UnloadUnusedAssets runs only at this interval.");
            }
        }

        private bool DrawModuleHeader(
            string title,
            bool show,
            Color accentColor,
            string defaultBadge,
            GameBootstrapConfigAnalysis analysis,
            BootstrapSection section,
            string tooltip,
            Color? moduleStatusColor = null)
        {
            int errors = analysis.CountSectionIssues(section, BootstrapIssueSeverity.Error);
            int warnings = analysis.CountSectionIssues(section, BootstrapIssueSeverity.Warning);
            string badge = defaultBadge;
            Color badgeColor = moduleStatusColor ?? accentColor;

            if (errors > 0)
            {
                badge = $"{errors} ERROR{(errors == 1 ? string.Empty : "S")}";
                badgeColor = InspectorUiUtility.ErrorColor;
            }
            else if (warnings > 0)
            {
                badge = $"{warnings} WARN{(warnings == 1 ? string.Empty : "S")}";
                badgeColor = InspectorUiUtility.WarningColor;
            }

            return InspectorUiUtility.DrawFoldoutHeader(title, show, accentColor, badge, badgeColor, tooltip);
        }

        private void DrawSceneIdField(SerializedProperty prop, string label, string tooltip, IReadOnlyList<string> candidates, bool includeNoneOption)
        {
            DrawSceneIdFieldCore(prop, new GUIContent(label, tooltip), candidates, includeNoneOption);
        }

        private void DrawSceneIdField(SerializedProperty prop, GUIContent label, IReadOnlyList<string> candidates)
        {
            DrawSceneIdFieldCore(prop, label, candidates, includeNoneOption: false);
        }

        private void DrawSceneIdFieldCore(SerializedProperty prop, GUIContent label, IReadOnlyList<string> candidates, bool includeNoneOption)
        {
            if (prop == null) return;
            DrawFieldWithAction(
                prop,
                label,
                new GUIContent("Pick", "Pick from enabled StreamingScene routes in Scene Routes."),
                buttonEnabled: candidates.Count > 0 || includeNoneOption,
                buttonWidth: 46f,
                onClick: () => ShowStringPickMenu(prop, candidates, includeNoneOption));
        }

        private static void ShowHotUpdateEntryTypeMenu(SerializedProperty assemblyProp, SerializedProperty entryProp)
        {
            var types = new List<Type>();
            try
            {
                TypeCache.TypeCollection candidates = TypeCache.GetTypesDerivedFrom<IGameApplication>();
                foreach (Type t in candidates)
                {
                    if (t == null || t.IsAbstract || t.IsInterface || t.IsGenericTypeDefinition) continue;
                    if (t.GetConstructor(Type.EmptyTypes) == null) continue;
                    types.Add(t);
                }
            }
            catch
            {
                // TypeCache failure leaves manual string entry available.
            }

            types.Sort((a, b) => string.CompareOrdinal(a.FullName, b.FullName));

            var menu = new GenericMenu();
            SerializedObject so = entryProp.serializedObject;
            string assemblyPath = assemblyProp.propertyPath;
            string entryPath = entryProp.propertyPath;

            if (types.Count == 0)
            {
                menu.AddDisabledItem(new GUIContent("No loaded IGameApplication types found (enter strings manually)"));
            }
            else
            {
                for (int i = 0; i < types.Count; i++)
                {
                    Type t = types[i];
                    string typeName = t.FullName;
                    string asmName = t.Assembly.GetName().Name;
                    bool selected = string.Equals(entryProp.stringValue, typeName, StringComparison.Ordinal)
                        && string.Equals(assemblyProp.stringValue, asmName, StringComparison.Ordinal);
                    menu.AddItem(new GUIContent(typeName), selected, () => SetHotUpdateEntry(so, assemblyPath, entryPath, asmName, typeName));
                }
            }

            menu.ShowAsContext();
        }

        private static void SetHotUpdateEntry(SerializedObject so, string assemblyPath, string entryPath, string assemblyName, string typeName)
        {
            so.Update();
            SerializedProperty freshAssembly = so.FindProperty(assemblyPath);
            SerializedProperty freshEntry = so.FindProperty(entryPath);
            if (freshAssembly == null || freshEntry == null) return;
            freshAssembly.stringValue = assemblyName;
            freshEntry.stringValue = typeName;
            so.ApplyModifiedProperties();
        }

        private static void ShowStringPickMenu(SerializedProperty prop, IReadOnlyList<string> candidates, bool includeNoneOption)
        {
            var menu = new GenericMenu();
            string serializedObjectPath = prop.propertyPath;
            SerializedObject so = prop.serializedObject;
            if (includeNoneOption)
            {
                menu.AddItem(new GUIContent("None (no override)"), string.IsNullOrEmpty(prop.stringValue),
                    () => SetSerializedString(so, serializedObjectPath, string.Empty));
            }

            for (int i = 0; i < candidates.Count; i++)
            {
                string value = candidates[i];
                menu.AddItem(new GUIContent(value), string.Equals(prop.stringValue, value, StringComparison.Ordinal),
                    () => SetSerializedString(so, serializedObjectPath, value));
            }

            if (candidates.Count == 0 && !includeNoneOption)
                menu.AddDisabledItem(new GUIContent("No enabled StreamingScene routes available"));

            menu.ShowAsContext();
        }

        private static void ShowAppendDependencyMenu(SerializedProperty stringProp, IReadOnlyList<string> candidates)
        {
            var existing = new HashSet<string>(GameBootstrapConfigValidator.ParseDependencies(stringProp.stringValue), StringComparer.Ordinal);
            var menu = new GenericMenu();
            string path = stringProp.propertyPath;
            SerializedObject so = stringProp.serializedObject;
            int availableCount = 0;
            for (int i = 0; i < candidates.Count; i++)
            {
                string candidate = candidates[i];
                if (existing.Contains(candidate)) continue;
                availableCount++;
                menu.AddItem(new GUIContent(candidate), false, () => AppendDependencyToSerializedString(so, path, candidate));
            }

            if (availableCount == 0)
                menu.AddDisabledItem(new GUIContent("No other entry IDs available to add"));

            menu.ShowAsContext();
        }

        private static void SetSerializedString(SerializedObject so, string propertyPath, string value)
        {
            so.Update();
            SerializedProperty fresh = so.FindProperty(propertyPath);
            if (fresh == null) return;
            fresh.stringValue = value;
            so.ApplyModifiedProperties();
        }

        private static void AppendDependencyToSerializedString(SerializedObject so, string propertyPath, string dependencyID)
        {
            so.Update();
            SerializedProperty fresh = so.FindProperty(propertyPath);
            if (fresh == null) return;
            var current = GameBootstrapConfigValidator.ParseDependencies(fresh.stringValue);
            if (current.Contains(dependencyID)) return;
            current.Add(dependencyID);
            fresh.stringValue = string.Join(", ", current.ToArray());
            so.ApplyModifiedProperties();
        }

        private static void AddLaunchStage(SerializedProperty stagesProp, GameLaunchStageKind kind)
        {
            int index = stagesProp.arraySize;
            stagesProp.InsertArrayElementAtIndex(index);
            SerializedProperty e = stagesProp.GetArrayElementAtIndex(index);
            e.FindPropertyRelative("kind").intValue = (int)kind;
            e.FindPropertyRelative("sceneID").stringValue = kind == GameLaunchStageKind.Splash ? GameSceneIDs.Splash : GameSceneIDs.Title;
            e.FindPropertyRelative("transitionStyle").intValue = kind == GameLaunchStageKind.Splash
                ? (int)SceneTransitionStyle.None
                : (int)SceneTransitionStyle.Default;
            e.FindPropertyRelative("isEnabled").boolValue = true;
        }

        private static void WriteDefaultLaunchStages(SerializedProperty stagesProp)
        {
            GameLaunchStageEntry[] defaults = GameSceneDefaults.CreateLaunchStages();
            stagesProp.arraySize = defaults.Length;
            for (int i = 0; i < defaults.Length; i++)
            {
                SerializedProperty e = stagesProp.GetArrayElementAtIndex(i);
                e.FindPropertyRelative("kind").intValue = (int)defaults[i].Kind;
                e.FindPropertyRelative("sceneID").stringValue = defaults[i].SceneID ?? string.Empty;
                e.FindPropertyRelative("transitionStyle").intValue = (int)defaults[i].TransitionStyle;
                e.FindPropertyRelative("isEnabled").boolValue = defaults[i].IsEnabled;
            }
        }

        private static void AddBlankSceneRoute(SerializedProperty routesProp)
        {
            int index = routesProp.arraySize;
            routesProp.InsertArrayElementAtIndex(index);
            SerializedProperty e = routesProp.GetArrayElementAtIndex(index);
            e.FindPropertyRelative("sceneID").stringValue = string.Empty;
            SerializedProperty scene = e.FindPropertyRelative("scene");
            scene.FindPropertyRelative("m_Location").stringValue = string.Empty;
            scene.FindPropertyRelative("m_GUID").stringValue = string.Empty;
            e.FindPropertyRelative("bucket").stringValue = string.Empty;
            e.FindPropertyRelative("tag").stringValue = string.Empty;
            e.FindPropertyRelative("owner").stringValue = string.Empty;
            e.FindPropertyRelative("transitionStyle").intValue = (int)SceneTransitionStyle.Default;
            e.FindPropertyRelative("isSubScene").boolValue = false;
            e.FindPropertyRelative("isEnabled").boolValue = true;
            e.FindPropertyRelative("subSceneIDs").arraySize = 0;
            e.FindPropertyRelative("preloadLocations").arraySize = 0;
        }

        private static void AddBlankFoundationEntry(SerializedProperty entriesProp)
        {
            int index = entriesProp.arraySize;
            entriesProp.InsertArrayElementAtIndex(index);
            SerializedProperty e = entriesProp.GetArrayElementAtIndex(index);
            e.FindPropertyRelative("entryID").stringValue = string.Empty;
            SerializedProperty prefab = e.FindPropertyRelative("prefab");
            prefab.FindPropertyRelative("m_Location").stringValue = string.Empty;
            prefab.FindPropertyRelative("m_GUID").stringValue = string.Empty;
            e.FindPropertyRelative("dependsOnIDs").stringValue = string.Empty;
            e.FindPropertyRelative("isEnabled").boolValue = true;
            e.FindPropertyRelative("required").boolValue = true;
            e.FindPropertyRelative("requiresCheat").boolValue = false;
        }

        private static void WriteDefaultSceneRoutes(SerializedProperty routesProp)
        {
            GameSceneRoute[] defaults = GameSceneDefaults.CreateSceneRoutes();
            routesProp.arraySize = defaults.Length;
            for (int i = 0; i < defaults.Length; i++)
            {
                GameSceneRoute route = defaults[i];
                SerializedProperty e = routesProp.GetArrayElementAtIndex(i);
                e.FindPropertyRelative("sceneID").stringValue = route.SceneID ?? string.Empty;
                string location = route.Scene.Location ?? string.Empty;
                SerializedProperty scene = e.FindPropertyRelative("scene");
                scene.FindPropertyRelative("m_Location").stringValue = location;
                scene.FindPropertyRelative("m_GUID").stringValue = AssetDatabase.AssetPathToGUID(location) ?? string.Empty;
                e.FindPropertyRelative("bucket").stringValue = string.IsNullOrWhiteSpace(route.Bucket) ? string.Empty : route.Bucket;
                e.FindPropertyRelative("tag").stringValue = route.Tag ?? string.Empty;
                e.FindPropertyRelative("owner").stringValue = string.Empty;
                e.FindPropertyRelative("transitionStyle").intValue = (int)route.TransitionStyle;
                e.FindPropertyRelative("isSubScene").boolValue = route.IsSubScene;
                e.FindPropertyRelative("isEnabled").boolValue = route.IsEnabled;

                SerializedProperty subIDs = e.FindPropertyRelative("subSceneIDs");
                subIDs.arraySize = route.SubSceneIDs.Count;
                for (int s = 0; s < route.SubSceneIDs.Count; s++)
                    subIDs.GetArrayElementAtIndex(s).stringValue = route.SubSceneIDs[s] ?? string.Empty;
                e.FindPropertyRelative("preloadLocations").arraySize = 0;
            }
        }

        private static void WriteDefaultFoundationEntries(SerializedProperty entriesProp)
        {
            GameFoundationEntry[] defaults = GameSceneDefaults.CreateFoundationEntries();
            entriesProp.arraySize = defaults.Length;
            for (int i = 0; i < defaults.Length; i++)
            {
                GameFoundationEntry entry = defaults[i];
                SerializedProperty e = entriesProp.GetArrayElementAtIndex(i);
                e.FindPropertyRelative("entryID").stringValue = entry.EntryID ?? string.Empty;
                string location = entry.Prefab.Location ?? string.Empty;
                SerializedProperty prefab = e.FindPropertyRelative("prefab");
                prefab.FindPropertyRelative("m_Location").stringValue = location;
                prefab.FindPropertyRelative("m_GUID").stringValue = AssetDatabase.AssetPathToGUID(location) ?? string.Empty;
                e.FindPropertyRelative("dependsOnIDs").stringValue = entry.DependsOnIDs ?? string.Empty;
                e.FindPropertyRelative("isEnabled").boolValue = entry.IsEnabled;
                e.FindPropertyRelative("required").boolValue = entry.Required;
                e.FindPropertyRelative("requiresCheat").boolValue = entry.RequiresCheat;
            }
        }

        private static void ApplyArrayAction(SerializedProperty arrayProp, int removeIndex, int moveFrom, int moveTo)
        {
            if (removeIndex >= 0 && removeIndex < arrayProp.arraySize)
            {
                arrayProp.DeleteArrayElementAtIndex(removeIndex);
                return;
            }

            if (moveFrom >= 0 && moveTo >= 0
                && moveFrom < arrayProp.arraySize && moveTo < arrayProp.arraySize
                && moveFrom != moveTo)
            {
                arrayProp.MoveArrayElement(moveFrom, moveTo);
            }
        }

        private static void DrawField(SerializedProperty prop, GUIContent label, bool includeChildren = true)
        {
            if (prop == null) return;
            GUIContent content = label ?? new GUIContent(prop.displayName);
            float height = EditorGUI.GetPropertyHeight(prop, content, includeChildren);
            Rect rect = EditorGUILayout.GetControlRect(false, height);
            EditorGUI.PropertyField(rect, prop, content, includeChildren);
        }

        private static void DrawFieldWithAction(
            SerializedProperty prop,
            GUIContent label,
            GUIContent buttonContent,
            bool buttonEnabled,
            float buttonWidth,
            Action onClick)
        {
            if (prop == null) return;
            float height = Mathf.Max(EditorGUIUtility.singleLineHeight, EditorGUI.GetPropertyHeight(prop, label, false));
            Rect row = EditorGUILayout.GetControlRect(false, height);
            float gap = 6f;
            float fieldWidth = Mathf.Max(48f, row.width - buttonWidth - gap);
            Rect fieldRect = new Rect(row.x, row.y, fieldWidth, height);
            Rect buttonRect = new Rect(fieldRect.xMax + gap, row.y, buttonWidth, height);

            EditorGUI.PropertyField(fieldRect, prop, label, false);
            using (new EditorGUI.DisabledScope(!buttonEnabled))
            {
                if (GUI.Button(buttonRect, buttonContent, EditorStyles.miniButton))
                    onClick?.Invoke();
            }
        }

        private static void DrawStatusLine(string label, string value, Color accentColor, string tooltip = null)
        {
            EnsureStatusStyles();
            GUIContent labelContent = new GUIContent(label ?? string.Empty, tooltip ?? string.Empty);
            GUIContent valueContent = new GUIContent(value ?? string.Empty, tooltip ?? string.Empty);

            Color textColor = EditorGUIUtility.isProSkin
                ? Color.Lerp(accentColor, Color.white, 0.42f)
                : Color.Lerp(accentColor, Color.black, 0.18f);
            s_statusValueRightStyle.normal.textColor = textColor;
            s_statusValueLeftStyle.normal.textColor = textColor;

            float lineH = EditorGUIUtility.singleLineHeight + 2f;
            float availableWidth = EditorGUIUtility.currentViewWidth - 78f;
            float labelWidth = EditorStyles.label.CalcSize(labelContent).x;
            float valueWidth = s_statusValueRightStyle.CalcSize(valueContent).x;
            bool stacked = availableWidth < labelWidth + valueWidth + 32f;

            Rect row = EditorGUILayout.GetControlRect(false, stacked ? lineH * 2f + 2f : lineH);
            const float markerSize = 8f;
            Rect markerRect = new Rect(row.x + 2f, row.y + (lineH - markerSize) * 0.5f, markerSize, markerSize);
            EditorGUI.DrawRect(markerRect, accentColor);

            float textX = markerRect.xMax + 7f;
            Rect labelRect = new Rect(textX, row.y, Mathf.Max(40f, row.xMax - textX), lineH);
            EditorGUI.LabelField(labelRect, labelContent, EditorStyles.label);

            if (!stacked)
            {
                float valueLeft = textX + labelWidth + 12f;
                Rect valueRect = new Rect(valueLeft, row.y, Mathf.Max(0f, row.xMax - valueLeft), lineH);
                EditorGUI.LabelField(valueRect, valueContent, s_statusValueRightStyle);
            }
            else
            {
                Rect valueRect = new Rect(textX, row.y + lineH + 2f, Mathf.Max(40f, row.xMax - textX), lineH);
                EditorGUI.LabelField(valueRect, valueContent, s_statusValueLeftStyle);
            }
            EditorGUILayout.Space(2f);
        }

        private void DrawCardFooter(int index, int count, Action onUp, Action onDown, Action onRemove)
        {
            EditorGUILayout.Space(4f);
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(index <= 0))
            {
                if (GUILayout.Button(new GUIContent("Move Up", "Move this entry one slot earlier."), EditorStyles.miniButton, GUILayout.Width(72f)))
                    onUp?.Invoke();
            }

            using (new EditorGUI.DisabledScope(index >= count - 1))
            {
                if (GUILayout.Button(new GUIContent("Move Down", "Move this entry one slot later."), EditorStyles.miniButton, GUILayout.Width(86f)))
                    onDown?.Invoke();
            }

            GUILayout.FlexibleSpace();
            if (GUILayout.Button(new GUIContent("Remove", "Remove this entry (Undo supported with Ctrl+Z)."), EditorStyles.miniButton, GUILayout.Width(68f)))
                onRemove?.Invoke();
            EditorGUILayout.EndHorizontal();
        }

        private void DrawIssues(List<BootstrapIssue> issues, BootstrapSection section, BootstrapItemGroup group, int itemIndex)
        {
            for (int i = 0; i < issues.Count; i++)
            {
                BootstrapIssue issue = issues[i];
                if (issue.Section != section || issue.ItemGroup != group) continue;
                if (group != BootstrapItemGroup.None && issue.ItemIndex != itemIndex) continue;
                if (group == BootstrapItemGroup.None && issue.ItemIndex >= 0) continue;

                Color color = issue.Severity == BootstrapIssueSeverity.Error
                    ? InspectorUiUtility.ErrorColor
                    : issue.Severity == BootstrapIssueSeverity.Warning
                        ? InspectorUiUtility.WarningColor
                        : InspectorUiUtility.SetupColor;
                InspectorUiUtility.DrawNotice(issue.Message, color);
            }
        }

        private static int CountEnabledLaunchStages(GameBootstrapConfigAnalysis analysis)
        {
            int count = 0;
            for (int i = 0; i < analysis.LaunchStages.Count; i++)
            {
                if (analysis.LaunchStages[i].IsEnabled) count++;
            }
            return count;
        }

        private static bool HasEnabledSplashStage(GameBootstrapConfigAnalysis analysis)
        {
            for (int i = 0; i < analysis.LaunchStages.Count; i++)
            {
                LaunchStageSnapshot stage = analysis.LaunchStages[i];
                if (stage.IsEnabled && stage.Kind == GameLaunchStageKind.Splash) return true;
            }
            return false;
        }

        private bool GetCardFoldout(string key)
        {
            return _cardFoldouts.TryGetValue(key, out bool value) ? value : _defaultCardExpanded;
        }

        private bool GetSubFoldout(string key)
        {
            return _subFoldouts.TryGetValue(key, out bool value) ? value : _defaultSubDetailExpanded;
        }

        private void SetAllFoldouts(bool expanded)
        {
            _showSceneFlow = expanded;
            _showTransition = expanded;
            _showFoundation = expanded;
            _showUIWindowOverrides = expanded;
            _showHotUpdateAndMemory = expanded;
            _showSceneRoutesList = expanded;
            _cardFoldouts.Clear();
            _subFoldouts.Clear();
            _defaultCardExpanded = expanded;
            _defaultSubDetailExpanded = expanded;
        }

        private static string ShortLocation(string location, string extension)
        {
            if (string.IsNullOrWhiteSpace(location)) return string.Empty;
            int slash = location.LastIndexOf('/');
            int backslash = location.LastIndexOf('\\');
            int cut = slash > backslash ? slash : backslash;
            string name = cut >= 0 && cut + 1 < location.Length ? location.Substring(cut + 1) : location;
            if (!string.IsNullOrEmpty(extension) && name.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                name = name.Substring(0, name.Length - extension.Length);
            return name;
        }

        private static void DrawSubsectionLabel(string label, bool addTopSpacing = true)
        {
            if (s_sectionTitleStyle == null)
                s_sectionTitleStyle = new GUIStyle(EditorStyles.miniBoldLabel);
            if (addTopSpacing) EditorGUILayout.Space(4f);
            EditorGUILayout.LabelField(label, s_sectionTitleStyle);
        }

        private static void EnsureStatusStyles()
        {
            if (s_statusValueRightStyle != null) return;
            s_statusValueRightStyle = new GUIStyle(EditorStyles.label)
            {
                alignment = TextAnchor.MiddleRight,
                fontStyle = FontStyle.Normal,
                clipping = TextClipping.Clip
            };
            s_statusValueLeftStyle = new GUIStyle(EditorStyles.label)
            {
                alignment = TextAnchor.MiddleLeft,
                fontStyle = FontStyle.Normal,
                clipping = TextClipping.Clip
            };
        }

        private static void EnsureFlowStyles()
        {
            if (s_flowNodeTitleStyle == null)
            {
                s_flowNodeTitleStyle = new GUIStyle(EditorStyles.boldLabel)
                {
                    fontSize = 11,
                    alignment = TextAnchor.MiddleLeft,
                    clipping = TextClipping.Clip
                };
            }

            if (s_flowNodeSubStyle == null)
            {
                s_flowNodeSubStyle = new GUIStyle(EditorStyles.miniLabel)
                {
                    fontSize = 10,
                    alignment = TextAnchor.MiddleLeft,
                    clipping = TextClipping.Clip
                };
            }
        }

        private static float ResolveLabelWidth()
        {
            float viewWidth = EditorGUIUtility.currentViewWidth;
            if (viewWidth < 320f) return 104f;
            if (viewWidth < 420f) return 132f;
            return 150f;
        }

        private static float ResolveCardLabelWidth()
        {
            return ResolveLabelWidth() - 8f;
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
