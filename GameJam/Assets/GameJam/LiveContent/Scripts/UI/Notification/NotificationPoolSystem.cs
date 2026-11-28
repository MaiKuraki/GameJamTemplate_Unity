using System.Collections.Concurrent;
using UnityEngine;
using UnityEngine.SceneManagement;
using CycloneGames.Factory.Runtime;

namespace GameJam.UI.Notification
{
    /// <summary>
    /// Static pool system for notification cells.
    /// Thread-safe with automatic scaling.
    /// Handles scene changes by clearing invalid pooled objects.
    /// </summary>
    public static class NotificationPoolSystem
    {
        private static readonly ConcurrentDictionary<int, ObjectPool<NotificationData, NotificationCellBase>> _pools = new();
        private static readonly object _poolCreationLock = new();
        private static readonly DefaultUnityObjectSpawner _spawner = new();

        private static Transform _root;
        private static bool _initialized;
        private static bool _sceneCallbackRegistered;

        /// <summary>
        /// Ensures the pool system is initialized with a persistent root.
        /// </summary>
        public static void EnsureInitialized()
        {
            if (_initialized && _root != null) return;

            lock (_poolCreationLock)
            {
                if (_initialized && _root != null) return;

                // Create persistent root
                var go = new GameObject("[NotificationPoolSystem]");
                Object.DontDestroyOnLoad(go);
                _root = go.transform;
                _initialized = true;

                // Register for scene changes to clear invalid pooled objects
                if (!_sceneCallbackRegistered)
                {
                    SceneManager.sceneUnloaded += OnSceneUnloaded;
                    _sceneCallbackRegistered = true;
                }
            }
        }

        private static void OnSceneUnloaded(UnityEngine.SceneManagement.Scene scene)
        {
            // Clear all pools when scene unloads since pooled objects get destroyed
            ClearPools();
        }

        /// <summary>
        /// Registers a prefab for pooling. Safe to call multiple times.
        /// </summary>
        public static void RegisterPrefab(NotificationCellBase prefab, int initialCapacity = 4)
        {
            if (prefab == null) return;

            EnsureInitialized();

            int key = prefab.GetInstanceID();
            if (_pools.ContainsKey(key)) return;

            lock (_poolCreationLock)
            {
                if (_pools.ContainsKey(key)) return;

                var factory = new MonoPrefabFactory<NotificationCellBase>(_spawner, prefab, _root);
                var pool = new ObjectPool<NotificationData, NotificationCellBase>(
                        factory: factory,
                        initialCapacity: initialCapacity
                );
                _pools.TryAdd(key, pool);
            }
        }

        /// <summary>
        /// Spawns a notification cell from the pool.
        /// </summary>
        public static NotificationCellBase Spawn(NotificationCellBase prefab, in NotificationData data)
        {
            if (prefab == null) return null;

            EnsureInitialized();

            int key = prefab.GetInstanceID();
            if (!_pools.TryGetValue(key, out var pool))
            {
                RegisterPrefab(prefab);
                if (!_pools.TryGetValue(key, out pool))
                    return null;
            }

            return pool.Spawn(data);
        }

        /// <summary>
        /// Clears all pools. Called on scene unload to remove destroyed objects.
        /// </summary>
        public static void ClearPools()
        {
            foreach (var pool in _pools.Values)
            {
                pool.Clear();
            }
        }

        /// <summary>
        /// Fully disposes the pool system.
        /// </summary>
        public static void Dispose()
        {
            if (!_initialized) return;

            if (_sceneCallbackRegistered)
            {
                SceneManager.sceneUnloaded -= OnSceneUnloaded;
                _sceneCallbackRegistered = false;
            }

            foreach (var pool in _pools.Values)
            {
                pool.Dispose();
            }
            _pools.Clear();

            if (_root != null)
            {
                Object.Destroy(_root.gameObject);
                _root = null;
            }

            _initialized = false;
        }

        public static bool IsInitialized => _initialized && _root != null;
    }
}