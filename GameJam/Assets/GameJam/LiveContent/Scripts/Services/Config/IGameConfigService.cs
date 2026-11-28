using System.Threading;
using Cysharp.Threading.Tasks;
using CycloneGames.AssetManagement.Runtime;

namespace GameJam.Services.Config
{
    public interface IGameConfigService
    {
        bool IsGlobalReady { get; }

        UniTask InitializeGlobalAsync(IAssetPackage assetPackage, CancellationToken cancellationToken = default);

        TTable GetGlobal<TTable>() where TTable : class;

        bool TryGetGlobal<TTable>(out TTable table) where TTable : class;

        UniTask<GameConfigScope> LoadScopeAsync(
            GameConfigScopeId scopeId,
            CancellationToken cancellationToken = default);

        void Reset();
    }
}
