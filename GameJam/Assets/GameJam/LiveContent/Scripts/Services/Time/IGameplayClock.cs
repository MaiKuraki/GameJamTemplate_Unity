namespace GameJam.Service.Time
{
    /// <summary>
    /// 玩法代码读的可缩放时钟。与 Time.deltaTime 的区别：暂停时严格为 0，且不依赖全局 timeScale，
    /// 所以联机 tick、单机慢动作都能用同一份玩法代码。
    /// </summary>
    public interface IGameplayClock
    {
        /// <summary>已乘玩法倍率；暂停时为 0。用于 Update 类逻辑。</summary>
        float DeltaTime { get; }

        /// <summary>未乘倍率的真实帧时长，已按单帧上限夹住；UI 与表现层计时用它。</summary>
        float UnscaledDeltaTime { get; }

        /// <summary>
        /// 一个固定步对应的玩法时长，暂停时为 0。慢放时由 applier 同步缩短，加速时刻意保持基线步长。
        /// FixedUpdate 类 tick 必须用它：那里的 <see cref="DeltaTime"/> 是帧时长，不是步长。
        /// </summary>
        float FixedDeltaTime { get; }

        /// <summary>累计玩法时间：受倍率影响，暂停不增长。</summary>
        double Time { get; }

        /// <summary>累计真实时间。</summary>
        double UnscaledTime { get; }

        /// <summary>推进次数，与驱动帧对齐；暂停期间仍然递增。</summary>
        long Tick { get; }

        bool IsPaused { get; }
    }
}
