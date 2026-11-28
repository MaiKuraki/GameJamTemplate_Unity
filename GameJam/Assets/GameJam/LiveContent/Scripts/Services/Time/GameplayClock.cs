namespace GameJam.Service.Time
{
    /// <summary>
    /// 纯 C# 时钟：不读引擎时间，只接受外部推进，因此可脱离引擎单测，也能被联机 tick 驱动。
    /// </summary>
    public sealed class GameplayClock : IGameplayClock
    {
        /// <summary>
        /// 单帧上限。切后台、断点、编辑器卡顿后的一帧可能长达数秒，
        /// 不夹住会让玩法逻辑一帧位移几秒的距离（瞬移、穿墙）。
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
        /// 推进一帧。
        /// </summary>
        /// <param name="stamp">
        /// 驱动侧时间戳：Unity 传 <c>Time.frameCount</c>，联机驱动传 tick 序号。
        /// 相同戳的重复调用会被丢弃，避免出现第二个驱动时时间被推进两倍。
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

            // 倍率为 NaN / 0 / 负数时按 0 处理：宁可这一帧不动，也不要污染累计时间。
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
        /// 停止推进并把本帧时长归零，供驱动被停用（宿主 inactive）时调用。
        /// 不清零的话，消费方会一直读到停用前那一帧的时长，表现为「暂停了仍在动」。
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
