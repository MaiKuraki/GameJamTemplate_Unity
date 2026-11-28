namespace GameJam.Service.Time
{
    /// <summary>
    /// 把合成后的倍率写进某个时间载体（Time.timeScale、WorldTime、自定义 tick 累加器……）。
    /// 抽象出来是为了让策略层不认识引擎时钟，换载体时只新增实现，不改策略层。
    /// </summary>
    public interface IGameplayTimeApplier
    {
        /// <summary>写入倍率。暂停时会传 0，实现不要假设一定是正数。</summary>
        void Apply(float appliedTimeScale);

        /// <summary>恢复载体自身的中性状态（1 倍速），用于释放与场景切换兜底。</summary>
        void Reset();
    }
}
