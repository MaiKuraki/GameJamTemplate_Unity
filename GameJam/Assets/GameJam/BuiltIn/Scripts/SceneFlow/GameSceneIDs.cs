namespace GameJam.AOT
{
    /// <summary>
    /// Stable logical identifiers for StreamingScenes. Business code navigates by these IDs, never by asset path.
    /// </summary>
    public static class GameSceneIDs
    {
        public const string Splash = "splash";
        public const string Title = "title";
        public const string Gameplay = "gameplay";

        /// <summary>
        /// Identifiers of SubScenes. SubScenes are loaded by their parent StreamingScene lifecycle as child leases,
        /// never pushed onto the scene history or activated via SceneFlow.SwitchToAsync.
        /// </summary>
        public static class SubScenes
        {
            public const string GameplayProto = "gameplay.proto";
            public const string GameplayLighting = "gameplay.lighting";
            public const string GameplayTerrain = "gameplay.terrain";
        }
    }
}
