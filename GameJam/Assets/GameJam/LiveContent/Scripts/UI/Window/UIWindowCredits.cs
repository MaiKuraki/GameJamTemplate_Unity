using CycloneGames.UIFramework.Runtime;
using UnityEngine;
using UnityEngine.UI;
using R3;
using CycloneGames.Utility.Runtime;
using CycloneGames.InputSystem.Runtime;
using GameJam.Input.Generated;
using GameJam.HotUpdate;
using Cysharp.Threading.Tasks;

namespace GameJam.UI
{
    public class UIWindowCredits : GameJamUIWindow
    {
        private const string DEBUG_FLAG = "[UIWindowCredits]";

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
            RefreshInputIcon();
        }

        private void RefreshInputIcon()
        {
            if (cachedInputPlayer == null) return;

            if (iconSet_Back == null) return;
            Sprite sprite = iconSet_Back.GetIcon(cachedInputPlayer.ActiveDeviceKind.CurrentValue);
            img_BackIcon.sprite = sprite;
            img_BackIcon.enabled = sprite != null;
        }

        void Exit()
        {
            IUIService service = uiService;
            if (service != null) service.CloseAsync(UIWindowName.Credits).Forget();
        }
    }
}
