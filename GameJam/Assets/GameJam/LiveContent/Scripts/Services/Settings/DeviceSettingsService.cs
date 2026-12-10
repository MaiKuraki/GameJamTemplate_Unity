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
    /// Composition root for device settings. This project owns the schema and validation rules; record framing,
    /// YAML, atomic replace and hashing belong to the CycloneGames.Settings and CycloneGames.Persistence packages.
    /// Records carry no format version - identity is the codec token, so a record written by another codec is
    /// rejected wholesale and rebuilt from defaults instead of migrated. Load/Save stay synchronous because every
    /// caller runs on the main thread.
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
                // Capture the revision before I/O: a commit landing during the read makes TryApplyLoaded reject this
                // snapshot instead of overwriting newer in-memory values with what is on disk.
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
                    // Records from an older or foreign codec are rejected wholesale: expected on upgrade, not a fault. Every
                    // other code (read failure, checksum mismatch) still reports at Error level.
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
        /// Zero-allocation mutation validated by the schema state machine.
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
