using UnityEngine;

namespace GameJam.Service.Time
{
    /// <summary>
    /// Writes Time.timeScale, shortening the fixed step in slow motion to keep physics real-time and keeping the
    /// baseline step while accelerated so a single step cannot tunnel.
    /// </summary>
    public sealed class UnityTimeScaleApplier : IGameplayTimeApplier
    {
        // Step shrinks to at most 10% of the baseline: below that the extra physics iterations buy nothing visible.
        private const float MIN_FIXED_DELTA_RATIO = 0.1f;

        private readonly float _baseFixedDeltaTime;

        public UnityTimeScaleApplier()
        {
            // Capture the baseline before any scale is applied and always compute relative to it, so repeated scaling
            // cannot drift. The baseline is taken once: Physics step changes made later (quality levels, a physics
            // settings panel) are not tracked and Reset() restores this snapshot.
            // Fully qualify UnityEngine.Time: this namespace ends in Time and would shadow it.
            _baseFixedDeltaTime = UnityEngine.Time.fixedDeltaTime;
        }

        public void Apply(float appliedTimeScale)
        {
            UnityEngine.Time.timeScale = appliedTimeScale;

            float ratio = appliedTimeScale > 0f && appliedTimeScale < 1f
                ? Mathf.Max(appliedTimeScale, MIN_FIXED_DELTA_RATIO)
                : 1f;
            UnityEngine.Time.fixedDeltaTime = _baseFixedDeltaTime * ratio;
        }

        public void Reset()
        {
            UnityEngine.Time.timeScale = 1f;
            UnityEngine.Time.fixedDeltaTime = _baseFixedDeltaTime;
        }
    }
}
