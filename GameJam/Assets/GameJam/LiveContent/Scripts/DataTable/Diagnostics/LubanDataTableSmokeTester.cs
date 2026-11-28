using System;
using System.IO;
using System.Text;
using GameJam.GameConfig;
using GameJam.GameConfig.Test;
using Luban;
using UnityEngine;

namespace GameJam.DataTable.Diagnostics
{
    public sealed class LubanDataTableSmokeTester : MonoBehaviour
    {
        [Header("运行设置")]
        [SerializeField] private bool AutoRunOnStart = true;
        [SerializeField] private bool VerboseLogging = true;

        [Header("数据表")]
        [SerializeField] private TextAsset TableAsset;
        [SerializeField] private string AssetPath = "Assets/GameJam/LiveContent/DataTable/Binary/test_tbtestdata.bytes";
        [SerializeField] private string TableFileName = "test_tbtestdata";

        [Header("预期结果")]
        [SerializeField, Min(0)] private int ExpectedRowCount = 4;
        [SerializeField, Min(0)] private int ExpectedFirstId = 10000001;
        [SerializeField, Min(0)] private int ExpectedLastId = 10000004;
        [SerializeField, Min(1)] private int BenchmarkIterations = 32;

        private const string DEBUG_FLAG = "[LubanDataTableSmokeTester]";
        private const string DATA_EXTENSION = ".bytes";

        private bool _isRunning;

        private void Start()
        {
            if (AutoRunOnStart)
            {
                Run();
            }
        }

        [ContextMenu("运行 Luban 数据表测试")]
        public void Run()
        {
            if (_isRunning)
            {
                Debug.LogWarning($"{DEBUG_FLAG} 测试已经在运行中。");
                return;
            }

            _isRunning = true;

            try
            {
                string tableName = GetTableNameWithoutExtension(TableFileName);
                if (string.IsNullOrEmpty(tableName))
                {
                    throw new InvalidOperationException("TableFileName 不能为空。");
                }

                System.Diagnostics.Stopwatch loadWatch = System.Diagnostics.Stopwatch.StartNew();
                byte[] data = LoadTableBytes();
                loadWatch.Stop();

                Tables tables = CreateTables(tableName, data);
                ValidateTestDataTable(tables);

                double benchmarkMilliseconds = RunConstructAndLookupBenchmark(tableName, data);

                LogSuccess(
                    GetResolvedDataSourceLabel(),
                    data.Length,
                    tables,
                    loadWatch.Elapsed.TotalMilliseconds,
                    benchmarkMilliseconds);
            }
            catch (Exception ex)
            {
                Debug.LogError($"{DEBUG_FLAG} 测试失败：{ex.Message}\n{ex.StackTrace}");
            }
            finally
            {
                _isRunning = false;
            }
        }

        private byte[] LoadTableBytes()
        {
            if (TableAsset != null)
            {
                byte[] assetBytes = TableAsset.bytes;
                if (assetBytes == null || assetBytes.Length == 0)
                {
                    throw new InvalidOperationException($"TextAsset 数据为空。Asset={TableAsset.name}");
                }

                return assetBytes;
            }

#if UNITY_EDITOR
            string fullPath = ResolveProjectRelativeAssetPath(AssetPath);
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException("找不到 Luban 二进制数据文件。", fullPath);
            }

            byte[] fileBytes = File.ReadAllBytes(fullPath);
            if (fileBytes.Length == 0)
            {
                throw new InvalidOperationException($"Luban 二进制数据文件为空。Path={AssetPath}");
            }

            return fileBytes;
#else
            throw new InvalidOperationException("非 Editor 环境请在 Inspector 中绑定 TableAsset，或改为接入 Addressables/AssetManagement 加载。");
#endif
        }

