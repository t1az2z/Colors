using System.Collections.Generic;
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
    /// Лестницы-реквизит (кит руин замка: ступени по 0.25 через 0.5 м) проходимы пешком для врага без прыжка: каждая
    /// ступень ниже шага, хотя на клетку приходится подъём 0.5. Вверх и вниз, при любом повороте, для узкого и широкого
    /// тела; сбоку на лестницу не зайти — там стена ступеней.
    /// </summary>
    public class StairsNavigationTests
    {
        private static readonly MovementProfile Walker = new MovementProfile
        {
            Id = "walker", StepHeight = 0.3f, JumpHeight = 0f, MaxDrop = 1f, Height = 1f, Diagonal = true
        };

        private static readonly MovementProfile Small = Walker.WithRadius(0.45f * 0.9f);
        private static readonly MovementProfile Big = Walker.WithRadius(0.45f * 1.3f);

        private static IReadOnlyDictionary<string, PropConfig> catalog;

        private static IReadOnlyDictionary<string, PropConfig> Catalog
        {
            get
            {
                if (catalog == null)
                {
                    var configs = new ConfigService(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer());
                    catalog = configs.LoadTable<PropConfig>(ConfigKeys.Props);
                }

                return catalog;
            }
        }

        /// <summary>
        /// Поле 2 × 5: пол (поверхность 0) в z 1..4, уступ высотой 1 в ряду z = 0. Лестница 2 × 2 стоит на клетках
        /// z 1..2 верхом к уступу; поворот <paramref name="yaw"/> — лестница вдоль Z (0/180) или поле повёрнуто под неё.
        /// </summary>
        private static (VoxelLevel level, (float x, float z) low, (float x, float z) high) StairsToLedge(string type, float yaw)
        {
            // Лицо модели (нижняя ступень) — +Z. Строим в осях «вперёд» = +Z, затем поворачиваем клетки под yaw.
            var level = new VoxelLevel();
            var blocks = new List<KeyValuePair<Int3, Block?>>();
            for (int a = 0; a < 2; a++)
            for (int f = 0; f < 5; f++)
            {
                var (x, z) = Turn(a, f, yaw);
                blocks.Add(new KeyValuePair<Int3, Block?>(new Int3(x, -1, z), Block.Cube()));
                if (f == 0)
                    blocks.Add(new KeyValuePair<Int3, Block?>(new Int3(x, 0, z), Block.Cube()));
            }

            level.SetMany(blocks);
            // Центр лестницы — точка (1, 2) в локальных осях.
            var (cx, cz) = TurnPoint(1f, 2f, yaw);
            var cellX = (int)System.Math.Floor(cx);
            var cellZ = (int)System.Math.Floor(cz);
            level.PutProp(new LevelProp
            {
                Id = "st", Type = type, Cell = new Int3(cellX, 0, cellZ), OffsetX = cx - (cellX + 0.5f),
                OffsetZ = cz - (cellZ + 0.5f), Yaw = yaw
            });
            return (level, TurnPoint(1f, 4.5f, yaw), TurnPoint(1f, 0.5f, yaw));
        }

        private static (int x, int z) Turn(int a, int f, float yaw)
        {
            var (x, z) = TurnPoint(a + 0.5f, f + 0.5f, yaw);
            return ((int)System.Math.Floor(x), (int)System.Math.Floor(z));
        }

        /// <summary>Поворот точки поля 2 × 5 вокруг (1, 2.5) по правилу реквизита: x' = x·cos + z·sin, z' = −x·sin + z·cos.</summary>
        private static (float x, float z) TurnPoint(float x, float z, float yaw)
        {
            var r = yaw * System.Math.PI / 180.0;
            var c = (float)System.Math.Round(System.Math.Cos(r));
            var s = (float)System.Math.Round(System.Math.Sin(r));
            var dx = x - 1f;
            var dz = z - 2.5f;
            return (1f + dx * c + dz * s + 10f, 2.5f - dx * s + dz * c + 10f);
        }

        private static EnemyReach Reach(VoxelLevel level) => new EnemyReach(level, _ => false, () => 0, Catalog);

        [Test]
        public void Stairs_WalkerClimbsAndDescends(
            [Values("castle_stairs", "castle_stairs_rail")] string type,
            [Values(0f, 90f, 180f, 270f)] float yaw)
        {
            var (level, low, high) = StairsToLedge(type, yaw);
            var reach = Reach(level);
            Assert.That(reach.CanReach(Walker, low.x, 0f, low.z, high.x, 1f, high.z), Is.True, "вверх по лестнице");
            Assert.That(reach.CanReach(Walker, high.x, 1f, high.z, low.x, 0f, low.z), Is.True, "вниз по лестнице");
        }

        [Test]
        public void Stairs_WideEnemiesClimb(
            [Values("castle_stairs", "castle_stairs_rail")] string type,
            [Values(0f, 90f, 180f, 270f)] float yaw)
        {
            var (level, low, high) = StairsToLedge(type, yaw);
            var reach = Reach(level);
            foreach (var profile in new[] { Small, Big })
            {
                Assert.That(reach.CanReach(profile, low.x, 0f, low.z, high.x, 1f, high.z), Is.True, $"вверх, {profile.Id}");
                Assert.That(reach.CanReach(profile, high.x, 1f, high.z, low.x, 0f, low.z), Is.True, $"вниз, {profile.Id}");
            }

            // Навигатор ведёт по пути до уступа.
            var nav = new EnemyNavigator(reach, Big);
            nav.Steer(0.02f, low.x, 0f, low.z, high.x, 1f, high.z);
            Assert.That(nav.Result, Is.EqualTo(PathResult.Found));
        }

        /// <summary>Без лестницы на уступ высотой 1 пешком не подняться (проверка, что путь даёт именно лестница).</summary>
        [Test]
        public void Ledge_WithoutStairs_Unreachable()
        {
            var (level, low, high) = StairsToLedge("castle_stairs", 0f);
            level.RemoveProp("st");
            Assert.That(Reach(level).CanReach(Walker, low.x, 0f, low.z, high.x, 1f, high.z), Is.False);
        }

        /// <summary>Сбоку на верх лестницы пешком не зайти: торец ступеней — стена до 1 м.</summary>
        [Test]
        public void Stairs_SideIsAWall()
        {
            // Пол 4 × 4, лестница по центру (x 1..3, z 1..3) лицом к +Z; клетка (0, 1) — сбоку у верхней ступени.
            var level = new VoxelLevel();
            var blocks = new List<KeyValuePair<Int3, Block?>>();
            for (int x = 0; x < 4; x++)
            for (int z = 0; z < 4; z++)
                blocks.Add(new KeyValuePair<Int3, Block?>(new Int3(x, -1, z), Block.Cube()));
            level.SetMany(blocks);
            level.PutProp(new LevelProp { Id = "st", Type = "castle_stairs", Cell = new Int3(1, 0, 1), OffsetX = 0.5f, OffsetZ = 0.5f });
            var graph = Reach(level).Graph;
            var side = graph.Nodes[graph.Column(0, 1).Single()];
            var top = graph.Nodes[graph.Column(1, 1).Single()];
            var link = side.Links.Single(l => l.To == top.Index);
            Assert.That(graph.Classify(link, Walker, null), Is.EqualTo(NavMove.None));
        }

        /// <summary>
        /// Лестницы на картах (CastleTest, VerticalSlice3): с пола у нижней ступени враг без прыжка доходит до клетки
        /// за верхней ступенью (двери открыты).
        /// </summary>
        [Test]
        public void MapStairs_WalkerReachesTop([Values("VoxelLevels/CastleTest", "VoxelLevels/VerticalSlice3")] string map)
        {
            var configs = new ConfigService(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer());
            var level = configs.Load<VoxelLevelData>(map).ToLevel();
            // Двери и мосты открыты: на VerticalSlice3 за лестницей — дверь-срезка.
            var reach = new EnemyReach(level, _ => true, () => 0, Catalog);
            var boxes = PropBoxes.Build(level, Catalog);
            var checkedAny = false;
            foreach (var box in boxes.Where(b => b.Type.StartsWith("castle_stairs")))
            {
                // Лицо (+Z модели) после поворота: нижняя ступень со стороны front.
                var r = box.Yaw * System.Math.PI / 180.0;
                var fx = (float)System.Math.Round(System.Math.Sin(r));
                var fz = (float)System.Math.Round(System.Math.Cos(r));
                var depth = box.Size.D * 0.5f;
                var lowX = box.CenterX + fx * (depth + 0.5f);
                var lowZ = box.CenterZ + fz * (depth + 0.5f);
                var highX = box.CenterX - fx * (depth + 0.5f);
                var highZ = box.CenterZ - fz * (depth + 0.5f);
                var low = reach.Graph.NodeAt(lowX, box.Base + 0.1f, lowZ);
                var high = reach.Graph.NodeAt(highX, box.Top + 0.1f, highZ);
                if (low == null || high == null || System.Math.Abs(high.Surface - box.Top) > 0.3f)
                {
                    TestContext.WriteLine($"{map} {box.Id}: нет пола у низа или уступа у верха — пропуск");
                    continue;
                }

                checkedAny = true;
                Assert.That(reach.CanReach(Walker, lowX, low.Surface, lowZ, highX, high.Surface, highZ), Is.True,
                    $"{map} {box.Id}: вверх ({lowX},{lowZ}) → ({highX},{highZ})");
                Assert.That(reach.CanReach(Big, lowX, low.Surface, lowZ, highX, high.Surface, highZ), Is.True,
                    $"{map} {box.Id}: вверх, большой враг");
            }

            Assert.That(checkedAny, Is.True, "на карте есть лестница к уступу");
        }
    }
}
