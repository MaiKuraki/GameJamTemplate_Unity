namespace GameJam.Scene
{
    public readonly struct ScenePath
    {
        public const string Splash = "Assets/GameJam/LiveContent/Scenes/Scene_Splash.unity";
        public const string SimpleTransition = "Assets/GameJam/LiveContent/Scenes/Transition/Scene_SimpleTransition.unity";
        public const string GridWipe = "Assets/GameJam/LiveContent/Scenes/Transition/Scene_GridWipe.unity";
        public const string Title = "Assets/GameJam/LiveContent/Scenes/Scene_Title.unity";
        public readonly struct Gameplay
        {
            public const string GameplayMain = "Assets/GameJam/LiveContent/Scenes/Gameplay/Scene_Gameplay.unity";
            public const string GameplayLight = "Assets/GameJam/LiveContent/Scenes/Gameplay/Scene_Gameplay_Light.unity";
            public const string GameplayTerrain = "Assets/GameJam/LiveContent/Scenes/Gameplay/Scene_Gameplay_Terrain.unity";
        }
        public readonly struct Proto
        {
            public const string GameplayProto = "Assets/GameJam/_PROTO/Scenes/Scene_Gameplay_Proto.unity";
        }
    }
}