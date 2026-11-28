using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using CycloneGames.AssetManagement.Runtime;
using CycloneGames.DataTable;
using CycloneGames.DataTable.Unity.Integrations.AssetManagement;

namespace GameJam.Services.Config
{
    /// <summary>
    /// Owns the single global config catalog plus short-lived module catalogs.
    /// The catalog is an immutable, non-owning type index produced by CycloneGames.DataTable;
    /// no project-level registry or disposable scope wrapper is needed.
    /// </summary>
    public sealed class GameConfigService : IGameConfigService
    {
        private const string DATA_TABLE_BASE_DIRECTORY =
            "Assets/GameJam/LiveContent/DataTable/Binary";

        private readonly SemaphoreSlim _globalLock = new SemaphoreSlim(1, 1);
        private readonly IDataTableLocationResolver _locationResolver;
        private IAssetPackage _assetPackage;
        private DataTableCatalog _globalCatalog;
        private bool _isGlobalReady;

        public GameConfigService()
            : this(new DataTableLocationResolver(DATA_TABLE_BASE_DIRECTORY))
        {
        }

        internal GameConfigService(IDataTableLocationResolver locationResolver)
        {
            _locationResolver = locationResolver ?? throw new ArgumentNullException(nameof(locationResolver));
        }

        public bool IsGlobalReady => _isGlobalReady;

        public async UniTask InitializeGlobalAsync(
            IAssetPackage assetPackage,
            CancellationToken cancellationToken = default)
        {
            if (assetPackage == null)
            {
                throw new ArgumentNullException(nameof(assetPackage));
            }

            if (_isGlobalReady)
            {
                return;
            }

            await _globalLock.WaitAsync(cancellationToken);
            try
            {
                if (_isGlobalReady)
                {
                    return;
                }

                GameConfigTableSetDescriptor descriptor = GameConfigTableSetDescriptor.Global;
                using (AssetManagementDataTableBytesLoader loader = CreateBytesLoader(assetPackage, descriptor))
                {
                    await loader.LoadAsync(descriptor.TableNames, cancellationToken);
                    _globalCatalog = descriptor.CreateCatalog(loader);
                }

                _assetPackage = assetPackage;
                _isGlobalReady = true;
            }
            finally
            {
                _globalLock.Release();
            }
        }

        public TTable GetGlobal<TTable>() where TTable : class
        {
            ThrowIfGlobalNotReady();

            TTable table = _globalCatalog.GetOrDefault<TTable>();
            if (table == null)
            {
                throw new InvalidOperationException($"Global game config table not found: {typeof(TTable).FullName}");
            }

            return table;
        }

        public bool TryGetGlobal<TTable>(out TTable table) where TTable : class
        {
            if (!_isGlobalReady || _globalCatalog == null)
            {
                table = null;
                return false;
            }

            return _globalCatalog.TryGet(out table);
        }

        public async UniTask<GameConfigScope> LoadScopeAsync(
            GameConfigScopeId scopeId,
            CancellationToken cancellationToken = default)
        {
            if (_assetPackage == null)
            {
                throw new InvalidOperationException(
                    "GameConfigService has no asset package. Call InitializeGlobalAsync before loading module scopes.");
            }

            GameConfigTableSetDescriptor descriptor = GameConfigTableSetDescriptor.GetScope(scopeId);
            AssetManagementDataTableBytesLoader loader = CreateBytesLoader(_assetPackage, descriptor);
            try
            {
                await loader.LoadAsync(descriptor.TableNames, cancellationToken);
                return new GameConfigScope(scopeId, descriptor.CreateCatalog(loader));
            }
            finally
            {
                loader.Dispose();
            }
        }

        private AssetManagementDataTableBytesLoader CreateBytesLoader(
            IAssetPackage assetPackage,
            GameConfigTableSetDescriptor descriptor)
        {
            DataTableAssetLoadContext loadContext = descriptor.AssetLoadContext.WithOwner(nameof(GameConfigService));
            return new AssetManagementDataTableBytesLoader(
                assetPackage,
                loadContext,
                _locationResolver,
                manifest: descriptor.Manifest);
        }

        public void Reset()
        {
            _globalCatalog = null;
            _assetPackage = null;
            _isGlobalReady = false;
        }

        private void ThrowIfGlobalNotReady()
        {
            if (!_isGlobalReady)
            {
                throw new InvalidOperationException("Global game config tables are not initialized.");
            }
        }
    }
}
