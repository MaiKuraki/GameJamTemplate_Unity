using System.Threading;
using Cysharp.Threading.Tasks;
using GameJam.AOT;
using GameJam.Input.Generated;
using GameJam.Runtime;
using R3;
using UnityEngine;

namespace GameJam.Scene
{
    /// <summary>
    /// Splash StreamingScene lifecycle. Splash presentation timing runs via <see cref="PresentAsync"/> from the
    /// launch pipeline AFTER SwitchToAsync has completed — never from inside OnEnterAsync, which would re-enter
    /// SceneFlow while it is still in Commit.
    /// </summary>
    public sealed class SplashSceneLifecycle : StreamingSceneLifecycleBase
    {
        public SplashSceneLifecycle(GameRuntime runtime, string sceneID)
            : base(runtime, sceneID)
        {
        }

        protected override UniTask OnInitializeSceneAsync(CycloneGames.SceneManagement.Runtime.ISceneLease lease, CancellationToken cancellationToken)
        {
            DisableExtraAudioListeners(lease.Scene);
            return UniTask.CompletedTask;
        }

        public async UniTask PresentAsync(CancellationToken cancellationToken)
        {
            GameBootstrapConfig config = Runtime.BootstrapConfig;
            float duration = Mathf.Max(0f, config.SplashDurationSeconds);
            if (duration <= 0f) return;

            bool skipped = false;
            System.IDisposable confirmSubscription = null;
            if (config.SplashSkippable)
            {
                var player = Context.Input != null ? Context.Input.GetInputPlayer(0) : null;
                if (player != null)
                {
                    confirmSubscription = player
                        .GetButtonObservable(InputActions.Actions.UI_Confirm)
                        .Subscribe(_ => skipped = true);
                }
            }

            try
            {
                float elapsed = 0f;
                // Only application shutdown cancels the await. If an external flow leaves Splash early, break cleanly.
                while (elapsed < duration && !skipped && !SceneLifetimeToken.IsCancellationRequested)
                {
                    await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
                    elapsed += Time.unscaledDeltaTime;
                }
            }
            finally
            {
                confirmSubscription?.Dispose();
            }
        }

        internal static void DisableExtraAudioListeners(UnityEngine.SceneManagement.Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded) return;
            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                if (roots[i] == null) continue;
                AudioListener[] listeners = roots[i].GetComponentsInChildren<AudioListener>(true);
                for (int j = 0; j < listeners.Length; j++)
                {
                    if (listeners[j] != null) listeners[j].enabled = false;
                }
            }
        }
    }
}
