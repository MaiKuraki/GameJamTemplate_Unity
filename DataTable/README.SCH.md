# DataTable 配置工作流

本目录把 Luban 表结构和数据导出为 Unity 运行时可加载的代码与二进制。运行时代码由 `CycloneGames.DataTable` 包承接，Luban 工具位于 `Tools/Luban/`。

生成由事务式管线执行：先核对工具链与输入，再在候选目录生成，全部校验通过后才发布到 live 目录。失败不会留下半套产物。

## 目录职责

| 路径 | 用途 |
| --- | --- |
| `Luban/build_config.ini` | 工具身份、CodeGen 项目位置、各 profile 的输入输出 |
| `Luban/luban.conf` | Luban 的 schema 文件、数据目录和 target 定义 |
| `Luban/Datas/` | 表格数据，含 `__tables__.xlsx`、`__beans__.xlsx`、`__enums__.xlsx` 和业务表 |
| `Luban/Defines/` | 预留定义目录，新增片段后要同步 `luban.conf` 的 `schemaFiles` |
| `Luban/Generated/` | `server` 与 `all` profile 的输出根 |
| `Luban/.cyclonegames-datatable-writer.lock/`、`Luban/.cyclonegames-datatable-transactions/` | 运行期目录，已被 gitignore，不要手工删除 |
| `CycloneGames.DataTable.CodeGen/` | 随仓库 vendor 的 CodeGen 工具（`CycloneGames.DataTable.CodeGen.csproj`），驱动整条管线 |

## 工具链

| 项 | 当前值 |
| --- | --- |
| Luban | `Tools/Luban/Luban.exe` / `Luban.dll`，版本 `5.1.0` |
| Luban 身份 | `build_config.ini` 的 `executable_sha256` / `windows_executable_sha256` |
| .NET SDK | 8.0+；`global.json` 最低 `8.0.100`，`rollForward: latestMajor` |
| .NET 运行时 | 目标 `net8.0`，`RollForward=Major` |
| CodeGen 项目 | `DataTable/CycloneGames.DataTable.CodeGen/CycloneGames.DataTable.CodeGen.csproj`（随仓库 vendor），由 launcher 解析 |

Luban 可执行文件的 SHA-256 需要人工确认，替换工具时同时更新 `executable_version` 与两个 SHA-256。这条约束针对工具本身，与表格内容无关。

## 输入哈希与产物回执

管线不保存人工批准的哈希值。每次运行从当前工作树计算 `sourceHash`，写进产物回执，`check` 用回执与当前哈希比对。

```mermaid
flowchart LR
    A["build_config.ini · luban.conf"] --> D[ComputeSourceHash]
    B["Datas/ · Defines/ · config/"] --> D
    C[CodeGen 源码] --> D
    D --> E[sourceHash]
    E --> F["generate 写入回执"]
    F --> G["check 比对回执与当前哈希"]
```

输入集合固定为六类：`build_config.ini`、`luban.conf`、`Datas/`、`Defines/`、`config/`、CodeGen 源码目录。文本文件先做 CRLF 到 LF 归一化，禁止 UTF-8 BOM，严格校验 UTF-8；二进制按原始字节哈希。所有条目按 `StringComparer.Ordinal` 排序后用换行拼接，取 SHA-256。

```text
F text   565f5d5ced476ed1a77c40778dba3e77ab4f33c43868f7a214a49bef164e22dc DataTable/Luban/build_config.ini
F binary 689f5cd73af13015671925ad220b52b5a8152d0f39b16a5bb4d61811e2cbf85f DataTable/Luban/Datas/__enums__.xlsx
R present DataTable/CycloneGames.DataTable.CodeGen/
```

CodeGen 工具随仓库 vendor，条目用仓库相对路径，换机器或换检出位置不影响哈希。

改表格后直接重新生成，不需要改任何配置值。

### 什么会改变哈希

| 操作 | 哈希 |
| --- | --- |
| 改 `Datas/*.xlsx`、`luban.conf`、`Defines/`、`config/` | 变 |
| 改 `build_config.ini`（含输出路径、超时） | 变 |
| 改 `DataTable/CycloneGames.DataTable.CodeGen` 里的 CodeGen 源码 | 变 |
| 改 Unity 项目目录名、`Assets/` 下代码或场景 | 不变 |
| 在 `Luban/` 根下增删脚本、改本文档 | 不变 |

### 回执契约

`generate` 在 `code_output` 根下写 `.cyclonegames-datatable-generation-receipt.json`，`check` 只读它，不要手改。

