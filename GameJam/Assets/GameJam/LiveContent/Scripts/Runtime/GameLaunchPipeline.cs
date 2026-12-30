using System;
using System.Collections.Generic;
using System.Threading;
using CycloneGames.Logging;
using CycloneGames.SceneManagement.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.AOT;
using GameJam.Scene;

namespace GameJam.Runtime
{
    /// <summary>One explicit launch step. Adding or reordering launch steps never modifies SceneFlow or GameRuntime.</summary>
    public interface ILaunchStage
    {
        string StageID { get; }
        bool IsEnabled { get; }
        UniTask RunAsync(IGameContext context, CancellationToken cancellationToken);
    }

    /// <summary>
    /// Minimal ordered launch runner. Stages run AFTER each previous stage completes, outside any ISceneLifecycle callback,
    /// so switching to the next scene never re-enters a busy SceneFlow.
    /// </summary>
    public sealed class GameLaunchPipeline
    {
        private static readonly LogChannel Log = LogChannel.Create("GameJam.Launch");

        public async UniTask RunAsync(IReadOnlyList<ILaunchStage> stages, IGameContext context, CancellationToken cancellationToken)
        {
            if (stages == null || stages.Count == 0)
                throw new ArgumentException("Launch pipeline requires at least one stage.", nameof(stages));
            if (context == null) throw new ArgumentNullException(nameof(context));

            for (int i = 0; i < stages.Count; i++)
            {
                ILaunchStage stage = stages[i] ?? throw new InvalidOperationException($"Launch stage at index {i} is null.");
                cancellationToken.ThrowIfCancellationRequested();

                if (!stage.IsEnabled)
                {
                    Log.Info($"Stage skipped: {stage.StageID}");
                    continue;
                }

                Log.Info($"Stage start: {stage.StageID}");
                await stage.RunAsync(context, cancellationToken);
                Log.Info($"Stage complete: {stage.StageID}");
            }
        }
    }

    public sealed class SceneSwitchLaunchStage : ILaunchStage
    {
        private readonly string _sceneID;
        private readonly SceneTransitionStyle _style;

        public SceneSwitchLaunchStage(string sceneID, SceneTransitionStyle style = SceneTransitionStyle.Default, bool isEnabled = true)
        {
            _sceneID = sceneID;
            _style = style;
            IsEnabled = isEnabled;
        }

        public string StageID => "Switch:" + _sceneID;
        public bool IsEnabled { get; }

        public async UniTask RunAsync(IGameContext context, CancellationToken cancellationToken)
        {
            SceneTransitionResult result = await context.Flow.SwitchToAsync(_sceneID, _style, cancellationToken);
            EnsureSucceeded(result, _sceneID, cancellationToken);
        }

        internal static void EnsureSucceeded(SceneTransitionResult result, string sceneID, CancellationToken cancellationToken)
        {
            if (result.Status == SceneTransitionStatus.Succeeded) return;
            if (result.Status == SceneTransitionStatus.CancelledPreCommit)
            {
                cancellationToken.ThrowIfCancellationRequested();
                throw new OperationCanceledException($"Launch switch to '{sceneID}' was cancelled during PreCommit.");
            }

            throw new InvalidOperationException($"Launch switch to '{sceneID}' failed: status={result.Status}, failure={result.FailureCode}.");
        }
    }

    public sealed class SplashLaunchStage : ILaunchStage
    {
        private readonly string _sceneID;

        public SplashLaunchStage(string sceneID, bool isEnabled = true)
        {
            _sceneID = sceneID;
            IsEnabled = isEnabled;
        }

        public string StageID => "Splash:" + _sceneID;
        public bool IsEnabled { get; }

        public async UniTask RunAsync(IGameContext context, CancellationToken cancellationToken)
        {
            SceneTransitionResult result = await context.Flow.SwitchToAsync(_sceneID, SceneTransitionStyle.None, cancellationToken);
            SceneSwitchLaunchStage.EnsureSucceeded(result, _sceneID, cancellationToken);

            SplashSceneLifecycle splash = context.GetLifecycle<SplashSceneLifecycle>(_sceneID);
            if (splash != null)
                await splash.PresentAsync(cancellationToken);
        }
    }
}
