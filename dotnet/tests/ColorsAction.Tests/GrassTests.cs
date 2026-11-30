using System.Collections.Generic;
using System.Linq;
using ColorsAction.Configs;
using ColorsAction.Level;
using GameCore.Config;
using GameCore.Newtonsoft;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>Густая трава: конфиг Grass.json и раскладка <see cref="GrassLayout"/> (высота к стенам, где травы нет).</summary>
    public class GrassTests
    {
        private static ConfigService Configs() =>
            new ConfigService(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer());

        private static GrassConfig Grass() => Configs().Load<GrassConfig>(GrassConfig.Key);

        private static VoxelLevel Flat(int size, string surface = "grass", ScatterDensity scatter = ScatterDensity.Normal)
        {
            var level = new VoxelLevel();
            for (int x = 0; x < size; x++)
            for (int z = 0; z < size; z++)
                level.Set(new Int3(x, 0, z), Block.Cube().WithSurface(surface).WithScatter(scatter));
            return level;
        }

        [Test]
        public void Config_Loads_WithUserHeights()
        {
            var g = Grass();
            Assert.That(g.Surfaces, Does.Contain("grass"));
            Assert.That(g.HeightOpen, Is.EqualTo(0.25f).Within(1e-4f));
            Assert.That(g.HeightWall, Is.EqualTo(0.6f).Within(1e-4f));
            Assert.That(g.HeightAt(0f), Is.EqualTo(g.HeightWall).Within(1e-4f));
            Assert.That(g.HeightAt(g.WallRadius), Is.EqualTo(g.HeightOpen).Within(1e-4f));
            Assert.That(g.HeightAt(100f), Is.EqualTo(g.HeightOpen).Within(1e-4f));
            Assert.That(g.ShareAt(0f), Is.EqualTo(1f));
            Assert.That(g.ShareAt(g.FarDistance + 1f), Is.EqualTo(0f));
        }

        [Test]
        public void Layout_Deterministic_DensityFollowsScatter_OnlyGrassSurface()
        {
            var g = Grass();
            var a = GrassLayout.Build(Flat(8), g, null, null);
            var b = GrassLayout.Build(Flat(8), g, null, null);
            Assert.That(a.Select(c => (c.X, c.Z, c.Height)), Is.EqualTo(b.Select(c => (c.X, c.Z, c.Height))));
            Assert.That(a.Count, Is.EqualTo(64 * g.Normal).Within(64));
            var dense = GrassLayout.Build(Flat(8, scatter: ScatterDensity.Dense), g, null, null).Count;
            Assert.That(dense, Is.GreaterThan(a.Count));
            Assert.That(GrassLayout.Build(Flat(8, scatter: ScatterDensity.None), g, null, null), Is.Empty);
            Assert.That(GrassLayout.Build(Flat(8, "stone"), g, null, null), Is.Empty);
            Assert.That(a.All(c => c.X >= 0f && c.X <= 8f && c.Z >= 0f && c.Z <= 8f && c.Y == 1f), Is.True, "на верхе блоков");
        }

        [Test]
        public void Layout_TallerNearWall()
        {
            var g = Grass();
            var level = Flat(12);
            // стена вдоль x = 0: блоки на слое над травой
            for (int z = 0; z < 12; z++)
            {
                level.Set(new Int3(0, 1, z), Block.Cube());
                level.Set(new Int3(0, 2, z), Block.Cube());
            }

            var clumps = GrassLayout.Build(level, g, null, null);
            Assert.That(clumps.Any(c => c.Cell.X == 0), Is.False, "под стеной травы нет");
            var near = clumps.Where(c => c.X < 1.5f).Select(c => c.Height).Average();
            var far = clumps.Where(c => c.X > 6f).Select(c => c.Height).Average();
            Assert.That(near, Is.GreaterThan(0.45f));
            Assert.That(far, Is.EqualTo(g.HeightOpen).Within(0.03f));
            Assert.That(clumps.Where(c => c.X > 6f).All(c => float.IsPositiveInfinity(c.WallDistance)), Is.True);
            Assert.That(clumps.Max(c => c.Height), Is.LessThanOrEqualTo(g.HeightWall * (1f + g.HeightJitter) + 1e-4f));
        }

        [Test]
        public void Layout_BlockingPropIsWall_DecorPropIsNot()
        {
            var g = Grass();
            var level = Flat(12);
            var wall = new PropBox("p", "rock", 6f, 6f, 1f, new PropSize(1f, 1f, 1.5f), 0f, true);
            var low = new PropBox("q", "plate", 6f, 6f, 1f, new PropSize(1f, 1f, 1.5f), 0f, false);
            var withWall = GrassLayout.Build(level, g, new[] { wall }, null);
            var withDecor = GrassLayout.Build(level, g, new[] { low }, null);
            float Near(List<GrassClump> list) => list.Where(c => c.X > 6.5f && c.X < 7.5f && c.Z > 5.5f && c.Z < 6.5f).Average(c => c.Height);
            Assert.That(Near(withWall), Is.GreaterThan(Near(withDecor) + 0.1f));
        }

        [Test]
        public void SurfacesJson_KitGrassReplaced_FlowersStay()
        {
            var grass = Configs().LoadTable<SurfaceConfig>(ConfigKeys.Surfaces)["grass"];
            Assert.That(grass.Scatter.Items.Any(i => i.Asset.StartsWith("Nature/Grass_")), Is.False);
            Assert.That(grass.Scatter.Items.Any(i => i.Asset.Contains("Flower")), Is.True);
        }

        [Test]
        public void VerticalSlice_HasGrass()
        {
            var configs = Configs();
            var level = configs.Load<VoxelLevelData>("VoxelLevels/VerticalSlice3").ToLevel();
            var props = PropBoxes.Build(level, configs.LoadTable<PropConfig>(ConfigKeys.Props));
            var clumps = GrassLayout.Build(level, Grass(), props, configs.Load<ScatterConfig>(ConfigKeys.Scatter));
            TestContext.WriteLine($"VerticalSlice3: {clumps.Count} clumps, tall (>0.4) {clumps.Count(c => c.Height > 0.4f)}");
            Assert.That(clumps.Count, Is.GreaterThan(1000));
        }
    }
}
