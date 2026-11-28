# Platform(平台服务模块)

## 用途

本目录承载原 `CycloneGames.Services` 本地包的功能。新 CycloneGames 包体系已移除该包(`com.cyclone-games.service`),其设备设置、图形设置与主相机服务由宿主项目自持,故移植于此。

移植时的适配:

- 命名空间:`CycloneGames.Service.Runtime` → `GameJam.Services.Platform`
- 日志:`CLogger`(旧 `CycloneGames.Logger`)→ `GameJamLog.Channel`(新 `CycloneGames.Logging` producer 契约)
- 文件 IO:旧 `CycloneGames.IO.Runtime.FileUtility.ReadAllBytes/WriteAllBytes` → `System.IO.File.ReadAllBytes/WriteAllBytes`
- 未移植:Upscaler 相关(`UpscalerSettingService` 等,项目未使用且依赖可选的 TND Upscaling 包)

## 核心类型

| 类型 | 文件 | 职责 |
| --- | --- | --- |
| `ISettingsService<T>` / `ISettingsVersionMigrator<T>` / `IDefaultProvider<T>` / `SettingsIntegrity` | `Settings/ISettingsService.cs` | 设置服务契约 |
| `DeviceSettingsService<T>` | `Settings/DeviceSettingsService.cs` | YAML 持久化 + 版本迁移 + xxHash64 校验和 |
| `SettingsYamlResolver` | `Settings/SettingsYamlResolver.cs` | VYaml 格式化解析器组合 |
| `GraphicsSettingsData` / `GraphicsSettingsDefaultProvider` | `Rendering/` | 图形设置数据(按设备分级默认值) |
| `GraphicsSettingService` / `IGraphicsSettingService` | `Rendering/GraphicsSettingService.cs` | 画质/帧率/分辨率/MSAA/HDR 运行时应用 |
| `MainCamera` / `MainCameraService` / `IMainCameraService` | `MainCamera/` | 主相机单例与 URP 相机栈管理 |

注意:`LiveContent/Scripts/Services/Settings/DeviceSettings.cs` 中项目自定义的 `GraphicsSettingsData`(命名空间 `GameJam.Service`)与本模块的 `GraphicsSettingsData`(`GameJam.Services.Platform`)是两个不同类型,分别服务设备设置持久化与图形服务接口,勿混用。

## 接入步骤

1. `GameJam.HotUpdate.asmdef` 需引用:`VYaml.Core`、`CycloneGames.Hash.Core`(校验和)、`UniTask`、`Unity.RenderPipelines.Universal.Runtime`。
2. 在 `GameInstance.Initialize()` 中按顺序初始化:
   - `LoggingBootstrap.Initialize()`(日志后端,先于一切日志调用)
   - `deviceSettingsService.Initialize("DeviceSettings.yaml", new DeviceSettings.DefaultProvider(), "Settings", new DeviceSettingsMigrator())`
   - `graphicsSettingService` 的画质应用
3. 通过 `Singleton<XxxService>.Instance` 获取各服务(与项目其他服务一致的模式)。

## 常见错误

- 忘记先 `LoggingBootstrap.Initialize()`:日志静默落入 `NullLogWriter`(不抛错,但看不到输出)。
- 直接改 `Settings` 返回的结构体:不会触发 `OnSettingsChanged`,也不会落盘;用 `UpdateSettings((ref T s) => ...)`。
- 设置文件被外部修改时 `LastLoadIntegrity == Modified`,服务仍会加载,但校验和按新内容重写于下次保存。

## 验证步骤

1. Unity Editor 打开后无编译错误(`GameJam.HotUpdate` 程序集)。
2. 启动到 Title 场景,Console 出现 `[DeviceSettings] Initialized for 'DeviceSettings'`。
3. `%USERPROFILE%/AppData/LocalLow/<公司>/<产品>/Settings/DeviceSettings.yaml` 生成,且附带 `.checksum` 文件。
4. 改动图形设置页的画质等级后退出重启,设置被保留。
