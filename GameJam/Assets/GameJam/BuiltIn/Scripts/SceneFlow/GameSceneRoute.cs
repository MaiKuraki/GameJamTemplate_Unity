using System;
using System.Collections.Generic;
using CycloneGames.AssetManagement.Runtime;
using UnityEngine;

namespace GameJam.AOT
{
    public enum SceneTransitionStyle
    {
        Default = 0,
        None = 1,
        Simple = 2,
        GridWipe = 3,
    }

    public enum GameLaunchStageKind
    {
        Splash = 0,
        SwitchScene = 1,
    }

    [Serializable]
    public sealed class GameLaunchStageEntry
    {
        [SerializeField] private GameLaunchStageKind kind = GameLaunchStageKind.SwitchScene;
        [SerializeField] private string sceneID = string.Empty;
        [SerializeField] private SceneTransitionStyle transitionStyle = SceneTransitionStyle.Default;
        [SerializeField] private bool isEnabled = true;

        public GameLaunchStageEntry()
        {
        }

        public GameLaunchStageEntry(GameLaunchStageKind kind, string sceneID, SceneTransitionStyle transitionStyle = SceneTransitionStyle.Default, bool isEnabled = true)
        {
            this.kind = kind;
            this.sceneID = sceneID ?? string.Empty;
            this.transitionStyle = transitionStyle;
            this.isEnabled = isEnabled;
        }

        public GameLaunchStageKind Kind => kind;
        public string SceneID => sceneID;
        public SceneTransitionStyle TransitionStyle => transitionStyle;
        public bool IsEnabled => isEnabled;
    }

    [Serializable]
    public sealed class GameSceneRoute
    {
        [SerializeField] private string sceneID = string.Empty;
        [SerializeField] private SceneRef scene;
        [SerializeField] private string bucket = string.Empty;
        [SerializeField] private string tag = string.Empty;
        [SerializeField] private string owner = string.Empty;
        [SerializeField] private SceneTransitionStyle transitionStyle = SceneTransitionStyle.Default;
        [SerializeField] private bool isSubScene;
        [SerializeField] private bool isEnabled = true;
        [SerializeField] private List<string> subSceneIDs = new List<string>();
        [SerializeField] private List<string> preloadLocations = new List<string>();

        public GameSceneRoute()
        {
        }

        public GameSceneRoute(
            string sceneID,
            SceneRef scene,
            string bucket = null,
            string tag = null,
            string owner = null,
            SceneTransitionStyle transitionStyle = SceneTransitionStyle.Default,
            bool isSubScene = false,
            IEnumerable<string> subSceneIDs = null)
        {
            this.sceneID = sceneID ?? string.Empty;
            this.scene = scene;
            this.bucket = bucket ?? string.Empty;
            this.tag = tag ?? string.Empty;
            this.owner = owner ?? string.Empty;
            this.transitionStyle = transitionStyle;
            this.isSubScene = isSubScene;
            this.subSceneIDs = subSceneIDs != null ? new List<string>(subSceneIDs) : new List<string>();
        }

        public string SceneID => sceneID;
        public SceneRef Scene => scene;
        public string Bucket => string.IsNullOrWhiteSpace(bucket) ? "Scene." + sceneID : bucket;
        public string Tag => string.IsNullOrWhiteSpace(tag) ? null : tag;
        public string Owner => string.IsNullOrWhiteSpace(owner) ? "SceneFlow." + sceneID : owner;
        public SceneTransitionStyle TransitionStyle => transitionStyle;
        public bool IsSubScene => isSubScene;
        public bool IsEnabled => isEnabled;
        public IReadOnlyList<string> SubSceneIDs => subSceneIDs;
        public IReadOnlyList<string> PreloadLocations => preloadLocations;
    }

    [Serializable]
    public sealed class GameFoundationEntry
    {
        [SerializeField] private string entryID = string.Empty;
        [SerializeField] private AssetRef<GameObject> prefab;
        [SerializeField] private string dependsOnIDs = string.Empty;
        [SerializeField] private bool isEnabled = true;
        [SerializeField] private bool required = true;
        [Tooltip("Only instantiate this foundation entry when ENABLE_CHEAT is defined (controlled in builds by BuildProfile.CheatBuildMode).")]
        [SerializeField] private bool requiresCheat;

        public GameFoundationEntry()
        {
        }

        public GameFoundationEntry(string entryID, string prefabPath, string dependsOnIDs = null, bool required = true, bool requiresCheat = false, bool isEnabled = true)
        {
            this.entryID = entryID ?? string.Empty;
            prefab = new AssetRef<GameObject>(prefabPath);
            this.dependsOnIDs = dependsOnIDs ?? string.Empty;
            this.required = required;
            this.requiresCheat = requiresCheat;
            this.isEnabled = isEnabled;
        }

        public string EntryID => entryID;
        public AssetRef<GameObject> Prefab => prefab;
        public string DependsOnIDs => dependsOnIDs;
        public bool IsEnabled => isEnabled;
        public bool Required => required;
        public bool RequiresCheat => requiresCheat;
    }

    [Serializable]
    public sealed class GameUIWindowLocationEntry
    {
        [SerializeField] private string windowID = string.Empty;
        [SerializeField] private string configurationLocation = string.Empty;

