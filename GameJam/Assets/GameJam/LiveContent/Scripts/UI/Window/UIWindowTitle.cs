using System.Collections.Generic;
using Coffee.UIEffects;
using CycloneGames.AssetManagement.Runtime;
using CycloneGames.AssetManagement.Runtime.Integrations.Navigathena;
using CycloneGames.InputSystem.Runtime;
using GameJam.Services.Platform;
using CycloneGames.UIFramework.Runtime;
using CycloneGames.Utility.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.AOT;
using GameJam.AssetManagement;
using GameJam.Input.Generated;
using GameJam.Scene;
using GameJam.Service;
using MackySoft.Navigathena.SceneManagement;
using R3;
using TMPro;
using UnityStarter.UI;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using GameJam.HotUpdate;
using GameJam.Bootstrap;
using CycloneGames.Logging;

namespace GameJam.UI
{
    public class UIWindowTitle : GameJamUIWindow
    {
        private const string DEBUG_FLAG = "[UIWindowTitle]";
        IAssetModule assetModule => Singleton<AddressablesModule>.Instance;
        IUIService uiService => Singleton<GameJam.HotUpdate.GameInstance>.Instance.UIService;
        ILocalizationService localizationService => Singleton<LocalizationService>.Instance;
        DeviceSettingsService deviceSettingsService => Singleton<DeviceSettingsService>.Instance;
        InputManager inputManager => Singleton<GameJam.HotUpdate.GameInstance>.Instance.Input;
        private IInputPlayer cachedInputPlayer;
        private InputContext uiTitleContext;

        [SerializeField] private MenuNavigatorVertical menuNavigator;
        [SerializeField] private AppVersionInfo appVersionInfo;

        [CycloneGames.Utility.Runtime.PropertyGroup("Menu Item", true, 24)]
        [SerializeField] private Button button_Continue;
        [SerializeField] private Button button_Start;
        [SerializeField] private Button button_Settings;
        [SerializeField] private Button button_Language;
        [SerializeField] private Button button_Tutorial;
        [SerializeField] private Button button_Credits;
        [SerializeField] private Button button_ExitGame;

        [Header("Language Controls")]
        [SerializeField] private Button Button_SwitchLanguageBack;
        [SerializeField] private Button Button_SwitchLanguageNext;
        [SerializeField] private TMP_Text Text_LanguageDisplay;


        void Start()
        {
            cachedInputPlayer = inputManager?.GetInputPlayer(0);

            appVersionInfo?.UpdateVersionDisplayEvent?.Invoke(assetModule)
                .AttachExternalCancellation(this.GetCancellationTokenOnDestroy())
                .Forget();

            localizationService.OnLanguageChanged -= UpdateLanguageDisplay;
            localizationService.OnLanguageChanged += UpdateLanguageDisplay;
            UpdateLanguageDisplay();

            InitializeNavigableMenu();
            BindInput();

            bool hasSaveData = false; // TODO: 接入存档检查，否则 Continue 按钮始终隐藏
            button_Continue?.gameObject?.SetActive(hasSaveData);
        }

        protected override void OnDestroy()
        {
            localizationService.OnLanguageChanged -= UpdateLanguageDisplay;
            base.OnDestroy();
        }

        private void OnEnable()
        {
            if (cachedInputPlayer != null)
            {
                InitializeNavigableMenu();
            }
        }

        private void InitializeNavigableMenu()
        {
            var setupData = new List<NavigableItemSetup>
            {
                new NavigableItemSetup{Button = button_Continue, OnConfirm = ContinuePlay, OnFocused = OnFocused, OnUnfocused = OnUnfucused },
                new NavigableItemSetup{Button = button_Start, OnConfirm = StartNewGame, OnFocused = OnFocused, OnUnfocused = OnUnfucused },
                new NavigableItemSetup{Button = button_Settings, OnConfirm = Settings, OnFocused = OnFocused, OnUnfocused = OnUnfucused },
                new NavigableItemSetup{Button = button_Language, OnConfirm = Language, OnFocused = OnFocused, OnUnfocused = OnUnfucused, OnNavigateLeft = ChangeLanguageBack, OnNavigateRight = ChangeLanguageNext },
                new NavigableItemSetup{Button = button_Tutorial, OnConfirm = Tutorial, OnFocused = OnFocused, OnUnfocused = OnUnfucused },
                new NavigableItemSetup{Button = button_Credits, OnConfirm = Credits, OnFocused = OnFocused, OnUnfocused = OnUnfucused },
                new NavigableItemSetup{Button = button_ExitGame, OnConfirm = ExitGame, OnFocused = OnFocused, OnUnfocused = OnUnfucused },
            };

            menuNavigator.Initialize(setupData, focusIndicator: null, allowLooping: false, defaultFocusIndex: 0, autoSubscribeButtonClick: true, focusIndicatorOnTop: true, inputPlayer: cachedInputPlayer);

            Button_SwitchLanguageBack.OnClickAsObservable().Subscribe(_ => ChangeLanguageBack()).AddTo(Button_SwitchLanguageBack?.gameObject);
            Button_SwitchLanguageNext.OnClickAsObservable().Subscribe(_ => ChangeLanguageNext()).AddTo(Button_SwitchLanguageNext?.gameObject);
        }

