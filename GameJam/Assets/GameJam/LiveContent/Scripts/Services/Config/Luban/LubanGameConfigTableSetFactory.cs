using System;
using CycloneGames.DataTable;
using CycloneGames.DataTable.Unity.Integrations.Luban;
using GameJam.GameConfig;
using GameJam.GameConfig.Test;

namespace GameJam.Services.Config.Luban
{
    /// <summary>
    /// Builds an immutable <see cref="DataTableCatalog"/> from Luban-generated tables.
    /// Frame-owned catalog replaces the old project-level registry/scope wrappers.
    /// </summary>
    internal static class LubanGameConfigTableSetFactory
    {
        public static DataTableCatalog CreateGlobalCatalog(IDataTableBytesProvider bytesProvider)
        {
            return CreateTestDataCatalog(bytesProvider);
        }

        public static DataTableCatalog CreateTestDataCatalog(IDataTableBytesProvider bytesProvider)
        {
            if (bytesProvider == null)
            {
                throw new ArgumentNullException(nameof(bytesProvider));
            }

            Tables tables = LubanDataTableDecoder.Decode(
                bytesProvider,
                byteBufLoader => new Tables(byteBufLoader),
                DataTableLoadLimits.Default);

            return new DataTableCatalogBuilder(1)
                .Add<TbTestData>(tables.TbTestData)
                .Build();
        }
    }
}
