using System;
using System.Collections.Generic;
using CycloneGames.Logging;
using Cysharp.Threading.Tasks;
using UnityEngine.Localization.Settings;

namespace GameJam.Service
{
    /// <summary>
    /// Application-facing localization contract. Kept intentionally narrow: index-based language
    /// cycling matches the persisted DeviceSettings.LanguageIndex and the title-screen switcher.
    /// </summary>
    public interface ILocalizationService
    {
        event Action OnLanguageChanged;

        UniTask InitializeAsync();

        bool IsInitialized { get; }

        int CurrentLanguageIndex { get; }

        int CycleToNextLanguage();

        int CycleToPreviousLanguage();

        string GetCurrentLanguageDisplayName();

        void SetLanguageIndex(int index);

        UniTask<string> GetLocalizedStringAsync(string tableName, string key);
    }

    /// <summary>
    /// Talks to com.unity.localization directly - the project's StringTableCollections, the 26
    /// LocalizeStringEvent components on UI prefabs and the Yarn line provider all rely on that
    /// backend, so no extra provider abstraction sits between the game and the package.
    /// </summary>
    public sealed class LocalizationService : ILocalizationService
    {
        private static readonly LogChannel Log = LogChannel.Create("GameJam");
        private const string DEBUG_FLAG = "[LocalizationService]";
        private const string INVALID_DISPLAY_NAME = "Invalid Locale";

        private static readonly Dictionary<string, string> DisplayNames = new Dictionary<string, string>
        {
            { "en", "English" },
            { "zh-CN", "简体中文" },
            { "ja", "日本語" },
            { "ko", "한국어" }
        };

        private bool _isSwitching;
        private int _pendingIndex;

        public event Action OnLanguageChanged;

        public bool IsInitialized { get; private set; }

        public int CurrentLanguageIndex => IsInitialized ? GetCurrentLocaleIndex() : 0;

        private static int LocaleCount => LocalizationSettings.AvailableLocales.Locales.Count;

        public async UniTask InitializeAsync()
        {
            if (IsInitialized)
            {
                return;
            }

            await LocalizationSettings.InitializationOperation;
            _pendingIndex = GetCurrentLocaleIndex();
            IsInitialized = true;
        }

        public int CycleToNextLanguage()
        {
            if (!IsInitialized || LocaleCount == 0)
            {
                return _pendingIndex;
            }

            SyncPendingIndex();
            int nextIndex = (_pendingIndex + 1) % LocaleCount;
            SetLanguageIndex(nextIndex);
            return nextIndex;
        }

        public int CycleToPreviousLanguage()
        {
            if (!IsInitialized || LocaleCount == 0)
            {
                return _pendingIndex;
            }

            SyncPendingIndex();
            int previousIndex = (_pendingIndex - 1 + LocaleCount) % LocaleCount;
            SetLanguageIndex(previousIndex);
            return previousIndex;
        }

        public string GetCurrentLanguageDisplayName()
        {
            return IsInitialized ? GetLocaleDisplayName(GetCurrentLocaleIndex()) : "Initializing...";
        }

        public void SetLanguageIndex(int index)
        {
            if (!IsInitialized || _isSwitching || index == _pendingIndex)
            {
                return;
            }

            _pendingIndex = index;
            SwitchLanguageAsync(index).Forget();
        }

        public async UniTask<string> GetLocalizedStringAsync(string tableName, string key)
        {
            if (!IsInitialized)
            {
                Log.Warning($"{DEBUG_FLAG} Not initialized, returning key '{key}' as fallback.");
                return key;
            }

            try
            {
                var handle = LocalizationSettings.StringDatabase.GetLocalizedStringAsync(tableName, key);
                await handle;

                if (handle.Status == UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationStatus.Succeeded)
                {
                    return handle.Result;
                }

                Log.Warning($"{DEBUG_FLAG} Missing localized string '{key}' in table '{tableName}'.");
                return key;
            }
            catch (Exception exception)
            {
                Log.Error($"{DEBUG_FLAG} Failed to resolve '{key}': {exception.Message}");
                return key;
            }
        }

        private void SyncPendingIndex()
        {
            if (!_isSwitching)
            {
                _pendingIndex = GetCurrentLocaleIndex();
            }
        }

        private async UniTask SwitchLanguageAsync(int index)
        {
            if (index < 0 || index >= LocaleCount || index == GetCurrentLocaleIndex())
            {
                return;
            }

            _isSwitching = true;
            try
            {
                UnityEngine.Localization.Locale target = LocalizationSettings.AvailableLocales.Locales[index];
                var completion = new UniTaskCompletionSource();
                Action<UnityEngine.Localization.Locale> handler = null;
                handler = changed =>
                {
                    if (changed == target)
                    {
                        LocalizationSettings.SelectedLocaleChanged -= handler;
                        completion.TrySetResult();
                    }
                };

                LocalizationSettings.SelectedLocaleChanged += handler;
                try
                {
                    LocalizationSettings.SelectedLocale = target;
                    await completion.Task;
                }
                catch
                {
                    LocalizationSettings.SelectedLocaleChanged -= handler;
                    throw;
                }

                OnLanguageChanged?.Invoke();
            }
            catch (Exception exception)
            {
                Log.Error($"{DEBUG_FLAG} Failed to switch language to index {index}: {exception}");
            }
            finally
            {
                _isSwitching = false;
            }
        }

        private static int GetCurrentLocaleIndex()
        {
            return LocalizationSettings.AvailableLocales.Locales.IndexOf(LocalizationSettings.SelectedLocale);
        }

        private static string GetLocaleDisplayName(int index)
        {
            if (index < 0 || index >= LocaleCount)
            {
                return INVALID_DISPLAY_NAME;
            }

            string code = LocalizationSettings.AvailableLocales.Locales[index].Identifier.Code;
            return DisplayNames.TryGetValue(code, out string displayName) ? displayName : code;
        }
    }
}
