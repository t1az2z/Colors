using System.Collections.Generic;
using ColorsAction.Configs;
using ColorsAction.Level;
using ColorsAction.Level.Navigation;
using GameCore.Config;
using GameCore.Newtonsoft;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>
    /// Тестовая карта этажности VoxelLevels/FloorsTest (Tools/Level/make_floors_test_level.py): все места с перекрытием
    /// достижимы пешком для обычного врага (без прыжка) от точки старта — пандусы проходимы, тоннели и проёмы не ниже
    /// роста; с моста на тропу под ним обычный враг не спрыгнет (4 блока).
    /// </summary>
    public class FloorsTestLevelTests
    {
        private static readonly MovementProfile Walker = new MovementProfile
        {
            Id = "walker", StepHeight = 0.3f, JumpHeight = 0f, MaxDrop = 1f, Height = 1f, Diagonal = true
        };

        private static VoxelLevel level;

        internal static VoxelLevel Level
        {
            get
            {
                if (level == null)
                {
                    var configs = new ConfigService(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer());
                    level = configs.Load<VoxelLevelData>(LevelKeys.VoxelFolder + "/FloorsTest").ToLevel();
                }

                return level;
            }
        }

        private static IReadOnlyDictionary<string, PropConfig> Props()
        {
            var configs = new ConfigService(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer());
            return configs.LoadTable<PropConfig>(ConfigKeys.Props);
        }

        // Точки мест: (x, y, z) — клетка, где стоит персонаж (y — высота пола).
        private static readonly (string name, int x, int y, int z)[] Places =
        {
            ("spawn", 3, 1, 4),
            ("terrace 1", 10, 3, 12),
            ("terrace 2", 16, 5, 12),
            ("bridge", 21, 5, 15),
            ("path under bridge", 21, 1, 15),
            ("east plateau", 25, 5, 20),
            ("descent top", 27, 5, 19),
            ("descent bottom", 27, 1, 9),
            ("cave tunnel", 35, 1, 9),
            ("cave hall", 40, 1, 10),
            ("hill above cave", 38, 5, 9),
            ("ruin inside", 37, 1, 27),
            ("tower ground", 48, 1, 26),
            ("tower upper", 48, 5, 27),
        };

        [Test]
        public void AllPlaces_ReachableOnFoot()
        {
            var reach = new EnemyReach(Level, _ => true, () => 0, Props());
            var (_, sx, sy, sz) = Places[0];
            foreach (var (name, x, y, z) in Places)
            {
                Assert.That(reach.Graph.NodeAt(x + 0.5f, y, z + 0.5f), Is.Not.Null, name + ": нет узла");
                Assert.That(reach.CanReach(Walker, sx + 0.5f, sy, sz + 0.5f, x + 0.5f, y, z + 0.5f), Is.True, name);
            }
        }

        [Test]
        public void Bridge_ToPathBelow_NotReachableDirectly()
        {
            var reach = new EnemyReach(Level, _ => true, () => 0, Props());
            var path = new List<PathStep>();
            var from = reach.Graph.NodeAt(21.5f, 5f, 15.5f);
            var to = reach.Graph.NodeAt(21.5f, 1f, 15.5f);
            var result = reach.FindPath(Walker, from, to, path);
            Assert.That(result, Is.EqualTo(PathResult.Found));
            // путь есть только в обход (через плато, спуск и землю), а не прыжком вниз
            Assert.That(path.Count, Is.GreaterThan(10));
        }

        [TestCase(51.5f, 3f, 23.5f)]
        [TestCase(49.5f, 5f, 27.5f)]
        public void Tower_GroundToUpper_PathUsesRamps(float gx, float gy, float gz)
        {
            var reach = new EnemyReach(Level, _ => true, () => 0, Props());
            var path = new List<PathStep>();
            var from = reach.Graph.NodeAt(46.5f, 1.1f, 26.5f);
            var to = reach.Graph.NodeAt(gx, gy + 0.1f, gz);
            Assert.That(from, Is.Not.Null);
            Assert.That(to, Is.Not.Null);
            var result = reach.FindPath(Walker, from, to, path);
            TestContext.Out.WriteLine(string.Join(" ", path.ConvertAll(st => $"{st.Node.Block.X},{st.Node.Block.Y},{st.Node.Block.Z}:{st.Move}")));
            Assert.That(result, Is.EqualTo(PathResult.Found));
        }

        // ------------------------------------------------------------------ срез (FloorCut)

        private static (int floor, int cut) CutAt(FloorCut cut, float x, float y, float z)
        {
            var top = cut.FloorUnder(x, y, z);
            Assert.That(top, Is.Not.Null);
            return (FloorCut.FloorLevel(top.Value), FloorCut.CutHeight(top.Value, 2));
        }

        [Test]
        public void Cut_FloorUnder_IsFloorBelowFeet_EvenInJump()
        {
            var cut = new FloorCut(Level);
            Assert.That(cut.FloorUnder(21.5f, 1f, 15.5f), Is.EqualTo(1f));
            // прыжок под мостом: пол прежний, а не настил моста
            Assert.That(cut.FloorUnder(21.5f, 2.4f, 15.5f), Is.EqualTo(1f));
            Assert.That(cut.FloorUnder(21.5f, 5f, 15.5f), Is.EqualTo(5f));
            Assert.That(CutAt(cut, 21.5f, 1f, 15.5f), Is.EqualTo((1, 3)));
        }

        [TestCase(21.5f, 1f, 15.5f, true, TestName = "Covered_UnderBridge")]
        [TestCase(21.5f, 1f, 19.5f, false, TestName = "Covered_PathOutsideBridge")]
        [TestCase(21.5f, 5f, 15.5f, false, TestName = "Covered_OnBridge")]
        [TestCase(16.5f, 5f, 12.5f, false, TestName = "Covered_TerraceTop")]
        [TestCase(10.5f, 3f, 12.5f, false, TestName = "Covered_TerraceMiddle")]
        [TestCase(40.5f, 1f, 10.5f, true, TestName = "Covered_CaveHall")]
        [TestCase(37.5f, 1f, 27.5f, true, TestName = "Covered_RuinInside")]
        [TestCase(48.5f, 1f, 26.5f, true, TestName = "Covered_TowerGround")]
        [TestCase(48.5f, 5f, 26.5f, true, TestName = "Covered_TowerUpper")]
        [TestCase(27.5f, 1.2f, 12.5f, true, TestName = "Covered_DescentTunnel")]
        public void Cut_Covered(float x, float y, float z, bool covered)
        {
            var cut = new FloorCut(Level);
            var (floor, height) = CutAt(cut, x, y, z);
            Assert.That(cut.Covered(x, z, 0.35f, floor, height), Is.EqualTo(covered));
        }

        [Test]
        public void Cut_CoveredRamp_IsOverhangAtHeightOne()
        {
            // крытый спуск: игрок на слопе (верх 1.5), срез «пол + 1» = 2 — слоп под ногами клетку не занимает
            var cut = new FloorCut(Level);
            Assert.That(cut.Overhang(new Column(27, 11), 1, 2), Is.True);
            Assert.That(cut.Covered(27.5f, 11.5f, 0.35f, 1, 2), Is.True);
        }

        [Test]
        public void Cut_WallBesidePath_IsNotOverhang()
        {
            var cut = new FloorCut(Level);
            // западный обрыв оврага у моста: сплошной столбец верх 5 — не перекрытие для стоящего на тропе
            Assert.That(cut.Overhang(new Column(19, 15), 1, 3), Is.False);
            Assert.That(cut.Overhang(new Column(21, 15), 1, 3), Is.True);
        }

        [Test]
        public void Roof_UnderBridge_IsBridgeOnly_PlusDilate()
        {
            var cut = new FloorCut(Level);
            var roof = cut.Roof(21.5f, 15.5f, 0.35f, 1, 3, 0, 1500);
            Assert.That(roof.Count, Is.EqualTo(9));
            for (int x = 20; x <= 22; x++)
            for (int z = 14; z <= 16; z++)
                Assert.That(roof.Contains(new Column(x, z)), Is.True, $"{x},{z}");
            var wide = cut.Roof(21.5f, 15.5f, 0.35f, 1, 3, 1, 1500);
            Assert.That(wide.Count, Is.EqualTo(25));
        }

        [Test]
        public void Roof_UnderBridge_ReachesTowardCamera()
        {
            // камера с юго-запада (взгляд на северо-восток): терраса перед игроком (18, 12) закрывает его снизу
            var cut = new FloorCut(Level);
            var (dx, dz) = FloorCut.TowardCamera(0.7f, 0.7f);
            Assert.That((dx, dz), Is.EqualTo((-1, -1)));
            var plain = cut.Roof(21.5f, 15.5f, 0.35f, 1, 3, 1, 1500);
            Assert.That(plain.Contains(new Column(18, 12)), Is.False);
            var reach = cut.Roof(21.5f, 15.5f, 0.35f, 1, 3, 1, 1500, dx, dz, 4);
            Assert.That(reach.Contains(new Column(18, 12)), Is.True);
            Assert.That(reach.Contains(new Column(24, 18)), Is.False, "за мостом от камеры не режем");
            Assert.That(cut.Roof(21.5f, 30.5f, 0.35f, 1, 3, 1, 1500, dx, dz, 4), Is.Empty, "без перекрытия — пусто");
        }

        [TestCase(18, 12, 3, true)]   // терраса (сплошная до верха 5): срез на 3 — сквозь толщу
        [TestCase(21, 15, 3, false)]  // тропа под мостом: под срезом пусто
        [TestCase(10, 12, 3, false)]  // терраса верх 3: срез по верху блока, крышка совпала бы с полом
        [TestCase(36, 26, 3, false)]  // руина внутри: пусто
        [TestCase(34, 26, 3, true)]   // стена руины: блоки y 2 и 3
        public void CapAt_OnlyThroughSolid(int x, int z, int cut, bool expected)
        {
            Assert.That(new FloorCut(Level).CapAt(new Column(x, z), cut), Is.EqualTo(expected));
        }

        [Test]
        public void SectionFaces_BetweenCutAndSolidNeighbour()
        {
            // срезана клетка (19, 15) края террасы (сплошная y 0..4): сосед (18, 15) — сплошной, грани на y 3 и 4;
            // сосед (20, 15) — овраг под мостом: на y 3 пусто (грани нет), на y 4 — настил моста (грань есть)
            var cut = new FloorCut(Level);
            var faces = new List<(Column, Column, int)>(cut.SectionFaces(new HashSet<Column> { new Column(19, 15) }, 3));
            Assert.That(faces, Does.Contain((new Column(19, 15), new Column(18, 15), 3)));
            Assert.That(faces, Does.Contain((new Column(19, 15), new Column(18, 15), 4)));
            Assert.That(faces, Does.Not.Contain((new Column(19, 15), new Column(20, 15), 3)));
            Assert.That(faces, Does.Contain((new Column(19, 15), new Column(20, 15), 4)));
            Assert.That(faces.Exists(f => f.Item3 < 3), Is.False);
        }

        [TestCase(0f, 1f, 0, -1)]
        [TestCase(1f, 0f, -1, 0)]
        [TestCase(-0.7f, -0.7f, 1, 1)]
        [TestCase(0.95f, 0.3f, -1, 0)]
        [TestCase(0f, 0f, 0, 0)]
        public void TowardCamera_IsEightWay(float fx, float fz, int x, int z)
        {
            Assert.That(FloorCut.TowardCamera(fx, fz), Is.EqualTo((x, z)));
        }

        [Test]
        public void Roof_Ruin_IsInteriorAndDoor_NotOutside()
        {
            var cut = new FloorCut(Level);
            var roof = cut.Roof(37.5f, 27.5f, 0.35f, 1, 3, 0, 1500);
            // внутри 6x6 без дыры 2x2, плюс проём входа 2x1 (над ним крыша)
            Assert.That(roof.Count, Is.EqualTo(36 - 4 + 2));
            Assert.That(roof.Contains(new Column(36, 23)), Is.False);
        }

        [Test]
        public void Roof_Cave_IsTunnelAndHall()
        {
            var cut = new FloorCut(Level);
            var roof = cut.Roof(40.5f, 10.5f, 0.35f, 1, 3, 0, 1500);
            // тоннель 12x2 и зал 4x4 (2 ряда зала — в тоннеле)
            Assert.That(roof.Count, Is.EqualTo(12 * 2 + 4 * 2));
        }

        [Test]
        public void Roof_StopsAtMaxColumns()
        {
            var cut = new FloorCut(Level);
            var roof = cut.Roof(40.5f, 10.5f, 0.35f, 1, 3, 0, 5);
            Assert.That(roof.Count, Is.LessThanOrEqualTo(8));
        }

        /// <summary>Зоны среза карты: пещера, руина, башня (оба яруса), спуск; террасы и тропа под мостом — вне зон.</summary>
        [TestCase(40.5f, 1f, 10.5f, "cut_cave")]
        [TestCase(38.5f, 5f, 9.5f, null)] // холм над пещерой
        [TestCase(37.5f, 1f, 27.5f, "cut_ruin")]
        [TestCase(48.5f, 1f, 26.5f, "cut_tower")]
        [TestCase(48.5f, 5f, 26.5f, "cut_tower")]
        [TestCase(27.5f, 1.44f, 11.5f, "cut_descent")]
        [TestCase(27.5f, 5f, 19.5f, null)] // плато над спуском
        [TestCase(21.5f, 1f, 15.5f, null)] // тропа под мостом
        [TestCase(10.5f, 3f, 12.5f, null)] // террасы
        public void CutZones_CoverClosedPlacesOnly(float x, float y, float z, string zone)
        {
            Assert.That(CutZones.Problems(Level), Is.Empty);
            var top = new FloorCut(Level).FloorUnder(x, y, z);
            Assert.That(top, Is.Not.Null);
            Assert.That(CutZones.At(Level.CutZones, x, z, FloorCut.FloorLevel(top.Value))?.Id, Is.EqualTo(zone));
        }

        [Test]
        public void Roof_OnOpenGround_IsEmpty()
        {
            var cut = new FloorCut(Level);
            Assert.That(cut.Roof(3.5f, 4.5f, 0.35f, 1, 3, 1, 1500), Is.Empty);
        }
    }
}
