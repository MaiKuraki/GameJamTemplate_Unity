using System.Collections.Generic;
using Coffee.UIEffects;
using CycloneGames.AssetManagement.Runtime;
using CycloneGames.AssetManagement.Runtime.Integrations.Navigathena;
using CycloneGames.InputSystem.Runtime;
using CycloneGames.UIFramework.Runtime;
using CycloneGames.Utility.Runtime;
using GameJam.AOT;
using GameJam.AssetManagement;
using GameJam.Input.Generated;
using GameJam.Scene;
using MackySoft.Navigathena.SceneManagement;
using R3;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using GameJam.HotUpdate;
using GameJam.Service.Time;
using Cysharp.Threading.Tasks;

namespace GameJam.UI
{
    public class UIWindowInGameMenu : GameJamUIWindow
    {
        IUIService uiService => Singleton<GameJam.HotUpdate.GameInstance>.Instance.UIService;
        IAssetModule assetModule => Singleton<AddressablesModule>.Instance;
        IGameplayTimeService gameplayTime => Singleton<GameJam.HotUpdate.GameInstance>.Instance.GameplayTime;

        [SerializeField] private MenuNavigatorVertical menuNavigator;
        [SerializeField] Button button_BackGame;
        [SerializeField] Button button_ReturnToTitle;

        InputManager inputManager => Singleton<GameJam.HotUpdate.GameInstance>.Instance.Input;
        private IInputPlayer cachedInputPlayer;
        private InputContext uiTitleContext;
        private GameplayTimeHandle _pauseHandle;

        protected override void Awake()
        {
            base.Awake();

            cachedInputPlayer = inputManager.GetInputPlayer(0);

            InitializeNavigableMenu();

            BindInput();
        }

        private void OnEnable()
        {
            if (cachedInputPlayer != null)
            {
                InitializeNavigableMenu();
            }
        }

        protected override void OnOpened()
        {
            base.OnOpened();

            IGameplayTimeService service = gameplayTime;
            if (service != null)
            {
                _pauseHandle = service.PushPause(this);
            }
        }

        protected override void OnClosed()
        {
            base.OnClosed();
            ReleasePause();
        }

        private void OnDisable()
        {
            // OnClosed does not run when the window is destroyed directly; this fallback keeps timeScale off 0.
            ReleasePause();
        }

        private void ReleasePause()
        {
            _pauseHandle.Dispose();
            _pauseHandle = default;
            gameplayTime?.ReleaseAll(this);
        }

        private void InitializeNavigableMenu()
        {
            var setupData = new List<NavigableItemSetup>
            {
                new NavigableItemSetup { Button = button_BackGame, OnConfirm = ClosePipe, OnFocused = OnFocused, OnUnfocused = OnUnfucused },
                new NavigableItemSetup { Button = button_ReturnToTitle, OnConfirm = ReturnToTitle, OnFocused = OnFocused, OnUnfocused = OnUnfucused },
            };

            menuNavigator.Initialize(
                setupData: setupData,
                focusIndicator: null,
                allowLooping: true,
                defaultFocusIndex: 0,
                autoSubscribeButtonClick: true,
                focusIndicatorOnTop: true,
                inputPlayer: cachedInputPlayer);
        }

        void BindInput()
        {
            if (uiTitleContext != null) return;

            var navigatorMoveCommand = new ThrottledMoveCommand(OnNavigatorMove, 150);
            var confirmCommand = new ActionCommand(OnNavigatorConfirm);
            var cancelCommand = new ActionCommand(OnCancel);

            uiTitleContext = CreateWindowContext(InputActions.ActionMaps.UIActions, InputActions.Contexts.UI)
                .AddBinding(cachedInputPlayer.GetVector2Observable(InputActions.Actions.UI_FocusMove), navigatorMoveCommand)
                .AddBinding(cachedInputPlayer.GetButtonObservable(InputActions.Actions.UI_Confirm), confirmCommand)
                .AddBinding(cachedInputPlayer.GetButtonObservable(InputActions.Actions.UI_Cancel), cancelCommand)
                .AddTo(gameObject);

            SetWindowInputContext(cachedInputPlayer, uiTitleContext);
        }

        // While an overlay window (confirmation, etc.) is open the pause menu stops taking navigation and cancel.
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

        private void OnCancel()
        {
            if (!IsInputTop) return;
            ClosePipe();
        }

        private void ClosePipe()
        {
            uiService.CloseAsync(UIWindowName.InGameMenu).Forget();
        }

        bool bStartSceneTransition = false;
        private void ReturnToTitle()
        {
            if (bStartSceneTransition) return;
            bStartSceneTransition = true;

            var pkg = assetModule.GetPackage(AssetPackageName.DefaultPackage);
            AssetManagementSceneIdentifier sceneTitle = new AssetManagementSceneIdentifier(
                pkg.AsSceneLoader(),
                ScenePath.Title,
                LoadSceneMode.Additive,
                true,
                GameJamAssetRuntimeLabels.Buckets.Scene.Title);
            AssetManagementSceneIdentifier sceneTransition = new AssetManagementSceneIdentifier(
                pkg.AsSceneLoader(),
                ScenePath.SimpleTransition,
                LoadSceneMode.Additive,
                true,
                GameJamAssetRuntimeLabels.Buckets.Scene.Transition);
            GlobalSceneNavigator.Instance.Push(
                scene: sceneTitle,
                interruptOperation: GameJamAssetCacheRuntime.CreateSceneTransitionOperation(pkg),
                transitionDirector: new SimpleTransitionDirector(
                    sceneIdentifier: sceneTransition,
                    transitionDisplayData: new TransitionDisplayData(0.25f, 0.25f)));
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
