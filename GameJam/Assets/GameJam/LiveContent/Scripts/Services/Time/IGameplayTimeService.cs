using System;
using R3;

namespace GameJam.Service.Time
{
    /// <summary>
    /// 玩法时间闸门：暂停与倍率在这里合成后交给 applier，UI 与音频不跟随。
    /// 所有句柄必须 Dispose 归还；窗口销毁等异常路径用 <see cref="ReleaseAll"/> 兜底。
    /// </summary>
    public interface IGameplayTimeService : IDisposable
    {
        GameplayTimeState Current { get; }

        Observable<GameplayTimeState> Changed { get; }

        bool IsPaused { get; }

        /// <summary>合成后的玩法倍率，不含暂停；暂停期间仍保留原值。</summary>
        float Scale { get; }

        /// <summary>压入一次暂停，任一暂停存在即冻结玩法时间。</summary>
        GameplayTimeHandle PushPause(object owner);

        /// <summary>压入一个倍率，多个倍率相乘；用于慢动作、加速、子弹时间。</summary>
        GameplayTimeHandle PushScale(object owner, float scale);

        void ReleaseAll(object owner);

        /// <summary>释放全部句柄并恢复 1 倍速，用于场景切换兜底。</summary>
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

        /// <summary>实际写给 applier 的倍率，暂停时为 0。</summary>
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

    /// <summary>暂停 / 倍率句柄，重复 Dispose 安全。</summary>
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
