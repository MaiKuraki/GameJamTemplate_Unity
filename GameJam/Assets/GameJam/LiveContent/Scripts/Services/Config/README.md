# GameConfigService

## 用途

`GameConfigService` 是项目层配置表服务，负责把 Luban 生成的 `.bytes` 数据接入 `CycloneGames.AssetManagement` 和 `CycloneGames.DataTable`。

它把配置分成两类生命周期：

- 全局配置：游戏初始化时加载，注册到 `DataTableRegistry`，适合道具、基础数值、UI 常量等常驻表。
- 模块配置：功能模块运行时通过 `GameConfigScope` 按需加载，用完 `Dispose`，适合关卡、章节、活动或大型局部玩法表。

## 核心类型

- `IGameConfigService`：玩法层依赖的服务接口。
- `GameConfigService`：默认实现，使用 `IAssetPackage` 加载表资源。
- `GameConfigScope`：模块级表生命周期句柄，持有局部表对象；原始 `.bytes` 资源在表构造后会尽早释放。
- `GameConfigScopeId`：模块配置作用域标识。
- `DataTableLocationResolver`：把 Luban 表名解析到 Unity 资产路径，来自 `CycloneGames.DataTable.Core`。
- `DataTableManifest`：描述可加载表、可选字节长度和 SHA-256，用于加载期一致性校验。
- `DataTableAssetLoadContext`：描述 DataTable 资源加载时使用的 bucket、tag 和 owner，来自 AssetManagement integration。
- `AssetManagementDataTableBytesLoader`：通过 `AssetManagement` 加载 `.bytes` 对应的 `TextAsset`，来自 `CycloneGames.DataTable` 的 AssetManagement integration。
- `LubanDataTableSetFactory`：把已加载的 `byte[]` 适配为 Luban `ByteBuf`，来自 `CycloneGames.DataTable` 的 Luban integration。
- `DataTableTableMapBuilder`：显式建立生成表类型到表对象的映射，避免 IL2CPP/AOT 下依赖反射。
- `LubanGameConfigTableSetFactory`：项目层 Luban 适配器，负责创建 `DataTableSetScope`，也是唯一直接接触 Luban 生成 `Tables` 的正式运行时代码。
- `LubanGlobalTableRegistrar`：把全局表注册进 `DataTableRegistry`。

## 解耦边界

普通玩法逻辑不直接引用 `Luban`、`ByteBuf`、`Tables` 或 `LubanDataTableSetFactory`。正式运行时只有 `Services/Config/Luban/` 下的适配器知道 Luban 生成代码结构：

```text
GameInstance / Gameplay
  -> IGameConfigService
    -> GameConfigService
      -> GameConfigTableSetDescriptor
        -> Services/Config/Luban/* 适配 Luban 生成代码
```

`DataTable/Diagnostics/LubanDataTableSmokeTester` 是手动验证脚本，可以直接引用 Luban；它不属于正式玩法访问路径。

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

## 接入步骤

`GameInstance.Initialize()` 会在 `AssetPackage` 可用后初始化全局配置：

```csharp
var package = assetModule.GetPackage(AssetPackageName.DefaultPackage);
await Singleton<GameConfigService>.Instance.InitializeGlobalAsync(package);
```

读取全局表：

```csharp
var table = Singleton<GameConfigService>.Instance.GetGlobal<TbTestData>();
```

按需加载模块表：

```csharp
using GameConfigScope scope = await Singleton<GameConfigService>.Instance.LoadScopeAsync(GameConfigScopeId.TestData);
var table = scope.Get<TbTestData>();
```

## 配置表清单

所有表清单入口都在 `GameConfigTableSetDescriptor.cs`。

配置全局常驻表：

```csharp
private static readonly DataTableAssetLoadContext GlobalAssetLoadContext =
    new DataTableAssetLoadContext("DataTable.Global", "GameConfig.Global");

private static readonly DataTableManifest GlobalManifest = new DataTableManifest(
    DataTableManifest.DEFAULT_SCHEMA_VERSION,
    new[]
    {
        new DataTableManifestEntry("test_tbtestdata"),
    },
    requireKnownTables: true);

private static readonly string[] GlobalTableNames =
{
    "test_tbtestdata",
};
```

