using System;
using System.Collections.Generic;

namespace GameJam.AOT
{
    /// <summary>
    /// Validated scene route lookup keyed by logical scene ID, built solely from the routes in
    /// <see cref="GameBootstrapConfig.SceneRoutes"/>. Built-in code defaults are only an Editor authoring template,
    /// never merged at runtime; deleting a route from the asset removes it from the catalog.
    /// </summary>
    public sealed class GameSceneCatalog
    {
        private readonly Dictionary<string, GameSceneRoute> _byID = new Dictionary<string, GameSceneRoute>(StringComparer.Ordinal);
        private readonly List<GameSceneRoute> _routes = new List<GameSceneRoute>();

        public GameSceneCatalog(IEnumerable<GameSceneRoute> routes)
        {
            if (routes != null)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (GameSceneRoute route in routes)
                {
                    ValidateRoute(route);
                    if (!seen.Add(route.SceneID))
                    {
                        throw new InvalidOperationException($"Duplicate scene route in configuration: '{route.SceneID}'.");
                    }

                    _routes.Add(route);
                }
            }

            if (_routes.Count == 0)
                throw new InvalidOperationException("GameBootstrapConfig.sceneRoutes must define at least one scene route.");

            foreach (GameSceneRoute route in _routes)
            {
                if (route.IsEnabled)
                    _byID.Add(route.SceneID, route);
            }

            ValidateSubSceneReferences();
        }

        public IReadOnlyList<GameSceneRoute> Routes => _routes;

        public bool TryGet(string sceneID, out GameSceneRoute route)
        {
            if (string.IsNullOrWhiteSpace(sceneID))
            {
                route = null;
                return false;
            }

            return _byID.TryGetValue(sceneID, out route);
        }

        public GameSceneRoute Get(string sceneID)
        {
            if (TryGet(sceneID, out GameSceneRoute route)) return route;
            throw new InvalidOperationException($"Scene route is not configured or is disabled: '{sceneID}'.");
        }

        private void ValidateSubSceneReferences()
        {
            foreach (GameSceneRoute route in _routes)
            {
                if (!route.IsEnabled) continue;
                for (int i = 0; i < route.SubSceneIDs.Count; i++)
                {
                    string subID = route.SubSceneIDs[i];
                    if (string.Equals(subID, route.SceneID, StringComparison.Ordinal))
                        throw new InvalidOperationException($"Scene '{route.SceneID}' cannot list itself as a SubScene.");

                    GameSceneRoute sub = Get(subID);
                    if (!sub.IsSubScene)
                    {
                        throw new InvalidOperationException(
                            $"Scene '{route.SceneID}' references '{subID}' as a SubScene, but that route is marked as a StreamingScene.");
                    }
                }
            }
        }

        private static void ValidateRoute(GameSceneRoute route)
        {
            if (route == null) throw new ArgumentException("Scene route cannot be null.", nameof(route));
            if (string.IsNullOrWhiteSpace(route.SceneID))
                throw new InvalidOperationException("A scene route has an empty sceneID.");
            if (!route.Scene.IsValid)
                throw new InvalidOperationException($"Scene route '{route.SceneID}' has an empty SceneRef location.");
        }
    }
}
