using UnityEngine;

namespace GameJam.Service.Time
{
    /// <summary>
    /// Advances <see cref="GameplayClock"/> with Time.unscaledDeltaTime and the current strategy state each frame.
    /// Runs at -10000, before GameplayWorldTickDriver (-9999), so gameplay ticks read this frame's clock.
    /// </summary>
    [AddComponentMenu("")]
    [DefaultExecutionOrder(-10000)]
    [DisallowMultipleComponent]
    public sealed class UnityGameplayClockDriver : MonoBehaviour
    {
        private GameplayClock _clock;
        private IGameplayTimeService _timeService;

        public void Bind(GameplayClock clock, IGameplayTimeService timeService)
        {
            _clock = clock;
            _timeService = timeService;
        }

        /// <summary>Stops advancing after unbinding; call before destroy so it cannot read a disposed strategy.</summary>
        public void Unbind()
        {
            _clock = null;
            _timeService = null;
        }

        private void Update()
        {
            if (_clock == null || _timeService == null)
            {
                return;
            }

            GameplayTimeState state = _timeService.Current;
            // Fully qualify UnityEngine.Time: this namespace ends in Time and would shadow it.
            // frameCount is the advance stamp, so driving twice in one frame cannot advance time twice.
            _clock.Advance(
                UnityEngine.Time.unscaledDeltaTime,
                UnityEngine.Time.fixedDeltaTime,
                state.Scale,
                state.IsPaused,
                UnityEngine.Time.frameCount);
        }

        private void OnDisable()
        {
            // Update stops running once the host is inactive, so clear the delta captured on the last active frame.
            _clock?.Halt();
        }

        private void OnDestroy()
        {
            Unbind();
        }
    }
}
