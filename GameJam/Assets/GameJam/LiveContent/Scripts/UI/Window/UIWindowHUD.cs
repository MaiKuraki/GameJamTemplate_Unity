using CycloneGames.UIFramework.Runtime;
using CycloneGames.Utility.Runtime;
using Cysharp.Threading.Tasks;
using R3;
using UnityEngine;
using UnityEngine.UI;
using GameJam.HotUpdate;

namespace GameJam.UI
{
    public class UIWindowHUD : UIWindow
    {
        IUIService uiService => Singleton<GameInstance>.Instance.UIService;

        [SerializeField] private Button button_InGameMenu;

        protected override void Awake()
        {
            base.Awake();

            button_InGameMenu.OnClickAsObservable().Subscribe(_ => InGameMenu()).AddTo(gameObject);
        }

        private void InGameMenu()
        {
            if (!uiService.TryGetWindow(UIWindowName.InGameMenu, out _))
            { 
                uiService.OpenAsync(UIWindowName.InGameMenu).Forget();
            }
        }
    }
}