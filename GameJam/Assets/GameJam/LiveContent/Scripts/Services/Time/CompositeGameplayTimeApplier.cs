using System;
using System.Collections.Generic;

namespace GameJam.Service.Time
{
    /// <summary>
    /// 把同一次合成结果转发给多个 applier，用于「引擎时钟 + WorldTime」并行生效的过渡期。
    /// 空集合合法：上层完全接管时间时用它占位，策略层照常合成但无人写引擎时钟。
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

            // 构造期拷贝并剔除空项：Apply 会随每次句柄变化和每帧驱动调用，不该再判空。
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

        /// <summary>实际生效的 applier 数量，空集合时为 0。</summary>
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
