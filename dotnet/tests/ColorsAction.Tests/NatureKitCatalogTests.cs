using System.IO;
using ColorsAction.Configs;
using GameCore.Config;
using GameCore.Newtonsoft;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>
    /// Кит природы в каталогах: реквизит Props.json (проходимость, вписывание, тени) и что у каждого варианта и каждой
    /// штуки россыпи есть префаб в Resources (их делает NatureKitBuilder).
    /// </summary>
    public class NatureKitCatalogTests
    {
        private static ConfigService Configs() =>
            new ConfigService(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer());

        private static string Resources() =>
            Path.GetFullPath(Path.Combine(TestPaths.ConfigsRoot(), "..", "..", "Game", "Resources"));

        [Test]
        public void Props_TreesAndRocksBlock_BushesAndPlantsPassable()
        {
            var props = Configs().LoadTable<PropConfig>(ConfigKeys.Props);
            foreach (var id in new[] { "tree", "pine", "twisted_tree", "dead_tree", "rock_big" })
                Assert.That(props[id].Blocking, Is.True, id);
            foreach (var id in new[] { "bush", "fern", "plant", "flowers", "mushroom", "path_stones" })
            {
                Assert.That(props[id].Blocking, Is.False, id);
                Assert.That(props[id].Shadows, Is.False, id + ": без теней — дешевле на телефоне");
            }

            Assert.That(props["rock_big"].Fit, Is.EqualTo(PropFit.Box));
            Assert.That(props["tree"].Fit, Is.EqualTo(PropFit.Height));
            foreach (var id in new[] { "bush", "fern", "plant", "flowers", "mushroom" })
                Assert.That(props[id].Fit, Is.EqualTo(PropFit.Contain), id + ": целиком в клетке");
        }

        [Test]
        public void EveryVariantAndScatterItem_HasPrefab()
        {
            var root = Resources();
            foreach (var kv in Configs().LoadTable<PropConfig>(ConfigKeys.Props))
            {
                if (!kv.Value.Asset.StartsWith("Props/Nature/"))
                    continue;
                for (int i = 0; i < kv.Value.Variants; i++)
                    Assert.That(File.Exists(Path.Combine(root, kv.Value.AssetFor(i) + ".prefab")), Is.True, kv.Value.AssetFor(i));
            }

            foreach (var kv in Configs().LoadTable<SurfaceConfig>(ConfigKeys.Surfaces))
            {
                if (kv.Value.Scatter == null)
                    continue;
                foreach (var item in kv.Value.Scatter.Items)
                    Assert.That(File.Exists(Path.Combine(root, item.Asset + ".prefab")), Is.True, item.Asset);
            }
        }
    }
}
