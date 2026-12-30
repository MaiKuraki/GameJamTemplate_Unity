using System;
using System.Collections.Generic;

namespace GameJam.AOT
{
    /// <summary>
    /// Validated scene route lookup keyed by logical scene ID. Built-in defaults are overlaid by serialized
    /// overrides from <see cref="GameBootstrapConfig"/> so custom scenes can be added or relocated without code edits.
    /// </summary>
    public sealed class GameSceneCatalog
    {
        private readonly Dictionary<string, GameSceneRoute> _byID = new Dictionary<string, GameSceneRoute>(StringComparer.Ordinal);
        private readonly List<GameSceneRoute> _routes = new List<GameSceneRoute>();

        public GameSceneCatalog(IEnumerable<GameSceneRoute> overrides)
        {
            var merged = new Dictionary<string, GameSceneRoute>(StringComparer.Ordinal);
            var order = new List<string>();

            foreach (GameSceneRoute route in GameSceneDefaults.CreateSceneRoutes())
            {
                merged.Add(route.SceneID, route);
                order.Add(route.SceneID);
            }

            if (overrides != null)
            {
                var seenOverrides = new HashSet<string>(StringComparer.Ordinal);
                foreach (GameSceneRoute route in overrides)
                {
                    ValidateRoute(route);
                    if (!seenOverrides.Add(route.SceneID))
                    {
                        throw new InvalidOperationException($"Duplicate scene route in configuration: '{route.SceneID}'.");
                    }

                    if (!merged.ContainsKey(route.SceneID))
                        order.Add(route.SceneID);
                    merged[route.SceneID] = route;
                }
            }

            foreach (string sceneID in order)
            {
                GameSceneRoute route = merged[sceneID];
                _routes.Add(route);
                if (route.IsEnabled)
                    _byID.Add(sceneID, route);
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
