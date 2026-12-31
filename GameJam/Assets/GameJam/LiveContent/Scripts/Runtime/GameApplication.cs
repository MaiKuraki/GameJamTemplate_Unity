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
            if (config == null) throw new ArgumentNullException(nameof(config));
            GameLaunchStageEntry[] entries = config.LaunchStages;
            if (entries == null || entries.Length == 0)
                throw new InvalidOperationException("GameBootstrapConfig.LaunchStages is empty; configure at least one launch stage.");

            var stages = new List<ILaunchStage>(entries.Length);
            for (int i = 0; i < entries.Length; i++)
            {
                GameLaunchStageEntry entry = entries[i];
                if (entry == null)
                    throw new InvalidOperationException($"Launch stage at index {i} is null.");
                if (string.IsNullOrWhiteSpace(entry.SceneID))
                    throw new InvalidOperationException($"Launch stage at index {i} has an empty Scene ID.");

                switch (entry.Kind)
                {
                    case GameLaunchStageKind.Splash:
                        stages.Add(new SplashLaunchStage(entry.SceneID, entry.IsEnabled));
                        break;
                    case GameLaunchStageKind.SwitchScene:
                        stages.Add(new SceneSwitchLaunchStage(entry.SceneID, entry.TransitionStyle, entry.IsEnabled));
                        break;
                    default:
                        throw new InvalidOperationException($"Unsupported launch stage kind '{entry.Kind}' at index {i}.");
                }
            }

            return stages.ToArray();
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
