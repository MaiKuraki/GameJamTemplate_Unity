using UnityEngine;

namespace GameJam.Service.Time
{
    /// <summary>
    /// 每帧把 Time.unscaledDeltaTime 与策略层当前状态推进给 <see cref="GameplayClock"/>。
    /// 执行序取 -10000，早于 GameplayWorldTickDriver(-9999)，保证玩法 tick 读到的是本帧已推进的时钟。
    /// </summary>
    [AddComponentMenu("")]
    [DefaultExecutionOrder(-10000)]
    [DisallowMultipleComponent]
    public sealed class UnityGameplayClockDriver : MonoBehaviour
    {
        private GameplayClock _clock;
        private IGameplayTimeService _timeService;

        public void Bind(GameplayClock clock, IGameplayTimeService timeService)
        {
            _clock = clock;
            _timeService = timeService;
        }

        /// <summary>解绑后不再推进；销毁前调用，避免读到已释放的策略层。</summary>
        public void Unbind()
        {
            _clock = null;
            _timeService = null;
        }

        private void Update()
        {
            if (_clock == null || _timeService == null)
            {
                return;
            }

            GameplayTimeState state = _timeService.Current;
            // 必须写全 UnityEngine.Time：本命名空间以 Time 结尾，会遮蔽 UnityEngine.Time。
            // frameCount 作为推进戳，保证同帧重复驱动不会把时间推进两倍。
            _clock.Advance(
                UnityEngine.Time.unscaledDeltaTime,
                UnityEngine.Time.fixedDeltaTime,
                state.Scale,
                state.IsPaused,
                UnityEngine.Time.frameCount);
        }

        private void OnDisable()
        {
            // 宿主 inactive 后 Update 不再执行，先把停用前那一帧的时长清掉。
            _clock?.Halt();
        }

        private void OnDestroy()
        {
            Unbind();
        }
    }
}
