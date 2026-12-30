using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using GameJam.AOT;
using GameJam.Bridge;

namespace GameJam.Runtime
{
    /// <summary>
    /// Default hot-domain application. Composes one GameRuntime, runs a declarative launch stage list once,
    /// then leaves interactive navigation to IGameFlow. Subclass and point GameBootstrapConfig.hotUpdateEntryTypeName
    /// at your subclass to override launch stages or runtime extensions without editing framework files.
    /// </summary>
    public class GameApplication : IGameApplication
    {
        private GameRuntime _runtime;
        private bool _disposed;

        protected virtual IReadOnlyList<IGameRuntimeExtension> GetExtensions()
        {
            return Array.Empty<IGameRuntimeExtension>();
        }

        protected virtual IReadOnlyList<ILaunchStage> CreateLaunchStages(GameBootstrapConfig config)
        {
            if (!string.IsNullOrWhiteSpace(config.InitialSceneID))
            {
                return new ILaunchStage[]
                {
                    new SceneSwitchLaunchStage(config.InitialSceneID, SceneTransitionStyle.Default),
                };
            }

            return new ILaunchStage[]
            {
                new SplashLaunchStage(config.SplashSceneID, config.EnableSplash),
                new SceneSwitchLaunchStage(config.TitleSceneID, SceneTransitionStyle.Simple),
            };
        }

        public async UniTask InitializeAsync(IGameRuntimeEnvironment environment, CancellationToken cancellationToken)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(GameApplication));
            if (_runtime != null) throw new InvalidOperationException("GameApplication is already initialized.");

            _runtime = new GameRuntime(environment, GetExtensions());
            await _runtime.InitializeAsync(cancellationToken);
        }

        public async UniTask RunAsync(CancellationToken cancellationToken)
        {
            if (_runtime == null) throw new InvalidOperationException("GameApplication must be initialized before RunAsync.");
            var pipeline = new GameLaunchPipeline();
            IReadOnlyList<ILaunchStage> stages = CreateLaunchStages(_runtime.BootstrapConfig);
            await pipeline.RunAsync(stages, _runtime, cancellationToken);
        }

        public async UniTask ShutdownAsync(CancellationToken cancellationToken)
        {
            GameRuntime runtime = _runtime;
            if (runtime == null) return;

            await runtime.ShutdownAsync();
            _runtime = null;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            GameRuntime runtime = _runtime;
            _runtime = null;
            runtime?.Dispose();
        }
    }
}
