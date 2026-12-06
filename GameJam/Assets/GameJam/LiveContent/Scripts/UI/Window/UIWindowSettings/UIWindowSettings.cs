using System;
using System.Collections.Generic;
using CycloneGames.InputSystem.Runtime;
using CycloneGames.Logging;
using GameJam.Bootstrap;
using GameJam.Services.Platform;
using CycloneGames.UIFramework.Runtime;
using CycloneGames.Utility.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.Input.Generated;
using GameJam.Service;
using R3;
using UnityEngine;
using UnityEngine.UI;
using GameJam.HotUpdate;

namespace GameJam.UI
{
    public class UIWindowSettings : GameJamUIWindow
    {
        private const string DEBUG_FLAG = "[UIWindowSettings]";
        IUIService uiService => Singleton<GameJam.HotUpdate.GameInstance>.Instance.UIService;
        DeviceSettingsService deviceSettingsService => Singleton<DeviceSettingsService>.Instance;


        [SerializeField] Button button_Exit;

        [SerializeField] Transform TF_TabsMenuRoot;
        [SerializeField] RectTransform RTF_TabsMenuGamePadIndicator;
        [SerializeField] MenuNavigatorHorizontal navigator_TabsMenu;
        // [SerializeField] Transform TF_TabsNavigationIndicator;

        [SerializeField] Toggle Tgl_Audio;
        [SerializeField] Toggle Tgl_Graphics;
        [SerializeField] Transform TF_AudioTab;
        [SerializeField] Transform TF_GraphicsTab;

        [Header("Input Indicator Icons")]
        [SerializeField] Image img_SwitchLeftIcon;
        [SerializeField] Image img_SwitchRightIcon;
        [SerializeField] Image img_BackIcon;
        [SerializeField] InputDeviceIconSet iconSet_SwitchLeft;
        [SerializeField] InputDeviceIconSet iconSet_SwitchRight;
        [SerializeField] InputDeviceIconSet iconSet_Back;

        [Header("Child Pages")]
        [SerializeField] AudioSettingsPage audioSettingsPage;
        [SerializeField] GraphicsSettingsPage graphicsSettingsPage;

        private ToggleGroup toggleGroup;

        InputManager inputManager => Singleton<GameJam.HotUpdate.GameInstance>.Instance.Input;
        private IInputPlayer cachedInputPlayer;
        private InputContext uiTitleContext;

        private RectTransform RTF_TabsMenuRootRect => TF_TabsMenuRoot.GetComponent<RectTransform>();

        protected override void Awake()
        {
            base.Awake();

            cachedInputPlayer = inputManager.GetInputPlayer(0);

            toggleGroup = TF_TabsMenuRoot.GetComponent<ToggleGroup>();

            button_Exit.OnClickAsObservable().Subscribe(_ => CloseWindow()).AddTo(gameObject);
        }

        void Start()
        {
            InitializeToggleGroup();
        }

        protected override void OnOpened()
        {
            base.OnOpened();

            // 在打开时压上下文：Start 只保证「对象创建时」执行一次，
            // 输入层的顺序必须跟窗口打开顺序一致。
            BindInput();
        }

        protected override void OnClosed()
        {
            base.OnClosed();

            deviceSettingsService.SaveSettings();
        }

        private void BindInput()
        {
            if (uiTitleContext != null) return;

            var cancelCommand = new ActionCommand(OnCancel);
            var switchTabToLeftCommand = new ActionCommand(SwitchTabToLeft);
            var switchTabToRightCommand = new ActionCommand(SwitchTabToRight);
            var navigatorMoveCommand = new ThrottledMoveCommand(OnNavigatorMove, 150);
            var confirmCommand = new ActionCommand(OnNavigatorConfirm);

            uiTitleContext = CreateWindowContext(InputActions.ActionMaps.UIActions, InputActions.Contexts.UI)
                .AddBinding(cachedInputPlayer.GetButtonObservable(InputActions.Actions.UI_Cancel), cancelCommand)
                .AddBinding(cachedInputPlayer.GetButtonObservable(InputActions.Actions.UI_TabSwitchLeft), switchTabToLeftCommand)
                .AddBinding(cachedInputPlayer.GetButtonObservable(InputActions.Actions.UI_TabSwitchRight), switchTabToRightCommand)
                .AddBinding(cachedInputPlayer.GetVector2Observable(InputActions.Actions.UI_FocusMove), navigatorMoveCommand)
                .AddBinding(cachedInputPlayer.GetButtonObservable(InputActions.Actions.UI_Confirm), confirmCommand)
                .AddTo(gameObject);

            cachedInputPlayer.GetActiveDeviceKindObservableForContext(uiTitleContext).Subscribe(OnDeviceChanged).AddTo(this);
            SetWindowInputContext(cachedInputPlayer, uiTitleContext);

            RefreshInputDisplay();
        }

        void RefreshInputDisplay()
        {
            RefreshInputIcons();
        }

        private void OnDeviceChanged(InputDeviceKind deviceKind)
        {
            RefreshInputDisplay();
        }

