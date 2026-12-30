using System;
using System.Threading;
using CycloneGames.SceneManagement.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.AOT;

namespace GameJam.Scene
{
    /// <summary>
    /// Business-facing navigation facade over the single SceneFlow instance. UI windows and gameplay code call
    /// this instead of constructing scene identifiers, loading scenes directly, or touching any global navigator.
    /// </summary>
    public interface IGameFlow
    {
        bool IsTransitioning { get; }
        string CurrentSceneID { get; }
        bool IsShuttingDown { get; }
        SceneTransitionResult LastResult { get; }

        /// <summary>Raised after a transition completes with Failed or ConcurrentTransition.</summary>
        event Action<SceneTransitionResult> TransitionFailed;

        UniTask<SceneTransitionResult> SwitchToAsync(
            string sceneID,
            SceneTransitionStyle transitionStyle = SceneTransitionStyle.Default,
            CancellationToken cancellationToken = default);

        UniTask<bool> StartGameAsync(
            SceneTransitionStyle transitionStyle = SceneTransitionStyle.Default,
            CancellationToken cancellationToken = default);

        UniTask<bool> ReturnToTitleAsync(
            SceneTransitionStyle transitionStyle = SceneTransitionStyle.Default,
            CancellationToken cancellationToken = default);

        UniTask RequestQuitAsync(CancellationToken cancellationToken = default);
    }
}
