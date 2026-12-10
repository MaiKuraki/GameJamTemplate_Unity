using System;
using CycloneGames.AssetManagement.Runtime;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;

namespace GameJam.UI
{
    public class AppVersionInfo : MonoBehaviour
    {
        [SerializeField] TMP_Text Text_VersionInfoValue;
        [SerializeField] RectTransform RT_BG;

        private const string EDITOR_VERSION_TEXT = "EDITOR_MODE";
        private const string INVALID = "INVALID";

        public Func<IAssetModule, UniTask> UpdateVersionDisplayEvent;

        private void Awake()
        {
#if UNITY_EDITOR
            if (Text_VersionInfoValue != null) Text_VersionInfoValue.text = EDITOR_VERSION_TEXT;
#else
            UpdateVersionDisplayEvent += UpdateVersionDisplay;
#endif   
        }

        private void OnDestroy()
        {
            UpdateVersionDisplayEvent -= UpdateVersionDisplay;
        }

        private async UniTask UpdateVersionDisplay(IAssetModule assetModule)
        {
            string appVersion = Application.version;
            string resVersion = "Unknown";

            if (assetModule != null)
            {
                var pkg = assetModule.GetPackage(GameJam.AOT.AssetPackageName.DefaultPackage);
                if (pkg is IAddressablesCatalogMaintenance catalogMaintenance)
                {
                    // Newer Addressables adapters moved version metadata reads into IAddressablesCatalogMaintenance.
                    resVersion = await catalogMaintenance.ReadReleaseMetadataVersionAsync(destroyCancellationToken);
                }
            }

            SetVersion(appVersion, resVersion);
            await UniTask.DelayFrame(1);
            AdaptBGSize();
        }

        public void SetVersion(string appVersion, string resVersion)
        {
            if (Text_VersionInfoValue != null)
            {
                Text_VersionInfoValue.text = $"App:{appVersion} Res:{resVersion}";
            }
        }

        private void AdaptBGSize()
        {
            if (RT_BG != null)
            {
                RT_BG.sizeDelta = new Vector2(Text_VersionInfoValue.preferredWidth + 20, RT_BG.sizeDelta.y);
            }
        }
    }
}