using System.Collections.Generic;
using System.Linq;
using ColorsAction.Configs;
using ColorsAction.Level;
using ColorsAction.Level.Navigation;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>
    /// Реквизит в карте пути врагов: блокирующий, накрывший центр клетки, закрывает её (ниже прыжка — запрыгнуть можно),
    /// тонкий на границе клеток закрывает переход (ниже прыжка — перепрыгнуть), декоративный и карты без каталога — не мешают.
    /// </summary>
    public class PropNavigationTests
    {
        private static readonly MovementProfile Walker = new MovementProfile
        {
            Id = "walker", StepHeight = 0.3f, JumpHeight = 0f, MaxDrop = 1f, Height = 1f, Diagonal = true
        };

        private static readonly MovementProfile Jumper = new MovementProfile
        {
            Id = "jumper", StepHeight = 0.3f, JumpHeight = 1.5f, MaxDrop = 4f, Height = 1f, Diagonal = true
        };

        private static PropConfig Type(string id, bool blocking, string size)
        {
            var t = new PropConfig { Id = id, Blocking = blocking, Size = size };
            t.OnConfigLoaded();
            return t;
        }

        private static readonly Dictionary<string, PropConfig> Catalog = new Dictionary<string, PropConfig>
        {
            ["fence"] = Type("fence", true, "1,0.25,1"),
            ["tree"] = Type("tree", true, "1,1,3"),
            ["rock_big"] = Type("rock_big", true, "2,2,1.5"),
            ["slab"] = Type("slab", true, "1,1,0.25"),
            ["post"] = Type("post", true, "0.5,0.5,2"),
            ["bush"] = Type("bush", false, "1,1,1")
        };

        /// <summary>Пол w×d на y = -1 (поверхность 0).</summary>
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

        private static void Prop(VoxelLevel level, string id, string type, int x, int z, float ox = 0f, float oz = 0f,
            float yaw = 0f, PropSize? size = null, int y = 0) =>
            level.PutProp(new LevelProp { Id = id, Type = type, Cell = new Int3(x, y, z), OffsetX = ox, OffsetZ = oz, Yaw = yaw, Size = size });

        private static EnemyReach Reach(VoxelLevel level, IReadOnlyDictionary<string, PropConfig> catalog = null) =>
            new EnemyReach(level, _ => false, () => 0, catalog ?? Catalog);

        private static bool Reaches(EnemyReach reach, MovementProfile profile, int ax, int az, int bx, int bz) =>
            reach.CanReach(profile, ax + 0.5f, 0f, az + 0.5f, bx + 0.5f, 0f, bz + 0.5f);

        /// <summary>Узел в столбце (x, z) — для тестов на полу высотой 0 он один.</summary>
        private static NavNode Node(NavGraph graph, int x, int z) => graph.Nodes[graph.Column(x, z).Single()];

        private static NavLink LinkTo(NavGraph graph, NavNode from, int x, int z) =>
            from.Links.Single(l => l.Kind == NavLinkKind.Move && graph.Nodes[l.To].Block.X == x && graph.Nodes[l.To].Block.Z == z);

        /// <summary>
        /// Разрушаемая бочка в коридоре 1 × 5 закрывает клетку барьером со своим id (узел не поднят — на неё не запрыгнуть),
        /// разбитая (контекст открыт для её id) — проход свободен.
        /// </summary>
        [Test]
        public void BreakableBarrel_ClosesCellUntilBroken()
        {
            var barrel = Type("barrel", true, "1,1,0.75");
            barrel.Breakable = true;
            var catalog = new Dictionary<string, PropConfig>(Catalog) { ["barrel"] = barrel };
            var level = Floor(1, 5);
            Prop(level, "b", "barrel", 0, 2);
            var broken = false;
            var version = 0;
            var reach = new EnemyReach(level, id => broken && id == "b", () => version, catalog);
            var node = Node(reach.Graph, 0, 2);
            Assert.That(node.Prop, Is.Null, "разрушаемый реквизит узел не поднимает");
            Assert.That(node.Barrier, Is.EqualTo("b"));
            Assert.That(node.Surface, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(Reaches(reach, Jumper, 0, 0, 0, 4), Is.False, "целая бочка закрывает коридор даже прыгуну");
            broken = true;
            version++;
            Assert.That(Reaches(reach, Walker, 0, 0, 0, 4), Is.True, "разбитая — проход свободен");
        }

        /// <summary>Ряд ограды поперёк коридора 1 × 5 по середине клетки закрывает клетку: без прыжка не пройти.</summary>
        [Test]
        public void CenterCoveringFence_ClosesCell_ForWalker()
        {
            var level = Floor(1, 5);
            Prop(level, "f", "fence", 0, 2);
            var reach = Reach(level);
            var node = Node(reach.Graph, 0, 2);
            Assert.That(node.Prop, Is.EqualTo("f"));
            Assert.That(node.Surface, Is.EqualTo(1f).Within(1e-4f), "узел — верх ограды");
            Assert.That(Reaches(reach, Walker, 0, 0, 0, 4), Is.False);
            Assert.That(Reaches(reach, Jumper, 0, 0, 0, 4), Is.True, "ограда 1 м ниже прыжка 1.5 — запрыгивает и спрыгивает");
        }

        /// <summary>Ограда на границе двух клеток (сдвиг 0.5) не накрывает центров и закрывает только переход между ними.</summary>
        [Test]
        public void BoundaryFence_ClosesTransitionOnly()
        {
            var level = Floor(1, 4);
            Prop(level, "f", "fence", 0, 1, oz: 0.5f);
            var reach = Reach(level);
            var graph = reach.Graph;
            Assert.That(graph.Nodes.All(n => n.Prop == null), Is.True, "ни одна клетка не закрыта");
            var link = LinkTo(graph, Node(graph, 0, 1), 0, 2);
            Assert.That(link.Hurdle, Is.True);
            Assert.That(link.HurdleTop, Is.EqualTo(1f).Within(1e-4f));
            Assert.That(graph.Classify(link, Walker, null), Is.EqualTo(NavMove.None));
            Assert.That(graph.Classify(link, Jumper, null), Is.EqualTo(NavMove.Jump));
            Assert.That(LinkTo(graph, Node(graph, 0, 0), 0, 1).Hurdle, Is.False, "соседний переход свободен");
            Assert.That(Reaches(reach, Walker, 0, 0, 0, 1), Is.True);
            Assert.That(Reaches(reach, Walker, 0, 0, 0, 3), Is.False);
            Assert.That(Reaches(reach, Jumper, 0, 0, 0, 3), Is.True);
        }

        /// <summary>Повёрнутая на 90° ограда на границе по X закрывает переход по X, а не по Z.</summary>
        [Test]
        public void RotatedBoundaryFence_ClosesXTransition()
        {
            var level = Floor(3, 3);
            Prop(level, "f", "fence", 1, 1, ox: 0.5f, yaw: 90f);
            var graph = Reach(level).Graph;
            Assert.That(LinkTo(graph, Node(graph, 1, 1), 2, 1).Hurdle, Is.True);
            Assert.That(LinkTo(graph, Node(graph, 1, 1), 1, 2).Hurdle, Is.False);
            Assert.That(LinkTo(graph, Node(graph, 1, 1), 1, 0).Hurdle, Is.False);
        }

        /// <summary>Враг у обрыва за оградой: шагнуть к краю нельзя ни пешком, ни, для прыгуна, вниз со стороны ограды — только прыжком.</summary>
        [Test]
        public void FenceAtCliff_StopsWalkerAtEdge()
        {
            // Уступ z = 0..2 на высоте 0, ниже (z = 3..4) — пол на 1 ниже; ограда на границе z = 2|3.
            var level = Floor(1, 3);
            level.SetMany(new List<KeyValuePair<Int3, Block?>>
            {
                new KeyValuePair<Int3, Block?>(new Int3(0, -2, 3), Block.Cube()),
                new KeyValuePair<Int3, Block?>(new Int3(0, -2, 4), Block.Cube())
            });
            var withoutFence = Reach(level);
            Assert.That(withoutFence.CanStep(Walker, Node(withoutFence.Graph, 0, 2), 0, 3), Is.True, "без ограды спрыгивает на 1");
            Prop(level, "f", "fence", 0, 2, oz: 0.5f);
            var reach = Reach(level);
            Assert.That(reach.CanStep(Walker, Node(reach.Graph, 0, 2), 0, 3), Is.False, "ограда у обрыва держит");
            Assert.That(reach.CanReach(Walker, 0.5f, 0f, 0.5f, 0.5f, -1f, 4.5f), Is.False);
            Assert.That(reach.CanReach(Jumper, 0.5f, 0f, 0.5f, 0.5f, -1f, 4.5f), Is.True);
        }

        /// <summary>Выше прыжка (дерево 3 м) — клетка закрыта для всех; путь идёт в обход.</summary>
        [Test]
        public void TallTree_ClosesCell_EvenForJumper()
        {
            var level = Floor(3, 1);
            Prop(level, "t", "tree", 1, 0);
            var reach = Reach(level);
            Assert.That(Reaches(reach, Jumper, 0, 0, 2, 0), Is.False);
            var wide = Floor(3, 2);
            Prop(wide, "t", "tree", 1, 0);
            var around = Reach(wide);
            Assert.That(Reaches(around, Walker, 0, 0, 2, 0), Is.True, "обход через z = 1");
            var path = new List<PathStep>();
            var g = around.Graph;
            Assert.That(around.FindPath(Walker, Node(g, 0, 0), Node(g, 2, 0), path), Is.EqualTo(PathResult.Found));
            Assert.That(path.Any(s => s.Node.Block.X == 1 && s.Node.Block.Z == 0), Is.False);
        }

        /// <summary>Большой камень 2×2 со сдвигом 0.5 накрывает центры четырёх клеток; прыгун (1.5) на него запрыгивает.</summary>
        [Test]
        public void BigRock_CoversFourCells()
        {
            var level = Floor(4, 4);
            Prop(level, "r", "rock_big", 1, 1, ox: 0.5f, oz: 0.5f);
            var graph = Reach(level).Graph;
            var covered = graph.Nodes.Where(n => n.Prop == "r").Select(n => (n.Block.X, n.Block.Z)).OrderBy(c => c).ToList();
            Assert.That(covered, Is.EqualTo(new[] { (1, 1), (1, 2), (2, 1), (2, 2) }));
            Assert.That(Node(graph, 1, 1).Surface, Is.EqualTo(1.5f).Within(1e-4f));
            var reach = Reach(level);
            Assert.That(reach.CanReach(Jumper, 0.5f, 0f, 0.5f, 1.5f, 1.5f, 1.5f), Is.True, "запрыгнул на камень");
            Assert.That(reach.CanReach(Walker, 0.5f, 0f, 0.5f, 1.5f, 1.5f, 1.5f), Is.False);
        }

        /// <summary>Плита 0.25 — ступенька: проходима пешком.</summary>
        [Test]
        public void LowSlab_IsWalkable()
        {
            var level = Floor(1, 3);
            Prop(level, "s", "slab", 0, 1);
            var reach = Reach(level);
            Assert.That(Node(reach.Graph, 0, 1).Surface, Is.EqualTo(0.25f).Within(1e-4f));
            Assert.That(Reaches(reach, Walker, 0, 0, 0, 2), Is.True);
        }

        /// <summary>Столб 0.5×0.5 на углу четырёх клеток не накрывает центров, но закрывает диагональ через угол.</summary>
        [Test]
        public void CornerPost_ClosesDiagonal()
        {
            var level = Floor(2, 2);
            var before = Reach(level).Graph;
            Assert.That(Node(before, 0, 0).Links.Any(l => l.Diagonal), Is.True);
            Prop(level, "p", "post", 0, 0, ox: 0.5f, oz: 0.5f);
            var graph = Reach(level).Graph;
            Assert.That(graph.Nodes.All(n => n.Prop == null), Is.True);
            Assert.That(Node(graph, 0, 0).Links.Any(l => l.Diagonal && graph.Nodes[l.To].Block.X == 1 && graph.Nodes[l.To].Block.Z == 1),
                Is.False, "диагональ через столб");
            Assert.That(LinkTo(graph, Node(graph, 0, 0), 1, 0).Hurdle, Is.False, "прямые переходы мимо столба свободны");
        }

        /// <summary>Декоративный реквизит, неизвестный тип и карта без каталога на путь не влияют.</summary>
        [Test]
        public void DecorUnknownAndNoCatalog_DoNotBlock()
        {
            var level = Floor(1, 5);
            Prop(level, "b", "bush", 0, 1);
            Prop(level, "x", "unknown", 0, 2);
            var reach = Reach(level);
            Assert.That(reach.Graph.Nodes.All(n => n.Prop == null), Is.True);
            Assert.That(Reaches(reach, Walker, 0, 0, 0, 4), Is.True);

            Prop(level, "f", "fence", 0, 3);
            var noCatalog = new EnemyReach(level, _ => false, () => 0);
            Assert.That(Reaches(noCatalog, Walker, 0, 0, 0, 4), Is.True, "без каталога как раньше");
        }

        /// <summary>Карта без реквизита строится так же, как до него: те же узлы, связи и высоты.</summary>
        [Test]
        public void LevelWithoutProps_GraphUnchanged()
        {
            var level = Floor(5, 5);
            level.SetMany(new List<KeyValuePair<Int3, Block?>> { new KeyValuePair<Int3, Block?>(new Int3(2, 0, 2), Block.Cube()) });
            var plain = NavGraph.Build(level);
            var withCatalog = NavGraph.Build(level, new NavBuildSettings { Props = Catalog });
            Assert.That(withCatalog.Nodes.Count, Is.EqualTo(plain.Nodes.Count));
            Assert.That(withCatalog.LinkCount, Is.EqualTo(plain.LinkCount));
            for (int i = 0; i < plain.Nodes.Count; i++)
            {
                Assert.That(withCatalog.Nodes[i].Surface, Is.EqualTo(plain.Nodes[i].Surface));
                Assert.That(withCatalog.Nodes[i].Links.Count, Is.EqualTo(plain.Nodes[i].Links.Count));
            }
        }

        /// <summary>Прыжок через ограду на границе: навигатор просит прыгнуть на высоту ограды, хотя пол за ней тот же.</summary>
        [Test]
        public void Navigator_JumpsOverBoundaryFence()
        {
            var level = Floor(1, 6);
            Prop(level, "f", "fence", 0, 2, oz: 0.5f);
            var nav = new EnemyNavigator(Reach(level), Jumper);
            var steer = nav.Steer(0.02f, 0.5f, 0f, 2.5f, 0.5f, 0f, 5.5f);
            Assert.That(nav.Result, Is.EqualTo(PathResult.Found));
            Assert.That(steer.Jump, Is.True);
            Assert.That(steer.JumpRise, Is.EqualTo(1f).Within(1e-4f));
        }

        /// <summary>Коробки реквизита: центр — клетка + сдвиг, низ — верх опоры, пятно учитывает поворот.</summary>
        [Test]
        public void PropBoxes_PlaceOnSupport()
        {
            var level = Floor(3, 3);
            level.SetMany(new List<KeyValuePair<Int3, Block?>> { new KeyValuePair<Int3, Block?>(new Int3(1, 0, 1), Block.Cube()) });
            Prop(level, "f", "fence", 1, 1, ox: 0.5f, yaw: 90f, y: 1);
            Prop(level, "b", "bush", 0, 0, yaw: 47f);
            var boxes = PropBoxes.Build(level, Catalog);
            var fence = boxes.Single(b => b.Id == "f");
            Assert.That(fence.Blocking, Is.True);
            Assert.That(fence.Base, Is.EqualTo(1f).Within(1e-4f), "стоит на блоке (1,0,1)");
            Assert.That(fence.CenterX, Is.EqualTo(1.875f).Within(1e-4f), "у края своей клетки изнутри");
            Assert.That(fence.MaxX - fence.MinX, Is.EqualTo(0.25f).Within(1e-4f), "при 90° глубина идёт по X");
            Assert.That(fence.MaxZ - fence.MinZ, Is.EqualTo(1f).Within(1e-4f));
            var bush = boxes.Single(b => b.Id == "b");
            Assert.That(bush.Blocking, Is.False);
            Assert.That(bush.Yaw, Is.EqualTo(45f), "декоративный — шаг 15°");
        }
    }
}
