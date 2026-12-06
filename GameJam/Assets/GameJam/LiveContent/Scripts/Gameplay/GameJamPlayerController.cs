using CycloneGames.GameplayFramework.Runtime;
using CycloneGames.InputSystem.Runtime;
using CycloneGames.UIFramework.Runtime;
using CycloneGames.Utility.Runtime;
using GameJam.Input.Generated;
using GameJam.UI;
using R3;
using UnityEngine;
using GameJam.HotUpdate;
using Cysharp.Threading.Tasks;

namespace GameJam.Gameplay
{
    public class GameJamPlayerController : PlayerController
    {
        private const string DEBUG_FLAG = "[GameJamPlayerController]";

        IUIService uiService => Singleton<GameJam.HotUpdate.GameInstance>.Instance.UIService;
        InputManager inputManager => Singleton<GameJam.HotUpdate.GameInstance>.Instance.Input;

        private IInputPlayer cachedInputPlayer;
        private InputContext PCContext;
        private IInputContextLease PCContextLease;

        protected override void Awake()
        {
            base.Awake();

            cachedInputPlayer = inputManager.GetInputPlayer(0);

            BindInput();
        }

        private void BindInput()
        {
            if (PCContext != null) return;
            if (cachedInputPlayer == null) return;

            var triggerGameplayMenuCommand = new ActionCommand(TriggerGameplayMenu);

            PCContext = new InputContext(InputActions.ActionMaps.PlayerActions, InputActions.Contexts.Gameplay)
                .AddBinding(cachedInputPlayer.GetButtonObservable(InputActions.Actions.Gameplay_TriggerInGameMenu), triggerGameplayMenuCommand)
                .AddTo(gameObject);

            PCContextLease = cachedInputPlayer.AcquireContextLease(PCContext, this);
        }

        private void TriggerGameplayMenu()
        {
            //  TODO: may pause game

            if (!uiService.TryGetWindow(UIWindowName.InGameMenu, out _))
                uiService.OpenAsync(UIWindowName.InGameMenu).Forget();
        }
    }
}
