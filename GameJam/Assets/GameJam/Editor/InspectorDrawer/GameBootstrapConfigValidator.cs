using System;
using System.Collections.Generic;
using System.Reflection;
using CycloneGames.AssetManagement.Editor;
using GameJam.AOT;
using GameJam.Bridge;
using UnityEditor;
using UnityEditor.AddressableAssets;

namespace GameJam.EditorTools
{
    internal enum BootstrapSection
    {
        SceneFlow,
        Transition,
        Foundation,
        UIWindowOverrides,
        HotUpdateAndMemory
    }

    internal enum BootstrapItemGroup
    {
        None = 0,
        SceneRoute = 1,
        FoundationEntry = 2,
        WindowOverride = 3,
        LaunchStage = 4
    }

    internal enum BootstrapIssueSeverity
    {
        Info = 0,
        Warning = 1,
        Error = 2
    }

    internal enum HotUpdateEntryCheckStatus
    {
        ValidLoaded = 0,
        AssemblyNotLoaded = 1,
        Invalid = 2
    }

    internal readonly struct HotUpdateEntryInspection
    {
        internal HotUpdateEntryInspection(HotUpdateEntryCheckStatus status, string message)
        {
            Status = status;
            Message = message ?? string.Empty;
        }

        internal HotUpdateEntryCheckStatus Status { get; }
        internal string Message { get; }
    }

    internal readonly struct BootstrapIssue
    {
        internal BootstrapIssue(
            BootstrapSection section,
            BootstrapIssueSeverity severity,
            string message,
            BootstrapItemGroup itemGroup = BootstrapItemGroup.None,
            int itemIndex = -1)
        {
            Section = section;
            Severity = severity;
            Message = message ?? string.Empty;
            ItemGroup = itemGroup;
            ItemIndex = itemIndex;
        }

        internal BootstrapSection Section { get; }
        internal BootstrapIssueSeverity Severity { get; }
        internal string Message { get; }
        internal BootstrapItemGroup ItemGroup { get; }
        internal int ItemIndex { get; }
    }

    internal sealed class RouteSnapshot
    {
        internal string SceneID = string.Empty;
        internal string SceneLocation = string.Empty;
        internal string SceneGUID = string.Empty;
        internal bool IsSubScene;
        internal bool IsEnabled;
        internal List<string> SubSceneIDs = new List<string>();
    }

    internal sealed class LaunchStageSnapshot
    {
        internal GameLaunchStageKind Kind;
        internal string SceneID = string.Empty;
        internal SceneTransitionStyle TransitionStyle;
        internal bool IsEnabled;
    }

    internal sealed class FoundationSnapshot
    {
        internal string EntryID = string.Empty;
        internal string PrefabLocation = string.Empty;
        internal string DependsOnIDs = string.Empty;
        internal bool IsEnabled;
        internal bool Required;
        internal bool RequiresCheat;
        internal bool IsSortActive;
    }

    internal sealed class GameBootstrapConfigAnalysis
    {
        internal readonly List<BootstrapIssue> Issues = new List<BootstrapIssue>();
        internal readonly List<RouteSnapshot> Routes = new List<RouteSnapshot>();
        internal readonly List<LaunchStageSnapshot> LaunchStages = new List<LaunchStageSnapshot>();
        internal readonly List<string> EnabledMainRouteIDs = new List<string>();
        internal readonly List<string> EnabledSubRouteIDs = new List<string>();
        internal readonly List<string> FoundationEntryIDs = new List<string>();
        internal readonly List<FoundationSnapshot> FoundationSnapshots = new List<FoundationSnapshot>();
        internal readonly Dictionary<string, List<string>> SubSceneParents = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        internal bool CheatDefineInEditor;
        internal int ErrorCount;
        internal int WarningCount;

        internal int CountSectionIssues(BootstrapSection section, BootstrapIssueSeverity severity)
        {
            int count = 0;
            for (int i = 0; i < Issues.Count; i++)
            {
                BootstrapIssue issue = Issues[i];
                if (issue.Section == section && issue.Severity == severity)
                    count++;
            }
            return count;
        }

        internal int CountItemIssues(BootstrapItemGroup group, int itemIndex, BootstrapIssueSeverity minimumSeverity)
        {
            int count = 0;
            for (int i = 0; i < Issues.Count; i++)
            {
                BootstrapIssue issue = Issues[i];
                if (issue.ItemGroup == group && issue.ItemIndex == itemIndex && issue.Severity >= minimumSeverity)
                    count++;
            }
            return count;
        }

