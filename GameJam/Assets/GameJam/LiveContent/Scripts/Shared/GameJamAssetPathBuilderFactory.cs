using CycloneGames.AssetManagement.Runtime;

namespace GameJam.Core
{
    public class GameJamAssetPathBuilderFactory : IAssetPathBuilderFactory
    {
        public IAssetPathBuilder Create(string type)
        {
            switch (type)
            {
                case "UI":
                    return new GameJamUIAssetPathBuilder();
                default:
                    return null;
            }
        }

        public class GameJamUIAssetPathBuilder : IAssetPathBuilder
        {
            public string GetAssetPath(string key)
            {
                return $"Assets/GameJam/LiveContent/Prefabs/UI/Window/{key}_Config.asset";
            }
        }
    }
}