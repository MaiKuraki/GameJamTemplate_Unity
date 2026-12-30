using System;
using System.Collections.Generic;
using System.Threading;
using Coffee.UIEffects;
using CycloneGames.InputSystem.Runtime;
using CycloneGames.UIFramework.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.Input.Generated;
using R3;
using GameJam.Service.Time;
using UnityEngine;
using UnityEngine.UI;

namespace GameJam.UI
{
    public class UIWindowInGameMenu : GameJamUIWindow
    {
        [SerializeField] private MenuNavigatorVertical menuNavigator;
        [SerializeField] private Button button_BackGame;
        [SerializeField] private Button button_ReturnToTitle;

        private IInputPlayer _cachedInputPlayer;
        private InputContext _uiContext;
        private GameplayTimeHandle _pauseHandle;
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

        protected override void OnOpened()
        {
            base.OnOpened();
            IGameplayTimeService service = GameContext?.GameplayTime;
            if (service != null)
                _pauseHandle = service.PushPause(this);
        }

        protected override void OnClosed()
        {
            ReleasePause();
            base.OnClosed();
        }

        private void OnDisable()
        {
            // Direct destruction skips OnClosed; fallback keeps timeScale off 0.
            ReleasePause();
        }

        private void ReleasePause()
        {
            _pauseHandle.Dispose();
            _pauseHandle = default;
            GameContext?.GameplayTime?.ReleaseAll(this);
        }

        private void InitializeNavigableMenu()
        {
            if (menuNavigator == null) return;
            var setupData = new List<NavigableItemSetup>
            {
                new NavigableItemSetup { Button = button_BackGame, OnConfirm = ClosePipe, OnFocused = OnFocused, OnUnfocused = OnUnfocused },
                new NavigableItemSetup { Button = button_ReturnToTitle, OnConfirm = ReturnToTitle, OnFocused = OnFocused, OnUnfocused = OnUnfocused },
            };

            menuNavigator.Initialize(
                setupData,
                focusIndicator: null,
                allowLooping: true,
                defaultFocusIndex: 0,
                autoSubscribeButtonClick: true,
                focusIndicatorOnTop: true,
                inputPlayer: _cachedInputPlayer);
        }

        private void BindInput()
        {
            if (_uiContext != null || _cachedInputPlayer == null) return;

            _uiContext = CreateWindowContext(InputActions.ActionMaps.UIActions, InputActions.Contexts.UI)
                .AddBinding(_cachedInputPlayer.GetVector2Observable(InputActions.Actions.UI_FocusMove), new ThrottledMoveCommand(OnNavigatorMove, 150))
                .AddBinding(_cachedInputPlayer.GetButtonObservable(InputActions.Actions.UI_Confirm), new ActionCommand(OnNavigatorConfirm))
                .AddBinding(_cachedInputPlayer.GetButtonObservable(InputActions.Actions.UI_Cancel), new ActionCommand(OnCancel))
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

        private void OnCancel()
        {
            if (IsInputTop) ClosePipe();
        }

        private void ClosePipe()
        {
            CloseSelfAsync().Forget();
        }

        private void ReturnToTitle()
        {
            if (_transitionRequested || GameContext == null) return;
            ReturnToTitleFlowAsync(GameContext.LifetimeToken).Forget();
        }

        private async UniTaskVoid ReturnToTitleFlowAsync(CancellationToken ct)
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
                Debug.LogWarning($"[UIWindowInGameMenu] ReturnToTitle failed: {exception.Message}");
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
