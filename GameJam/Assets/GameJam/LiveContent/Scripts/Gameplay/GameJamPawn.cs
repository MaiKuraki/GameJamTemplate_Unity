using CycloneGames.GameplayFramework.Runtime;
using CycloneGames.InputSystem.Runtime;
using CycloneGames.UIFramework.Runtime;
using CycloneGames.Utility.Runtime;
using GameJam.UI;
using UnityEngine;

namespace GameJam.Gameplay
{
    public class GameJamPawn : Pawn
    {
        IUIService uiService => Singleton<GameJam.HotUpdate.GameInstance>.Instance.UIService;
        InputManager inputManager => Singleton<GameJam.HotUpdate.GameInstance>.Instance.Input;
        private IInputPlayer cachedInputPlayer;
        private InputContext uiTitleContext;

        [SerializeField] private Transform TF_InfoMountPoint;

        PooledBattleUnitWidget cachedBattleUnitWidget;
        UIWindowBattleInfo cachedBattleInfoWindow;

        // The newer Pawn merges PossessedBy and UnPossessed into one controller-change hook: oldController is null
        // on gaining control and newController is null on losing it.
        protected override void NotifyControllerChanged(Controller oldController, Controller newController)
        {
            base.NotifyControllerChanged(oldController, newController);

            if (newController != null)
            {
                UIWindowBattleInfo battleInfo = uiService.TryGetWindow(UIWindowName.BattleInfo, out UIWindow battleInfoWindow)
                    ? battleInfoWindow as UIWindowBattleInfo
                    : null;
                if (battleInfo == null)
                {
                    return;
                }

                cachedBattleInfoWindow = battleInfo;
                cachedBattleUnitWidget = battleInfo.RegisterUnitInfo(TF_InfoMountPoint, "Player");
                if (cachedBattleUnitWidget != null)
                {
                    cachedBattleUnitWidget.SetHP(100);
                }
            }
            else
            {
                if (cachedBattleInfoWindow != null && cachedBattleUnitWidget != null)
                {
                    cachedBattleInfoWindow.UnregisterUnitInfo(cachedBattleUnitWidget);
                }

                cachedBattleInfoWindow = null;
                cachedBattleUnitWidget = null;
            }
        }
    }
}
