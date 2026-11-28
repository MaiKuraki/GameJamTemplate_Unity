using System;
using System.Collections.Generic;
using CycloneGames.DataTable;
using CycloneGames.DataTable.Unity.Integrations.AssetManagement;
using GameJam.AssetManagement;
using GameJam.Services.Config.Luban;

namespace GameJam.Services.Config
{
    /// <summary>
    /// Immutable description of one config table set: where its bytes live, how they are loaded,
    /// and which factory turns them into a <see cref="DataTableCatalog"/>.
    /// </summary>
    internal readonly struct GameConfigTableSetDescriptor
    {
        private delegate DataTableCatalog CreateCatalogDelegate(IDataTableBytesProvider bytesProvider);

        private static readonly string[] GlobalTableNames =
        {
            "test_tbtestdata",
        };

        private static readonly string[] TestDataTableNames =
        {
            "test_tbtestdata",
        };

        private static readonly DataTableAssetLoadContext GlobalAssetLoadContext =
            GameJamAssetRuntimeLabels.CreateGlobalGameConfigLoadContext();

        private static readonly DataTableAssetLoadContext TestDataAssetLoadContext =
            GameJamAssetRuntimeLabels.CreateTestDataGameConfigLoadContext();

        private static readonly DataTableManifest GlobalManifest = new DataTableManifest(
            DataTableManifest.DEFAULT_SCHEMA_VERSION,
            new[] { new DataTableManifestEntry("test_tbtestdata") },
            requireKnownTables: true);

        private static readonly DataTableManifest TestDataManifest = new DataTableManifest(
            DataTableManifest.DEFAULT_SCHEMA_VERSION,
            new[] { new DataTableManifestEntry("test_tbtestdata") },
            requireKnownTables: true);

        private static readonly GameConfigTableSetDescriptor GlobalDescriptor =
            new GameConfigTableSetDescriptor(
                GlobalAssetLoadContext,
                GlobalTableNames,
                GlobalManifest,
                LubanGameConfigTableSetFactory.CreateGlobalCatalog);

        private static readonly GameConfigTableSetDescriptor TestDataDescriptor =
            new GameConfigTableSetDescriptor(
                TestDataAssetLoadContext,
                TestDataTableNames,
                TestDataManifest,
                LubanGameConfigTableSetFactory.CreateTestDataCatalog);

        private readonly DataTableAssetLoadContext _assetLoadContext;
        private readonly DataTableManifest _manifest;
        private readonly CreateCatalogDelegate _catalogFactory;
        private readonly string[] _tableNames;

        private GameConfigTableSetDescriptor(
            DataTableAssetLoadContext assetLoadContext,
            string[] tableNames,
            DataTableManifest manifest,
            CreateCatalogDelegate catalogFactory)
        {
            _assetLoadContext = assetLoadContext;
            _tableNames = tableNames;
            _manifest = manifest;
            _catalogFactory = catalogFactory ?? throw new ArgumentNullException(nameof(catalogFactory));
        }

        public DataTableAssetLoadContext AssetLoadContext => _assetLoadContext;

        public DataTableManifest Manifest => _manifest;

        public IReadOnlyList<string> TableNames => _tableNames;

        public static GameConfigTableSetDescriptor Global => GlobalDescriptor;

        public static GameConfigTableSetDescriptor GetScope(GameConfigScopeId scopeId)
        {
            switch (scopeId)
            {
                case GameConfigScopeId.TestData:
                    return TestDataDescriptor;
                default:
                    throw new ArgumentOutOfRangeException(nameof(scopeId), scopeId, "Unknown game config scope.");
            }
        }

        public DataTableCatalog CreateCatalog(IDataTableBytesProvider bytesProvider)
        {
            if (bytesProvider == null)
            {
                throw new ArgumentNullException(nameof(bytesProvider));
            }

            return _catalogFactory(bytesProvider);
        }
    }
}
