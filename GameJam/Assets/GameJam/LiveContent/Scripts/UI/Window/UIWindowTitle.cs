using System;
using System.Collections.Generic;
using System.Threading;
using Coffee.UIEffects;
using CycloneGames.InputSystem.Runtime;
using CycloneGames.UIFramework.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.Input.Generated;
using GameJam.Service;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace GameJam.UI
{
    public class UIWindowTitle : GameJamUIWindow
    {
        private const string DEBUG_FLAG = "[UIWindowTitle]";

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

        private ILocalizationService _localizationService;
        private DeviceSettingsService _deviceSettingsService;
        private IInputPlayer _cachedInputPlayer;
        private InputContext _uiTitleContext;
        private bool _viewInitialized;
        private bool _transitionRequested;

        protected override void OnOpening()
        {
            base.OnOpening();

            if (!_viewInitialized)
            {
                _localizationService = GameContext?.Localization;
                _deviceSettingsService = GameContext?.DeviceSettings;
                _cachedInputPlayer = GameContext?.Input != null ? GameContext.Input.GetInputPlayer(0) : null;

                if (_localizationService != null)
                {
                    _localizationService.OnLanguageChanged -= UpdateLanguageDisplay;
                    _localizationService.OnLanguageChanged += UpdateLanguageDisplay;
                }

                InitializeNavigableMenu();
                BindInput();

                if (Button_SwitchLanguageBack != null)
                    Button_SwitchLanguageBack.OnClickAsObservable().Subscribe(_ => ChangeLanguageBack()).AddTo(gameObject);
                if (Button_SwitchLanguageNext != null)
                    Button_SwitchLanguageNext.OnClickAsObservable().Subscribe(_ => ChangeLanguageNext()).AddTo(gameObject);

                _viewInitialized = true;
            }

            if (appVersionInfo != null && GameContext != null)
            {
                appVersionInfo.UpdateVersionDisplayEvent?.Invoke(GameContext.AssetModule)
                    .AttachExternalCancellation(OpenInfo.LifetimeToken.CanBeCanceled ? OpenInfo.LifetimeToken : GameContext.LifetimeToken)
                    .Forget();
            }

            UpdateLanguageDisplay();
            if (button_Start != null) button_Start.interactable = true;
            _transitionRequested = false;

            bool hasSaveData = false; // TODO: wire save-data check when persistence module is added.
            if (button_Continue != null) button_Continue.gameObject.SetActive(hasSaveData);
        }

        protected override void OnDestroy()
        {
            if (_localizationService != null)
                _localizationService.OnLanguageChanged -= UpdateLanguageDisplay;
            base.OnDestroy();
        }

        private void InitializeNavigableMenu()
        {
            if (menuNavigator == null) return;

            var setupData = new List<NavigableItemSetup>
            {
                new NavigableItemSetup { Button = button_Continue, OnConfirm = ContinuePlay, OnFocused = OnFocused, OnUnfocused = OnUnfocused },
                new NavigableItemSetup { Button = button_Start, OnConfirm = StartNewGame, OnFocused = OnFocused, OnUnfocused = OnUnfocused },
                new NavigableItemSetup { Button = button_Settings, OnConfirm = Settings, OnFocused = OnFocused, OnUnfocused = OnUnfocused },
                new NavigableItemSetup { Button = button_Language, OnConfirm = Language, OnFocused = OnFocused, OnUnfocused = OnUnfocused, OnNavigateLeft = ChangeLanguageBack, OnNavigateRight = ChangeLanguageNext },
                new NavigableItemSetup { Button = button_Tutorial, OnConfirm = Tutorial, OnFocused = OnFocused, OnUnfocused = OnUnfocused },
                new NavigableItemSetup { Button = button_Credits, OnConfirm = Credits, OnFocused = OnFocused, OnUnfocused = OnUnfocused },
                new NavigableItemSetup { Button = button_ExitGame, OnConfirm = ExitGame, OnFocused = OnFocused, OnUnfocused = OnUnfocused },
            };

            menuNavigator.Initialize(
                setupData,
                focusIndicator: null,
                allowLooping: false,
                defaultFocusIndex: 0,
                autoSubscribeButtonClick: true,
                focusIndicatorOnTop: true,
                inputPlayer: _cachedInputPlayer);
        }

        private void BindInput()
        {
            if (_uiTitleContext != null || _cachedInputPlayer == null) return;

            var moveCommand = new ThrottledMoveCommand(OnNavigatorMove, 150);
            var confirmCommand = new ActionCommand(OnNavigatorConfirm);

            _uiTitleContext = CreateWindowContext(InputActions.ActionMaps.UIActions, InputActions.Contexts.UI)
                .AddBinding(_cachedInputPlayer.GetVector2Observable(InputActions.Actions.UI_FocusMove), moveCommand)
                .AddBinding(_cachedInputPlayer.GetButtonObservable(InputActions.Actions.UI_Confirm), confirmCommand)
                .AddTo(gameObject);

            SetWindowInputContext(_cachedInputPlayer, _uiTitleContext);
        }

        private void OnNavigatorMove(Vector2 direction)
        {
            if (!IsInputTop || menuNavigator == null) return;
            menuNavigator.Navigate(direction);
        }

        private void OnNavigatorConfirm()
        {
            if (!IsInputTop || menuNavigator == null) return;
            menuNavigator.ConfirmSelection();
        }

        private void ContinuePlay()
        {
            // Reserved for save-data continuation.
        }

        private void StartNewGame()
        {
            if (_transitionRequested || GameContext == null) return;
            StartGameFlowAsync(GameContext.LifetimeToken).Forget();
        }

        private async UniTaskVoid StartGameFlowAsync(CancellationToken cancellationToken)
        {
            _transitionRequested = true;
            if (button_Start != null) button_Start.interactable = false;

            try
            {
                await GameContext.Flow.StartGameAsync(cancellationToken: cancellationToken);
            }
            catch (OperationCanceledException)
            {
                // Scene left or application shutting down.
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"{DEBUG_FLAG} StartGame failed: {exception.Message}");
            }
            finally
            {
                _transitionRequested = false;
                if (button_Start != null) button_Start.interactable = true;
            }
        }

        private void Settings()
        {
            OpenChildAsync(UIWindowName.Settings, cancellationToken: LifetimeTokenSafe()).Forget();
        }

        private void Tutorial()
        {
            OpenChildAsync(UIWindowName.Tutorial, cancellationToken: LifetimeTokenSafe()).Forget();
        }

        private void Credits()
        {
            OpenChildAsync(UIWindowName.Credits, cancellationToken: LifetimeTokenSafe()).Forget();
        }

        private void Language()
        {
            ChangeLanguageNext();
        }

        private void ExitGame()
        {
            if (GameContext == null) return;
            OnUnfocused(button_ExitGame != null ? button_ExitGame.transform : null);
            GameContext.UI.OpenConfirmationAsync(
                new ConfirmationRequest(
                    "TS_QUIT_GAME_CONFIRM",
                    QuitGame,
                    onCancel: () => OnFocused(button_ExitGame != null ? button_ExitGame.transform : null)),
                UIWindowName.TwoStepConfirmationOverlayMenu,
                LifetimeTokenSafe()).Forget();
        }

        private void QuitGame()
        {
            if (GameContext != null)
                GameContext.Flow.RequestQuitAsync(CancellationToken.None).Forget();
        }

        private void ChangeLanguageBack()
        {
            if (_localizationService == null || _deviceSettingsService == null) return;
            int newIndex = _localizationService.CycleToPreviousLanguage();
            _deviceSettingsService.UpdateSettings((ref DeviceSettings settings) =>
            {
                var data = settings.Localization;
                data.LanguageIndex = newIndex;
                settings.SetLocalization(data);
            });
            _deviceSettingsService.SaveSettings();
        }

        private void ChangeLanguageNext()
        {
            if (_localizationService == null || _deviceSettingsService == null) return;
            int newIndex = _localizationService.CycleToNextLanguage();
            _deviceSettingsService.UpdateSettings((ref DeviceSettings settings) =>
            {
                var data = settings.Localization;
                data.LanguageIndex = newIndex;
                settings.SetLocalization(data);
            });
            _deviceSettingsService.SaveSettings();
        }

        private void UpdateLanguageDisplay()
        {
            if (Text_LanguageDisplay != null && _localizationService != null)
                Text_LanguageDisplay.SetText(_localizationService.GetCurrentLanguageDisplayName());
        }

        private CancellationToken LifetimeTokenSafe()
        {
            return GameContext != null ? GameContext.LifetimeToken : CancellationToken.None;
        }

        private void OnFocused(Transform targetTF)
        {
            if (targetTF == null) return;
            var uiEffect = targetTF.GetComponent<UIEffect>();
            if (uiEffect != null) uiEffect.shadowFade = 0.6f;
        }

        private void OnUnfocused(Transform targetTF)
        {
            if (targetTF == null) return;
            var uiEffect = targetTF.GetComponent<UIEffect>();
            if (uiEffect != null) uiEffect.shadowFade = 0f;
        }
    }
}
