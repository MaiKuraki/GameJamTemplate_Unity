using System;
using R3;

namespace GameJam.Service.Time
{
    /// <summary>
    /// Gameplay time gate: pause and scale are composed here and handed to an applier; UI and audio do not
    /// follow. Every handle must be disposed; use <see cref="ReleaseAll"/> as the fallback on teardown paths.
    /// </summary>
    public interface IGameplayTimeService : IDisposable
    {
        GameplayTimeState Current { get; }

        Observable<GameplayTimeState> Changed { get; }

        bool IsPaused { get; }

        /// <summary>Composed gameplay scale without pause; the value is kept while paused.</summary>
        float Scale { get; }

        /// <summary>Pushes one pause handle; any outstanding pause freezes gameplay time.</summary>
        GameplayTimeHandle PushPause(object owner);

        /// <summary>Pushes a multiplier; multipliers compose for slow motion, speed-up and bullet time.</summary>
        GameplayTimeHandle PushScale(object owner, float scale);

        void ReleaseAll(object owner);

        /// <summary>Releases every handle and restores 1x, for scene-switch fallbacks.</summary>
        void ResetAll();
    }

    public readonly struct GameplayTimeState : IEquatable<GameplayTimeState>
    {
        public static readonly GameplayTimeState Normal = new GameplayTimeState(false, 1f, 1f, 0);

        public GameplayTimeState(bool isPaused, float scale, float appliedTimeScale, int pauseCount)
        {
            IsPaused = isPaused;
            Scale = scale;
            AppliedTimeScale = appliedTimeScale;
            PauseCount = pauseCount;
        }

        public bool IsPaused { get; }

        public float Scale { get; }

        /// <summary>Scale actually written to the applier; 0 while paused.</summary>
        public float AppliedTimeScale { get; }

        public int PauseCount { get; }

        public bool Equals(GameplayTimeState other)
        {
            return IsPaused == other.IsPaused
                && Scale.Equals(other.Scale)
                && AppliedTimeScale.Equals(other.AppliedTimeScale)
                && PauseCount == other.PauseCount;
        }

        public override bool Equals(object obj)
        {
            return obj is GameplayTimeState other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = IsPaused ? 1 : 0;
                hash = (hash * 397) ^ Scale.GetHashCode();
                hash = (hash * 397) ^ AppliedTimeScale.GetHashCode();
                hash = (hash * 397) ^ PauseCount;
                return hash;
            }
        }

        public static bool operator ==(GameplayTimeState left, GameplayTimeState right) => left.Equals(right);

        public static bool operator !=(GameplayTimeState left, GameplayTimeState right) => !left.Equals(right);
    }

    /// <summary>Pause or scale handle; disposing twice is safe.</summary>
    public readonly struct GameplayTimeHandle : IDisposable
    {
        private readonly GameplayTimeService _service;
        private readonly int _id;

        internal GameplayTimeHandle(GameplayTimeService service, int id)
        {
            _service = service;
            _id = id;
        }

        public bool IsValid => _service != null;

        public void Dispose()
        {
            if (_service == null)
            {
                return;
            }

            _service.Release(_id);
        }
    }
}
