using System.Collections.Generic;
using CycloneGames.SceneManagement.Runtime;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GameJam.Scene
{
    /// <summary>
    /// Scene-scoped component lookup. Never uses global FindAnyObjectByType, so a persistent object or another
    /// scene's component can never be mistaken for an object belonging to the activating StreamingScene.
    /// </summary>
    public static class SceneObjectQuery
    {
        public static T FindInScene<T>(global::UnityEngine.SceneManagement.Scene scene, bool includeInactive = true) where T : Component
        {
            if (!scene.IsValid() || !scene.isLoaded) return null;
            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                if (roots[i] == null) continue;
                T component = roots[i].GetComponentInChildren<T>(includeInactive);
                if (component != null) return component;
            }

            return null;
        }

        public static T FindInSubScenes<T>(IReadOnlyList<ISceneLease> subScenes, bool includeInactive = true) where T : Component
        {
            if (subScenes == null) return null;
            for (int i = 0; i < subScenes.Count; i++)
            {
                ISceneLease lease = subScenes[i];
                if (lease == null || !lease.IsLoaded) continue;
                T component = FindInScene<T>(lease.Scene, includeInactive);
                if (component != null) return component;
            }

            return null;
        }
    }
}
