namespace GameJam.Service.Time
{
    /// <summary>
    /// Writes the composed scale into a time carrier (Time.timeScale, WorldTime, a custom tick accumulator).
    /// The abstraction keeps the strategy free of the engine clock: a new carrier only adds an implementation.
    /// </summary>
    public interface IGameplayTimeApplier
    {
        /// <summary>Writes the scale. Pause passes 0, so implementations must not assume a positive value.</summary>
        void Apply(float appliedTimeScale);

        /// <summary>Restores the carrier's neutral state (1x), used on release and as a scene-switch fallback.</summary>
        void Reset();
    }
}
