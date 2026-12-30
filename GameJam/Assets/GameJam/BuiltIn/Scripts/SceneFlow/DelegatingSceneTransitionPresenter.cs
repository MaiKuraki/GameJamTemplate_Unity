using System;
using System.Threading;
using CycloneGames.SceneManagement.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.Bridge;

namespace GameJam.AOT
{
    /// <summary>
    /// Forwards SceneFlow transition calls to the currently bound presenter (null-safe before hot code binds).
    /// Once a ShowAsync starts on a presenter, HideAsync or RecoverAsync is routed back to that same presenter
    /// even if bindings change in between, so no mask can be orphaned on a different presenter instance.
    /// </summary>
    public sealed class DelegatingSceneTransitionPresenter : ISceneTransitionPresenter, ISceneTransitionPresenterBinder
    {
        private ISceneTransitionPresenter _current;
        private ISceneTransitionPresenter _activeTransitionPresenter;

        public void Bind(ISceneTransitionPresenter presenter)
        {
            _current = presenter ?? throw new ArgumentNullException(nameof(presenter));
        }

        public void Unbind(ISceneTransitionPresenter presenter)
        {
            if (ReferenceEquals(_current, presenter)) _current = null;
        }

        public UniTask ShowAsync(string targetSceneID, CancellationToken cancellationToken)
        {
            ISceneTransitionPresenter presenter = _current;
            _activeTransitionPresenter = presenter;
            return presenter != null ? presenter.ShowAsync(targetSceneID, cancellationToken) : UniTask.CompletedTask;
        }

        public async UniTask HideAsync(CancellationToken cancellationToken)
        {
            ISceneTransitionPresenter presenter = _activeTransitionPresenter ?? _current;
            try
            {
                if (presenter != null) await presenter.HideAsync(cancellationToken);
            }
            finally
            {
                _activeTransitionPresenter = null;
            }
        }

        public async UniTask RecoverAsync(SceneFailureCode failureCode, CancellationToken cancellationToken)
        {
            ISceneTransitionPresenter presenter = _activeTransitionPresenter ?? _current;
            try
            {
                if (presenter != null) await presenter.RecoverAsync(failureCode, cancellationToken);
            }
            finally
            {
                _activeTransitionPresenter = null;
            }
        }

        public void ReportProgress(in SceneTransitionProgress progress)
        {
            ISceneTransitionPresenter presenter = _activeTransitionPresenter ?? _current;
            if (presenter != null) presenter.ReportProgress(in progress);
        }
    }
}