        void BindInput()
        {
            if (uiTitleContext != null) return;
            if (cachedInputPlayer == null) return;

            var navigatorMoveCommand = new ThrottledMoveCommand(OnNavigatorMove, 150);
            var confirmCommand = new ActionCommand(OnNavigatorConfirm);

            uiTitleContext = CreateWindowContext(InputActions.ActionMaps.UIActions, InputActions.Contexts.UI)
                .AddBinding(cachedInputPlayer.GetVector2Observable(InputActions.Actions.UI_FocusMove), navigatorMoveCommand)
                .AddBinding(cachedInputPlayer.GetButtonObservable(InputActions.Actions.UI_Confirm), confirmCommand)
                .AddTo(gameObject);

            SetWindowInputContext(cachedInputPlayer, uiTitleContext);
        }

        // While a child window (settings, tutorial) is open the title menu stops taking navigation.
        private void OnNavigatorMove(Vector2 direction)
        {
            if (!IsInputTop) return;
            menuNavigator.Navigate(direction);
        }

        private void OnNavigatorConfirm()
        {
            if (!IsInputTop) return;
            menuNavigator.ConfirmSelection();
        }

        void ContinuePlay()
        {

        }

        void StartNewGame()
        {
            if (button_Start) button_Start.interactable = false;

            EnterGameplay().Forget();
        }

        void Settings()
        {
            if (!uiService.TryGetWindow(UIWindowName.Settings, out _))
                uiService.OpenAsync(UIWindowName.Settings).Forget();
        }

        void Language()
        {
            ChangeLanguageNext();
        }

        void Tutorial()
        {
            if (!uiService.TryGetWindow(UIWindowName.Tutorial, out _))
                uiService.OpenAsync(UIWindowName.Tutorial).Forget();
        }

        void Credits()
        {
            if (!uiService.TryGetWindow(UIWindowName.Credits, out _))
                uiService.OpenAsync(UIWindowName.Credits).Forget();
        }

        void ExitGame()
        {
            string windowName = UIWindowName.TwoStepConfirmationOverlayMenu;
            if (!uiService.TryGetWindow(windowName, out _))
            {
                OpenExitConfirmationAsync(windowName).Forget();
            }
        }

        private async UniTaskVoid OpenExitConfirmationAsync(string windowName)
        {
            UIWindow window = await uiService.OpenAsync(windowName);
            if (window is not UIWindowTwoStepConfirmation confirmationWindow)
            {
                return;
            }

            OnUnfucused(button_ExitGame?.transform);
            string two_confirm_window_name = windowName;
            confirmationWindow.Initialize(
                ContentLocalizationKey: "TS_QUIT_GAME_CONFIRM",
                InConfirmAction: QuitGame,
                InCancelAction: () =>
                {
                    uiService.CloseAsync(two_confirm_window_name).Forget();
                    OnFocused(button_ExitGame?.transform);
                });
        }

        private void ChangeLanguageBack()
        {
            int newIndex = localizationService.CycleToPreviousLanguage();
            deviceSettingsService.UpdateSettings((ref DeviceSettings settings) =>
            {
                var localizationData = settings.Localization;
                localizationData.LanguageIndex = newIndex;
                settings.SetLocalization(localizationData);
            });
            deviceSettingsService.SaveSettings();
        }

        private void ChangeLanguageNext()
        {
            int newIndex = localizationService.CycleToNextLanguage();
            deviceSettingsService.UpdateSettings((ref DeviceSettings settings) =>
            {
                var localizationData = settings.Localization;
                localizationData.LanguageIndex = newIndex;
                settings.SetLocalization(localizationData);
            });
            deviceSettingsService.SaveSettings();
        }

        private void UpdateLanguageDisplay()
        {
            Text_LanguageDisplay?.SetText(localizationService.GetCurrentLanguageDisplayName());
        }

        private async UniTask EnterGameplay()
        {
            var pkg = assetModule.GetPackage(AssetPackageName.DefaultPackage);
            AssetManagementSceneIdentifier sceneIdentifier = new AssetManagementSceneIdentifier(
                pkg.AsSceneLoader(),
                ScenePath.Gameplay.GameplayMain,
                LoadSceneMode.Additive,
                true,
                GameJamAssetRuntimeLabels.Buckets.Scene.Gameplay);
            AssetManagementSceneIdentifier sceneGridWipe = new AssetManagementSceneIdentifier(
                pkg.AsSceneLoader(),
                ScenePath.GridWipe,
                LoadSceneMode.Additive,
                true,
                GameJamAssetRuntimeLabels.Buckets.Scene.Transition);

            await GlobalSceneNavigator.Instance.Push(
                scene: sceneIdentifier,
                interruptOperation: GameJamAssetCacheRuntime.CreateSceneTransitionOperation(pkg),
                transitionDirector: new GridWipeTransitionDirector(
                    sceneIdentifier: sceneGridWipe,
                    data: new GridWipeTransitionData(
                        enterDuration: 0.5f,
                        exitDuration: 0.5f,
                        loadingDelay: 1f,
                        enterPattern: GridWipePattern.LeftToRight,
                        exitPattern: GridWipePattern.Random,
                        enterAnim: GridWipeTileAnim.Shrink,
                        exitAnim: GridWipeTileAnim.ShrinkAndFade))
            );
        }

        private void QuitGame()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        #region MenuNavigator
        void OnFocused(Transform targetTF)
        {
            var uiEffect = targetTF.GetComponent<UIEffect>();
            if (uiEffect != null)
            {
                uiEffect.shadowFade = 0.6f;
            }
        }

        void OnUnfucused(Transform targetTF)
        {
            var uiEffect = targetTF.GetComponent<UIEffect>();
            if (uiEffect != null)
            {
                uiEffect.shadowFade = 0f;
            }
        }
        #endregion
    }
}
