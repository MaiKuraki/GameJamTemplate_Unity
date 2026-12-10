using System.Collections.Concurrent;
using UnityEngine;
using UnityEngine.SceneManagement;
using CycloneGames.Factory.Runtime;

namespace GameJam.UI.Notification
{
    /// <summary>
    /// Static, thread-safe pool for notification cells; drops all pools when a scene unloads.
    /// </summary>
    public static class NotificationPoolSystem
    {
        // Keyed by the prefab reference: instance ids became 64-bit entity ids in 6000.6 and GetInstanceID
        // is a compile error in 6000.7, while reference keys behave the same on 2022 and 6.x.
        private static readonly ConcurrentDictionary<NotificationCellBase, ObjectPool<NotificationData, NotificationCellBase>> _pools = new();
        private static readonly object _poolCreationLock = new();
        private static readonly DefaultUnityObjectSpawner _spawner = new();

        private static Transform _root;
        private static bool _initialized;
        private static bool _sceneCallbackRegistered;

        public static void EnsureInitialized()
        {
            if (_initialized && _root != null) return;

            lock (_poolCreationLock)
            {
                if (_initialized && _root != null) return;

                var go = new GameObject("[NotificationPoolSystem]");
                Object.DontDestroyOnLoad(go);
                _root = go.transform;
                _initialized = true;

                if (!_sceneCallbackRegistered)
                {
                    SceneManager.sceneUnloaded += OnSceneUnloaded;
                    _sceneCallbackRegistered = true;
                }
            }
        }

        private static void OnSceneUnloaded(UnityEngine.SceneManagement.Scene scene)
        {
            ClearPools();
        }

        public static void RegisterPrefab(NotificationCellBase prefab, int initialCapacity = 4)
        {
            if (prefab == null) return;

            EnsureInitialized();

            if (_pools.ContainsKey(prefab)) return;

            lock (_poolCreationLock)
            {
                if (_pools.ContainsKey(prefab)) return;

                var factory = new MonoPrefabFactory<NotificationCellBase>(_spawner, prefab, _root);
                var pool = new ObjectPool<NotificationData, NotificationCellBase>(
                        factory: factory,
                        initialCapacity: initialCapacity
                );
                _pools.TryAdd(prefab, pool);
            }
        }

        public static NotificationCellBase Spawn(NotificationCellBase prefab, in NotificationData data)
        {
            if (prefab == null) return null;

            EnsureInitialized();

            if (!_pools.TryGetValue(prefab, out var pool))
            {
                RegisterPrefab(prefab);
                if (!_pools.TryGetValue(prefab, out pool))
                    return null;
            }

            return pool.Spawn(data);
        }

        public static void ClearPools()
        {
            foreach (var pool in _pools.Values)
            {
                pool.Clear();
            }
        }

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