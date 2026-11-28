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

        // 已绑定到主相机 URP 栈的 UICamera 引用(用于重复绑定防御)。
        private Camera uiCameraStackBoundCamera;

        // 玩法时钟驱动与它的宿主：不属于 UI 层级，UI 重建时不能牵连时钟。
        private GameObject _gameplayClockHost;
        private UnityGameplayClockDriver _gameplayClockDriver;

        public World World { get; private set; } = null;

        /// <summary>组合根持有 UI 服务；所有业务代码从此处取用，不设全局定位器。</summary>
        public IUIService UIService { get; private set; }

        /// <summary>玩法时间闸门：暂停与倍率统一经由它，UI 与音频不跟随。</summary>
        public IGameplayTimeService GameplayTime { get; private set; }

        /// <summary>玩法时钟：暂停即停止推进，玩法代码读它而不是 Time.deltaTime。</summary>
        public IGameplayClock GameplayClock { get; private set; }

        /// <summary>输入管理器：由组合根创建、初始化和释放，业务代码只读引用。</summary>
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

            // 早于 UI 框架创建：任何窗口一打开就可能压暂停。
            InitializeGameplayTime();

            deviceSettingsService.Initialize("DeviceSettings.yaml", "Settings");
            deviceSettingsService.LoadSettings();

            InitializeGraphicSettings();
            await InitializeGameConfig();

            await InitializeLocalization();

            await InitializeUIFrameworkAsync();

            await InitializeInputAsync();

            // GameJamLog.Channel.Info($"{DEBUG_FLAG} Initialize GameInstance.");

            IsInitialized = true;
        }

        // 三层装配：策略层只合成倍率，应用层决定写到哪个时钟载体，时钟层给玩法代码读。
        // 顺序不能换：applier 要在倍率被改动前抓 fixedDeltaTime 基线。
        private void InitializeGameplayTime()
        {
            var timeScaleApplier = new UnityTimeScaleApplier();

            // 将来 WorldTime 接管时间时，在这里追加/替换 applier 即可，策略层与调用方零改动。
            var applier = new CompositeGameplayTimeApplier(
                new IGameplayTimeApplier[] { timeScaleApplier });

            GameplayTime = new GameplayTimeService(applier);

            var clock = new GameplayClock();
            GameplayClock = clock;

            // 时钟不能挂在 UIRoot 上：UIRoot 由 prefab 创建且晚于本方法，重建时会连带时钟一起销毁。
            _gameplayClockHost = new GameObject(GAMEPLAY_CLOCK_HOST_NAME);
            UnityEngine.Object.DontDestroyOnLoad(_gameplayClockHost);
            _gameplayClockDriver = _gameplayClockHost.AddComponent<UnityGameplayClockDriver>();
            _gameplayClockDriver.Bind(clock, GameplayTime);
        }

        private async UniTask InitializeUIFrameworkAsync()
        {
            // UIFramework.prefab 由 AssetResolver(条目 "uiframework")负责加载、实例化并
            // DontDestroyOnLoad —— EnsureFoundationAsync 已等待其完成,此处直接复用。
            // 仅在找不到实例时(例如无 AssetResolver 的启动路径)才由 GameInstance 兜底加载。
            UIRoot uiRoot = UnityEngine.Object.FindFirstObjectByType<UIRoot>(FindObjectsInactive.Include);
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

                // 注意:DontDestroyOnLoad 只对根对象生效;UIRoot 组件挂在 prefab 的子物体上,
                // 必须持久化实例的根,否则整棵 UI 层级会跟随所在场景被卸载。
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

        // UIRoot 是 DDOL 持久对象,绑定一次即可;主相机销毁重建时需重新绑定。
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

            // UIRoot 重建时先摘除旧引用,避免栈内出现已销毁相机。
            if (uiCameraStackBoundCamera != null)
            {
                mainCamera.RemoveCameraFromStack(uiCameraStackBoundCamera);
            }

            // UI 是最上层内容:插到 overlay 栈末尾,保证最后渲染。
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
                // GameJamLog.Channel.Info($"{DEBUG_FLAG} Clamping resolution height from {targetHeight} to {Display.main.systemHeight} for current display.");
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

            // 先拆时钟驱动，再释放策略层：反序会让驱动在最后一帧读到已释放的 service。
            TeardownGameplayClock();

            // 策略层释放会把 applier 复位，timeScale 一定回到 1。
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
