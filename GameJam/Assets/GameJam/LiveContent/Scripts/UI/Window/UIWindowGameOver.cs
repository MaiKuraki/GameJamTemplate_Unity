using System;
using System.Collections.Generic;
using System.Threading;
using Coffee.UIEffects;
using CycloneGames.InputSystem.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.Input.Generated;
using R3;
using UnityEngine;
using UnityEngine.UI;

namespace GameJam.UI
{
    public class UIWindowGameOver : GameJamUIWindow
    {
        [SerializeField] private MenuNavigatorVertical menuNavigator;
        [SerializeField] private Button button_ReturnToTitle;

        private IInputPlayer _cachedInputPlayer;
        private InputContext _uiContext;
        private bool _viewInitialized;
        private bool _transitionRequested;

        protected override void OnOpening()
        {
            base.OnOpening();
            if (!_viewInitialized)
            {
                _cachedInputPlayer = GameContext?.Input != null ? GameContext.Input.GetInputPlayer(0) : null;
                InitializeNavigableMenu();
                BindInput();
                _viewInitialized = true;
            }

            _transitionRequested = false;
        }

        private void InitializeNavigableMenu()
        {
            if (menuNavigator == null) return;
            var setupData = new List<NavigableItemSetup>
            {
                new NavigableItemSetup { Button = button_ReturnToTitle, OnConfirm = ReturnToTitle, OnFocused = OnFocused, OnUnfocused = OnUnfocused },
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

        private void ReturnToTitle()
        {
            if (_transitionRequested || GameContext == null) return;
            ReturnToTitleAsyncFlow(GameContext.LifetimeToken).Forget();
        }

        private async UniTaskVoid ReturnToTitleAsyncFlow(CancellationToken ct)
        {
            _transitionRequested = true;
            try
            {
                bool ok = await GameContext.Flow.ReturnToTitleAsync(cancellationToken: ct);
                if (!ok) _transitionRequested = false;
            }
            catch (OperationCanceledException)
            {
                _transitionRequested = false;
            }
            catch (Exception exception)
            {
                _transitionRequested = false;
                Debug.LogWarning($"[UIWindowGameOver] ReturnToTitle failed: {exception.Message}");
            }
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
