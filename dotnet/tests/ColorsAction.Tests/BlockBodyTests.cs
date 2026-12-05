using System.Collections.Generic;
using System.Linq;
using ColorsAction.Configs;
using ColorsAction.Level;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>
    /// Формат 5: материал тела блока (<see cref="Block.Body"/>) отдельно от поверхности верха — трава на камне с каменными
    /// боками. Строка блока, перевод файлов 3–4 (<see cref="VoxelLevelData.InheritBodies"/>), слои шейдера.
    /// </summary>
    public class BlockBodyTests
    {
        private static readonly string[] Keys =
            { "Surfaces/grass_top", "Surfaces/dirt_side", "Surfaces/dirt_top", "Surfaces/stone_top", "Surfaces/stone_side" };

        private static SurfaceLayers Layers() => new SurfaceLayers(new Dictionary<string, SurfaceConfig>
        {
            ["grass"] = new SurfaceConfig { Top = "Surfaces/grass_top", Side = "Surfaces/dirt_side" },
            ["stone"] = new SurfaceConfig { Top = "Surfaces/stone_top", Side = "Surfaces/stone_side" }
        }, Keys);

        [Test]
        public void BlockString_Body_IsField9_RoundTrips()
        {
            var b = new Block(BlockShape.Full, 0, null, "grass", ScatterDensity.Normal, "stone");
            var text = VoxelLevelData.FormatBlock(new Int3(1, 0, 2), b);
            Assert.That(text, Is.EqualTo("1,0,2,F,0,,grass,,stone"), "россыпь «обычно» — пустое поле перед телом");
            Assert.That(VoxelLevelData.ParseBlock(text).Value, Is.EqualTo(b));

            var dense = b.WithScatter(ScatterDensity.Dense);
            Assert.That(VoxelLevelData.FormatBlock(new Int3(1, 0, 2), dense), Is.EqualTo("1,0,2,F,0,,grass,2,stone"));
            var onlyBody = Block.Cube().WithBody("stone");
            Assert.That(VoxelLevelData.FormatBlock(new Int3(0, 0, 0), onlyBody), Is.EqualTo("0,0,0,F,0,,,,stone"));
            Assert.That(VoxelLevelData.FormatBlock(new Int3(0, 0, 0), b.WithBody(null)), Is.EqualTo("0,0,0,F,0,,grass"), "без тела — как в формате 4");
        }

        [Test]
        public void Block_WithX_KeepsBody()
        {
            var b = new Block(BlockShape.Slope, 1, "red", "grass", ScatterDensity.Dense, "stone");
            Assert.That(b.WithSurface("dirt").Body, Is.EqualTo("stone"));
            Assert.That(b.WithColor(null).Body, Is.EqualTo("stone"));
            Assert.That(b.WithRotation(2).Body, Is.EqualTo("stone"));
            Assert.That(b.WithScatter(ScatterDensity.None).Body, Is.EqualTo("stone"));
            Assert.That(b, Is.Not.EqualTo(b.WithBody("dirt")), "тело входит в равенство блоков");
        }

        [Test]
        public void OldFormat_TopBlockOverOtherSurface_GetsItAsBody()
        {
            var data = new VoxelLevelData
            {
                Format = 4,
                Blocks = new List<string>
                {
                    "0,0,0,F,0,,stone", "0,1,0,F,0,,stone", "0,2,0,F,0,,grass", // трава на камне → тело камень
                    "1,0,0,F,0,,stone", "1,1,0,F,0,,stone",                     // камень на камне — без тела
                    "2,0,0,F,0,,grass",                                         // одна трава — без тела
                    "3,0,0,F,0", "3,1,0,F,0,,grass",                            // трава на грейбоксе — без тела
                    "4,0,0,F,0,,dirt", "4,1,0,F,0,,grass,,stone"                // тело из файла не трогается
                }
            };
            var level = data.ToLevel();
            Body(level, 0, 2, 0, "stone");
            Body(level, 0, 1, 0, null);
            Body(level, 1, 1, 0, null);
            Body(level, 2, 0, 0, null);
            Body(level, 3, 1, 0, null);
            Body(level, 4, 1, 0, "stone");

            var saved = VoxelLevelData.From(level);
            Assert.That(saved.Format, Is.EqualTo(VoxelLevelData.CurrentFormat));
            Assert.That(saved.Blocks, Does.Contain("0,2,0,F,0,,grass,,stone"));
        }

        [Test]
        public void CurrentFormat_DoesNotInheritBodies()
        {
            var data = new VoxelLevelData { Format = VoxelLevelData.CurrentFormat, Blocks = new List<string> { "0,0,0,F,0,,stone", "0,1,0,F,0,,grass" } };
            Body(data.ToLevel(), 0, 1, 0, null);
        }

        [Test]
        public void Layers_CoverTop_BodySides()
        {
            var layers = Layers();
            var grassOnStone = Block.Cube().WithSurface("grass").WithBody("stone");
            Assert.That(layers.Of(grassOnStone).Top, Is.EqualTo(1), "верх — трава");
            Assert.That(layers.Of(grassOnStone).Side, Is.EqualTo(5), "бока — камень, не земля");
            var grass = Block.Cube().WithSurface("grass");
            Assert.That(layers.Of(grass).Side, Is.EqualTo(2), "без тела — бока поверхности (земля у травы)");
            var stoneBody = Block.Cube().WithBody("stone");
            Assert.That((layers.Of(stoneBody).Top, layers.Of(stoneBody).Side), Is.EqualTo((4, 5)), "без верха — блок целиком из тела");

            var level = new VoxelLevel();
            level.Set(new Int3(0, 0, 0), stoneBody);
            Assert.That(layers.AnyPainted(level), Is.True);
        }

        [Test]
        public void VerticalSlice3_GrassOverStone_HasStoneBody()
        {
            var level = new GameCore.Config.ConfigService(new GameCore.Config.FileConfigSource(TestPaths.ConfigsRoot()),
                new GameCore.Newtonsoft.NewtonsoftConfigSerializer()).Load<VoxelLevelData>("VoxelLevels/VerticalSlice3").ToLevel();
            var grassOnStone = level.Blocks.Where(kv => kv.Value.Surface == "grass" && level.TryGet(kv.Key.Below, out var below) && below.Surface == "stone").ToList();
            Assert.That(grassOnStone, Is.Not.Empty);
            Assert.That(grassOnStone.All(kv => kv.Value.Body == "stone"), Is.True);
        }

        private static void Body(VoxelLevel level, int x, int y, int z, string expected)
        {
            Assert.That(level.TryGet(new Int3(x, y, z), out var b), Is.True);
            Assert.That(b.Body, Is.EqualTo(expected), $"{x},{y},{z}");
        }
    }
}
