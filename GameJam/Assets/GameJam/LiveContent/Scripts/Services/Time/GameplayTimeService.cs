using System;
using System.Collections.Generic;
using R3;

namespace GameJam.Service.Time
{
    /// <summary>
    /// Composes pause and scale: any outstanding pause freezes, scales multiply, and the result goes to an
    /// applier. Main-thread only, and free of UnityEngine so it unit-tests without an engine.
    /// </summary>
    public sealed class GameplayTimeService : IGameplayTimeService
    {
        public const float MIN_SCALE = 0.05f;
        public const float MAX_SCALE = 8f;

        private readonly IGameplayTimeApplier _applier;
        private readonly Dictionary<int, Entry> _entries = new Dictionary<int, Entry>(4);
        private readonly ReactiveProperty<GameplayTimeState> _state =
            new ReactiveProperty<GameplayTimeState>(GameplayTimeState.Normal);

        private int _nextId = 1;
        private bool _isDisposed;

        /// <param name="applier">
        /// The carrier that receives the scale. Pass <see cref="CompositeGameplayTimeApplier"/> to drive several
        /// carriers (engine clock plus WorldTime); the strategy does not need to know how many there are.
        /// </param>
        public GameplayTimeService(IGameplayTimeApplier applier)
        {
            _applier = applier ?? throw new ArgumentNullException(nameof(applier));
        }

        public GameplayTimeState Current => _state.Value;

        public Observable<GameplayTimeState> Changed => _state;

        public bool IsPaused => _state.Value.IsPaused;

        public float Scale => _state.Value.Scale;

        public GameplayTimeHandle PushPause(object owner)
        {
            return Add(owner, 1f, true);
        }

        public GameplayTimeHandle PushScale(object owner, float scale)
        {
            return Add(owner, Clamp(scale), false);
        }

        public void ReleaseAll(object owner)
        {
            if (_isDisposed || _entries.Count == 0)
            {
                return;
            }

            List<int> removed = null;
            foreach (KeyValuePair<int, Entry> pair in _entries)
            {
                if (ReferenceEquals(pair.Value.Owner, owner))
                {
                    (removed ??= new List<int>(2)).Add(pair.Key);
                }
            }

            if (removed == null)
            {
                return;
            }

            for (int i = 0; i < removed.Count; i++)
            {
                _entries.Remove(removed[i]);
            }

            Apply();
        }

        public void ResetAll()
        {
            if (_isDisposed || _entries.Count == 0)
            {
                return;
            }

            _entries.Clear();
            Apply();
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            _entries.Clear();
            _applier.Reset();
            _state.OnNext(GameplayTimeState.Normal);
            _state.Dispose();
        }

        internal void Release(int id)
        {
            if (_isDisposed)
            {
                return;
            }

            if (_entries.Remove(id))
            {
                Apply();
            }
        }

        private GameplayTimeHandle Add(object owner, float scale, bool isPause)
        {
            if (_isDisposed)
            {
                return default;
            }

            int id = _nextId++;
            _entries.Add(id, new Entry(owner, scale, isPause));
            Apply();
            return new GameplayTimeHandle(this, id);
        }

        private void Apply()
        {
            bool paused = false;
            float scale = 1f;
            int pauseCount = 0;

            foreach (KeyValuePair<int, Entry> pair in _entries)
            {
                Entry entry = pair.Value;
                if (entry.IsPause)
                {
                    paused = true;
                    pauseCount++;
                }
                else
                {
                    scale *= entry.Scale;
                }
            }

            scale = Clamp(scale);
            float applied = paused ? 0f : scale;
            _applier.Apply(applied);

            GameplayTimeState next = new GameplayTimeState(paused, scale, applied, pauseCount);
            if (!next.Equals(_state.Value))
            {
                _state.OnNext(next);
            }
        }

        private static float Clamp(float scale)
        {
            if (float.IsNaN(scale))
            {
                return 1f;
            }

            if (scale < MIN_SCALE)
            {
                return MIN_SCALE;
            }

            return scale > MAX_SCALE ? MAX_SCALE : scale;
        }

        private readonly struct Entry
        {
            public Entry(object owner, float scale, bool isPause)
            {
                Owner = owner;
                Scale = scale;
                IsPause = isPause;
            }

            public object Owner { get; }

            public float Scale { get; }

            public bool IsPause { get; }
        }
    }
}
