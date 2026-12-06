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

namespace GameJam.UI
{
    public class UIWindowGameOver : GameJamUIWindow
    {
        private const string DEBUG_FLAG = "[UIWindowGameOver]";

        IUIService uiService => Singleton<GameJam.HotUpdate.GameInstance>.Instance.UIService;

        [SerializeField] private MenuNavigatorVertical menuNavigator;
        [SerializeField] private Button button_ReturnToTitle;

        IAssetModule assetModule => Singleton<AddressablesModule>.Instance;
        InputManager inputManager => Singleton<GameJam.HotUpdate.GameInstance>.Instance.Input;
        private IInputPlayer cachedInputPlayer;
        private InputContext uiTitleContext;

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

        private void InitializeNavigableMenu()
        {
            var setupData = new List<NavigableItemSetup>
            {
                new NavigableItemSetup{Button = button_ReturnToTitle, OnConfirm = ReturnToTitle, OnFocused = OnFocused, OnUnfocused = OnUnfucused },
            };

            menuNavigator.Initialize(setupData, focusIndicator: null, allowLooping: false, defaultFocusIndex: 0, autoSubscribeButtonClick: true, focusIndicatorOnTop: true, inputPlayer: cachedInputPlayer);
        }

        private void BindInput()
        {
            if (uiTitleContext != null) return;

            var navigatorMoveCommand = new ThrottledMoveCommand(menuNavigator.Navigate, 150);
            var confirmCommand = new ActionCommand(menuNavigator.ConfirmSelection);

            uiTitleContext = CreateWindowContext(InputActions.ActionMaps.UIActions, InputActions.Contexts.UI)
                .AddBinding(cachedInputPlayer.GetVector2Observable(InputActions.Actions.UI_FocusMove), navigatorMoveCommand)
                .AddBinding(cachedInputPlayer.GetButtonObservable(InputActions.Actions.UI_Confirm), confirmCommand)
                .AddTo(gameObject);

            SetWindowInputContext(cachedInputPlayer, uiTitleContext);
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
