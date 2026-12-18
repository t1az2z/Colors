using System.IO;
using GameCore.Newtonsoft;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Перед сборкой пишет список карт StreamingAssets/Configs/MapList.json (<see cref="MapListConfig"/>): на Android и в
    /// вебе папку StreamingAssets нельзя перечислить, а выпадающему списку карт в главном меню нужен их перечень.
    /// </summary>
    public sealed class MapListWriter : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report) => Write();

        [MenuItem("ColorsAction/Debug/Write Map List")]
        public static void Write()
        {
            var root = Path.Combine(Application.streamingAssetsPath, "Configs");
            var config = new MapListConfig { Maps = MapListConfig.Scan(root) };
            var path = Path.Combine(root, MapListConfig.Key + ".json");
            var text = new NewtonsoftConfigSerializer().Serialize(config);
            if (File.Exists(path) && File.ReadAllText(path) == text)
                return;
            File.WriteAllText(path, text);
            AssetDatabase.ImportAsset("Assets/StreamingAssets/Configs/" + MapListConfig.Key + ".json");
        }
    }
}
