using System;
using System.Collections.Generic;
using Coffee.UIEffects;
using CycloneGames.InputSystem.Runtime;
using CycloneGames.Logging;
using GameJam.Bootstrap;
using CycloneGames.UIFramework.Runtime;
using CycloneGames.Utility.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.Input.Generated;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Components;
using UnityEngine.UI;
using GameJam.HotUpdate;

namespace GameJam.UI
{
    public class UIWindowTwoStepConfirmation : GameJamUIWindow
    {
        private const string DEBUG_FLAG = "[UIWindowTwoStepConfirmation]";

        IUIService uiService => Singleton<GameJam.HotUpdate.GameInstance>.Instance.UIService;
        InputManager inputManager => Singleton<GameJam.HotUpdate.GameInstance>.Instance.Input;

        [SerializeField] private Transform ContentTextTF;
        [SerializeField] private Button Button_Confirm;
        [SerializeField] private Button Button_Cancel;
        [SerializeField] private MenuNavigatorHorizontal menuNavigator;

        private TMP_Text Text_Content;
        private Action ConfirmAction;
        private Action CancelAction;
        private LocalizeStringEvent localizeStringEvent;
        private IInputPlayer cachedInputPlayer;
        private InputContext uiTitleContext;
        private bool isInitialized = false;

        protected override void Awake()
        {
            base.Awake();

            cachedInputPlayer = inputManager.GetInputPlayer(0);

            Text_Content = ContentTextTF?.GetComponent<TMP_Text>();
            localizeStringEvent = ContentTextTF?.GetComponent<LocalizeStringEvent>();
            localizeStringEvent?.OnUpdateString.AddListener(OnContentUpdate);
            Text_Content.alpha = 0;

            InitializeNavigableMenu();
            BindInput();
        }

        public void Initialize(string ContentLocalizationKey, Action InConfirmAction, Action InCancelAction)
        {
            if (isInitialized)
            {
                GameJamLog.Channel.Error($"{DEBUG_FLAG} already initialized, you cant initialized in twice during dialogue lifetime.");
                return;
            }
            isInitialized = true;

            LocalizedString localizedString = new LocalizedString { TableReference = "GameJam_TwoStepConfirmation", TableEntryReference = ContentLocalizationKey };
            localizeStringEvent.StringReference = localizedString;

            this.ConfirmAction = InConfirmAction;
            this.CancelAction = InCancelAction;
        }

        private void InitializeNavigableMenu()
        {
            var setupData = new List<HorizontalNavItemSetup>
            {
                new HorizontalNavItemSetup{Button = Button_Cancel, OnConfirm = ClickCancel, OnFocused = OnFocused, OnUnfocused = OnUnfucused },
                new HorizontalNavItemSetup{Button = Button_Confirm, OnConfirm = ClickConfirm, OnFocused = OnFocused, OnUnfocused = OnUnfucused },
            };

            menuNavigator.Initialize(setupData, focusIndicator: null, allowLooping: false, defaultFocusIndex: 0, autoSubscribeButtonClick: true, focusIndicatorOnTop: true, inputPlayer: cachedInputPlayer);
        }

        private void BindInput()
        {
            if (uiTitleContext != null) return;

            var navigatorMoveCommand = new ThrottledMoveCommand(menuNavigator.Navigate, 150);
            var confirmCommand = new ActionCommand(menuNavigator.ConfirmSelection);
            var cancelCommand = new ActionCommand(ClickCancel);

            uiTitleContext = CreateWindowContext(InputActions.ActionMaps.UIActions, InputActions.Contexts.UI)
                .AddBinding(cachedInputPlayer.GetVector2Observable(InputActions.Actions.UI_FocusMove), navigatorMoveCommand)
                .AddBinding(cachedInputPlayer.GetButtonObservable(InputActions.Actions.UI_Confirm), confirmCommand)
                .AddBinding(cachedInputPlayer.GetButtonObservable(InputActions.Actions.UI_Cancel), cancelCommand)
                .AddTo(gameObject);

            SetWindowInputContext(cachedInputPlayer, uiTitleContext);
        }

        private void OnContentUpdate(string value)
        {
            Text_Content.SetText(value);
            Text_Content.alpha = 1;
        }

        private void ClickConfirm()
        {
            ConfirmAction?.Invoke();
        }

        private void ClickCancel()
        {
            CancelAction?.Invoke();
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