| 字段 | 含义 |
| --- | --- |
| `schema` / `version` | 回执格式标识与版本；版本不符按 `OUTPUT_RECEIPT_INVALID` 处理 |
| `profile` | 生成时使用的 profile |
| `generation` | `sourceHash + schemaSha256 + codeOutputSha256 + dataOutputSha256` 的聚合哈希，用于日志比对 |
| `toolSha256` | CodeGen 工具程序集哈希 |
| `lubanSha256` | 选中 Luban 可执行文件的哈希 |
| `sourceHash` | 输入哈希 |
| `schemaSha256` | 表结构哈希 |
| `codeOutputSha256` / `dataOutputSha256` | 产物聚合哈希 |
| `files[]` | 逐文件的 `root` / `path` / `length` / `sha256` |

四条设计约束：

1. 原子发布。回执先写入候选目录并 `Flush(flushToDisk: true)` 落盘，再随事务 commit 移到 live 目录。中断不会留下半个 JSON。
2. 幂等。不记录时间戳、生成者、绝对路径。同样的输入产生字节相同的回执，`git diff` 只在产物真正变化时出现。
3. Unity 不导入。文件名以点开头，Unity 忽略它，不生成 `.meta`，不进入 `AssetDatabase`。
4. 进版本库。回执与产物一起提交，`clone` 后 `check` 能直接验证产物来源，不需要重新生成。

`check` 实际比对的是 `toolSha256`、`lubanSha256`、`sourceHash`、`schemaSha256` 和 `files[]` 的逐文件哈希。`generation` 与两个聚合哈希用于日志和快速判断，不参与放行条件。

## Profile

| Profile | 代码输出 | 数据输出 |
| --- | --- | --- |
| `client` | `GameJam/Assets/GameJam/LiveContent/Scripts/Generated/DataTable/` | `GameJam/Assets/GameJam/LiveContent/DataTable/Binary/` |
| `server` | `DataTable/Luban/Generated/Server/Code/` | `DataTable/Luban/Generated/Server/Data/` |
| `all` | `DataTable/Luban/Generated/All/Code/` | `DataTable/Luban/Generated/All/Data/` |

`client` 的输出根写入 `.cyclonegames-datatable-generation-receipt.json`，记录工具、源码与 schema 身份。

## 生成方式

### 命令行

`DataTable/Luban/` 提供两个薄封装，参数原样透传：

| 平台 | 入口 |
| --- | --- |
| Windows | `DataTable\Luban\gen_code_bin_to_project_lazyload.bat` |
| macOS / Linux | `DataTable/Luban/gen_code_bin_to_project_lazyload.sh` |

```bash
./DataTable/Luban/gen_code_bin_to_project_lazyload.sh inspect  --profile client --format json
./DataTable/Luban/gen_code_bin_to_project_lazyload.sh generate --profile client
./DataTable/Luban/gen_code_bin_to_project_lazyload.sh check    --profile client
```

launcher 从 `build_config.ini` 的 `codegen_project` 读取工具项目位置，切到 CodeGen 目录再执行 `dotnet run`，确保 `global.json` 的 SDK 策略生效。不要额外传 `--config`，launcher 已经追加。

`inspect` 返回 `canGenerate: true` 才继续。`generate` 是事务式的，失败不会发布半套产物。`check` 只比对 live 产物与回执，不运行 Luban。`recover --run-id <32位十六进制>` 只在 `inspect` 报告 `canRecover: true` 时使用。

### Unity Inspector

1. 选中 `Assets/GameJam/Editor/DataTable/DataTableLubanSettings.asset`。
2. 确认 `Pipeline Readiness` 为 `READY`、`Validation Issues` 为 `CLEAR`。
3. 点击 `Generate client`。
4. 生成结束后点击 `Check Generated Output` 复核。

`buildConfigurationPath` 相对 Unity 项目根解析。

### CI

生成阶段不需要 Unity，只需要 .NET SDK；CodeGen 工具已 vendor 在 `DataTable/CycloneGames.DataTable.CodeGen/`。

```mermaid
flowchart LR
    A[checkout] --> B[inspect]
    B --> C[generate]
    C --> D[check]
    D --> E[Unity Player Build]
    E --> F[DataTablePrebuildGate]
```

前置：

1. 正常 clone 本仓库即可；CodeGen 工具已 vendor 在 `DataTable/CycloneGames.DataTable.CodeGen/`，无需额外步骤。
2. 安装 .NET SDK 8.0+（`actions/setup-dotnet` 的 `8.0.x` 或 `10.0.x` 均可）。
3. 不要并行跑两个写同一工作区的 job，管线有单写者锁。

