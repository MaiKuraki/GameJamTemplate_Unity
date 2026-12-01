# DataTable pipeline

This directory turns Luban schemas and workbooks into Unity-loadable code and binaries. Runtime types come from the `CycloneGames.DataTable` package; the Luban tool lives in `Tools/Luban/`.

Generation runs as a transaction: the pipeline verifies toolchain and inputs, builds into a candidate directory, and publishes only after every check passes. A failed run leaves no partial output.

## Layout

| Path | Purpose |
| --- | --- |
| `Luban/build_config.ini` | Tool identity, CodeGen project location, per-profile outputs |
| `Luban/luban.conf` | Luban schema files, data directory, targets |
| `Luban/Datas/` | Workbooks: `__tables__.xlsx`, `__beans__.xlsx`, `__enums__.xlsx` plus business tables |
| `Luban/Defines/` | Reserved definitions; new fragments must be added to `schemaFiles` |
| `Luban/Generated/` | Output root for the `server` and `all` profiles |
| `Luban/.cyclonegames-datatable-writer.lock/`, `Luban/.cyclonegames-datatable-transactions/` | Runtime directories, gitignored |
| `CycloneGames.DataTable.CodeGen/` | Vendored CodeGen tool (`CycloneGames.DataTable.CodeGen.csproj`) that drives the pipeline |

## Toolchain

| Item | Value |
| --- | --- |
| Luban | `Tools/Luban/Luban.exe` / `Luban.dll`, version `5.1.0` |
| Luban identity | `executable_sha256` / `windows_executable_sha256` in `build_config.ini` |
| .NET SDK | 8.0+; `global.json` pins `8.0.100` with `rollForward: latestMajor` |
| .NET runtime | Targets `net8.0` with `RollForward=Major` |
| CodeGen project | `DataTable/CycloneGames.DataTable.CodeGen/CycloneGames.DataTable.CodeGen.csproj` (vendored in-repo), resolved by the launcher |

The Luban executable hash still requires human confirmation. Replacing the tool means updating `executable_version` and both SHA-256 values. This constraint covers the tool, not workbook content.

## Source digest and generation receipt

The pipeline stores no approved digest value. Every run computes `sourceHash` from the current working tree, writes it into the generation receipt, and `check` compares that receipt against the live inputs.

```mermaid
flowchart LR
    A["build_config.ini · luban.conf"] --> D[ComputeSourceHash]
    B["Datas/ · Defines/ · config/"] --> D
    C[CodeGen sources] --> D
    D --> E[sourceHash]
    E --> F["generate writes receipt"]
    F --> G["check compares receipt with current digest"]
```

The input set is fixed at six entries: `build_config.ini`, `luban.conf`, `Datas/`, `Defines/`, `config/`, and the CodeGen source directory. Text files are normalized from CRLF to LF, reject a UTF-8 BOM, and must be strict UTF-8. Binary files are hashed as raw bytes. Entries are sorted with `StringComparer.Ordinal`, joined by newlines, and hashed with SHA-256.

```text
F text   565f5d5ced476ed1a77c40778dba3e77ab4f33c43868f7a214a49bef164e22dc DataTable/Luban/build_config.ini
F binary 689f5cd73af13015671925ad220b52b5a8152d0f39b16a5bb4d61811e2cbf85f DataTable/Luban/Datas/__enums__.xlsx
R present DataTable/CycloneGames.DataTable.CodeGen/
```

The CodeGen tool is vendored in this repository, so digest entries use repository-relative paths and machine or checkout location do not affect the digest.

Editing workbooks requires no configuration change; regenerate and commit.

### What changes the digest

| Operation | Digest |
| --- | --- |
| Edit `Datas/*.xlsx`, `luban.conf`, `Defines/`, `config/` | Changes |
| Edit `build_config.ini`, including output paths or timeout | Changes |
| Edit CodeGen sources under `DataTable/CycloneGames.DataTable.CodeGen` | Changes |
| Rename the Unity project directory, edit code or scenes under `Assets/` | Unchanged |
| Add or remove scripts under `Luban/`, edit this document | Unchanged |

### Receipt contract

`generate` writes `.cyclonegames-datatable-generation-receipt.json` under the `code_output` root. `check` only reads it; never edit it by hand.

