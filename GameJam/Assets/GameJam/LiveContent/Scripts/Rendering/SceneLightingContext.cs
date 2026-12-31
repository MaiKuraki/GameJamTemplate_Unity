using CycloneGames.AssetManagement.Runtime;
using UnityEngine;

namespace GameJam.Rendering
{
    /// <summary>
    /// Passive marker placed in a Lighting SubScene (or main scene) that binds that scene activation to a
    /// LightingPreset asset. StreamingSceneLifecycleBase applies it under cover after SubScenes load and
    /// clears it on scene exit. This component runs no MonoBehaviour callbacks and never mutates RenderSettings
    /// by itself. Put local point/spot lights, probes, and non-global Volumes freely alongside it.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SceneLightingContext : MonoBehaviour
    {
        [Tooltip("Preset applied to global lighting when the parent StreamingScene initializes (AssetRef uses location only).")]
        [SerializeField] private AssetRef<LightingPreset> preset;

        [Tooltip("Seconds to blend lighting parameters (directional lights, skybox, ambient, fog, Volume) from current values to this preset on scene entry. 0 = apply instantly under cover. Does not affect screen transition covers.")]
        [SerializeField, Min(0f)] private float blendDurationSeconds = 0f;

        public AssetRef<LightingPreset> PresetRef => preset;
        public float BlendDurationSeconds => blendDurationSeconds;
    }
}
