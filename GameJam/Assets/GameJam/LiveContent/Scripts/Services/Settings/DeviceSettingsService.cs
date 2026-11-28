using System;
using System.Threading;
using CycloneGames.Logging;
using CycloneGames.Persistence;
using CycloneGames.Persistence.Unity;
using CycloneGames.Persistence.VYaml;
using CycloneGames.Settings;
using GameJam.Bootstrap;
using UnityEngine;
using VYaml.Serialization;

namespace GameJam.Service
{
    /// <summary>
    /// 设备设置的组合根。项目只拥有设置的数据形状与校验策略，存储细节全部交给 UnityStarter 包：
    ///
    ///   CycloneGames.Settings           权威状态、Schema 校验、变更通知
    ///   CycloneGames.Persistence       单条记录封装、负载上限、异常分类
    ///   CycloneGames.Persistence.VYaml  VYaml 生成 Formatter 之上的 YAML 编解码
    ///   CycloneGames.Persistence.Unity  persistentDataPath 绑定的存储
    ///   CycloneGames.IO                 原子文件替换（由存储适配器内部使用）
    ///   CycloneGames.Hash               xxHash64 记录完整性（由记录读写器使用）
    ///   CycloneGames.Logging            调用方准确的诊断
    ///
    /// 记录不再携带内容版本号：格式身份由编解码器的 token（vyaml-utf8-lf）承担，token 不匹配的记录
    /// 会在反序列化前被整条拒绝。旧格式记录（# cgp-record: 1 开头）会以 RecordFormatMismatch 失败，
    /// 由 <see cref="LoadSettings"/> 的失败分支重建默认值并覆盖写回，不做数据迁移。
    ///
    /// 这里的 Load/Save 保持同步：调用点都在主线程（启动流程或 UI 事件），存储层本身是异步的，
    /// 并且按实例串行化操作。
    /// </summary>
    public sealed class DeviceSettingsService : IDisposable
    {
        private const string DEBUG_FLAG = "[DeviceSettings]";
        private const string DEFAULT_FILE_NAME = "DeviceSettings.yaml";
        private const string DEFAULT_SUB_DIRECTORY = "Settings";

        private DeviceSettingsSchema _schema;
        private SettingsState<DeviceSettings> _state;
        private PersistenceStore<DeviceSettings> _store;
        private CancellationTokenSource _lifetime;

        public bool IsInitialized => _store != null;

        public DeviceSettings Settings => _state != null ? _state.Snapshot() : default;

        public event Action<DeviceSettings> OnSettingsChanged;

        public void Initialize(
            string fileName = DEFAULT_FILE_NAME,
            string subDirectory = DEFAULT_SUB_DIRECTORY)
        {
            if (IsInitialized)
            {
                GameJamLog.Channel.Warning($"{DEBUG_FLAG} Already initialized.");
                return;
            }

            if (string.IsNullOrEmpty(fileName))
            {
                throw new ArgumentException("A settings file name is required.", nameof(fileName));
            }

            _lifetime = new CancellationTokenSource();
            _schema = new DeviceSettingsSchema();

            var codec = new VYamlPersistenceCodec<DeviceSettings>(GeneratedResolver.Instance);
            var profile = new PersistenceProfile<DeviceSettings>(codec);
            string location = string.IsNullOrEmpty(subDirectory)
                ? fileName
                : $"{subDirectory}/{fileName}";
            _store = new PersistenceStore<DeviceSettings>(
                UnityPersistentStorage.Create(location),
                profile);

            _state = new SettingsState<DeviceSettings>(_schema);
            _state.Changed += HandleStateChanged;

            GameJamLog.Channel.Info(
                $"{DEBUG_FLAG} Ready at '{location}' (format '{profile.CodecId.Value}').");
        }