        private void RefreshInputIcons()
        {
            if (cachedInputPlayer == null) return;

            var kind = cachedInputPlayer.ActiveDeviceKind.CurrentValue;
            if (kind == InputDeviceKind.Gamepad)
            {
                img_SwitchLeftIcon.sprite = iconSet_SwitchLeft != null ? iconSet_SwitchLeft.GetIcon(kind) : null;
                img_SwitchRightIcon.sprite = iconSet_SwitchRight != null ? iconSet_SwitchRight.GetIcon(kind) : null;
                img_BackIcon.sprite = iconSet_Back != null ? iconSet_Back.GetIcon(kind) : null;
            }
            else
            {
                img_SwitchLeftIcon.sprite = iconSet_SwitchLeft != null ? iconSet_SwitchLeft.GetIcon(kind) : null;
                img_SwitchRightIcon.sprite = iconSet_SwitchRight != null ? iconSet_SwitchRight.GetIcon(kind) : null;
                img_BackIcon.sprite = iconSet_Back != null ? iconSet_Back.GetIcon(kind) : null;
            }
        }

        private void InitializeToggleGroup()
        {
            TF_AudioTab.gameObject.SetActive(false);
            TF_GraphicsTab.gameObject.SetActive(false);

            Tgl_Audio.group = toggleGroup;
            Tgl_Graphics.group = toggleGroup;

            Action onSelectAudio = () =>
            {
                if (Tgl_Audio.isOn) return;
                Tgl_Audio.isOn = true;

                if (TF_AudioTab != null) TF_AudioTab?.gameObject?.SetActive(true);
                if (TF_GraphicsTab != null) TF_GraphicsTab?.gameObject?.SetActive(false);
            };
            Action onSelectGraphics = () =>
            {
                if (Tgl_Graphics.isOn) return;
                Tgl_Graphics.isOn = true;

                if (TF_AudioTab != null) TF_AudioTab?.gameObject?.SetActive(false);
                if (TF_GraphicsTab != null) TF_GraphicsTab?.gameObject?.SetActive(true);
            };

            var tabsMenuSetupData = new List<HorizontalNavItemSetup>
            {
                new HorizontalNavItemSetup{Toggle = Tgl_Audio, OnConfirm = onSelectAudio },
                new HorizontalNavItemSetup{Toggle = Tgl_Graphics, OnConfirm = onSelectGraphics },
            };

            navigator_TabsMenu.Initialize(tabsMenuSetupData,
                focusIndicator: null,
                allowLooping: false,
                defaultFocusIndex: 0,
                autoSubscribeButtonClick: true,
                focusIndicatorOnTop: false,
                inputPlayer: cachedInputPlayer);

            TF_AudioTab?.gameObject?.SetActive(true);

            //  Sync GamePad indicator width
            SyncGamePadIndicatorWidthAsync().Forget();
            
            // Initialize child pages with input player
            if (audioSettingsPage != null) audioSettingsPage.Initialize(cachedInputPlayer);
            if (graphicsSettingsPage != null) graphicsSettingsPage.InitializeOptionsSwitcher(cachedInputPlayer).Forget();
        }

        async UniTask SyncGamePadIndicatorWidthAsync()
        {
            await UniTask.DelayFrame(1);
            if (RTF_TabsMenuGamePadIndicator != null && RTF_TabsMenuRootRect != null)
            {
                RTF_TabsMenuGamePadIndicator.sizeDelta = new Vector2(RTF_TabsMenuRootRect.rect.width + 20, RTF_TabsMenuGamePadIndicator.rect.height);
            }
        }

        private void CloseWindow()
        {
            uiService.CloseAsync(UIWindowName.Settings).Forget();
        }

        private void OnCancel()
        {
            if (!IsInputTop) return;
            CloseWindow();
        }

        private void SwitchTabToLeft()
        {
            if (!IsInputTop) return;
            navigator_TabsMenu.Navigate(new Vector2(-1, 0));
            navigator_TabsMenu.ConfirmSelection();
        }

        private void SwitchTabToRight()
        {
            if (!IsInputTop) return;
            navigator_TabsMenu.Navigate(new Vector2(1, 0));
            navigator_TabsMenu.ConfirmSelection();
        }

        #region Child Page Input Routing
        /// <summary>
        /// Routes navigation input to the currently active tab's navigator.
        /// </summary>
        private void OnNavigatorMove(Vector2 direction)
        {
            if (!IsInputTop) return;

            if (Tgl_Audio.isOn && audioSettingsPage != null)
            {
                audioSettingsPage.GetNavigator()?.Navigate(direction);
            }
            else if (Tgl_Graphics.isOn && graphicsSettingsPage != null)
            {
                graphicsSettingsPage.GetNavigator()?.Navigate(direction);
            }
        }

        /// <summary>
        /// Routes confirm input to the currently active tab's navigator.
        /// </summary>
        private void OnNavigatorConfirm()
        {
            if (!IsInputTop) return;

            if (Tgl_Audio.isOn && audioSettingsPage != null)
            {
                audioSettingsPage.GetNavigator()?.ConfirmSelection();
            }
            else if (Tgl_Graphics.isOn && graphicsSettingsPage != null)
            {
                graphicsSettingsPage.GetNavigator()?.ConfirmSelection();
            }
        }
        #endregion

        #region MenuNavigator (Tabs)
        void OnFocusedTabsMenu(Transform targetTF)
        {

        }

        void OnUnfucusedTabsMenu(Transform targetTF)
        {
            // TF_TabsNavigationIndicator?.gameObject?.SetActive(false);
        }
        #endregion
    }
}
