using System.Collections.Generic;
using System.Linq;
using ColorsAction.Configs;
using ColorsAction.Level;
using GameCore.Config;
using GameCore.Newtonsoft;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>Осыпь у краёв раскрытых блоков (<see cref="EdgeRubble"/>, Reveal.json <c>edges.rubble</c>).</summary>
    public class EdgeRubbleTests
    {
        private static ConfigService Configs() =>
            new ConfigService(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer());

        private static RevealRubbleConfig Rule(float wall, float inner, float outer)
        {
            var c = new RevealRubbleConfig { WallFoot = wall, InnerCorner = inner, OuterCorner = outer };
            c.Normalize();
            return c;
        }

        /// <summary>Пол 6×6 (верх y = 1), крашеный травой; <paramref name="raised"/> — столбцы со вторым блоком.</summary>
        private static VoxelLevel Floor(string surface = "grass", params (int x, int z)[] raised)
        {
            var level = new VoxelLevel();
            for (int x = 0; x < 6; x++)
            for (int z = 0; z < 6; z++)
                level.Set(new Int3(x, 0, z), surface == null ? Block.Cube() : Block.Cube().WithSurface(surface));
            foreach (var (x, z) in raised)
                level.Set(new Int3(x, 1, z), Block.Cube().WithSurface(surface));
            return level;
        }

        [Test]
        public void FlatFloor_NoRubble()
        {
            Assert.That(EdgeRubble.Build(Floor(), null, null, Rule(2f, 2f, 2f)), Is.Empty);
        }

        [Test]
        public void WallFoot_StonesOnFloorNextToWall_WithinInset()
        {
            // стена — столбец x = 3 по всей длине
            var raised = Enumerable.Range(0, 6).Select(z => (3, z)).ToArray();
            var rule = Rule(1f, 0f, 0f);
            var list = EdgeRubble.Build(Floor("grass", raised), null, null, rule);
            Assert.That(list, Is.Not.Empty);
            foreach (var r in list)
            {
                Assert.That(r.Y, Is.EqualTo(1f), "лежат на полу, у подножия");
                var toWall = r.Cell.X == 2 ? 3f - r.X : r.X - 4f;
                Assert.That(r.Cell.X == 2 || r.Cell.X == 4, $"только у стены: {r.Cell}");
                Assert.That(toWall, Is.InRange(0f, rule.Inset + 1e-4f), "у самой стены");
                Assert.That(r.Scale, Is.InRange(rule.MinScale, rule.MaxScale));
                Assert.That(rule.Assets, Does.Contain(r.Asset));
            }
        }

        [Test]
        public void Deterministic_SameLevelSameRubble()
        {
            var raised = new[] { (2, 2), (2, 3), (3, 2) };
            var a = EdgeRubble.Build(Floor("grass", raised), null, null, Rule(0.5f, 0.9f, 0.7f));
            var b = EdgeRubble.Build(Floor("grass", raised), null, null, Rule(0.5f, 0.9f, 0.7f));
            Assert.That(b.Select(r => (r.Asset, r.X, r.Z, r.Yaw, r.Scale)), Is.EqualTo(a.Select(r => (r.Asset, r.X, r.Z, r.Yaw, r.Scale))));
        }

        [Test]
        public void InnerCorner_GetsStonesInTheCorner()
        {
            // уступ в форме «Г»: (2,2) (2,3) (3,2) — клетка (3,3) — внутренний угол (стены по −x и −z)
            var list = EdgeRubble.Build(Floor("grass", (2, 2), (2, 3), (3, 2)), null, null, Rule(0f, 2f, 0f));
            var inCorner = list.Where(r => r.Cell.X == 3 && r.Cell.Z == 3).ToList();
            Assert.That(inCorner, Has.Count.EqualTo(2));
            foreach (var r in inCorner)
                Assert.That(r.X - 3f < 0.5f && r.Z - 3f < 0.5f, "в углу у двух стен");
        }

        [Test]
        public void LedgeCornerFoot_GetsStones()
        {
            // одиночный уступ (2,2): у подножия угла — клетки по диагонали
            var list = EdgeRubble.Build(Floor("grass", (2, 2)), null, null, Rule(0f, 0f, 1f));
            var cells = list.Select(r => (r.Cell.X, r.Cell.Z)).Distinct().OrderBy(c => c).ToList();
            Assert.That(cells, Is.EqualTo(new[] { (1, 1), (1, 3), (3, 1), (3, 3) }));
            foreach (var r in list)
            {
                var cornerX = r.Cell.X < 2 ? r.Cell.X + 1f : r.Cell.X;
                var cornerZ = r.Cell.Z < 2 ? r.Cell.Z + 1f : r.Cell.Z;
                Assert.That(System.Math.Abs(r.X - cornerX) < 0.5f && System.Math.Abs(r.Z - cornerZ) < 0.5f, "у угла уступа");
            }
        }

        [Test]
        public void GreyboxOrCoveredTop_NoRubble()
        {
            Assert.That(EdgeRubble.Build(Floor(null, (2, 2)), null, null, Rule(2f, 2f, 2f)), Is.Empty, "грейбокс без раскраски");
            var level = Floor("grass", (2, 2));
            for (int x = 0; x < 6; x++)
            for (int z = 0; z < 6; z++)
                if (!(x == 2 && z == 2))
                    level.Set(new Int3(x, 1, z), Block.Cube());
            level.Set(new Int3(2, 2, 2), Block.Cube());
            Assert.That(EdgeRubble.Build(level, null, null, Rule(2f, 2f, 2f)), Is.Empty, "верх закрыт — класть некуда");
        }

        [Test]
        public void ObjectClearing_NoRubbleAroundBonfire()
        {
            var level = Floor("grass", (2, 2));
            level.PutObject(new LevelObject { Id = "b", Kind = LevelObjectKind.Bonfire, Cell = new Int3(3, 1, 3) });
            var scatter = new ScatterConfig { Clearance = new Dictionary<string, float> { ["Bonfire"] = 1.2f } };
            var list = EdgeRubble.Build(level, null, scatter, Rule(1f, 1f, 1f));
            var r = scatter.ClearanceOf(LevelObjectKind.Bonfire);
            Assert.That(r, Is.GreaterThan(0f));
            Assert.That(list.Where(i => (i.X - 3.5f) * (i.X - 3.5f) + (i.Z - 3.5f) * (i.Z - 3.5f) < r * r), Is.Empty);
        }

        [Test]
        public void Config_RealRubble_FiveAssetsNoDuplicates_Moderate()
        {
            var rubble = Configs().Load<RevealConfig>(RevealConfig.Key).Edges.Rubble;
            Assert.That(rubble.Assets, Is.EquivalentTo(RevealRubbleConfig.DefaultAssets), "без повторов после чтения JSON");
            Assert.That(rubble.WallFoot, Is.InRange(0.1f, 1f), "у стены — редко, не забор из камней");
            Assert.That(rubble.InnerCorner, Is.GreaterThan(rubble.WallFoot), "в углах — гуще");
            Assert.That(rubble.MaxScale, Is.LessThanOrEqualTo(1.5f), "мелкие камни");
        }

        [Test]
        public void Config_Normalize_DefaultsAndClamps()
        {
            var c = new RevealConfig { Edges = new RevealEdgesConfig { Bevel = 1f, Rubble = new RevealRubbleConfig { WallFoot = -1f, Inset = 5f, MinScale = 2f, MaxScale = 1f } } };
            c.OnConfigLoaded();
            Assert.That(c.Edges.Bevel, Is.EqualTo(EdgeBevel.MaxSize));
            Assert.That(c.Edges.Rubble.WallFoot, Is.EqualTo(0f));
            Assert.That(c.Edges.Rubble.Inset, Is.LessThanOrEqualTo(0.45f));
            Assert.That(c.Edges.Rubble.MaxScale, Is.GreaterThanOrEqualTo(c.Edges.Rubble.MinScale));
            Assert.That(c.Edges.Rubble.Assets, Has.Count.EqualTo(RevealRubbleConfig.DefaultAssets.Length));
        }
    }
}