        internal string GetSubSceneParentsSummary(string sceneID)
        {
            if (string.IsNullOrEmpty(sceneID) || !SubSceneParents.TryGetValue(sceneID, out List<string> parents) || parents.Count == 0)
                return string.Empty;
            return string.Join(", ", parents.ToArray());
        }

        internal void Add(BootstrapIssue issue)
        {
            Issues.Add(issue);
            if (issue.Severity == BootstrapIssueSeverity.Error) ErrorCount++;
            else if (issue.Severity == BootstrapIssueSeverity.Warning) WarningCount++;
        }
    }

    /// <summary>
    /// Read-only validation over the current SerializedObject values (including unsaved edits).
    /// Mirrors GameSceneCatalog, GameLaunchPipeline, and GameFoundationHost startup rules; never mutates the asset.
    /// </summary>
    internal static class GameBootstrapConfigValidator
    {
        internal static GameBootstrapConfigAnalysis Analyze(SerializedObject serializedObject)
        {
            if (serializedObject == null) throw new ArgumentNullException(nameof(serializedObject));

            var result = new GameBootstrapConfigAnalysis();
#if ENABLE_CHEAT
            result.CheatDefineInEditor = true;
#else
            result.CheatDefineInEditor = false;
#endif

            ReadRoutes(serializedObject, result);
            ReadLaunchStages(serializedObject, result);

            var enabledByID = new Dictionary<string, RouteSnapshot>(StringComparer.Ordinal);
            foreach (RouteSnapshot route in result.Routes)
            {
                if (!route.IsEnabled) continue;
                if (enabledByID.ContainsKey(route.SceneID)) continue; // Duplicate already reported above.
                enabledByID[route.SceneID] = route;
                if (route.IsSubScene) result.EnabledSubRouteIDs.Add(route.SceneID);
                else result.EnabledMainRouteIDs.Add(route.SceneID);
            }

            ValidateSubSceneReferences(result, enabledByID);
            ValidateLaunchPipeline(serializedObject, result, enabledByID);
            ValidateTransitions(serializedObject, result);
            ValidateFoundations(serializedObject, result);
            ValidateWindowOverrides(serializedObject, result);
            ValidateHotUpdate(serializedObject, result);
            return result;
        }

        private static void ReadRoutes(SerializedObject serializedObject, GameBootstrapConfigAnalysis result)
        {
            SerializedProperty routesProp = serializedObject.FindProperty("sceneRoutes");
            if (routesProp == null || !routesProp.isArray) return;

            if (routesProp.arraySize == 0)
            {
                result.Add(new BootstrapIssue(BootstrapSection.SceneFlow, BootstrapIssueSeverity.Error,
                    "Scene Routes is empty. GameSceneCatalog throws at startup when sceneRoutes defines no routes."));
            }

            var seenIDs = new HashSet<string>(StringComparer.Ordinal);
            var guidOwners = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < routesProp.arraySize; i++)
            {
                SerializedProperty element = routesProp.GetArrayElementAtIndex(i);
                SerializedProperty sceneProp = element.FindPropertyRelative("scene");
                var snapshot = new RouteSnapshot
                {
                    SceneID = GetString(element.FindPropertyRelative("sceneID")),
                    SceneLocation = sceneProp != null ? GetString(sceneProp.FindPropertyRelative("m_Location")) : string.Empty,
                    SceneGUID = sceneProp != null ? GetString(sceneProp.FindPropertyRelative("m_GUID")) : string.Empty,
                    IsSubScene = GetBool(element.FindPropertyRelative("isSubScene")),
                    IsEnabled = GetBool(element.FindPropertyRelative("isEnabled"))
                };

                SerializedProperty subIDs = element.FindPropertyRelative("subSceneIDs");
                if (subIDs != null && subIDs.isArray)
                {
                    for (int s = 0; s < subIDs.arraySize; s++)
                        snapshot.SubSceneIDs.Add(subIDs.GetArrayElementAtIndex(s).stringValue ?? string.Empty);
                }

                result.Routes.Add(snapshot);
                string displayID = string.IsNullOrWhiteSpace(snapshot.SceneID) ? $"#{i + 1}" : snapshot.SceneID;

                if (string.IsNullOrWhiteSpace(snapshot.SceneID))
                {
                    result.Add(Error(BootstrapSection.SceneFlow, BootstrapItemGroup.SceneRoute, i,
                        $"Route {displayID} has an empty Scene ID. GameSceneCatalog rejects empty route IDs at startup."));
                }
                else if (!seenIDs.Add(snapshot.SceneID))
                {
                    result.Add(Error(BootstrapSection.SceneFlow, BootstrapItemGroup.SceneRoute, i,
                        $"Duplicate Scene ID '{snapshot.SceneID}' in sceneRoutes. GameSceneCatalog throws on duplicate route IDs at startup."));
                }

                if (string.IsNullOrWhiteSpace(snapshot.SceneLocation))
                {
                    result.Add(Error(BootstrapSection.SceneFlow, BootstrapItemGroup.SceneRoute, i,
                        $"Route '{displayID}' has an empty Scene Runtime Location (SceneRef.Location). Runtime loads scenes via Scene.Location."));
                }
                else if (snapshot.SceneLocation.StartsWith("Assets/", StringComparison.Ordinal)
                         && string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(snapshot.SceneLocation)))
                {
                    result.Add(Error(BootstrapSection.SceneFlow, BootstrapItemGroup.SceneRoute, i,
                        $"Route '{displayID}' Runtime Location '{snapshot.SceneLocation}' is an asset path, but no asset exists at that path."));
                }