这里填写 Luban 生成代码请求的表名，不带 `.bytes` 后缀。比如生成文件是 `item_tbitem.bytes`，这里填写 `item_tbitem`。

`DataTableManifestEntry` 可以继续补充 `expectedByteLength` 和 `sha256Hex` 做强一致性校验。GameJam 阶段可以先只维护表名；正式热更新管线中建议由 Luban 构建脚本自动生成 manifest，避免手写 hash。

配置模块按需表：

```csharp
private static readonly string[] BattleTableNames =
{
    "battle_tbmonster",
    "battle_tbskill",
};

private static readonly DataTableManifest BattleManifest = new DataTableManifest(
    DataTableManifest.DEFAULT_SCHEMA_VERSION,
    new[]
    {
        new DataTableManifestEntry("battle_tbmonster"),
        new DataTableManifestEntry("battle_tbskill"),
    },
    requireKnownTables: true);

public static GameConfigTableSetDescriptor GetScope(GameConfigScopeId scopeId)
{
    switch (scopeId)
    {
        case GameConfigScopeId.Battle:
            return new GameConfigTableSetDescriptor(
                new DataTableAssetLoadContext("DataTable.Module.Battle", "GameConfig.Module"),
                BattleTableNames,
                BattleManifest);
        default:
            throw new ArgumentOutOfRangeException(nameof(scopeId), scopeId, "Unknown game config scope.");
    }
}
```

新增模块 scope 时，还需要在 `GameConfigScopeId.cs` 中增加枚举值：

```csharp
public enum GameConfigScopeId
{
    TestData = 0,
    Battle = 1,
}
```

当前 Luban 的 `Tables` manager 构造函数会加载它声明的所有表，所以 `GlobalTableNames` 或某个模块表清单必须包含该 manager 构造时会请求的全部表名。若漏填，会在运行时报 `Luban table bytes are not loaded`。

## 扩展新表

当前 `Tables` manager 只包含 `test_tbtestdata`。新增 Luban 表后，需要同步更新：

- `GameConfigTableSetDescriptor.GlobalTableNames`

如果后续 Luban 拆出多个 manager，例如 `BattleTables`、`DialogueTables`，建议只修改 `Services/Config/Luban/LubanGameConfigTableSetFactory.cs` 和 `GameConfigTableSetDescriptor.cs`：前者负责创建对应 `DataTableSetScope`，后者只负责把 `GameConfigScopeId` 映射到表名、manifest 和 factory。

## 常见错误

- Addressables 找不到 `.bytes`：确认 `Assets/GameJam/LiveContent/DataTable/Binary/*.bytes` 已被 Addressables 管理，或在 Editor 下使用项目相对路径 fallback。
- 新增表后运行时报 `table bytes are not loaded`：说明 descriptor 中漏填了 Luban 生成代码会请求的表名。
- `DataTableRegistry is initialized`：全局表只允许初始化一次；测试或热重载前调用 `GameConfigService.Reset()`。

## 最小验证步骤

1. 运行 Luban 生成 `.bytes` 和 `Generated/DataTable` 代码。
2. 进入 Unity Play Mode，执行正常启动流程。
3. 确认 `GameInstance` 初始化没有配置表异常。
4. 在任意玩法代码中调用 `GetGlobal<TbTestData>()`，能读取 `DataList` 和主键查询。

## 性能注意事项

表加载发生在初始化或模块进入阶段，不应放在 `Update` 等热路径。Luban 表构造完成后，查询走生成代码的 `Dictionary` / `List`，不依赖资产 handle。当前实现会在 `Tables` 构造完成后释放 `TextAsset` handle 和原始 bytes，`GameConfigScope.Dispose()` 只负责释放局部表对象引用。

