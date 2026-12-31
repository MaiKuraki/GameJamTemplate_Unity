using System;
using System.Collections.Generic;
using System.Threading;
using CycloneGames.AssetManagement.Runtime;
using CycloneGames.GameplayFramework.Runtime;
using CycloneGames.IO.Unity;
using CycloneGames.InputSystem.Runtime;
using CycloneGames.Logging;
using CycloneGames.SceneManagement.Runtime;
using CycloneGames.UIFramework.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.AOT;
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
using GameJam.UI;
using UnityEngine;

namespace GameJam.Runtime
{
    /// <summary>
    /// Explicit application composition root for the hot domain. Creates services in dependency order, attaches
    /// persistent roots to SceneRootHost, and disposes everything in reverse order on ShutdownAsync or Dispose.
    /// </summary>
    public sealed class GameRuntime : IGameContext, IDisposable
    {
        private const string DefaultInputConfigName = "input_config.yaml";
        private static readonly LogChannel Log = LogChannel.Create("GameJam.Runtime");

        private readonly IGameRuntimeEnvironment _environment;
        private readonly GameBootstrapConfig _bootstrapConfig;
        private readonly IReadOnlyList<IGameRuntimeExtension> _extensions;
        private readonly CancellationTokenSource _lifetimeCts;

        private GameplayClock _gameplayClock;
        private UnityGameplayClockDriver _clockDriver;
        private GameObject _clockHost;
        private GraphicsSettingService _graphicsSettingService;
        private DeviceSettingsService _deviceSettingsService;
        private GameConfigService _gameConfigService;
        private LocalizationService _localizationService;
        private InputManager _inputManager;
        private GameJamPromptIconProvider _promptIcons;
        private NotificationService _notifications;
        private LightingService _lightingService;
        private Timeline _movieTimeline;
        private GameFoundationHost _foundationHost;
        private GameUIService _uiService;
        private GameSceneTransitionPresenter _transitionPresenter;
        private GameFlowService _flowService;
        private GameAssetScope _appAssetScope;

        private readonly Dictionary<string, ISceneLifecycle> _lifecycles = new Dictionary<string, ISceneLifecycle>(StringComparer.Ordinal);
        private readonly List<KeyValuePair<string, ISceneLifecycle>> _boundLifecycles = new List<KeyValuePair<string, ISceneLifecycle>>();

        private bool _initialized;
        private bool _shutdownStarted;
        private bool _disposed;

        public GameRuntime(IGameRuntimeEnvironment environment, IEnumerable<IGameRuntimeExtension> extensions = null)
        {
            _environment = environment ?? throw new ArgumentNullException(nameof(environment));
            _bootstrapConfig = environment.Config ?? throw new ArgumentNullException(nameof(environment.Config));
            _extensions = extensions != null ? new List<IGameRuntimeExtension>(extensions) : (IReadOnlyList<IGameRuntimeExtension>)Array.Empty<IGameRuntimeExtension>();
            _lifetimeCts = new CancellationTokenSource();
        }

        public IAssetModule AssetModule => _environment.AssetModule;
        public IAssetPackage AssetPackage => _environment.AssetPackage;
        public IGameAssetScope AppAssets => _appAssetScope;

        public IGameUIService UI => _uiService;
        public IUIService UIService => _uiService?.Service;
        public InputManager Input => _inputManager;
        public IGameplayTimeService GameplayTime { get; private set; }
        public IGameplayClock GameplayClock => _gameplayClock;
        public IGameConfigService Config => _gameConfigService;
        public ILocalizationService Localization => _localizationService;
        public DeviceSettingsService DeviceSettings => _deviceSettingsService;
        public IGraphicsSettingService GraphicsSettings => _graphicsSettingService;
        public GameJamPromptIconProvider PromptIcons => _promptIcons;
        public NotificationService Notifications => _notifications;
        public ILightingService Lighting => _lightingService;
        public IUnityVideoPlayer VideoPlayer { get; private set; }
        public Timeline MovieTimeline => _movieTimeline;

        public GameSceneCatalog SceneCatalog => _environment.SceneCatalog;
        public ISceneLeaseProvider SceneLeases => _environment.LeaseProvider;
        public ISceneLifecycleBinder LifecycleBinder => _environment.LifecycleBinder;
        public ISceneTransitionPresenterBinder PresenterBinder => _environment.PresenterBinder;
        public IGameFlow Flow => _flowService;

        public World World { get; private set; }
        public CancellationToken LifetimeToken => _lifetimeCts.Token;

        public GameBootstrapConfig BootstrapConfig => _bootstrapConfig;
        public IGameRuntimeEnvironment Environment => _environment;
        public bool IsInitialized => _initialized;