                if (!string.IsNullOrWhiteSpace(snapshot.SceneGUID) && snapshot.IsEnabled
                    && string.IsNullOrWhiteSpace(ResolveAddressableAddress(snapshot.SceneGUID)))
                {
                    string scenePath = AssetDatabase.GUIDToAssetPath(snapshot.SceneGUID);
                    result.Add(new BootstrapIssue(BootstrapSection.SceneFlow, BootstrapIssueSeverity.Warning,
                        $"Route '{displayID}' Scene asset '{scenePath}' is not registered in any Addressables entry or folder. Runtime Location falls back to asset path, but Addressables scene loading requires adding this scene (or its parent folder) to an Addressables group.",
                        BootstrapItemGroup.SceneRoute, i));
                }

                if (!string.IsNullOrWhiteSpace(snapshot.SceneGUID) && !string.IsNullOrWhiteSpace(snapshot.SceneLocation)
                    && snapshot.SceneLocation.StartsWith("Assets/", StringComparison.Ordinal))
                {
                    string locationGuid = AssetDatabase.AssetPathToGUID(snapshot.SceneLocation);
                    if (!string.IsNullOrEmpty(locationGuid) && !string.Equals(locationGuid, snapshot.SceneGUID, StringComparison.OrdinalIgnoreCase))
                    {
                        result.Add(new BootstrapIssue(BootstrapSection.SceneFlow, BootstrapIssueSeverity.Warning,
                            $"Route '{displayID}' Runtime Location points to a different asset than the Scene object selected above (paths out of sync).",
                            BootstrapItemGroup.SceneRoute, i));
                    }
                }

                if (snapshot.IsEnabled && !string.IsNullOrWhiteSpace(snapshot.SceneGUID))
                {
                    if (guidOwners.TryGetValue(snapshot.SceneGUID, out string firstOwner))
                    {
                        result.Add(new BootstrapIssue(BootstrapSection.SceneFlow, BootstrapIssueSeverity.Warning,
                            $"Route '{displayID}' references the same Scene asset as route '{firstOwner}' (same GUID). Two enabled Scene IDs mapping to one scene asset can confuse SceneFlow tracking.",
                            BootstrapItemGroup.SceneRoute, i));
                    }
                    else
                    {
                        guidOwners[snapshot.SceneGUID] = snapshot.SceneID;
                    }
                }

                var seenSubIDs = new HashSet<string>(StringComparer.Ordinal);
                foreach (string subID in snapshot.SubSceneIDs)
                {
                    if (!string.IsNullOrWhiteSpace(subID) && !seenSubIDs.Add(subID))
                    {
                        result.Add(new BootstrapIssue(BootstrapSection.SceneFlow, BootstrapIssueSeverity.Warning,
                            $"Route '{displayID}' lists SubScene '{subID}' more than once.",
                            BootstrapItemGroup.SceneRoute, i));
                    }
                }

