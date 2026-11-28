using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using CycloneGames.Logging;
using GameJam.Bootstrap;
using MackySoft.Navigathena;
using MackySoft.Navigathena.SceneManagement;
using MackySoft.Navigathena.SceneManagement.Utilities;
using MackySoft.Navigathena.Transitions;
using UnityStarter.UI;
using UnityEngine;

namespace GameJam.Scene
{
    /// <summary>
    /// Everything a GridWipe scene transition needs. It is a plain value object with no asset or
    /// third-party dependencies, so callers can describe a transition in one line.
    /// </summary>
    public readonly struct GridWipeTransitionData
    {
        public float EnterDuration { get; }
        public float ExitDuration { get; }
        public float LoadingDelay { get; }
        public GridWipePattern EnterPattern { get; }
        public GridWipePattern ExitPattern { get; }
        public GridWipeTileAnim EnterAnim { get; }
        public GridWipeTileAnim ExitAnim { get; }
        public GridWipeTileShape Shape { get; }
        public Texture EnterTextureA { get; }
        public Texture EnterTextureB { get; }

        public GridWipeTransitionData(
            float enterDuration = 0.5f,
            float exitDuration = 0.5f,
            float loadingDelay = 0f,
            GridWipePattern enterPattern = GridWipePattern.DiagonalBottomLeft,
            GridWipePattern exitPattern = GridWipePattern.Random,
            GridWipeTileAnim enterAnim = GridWipeTileAnim.Shrink,
            GridWipeTileAnim exitAnim = GridWipeTileAnim.ShrinkAndFade,
            GridWipeTileShape shape = GridWipeTileShape.Square,
            Texture enterTextureA = null,
            Texture enterTextureB = null)
        {
            EnterDuration = Mathf.Max(0.01f, enterDuration);
            ExitDuration = Mathf.Max(0.01f, exitDuration);
            LoadingDelay = Mathf.Max(0f, loadingDelay);
            EnterPattern = enterPattern;
            ExitPattern = exitPattern;
            EnterAnim = enterAnim;
            ExitAnim = exitAnim;
            Shape = shape;
            EnterTextureA = enterTextureA;
            EnterTextureB = enterTextureB;
        }
    }

    /// <summary>
    /// Navigathena transition director backed by the project's own UI/GridWipe shader.
    /// The scene is loaded additively; the behaviour on its root drives the wipe.
    /// </summary>
    public sealed class GridWipeTransitionDirector : ITransitionDirector
    {
        private readonly ISceneIdentifier _sceneIdentifier;
        private readonly GridWipeTransitionData _data;

        public GridWipeTransitionDirector(ISceneIdentifier sceneIdentifier, GridWipeTransitionData data)
        {
            _sceneIdentifier = sceneIdentifier ?? throw new ArgumentNullException(nameof(sceneIdentifier));
            _data = data;
        }

        public ITransitionHandle CreateHandle() => new GridWipeHandle(_sceneIdentifier, _data);

        private sealed class GridWipeHandle : ITransitionHandle, IProgress<IProgressDataStore>
        {
            private const string DEBUG_FLAG = "[GridWipeTransition]";

            private readonly ISceneIdentifier _sceneIdentifier;
            private readonly GridWipeTransitionData _data;
            private MackySoft.Navigathena.SceneManagement.ISceneHandle _sceneHandle;
            private GridWipeTransitionBehaviour _behaviour;

            public GridWipeHandle(ISceneIdentifier sceneIdentifier, GridWipeTransitionData data)
            {
                _sceneIdentifier = sceneIdentifier;
                _data = data;
            }

            public async UniTask Start(CancellationToken cancellation = default)
            {
                TransitionSceneLoad load = await TransitionSceneLoader.LoadAsync(
                    _sceneIdentifier, cancellation, DEBUG_FLAG);

                if (!load.Success)
                {
                    // Editor scene load can hang; degrade to an instant scene switch.
                    return;
                }

                if (!load.Scene.TryGetComponentInScene(out _behaviour, true) || _behaviour == null)
                {
                    throw new InvalidOperationException(
                        $"{DEBUG_FLAG} No GridWipeTransitionBehaviour in scene '{load.Scene.name}'.");
                }

                _sceneHandle = load.Handle;
                _behaviour.InitTransitionData(_data);
                GameJamLog.Channel.Info(
                    $"{DEBUG_FLAG} Cover: {_data.EnterPattern}/{_data.EnterAnim} over {_data.EnterDuration:F2}s.");
                await _behaviour.StartTransition(cancellation);
            }

            public async UniTask End(CancellationToken cancellation = default)
            {
                try
                {
                    if (_behaviour != null)
                    {
                        GameJamLog.Channel.Info(
                            $"{DEBUG_FLAG} Reveal: {_data.ExitPattern}/{_data.ExitAnim} over {_data.ExitDuration:F2}s.");
                        await _behaviour.EndTransition(cancellation);
                    }
                }
                finally
                {
                    _behaviour = null;
                    if (_sceneHandle != null)
                    {
                        await _sceneHandle.Unload(cancellationToken: cancellation);
                        _sceneHandle = null;
                    }
                }
            }

            public void Report(IProgressDataStore progressDataStore)
            {
                if (_behaviour != null && progressDataStore.TryGetData(out LoadingProgressData progress))
                {
                    _behaviour.Report(progress);
                }
            }
        }
    }
}
