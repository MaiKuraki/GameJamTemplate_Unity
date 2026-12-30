using GameJam.Runtime;

namespace GameJam.Scene
{
    /// <summary>
    /// Configuration-only fallback lifecycle for a StreamingScene route that has no custom lifecycle bound.
    /// All work is inherited from <see cref="StreamingSceneLifecycleBase"/>: it loads the route's SubSceneIDs,
    /// preloads PreloadLocations, and manages SceneLifetimeToken, UIScope and AssetScope cleanup on exit.
    /// Override StreamingSceneLifecycleBase and register via IGameContext.RegisterSceneLifecycle when a scene
    /// needs custom setup (world creation, opening specific windows, intro sequences, etc.).
    /// </summary>
    public sealed class DefaultSceneLifecycle : StreamingSceneLifecycleBase
    {
        public DefaultSceneLifecycle(GameRuntime runtime, string sceneID)
            : base(runtime, sceneID)
        {
        }
    }
}