| Field | Meaning |
| --- | --- |
| `schema` / `version` | Receipt format identifier and version; a mismatch surfaces as `OUTPUT_RECEIPT_INVALID` |
| `profile` | Profile used for the generation |
| `generation` | Aggregate hash of `sourceHash + schemaSha256 + codeOutputSha256 + dataOutputSha256`, used for log comparison |
| `toolSha256` | CodeGen tool assembly hash |
| `lubanSha256` | Selected Luban executable hash |
| `sourceHash` | Input hash |
| `schemaSha256` | Schema hash |
| `codeOutputSha256` / `dataOutputSha256` | Aggregate output hashes |
| `files[]` | Per-file `root` / `path` / `length` / `sha256` |

Four constraints shape it:

1. Atomic publication. The receipt is written into the candidate directory with `Flush(flushToDisk: true)`, then moved to the live root by the transaction commit. An interrupted run leaves no half-written JSON.
2. Idempotent. No timestamp, author, or absolute path is recorded. Identical inputs produce byte-identical receipts, so `git diff` only appears when outputs actually change.
3. Not imported by Unity. The leading dot makes Unity ignore the file; it gets no `.meta` and never enters `AssetDatabase`.
4. Committed with the outputs. A fresh clone can run `check` immediately without regenerating.

`check` compares `toolSha256`, `lubanSha256`, `sourceHash`, `schemaSha256`, and the per-file hashes in `files[]`. `generation` and the two aggregate hashes exist for logs and quick triage; they are not part of the pass condition.

## Profiles

| Profile | Code output | Data output |
| --- | --- | --- |
| `client` | `GameJam/Assets/GameJam/LiveContent/Scripts/Generated/DataTable/` | `GameJam/Assets/GameJam/LiveContent/DataTable/Binary/` |
| `server` | `DataTable/Luban/Generated/Server/Code/` | `DataTable/Luban/Generated/Server/Data/` |
| `all` | `DataTable/Luban/Generated/All/Code/` | `DataTable/Luban/Generated/All/Data/` |

The `client` output root receives `.cyclonegames-datatable-generation-receipt.json`, which records the tool, source, and schema identity.

## Running generation

### Command line

| Platform | Entry point |
| --- | --- |
| Windows | `DataTable\Luban\gen_code_bin_to_project_lazyload.bat` |
| macOS / Linux | `DataTable/Luban/gen_code_bin_to_project_lazyload.sh` |

```bash
./DataTable/Luban/gen_code_bin_to_project_lazyload.sh inspect  --profile client --format json
./DataTable/Luban/gen_code_bin_to_project_lazyload.sh generate --profile client
./DataTable/Luban/gen_code_bin_to_project_lazyload.sh check    --profile client
```

The launcher reads `codegen_project` from `build_config.ini`, changes into the CodeGen directory, and runs `dotnet run` so `global.json` takes effect. Do not pass `--config`; the launcher appends it.

Proceed only when `inspect` reports `canGenerate: true`. `generate` is transactional and publishes nothing on failure. `check` compares live output against the receipt without invoking Luban. `recover --run-id <32 hex chars>` applies only when `inspect` reports `canRecover: true`.

### Unity Inspector

1. Select `Assets/GameJam/Editor/DataTable/DataTableLubanSettings.asset`.
2. Confirm `Pipeline Readiness` is `READY` and `Validation Issues` is `CLEAR`.
3. Click `Generate client`.
4. Click `Check Generated Output`.

`buildConfigurationPath` resolves relative to the Unity project root.

### CI

Generation needs no Unity, only the .NET SDK; the CodeGen tool is vendored under `DataTable/CycloneGames.DataTable.CodeGen/`.

```mermaid
flowchart LR
    A[checkout] --> B[inspect]
    B --> C[generate]
    C --> D[check]
    D --> E[Unity Player Build]
    E --> F[DataTablePrebuildGate]
```

Prerequisites:

1. Clone this repository; the CodeGen tool is vendored under `DataTable/CycloneGames.DataTable.CodeGen/`, no extra setup required.
2. Install .NET SDK 8.0+ (`8.0.x` or `10.0.x` from `actions/setup-dotnet`).
3. Never run two jobs that write the same workspace; the pipeline holds a single-writer lock.

