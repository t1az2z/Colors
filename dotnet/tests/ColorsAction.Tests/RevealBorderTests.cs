using System.Collections.Generic;
using ColorsAction.Configs;
using ColorsAction.Level;
using GameCore.Config;
using GameCore.Newtonsoft;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>
    /// Постоянная граница раскрытой зоны с закрытой: зона и флаг «у границы» в карте этажа (<see cref="SurfaceMap"/>,
    /// канал A — для шейдера Terrain), расстояние растений до чужой зоны (<see cref="RevealBorders"/> — для травы и
    /// россыпи), настройки Reveal.json <c>border</c>.
    /// </summary>
    public class RevealBorderTests
    {
        /// <summary>Поле size×size на высоте 0; зона 1 — x &lt; split, зона 2 — x ≥ split.</summary>
        private static (VoxelLevel level, Dictionary<Column, int> zones) TwoZones(int size, int split)
        {
            var level = new VoxelLevel();
            var zones = new Dictionary<Column, int>();
            for (int x = 0; x < size; x++)
            for (int z = 0; z < size; z++)
            {
                level.Set(new Int3(x, 0, z), Block.Cube().WithSurface("grass"));
                zones[new Column(x, z)] = x < split ? 1 : 2;
            }

            return (level, zones);
        }

        private static SurfaceLayers Layers() => new SurfaceLayers(
            new Dictionary<string, SurfaceConfig> { ["grass"] = new SurfaceConfig { Top = "Surfaces/grass_top" } },
            new[] { "Surfaces/grass_top" });

        [Test]
        public void SurfaceMap_AlphaIsZone_WithFlagNextToOtherZone()
        {
            var (level, zones) = TwoZones(6, 3);
            var map = SurfaceMap.Build(level, 0, Layers(), zones);
            byte A(int x, int z) => map.Pixels[map.IndexOf(x, z) * 4 + 3];
            Assert.That(A(0, 2), Is.EqualTo(1), "далеко от границы — только зона");
            Assert.That(A(1, 2), Is.EqualTo(1));
            Assert.That(A(2, 2), Is.EqualTo(1 | SurfaceMap.NearBorderFlag), "сосед справа — зона 2");
            Assert.That(A(3, 2), Is.EqualTo(2 | SurfaceMap.NearBorderFlag));
            Assert.That(A(4, 2), Is.EqualTo(2));
        }

        [Test]
        public void SurfaceMap_DiagonalNeighbourAndOutsideZonesCount()
        {
            var level = new VoxelLevel();
            for (int x = 0; x < 4; x++)
            for (int z = 0; z < 4; z++)
                level.Set(new Int3(x, 0, z), Block.Cube().WithSurface("grass"));
            var zones = new Dictionary<Column, int> { [new Column(0, 0)] = 1, [new Column(0, 1)] = 1, [new Column(1, 0)] = 1 };
            // (1,1) — вне зон (0): диагональный сосед (0,0) и соседи (0,1)/(1,0) — зона 1
            var map = SurfaceMap.Build(level, 0, Layers(), zones);
            byte A(int x, int z) => map.Pixels[map.IndexOf(x, z) * 4 + 3];
            Assert.That(A(1, 1), Is.EqualTo(SurfaceMap.NearBorderFlag), "вне зон у границы: зона 0 + флаг");
            Assert.That(A(0, 0), Is.EqualTo(1 | SurfaceMap.NearBorderFlag), "через диагональ — тоже граница");
            Assert.That(A(3, 3), Is.EqualTo(0), "вне зон и далеко — 0");
        }

        [Test]
        public void SurfaceMap_NoZones_AlphaStaysZero()
        {
            var (level, _) = TwoZones(4, 2);
            var map = SurfaceMap.Build(level, 0, Layers());
            for (int x = 0; x < 4; x++)
            for (int z = 0; z < 4; z++)
                Assert.That(map.Pixels[map.IndexOf(x, z) * 4 + 3], Is.EqualTo(0));
            var empty = SurfaceMap.Build(level, 0, Layers(), new Dictionary<Column, int>());
            Assert.That(empty.Pixels[empty.IndexOf(1, 1) * 4 + 3], Is.EqualTo(0), "карта без зон (AllOpen) — как раньше");
        }

        [Test]
        public void Borders_DistanceToOtherZoneEdge()
        {
            var (level, zones) = TwoZones(8, 4);
            var borders = new RevealBorders(level, zones, 2.5f);
            var cell = new Int3(3, 0, 4);
            var b = borders.At(cell, 3.5f, 4.5f);
            Assert.That(b.Zone, Is.EqualTo(2));
            Assert.That(b.Distance, Is.EqualTo(0.5f).Within(1e-4), "до края клетки x = 4");
            Assert.That(borders.At(cell, 3.9f, 4.5f).Distance, Is.EqualTo(0.1f).Within(1e-4));
            var near = borders.At(new Int3(2, 0, 4), 2.2f, 4.5f);
            Assert.That(near.Zone, Is.EqualTo(2));
            Assert.That(near.Distance, Is.EqualTo(1.8f).Within(1e-4));
            Assert.That(borders.At(new Int3(1, 0, 4), 1.2f, 4.5f).IsNone, Is.True, "2.8 м — дальше range, границы нет");
            var other = borders.At(new Int3(5, 0, 4), 5.5f, 4.5f);
            Assert.That(other.Zone, Is.EqualTo(1), "с другой стороны — зона 1");
            Assert.That(other.Distance, Is.EqualTo(1.5f).Within(1e-4));
        }

        [Test]
        public void Borders_WallOrDropBetweenZones_IsNotABorder()
        {
            var (level, zones) = TwoZones(8, 4);
            // зона 2 поднята на 1 блок — стена между зонами
            for (int x = 4; x < 8; x++)
            for (int z = 0; z < 8; z++)
                level.Set(new Int3(x, 1, z), Block.Cube().WithSurface("grass"));
            var borders = new RevealBorders(level, zones, 2.5f);
            Assert.That(borders.At(new Int3(3, 0, 4), 3.9f, 4.5f).IsNone, Is.True, "низ у стены: граница по ребру");
            Assert.That(borders.At(new Int3(4, 1, 4), 4.1f, 4.5f).IsNone, Is.True, "верх над обрывом: граница по ребру");
        }

        [Test]
        public void Borders_NoZones_None()
        {
            var (level, _) = TwoZones(4, 2);
            Assert.That(new RevealBorders(level, null, 2f).At(new Int3(1, 0, 1), 1.9f, 1.5f).IsNone, Is.True);
            Assert.That(new RevealBorders(level, new Dictionary<Column, int>(), 2f).Active, Is.False);
            Assert.That(RevealBorder.None.Packed, Is.EqualTo((0f, 0f)), "для шейдера: x = 0 — границы нет");
            Assert.That(new RevealBorder(0, 1.25f).Packed, Is.EqualTo((1f, 1.25f)), "зона 0 (вне зон) — x = 1");
        }

        [Test]
        public void Borders_GrassLayoutClumps_ThinTowardBorder()
        {
            // Детерминированно: у каждого пучка травы рядом с границей — расстояние меньше ширины, вдали — нет границы.
            var (level, zones) = TwoZones(10, 5);
            var grass = new GrassConfig { Surfaces = new List<string> { "grass" } };
            var clumps = GrassLayout.Build(level, grass, null, new ScatterConfig());
            Assert.That(clumps, Is.Not.Empty);
            var borders = new RevealBorders(level, zones, 2f);
            foreach (var c in clumps)
            {
                var b = borders.At(c.Cell, c.X, c.Z);
                var edge = c.X < 5 ? 5f - c.X : c.X - 5f;
                if (edge <= 2f - 1e-3f)
                {
                    Assert.That(b.IsNone, Is.False, $"пучок {c.X:0.00} у границы");
                    Assert.That(b.Distance, Is.EqualTo(edge).Within(1e-3));
                }
                else
                    Assert.That(b.IsNone, Is.True, $"пучок {c.X:0.00} далеко от границы");
            }
        }

        [Test]
        public void RevealConfig_BorderLoadsAndClamps()
        {
            var configs = new ConfigService(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer());
            var border = configs.Load<RevealConfig>(RevealConfig.Key).Border;
            Assert.That(border.Width, Is.InRange(0.5f, 1.5f), "шейдер смотрит только 8 соседей");
            Assert.That(border.Inset, Is.InRange(0.5f, 0.95f));
            Assert.That(border.PlantWidth, Is.GreaterThan(0f));

            var c = new RevealConfig { Border = new RevealBorderConfig { Width = 5f, Inset = 0.1f } };
            c.OnConfigLoaded();
            Assert.That(c.Border.Width, Is.EqualTo(1.5f));
            Assert.That(c.Border.Inset, Is.EqualTo(0.5f));
        }
    }
}
