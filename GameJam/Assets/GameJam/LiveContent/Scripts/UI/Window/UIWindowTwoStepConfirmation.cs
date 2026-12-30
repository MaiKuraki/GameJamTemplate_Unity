using System;
using System.Collections.Generic;
using Coffee.UIEffects;
using CycloneGames.InputSystem.Runtime;
using CycloneGames.UIFramework.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.Input.Generated;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Components;
using UnityEngine.UI;

namespace GameJam.UI
{
    /// <summary>
    /// Modal confirmation dialog. Receives ConfirmationRequest through OpenInfo on open and through
    /// OnReuseWithContext when an already-open instance is reused, then closes itself once on Confirm/Cancel/Back
    /// before invoking the callback, so callers never manage a second close for the same dialog.
    /// </summary>
    public class UIWindowTwoStepConfirmation : GameJamUIWindow, IGameBackHandler
    {
        [SerializeField] private Transform ContentTextTF;
        [SerializeField] private Button Button_Confirm;
        [SerializeField] private Button Button_Cancel;
        [SerializeField] private MenuNavigatorHorizontal menuNavigator;

        private TMP_Text _textContent;
        private LocalizeStringEvent _localizeStringEvent;
        private IInputPlayer _cachedInputPlayer;
        private InputContext _uiContext;
        private ConfirmationRequest _request;
        private bool _viewInitialized;
        private bool _handled;

        protected override void OnOpening()
        {
            base.OnOpening();
            if (!_viewInitialized)
            {
                _cachedInputPlayer = GameContext?.Input != null ? GameContext.Input.GetInputPlayer(0) : null;
                _textContent = ContentTextTF != null ? ContentTextTF.GetComponent<TMP_Text>() : null;
                _localizeStringEvent = ContentTextTF != null ? ContentTextTF.GetComponent<LocalizeStringEvent>() : null;
                if (_localizeStringEvent != null)
                    _localizeStringEvent.OnUpdateString.AddListener(OnContentUpdate);

                InitializeNavigableMenu();
                BindInput();
                _viewInitialized = true;
            }

            _handled = false;
            if (OpenInfo.TryGetContext(out ConfirmationRequest openRequest) && openRequest != null)
                SetRequest(openRequest);
            else if (_request != null)
                SetRequest(_request);
        }

        public override void OnReuseWithContext(object context)
        {
            base.OnReuseWithContext(context);
            if (context is ConfirmationRequest request)
                SetRequest(request);
        }

        public void SetRequest(ConfirmationRequest request)
        {
            if (request == null) return;
            _request = request;
            _handled = false;

            if (_localizeStringEvent != null)
            {
                _localizeStringEvent.StringReference = new LocalizedString
                {
                    TableReference = "GameJam_TwoStepConfirmation",
                    TableEntryReference = request.ContentLocalizationKey,
                };
            }
            else if (_textContent != null)
            {
                _textContent.SetText(request.ContentLocalizationKey);
                _textContent.alpha = 1f;
            }
        }

        public bool HandleBack()
        {
            if (!IsInputTop) return false;
            ClickCancel();
            return true;
        }

        private void InitializeNavigableMenu()
        {
            if (menuNavigator == null) return;
            var setupData = new List<HorizontalNavItemSetup>
            {
                new HorizontalNavItemSetup { Button = Button_Cancel, OnConfirm = ClickCancel, OnFocused = OnFocused, OnUnfocused = OnUnfocused },
                new HorizontalNavItemSetup { Button = Button_Confirm, OnConfirm = ClickConfirm, OnFocused = OnFocused, OnUnfocused = OnUnfocused },
            };

            menuNavigator.Initialize(setupData, focusIndicator: null, allowLooping: false, defaultFocusIndex: 0,
                autoSubscribeButtonClick: true, focusIndicatorOnTop: true, inputPlayer: _cachedInputPlayer);
        }

        private void BindInput()
        {
            if (_uiContext != null || _cachedInputPlayer == null) return;
            _uiContext = CreateWindowContext(InputActions.ActionMaps.UIActions, InputActions.Contexts.UI)
                .AddBinding(_cachedInputPlayer.GetVector2Observable(InputActions.Actions.UI_FocusMove), new ThrottledMoveCommand(OnNavigatorMove, 150))
                .AddBinding(_cachedInputPlayer.GetButtonObservable(InputActions.Actions.UI_Confirm), new ActionCommand(OnNavigatorConfirm))
                .AddBinding(_cachedInputPlayer.GetButtonObservable(InputActions.Actions.UI_Cancel), new ActionCommand(ClickCancel))
                .AddTo(gameObject);

            SetWindowInputContext(_cachedInputPlayer, _uiContext);
        }

        private void OnNavigatorMove(Vector2 direction)
        {
            if (IsInputTop && menuNavigator != null) menuNavigator.Navigate(direction);
        }

        private void OnNavigatorConfirm()
        {
            if (IsInputTop && menuNavigator != null) menuNavigator.ConfirmSelection();
        }

        private void OnContentUpdate(string value)
        {
            if (_textContent == null) return;
            _textContent.SetText(value);
            _textContent.alpha = 1f;
        }

        private void ClickConfirm()
        {
            if (_handled) return;
            _handled = true;
            Action action = _request != null ? _request.OnConfirm : null;
            _request = null;
            CloseSelfAsync().Forget();
            action?.Invoke();
        }

        private void ClickCancel()
        {
            if (_handled) return;
            _handled = true;
            Action action = _request != null ? _request.OnCancel : null;
            _request = null;
            CloseSelfAsync().Forget();
            action?.Invoke();
        }

        protected override void OnDestroy()
        {
            if (_localizeStringEvent != null)
                _localizeStringEvent.OnUpdateString.RemoveListener(OnContentUpdate);
            base.OnDestroy();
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