`Assets/Build/Editor/BuildPipeline/Integrations/DataTable/DataTablePrebuildGate.cs` runs `inspect` before a Player build and compares `sourceHash` with the receipt. A mismatch fails the build instead of shipping stale data. Generation must happen before the Unity process starts; rewriting `.cs` inside a build callback triggers a domain reload and aborts the build.

## Upstream sync

The CodeGen tool is vendored under `CycloneGames.DataTable.CodeGen/`. When the upstream `CycloneGames.DataTable` pipeline changes, sync the copy and re-verify:

```bash
DataTable/CycloneGames.DataTable.CodeGen/sync_from_upstream.sh                  # fetch the commit pinned in GameJam/Packages/manifest.json
DataTable/CycloneGames.DataTable.CodeGen/sync_from_upstream.sh --commit <sha>   # fetch an explicit UnityStarter commit
DataTable/CycloneGames.DataTable.CodeGen/sync_from_upstream.sh --local <dir>    # copy from a local UnityStarter checkout
```

The script copies the sources, runs the tool self-tests, and prints the follow-up commands. Review the diff, run `generate` + `check`, and commit. A stale vendored copy is not detected automatically; run the sync whenever the package pin in `manifest.json` moves.

## What to commit

- `GameJam/Assets/GameJam/LiveContent/Scripts/Generated/DataTable/` including the receipt
- `GameJam/Assets/GameJam/LiveContent/DataTable/Binary/`

`Luban/.cyclonegames-datatable-writer.lock/` and `Luban/.cyclonegames-datatable-transactions/` are gitignored.

Normalize case in the index before the first Linux runner, otherwise `generate` creates a case-colliding directory and fails with `duplicate or case-colliding paths`:

```bash
git -c core.ignorecase=false add -A -- "GameJam/Assets/GameJam/LiveContent/Scripts/Generated/DataTable"
```

## Targets and groups

`luban.conf` defines three targets: `client` (`group=c`), `server` (`group=s`), `all` (`c+s`). Only `c` is the default group:

- Tables, beans, and enums without a `group` field go to `client` and `all`, never `server`.
- Client-only data uses `group=c`.
- Server-only data uses `group=s`.
- Data shared by both sides uses `group=c,s`.

## Generated namespaces

Each target's `topModule` in `luban.conf` sets the root namespace. The current value is `GameJam.GameConfig` with `Tables` as the manager class:

```csharp
namespace GameJam.GameConfig
{
    public partial class Tables
    {
    }
}
```

A `full_name` prefix becomes a sub-namespace under `topModule`. A table named `Battle.TbSkill` generates into `GameJam.GameConfig.Battle`.

Avoid changing `topModule` or `manager`; every consumer of the generated types has to follow.

## Team conventions

- Change the schema first, then run `all` to verify both sides export.
- Mark side-specific fields with `group=c` or `group=s` so sensitive columns stay off the client.
- Never hand-edit generated C# or `.bytes`.
- Keep output directories free of handwritten code or assets.
- The table owner resolves Excel merge conflicts; prefer splitting tables to reduce contention on one workbook.

## Minimal verification

1. Inspector reports `READY` and `Validation Issues` reports `CLEAR`.
2. `Generate client` succeeds and the console shows `Generation committed`.
3. `Check Generated Output` succeeds, confirming live output matches the receipt.
4. Unity compiles the generated code and `Tables` builds.
5. `.bytes` files appear under `LiveContent/DataTable/Binary/` and the loader reads them.

## Troubleshooting

| Symptom | Action |
| --- | --- |
| `OUTPUT_IDENTITY_STALE` | Output was generated from older inputs; run `generate` |
| `OUTPUT_RECEIPT_INVALID` | Receipt is corrupt or from another version; inspect the output directory, then regenerate |
| `OUTPUT_UNRECEIPTED_CONTENT` | Output exists without a receipt; the pipeline refuses to adopt it, review and clean manually |
| `LUBAN_HASH_MISMATCH` | Executable hash differs from configuration; confirm the tool version and update the config |
| `SOURCE_HASH_UNAVAILABLE` | Input could not be read; check file permissions and paths |
