using System;
using System.Collections.Generic;
using System.Linq;
using ColorsAction.Configs;
using ColorsAction.Level;
using ColorsAction.Level.Navigation;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>
    /// Путь для широкого тела (<see cref="MovementProfile.Radius"/>): большой враг не лезет в щели уже себя, в проходе
    /// идёт с запасом от стен, диагональ мимо угла колонны закрыта, а на повороте у колонны он не срезает угол.
    /// </summary>
    public class WideEnemyNavigationTests
    {
        private static readonly MovementProfile Walker = new MovementProfile
        {
            Id = "walker", StepHeight = 0.3f, JumpHeight = 0f, MaxDrop = 1f, Height = 1f, Diagonal = true
        };

        /// <summary>Элитный мечник: size 1.3, бокс 0.9 · 1.3.</summary>
        private static readonly MovementProfile Big = Walker.WithRadius(0.45f * 1.3f);

        /// <summary>Обычный враг: size 0.9.</summary>
        private static readonly MovementProfile Small = Walker.WithRadius(0.45f * 0.9f);

        private static PropConfig Type(string id, string size)
        {
            var t = new PropConfig { Id = id, Blocking = true, Size = size };
            t.OnConfigLoaded();
            return t;
        }

        private static readonly Dictionary<string, PropConfig> Catalog = new Dictionary<string, PropConfig>
        {
            ["post"] = Type("post", "0.5,0.5,2"),
            ["column"] = Type("column", "0.75,0.75,3")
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

        /// <summary>Стена высотой 2 в столбцах <paramref name="cells"/>.</summary>
        private static void Wall(VoxelLevel level, params (int x, int z)[] cells) =>
            level.SetMany(cells.SelectMany(c => new[]
            {
                new KeyValuePair<Int3, Block?>(new Int3(c.x, 0, c.z), Block.Cube()),
                new KeyValuePair<Int3, Block?>(new Int3(c.x, 1, c.z), Block.Cube())
            }).ToList());

        private static EnemyReach Reach(VoxelLevel level) => new EnemyReach(level, _ => false, () => 0, Catalog);

        private static bool Reaches(EnemyReach reach, MovementProfile profile, int ax, int az, int bx, int bz) =>
            reach.CanReach(profile, ax + 0.5f, 0f, az + 0.5f, bx + 0.5f, 0f, bz + 0.5f);

        private static NavNode Node(NavGraph graph, int x, int z) => graph.Nodes[graph.Column(x, z).Single()];

        /// <summary>Стена x = 3 с щелью в одну клетку (z = 3): обычный враг проходит, большой — нет.</summary>
        [Test]
        public void OneCellGap_PassesSmall_NotBig()
        {
            var level = Floor(7, 7);
            Wall(level, (3, 0), (3, 1), (3, 2), (3, 4), (3, 5), (3, 6));
            var reach = Reach(level);
            Assert.That(Reaches(reach, Walker, 1, 3, 5, 3), Is.True, "point profile");
            Assert.That(Reaches(reach, Small, 1, 3, 5, 3), Is.True, "0.81 m body fits a 1 m gap");
            Assert.That(Reaches(reach, Big, 1, 3, 5, 3), Is.False, "1.17 m body does not fit a 1 m gap");
        }

        /// <summary>Проход шириной 2 клетки: большой проходит и держится середины, а не центра клетки у стены.</summary>
        [Test]
        public void TwoCellCorridor_BigWalksTheMiddle()
        {
            var level = Floor(9, 6);
            var walls = new List<(int, int)>();
            for (int x = 0; x < 9; x++)
            {
                walls.Add((x, 0));
                walls.Add((x, 3));
            }

            Wall(level, walls.ToArray());
            var reach = Reach(level);
            Assert.That(Reaches(reach, Big, 0, 1, 8, 2), Is.True);
            var layer = reach.Graph.Clearance(Big);
            var node = Node(reach.Graph, 4, 1);
            Assert.That(layer.Fits(node), Is.True);
            layer.Point(node, out _, out var z);
            Assert.That(z, Is.GreaterThanOrEqualTo(1f + Big.Radius - 1e-3f), "body clears the wall at z = 1");
            Assert.That(layer.ClearanceAt(node, 4.5f, z), Is.GreaterThanOrEqualTo(Big.Radius - NavClearance.Tolerance));
        }

        /// <summary>
        /// Колонна 0.5 × 0.5 в углу клетки (2, 2): точка идёт по диагонали (2, 3) → (3, 2) мимо её угла, тело — нет.
        /// </summary>
        [Test]
        public void DiagonalPastColumnCorner_ClosedForBody()
        {
            var level = Floor(6, 6);
            level.PutProp(new LevelProp { Id = "p", Type = "post", Cell = new Int3(2, 0, 2), OffsetX = 0.25f, OffsetZ = 0.25f });
            var reach = Reach(level);
            var graph = reach.Graph;
            var from = Node(graph, 2, 3);
            var diagonal = from.Links.Single(l => l.Diagonal && graph.Nodes[l.To].Block.X == 3 && graph.Nodes[l.To].Block.Z == 2);
            Assert.That(graph.Classify(diagonal, Walker, null), Is.EqualTo(NavMove.Walk), "point cuts past the corner");
            Assert.That(graph.Classify(diagonal, Small, null), Is.EqualTo(NavMove.None), "body would catch the column");
            Assert.That(Reaches(reach, Big, 2, 3, 3, 2), Is.True, "around the column instead");
        }

        /// <summary>
        /// Большой враг обходит колонны руин (реквизит 0.75 × 0.75) по пути навигатора: ведём точку к цели шагами
        /// и проверяем, что бокс тела ни разу не задел колонну.
        /// </summary>
        [Test]
        public void Steering_AroundColumns_NeverClipsThem()
        {
            var level = Floor(10, 10);
            var columns = new[] { (4, 3), (4, 4), (4, 6), (6, 5) };
            for (int i = 0; i < columns.Length; i++)
                level.PutProp(new LevelProp { Id = "c" + i, Type = "column", Cell = new Int3(columns[i].Item1, 0, columns[i].Item2) });
            var reach = Reach(level);
            var rects = columns.Select(c => new NavRect(c.Item1 + 0.125f, c.Item1 + 0.875f, c.Item2 + 0.125f, c.Item2 + 0.875f)).ToList();

            foreach (var (sx, sz, gx, gz) in new[] { (1.5f, 4.5f, 8.5f, 4.5f), (2.5f, 2.5f, 7.5f, 6.5f), (8.5f, 7.5f, 1.5f, 3.5f) })
            {
                var nav = new EnemyNavigator(reach, Big);
                float x = sx, z = sz;
                var minClear = float.PositiveInfinity;
                var arrived = false;
                for (int i = 0; i < 2000; i++)
                {
                    var steer = nav.Steer(0.02f, x, 0f, z, gx, 0f, gz);
                    float tx = gx, tz = gz;
                    if (steer.Mode == NavSteerMode.Path)
                    {
                        tx = steer.X;
                        tz = steer.Z;
                    }
                    else if (steer.Mode == NavSteerMode.Stay)
                        Assert.Fail($"stuck at ({x:0.00}, {z:0.00}) going to ({gx}, {gz})");

                    var dx = tx - x;
                    var dz = tz - z;
                    var d = (float)Math.Sqrt(dx * dx + dz * dz);
                    if (steer.Mode == NavSteerMode.Direct && d < 0.6f)
                    {
                        arrived = true;
                        break;
                    }

                    var stepLen = Math.Min(0.05f, d);
                    if (d > 1e-4f)
                    {
                        x += dx / d * stepLen;
                        z += dz / d * stepLen;
                    }

                    minClear = Math.Min(minClear, rects.Min(r => r.Distance(x, z)));
                }

                Assert.That(arrived, Is.True, $"from ({sx}, {sz}) reached ({gx}, {gz})");
                Assert.That(minClear, Is.GreaterThanOrEqualTo(Big.Radius - 0.07f),
                    $"from ({sx}, {sz}) to ({gx}, {gz}) the body clipped a column");
            }
        }

        /// <summary>Профиль без радиуса — как раньше: точка узла — центр клетки, слоя проходимости нет.</summary>
        [Test]
        public void PointProfile_HasNoClearanceLayer()
        {
            var reach = Reach(Floor(3, 3));
            Assert.That(reach.Graph.Clearance(Walker), Is.Null);
            Assert.That(Big.Id, Is.Not.EqualTo(Walker.Id), "own reachability cache key");
            Assert.That(Walker.Radius, Is.EqualTo(0f));
        }
    }
}
