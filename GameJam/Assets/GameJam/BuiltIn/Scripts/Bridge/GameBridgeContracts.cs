using System;
using System.Reflection;
using System.Threading;
using CycloneGames.AssetManagement.Runtime;
using CycloneGames.SceneManagement.Runtime;
using Cysharp.Threading.Tasks;
using GameJam.AOT;

namespace GameJam.Bridge
{
    /// <summary>
    /// Hot-domain application entry instantiated by AOT after the asset package and SceneFlow are ready.
    /// Lifecycle is strictly InitializeAsync -> RunAsync -> ShutdownAsync (or Dispose on emergency teardown).
    /// </summary>
    public interface IGameApplication : IDisposable
    {
        UniTask InitializeAsync(IGameRuntimeEnvironment environment, CancellationToken cancellationToken);
        UniTask RunAsync(CancellationToken cancellationToken);
        UniTask ShutdownAsync(CancellationToken cancellationToken);
    }

    /// <summary>
    /// AOT-owned ports and infrastructure handed to the hot-domain application. Hot code never resolves
    /// these through a static service locator.
    /// </summary>
    public interface IGameRuntimeEnvironment
    {
        IAssetModule AssetModule { get; }
        IAssetPackage AssetPackage { get; }
        IAssetSceneLoader SceneLoader { get; }
        GameSceneCatalog SceneCatalog { get; }
        ISceneLeaseProvider LeaseProvider { get; }
        IPersistentSceneProvider PersistentScene { get; }
        SceneRootHost RootHost { get; }
        SceneFlow SceneFlow { get; }
        ISceneLifecycleBinder LifecycleBinder { get; }
        ISceneTransitionPresenterBinder PresenterBinder { get; }
        GameSceneMemoryReclaim MemoryReclaim { get; }
        GameBootstrapConfig Config { get; }
        Func<CancellationToken, UniTask> RequestQuitAsync { get; }

        /// <summary>
        /// Unloads Scene_Launch once a StreamingScene is active. Idempotent. Never leaves the persistent scene active
        /// before a switch (SceneManager.SetActiveScene returns false for an already-active scene).
        /// </summary>
        Func<UniTask> ReleaseBootstrapSceneAsync { get; }
    }

    public interface ISceneLifecycleBinder
    {
        void BindSceneLifecycle(string sceneID, ISceneLifecycle lifecycle);
        void UnbindSceneLifecycle(string sceneID, ISceneLifecycle lifecycle);
    }

    public interface ISceneTransitionPresenterBinder
    {
        void Bind(ISceneTransitionPresenter presenter);
        void Unbind(ISceneTransitionPresenter presenter);
    }

    /// <summary>
    /// Seam for loading the assembly that contains <see cref="IGameApplication"/>. The default implementation
    /// uses the already loaded assembly or Assembly.Load; a HybridCLR host supplies a component implementing
    /// this interface to load metadata and hot-update DLL bytes before returning the Assembly.
    /// </summary>
    public interface IHotUpdateAssemblyLoader
    {
        UniTask<Assembly> LoadAsync(string assemblyName, CancellationToken cancellationToken);
    }
}
