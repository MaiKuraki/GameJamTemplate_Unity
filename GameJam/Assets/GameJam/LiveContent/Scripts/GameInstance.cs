using System;
using CycloneGames.AssetManagement.Runtime;
using CycloneGames.Factory.Runtime;
using CycloneGames.GameplayFramework.Runtime;
using CycloneGames.InputSystem.Runtime;
using CycloneGames.IO.Unity;
using CycloneGames.Logging;
using CycloneGames.Logging.Unity;
using CycloneGames.UIFramework.Runtime;
using CycloneGames.UIFramework.Runtime.Integrations;
using CycloneGames.Utility.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.AOT;
using GameJam.Bootstrap;
using GameJam.Core;
using GameJam.Service;
using GameJam.Service.Time;
using GameJam.Services.Config;
using GameJam.Services.Platform;
using GameJam.UI;
using UnityEngine;

namespace GameJam.HotUpdate
{
    public class GameInstance : IDisposable
    {
        private const string DEBUG_FLAG = "[GameInstance]";
        private const string UIFRAMEWORK_PREFAB_LOCATION = "Assets/GameJam/LiveContent/Prefabs/UI/UIFramework.prefab";
        private const string GAMEPLAY_CLOCK_HOST_NAME = "[GameplayClock]";
        internal bool IsInitialized { get; private set; }

        IAssetModule assetModule => Singleton<AddressablesModule>.Instance;
        IUIService uiService => UIService;
        IAssetPathBuilderFactory assetPathBuilderFactory => Singleton<GameJamAssetPathBuilderFactory>.Instance;
        IUnityObjectSpawner unityObjectSpawner => Singleton<DefaultUnityObjectSpawner>.Instance;
        IGraphicsSettingService graphicsSettingService => Singleton<GraphicsSettingService>.Instance;
        ILocalizationService localizationService => Singleton<LocalizationService>.Instance;
        IGameConfigService gameConfigService => Singleton<GameConfigService>.Instance;
        DeviceSettingsService deviceSettingsService => Singleton<DeviceSettingsService>.Instance;

        private string _defaultConfigName = "input_config.yaml";

        // UI camera bound to the main camera URP stack; guards against double binding.
        private Camera uiCameraStackBoundCamera;

        // Gameplay clock driver and its host live outside the UI hierarchy so UI rebuilds cannot destroy them.
        private GameObject _gameplayClockHost;
        private UnityGameplayClockDriver _gameplayClockDriver;

        public World World { get; private set; } = null;

        /// <summary>Composition root owns the UI service; business code reads it here instead of a global locator.</summary>
        public IUIService UIService { get; private set; }

        /// <summary>Gameplay time gate: pause and scale go through it, UI and audio do not follow.</summary>
        public IGameplayTimeService GameplayTime { get; private set; }

        /// <summary>Gameplay clock that stops while paused; gameplay reads it instead of Time.deltaTime.</summary>
        public IGameplayClock GameplayClock { get; private set; }

        /// <summary>Input manager created, initialized and disposed by the composition root; business code only reads it.</summary>
        public InputManager Input { get; private set; }

        private Input.GameJamPromptIconProvider _promptIcons;

        /// <summary>Prompt icon provider backed by the active asset package. Created on first use.</summary>
        public Input.GameJamPromptIconProvider PromptIcons
        {
            get
            {
                if (_promptIcons != null) return _promptIcons;
                IAssetPackage package = assetModule.GetPackage(AssetPackageName.DefaultPackage);
                if (package != null)
                {
                    _promptIcons = new Input.GameJamPromptIconProvider(package);
                }
                else
                {
                    GameJamLog.Channel.Error($"{DEBUG_FLAG} The default asset package is not ready; prompt icons cannot load.");
                }

                return _promptIcons;
            }
        }

        internal async UniTask Initialize()
        {
            if (IsInitialized) return;
            UnityEngine.Application.quitting += Dispose;

            // Install the logging backend (queue + Unity Console sink) before any service logs.
            LoggingBootstrap.Initialize();
            GameFeedback.Initialize();

            // Created before the UI framework: any window can push a pause as soon as it opens.
            InitializeGameplayTime();

            deviceSettingsService.Initialize("DeviceSettings.yaml", "Settings");
            deviceSettingsService.LoadSettings();

            InitializeGraphicSettings();
            await InitializeGameConfig();

            await InitializeLocalization();

            await InitializeUIFrameworkAsync();

            await InitializeInputAsync();


            IsInitialized = true;
        }

