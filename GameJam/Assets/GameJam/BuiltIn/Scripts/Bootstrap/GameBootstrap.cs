using System;
using System.Reflection;
using System.Threading;
using CycloneGames.AssetManagement.Runtime;
using CycloneGames.Logging;
using CycloneGames.SceneManagement.Integrations.Logging;
using CycloneGames.SceneManagement.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.Bridge;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GameJam.AOT
{
    public enum GameBootState
    {
        Idle = 0,
        InitializingAssets = 1,
        BuildingSceneFlow = 2,
        InitializingApplication = 3,
        RunningLaunchFlow = 4,
        Ready = 5,
        Failed = 6,
        ShuttingDown = 7,
        Shutdown = 8,
    }

    /// <summary>
    /// Single AOT entry adapter placed on a root GameObject in Scene_Launch. It owns asset/package lifetime and
    /// the SceneFlow infrastructure, hands ports to the hot-domain IGameApplication, then releases Scene_Launch.
    /// It contains no business scene sequencing: launch stages and in-game navigation belong to IGameApplication/IGameFlow.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-10000)]
    public sealed class GameBootstrap : MonoBehaviour
    {
        private static readonly LogChannel Log = LogChannel.Create("GameJam.Boot");

        public static GameBootstrap Instance { get; private set; }

        [SerializeField] private GameBootstrapConfig config;
        [SerializeField] private MonoBehaviour hotUpdateAssemblyLoaderOverride;
        [SerializeField] private bool autoBootstrap = true;

        private readonly SemaphoreSlim _shutdownLock = new SemaphoreSlim(1, 1);
        private UniTaskCompletionSource<bool> _readySource = new UniTaskCompletionSource<bool>();
        private CancellationTokenSource _lifetimeCts;
        private Scene _launchScene;

        private GameAssetPackageHost _assetHost;
        private SceneRootHost _rootHost;
        private PersistentSceneProvider _persistentProvider;
        private SceneLifecycleBinder _lifecycleBinder;
        private DelegatingSceneTransitionPresenter _presenterBridge;
        private SceneFlow _sceneFlow;
        private IGameRuntimeEnvironment _environment;
        private IGameApplication _application;

        private bool _started;
        private bool _shutdownCompleted;

        public GameBootState State { get; private set; } = GameBootState.Idle;
        public string LastError { get; private set; } = string.Empty;
        public bool IsReady => State == GameBootState.Ready;
        public GameBootstrapConfig Config => config;
        public SceneFlow SceneFlow => _sceneFlow;
        public IGameRuntimeEnvironment Environment => _environment;
        public UniTask<bool> ReadyTask => _readySource.Task;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            _launchScene = gameObject.scene;
            _lifetimeCts = new CancellationTokenSource();
            _readySource = new UniTaskCompletionSource<bool>();
            State = GameBootState.Idle;
            LastError = string.Empty;
            Application.quitting += OnApplicationQuitting;
        }

        private void Start()
        {
            if (autoBootstrap) StartBootstrap();
        }

        public void StartBootstrap()
        {
            if (_started || _shutdownCompleted || _lifetimeCts == null) return;
            _started = true;
            BootstrapAndRunAsync().Forget(OnUnhandledBootException);
        }

        private async UniTask BootstrapAndRunAsync()
        {
            CancellationToken ct = _lifetimeCts.Token;
            try
            {
                GameBootstrapConfig effectiveConfig = config != null
                    ? config
                    : ScriptableObject.CreateInstance<GameBootstrapConfig>();
                config = effectiveConfig;

                Log.Info("Boot started.");
                SetState(GameBootState.InitializingAssets);
                _assetHost = new GameAssetPackageHost();
                await _assetHost.InitializeAsync(ct);

                SetState(GameBootState.BuildingSceneFlow);
                BuildSceneFlowInfrastructure(effectiveConfig);
                await _persistentProvider.EnsureAsync(ct);

                // Migrate this bootstrap host into the persistent scene before the bootstrap scene is ever unloaded.
                if (!_rootHost.TryRegister(gameObject))
                    throw new InvalidOperationException("GameBootstrap root could not be registered with SceneRootHost.");

                IGameApplication app = await CreateApplicationAsync(effectiveConfig, ct);
                _application = app;

                _environment = CreateEnvironment(effectiveConfig);
                SetState(GameBootState.InitializingApplication);
                await app.InitializeAsync(_environment, ct);

                // Keep Scene_Launch active until the first StreamingScene is switched to: SceneFlow's commit step 1
                // activates persistentScene, and Unity SetActiveScene returns false if it is already active.
                SetState(GameBootState.RunningLaunchFlow);
                await app.RunAsync(ct);

                // Fallback for custom IGameApplication implementations that bypass IGameFlow on their first switch.
                await ReleaseBootstrapSceneOnceAsync();

                if (_lifetimeCts.IsCancellationRequested)
                    throw new OperationCanceledException(_lifetimeCts.Token);

                SetState(GameBootState.Ready);
                Log.Info("Boot reached Ready.");
                _readySource.TrySetResult(true);
            }
            catch (OperationCanceledException) when (_lifetimeCts != null && _lifetimeCts.IsCancellationRequested)
            {
                Log.Info("Boot cancelled by shutdown.");
                await ShutdownAsync();
                _readySource.TrySetCanceled();
            }
            catch (Exception exception)
            {
                LastError = exception.ToString();
                SetState(GameBootState.Failed);
                Log.Error($"Boot failed: {exception.Message}");
                Debug.LogException(exception);
                _readySource.TrySetException(exception);

                // Best-effort hot-domain cleanup; keep AOT diagnostic objects alive for inspection.
                IGameApplication failedApp = _application;
                _application = null;
                if (failedApp != null)
                {
                    try { await failedApp.ShutdownAsync(CancellationToken.None); }
                    catch (Exception cleanupException) { Debug.LogException(cleanupException); }
                    try { failedApp.Dispose(); }
                    catch (Exception cleanupException) { Debug.LogException(cleanupException); }
                }
            }
        }

        private void BuildSceneFlowInfrastructure(GameBootstrapConfig effectiveConfig)
        {
            _sceneCatalog = new GameSceneCatalog(effectiveConfig.SceneRoutes);
            ISceneLeaseProvider leaseProvider = new GameSceneLeaseProvider(_assetHost.SceneLoader, _sceneCatalog);
            _sceneLeaseProvider = leaseProvider;

            var registry = new SceneLifecycleRegistry();
            _lifecycleBinder = new SceneLifecycleBinder(registry);
            _presenterBridge = new DelegatingSceneTransitionPresenter();

            var options = new SceneFlowOptions(PersistentSceneMode.RuntimeEmpty, null);
            _rootHost = new SceneRootHost();
            var diagnostics = new LoggingSceneFlowDiagnostics(LogRuntime.Writer);
            _persistentProvider = new PersistentSceneProvider(options, leaseProvider, _rootHost, diagnostics);
            _memoryReclaim = new GameSceneMemoryReclaim(_assetHost.Package, effectiveConfig.ReclaimUnusedAssetsEveryTransitions);

            _sceneFlow = new SceneFlow(
                leaseProvider,
                _persistentProvider,
                registry,
                _presenterBridge,
                _memoryReclaim,
                diagnostics,
                options);
        }

        private ISceneLeaseProvider _sceneLeaseProvider;
        private GameSceneMemoryReclaim _memoryReclaim;
        private GameSceneCatalog _sceneCatalog;

        private GameRuntimeEnvironment CreateEnvironment(GameBootstrapConfig effectiveConfig)
        {
            return new GameRuntimeEnvironment(
                _assetHost,
                effectiveConfig,
                _sceneCatalog,
                _sceneFlow,
                _lifecycleBinder,
                _presenterBridge,
                _persistentProvider,
                _rootHost,
                _sceneLeaseProvider,
                _memoryReclaim,
                RequestQuitAsync,
                ReleaseBootstrapSceneOnceAsync);
        }

        private async UniTask<IGameApplication> CreateApplicationAsync(GameBootstrapConfig effectiveConfig, CancellationToken cancellationToken)
        {
            IHotUpdateAssemblyLoader loader = ResolveAssemblyLoader();
            Assembly assembly = await loader.LoadAsync(effectiveConfig.HotUpdateAssemblyName, cancellationToken);
            if (assembly == null)
                throw new InvalidOperationException($"Hot update assembly loader returned null for '{effectiveConfig.HotUpdateAssemblyName}'.");

            Type entryType = assembly.GetType(effectiveConfig.HotUpdateEntryTypeName, throwOnError: true, ignoreCase: false);
            if (!typeof(IGameApplication).IsAssignableFrom(entryType))
                throw new InvalidOperationException($"Entry type '{entryType.FullName}' does not implement {nameof(IGameApplication)}.");

            return (IGameApplication)Activator.CreateInstance(entryType);
        }

        private IHotUpdateAssemblyLoader ResolveAssemblyLoader()
        {
            if (hotUpdateAssemblyLoaderOverride == null) return new DefaultHotUpdateAssemblyLoader();
            if (hotUpdateAssemblyLoaderOverride is IHotUpdateAssemblyLoader typedLoader) return typedLoader;
            throw new InvalidOperationException(
                $"Component '{hotUpdateAssemblyLoaderOverride.GetType().Name}' assigned as hotUpdateAssemblyLoaderOverride does not implement {nameof(IHotUpdateAssemblyLoader)}.");
        }

        private bool _bootstrapSceneReleased;

        private async UniTask ReleaseBootstrapSceneOnceAsync()
        {
            if (_bootstrapSceneReleased) return;
            if (!_launchScene.IsValid() || !_launchScene.isLoaded)
            {
                _bootstrapSceneReleased = true;
                return;
            }

            // Normal path runs AFTER first StreamingScene is active: active != Launch and active != persistent,
            // so unloading Launch needs no SetActiveScene call and never leaves persistent active before next switch.
            Scene active = SceneManager.GetActiveScene();
            if (active == _launchScene && _persistentProvider != null && _persistentProvider.HasPersistentScene)
            {
                if (!SceneManager.SetActiveScene(_persistentProvider.PersistentScene))
                    throw new InvalidOperationException("Persistent scene could not become active while releasing Scene_Launch.");
            }

            _bootstrapSceneReleased = true;
            AsyncOperation unload = SceneManager.UnloadSceneAsync(_launchScene);
            if (unload != null) await unload.ToUniTask();
            Debug.Log("[GameBootstrap] Released Scene_Launch.");
        }

        public async UniTask RequestQuitAsync(CancellationToken cancellationToken)
        {
            if (_quitting) return;
            _quitting = true;

            // Defer one frame out of synchronous InputAction/UI callbacks before disposing InputManager and quitting.
            // Input System forbids destroying InputActionState during an action callback. No token here so a cancelled
            // caller token cannot leave _quitting stuck true and block quitting for the rest of the session.
            await UniTask.Yield(PlayerLoopTiming.Update);

            await ShutdownAsync();
#if UNITY_EDITOR
            if (Application.isPlaying) UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private bool _quitting;

        public async UniTask ShutdownAsync()
        {
            await _shutdownLock.WaitAsync();
            try
            {
                if (_shutdownCompleted) return;
                _lifetimeCts?.Cancel();
                SetState(GameBootState.ShuttingDown);
                Log.Info("Shutdown started.");

                IGameApplication app = _application;
                _application = null;
                if (app != null)
                {
                    try { await app.ShutdownAsync(CancellationToken.None); }
                    catch (Exception exception) { Log.Error($"Application ShutdownAsync failed: {exception.Message}"); Debug.LogException(exception); }
                    try { app.Dispose(); }
                    catch (Exception exception) { Debug.LogException(exception); }
                }

                GameAssetPackageHost host = _assetHost;
                _assetHost = null;
                if (host != null)
                {
                    // Package.DestroyAsync unloads any remaining provider-owned StreamingScene handles.
                    await host.DisposeAsync();
                }

                if (_persistentProvider != null)
                {
                    // Unity forbids UnloadSceneAsync on the last remaining loaded scene. Package shutdown already
                    // released StreamingScene leases, so keep a tiny native host scene alive while persistent unloads.
                    if (Application.isPlaying && _persistentProvider.HasPersistentScene)
                    {
                        int loadedScenes = 0;
                        for (int i = 0; i < SceneManager.sceneCount; i++)
                        {
                            if (SceneManager.GetSceneAt(i).isLoaded) loadedScenes++;
                        }

                        if (loadedScenes <= 1)
                            SceneManager.CreateScene("GameJam.ShutdownHost");
                    }

                    try { await _persistentProvider.ReleaseAsync(CancellationToken.None); }
                    catch (Exception exception) { Debug.LogException(exception); }
                    _persistentProvider = null;
                }

                _shutdownCompleted = true;
                SetState(GameBootState.Shutdown);
                Log.Info("Shutdown completed.");
            }
            finally
            {
                _shutdownLock.Release();
            }

            if (this != null && gameObject != null && !_quitting)
            {
                // Explicit non-quit shutdown (e.g. smoke verification) destroys the bootstrap object after clean release.
                Destroy(gameObject);
            }
        }

        private void OnApplicationQuitting()
        {
            // Application quit cannot block for async UI/world callbacks; start teardown and keep a synchronous OnDestroy fallback.
            _lifetimeCts?.Cancel();
            ShutdownAsync().Forget(OnUnhandledBootException);
        }

        private void OnDestroy()
        {
            Application.quitting -= OnApplicationQuitting;
            if (Instance == this) Instance = null;
            _lifetimeCts?.Cancel();

            if (_shutdownCompleted) return;

            IGameApplication app = _application;
            _application = null;
            try { app?.Dispose(); }
            catch (Exception exception) { Debug.LogException(exception); }

            GameAssetPackageHost host = _assetHost;
            _assetHost = null;
            try { host?.Dispose(); }
            catch (Exception exception) { Debug.LogException(exception); }
        }

        private void SetState(GameBootState next)
        {
            State = next;
            Debug.Log($"[GameBootstrap] State -> {next}");
        }

        private static void OnUnhandledBootException(Exception exception)
        {
            if (exception is OperationCanceledException) return;
            Debug.LogException(exception);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            Instance = null;
        }

        private sealed class GameRuntimeEnvironment : IGameRuntimeEnvironment
        {
            private readonly GameAssetPackageHost _host;

            public GameRuntimeEnvironment(
                GameAssetPackageHost host,
                GameBootstrapConfig config,
                GameSceneCatalog sceneCatalog,
                SceneFlow sceneFlow,
                ISceneLifecycleBinder lifecycleBinder,
                ISceneTransitionPresenterBinder presenterBinder,
                PersistentSceneProvider persistentScene,
                SceneRootHost rootHost,
                ISceneLeaseProvider leaseProvider,
                GameSceneMemoryReclaim memoryReclaim,
                Func<CancellationToken, UniTask> requestQuit,
                Func<UniTask> releaseBootstrapScene)
            {
                _host = host;
                Config = config;
                SceneCatalog = sceneCatalog;
                SceneFlow = sceneFlow;
                LifecycleBinder = lifecycleBinder;
                PresenterBinder = presenterBinder;
                PersistentScene = persistentScene;
                RootHost = rootHost;
                LeaseProvider = leaseProvider;
                MemoryReclaim = memoryReclaim;
                RequestQuitAsync = requestQuit;
                ReleaseBootstrapSceneAsync = releaseBootstrapScene;
            }

            public IAssetModule AssetModule => _host.Module;
            public IAssetPackage AssetPackage => _host.Package;
            public IAssetSceneLoader SceneLoader => _host.SceneLoader;
            public GameSceneCatalog SceneCatalog { get; }
            public ISceneLeaseProvider LeaseProvider { get; }
            public IPersistentSceneProvider PersistentScene { get; }
            public SceneRootHost RootHost { get; }
            public SceneFlow SceneFlow { get; }
            public ISceneLifecycleBinder LifecycleBinder { get; }
            public ISceneTransitionPresenterBinder PresenterBinder { get; }
            public GameSceneMemoryReclaim MemoryReclaim { get; }
            public GameBootstrapConfig Config { get; }
            public Func<CancellationToken, UniTask> RequestQuitAsync { get; }
            public Func<UniTask> ReleaseBootstrapSceneAsync { get; }
        }
    }
}
