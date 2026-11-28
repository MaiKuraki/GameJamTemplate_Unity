using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using CycloneGames.Logging;
using GameJam.Bootstrap;
using MackySoft.Navigathena.SceneManagement;

namespace GameJam.Scene
{
    /// <summary>
    /// 转场场景的加载结果。<see cref="Success"/> 为 false 表示加载超时或场景无效，
    /// 此时 <see cref="Handle"/> 不可用。
    /// </summary>
    internal readonly struct TransitionSceneLoad
    {
        public readonly bool Success;
        public readonly UnityEngine.SceneManagement.Scene Scene;
        public readonly MackySoft.Navigathena.SceneManagement.ISceneHandle Handle;

        public TransitionSceneLoad(bool success, UnityEngine.SceneManagement.Scene scene, MackySoft.Navigathena.SceneManagement.ISceneHandle handle)
        {
            Success = success;
            Scene = scene;
            Handle = handle;
        }
    }

    /// <summary>
    /// 带超时的转场场景加载。
    ///
    /// Unity 6.3 编辑器下（Addressables 的 Asset Database 模式）附加场景加载偶发不返回：
    /// <see cref="AsyncOperation"/> 停在 0.9 且 <c>isDone</c> 永远为 false，直接
    /// <c>await handle.Load(...)</c> 会把整条导航卡死（玩法场景永远进不去）。
    /// 转场只是表现层，所以给它一个截止时间，超时就降级为"无转场"，让场景切换继续。
    /// </summary>
    internal static class TransitionSceneLoader
    {
        private static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(10);

        public static async UniTask<TransitionSceneLoad> LoadAsync(
            ISceneIdentifier identifier,
            CancellationToken cancellationToken,
            string context)
        {
            MackySoft.Navigathena.SceneManagement.ISceneHandle handle = identifier.CreateHandle();
            UniTask<UnityEngine.SceneManagement.Scene> loadTask = handle.Load(cancellationToken: cancellationToken);

            bool timedOut = false;
            UnityEngine.SceneManagement.Scene scene = default;
            using (var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeoutSource.CancelAfter(LoadTimeout);
                try
                {
                    scene = await loadTask.AttachExternalCancellation(timeoutSource.Token);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    timedOut = true;
                }
            }

            if (timedOut)
            {
                GameJamLog.Channel.Warning(
                    $"{context} 转场场景 {LoadTimeout.TotalSeconds:F0}s 内未加载完成，跳过转场继续切换场景。");
                return default;
            }

            if (!scene.IsValid())
            {
                GameJamLog.Channel.Warning($"{context} 转场场景已加载但无效，跳过转场继续切换场景。");
                return default;
            }

            return new TransitionSceneLoad(true, scene, handle);
        }
    }
}