        public GameUIWindowLocationEntry()
        {
        }

        public GameUIWindowLocationEntry(string windowID, string configurationLocation)
        {
            this.windowID = windowID ?? string.Empty;
            this.configurationLocation = configurationLocation ?? string.Empty;
        }

        public string WindowID => windowID;
        public string ConfigurationLocation => configurationLocation;
    }

    public static class GameSceneDefaults
    {
        public static GameLaunchStageEntry[] CreateLaunchStages()
        {
            return new[]
            {
                new GameLaunchStageEntry(GameLaunchStageKind.Splash, GameSceneIDs.Splash, SceneTransitionStyle.None),
                new GameLaunchStageEntry(GameLaunchStageKind.SwitchScene, GameSceneIDs.Title, SceneTransitionStyle.Simple),
            };
        }

        public static GameSceneRoute[] CreateSceneRoutes()
        {
            var splash = new GameSceneRoute(
                GameSceneIDs.Splash,
                new SceneRef("Assets/GameJam/LiveContent/Scenes/Scene_Splash.unity"),
                "Scene.Splash",
                transitionStyle: SceneTransitionStyle.None);

            var title = new GameSceneRoute(
                GameSceneIDs.Title,
                new SceneRef("Assets/GameJam/LiveContent/Scenes/Scene_Title.unity"),
                "Scene.Title",
                transitionStyle: SceneTransitionStyle.Simple);

            var gameplay = new GameSceneRoute(
                GameSceneIDs.Gameplay,
                new SceneRef("Assets/GameJam/LiveContent/Scenes/Gameplay/Scene_Gameplay.unity"),
                "Scene.Gameplay",
                transitionStyle: SceneTransitionStyle.GridWipe,
                isSubScene: false,
                subSceneIDs: new[] { GameSceneIDs.SubScenes.GameplayTerrain, GameSceneIDs.SubScenes.GameplayProto, GameSceneIDs.SubScenes.GameplayLighting });

            var proto = new GameSceneRoute(
                GameSceneIDs.SubScenes.GameplayProto,
                new SceneRef("Assets/GameJam/_PROTO/Scenes/Scene_Gameplay_Proto.unity"),
                "Scene.Gameplay.Proto",
                transitionStyle: SceneTransitionStyle.None,
                isSubScene: true);

            var lighting = new GameSceneRoute(
                GameSceneIDs.SubScenes.GameplayLighting,
                new SceneRef("Assets/GameJam/LiveContent/Scenes/Gameplay/Scene_Gameplay_Light.unity"),
                "Scene.Gameplay.Lighting",
                transitionStyle: SceneTransitionStyle.None,
                isSubScene: true);

            var terrain = new GameSceneRoute(
                GameSceneIDs.SubScenes.GameplayTerrain,
                new SceneRef("Assets/GameJam/LiveContent/Scenes/Gameplay/Scene_Gameplay_Terrain.unity"),
                "Scene.Gameplay.Terrain",
                transitionStyle: SceneTransitionStyle.None,
                isSubScene: true);

            return new[] { splash, title, gameplay, proto, lighting, terrain };
        }

        public static GameFoundationEntry[] CreateFoundationEntries()
        {
            return new[]
            {
                new GameFoundationEntry(GameFoundationIDs.EventSystem, "Assets/GameJam/LiveContent/Prefabs/Shared/EventSystem.prefab"),
                new GameFoundationEntry(GameFoundationIDs.MainCamera, "Assets/GameJam/LiveContent/Prefabs/Shared/MainCamera.prefab"),
                new GameFoundationEntry(GameFoundationIDs.UIFramework, "Assets/GameJam/LiveContent/Prefabs/UI/UIFramework.prefab", GameFoundationIDs.MainCamera),
                new GameFoundationEntry(GameFoundationIDs.VideoPlayer, "Assets/GameJam/LiveContent/Prefabs/Shared/VideoPlayer.prefab"),
                new GameFoundationEntry(GameFoundationIDs.StartupWarmup, "Assets/GameJam/LiveContent/Prefabs/Shared/StartupWarmup.prefab", null, required: false),
                new GameFoundationEntry(GameFoundationIDs.FPSCounter, "Assets/GameJam/_CHEAT/Prefabs/FPSCounter.prefab", null, required: false, requiresCheat: true),
                new GameFoundationEntry(GameFoundationIDs.InGameDebugConsole, "Assets/GameJam/_CHEAT/Prefabs/IngameDebugConsole.prefab", GameFoundationIDs.EventSystem, required: false, requiresCheat: true),
                new GameFoundationEntry(GameFoundationIDs.DebugSheetCanvas, "Assets/GameJam/_CHEAT/Prefabs/DebugSheetCanvas.prefab", GameFoundationIDs.EventSystem, required: false, requiresCheat: true),
                new GameFoundationEntry(GameFoundationIDs.DebugSheetManager, "Assets/GameJam/_CHEAT/Prefabs/DebugSheetManager.prefab", GameFoundationIDs.DebugSheetCanvas + "," + GameFoundationIDs.InGameDebugConsole, required: false, requiresCheat: true),
            };
        }

    }
}