        // Three-layer wiring: the strategy only composes scale, the applier decides which clock carrier receives it,
        // the clock layer is what gameplay reads. Order matters: the applier captures the fixedDeltaTime baseline
        // before any scale is applied.
        private void InitializeGameplayTime()
        {
            var timeScaleApplier = new UnityTimeScaleApplier();

            // A future WorldTime carrier plugs in here by adding or replacing appliers; strategy and callers stay untouched.
            var applier = new CompositeGameplayTimeApplier(
                new IGameplayTimeApplier[] { timeScaleApplier });

            GameplayTime = new GameplayTimeService(applier);

            var clock = new GameplayClock();
            GameplayClock = clock;

            // The clock must not hang off UIRoot: UIRoot is instantiated from a prefab after this point and rebuilt on
            // scene changes, which would take the clock down with it.
            _gameplayClockHost = new GameObject(GAMEPLAY_CLOCK_HOST_NAME);
            UnityEngine.Object.DontDestroyOnLoad(_gameplayClockHost);
            _gameplayClockDriver = _gameplayClockHost.AddComponent<UnityGameplayClockDriver>();
            _gameplayClockDriver.Bind(clock, GameplayTime);
        }

        private async UniTask InitializeUIFrameworkAsync()
        {
            // UIFramework.prefab is loaded, instantiated and made persistent by the AssetResolver entry "uiframework",
            // which EnsureFoundationAsync already awaited. This is only the fallback for start paths without a resolver.
            UIRoot uiRoot = UnityEngine.Object.FindAnyObjectByType<UIRoot>(FindObjectsInactive.Include);
            if (uiRoot == null)
            {
                IAssetPackage fallbackPkg = assetModule.GetPackage(AssetPackageName.DefaultPackage);
                if (fallbackPkg == null)
                {
                    throw new InvalidOperationException($"{DEBUG_FLAG} Asset package is not ready for UI framework initialization.");
                }

                IAssetHandle<GameObject> uiFrameworkHandle = fallbackPkg.LoadAssetAsync<GameObject>(UIFRAMEWORK_PREFAB_LOCATION);
                await uiFrameworkHandle.Task;
                GameObject uiFrameworkPrefab = uiFrameworkHandle.Asset;
                if (uiFrameworkPrefab == null)
                {
                    uiFrameworkHandle.Dispose();
                    throw new InvalidOperationException($"{DEBUG_FLAG} Failed to load UI framework prefab at '{UIFRAMEWORK_PREFAB_LOCATION}'.");
                }

                // DontDestroyOnLoad only applies to root objects and UIRoot sits on a prefab child, so persist the
                // instance root or the whole UI hierarchy is unloaded with the scene.
                GameObject uiFrameworkInstance = UnityEngine.Object.Instantiate(uiFrameworkPrefab);
                uiFrameworkHandle.Dispose();
                uiRoot = uiFrameworkInstance.GetComponentInChildren<UIRoot>(true);
                if (uiRoot == null)
                {
                    UnityEngine.Object.Destroy(uiFrameworkInstance);
                    throw new InvalidOperationException($"{DEBUG_FLAG} UI framework prefab has no UIRoot component.");
                }
                UnityEngine.Object.DontDestroyOnLoad(uiFrameworkInstance);
            }

            // Bridge the AssetManagement package to the UI framework's asset provider contract.
            IAssetPackage pkg = assetModule.GetPackage(AssetPackageName.DefaultPackage);
            if (pkg == null)
            {
                throw new InvalidOperationException($"{DEBUG_FLAG} Asset package is not ready for UI framework initialization.");
            }
            var assetProvider = new AssetManagementUIWindowAssetProvider(
                pkg,
                new GameJamAssetPathBuilderFactory.GameJamUIAssetPathBuilder());

            UIService = new UIService(uiRoot, assetProvider, new UIServiceOptions());

            await BindUiCameraToMainCameraAsync(uiRoot);
        }

