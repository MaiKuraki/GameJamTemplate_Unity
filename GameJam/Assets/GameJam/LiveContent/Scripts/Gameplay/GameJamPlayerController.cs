using CycloneGames.GameplayFramework.Runtime;
using CycloneGames.InputSystem.Runtime;
using CycloneGames.UIFramework.Runtime;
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

        GameJam.Runtime.IGameContext RuntimeContext => GameJam.Runtime.GameRuntimeBridge.Current;
        InputManager inputManager => RuntimeContext != null ? RuntimeContext.Input : null;

        private IInputPlayer cachedInputPlayer;
        private InputContext PCContext;
        private IInputContextLease PCContextLease;

        protected override void Awake()
        {
            base.Awake();

            InputManager manager = inputManager;
            cachedInputPlayer = manager != null ? manager.GetInputPlayer(0) : null;
            if (cachedInputPlayer != null) BindInput();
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
            var ui = RuntimeContext != null ? RuntimeContext.UI : null;
            if (ui != null && !ui.TryGetWindow(UIWindowName.InGameMenu, out _))
                ui.OpenAsync(UIWindowName.InGameMenu, null, UIWindowName.HUD).Forget();
        }

        protected new void OnDestroy()
        {
            try
            {
                PCContextLease?.Dispose();
                PCContextLease = null;
                PCContext = null;
            }
            finally
            {
                // PlayerController.OnDestroy is non-virtual; explicitly invoke base cleanup so GameMode,
                // LocalPlayer, CameraContext, CameraManager and SpectatorPawn teardown is never skipped.
                base.OnDestroy();
            }
        }
    }
}