                SerializedProperty preloadProp = element.FindPropertyRelative("preloadLocations");
                if (preloadProp != null && preloadProp.isArray)
                {
                    for (int p = 0; p < preloadProp.arraySize; p++)
                    {
                        if (string.IsNullOrWhiteSpace(preloadProp.GetArrayElementAtIndex(p).stringValue))
                        {
                            result.Add(new BootstrapIssue(BootstrapSection.SceneFlow, BootstrapIssueSeverity.Warning,
                                $"Route '{displayID}' Preload Locations entry #{p + 1} is empty and has no asset address to load.",
                                BootstrapItemGroup.SceneRoute, i));
                        }
                    }
                }
            }
        }

        private static void ReadLaunchStages(SerializedObject serializedObject, GameBootstrapConfigAnalysis result)
        {
            SerializedProperty stagesProp = serializedObject.FindProperty("launchStages");
            if (stagesProp == null || !stagesProp.isArray) return;

            for (int i = 0; i < stagesProp.arraySize; i++)
            {
                SerializedProperty e = stagesProp.GetArrayElementAtIndex(i);
                result.LaunchStages.Add(new LaunchStageSnapshot
                {
                    Kind = (GameLaunchStageKind)GetInt(e.FindPropertyRelative("kind")),
                    SceneID = GetString(e.FindPropertyRelative("sceneID")),
                    TransitionStyle = (SceneTransitionStyle)GetInt(e.FindPropertyRelative("transitionStyle")),
                    IsEnabled = GetBool(e.FindPropertyRelative("isEnabled"))
                });
            }
        }

        private static void ValidateSubSceneReferences(
            GameBootstrapConfigAnalysis result,
            Dictionary<string, RouteSnapshot> enabledByID)
        {
            foreach (RouteSnapshot route in result.Routes)
            {
                if (!route.IsEnabled) continue;
                int index = IndexOfRoute(result, route);
                foreach (string rawSubID in route.SubSceneIDs)
                {
                    string subID = rawSubID ?? string.Empty;
                    if (string.Equals(subID, route.SceneID, StringComparison.Ordinal))
                    {
                        result.Add(Error(BootstrapSection.SceneFlow, BootstrapItemGroup.SceneRoute, index,
                            $"Route '{route.SceneID}' cannot list itself as a SubScene."));
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(subID) || !enabledByID.TryGetValue(subID, out RouteSnapshot sub))
                    {
                        result.Add(Error(BootstrapSection.SceneFlow, BootstrapItemGroup.SceneRoute, index,
                            $"Route '{route.SceneID}' references SubScene '{subID}', which is missing or disabled in Scene Routes."));
                        continue;
                    }

                    if (!sub.IsSubScene)
                    {
                        result.Add(Error(BootstrapSection.SceneFlow, BootstrapItemGroup.SceneRoute, index,
                            $"Route '{route.SceneID}' lists '{subID}' as a SubScene, but '{subID}' has Is SubScene = false (StreamingScene)."));
                        continue;
                    }

                    if (!route.IsSubScene)
                    {
                        if (!result.SubSceneParents.TryGetValue(subID, out List<string> parents))
                        {
                            parents = new List<string>();
                            result.SubSceneParents[subID] = parents;
                        }
                        if (!parents.Contains(route.SceneID)) parents.Add(route.SceneID);
                    }
                }
            }
        }

        private static int IndexOfRoute(GameBootstrapConfigAnalysis result, RouteSnapshot target)
        {
            for (int i = 0; i < result.Routes.Count; i++)
            {
                if (ReferenceEquals(result.Routes[i], target)) return i;
            }
            return -1;
        }

        private static void ValidateLaunchPipeline(
            SerializedObject serializedObject,
            GameBootstrapConfigAnalysis result,
            Dictionary<string, RouteSnapshot> enabledByID)
        {
            string titleID = GetString(serializedObject.FindProperty("titleSceneID"));
            string gameplayID = GetString(serializedObject.FindProperty("gameplaySceneID"));
            var mainIDs = new HashSet<string>(result.EnabledMainRouteIDs, StringComparer.Ordinal);

            if (string.IsNullOrWhiteSpace(titleID) || !mainIDs.Contains(titleID))
            {
                result.Add(new BootstrapIssue(BootstrapSection.SceneFlow, BootstrapIssueSeverity.Error,
                    $"Title Scene ID '{titleID}' must be an enabled StreamingScene route (Is SubScene = false) in Scene Routes. GameFlowService uses it for failure recovery and ReturnToTitleAsync."));
            }

            if (string.IsNullOrWhiteSpace(gameplayID) || !mainIDs.Contains(gameplayID))
            {
                result.Add(new BootstrapIssue(BootstrapSection.SceneFlow, BootstrapIssueSeverity.Warning,
                    $"Gameplay Scene ID '{gameplayID}' is not an enabled StreamingScene route. StartGameAsync will fail until this points to a valid route."));
            }

            if (result.LaunchStages.Count == 0)
            {
                result.Add(new BootstrapIssue(BootstrapSection.SceneFlow, BootstrapIssueSeverity.Error,
                    "Launch Stages is empty: GameApplication.CreateLaunchStages throws at startup when no launch stages are configured."));
                return;
            }

            int enabledStageCount = 0;
            GameLaunchStageKind lastEnabledKind = default;
            for (int i = 0; i < result.LaunchStages.Count; i++)
            {
                LaunchStageSnapshot stage = result.LaunchStages[i];
                if (stage.IsEnabled)
                {
                    enabledStageCount++;
                    lastEnabledKind = stage.Kind;
                }

                if (string.IsNullOrWhiteSpace(stage.SceneID))
                {
                    result.Add(Error(BootstrapSection.SceneFlow, BootstrapItemGroup.LaunchStage, i,
                        $"Launch stage #{i + 1} ({stage.Kind}) has an empty Scene ID. GameApplication.CreateLaunchStages rejects empty IDs."));
                    continue;
                }

                if (!enabledByID.TryGetValue(stage.SceneID, out RouteSnapshot target))
                {
                    result.Add(Error(BootstrapSection.SceneFlow, BootstrapItemGroup.LaunchStage, i,
                        $"Launch stage #{i + 1} ({stage.Kind}) targets '{stage.SceneID}', which is missing or disabled in Scene Routes."));
                }
                else if (target.IsSubScene)
                {
                    result.Add(Error(BootstrapSection.SceneFlow, BootstrapItemGroup.LaunchStage, i,
                        $"Launch stage #{i + 1} ({stage.Kind}) targets '{stage.SceneID}', which is a SubScene route. Launch stages can only switch to StreamingScene routes (Is SubScene = false)."));
                }

                if (stage.Kind == GameLaunchStageKind.Splash
                    && (string.Equals(stage.SceneID, titleID, StringComparison.Ordinal)
                        || string.Equals(stage.SceneID, gameplayID, StringComparison.Ordinal)))
                {
                    result.Add(new BootstrapIssue(BootstrapSection.SceneFlow, BootstrapIssueSeverity.Warning,
                        $"Splash stage #{i + 1} uses '{stage.SceneID}', which is also the Title or Gameplay Scene ID. Built-in Title/Gameplay lifecycle registration takes priority, so Splash presentation (duration / skip) will not run.",
                        BootstrapItemGroup.LaunchStage, i));
                }
            }

            if (enabledStageCount == 0)
            {
                result.Add(new BootstrapIssue(BootstrapSection.SceneFlow, BootstrapIssueSeverity.Error,
                    "Every Launch Stage has Is Enabled = false: all stages are skipped and startup never switches into a game scene."));
            }
            else if (lastEnabledKind == GameLaunchStageKind.Splash)
            {
                result.Add(new BootstrapIssue(BootstrapSection.SceneFlow, BootstrapIssueSeverity.Warning,
                    "The last enabled launch stage is a Splash stage. After Splash presentation ends, the pipeline completes and the game stays on that scene without switching to Title."));
            }
        }

        private static void ValidateTransitions(SerializedObject serializedObject, GameBootstrapConfigAnalysis result)
        {
            string simpleLocation = ReadAssetRefLocation(serializedObject.FindProperty("simpleTransitionPrefab"));
            string gridWipeLocation = ReadAssetRefLocation(serializedObject.FindProperty("gridWipeTransitionPrefab"));

            if (string.IsNullOrWhiteSpace(simpleLocation))
            {
                result.Add(Error(BootstrapSection.Transition, BootstrapItemGroup.None, -1,
                    "Simple Transition Prefab Runtime Location is empty. AssetRef.IsValid is false and transition initialization will fail."));
            }

            if (string.IsNullOrWhiteSpace(gridWipeLocation))
            {
                result.Add(Error(BootstrapSection.Transition, BootstrapItemGroup.None, -1,
                    "GridWipe Transition Prefab Runtime Location is empty. AssetRef.IsValid is false and transition initialization will fail."));
            }

            int sortingOrder = GetInt(serializedObject.FindProperty("transitionSortingOrder"));
            if (sortingOrder <= 0)
            {
                result.Add(new BootstrapIssue(BootstrapSection.Transition, BootstrapIssueSeverity.Warning,
                    $"Transition Sorting Order ({sortingOrder}) must be > 0 to stay above the business UI Canvas (sortingOrder 0). Recommended default: {GameBootstrapConfig.DefaultTransitionSortingOrder}."));
            }
            else if (sortingOrder >= GameBootstrapConfig.MaxTransitionSortingOrderExclusive)
            {
                result.Add(new BootstrapIssue(BootstrapSection.Transition, BootstrapIssueSeverity.Warning,
                    $"Transition Sorting Order ({sortingOrder}) is >= {GameBootstrapConfig.MaxTransitionSortingOrderExclusive} and can cover debug consoles (IngameDebugConsole 10000, DebugSheetCanvas 10001) during loading stalls."));
            }
        }

        private static void ValidateFoundations(SerializedObject serializedObject, GameBootstrapConfigAnalysis result)
        {
            SerializedProperty arrayProp = serializedObject.FindProperty("foundationEntries");
            if (arrayProp == null || !arrayProp.isArray) return;

            for (int i = 0; i < arrayProp.arraySize; i++)
            {
                SerializedProperty e = arrayProp.GetArrayElementAtIndex(i);
                var snapshot = new FoundationSnapshot
                {
                    EntryID = GetString(e.FindPropertyRelative("entryID")),
                    PrefabLocation = ReadAssetRefLocation(e.FindPropertyRelative("prefab")),
                    DependsOnIDs = GetString(e.FindPropertyRelative("dependsOnIDs")),
                    IsEnabled = GetBool(e.FindPropertyRelative("isEnabled")),
                    Required = GetBool(e.FindPropertyRelative("required")),
                    RequiresCheat = GetBool(e.FindPropertyRelative("requiresCheat"))
                };
                snapshot.IsSortActive = snapshot.IsEnabled
                    && (!snapshot.RequiresCheat || result.CheatDefineInEditor)
                    && !string.IsNullOrWhiteSpace(snapshot.EntryID);
                result.FoundationSnapshots.Add(snapshot);
                if (!string.IsNullOrWhiteSpace(snapshot.EntryID) && !result.FoundationEntryIDs.Contains(snapshot.EntryID))
                    result.FoundationEntryIDs.Add(snapshot.EntryID);
            }

            var byID = new Dictionary<string, FoundationSnapshot>(StringComparer.Ordinal);
            var firstIndexByID = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < result.FoundationSnapshots.Count; i++)
            {
                FoundationSnapshot entry = result.FoundationSnapshots[i];
                if (!entry.IsSortActive) continue;
                if (byID.ContainsKey(entry.EntryID))
                {
                    result.Add(Error(BootstrapSection.Foundation, BootstrapItemGroup.FoundationEntry, i,
                        $"Duplicate active foundation Entry ID '{entry.EntryID}'. TopologicalSort throws on duplicate active IDs."));
                }
                else
                {
                    byID.Add(entry.EntryID, entry);
                    firstIndexByID.Add(entry.EntryID, i);
                }
            }

            var done = new HashSet<string>(StringComparer.Ordinal);
            var visiting = new HashSet<string>(StringComparer.Ordinal);
            var reportedCycleNodes = new HashSet<string>(StringComparer.Ordinal);
            foreach (FoundationSnapshot entry in result.FoundationSnapshots)
            {
                if (entry.IsSortActive) Visit(entry.EntryID);
            }

            void Visit(string id)
            {
                if (done.Contains(id)) return;
                if (!byID.TryGetValue(id, out FoundationSnapshot current)) return;
                if (!visiting.Add(id))
                {
                    if (reportedCycleNodes.Add(id))
                    {
                        int index = firstIndexByID.TryGetValue(id, out int found) ? found : -1;
                        result.Add(Error(BootstrapSection.Foundation, BootstrapItemGroup.FoundationEntry, index,
                            $"Cyclic dependency in foundation entries involving '{id}' ({current.DependsOnIDs})."));
                    }
                    return;
                }

                foreach (string dep in ParseDependencies(current.DependsOnIDs))
                    Visit(dep);

                visiting.Remove(id);
                done.Add(id);
            }

            for (int i = 0; i < result.FoundationSnapshots.Count; i++)
            {
                FoundationSnapshot entry = result.FoundationSnapshots[i];
                if (string.IsNullOrWhiteSpace(entry.EntryID) && entry.IsEnabled)
                {
                    result.Add(new BootstrapIssue(BootstrapSection.Foundation, BootstrapIssueSeverity.Warning,
                        $"Foundation entry #{i + 1} has an empty Entry ID and is silently skipped by GameFoundationHost.",
                        BootstrapItemGroup.FoundationEntry, i));
                    continue;
                }

                if (!entry.IsEnabled || (entry.RequiresCheat && !result.CheatDefineInEditor))
                    continue;

                if (string.IsNullOrWhiteSpace(entry.PrefabLocation))
                {
                    BootstrapIssueSeverity severity = entry.Required
                        ? BootstrapIssueSeverity.Error
                        : BootstrapIssueSeverity.Warning;
                    string effect = entry.Required
                        ? "Startup fails because Required is enabled."
                        : "This optional entry will be skipped at runtime.";
                    result.Add(new BootstrapIssue(BootstrapSection.Foundation, severity,
                        $"Prefab Runtime Location is empty. {effect}", BootstrapItemGroup.FoundationEntry, i));
                }

                foreach (string dep in ParseDependencies(entry.DependsOnIDs))
                {
                    if (byID.ContainsKey(dep)) continue;
                    string depState = DescribeMissingDependency(dep, result.FoundationSnapshots);
                    string effect = entry.Required
                        ? "Boot fails when a Required dependency is unavailable."
                        : "This optional entry will be skipped when its dependency is unavailable.";
                    result.Add(new BootstrapIssue(BootstrapSection.Foundation,
                        entry.Required ? BootstrapIssueSeverity.Error : BootstrapIssueSeverity.Warning,
                        $"Dependency '{dep}' {depState}. {effect}", BootstrapItemGroup.FoundationEntry, i));
                }
            }
        }

        private static string DescribeMissingDependency(string dep, List<FoundationSnapshot> entries)
        {
            foreach (FoundationSnapshot candidate in entries)
            {
                if (!string.Equals(candidate.EntryID, dep, StringComparison.Ordinal)) continue;
                if (candidate.RequiresCheat) return "is gated by Requires Cheat, and ENABLE_CHEAT is not defined in the Editor";
                if (!candidate.IsEnabled) return "is present in the list but disabled (Is Enabled = false)";
                return "is unavailable";
            }
            return "is not defined in foundationEntries";
        }

        private static void ValidateWindowOverrides(SerializedObject serializedObject, GameBootstrapConfigAnalysis result)
        {
            SerializedProperty arrayProp = serializedObject.FindProperty("uiWindowLocationOverrides");
            if (arrayProp == null || !arrayProp.isArray) return;

            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            var rows = new List<string[]>(arrayProp.arraySize);
            for (int i = 0; i < arrayProp.arraySize; i++)
            {
                SerializedProperty e = arrayProp.GetArrayElementAtIndex(i);
                string windowID = GetString(e.FindPropertyRelative("windowID")) ?? string.Empty;
                string location = GetString(e.FindPropertyRelative("configurationLocation")) ?? string.Empty;
                rows.Add(new[] { windowID, location });
                if (!string.IsNullOrWhiteSpace(windowID))
                    counts[windowID] = counts.TryGetValue(windowID, out int c) ? c + 1 : 1;
            }

            for (int i = 0; i < rows.Count; i++)
            {
                string windowID = rows[i][0];
                string location = rows[i][1];
                if (string.IsNullOrWhiteSpace(windowID) || string.IsNullOrWhiteSpace(location))
                {
                    result.Add(new BootstrapIssue(BootstrapSection.UIWindowOverrides, BootstrapIssueSeverity.Warning,
                        $"Override #{i + 1} has an empty Window ID or Configuration Location and will be ignored by GameUIConfigurationPathBuilder.",
                        BootstrapItemGroup.WindowOverride, i));
                }
                else if (counts.TryGetValue(windowID, out int count) && count > 1)
                {
                    result.Add(new BootstrapIssue(BootstrapSection.UIWindowOverrides, BootstrapIssueSeverity.Warning,
                        $"Duplicate Window ID '{windowID}': only the last entry in the array takes effect.",
                        BootstrapItemGroup.WindowOverride, i));
                }
            }
        }

        private static void ValidateHotUpdate(SerializedObject serializedObject, GameBootstrapConfigAnalysis result)
        {
            string assemblyName = GetString(serializedObject.FindProperty("hotUpdateAssemblyName"));
            string typeName = GetString(serializedObject.FindProperty("hotUpdateEntryTypeName"));

            if (string.IsNullOrWhiteSpace(assemblyName))
            {
                result.Add(Error(BootstrapSection.HotUpdateAndMemory, BootstrapItemGroup.None, -1,
                    "Hot Update Assembly Name must not be empty: IHotUpdateAssemblyLoader requires a non-empty assembly name."));
            }

            if (string.IsNullOrWhiteSpace(typeName))
            {
                result.Add(Error(BootstrapSection.HotUpdateAndMemory, BootstrapItemGroup.None, -1,
                    "Hot Update Entry Type Name must not be empty: GameBootstrap resolves this full type name via Assembly.GetType."));
            }

            HotUpdateEntryInspection inspection = InspectHotUpdateEntry(assemblyName, typeName);
            if (inspection.Status == HotUpdateEntryCheckStatus.Invalid)
            {
                result.Add(Error(BootstrapSection.HotUpdateAndMemory, BootstrapItemGroup.None, -1, inspection.Message));
            }
        }

        /// <summary>
        /// Mirrors GameBootstrap.CreateApplicationAsync against assemblies already loaded in the Editor domain.
        /// Assemblies not yet loaded (for example HybridCLR byte-loaded DLLs) return AssemblyNotLoaded without an error.
        /// </summary>
        internal static HotUpdateEntryInspection InspectHotUpdateEntry(string assemblyName, string typeName)
        {
            if (string.IsNullOrWhiteSpace(assemblyName) || string.IsNullOrWhiteSpace(typeName))
                return new HotUpdateEntryInspection(HotUpdateEntryCheckStatus.Invalid, string.Empty);

            Assembly matchedAssembly = null;
            try
            {
                Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < loaded.Length; i++)
                {
                    string name = loaded[i].GetName().Name;
                    if (string.Equals(name, assemblyName, StringComparison.Ordinal))
                    {
                        matchedAssembly = loaded[i];
                        break;
                    }
                }
            }
            catch
            {
                return new HotUpdateEntryInspection(HotUpdateEntryCheckStatus.AssemblyNotLoaded, string.Empty);
            }

            if (matchedAssembly == null)
                return new HotUpdateEntryInspection(HotUpdateEntryCheckStatus.AssemblyNotLoaded, string.Empty);

            Type entryType;
            try
            {
                // Matches GameBootstrap: GetType(name, throwOnError: false, ignoreCase: false).
                entryType = matchedAssembly.GetType(typeName, false, false);
            }
            catch (Exception exception)
            {
                return new HotUpdateEntryInspection(HotUpdateEntryCheckStatus.Invalid,
                    $"Failed to resolve entry type '{typeName}' in '{assemblyName}': {exception.Message}");
            }

            if (entryType == null)
            {
                return new HotUpdateEntryInspection(HotUpdateEntryCheckStatus.Invalid,
                    $"Entry type '{typeName}' was not found inside loaded assembly '{assemblyName}' (full namespace and exact case required).");
            }

            if (!typeof(IGameApplication).IsAssignableFrom(entryType))
            {
                return new HotUpdateEntryInspection(HotUpdateEntryCheckStatus.Invalid,
                    $"Entry type '{typeName}' in '{assemblyName}' does not implement GameJam.Bridge.IGameApplication.");
            }

            if (entryType.IsAbstract || entryType.IsInterface || entryType.GetConstructor(Type.EmptyTypes) == null)
            {
                return new HotUpdateEntryInspection(HotUpdateEntryCheckStatus.Invalid,
                    $"Entry type '{typeName}' must be concrete with a public parameterless constructor (Activator.CreateInstance is used at startup).");
            }

            return new HotUpdateEntryInspection(HotUpdateEntryCheckStatus.ValidLoaded,
                "Type exists and implements IGameApplication with a public parameterless constructor.");
        }

        internal static List<string> ParseDependencies(string raw)
        {
            var list = new List<string>();
            if (string.IsNullOrWhiteSpace(raw)) return list;
            string[] parts = raw.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string trimmed = parts[i].Trim();
                if (trimmed.Length > 0 && !list.Contains(trimmed)) list.Add(trimmed);
            }
            return list;
        }

        private static BootstrapIssue Error(BootstrapSection section, BootstrapItemGroup group, int itemIndex, string message)
        {
            return new BootstrapIssue(section, BootstrapIssueSeverity.Error, message, group, itemIndex);
        }

        private static string GetString(SerializedProperty prop) => prop != null ? prop.stringValue ?? string.Empty : string.Empty;
        private static bool GetBool(SerializedProperty prop) => prop != null && prop.boolValue;
        private static int GetInt(SerializedProperty prop) => prop != null ? prop.intValue : 0;

        private static string ReadAssetRefLocation(SerializedProperty assetRefProp)
        {
            return assetRefProp != null ? GetString(assetRefProp.FindPropertyRelative("m_Location")) : string.Empty;
        }

        private static string ResolveAddressableAddress(string guid)
        {
            try
            {
                var settings = AddressableAssetSettingsDefaultObject.Settings;
                if (settings != null)
                {
                    // includeImplicit: true resolves entries inside nested subfolders of folder entries.
                    var entry = settings.FindAssetEntry(guid, true);
                    if (entry != null && !string.IsNullOrWhiteSpace(entry.address))
                        return entry.address;
                }

                string path = AssetDatabase.GUIDToAssetPath(guid);
                return AssetRefLocationResolverRegistry.Resolve(guid, path) ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }
    }
}