        // UIRoot persists for the session, so binding once is enough; a rebuilt main camera must re-bind.
        private async UniTask BindUiCameraToMainCameraAsync(UIRoot uiRoot)
        {
            Camera uiCamera = uiRoot.UICamera;
            if (uiCamera == null)
            {
                GameJamLog.Channel.Warning($"{DEBUG_FLAG} UIRoot has no UICamera; UI camera stack binding skipped.");
                return;
            }

            MainCamera mainCamera = null;
            for (int i = 0; i < 120 && mainCamera == null; i++)
            {
                mainCamera = MainCamera.Get();
                if (mainCamera == null) await UniTask.Yield(PlayerLoopTiming.Update);
            }

            if (mainCamera == null)
            {
                GameJamLog.Channel.Error($"{DEBUG_FLAG} MainCamera unavailable after wait; UICamera was NOT added to the camera stack.");
                return;
            }

            // Detach the previous reference when UIRoot is rebuilt so the stack never holds a destroyed camera.
            if (uiCameraStackBoundCamera != null)
            {
                mainCamera.RemoveCameraFromStack(uiCameraStackBoundCamera);
            }

            // UI renders last: append to the overlay stack.
            mainCamera.AddCameraToStack(uiCamera, mainCamera.CameraStackCount);
            uiCameraStackBoundCamera = uiCamera;
            GameJamLog.Channel.Info($"{DEBUG_FLAG} UICamera bound to main camera stack (index {mainCamera.CameraStackCount - 1}).");
        }

        private async UniTask InitializeGameConfig()
        {
            IAssetPackage pkg = assetModule.GetPackage(AssetPackageName.DefaultPackage);
            if (pkg == null)
            {
                throw new InvalidOperationException($"{DEBUG_FLAG} Asset package is not ready for game config initialization.");
            }

            await gameConfigService.InitializeGlobalAsync(pkg);
        }

        private async UniTask InitializeLocalization()
        {
            await localizationService.InitializeAsync();
            localizationService.SetLanguageIndex(deviceSettingsService.Settings.Localization.LanguageIndex);
        }

        private void InitializeGraphicSettings()
        {
            graphicsSettingService.SetRenderResolution(
                shortEdgeResolution: GetClampedResolutionHeight()
            );
            Screen.fullScreen = deviceSettingsService.Settings.Graphics.IsFullScreen;

            graphicsSettingService.SetTargetFrameRate(
                deviceSettingsService.Settings.Graphics.TargetFrameRate
            );
            graphicsSettingService.SetVSyncCount(
                deviceSettingsService.Settings.Graphics.VSyncCount
            );
            graphicsSettingService.SetQualityLevel(
                deviceSettingsService.Settings.Graphics.QualityLevel
            );
        }

        private int GetClampedResolutionHeight()
        {
            int targetHeight = deviceSettingsService.Settings.Graphics.ResolutionHeight;

            // Protect against setting resolution larger than screen native resolution (e.g. 1080p on Steam Deck 800p)
            // But only if we have valid display info
            if (Display.main.systemHeight > 0 && targetHeight > Display.main.systemHeight)
            {
                return Display.main.systemHeight;
            }
            return targetHeight;
        }

        async UniTask InitializeInputAsync()
        {
            string defaultConfigUri = UnityFileUri.Create($"Settings/{_defaultConfigName}", UnityFileLocation.StreamingAssets);
            Input = new InputManager();

            // Always start from the StreamingAssets default config; no user store is supplied.
            InputSystemLoadResult loadResult = await InputSystemLoader.LoadAndInitializeAsync(
                new UriInputConfigurationSource(),
                defaultConfigUri,
                userStore: null,
                userKey: null,
                Input);
            if (!loadResult.IsSuccess)
            {
                throw new InvalidOperationException(
                    $"{DEBUG_FLAG} Input initialization failed: {loadResult.Status} {loadResult.Error}");
            }

            Input.JoinSinglePlayer(0);
        }

        public void Dispose()
        {
            UnityEngine.Application.quitting -= Dispose;

            deviceSettingsService.SaveSettings();
            gameConfigService.Reset();
            GameFeedback.Shutdown();

            // Tear the clock driver down before the strategy: the reverse order leaves the driver reading a disposed
            // service on its final frame.
            TeardownGameplayClock();

            // Disposing the strategy resets the applier, so timeScale always returns to 1.
            GameplayTime?.Dispose();
            GameplayTime = null;

            Input?.Dispose();
            Input = null;

            World = null;
        }

        private void TeardownGameplayClock()
        {
            if (_gameplayClockDriver != null)
            {
                _gameplayClockDriver.Unbind();
                _gameplayClockDriver = null;
            }

            if (_gameplayClockHost != null)
            {
                UnityEngine.Object.Destroy(_gameplayClockHost);
                _gameplayClockHost = null;
            }

            GameplayClock = null;
        }

        public void SetWorld(World world) => World = world;
    }
}
