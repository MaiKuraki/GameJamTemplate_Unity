namespace GameJam.Service.Time
{
    /// <summary>
    /// Pure C# clock: advanced from outside rather than reading engine time, so it unit-tests without an
    /// engine and can be driven by network ticks.
    /// </summary>
    public sealed class GameplayClock : IGameplayClock
    {
        /// <summary>
        /// Per-frame cap. A frame after a stall can span seconds, and without the clamp gameplay logic moves
        /// seconds of distance at once (teleports, wall clipping).
        /// </summary>
        public const float MAX_DELTA_SECONDS = 0.25f;

        private long _lastStamp = long.MinValue;

        public float DeltaTime { get; private set; }

        public float UnscaledDeltaTime { get; private set; }

        public float FixedDeltaTime { get; private set; }

        public double Time { get; private set; }

        public double UnscaledTime { get; private set; }

        public long Tick { get; private set; }

        public bool IsPaused { get; private set; }

        /// <summary>
        /// Advances one frame.
        /// </summary>
        /// <param name="stamp">
        /// Driver-side stamp: Unity passes Time.frameCount, a network driver passes a tick index. Repeated calls
        /// with the same stamp are dropped so a second driver cannot advance time twice.
        /// </param>
        public void Advance(float unscaledDeltaTime, float fixedDeltaTime, float scale, bool isPaused, long stamp)
        {
            if (stamp == _lastStamp)
            {
                return;
            }

            _lastStamp = stamp;

            if (!(unscaledDeltaTime > 0f))
            {
                unscaledDeltaTime = 0f;
            }
            else if (unscaledDeltaTime > MAX_DELTA_SECONDS)
            {
                unscaledDeltaTime = MAX_DELTA_SECONDS;
            }

            if (!(fixedDeltaTime > 0f))
            {
                fixedDeltaTime = 0f;
            }
            else if (fixedDeltaTime > MAX_DELTA_SECONDS)
            {
                fixedDeltaTime = MAX_DELTA_SECONDS;
            }

            // NaN, zero or negative scale is treated as 0: better to freeze this frame than to poison accumulated time.
            if (!(scale > 0f) || float.IsInfinity(scale))
            {
                scale = 0f;
            }

            IsPaused = isPaused;
            UnscaledDeltaTime = unscaledDeltaTime;
            UnscaledTime += unscaledDeltaTime;

            DeltaTime = isPaused ? 0f : unscaledDeltaTime * scale;
            FixedDeltaTime = isPaused ? 0f : fixedDeltaTime;
            Time += DeltaTime;
            Tick++;
        }

        /// <summary>
        /// Stops advancing and zeroes this frame's delta when the driver is disabled. Without zeroing, consumers
        /// keep reading the last delta before the host went inactive and appear to move while paused.
        /// </summary>
        public void Halt()
        {
            IsPaused = true;
            DeltaTime = 0f;
            UnscaledDeltaTime = 0f;
            FixedDeltaTime = 0f;
        }
    }
}
