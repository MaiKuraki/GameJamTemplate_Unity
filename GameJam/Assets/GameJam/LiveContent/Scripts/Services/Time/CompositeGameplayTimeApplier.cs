using System;
using System.Collections.Generic;

namespace GameJam.Service.Time
{
    /// <summary>
    /// Fans one composed scale out to several appliers, for the transition where the engine clock and
    /// WorldTime both run. An empty set is legal: the strategy keeps composing while nothing writes the clock.
    /// </summary>
    public sealed class CompositeGameplayTimeApplier : IGameplayTimeApplier
    {
        private readonly IGameplayTimeApplier[] _appliers;

        public CompositeGameplayTimeApplier(IReadOnlyList<IGameplayTimeApplier> appliers)
        {
            if (appliers == null || appliers.Count == 0)
            {
                _appliers = Array.Empty<IGameplayTimeApplier>();
                return;
            }

            // Copy and drop nulls at construction: Apply runs on every handle change and every frame, so it never re-checks.
            var copy = new IGameplayTimeApplier[appliers.Count];
            int count = 0;
            for (int i = 0; i < appliers.Count; i++)
            {
                IGameplayTimeApplier applier = appliers[i];
                if (applier == null)
                {
                    continue;
                }

                copy[count++] = applier;
            }

            if (count != copy.Length)
            {
                Array.Resize(ref copy, count);
            }

            _appliers = copy;
        }

        /// <summary>Number of appliers actually receiving the scale; 0 for an empty set.</summary>
        public int Count => _appliers.Length;

        public void Apply(float appliedTimeScale)
        {
            for (int i = 0; i < _appliers.Length; i++)
            {
                _appliers[i].Apply(appliedTimeScale);
            }
        }

        public void Reset()
        {
            for (int i = 0; i < _appliers.Length; i++)
            {
                _appliers[i].Reset();
            }
        }
    }
}
