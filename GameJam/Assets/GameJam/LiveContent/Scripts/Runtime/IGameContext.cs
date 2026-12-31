using System.Threading;
using CycloneGames.AssetManagement.Runtime;
using CycloneGames.GameplayFramework.Runtime;
using CycloneGames.InputSystem.Runtime;
using CycloneGames.SceneManagement.Runtime;
using CycloneGames.UIFramework.Runtime;
using GameJam.AssetManagement;
using GameJam.Bridge;
using GameJam.Input;
using GameJam.Rendering;
using GameJam.Scene;
using GameJam.Service;
using GameJam.Service.Media;
using GameJam.Service.Time;
using GameJam.Services.Config;
using GameJam.Services.Platform;
using GameJam.AOT;
using GameJam.UI;

namespace GameJam.Runtime
{
    /// <summary>
    /// Read contract for application-scoped services owned by the composition root. Windows receive this via
    /// the UI binder and scene lifecycles receive it at construction; it is never a static per-service singleton bag.
    /// </summary>
    public interface IGameContext
    {
        IAssetModule AssetModule { get; }
        IAssetPackage AssetPackage { get; }
        IGameAssetScope AppAssets { get; }

        IGameUIService UI { get; }
        IUIService UIService { get; }

        InputManager Input { get; }
        IGameplayTimeService GameplayTime { get; }
        IGameplayClock GameplayClock { get; }
        IGameConfigService Config { get; }
        ILocalizationService Localization { get; }
        DeviceSettingsService DeviceSettings { get; }
        IGraphicsSettingService GraphicsSettings { get; }
        GameJamPromptIconProvider PromptIcons { get; }
        NotificationService Notifications { get; }
        ILightingService Lighting { get; }
        IUnityVideoPlayer VideoPlayer { get; }
        Timeline MovieTimeline { get; }

        GameSceneCatalog SceneCatalog { get; }
        ISceneLeaseProvider SceneLeases { get; }
        ISceneLifecycleBinder LifecycleBinder { get; }
        ISceneTransitionPresenterBinder PresenterBinder { get; }
        IGameFlow Flow { get; }

        World World { get; }
        CancellationToken LifetimeToken { get; }

        IGameAssetScope CreateAssetScope(string bucket, string tag = null, string owner = null);
        T GetLifecycle<T>(string sceneID) where T : class, ISceneLifecycle;

        /// <summary>
        /// Registers or replaces a scene lifecycle and records it in the runtime's ownership ledger so that
        /// GetLifecycle resolves it and ShutdownAsync unbinds and cleans it up. Scenes never bound by custom code
        /// automatically fall back to DefaultSceneLifecycle when switched to via IGameFlow.
        /// </summary>
        void RegisterSceneLifecycle(string sceneID, ISceneLifecycle lifecycle);
    }

    /// <summary>Optional extension hook for modules to register extra UI binders, lifecycles, or services at composition time.</summary>
    public interface IGameRuntimeExtension
    {
        void Configure(IGameContext context);
    }

    /// <summary>
    /// Narrow bridge for MonoBehaviours that Unity or GameplayFramework instantiates outside the composition root's
    /// constructor control (PlayerController, Pawn, YarnSpinnerInputAdapter, PromptIconWarmer, GameJamEventSystem).
    /// Windows and scene lifecycles must use injected IGameContext instead. Attached once during initialization and
    /// detached before services are disposed.
    /// </summary>
    public static class GameRuntimeBridge
    {
        private static IGameContext s_context;

        public static IGameContext Current => s_context;

        public static bool TryGet(out IGameContext context)
        {
            context = s_context;
            return context != null;
        }

        internal static void Attach(IGameContext context)
        {
            s_context = context;
        }

        internal static void Detach(IGameContext context)
        {
            if (ReferenceEquals(s_context, context)) s_context = null;
        }
    }
}