`Assets/Build/Editor/BuildPipeline/Integrations/DataTable/DataTablePrebuildGate.cs` 在 Player 构建前执行 `inspect`，把 `sourceHash` 与产物回执比对，不一致直接让构建失败，避免用过期表格出包。生成必须放在 Unity 进程启动之前，在构建回调里重写 `.cs` 会触发域重载并中断构建。

## 上游同步

CodeGen 工具 vendor 在 `CycloneGames.DataTable.CodeGen/`。上游 `CycloneGames.DataTable` 管线变更后，手动同步副本并重新验证：

```bash
DataTable/CycloneGames.DataTable.CodeGen/sync_from_upstream.sh                  # 按 GameJam/Packages/manifest.json pin 的 commit 拉取
DataTable/CycloneGames.DataTable.CodeGen/sync_from_upstream.sh --commit <sha>   # 拉取指定的 UnityStarter commit
DataTable/CycloneGames.DataTable.CodeGen/sync_from_upstream.sh --local <dir>    # 从本地 UnityStarter 检出拷贝
```

脚本拷贝源码后自动跑自测，并打印后续命令。确认 diff 后执行 `generate` + `check` 再提交。注意：vendored 副本过期不会被自动检测，`manifest.json` 里的 package pin 变更时记得跑同步脚本。

## 提交约定

需要提交或归档：

- `GameJam/Assets/GameJam/LiveContent/Scripts/Generated/DataTable/`（含回执）
- `GameJam/Assets/GameJam/LiveContent/DataTable/Binary/`

`Luban/.cyclonegames-datatable-writer.lock/` 与 `Luban/.cyclonegames-datatable-transactions/` 已被 gitignore。

Linux runner 首次接入前做一次索引大小写归一，否则 `generate` 会在同一位置产生大小写不同的目录，触发 `duplicate or case-colliding paths`：

```bash
git -c core.ignorecase=false add -A -- "GameJam/Assets/GameJam/LiveContent/Scripts/Generated/DataTable"
```

提交后再跑 CI，或者把生成 job 放在 Windows runner 上。

## Target 与分组

`luban.conf` 提供三个 target：`client`（`group=c`）、`server`（`group=s`）、`all`（`c+s`）。只有 `c` 是默认组：

- 表、bean、enum 不填 `group` 时，默认进入 `client` 和 `all`，不会进入 `server`。
- 只给客户端使用的数据填 `group=c`。
- 只给服务端使用的数据填 `group=s`。
- 两端都需要但希望显式标注时填 `group=c,s`。

## 生成代码命名空间

根命名空间由 `luban.conf` 中每个 target 的 `topModule` 控制，当前统一为 `GameJam.GameConfig`，管理类为 `Tables`：

```csharp
namespace GameJam.GameConfig
{
    public partial class Tables
    {
    }
}
```

表、bean、enum 的 `full_name` 前缀会成为 `topModule` 下的子命名空间。例如表名写成 `Battle.TbSkill`，生成到 `GameJam.GameConfig.Battle`。

不要频繁修改 `topModule` 或 `manager`，否则所有引用生成类型的业务代码都要同步调整。

## 多人协作约定

- 表结构变更先改 schema，再运行 `all` 验证两端导出都能通过。
- 新增端侧私有字段必须填 `group=c` 或 `group=s`，避免敏感字段误入客户端。
- 生成产物只由管线产生，不手写修改生成目录里的 C# 或 `.bytes`。
- 输出目录只放生成产物，不要混放手写代码或资源。
- Excel 合并冲突由表负责人处理；并行新增表时尽量拆表，减少同一 workbook 的冲突。

## 最小验证步骤

1. Inspector 显示 `READY` 且 `Validation Issues` 为 `CLEAR`。
2. `Generate client` 成功，控制台出现 `Generation committed`。
3. `Check Generated Output` 返回成功，表示 live 产物与回执完全一致。
4. 回到 Unity，确认生成代码无编译错误，`Tables` 能正常构建。
5. 数据文件出现在 `LiveContent/DataTable/Binary/`，加载入口能读到对应 `.bytes`。

## 排障

| 现象 | 处理 |
| --- | --- |
| `OUTPUT_IDENTITY_STALE` | 产物由旧输入生成，跑一次 `generate` |
| `OUTPUT_RECEIPT_INVALID` | 回执损坏或版本不符，确认产物目录完整后重新 `generate` |
| `OUTPUT_UNRECEIPTED_CONTENT` | 产物目录非空但缺回执，管线不会接管，需人工核对后清理 |
| `LUBAN_HASH_MISMATCH` | 可执行文件与配置的 SHA-256 不符，确认工具版本后更新配置 |
| `SOURCE_HASH_UNAVAILABLE` | 输入读取失败，检查文件权限或路径 |
