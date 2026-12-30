# GameConfigService（配置表服务）

## 概述

`GameConfigService` 是项目的配置表服务，负责通过 `CycloneGames.AssetManagement` 加载 Luban 生成的 `.bytes` 数据文件，再交给 `CycloneGames.DataTable` 构造表对象。

配置按生命周期分为两类：

- 全局配置：在应用初始化阶段加载并注册到 `DataTableRegistry`，适合道具、基础数值、常量等全程需要查询的表。
- 模块配置：功能模块在运行时通过 `GameConfigScope` 按需加载，用完后 `Dispose` 释放，适合关卡、章节、活动等局部模块的表数据。

## 目录结构

```text
LiveContent/Scripts/Services/Config/
  IGameConfigService.cs
  GameConfigService.cs
  GameConfigScope.cs
  GameConfigScopeId.cs
  GameConfigTableSetDescriptor.cs
  README.md
  Luban/
    LubanGameConfigTableSetFactory.cs
    LubanGlobalTableRegistrar.cs
```

## 主要类型

- `IGameConfigService`：业务层使用的服务接口，通过 `IGameContext.Config` 获取。
- `GameConfigService`：默认实现，使用 `IAssetPackage` 加载表资源文件。
- `GameConfigScope`：模块配置的生命周期句柄，持有局部表集合对象。原始 `.bytes` 字节在表对象构造完成后立即释放。
- `GameConfigScopeId`：模块配置的作用域枚举（位于 `GameConfigScopeId.cs`）。
- `GameConfigTableSetDescriptor`：描述某组配置需要加载的表名列表、`DataTableManifest` 清单和资源加载标签（bucket / tag / owner）。
- `DataTableLocationResolver`：把 Luban 表名解析为 Unity 资产路径，来自 `CycloneGames.DataTable.Core`。
- `DataTableManifest` 与 `DataTableManifestEntry`：声明可加载表的名称、可选的字节长度和 SHA-256，用于加载时的一致性校验。
- `AssetManagementDataTableBytesLoader`：通过 `AssetManagement` 加载 `.bytes` 对应的 `TextAsset`，来自 `CycloneGames.DataTable` 的 AssetManagement 集成。
- `LubanDataTableSetFactory` / `LubanGameConfigTableSetFactory`：把加载的字节数组包装成 Luban 的 `ByteBuf` 并构造 `DataTableSetScope`。项目代码中只有 `Services/Config/Luban/` 目录下的适配器直接引用 Luban 生成的 `Tables` 类。

## 调用方式

`GameRuntime.InitializeAsync` 会在资源包初始化完成后自动调用 `GameConfigService.InitializeGlobalAsync` 加载全局配置。`GameBootstrap` 进入 `Ready` 状态时全局表已经可读。业务代码通过 `IGameContext` 读取服务接口，不需要自己初始化该服务：

读取全局表使用 `context.Config.GetGlobal<TTable>()`。例如读取项目内置示例表 `TbTestData`（位于 `GameJam.GameConfig.Test` 命名空间）：

```csharp
using GameJam.GameConfig.Test;
using GameJam.Runtime;

public static class ConfigQueryExample
{
    public static TestData FindRow(IGameContext context, int id)
    {
        TbTestData table = context.Config.GetGlobal<TbTestData>();
        // GetOrDefault returns the row object or default when the key does not exist.
        return table != null ? table.GetOrDefault(id) : null;
    }

    public static int CountRows(IGameContext context)
    {
        TbTestData table = context.Config.GetGlobal<TbTestData>();
        return table != null ? table.DataList.Count : 0;
    }
}
```

按需加载模块表使用 `LoadScopeAsync` 返回的 `GameConfigScope`，使用完毕后通过 `using` 语句调用 `Dispose`：

```csharp
using GameConfigScope scope = await gameConfigService.LoadScopeAsync(GameConfigScopeId.TestData);
var table = scope.Get<TbTestData>();
```

## 添加一张新的 Luban 表

Luban 生成的 `Tables` 管理器类在构造时会加载它声明的全部表，所以表名清单必须覆盖生成代码会请求的所有表，漏填会在运行时报 `Luban table bytes are not loaded`。

1. 在 `DataTable/` 工具中定义新表并运行生成流程，产出 `.bytes` 数据文件（输出到 `Assets/GameJam/LiveContent/DataTable/Binary/`）和 C# 代码。确认 `.bytes` 文件已被 Addressables 收录。离线生成步骤见仓库根目录 `DataTable/README.md`。
2. 打开 `Services/Config/GameConfigTableSetDescriptor.cs`，根据加载方式修改清单：
   - 如果新表归入全局加载，把 Luban 请求的表名（不带 `.bytes` 后缀，例如 `item_tbitem`）加入 `GlobalTableNames` 数组，并在 `GlobalManifest` 的 `DataTableManifestEntry` 数组中添加同名条目。
   - 如果新表属于某个模块，把表名加入该模块的 `BattleTableNames`（或对应模块数组）及其对应的 `DataTableManifest`。
3. 如果新增的是一个全新的模块配置组，除了配置数组与 `GetScope(GameConfigScopeId)` 的 `switch` 分支外，还要在 `GameConfigScopeId.cs` 枚举中添加对应的枚举值。
4. 如果 Luban 工程中拆分了多个 `Tables` 管理器（例如分别对应全局与模块），在 `Services/Config/Luban/LubanGameConfigTableSetFactory.cs` 中为对应作用域创建包含该 `Tables` 管理器的 `DataTableSetScope` 实例。
5. 进入 Play 模式验证：在业务代码中调用 `context.Config.GetGlobal<你的表类型>()` 或 `LoadScopeAsync`，检查返回表对象中的列表和主键索引是否正常读取。

`DataTableManifestEntry` 支持补充 `expectedByteLength` 和 `sha256Hex` 做严格的文件一致性校验。开发阶段只填写表名即可；如果流水线开启了哈希校验，由构建流程生成清单中的哈希值。

## 常见错误

- 运行时报 `Luban table bytes are not loaded`：`GameConfigTableSetDescriptor` 中遗漏了生成代码需要请求的表名，把缺失的表名补进对应清单即可。
- Addressables 找不到 `.bytes` 文件：检查 `Assets/GameJam/LiveContent/DataTable/Binary/` 下的 `.bytes` 文件是否已加入 Addressables 分组。
- 报错 `DataTableRegistry is already initialized` 或全局表重复初始化：全局配置只允许初始化一次。需要重置时调用 `GameConfigService.Reset()`。
- 原始字节文件在加载后没有常驻内存：这是预期行为。`Tables` 构造完成后，所有查询都走生成代码内部的 `Dictionary` 和 `List`，`GameConfigScope.Dispose()` 只释放局部表对象引用并解除句柄。

## 性能注意事项

表的加载和反序列化只发生在应用初始化或模块加载阶段，不要在 `Update` 等逐帧逻辑中调用 `LoadScopeAsync` 或重复初始化表。表对象构造完成后，主键查询和数据遍历都直接在内存集合上完成，不再访问 `TextAsset` 或资源句柄。`DataTable/Diagnostics/LubanDataTableSmokeTester` 是一个手动验证脚本，仅供开发调试时手动运行，不在正常游戏流程中使用。
