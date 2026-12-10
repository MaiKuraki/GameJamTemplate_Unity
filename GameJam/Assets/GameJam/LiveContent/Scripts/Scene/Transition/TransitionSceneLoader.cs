using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using CycloneGames.Logging;
using GameJam.Bootstrap;
using MackySoft.Navigathena.SceneManagement;

namespace GameJam.Scene
{
    /// <summary>
    /// Result of loading a transition scene. Success == false means the load timed out or the scene is
    /// invalid, in which case Handle cannot be used.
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
    /// Transition scene load with a deadline.
    /// Under the Unity 6.3 editor and Addressables asset-database mode an additive load occasionally never
    /// returns: the AsyncOperation stalls at 0.9 with isDone false, and awaiting it hangs the whole navigation.
    /// A transition is presentation only, so the deadline degrades to a cut and the scene change proceeds.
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
