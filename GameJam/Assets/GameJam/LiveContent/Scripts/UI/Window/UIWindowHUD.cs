using CycloneGames.UIFramework.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.Runtime;
using R3;
using UnityEngine;
using UnityEngine.UI;

namespace GameJam.UI
{
    public class UIWindowHUD : UIWindow, IGameWindowInitializer, IGameWindowPolicy
    {
        [SerializeField] private Button button_InGameMenu;

        public IGameContext GameContext { get; private set; }
        public bool CloseOnSceneExit => true;
        public bool SupportsBack => false;

        public void Initialize(IGameContext context, WindowOpenInfo openInfo)
        {
            GameContext = context;
        }

        protected override void Awake()
        {
            base.Awake();
            if (button_InGameMenu != null)
                button_InGameMenu.OnClickAsObservable().Subscribe(_ => OpenInGameMenu()).AddTo(gameObject);
        }

        private void OpenInGameMenu()
        {
            IGameUIService ui = GameContext != null ? GameContext.UI : GameRuntimeBridge.Current?.UI;
            if (ui == null) return;
            if (!ui.TryGetWindow(UIWindowName.InGameMenu, out _))
                ui.OpenAsync(UIWindowName.InGameMenu, null, WindowId).Forget();
        }

        protected override void OnDestroy()
        {
            GameContext = null;
            base.OnDestroy();
        }
    }
}
