using CycloneGames.AssetManagement.Runtime;
using CycloneGames.DataTable.Unity.Integrations.AssetManagement;
using CycloneGames.UIFramework.Runtime;

namespace GameJam.AssetManagement
{
    public static class GameJamAssetRuntimeLabels
    {
        public static class Buckets
        {
            public static class Foundation
            {
                public const string Resolver = "Foundation.Resolver";
            }

            public static class UI
            {
                public const string Config = "UI.Config";
                public const string Prefab = "UI.Prefab";
            }

            public static class Config
            {
                public const string Global = "Config.Global";
                public const string TestData = "Config.Scope.TestData";
            }

            public static class Dialogue
            {
                public const string YarnProject = "Dialogue.YarnProject";
            }

            public static class Scene
            {
                public const string Splash = "Scene.Splash";
                public const string Title = "Scene.Title";
                public const string Gameplay = "Scene.Gameplay";
                public const string GameplayLighting = "Scene.Gameplay.Lighting";
                public const string GameplayProto = "Scene.Gameplay.Proto";
                public const string Transition = "Scene.Transition";
            }
        }

        public static class Tags
        {
            public const string FoundationPrefab = "Foundation.Prefab";
            public const string UIConfig = "UI.Config";
            public const string UIPrefab = "UI.Prefab";
            public const string GameConfigGlobal = "GameConfig.Global";
            public const string GameConfigScope = "GameConfig.Scope";
            public const string DialogueYarnProject = "Dialogue.YarnProject";
        }

        public static class Owners
        {
            public const string AssetResolver = "AssetResolver";
            public const string UIService = "UIService";
            public const string GameConfigService = "GameConfigService";
            public const string UIWindowDialogue = "UIWindowDialogue";
        }

        public static AssetBucketScope CreateAssetResolverScope(IAssetPackage package)
        {
            return package.CreateBucketScope(
                Buckets.Foundation.Resolver,
                Tags.FoundationPrefab,
                Owners.AssetResolver);
        }

        public static UIAssetLoadContext CreateDefaultUIAssetLoadContext()
        {
            return new UIAssetLoadContext(
                Buckets.UI.Config,
                Tags.UIConfig,
                Owners.UIService,
                Buckets.UI.Prefab,
                Tags.UIPrefab,
                Owners.UIService);
        }

        public static DataTableAssetLoadContext CreateGlobalGameConfigLoadContext()
        {
            return new DataTableAssetLoadContext(
                Buckets.Config.Global,
                Tags.GameConfigGlobal,
                Owners.GameConfigService);
        }

        public static DataTableAssetLoadContext CreateTestDataGameConfigLoadContext()
        {
            return new DataTableAssetLoadContext(
                Buckets.Config.TestData,
                Tags.GameConfigScope,
                Owners.GameConfigService);
        }
    }
}
