namespace GameJam.Service.Time
{
    /// <summary>
    /// Scaled clock readable by gameplay code. Unlike Time.deltaTime it is exactly 0 while paused and does not
    /// depend on global timeScale, so network ticks and local slow motion share the same gameplay code.
    /// </summary>
    public interface IGameplayClock
    {
        /// <summary>Scaled by the gameplay multiplier; 0 while paused. Use for Update-style logic.</summary>
        float DeltaTime { get; }

        /// <summary>Unscaled frame delta, clamped per frame; use for UI and presentation timing.</summary>
        float UnscaledDeltaTime { get; }

        /// <summary>
        /// Gameplay duration of one fixed step, 0 while paused. The applier shortens it in slow motion and keeps the
        /// baseline while accelerated. FixedUpdate ticks must use this: DeltaTime there is the frame delta, not the step.
        /// </summary>
        float FixedDeltaTime { get; }

        /// <summary>Accumulated gameplay time: scaled by the multiplier, frozen while paused.</summary>
        double Time { get; }

        /// <summary>Accumulated unscaled time.</summary>
        double UnscaledTime { get; }

        /// <summary>Tick count aligned with the driver frames; keeps rising while paused.</summary>
        long Tick { get; }

        bool IsPaused { get; }
    }
}