        private Tables CreateTables(string expectedTableName, byte[] data)
        {
            return new Tables(tableName =>
            {
                if (!string.Equals(tableName, expectedTableName, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException($"生成代码请求了未预加载的表：{tableName}。当前测试只预加载：{expectedTableName}");
                }

                return ByteBuf.Wrap(data);
            });
        }

        private void ValidateTestDataTable(Tables tables)
        {
            TbTestData table = tables.TbTestData;
            int rowCount = table.DataList.Count;

            if (rowCount != ExpectedRowCount)
            {
                throw new InvalidOperationException($"行数不符合预期。Expected={ExpectedRowCount}, Actual={rowCount}");
            }

            if (table.DataMap.Count != rowCount)
            {
                throw new InvalidOperationException($"DataMap 与 DataList 数量不一致。DataMap={table.DataMap.Count}, DataList={rowCount}");
            }

            if (ExpectedFirstId > 0 && table.GetOrDefault(ExpectedFirstId) == null)
            {
                throw new InvalidOperationException($"找不到预期首个主键：{ExpectedFirstId}");
            }

            if (ExpectedLastId > 0 && table.GetOrDefault(ExpectedLastId) == null)
            {
                throw new InvalidOperationException($"找不到预期末尾主键：{ExpectedLastId}");
            }

            int previousId = 0;
            for (int i = 0; i < rowCount; i++)
            {
                TestData row = table.DataList[i];
                if (row == null)
                {
                    throw new InvalidOperationException($"第 {i} 行数据为空。");
                }

                if (row.Id <= 0)
                {
                    throw new InvalidOperationException($"第 {i} 行主键非法：{row.Id}");
                }

                if (i > 0 && row.Id <= previousId)
                {
                    throw new InvalidOperationException($"主键应保持升序，便于人工维护和差异审查。Previous={previousId}, Current={row.Id}");
                }

                if (string.IsNullOrWhiteSpace(row.Name))
                {
                    throw new InvalidOperationException($"Id={row.Id} 的 Name 为空。");
                }

                if (string.IsNullOrWhiteSpace(row.Desc))
                {
                    throw new InvalidOperationException($"Id={row.Id} 的 Desc 为空。");
                }

                if (!ReferenceEquals(table.Get(row.Id), row))
                {
                    throw new InvalidOperationException($"Id={row.Id} 的 DataMap 查询结果与 DataList 对象不一致。");
                }

                previousId = row.Id;
            }

            int missingProbeId = ExpectedFirstId > 0 ? ExpectedFirstId - 1 : -1;
            if (missingProbeId > 0 && table.GetOrDefault(missingProbeId) != null)
            {
                throw new InvalidOperationException($"GetOrDefault 对不存在主键返回了非空结果：{missingProbeId}");
            }
        }

        private double RunConstructAndLookupBenchmark(string tableName, byte[] data)
        {
            int iterationCount = Math.Max(1, BenchmarkIterations);
            int checksum = 0;
            System.Diagnostics.Stopwatch stopwatch = System.Diagnostics.Stopwatch.StartNew();

            for (int i = 0; i < iterationCount; i++)
            {
                Tables tables = CreateTables(tableName, data);
                TbTestData table = tables.TbTestData;
                for (int j = 0; j < table.DataList.Count; j++)
                {
                    TestData row = table.DataList[j];
                    checksum ^= table.Get(row.Id).Id;
                }
            }

            stopwatch.Stop();

            if (checksum == int.MinValue)
            {
                Debug.LogWarning($"{DEBUG_FLAG} Benchmark checksum reached sentinel value.");
            }

            return stopwatch.Elapsed.TotalMilliseconds;
        }

        private void LogSuccess(
            string dataSource,
            int byteLength,
            Tables tables,
            double loadMilliseconds,
            double benchmarkMilliseconds)
        {
            TbTestData table = tables.TbTestData;
            StringBuilder builder = new StringBuilder(512);
            builder.Append(DEBUG_FLAG).AppendLine(" Luban 数据表测试通过。");
            builder.Append("数据源：").Append(dataSource).Append("，大小：").Append(byteLength).AppendLine(" bytes");
            builder.Append("行数：").Append(table.DataList.Count);
            if (table.DataList.Count > 0)
            {
                builder.Append("，首个 Id：").Append(table.DataList[0].Id)
                    .Append("，末尾 Id：").Append(table.DataList[table.DataList.Count - 1].Id);
            }

            builder.AppendLine();
            builder.Append("加载耗时：").Append(loadMilliseconds.ToString("0.###")).Append(" ms")
                .Append("，").Append(BenchmarkIterations).Append(" 次构造+查询：")
                .Append(benchmarkMilliseconds.ToString("0.###")).AppendLine(" ms");

            if (VerboseLogging && table.DataList.Count > 0)
            {
                TestData first = table.DataList[0];
                builder.Append("样例：Id=").Append(first.Id)
                    .Append(", Name=").Append(first.Name)
                    .Append(", Desc=").Append(first.Desc)
                    .AppendLine();
            }

            Debug.Log(builder.ToString());
        }

        private string GetResolvedDataSourceLabel()
        {
            if (TableAsset != null)
            {
                return $"TextAsset:{TableAsset.name}";
            }

            return NormalizeRelativePath(AssetPath);
        }

        private static string GetTableNameWithoutExtension(string tableFileName)
        {
            string normalizedTableName = NormalizeRelativePath(tableFileName);
            if (normalizedTableName.EndsWith(DATA_EXTENSION, StringComparison.OrdinalIgnoreCase))
            {
                return normalizedTableName.Substring(0, normalizedTableName.Length - DATA_EXTENSION.Length);
            }

            return normalizedTableName;
        }

        private static string NormalizeRelativePath(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            return value.Trim().Trim('/', '\\').Replace('\\', '/');
        }

#if UNITY_EDITOR
        private static string ResolveProjectRelativeAssetPath(string assetPath)
        {
            string normalizedPath = NormalizeRelativePath(assetPath);
            if (string.IsNullOrEmpty(normalizedPath))
            {
                throw new InvalidOperationException("AssetPath 不能为空。");
            }

            if (!normalizedPath.StartsWith("Assets/", StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"AssetPath 必须是 Assets 下的项目相对路径：{assetPath}");
            }

            string projectRoot = Directory.GetParent(Application.dataPath)?.FullName;
            if (string.IsNullOrEmpty(projectRoot))
            {
                throw new InvalidOperationException("无法解析 Unity 项目根目录。");
            }

            return Path.GetFullPath(Path.Combine(projectRoot, normalizedPath));
        }
#endif
    }
}
