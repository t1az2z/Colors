using System.Collections.Generic;
using System.IO;
using System.Linq;
using ColorsAction.Configs;
using ColorsAction.Level;
using ColorsAction.Level.Navigation;
using GameCore.Config;
using GameCore.Newtonsoft;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>
    /// Кит руин замка: твёрдые части реквизита (<see cref="PropConfig.Solids"/>) — проём арки проходим, части крутятся
    /// и растягиваются с реквизитом, ступени лестницы — по 0.25; каталог Props.json и префабы (CastleKitBuilder).
    /// </summary>
    public class CastleKitTests
    {
        private static readonly MovementProfile Walker = new MovementProfile
        {
            Id = "walker", StepHeight = 0.3f, JumpHeight = 0f, MaxDrop = 1f, Height = 1f, Diagonal = true
        };

        private static PropConfig Type(string id, string size, params string[] solids)
        {
            var t = new PropConfig { Id = id, Blocking = true, Size = size, Solids = solids.Length > 0 ? solids.ToList() : null };
            t.OnConfigLoaded();
            return t;
        }

        private static readonly Dictionary<string, PropConfig> Catalog = new Dictionary<string, PropConfig>
        {
            ["arch"] = Type("arch", "4,1,4.75", "0,0,0,1,1,4.25", "3,0,0,4,1,4.25", "1,0,3.5,3,1,4.75"),
            ["block"] = Type("block", "4,1,4.75"),
            ["stairs"] = Type("stairs", "2,2,1", "0,1.5,0,2,2,0.25", "0,1,0,2,1.5,0.5", "0,0.5,0,2,1,0.75", "0,0,0,2,0.5,1"),
        };

        private static VoxelLevel Floor(int w, int d)
        {
            var level = new VoxelLevel();
            var blocks = new List<KeyValuePair<Int3, Block?>>();
            for (int x = 0; x < w; x++)
            for (int z = 0; z < d; z++)
                blocks.Add(new KeyValuePair<Int3, Block?>(new Int3(x, -1, z), Block.Cube()));
            level.SetMany(blocks);
            return level;
        }

        /// <summary>Реквизит 4 в ширину на клетках x 0..3 ряда z.</summary>
        private static VoxelLevel WithWide(string type, float yaw = 0f)
        {
            var level = Floor(4, 3);
            level.PutProp(new LevelProp { Id = "p", Type = type, Cell = new Int3(1, 0, 1), OffsetX = 0.5f, Yaw = yaw });
            return level;
        }

        [Test]
        public void Arch_OpeningPassable_SolidBoxBlocks()
        {
            var nav = new EnemyNavigator(new EnemyReach(WithWide("arch"), _ => false, () => 0, Catalog), Walker);
            nav.Steer(0.02f, 1.5f, 0f, 0.5f, 1.5f, 0f, 2.5f);
            Assert.That(nav.Result, Is.EqualTo(PathResult.Found), "проём арки: опоры по краям, перемычка выше роста");

            var blocked = new EnemyNavigator(new EnemyReach(WithWide("block"), _ => false, () => 0, Catalog), Walker);
            blocked.Steer(0.02f, 1.5f, 0f, 0.5f, 1.5f, 0f, 2.5f);
            Assert.That(blocked.Result, Is.Not.EqualTo(PathResult.Found), "без частей — сплошная коробка");
        }

        [Test]
        public void Solids_FollowPositionYawAndSize()
        {
            var parts = PropBoxes.Solids(PropBoxes.Build(WithWide("arch"), Catalog), Catalog);
            Assert.That(parts.Count, Is.EqualTo(3));
            Assert.That(parts.All(p => p.Id == "p" && p.Blocking));
            var left = parts[0];
            Assert.That(left.MinX, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(left.MaxX, Is.EqualTo(1f).Within(1e-4f));
            Assert.That(left.Top, Is.EqualTo(4.25f).Within(1e-4f));
            Assert.That(parts[2].Base, Is.EqualTo(3.5f).Within(1e-4f), "перемычка висит над проёмом");

            // 90°: ширина ложится вдоль Z, левая опора уходит в −Z от центра (x' = x·cos + z·sin, z' = −x·sin + z·cos).
            var level = Floor(3, 5);
            level.PutProp(new LevelProp { Id = "r", Type = "arch", Cell = new Int3(1, 0, 2), OffsetZ = 0.5f, Yaw = 90f });
            var turned = PropBoxes.Solids(PropBoxes.Build(level, Catalog), Catalog);
            Assert.That(turned[0].MaxX - turned[0].MinX, Is.EqualTo(1f).Within(1e-4f));
            Assert.That(turned[0].CenterX, Is.EqualTo(1.5f).Within(1e-4f));
            Assert.That(turned[0].CenterZ, Is.EqualTo(4.5f).Within(1e-4f));

            // Свой размер ×2 по высоте — части растягиваются.
            var tall = WithWide("arch");
            tall.PutProp(new LevelProp { Id = "p", Type = "arch", Cell = new Int3(1, 0, 1), OffsetX = 0.5f, Size = new PropSize(4f, 1f, 9.5f) });
            var stretched = PropBoxes.Solids(PropBoxes.Build(tall, Catalog), Catalog);
            Assert.That(stretched[2].Base, Is.EqualTo(7f).Within(1e-4f));
        }

        [Test]
        public void Stairs_StepsOfQuarter_LowestAtFront()
        {
            var level = Floor(2, 2);
            level.PutProp(new LevelProp { Id = "s", Type = "stairs", Cell = new Int3(0, 0, 0), OffsetX = 0.5f, OffsetZ = 0.5f });
            var steps = PropBoxes.Solids(PropBoxes.Build(level, Catalog), Catalog).OrderBy(s => s.Top).ToList();
            Assert.That(steps.Select(s => s.Top), Is.EqualTo(new[] { 0.25f, 0.5f, 0.75f, 1f }).Within(1e-4f));
            Assert.That(steps[0].MinZ, Is.GreaterThan(steps[3].MinZ), "лицо модели — +Z: нижняя ступень спереди");
        }

        [Test]
        public void Catalog_CastleTypes_HavePrefabsAndOriginFit()
        {
            var configs = new ConfigService(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer());
            var root = Path.GetFullPath(Path.Combine(TestPaths.ConfigsRoot(), "..", "..", "Game", "Resources"));
            var castle = configs.LoadTable<PropConfig>(ConfigKeys.Props).Values.Where(t => t.Asset.StartsWith("Props/Castle/")).ToList();
            Assert.That(castle.Count, Is.GreaterThanOrEqualTo(15));
            foreach (var t in castle)
            {
                Assert.That(t.Fit, Is.EqualTo(PropFit.Origin), t.Id);
                foreach (var s in t.SolidParts)
                {
                    Assert.That(s.X1, Is.LessThanOrEqualTo(t.SizeValue.W + 1e-4f), t.Id);
                    Assert.That(s.Z1, Is.LessThanOrEqualTo(t.SizeValue.D + 1e-4f), t.Id);
                    Assert.That(s.Y1, Is.LessThanOrEqualTo(t.SizeValue.H + 1e-4f), t.Id);
                }

                for (int i = 0; i < t.Variants; i++)
                    Assert.That(File.Exists(Path.Combine(root, t.AssetFor(i) + ".prefab")), Is.True, t.AssetFor(i));
            }

            var foliage = configs.Load<FoliageConfig>(FoliageConfig.Key);
            Assert.That(foliage.Palette.Count, Is.EqualTo(3));
        }
    }
}
