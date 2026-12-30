using CycloneGames.InputSystem.Runtime;
using CycloneGames.UIFramework.Runtime;
using CycloneGames.Utility.Runtime;
using GameJam.Input.Generated;
using R3;
using UnityEngine;
using UnityEngine.UI;
using GameJam.HotUpdate;
using Cysharp.Threading.Tasks;

namespace GameJam.UI
{
    public class UIWindowTutorial : GameJamUIWindow
    {
        private const string DEBUG_FLAG = "[UIWindowTutorial]";

        IUIService uiService => GameWindowContextResolver.Resolve(this)?.UIService;

        [SerializeField] Button button_Exit;
        [SerializeField] Image img_BackIcon;
        [SerializeField] InputDeviceIconSet iconSet_Back;

        InputManager inputManager => GameWindowContextResolver.Resolve(this)?.Input;
        private IInputPlayer cachedInputPlayer;
        private InputContext uiTitleContext;

        protected override void Awake()
        {
            base.Awake();

            cachedInputPlayer = inputManager.GetInputPlayer(0);

            button_Exit.onClick.AsObservable().Subscribe(_ => Exit()).AddTo(gameObject);

            BindInput();
        }

        private void BindInput()
        {
            if (uiTitleContext != null) return;

            var cancelCommand = new ActionCommand(Exit);

            uiTitleContext = CreateWindowContext(InputActions.ActionMaps.UIActions, InputActions.Contexts.UI)
                .AddBinding(cachedInputPlayer.GetButtonObservable(InputActions.Actions.UI_Cancel), cancelCommand)
                .AddTo(gameObject);

            cachedInputPlayer.GetActiveDeviceKindObservableForContext(uiTitleContext).Subscribe(OnDeviceChanged).AddTo(this);
            SetWindowInputContext(cachedInputPlayer, uiTitleContext);

            RefreshInputDisplay();
        }

        private void OnDeviceChanged(InputDeviceKind deviceKind)
        {
            RefreshInputDisplay();
        }

        private void RefreshInputDisplay()
        {
            UpdateCursorState();
            RefreshInputIcon();
        }

        private void RefreshInputIcon()
        {
            if (cachedInputPlayer == null) return;

            var kind = cachedInputPlayer.ActiveDeviceKind.CurrentValue;
            if (kind == InputDeviceKind.Gamepad)
            {
                img_BackIcon.sprite = iconSet_Back != null ? iconSet_Back.GetIcon(kind) : null;
            }
            else
            {
                img_BackIcon.sprite = iconSet_Back != null ? iconSet_Back.GetIcon(kind) : null;
            }
        }

        private void UpdateCursorState()
        {
            if (cachedInputPlayer == null) return;

            var kind = cachedInputPlayer.ActiveDeviceKind.CurrentValue;
            bool showCursor = kind == InputDeviceKind.KeyboardMouse || kind == InputDeviceKind.Touchscreen;
            Cursor.visible = showCursor;
            Cursor.lockState = showCursor ? CursorLockMode.None : CursorLockMode.Locked;
        }

        void Exit()
        {
            IUIService service = uiService;
            if (service != null) service.CloseAsync(UIWindowName.Tutorial).Forget();
        }
    }
}
