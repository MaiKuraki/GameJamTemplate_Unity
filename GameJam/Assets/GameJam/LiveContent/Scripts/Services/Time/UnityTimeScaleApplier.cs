using UnityEngine;

namespace GameJam.Service.Time
{
    /// <summary>
    /// 写入 Time.timeScale。慢放时同步缩短固定步长以保持物理实时步频，加速保持原步长避免单步过大穿透。
    /// </summary>
    public sealed class UnityTimeScaleApplier : IGameplayTimeApplier
    {
        // 步长最多缩到基线的 10%：再小只是徒增物理迭代开销，视觉上已看不出差别。
        private const float MIN_FIXED_DELTA_RATIO = 0.1f;

        private readonly float _baseFixedDeltaTime;

        public UnityTimeScaleApplier()
        {
            // 在倍率被改动之前抓基线，之后一律相对基线计算，避免多次缩放累积漂移。
            // 基线只抓这一次：构造之后再改 Physics 步长（画质档位、物理设置面板）不会被跟踪，
            // Reset() 会还原成这里的快照。
            // 必须写全 UnityEngine.Time：本命名空间以 Time 结尾，会遮蔽 UnityEngine.Time。
            _baseFixedDeltaTime = UnityEngine.Time.fixedDeltaTime;
        }

        public void Apply(float appliedTimeScale)
        {
            UnityEngine.Time.timeScale = appliedTimeScale;

            float ratio = appliedTimeScale > 0f && appliedTimeScale < 1f
                ? Mathf.Max(appliedTimeScale, MIN_FIXED_DELTA_RATIO)
                : 1f;
            UnityEngine.Time.fixedDeltaTime = _baseFixedDeltaTime * ratio;
        }

        public void Reset()
        {
            UnityEngine.Time.timeScale = 1f;
            UnityEngine.Time.fixedDeltaTime = _baseFixedDeltaTime;
        }
    }
}