        public async UniTask InitializeAsync(CancellationToken cancellationToken)
        {
            if (_initialized) return;
            cancellationToken.ThrowIfCancellationRequested();

            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token, cancellationToken);
            CancellationToken ct = linkedCts.Token;

            // 1. Gameplay time and clock (independent of UI hierarchy).
            InitializeGameplayTime();

            // 2. Local settings and graphics.
            _deviceSettingsService = new DeviceSettingsService();
            _deviceSettingsService.Initialize("DeviceSettings.yaml", "Settings");
            _deviceSettingsService.LoadSettings();

            _graphicsSettingService = new GraphicsSettingService();
            ApplyGraphicsSettings();

            // 3. Global data tables and localization.
            _gameConfigService = new GameConfigService();
            await _gameConfigService.InitializeGlobalAsync(AssetPackage, ct);

            _localizationService = new LocalizationService();
            await _localizationService.InitializeAsync();
            _localizationService.SetLanguageIndex(_deviceSettingsService.Settings.Localization.LanguageIndex);

            // 4. Input system and prompt icon provider.
            await InitializeInputAsync(ct);
            _promptIcons = new GameJamPromptIconProvider(AssetPackage);

            // 5. App-level user asset scope and persistent foundation roots (camera, EventSystem, UIFramework, video, cheat tools).
            _appAssetScope = new GameAssetScope(AssetPackage, "App", "App.Asset", "GameRuntime");
            _lightingService = await LightingService.CreateAsync(AssetPackage, _environment.RootHost, _graphicsSettingService, ct);

            // Attach bridge before instantiating foundation prefabs so their Awake/Start hooks can read Input/PromptIcons.
            GameRuntimeBridge.Attach(this);
            _foundationHost = new GameFoundationHost(AssetPackage, _environment.RootHost);
            await _foundationHost.InitializeAsync(_bootstrapConfig.FoundationEntries, ct);

            // 6. UI session and persistent UI services.
            if (!_foundationHost.TryGetInstance(GameFoundationIDs.UIFramework, out GameObject uiFrameworkRoot))
                throw new InvalidOperationException($"Foundation entry '{GameFoundationIDs.UIFramework}' did not produce an instance.");

            _uiService = GameUIService.Create(this, uiFrameworkRoot, AssetPackage, _bootstrapConfig);
            _notifications = new NotificationService(_uiService.Service);

            if (_foundationHost.TryGetInstance(GameFoundationIDs.VideoPlayer, out GameObject videoRoot))
                VideoPlayer = videoRoot.GetComponentInChildren<UnityVideoProvider>(true);

            _movieTimeline = new Timeline();
            _movieTimeline.Construct(unityMusicPlayer: null, unityVideoPlayer: VideoPlayer);

            // 7. Transition presenter and scene flow facade. Presenter needs to own a GameAssetScope over overlays.
            _flowService = new GameFlowService(this);
            _transitionPresenter = new GameSceneTransitionPresenter(this, _flowService.ResolveTransitionStyle);
            await _transitionPresenter.InitializeAsync(ct);
            PresenterBinder.Bind(_transitionPresenter);

            // 8. Built-in scene lifecycles, then open module extensions.
            RegisterBuiltInSceneLifecycles();
            for (int i = 0; i < _extensions.Count; i++)
            {
                _extensions[i]?.Configure(this);
            }

            _initialized = true;
            Log.Info("GameRuntime initialized.");
        }

