using System;
using System.Threading;
using CycloneGames.AssetManagement.Runtime;
using CycloneGames.SceneManagement.Runtime;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace GameJam.AOT
{
    /// <summary>
    /// Memory policy between streaming scenes. Idle handle eviction is cheap and runs on every transition;
    /// process-wide unused-asset collection is bounded to every N transitions or an explicit request because it
    /// scans all loaded objects and stalls the transition that awaits it. Runs underneath the transition mask.
    /// </summary>
    public sealed class GameSceneMemoryReclaim : ISceneMemoryReclaim
    {
        private static readonly AssetCacheRetentionPolicy IdleTrimPolicy =
            AssetCacheRetentionPolicy.EvictAllIdle;

        private readonly IAssetPackage _package;
        private readonly int _fullReclaimInterval;
        private int _transitionsSinceReclaim;
        private bool _reclaimRequested;

        public GameSceneMemoryReclaim(IAssetPackage package, int fullReclaimInterval = 8)
        {
            _package = package ?? throw new ArgumentNullException(nameof(package));
            _fullReclaimInterval = Math.Max(1, fullReclaimInterval);
        }

        public void RequestReclaim()
        {
            _reclaimRequested = true;
        }

        public async UniTask ExecuteAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _package.TrimIdleCache(IdleTrimPolicy);

            _transitionsSinceReclaim++;
            if (!_reclaimRequested && _transitionsSinceReclaim < _fullReclaimInterval)
                return;

            _transitionsSinceReclaim = 0;
            _reclaimRequested = false;
            await Resources.UnloadUnusedAssets().ToUniTask(cancellationToken: cancellationToken);
        }
    }
}