        public void LoadSettings()
        {
            if (!IsInitialized)
            {
                GameJamLog.Channel.Error($"{DEBUG_FLAG} Not initialized, cannot load.");
                return;
            }

            try
            {
                // 修订号必须在 I/O 之前捕获：读取期间若有提交成功，TryApplyLoaded 会以 RevisionConflict
                // 拒绝这份陈旧数据，而不是用磁盘上的旧值覆盖内存里的新值。
                long expectedRevision = _state.Revision;
                PersistenceLoadResult<DeviceSettings> result = _store
                    .LoadAsync(_lifetime.Token)
                    .GetAwaiter()
                    .GetResult();

                if (result.IsSuccess)
                {
                    SettingsUpdateResult applied = _state.TryApplyLoaded(result.Value, expectedRevision);
                    if (!applied.Succeeded)
                    {
                        GameJamLog.Channel.Warning(
                            $"{DEBUG_FLAG} Loaded value rejected by schema ({applied.Error}): {applied.Message}");
                    }

                    return;
                }

                if (result.IsMissing)
                {
                    GameJamLog.Channel.Info($"{DEBUG_FLAG} No settings record yet, writing defaults.");
                }
                else
                {
                    // 旧版本或其它 codec 写下的记录会被整条拒绝，这是升级路径上的预期情况，
                    // 不属于故障级别；其余错误码（读取失败、校验和不符等）仍然按 Error 报。
                    if (result.ErrorCode == PersistenceErrorCode.RecordFormatMismatch)
                    {
                        GameJamLog.Channel.Warning(
                            $"{DEBUG_FLAG} Record format is not compatible with this build " +
                            "(written by an older version or another codec); rebuilding from defaults.");
                    }
                    else
                    {
                        GameJamLog.Channel.Error(
                            $"{DEBUG_FLAG} Load failed ({result.ErrorCode}); rebuilding from defaults.");
                    }

                    _state.ResetToDefaults();
                }

                SaveSettings();
            }
            catch (Exception exception)
            {
                GameJamLog.Channel.Error($"{DEBUG_FLAG} Load threw: {exception.Message}");
            }
        }

        public void SaveSettings()
        {
            if (!IsInitialized)
            {
                GameJamLog.Channel.Error($"{DEBUG_FLAG} Not initialized, cannot save.");
                return;
            }

            try
            {
                DeviceSettings snapshot = _state.Snapshot();
                PersistenceOperationResult result = _store
                    .SaveAsync(in snapshot, _lifetime.Token)
                    .GetAwaiter()
                    .GetResult();

                if (!result.IsSuccess)
                {
                    GameJamLog.Channel.Error(
                        $"{DEBUG_FLAG} Save failed ({result.ErrorCode}): {result.Exception?.Message}");
                }
            }
            catch (Exception exception)
            {
                GameJamLog.Channel.Error($"{DEBUG_FLAG} Save threw: {exception.Message}");
            }
        }

        /// <summary>
        /// 通过 Schema 校验的状态机做零 GC 修改。
        /// </summary>
        public void UpdateSettings(SettingsRefAction<DeviceSettings> update)
        {
            if (!IsInitialized)
            {
                GameJamLog.Channel.Error($"{DEBUG_FLAG} Not initialized, cannot update.");
                return;
            }

            if (update == null)
            {
                return;
            }

            SettingsUpdateResult result = _state.Update(update);
            if (!result.Succeeded)
            {
                GameJamLog.Channel.Warning(
                    $"{DEBUG_FLAG} Update rejected ({result.Error}): {result.Message}");
            }
        }

        public void ResetToDefaults()
        {
            if (!IsInitialized)
            {
                return;
            }

            _state.ResetToDefaults();
        }

        public void Dispose()
        {
            if (_state != null)
            {
                _state.Changed -= HandleStateChanged;
            }

            _lifetime?.Cancel();
            _lifetime?.Dispose();
            _lifetime = null;
            _store = null;
            _state = null;
        }

        private void HandleStateChanged(in DeviceSettings snapshot, SettingsChangeReason reason)
        {
            OnSettingsChanged?.Invoke(snapshot);
        }
    }
}
