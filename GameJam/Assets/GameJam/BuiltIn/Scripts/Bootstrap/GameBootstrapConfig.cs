using CycloneGames.AssetManagement.Runtime;
using UnityEngine;

namespace GameJam.AOT
{
    /// <summary>
    /// Authoring-time composition inputs for <see cref="GameBootstrap"/>. Stored as a ScriptableObject asset referenced by
    /// the GameBootstrap component in Scene_Launch (not Resources, not Addressables), while prefab/scene references inside it use
    /// <see cref="AssetRef{T}"/> and <see cref="SceneRef"/> locations so Addressables bundles are not duplicated.
    /// Grouping and validation are provided by GameBootstrapConfigEditor.
    /// </summary>
    [CreateAssetMenu(fileName = "GameBootstrapConfig", menuName = "GameJam/Bootstrap Config")]
    public sealed class GameBootstrapConfig : ScriptableObject
    {
        public const int DefaultTransitionSortingOrder = 9000;
        /// <summary>Exclusive upper bound for transition overlays: debug consoles start at 10000 (IngameDebugConsole) / 10001 (DebugSheetCanvas).</summary>
        public const int MaxTransitionSortingOrderExclusive = 10000;

        [Tooltip("Ordered startup stages run by GameLaunchPipeline. Splash stages use SplashLaunchStage; SwitchScene stages use SceneSwitchLaunchStage.")]
        [SerializeField] private GameLaunchStageEntry[] launchStages = GameSceneDefaults.CreateLaunchStages();
        [Tooltip("Interactive title route ID used by ReturnToTitleAsync and transition failure recovery.")]
        [SerializeField] private string titleSceneID = GameSceneIDs.Title;
        [Tooltip("Default gameplay route ID used by StartGameAsync and Gameplay lifecycle registration.")]
        [SerializeField] private string gameplaySceneID = GameSceneIDs.Gameplay;
        [SerializeField, Min(0f)] private float splashDurationSeconds = 3f;
        [SerializeField] private bool splashSkippable = true;
        [Tooltip("Complete scene catalog. Every route used by SceneFlow or SubScenes must be listed here.")]
        [SerializeField] private GameSceneRoute[] sceneRoutes = GameSceneDefaults.CreateSceneRoutes();

        [SerializeField] private AssetRef<GameObject> simpleTransitionPrefab =
            new AssetRef<GameObject>("Assets/GameJam/LiveContent/Prefabs/Transition/Transition_Simple.prefab");
        [SerializeField] private AssetRef<GameObject> gridWipeTransitionPrefab =
            new AssetRef<GameObject>("Assets/GameJam/LiveContent/Prefabs/UI/Shared/GridWipeTransition.prefab");
        [SerializeField, Min(0f)] private float simpleEnterDuration = 0.25f;
        [SerializeField, Min(0f)] private float simpleExitDuration = 0.25f;
        [SerializeField, Min(0.01f)] private float gridWipeEnterDuration = 0.5f;
        [SerializeField, Min(0.01f)] private float gridWipeExitDuration = 0.5f;
        [SerializeField, Min(0f)] private float gridWipeLoadingDelay = 1f;
        [Tooltip("Shared root Canvas sortingOrder for Simple and GridWipe overlays. Must be > 0 (above UIFramework root Canvas) and < 10000 (below debug consoles so logs stay reachable during a stall).")]
        [SerializeField] private int transitionSortingOrder = DefaultTransitionSortingOrder;

        [SerializeField] private GameFoundationEntry[] foundationEntries = GameSceneDefaults.CreateFoundationEntries();

        [Tooltip("Optional overrides for window configuration addresses. Unlisted window IDs use the default Prefabs/UI/Window/{windowID}_Config.asset convention.")]
        [SerializeField] private GameUIWindowLocationEntry[] uiWindowLocationOverrides;

        [SerializeField] private string hotUpdateAssemblyName = "GameJam.HotUpdate";
        [SerializeField] private string hotUpdateEntryTypeName = "GameJam.HotUpdate.Entry.GameJamApplicationEntry";

        [Tooltip("Resources.UnloadUnusedAssets runs every N transitions (or immediately when explicitly requested). Idle handles are trimmed on every transition.")]
        [SerializeField, Min(1)] private int reclaimUnusedAssetsEveryTransitions = 8;

        public GameLaunchStageEntry[] LaunchStages => launchStages;
        public string TitleSceneID => titleSceneID;
        public string GameplaySceneID => gameplaySceneID;
        public float SplashDurationSeconds => splashDurationSeconds;
        public bool SplashSkippable => splashSkippable;
        public GameSceneRoute[] SceneRoutes => sceneRoutes;

        public AssetRef<GameObject> SimpleTransitionPrefab => simpleTransitionPrefab;
        public AssetRef<GameObject> GridWipeTransitionPrefab => gridWipeTransitionPrefab;
        public float SimpleEnterDuration => simpleEnterDuration;
        public float SimpleExitDuration => simpleExitDuration;
        public float GridWipeEnterDuration => gridWipeEnterDuration;
        public float GridWipeExitDuration => gridWipeExitDuration;
        public float GridWipeLoadingDelay => gridWipeLoadingDelay;
        public int TransitionSortingOrder => transitionSortingOrder;

        public GameFoundationEntry[] FoundationEntries => foundationEntries;
        public GameUIWindowLocationEntry[] UIWindowLocationOverrides => uiWindowLocationOverrides;
        public string HotUpdateAssemblyName => hotUpdateAssemblyName;
        public string HotUpdateEntryTypeName => hotUpdateEntryTypeName;
        public int ReclaimUnusedAssetsEveryTransitions => reclaimUnusedAssetsEveryTransitions;
    }
}
