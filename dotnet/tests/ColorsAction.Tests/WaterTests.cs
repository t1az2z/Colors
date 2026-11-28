using ColorsAction.Configs;
using ColorsAction.Level;
using GameCore.Config;
using GameCore.Newtonsoft;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>Вода вокруг уровня: Water.json читается, вода не топит на суше и смерть от падения только приближает.</summary>
    public class WaterTests
    {
        private static WaterConfig Load()
        {
            var configs = new ConfigService(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer());
            return configs.Load<WaterConfig>(WaterConfig.Key);
        }

        [Test]
        public void WaterJson_Loads_SurfaceBelowLowestFloor()
        {
            var water = Load();
            Assert.That(water.Enabled, Is.True);
            // Верх самых нижних блоков — дно + 1: он должен оставаться сушей.
            Assert.That(water.SurfaceAboveBottom, Is.LessThan(1f));
            Assert.That(water.Extent, Is.GreaterThan(0f));
        }

        [Test]
        public void Layout_CoversLevelWithMargin_AndDrownsBelowSurface()
        {
            var config = new WaterConfig { SurfaceAboveBottom = 0.35f, DrownDepth = 0.9f, Extent = 50f };
            var layout = WaterLayout.Build(config, 0f, 2f, 40f, 30f, -1f);
            Assert.That(layout.Surface, Is.EqualTo(-0.65f).Within(1e-4));
            Assert.That(layout.MinX, Is.EqualTo(-50f));
            Assert.That(layout.MinZ, Is.EqualTo(-48f));
            Assert.That(layout.MaxX, Is.EqualTo(90f));
            Assert.That(layout.MaxZ, Is.EqualTo(80f));
            Assert.That(layout.DrownHeight, Is.EqualTo(-1.55f).Within(1e-4));
        }

        [Test]
        public void KillHeight_WaterOnlyRaisesIt_NeverAboveLowestFloor()
        {
            var config = Load();
            const float bottom = 0f;
            var layout = WaterLayout.Build(config, 0f, 0f, 10f, 10f, bottom);
            var fall = LevelEdgeWalls.KillHeight(bottom);
            var kill = WaterLayout.KillHeight(fall, layout);
            Assert.That(kill, Is.GreaterThanOrEqualTo(fall));
            Assert.That(kill, Is.LessThan(bottom + 1f), "игрок на самых нижних блоках не тонет");
        }

        [Test]
        public void Shore_DistanceGrowsAwayFromLand_AndCapsInOpenWater()
        {
            // Карта 4×4, суша — только клетка (1, 1): мир [1, 2] × [1, 2].
            var shore = WaterShore.Build(0f, 0f, 4, 4, (x, z) => x == 1 && z == 1, maxDistance: 3f);
            Assert.That(shore.DistanceAt(1.5f, 1.5f), Is.EqualTo(0f), "на суше");
            Assert.That(shore.DistanceAt(2.6f, 1.5f), Is.EqualTo(0.5f).Within(0.15f), "полметра от края клетки");
            Assert.That(shore.DistanceAt(3.9f, 1.5f), Is.GreaterThan(shore.DistanceAt(2.6f, 1.5f)));
            Assert.That(shore.DistanceAt(-50f, -50f), Is.EqualTo(3f), "за полем — открытая вода");
            Assert.That(shore.OriginX, Is.EqualTo(-3f), "поле с запасом maxDistance вокруг карты");
        }

        [Test]
        public void Shore_LargeMap_TextureSizeIsCapped()
        {
            var shore = WaterShore.Build(0f, 0f, 600, 300, (x, z) => false, maxDistance: 8f, texelsPerCell: 4, maxTexels: 1024);
            Assert.That(shore.Width, Is.LessThanOrEqualTo(1024));
            Assert.That(shore.Length, Is.LessThanOrEqualTo(1024));
            Assert.That(shore.DistanceAt(100f, 100f), Is.EqualTo(8f), "без суши везде открытая вода");
        }
    }
}