        public IGameAssetScope CreateAssetScope(string bucket, string tag = null, string owner = null)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(GameRuntime));
            return new GameAssetScope(AssetPackage, bucket, tag, owner);
        }

        /// <summary>Transition presenter owned by this runtime (exposed read-only so tooling never uses reflection).</summary>
        public GameSceneTransitionPresenter TransitionPresenter => _transitionPresenter;

        public T GetLifecycle<T>(string sceneID) where T : class, ISceneLifecycle
        {
            return _lifecycles.TryGetValue(sceneID, out ISceneLifecycle lifecycle) ? lifecycle as T : null;
        }

        public void RegisterSceneLifecycle(string sceneID, ISceneLifecycle lifecycle)
        {
            if (string.IsNullOrWhiteSpace(sceneID))
                throw new ArgumentException("Scene ID must not be empty.", nameof(sceneID));
            if (lifecycle == null) throw new ArgumentNullException(nameof(lifecycle));

            if (_lifecycles.TryGetValue(sceneID, out ISceneLifecycle existing))
            {
                if (ReferenceEquals(existing, lifecycle)) return;

                // Replace an existing binding (e.g. upgrading an auto-bound DefaultSceneLifecycle to a custom one).
                LifecycleBinder.UnbindSceneLifecycle(sceneID, existing);
                for (int i = _boundLifecycles.Count - 1; i >= 0; i--)
                {
                    if (ReferenceEquals(_boundLifecycles[i].Value, existing))
                        _boundLifecycles.RemoveAt(i);
                }

                if (existing is StreamingSceneLifecycleBase staleStreaming)
                {
                    try { staleStreaming.ShutdownLifecycleAsync().Forget(); }
                    catch (Exception exception) { Log.Warning($"Previous scene lifecycle cleanup failed: {exception.Message}"); }
                }
            }

            _lifecycles[sceneID] = lifecycle;
            LifecycleBinder.BindSceneLifecycle(sceneID, lifecycle);
            _boundLifecycles.Add(new KeyValuePair<string, ISceneLifecycle>(sceneID, lifecycle));
        }

        internal void EnsureLifecycleForRoute(string sceneID)
        {
            if (string.IsNullOrWhiteSpace(sceneID) || _lifecycles.ContainsKey(sceneID)) return;
            if (!SceneCatalog.TryGet(sceneID, out GameJam.AOT.GameSceneRoute route) || !route.IsEnabled || route.IsSubScene)
                return;

            RegisterSceneLifecycle(sceneID, new DefaultSceneLifecycle(this, sceneID));
        }

        internal void SetWorld(World world)
        {
            World = world;
        }

        public async UniTask ShutdownAsync()
        {
            if (_disposed || _shutdownStarted) return;
            _shutdownStarted = true;
            _lifetimeCts.Cancel();

            // Stop new navigation requests immediately.
            _flowService?.MarkShuttingDown();
            PresenterBinder.Unbind(_transitionPresenter);
            for (int i = 0; i < _boundLifecycles.Count; i++)
                LifecycleBinder.UnbindSceneLifecycle(_boundLifecycles[i].Key, _boundLifecycles[i].Value);

            // Clean scene-owned worlds, sub-scenes and UI scopes explicitly.
            foreach (ISceneLifecycle lifecycle in _lifecycles.Values)
            {
                if (lifecycle is StreamingSceneLifecycleBase streaming)
                {
                    try { await streaming.ShutdownLifecycleAsync(); }
                    catch (Exception exception) { Log.Warning($"Scene lifecycle shutdown failed: {exception.Message}"); }
                }
            }
            _lifecycles.Clear();
            _boundLifecycles.Clear();

            if (_uiService != null)
            {
                await _uiService.ShutdownAsync(CancellationToken.None);
                _uiService.Dispose();
                _uiService = null;
            }

            GameRuntimeBridge.Detach(this);
            DisposeOwnedObjectsSync();
            _disposed = true;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _shutdownStarted = true;
            _lifetimeCts.Cancel();

            _flowService?.MarkShuttingDown();
            try { PresenterBinder.Unbind(_transitionPresenter); } catch { }
            foreach (var pair in _boundLifecycles)
            {
                try { LifecycleBinder.UnbindSceneLifecycle(pair.Key, pair.Value); } catch { }
            }

            // Sync fallback: release scene scopes synchronously where possible, then dispose UIService synchronously.
            foreach (ISceneLifecycle lifecycle in _lifecycles.Values)
            {
                if (lifecycle is StreamingSceneLifecycleBase streaming)
                    streaming.DisposeResourcesSync();
            }

            _lifecycles.Clear();
            _boundLifecycles.Clear();

            if (_uiService != null)
            {
                _uiService.Dispose();
                _uiService = null;
            }

            GameRuntimeBridge.Detach(this);
            DisposeOwnedObjectsSync();
            _disposed = true;
        }

        private void DisposeOwnedObjectsSync()
        {
            SafeRun(() => _notifications?.Dispose());
            SafeRun(() => _promptIcons?.Dispose());

            SafeRun(() =>
            {
                if (_movieTimeline != null)
                {
                    _movieTimeline.Stop();
                    _movieTimeline.Dispose();
                }
            });

            SafeRun(() => _inputManager?.Dispose());

            SafeRun(() => _gameConfigService?.Reset());
            SafeRun(() => _graphicsSettingService?.Dispose());

            SafeRun(() =>
            {
                if (_deviceSettingsService != null && _deviceSettingsService.IsInitialized)
                    _deviceSettingsService.SaveSettings();
                _deviceSettingsService?.Dispose();
            });

            // Unbind the clock driver before disposing gameplay time so no tick reads a disposed service.
            SafeRun(TeardownClock);

            SafeRun(() => GameplayTime?.Dispose());
            SafeRun(() => _transitionPresenter?.Dispose());
            SafeRun(() => _lightingService?.Dispose());
            SafeRun(() => _foundationHost?.Dispose());
            SafeRun(() => _appAssetScope?.Dispose());

            _inputManager = null;
            _gameConfigService = null;
            _graphicsSettingService = null;
            _deviceSettingsService = null;
            _localizationService = null;
            _promptIcons = null;
            _notifications = null;
            _lightingService = null;
            GameplayTime = null;
            VideoPlayer = null;
            World = null;
        }

        private void InitializeGameplayTime()
        {
            var timeScaleApplier = new UnityTimeScaleApplier();
            var applier = new CompositeGameplayTimeApplier(new IGameplayTimeApplier[] { timeScaleApplier });
            GameplayTime = new GameplayTimeService(applier);

            _gameplayClock = new GameplayClock();
            _clockHost = new GameObject("[GameplayClock]");
            if (!_environment.RootHost.TryRegister(_clockHost))
            {
                // Fallback for non-standard entry points: keep clock alive explicitly.
                UnityEngine.Object.DontDestroyOnLoad(_clockHost);
            }

            _clockDriver = _clockHost.AddComponent<UnityGameplayClockDriver>();
            _clockDriver.Bind(_gameplayClock, GameplayTime);
        }

        private void TeardownClock()
        {
            if (_clockDriver != null)
            {
                _clockDriver.Unbind();
                _clockDriver = null;
            }

            if (_clockHost != null)
            {
                _environment.RootHost.TryUnregister(_clockHost);
                if (_clockHost != null) UnityEngine.Object.Destroy(_clockHost);
                _clockHost = null;
            }
        }

        private void ApplyGraphicsSettings()
        {
            DeviceSettings settings = _deviceSettingsService.Settings;
            _graphicsSettingService.SetRenderResolution(shortEdgeResolution: GetClampedResolutionHeight(settings));
            Screen.fullScreen = settings.Graphics.IsFullScreen;
            _graphicsSettingService.SetTargetFrameRate(settings.Graphics.TargetFrameRate);
            _graphicsSettingService.SetVSyncCount(settings.Graphics.VSyncCount);
            _graphicsSettingService.SetQualityLevel(settings.Graphics.QualityLevel);
        }

        private static int GetClampedResolutionHeight(DeviceSettings settings)
        {
            int targetHeight = settings.Graphics.ResolutionHeight;
            if (Display.main.systemHeight > 0 && targetHeight > Display.main.systemHeight)
                return Display.main.systemHeight;
            return targetHeight;
        }

        private async UniTask InitializeInputAsync(CancellationToken ct)
        {
            string defaultConfigUri = UnityFileUri.Create($"Settings/{DefaultInputConfigName}", UnityFileLocation.StreamingAssets);
            _inputManager = new InputManager();

            InputSystemLoadResult loadResult = await InputSystemLoader.LoadAndInitializeAsync(
                new UriInputConfigurationSource(),
                defaultConfigUri,
                userStore: null,
                userKey: null,
                _inputManager)
                .AttachExternalCancellation(ct);

            if (!loadResult.IsSuccess)
                throw new InvalidOperationException($"Input initialization failed: {loadResult.Status} {loadResult.Error}");

            _inputManager.JoinSinglePlayer(0);
        }

        private void RegisterBuiltInSceneLifecycles()
        {
            var builtIns = new Dictionary<string, ISceneLifecycle>(StringComparer.Ordinal);
            GameLaunchStageEntry[] launchStages = _bootstrapConfig.LaunchStages;
            if (launchStages != null)
            {
                foreach (GameLaunchStageEntry stage in launchStages)
                {
                    if (stage != null && stage.Kind == GameLaunchStageKind.Splash && !string.IsNullOrWhiteSpace(stage.SceneID))
                        builtIns[stage.SceneID] = new SplashSceneLifecycle(this, stage.SceneID);
                }
            }

            if (!string.IsNullOrWhiteSpace(_bootstrapConfig.TitleSceneID))
                builtIns[_bootstrapConfig.TitleSceneID] = new TitleSceneLifecycle(this, _bootstrapConfig.TitleSceneID);
            if (!string.IsNullOrWhiteSpace(_bootstrapConfig.GameplaySceneID))
                builtIns[_bootstrapConfig.GameplaySceneID] = new GameplaySceneLifecycle(this, _bootstrapConfig.GameplaySceneID);

            foreach (var pair in builtIns)
                RegisterSceneLifecycle(pair.Key, pair.Value);
        }

        private static void SafeRun(Action action)
        {
            try { action(); }
            catch (Exception exception) { Debug.LogException(exception); }
        }
    }
}
