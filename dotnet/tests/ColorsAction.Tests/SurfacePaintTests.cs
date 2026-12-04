using System.Collections.Generic;
using System.IO;
using System.Linq;
using ColorsAction.Configs;
using ColorsAction.Level;
using GameCore.Config;
using GameCore.Newtonsoft;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>
    /// Раскраска в игре: слои поверхностей для шейдера (<see cref="SurfaceLayers"/>), карта поверхностей этажа
    /// (<see cref="SurfaceMap"/>), раскладка россыпи (<see cref="ScatterLayout"/>), каталог Scatter.json,
    /// тестовая карта VoxelLevels/PaintTest и массив текстур Resources/Surfaces.
    /// </summary>
    public class SurfacePaintTests
    {
        private static ConfigService Configs() =>
            new ConfigService(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer());

        private static IReadOnlyDictionary<string, SurfaceConfig> Surfaces() => Configs().LoadTable<SurfaceConfig>(ConfigKeys.Surfaces);

        private static readonly string[] Keys =
            { "Surfaces/grass_top", "Surfaces/dirt_side", "Surfaces/dirt_top", "Surfaces/stone_top", "Surfaces/stone_side", "Surfaces/sand_top", "Surfaces/sand_side" };

        /// <summary>Каталог под <see cref="Keys"/> — номера слоёв не зависят от настоящих текстур в массиве.</summary>
        private static Dictionary<string, SurfaceConfig> Catalog() => new Dictionary<string, SurfaceConfig>
        {
            ["grass"] = new SurfaceConfig { Top = "Surfaces/grass_top", Side = "Surfaces/dirt_side" },
            ["dirt"] = new SurfaceConfig { Top = "Surfaces/dirt_top", Side = "Surfaces/dirt_side" },
            ["stone"] = new SurfaceConfig { Top = "Surfaces/stone_top", Side = "Surfaces/stone_side" },
            ["sand"] = new SurfaceConfig { Top = "Surfaces/sand_top", Side = "Surfaces/sand_side" }
        };

        private static VoxelLevel Flat(int size, string surface, ScatterDensity scatter = ScatterDensity.Normal)
        {
            var level = new VoxelLevel();
            for (int x = 0; x < size; x++)
            for (int z = 0; z < size; z++)
                level.Set(new Int3(x, 0, z), Block.Cube().WithSurface(surface).WithScatter(scatter));
            return level;
        }

        // ------------------------------------------------------------------ слои

        [Test]
        public void Layers_FollowArrayOrder_SideFallsBackToTop_UnknownIsGrey()
        {
            var catalog = new Dictionary<string, SurfaceConfig>
            {
                ["grass"] = new SurfaceConfig { Top = "Surfaces/grass_top", Side = "Surfaces/dirt_side" },
                ["mud"] = new SurfaceConfig { Top = "Surfaces/dirt_top" },
                ["lava"] = new SurfaceConfig { Top = "Surfaces/lava_top" }
            };
            var layers = new SurfaceLayers(catalog, Keys);
            Assert.That(layers.Of("grass").Top, Is.EqualTo(1));
            Assert.That(layers.Of("grass").Side, Is.EqualTo(2));
            Assert.That(layers.Of("mud").Top, Is.EqualTo(3));
            Assert.That(layers.Of("mud").Side, Is.EqualTo(3), "без side — бока как верх");
            Assert.That(layers.Of("lava").Top, Is.EqualTo(SurfaceLayers.Grey), "нет текстуры в массиве — грейбокс");
            Assert.That(layers.Missing, Has.Count.EqualTo(1).And.Some.Contains("lava"));
            Assert.That(layers.Of(null).Top, Is.EqualTo(SurfaceLayers.Grey));
            Assert.That(layers.Of("unknown").Side, Is.EqualTo(SurfaceLayers.Grey));
        }

        [Test]
        public void Layers_RealCatalog_AllKeysPacked()
        {
            var root = Path.GetDirectoryName(Path.GetDirectoryName(TestPaths.ConfigsRoot()))!;
            var keysFile = Path.Combine(root, "Game", "Resources", "Surfaces", "SurfaceArrayKeys.json");
            Assert.That(File.Exists(keysFile), Is.True, "python Tools/Art/make_surface_textures.py");
            var keys = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(keysFile))["keys"]!.ToObject<string[]>();
            var layers = new SurfaceLayers(Surfaces(), keys);
            Assert.That(layers.Missing, Is.Empty, "у каждой поверхности каталога есть текстура в массиве");
            Assert.That(File.Exists(Path.Combine(root, "Game", "Resources", "Surfaces", "SurfaceArray.png")), Is.True);
        }

        [Test]
        public void Look_ByTopLayer_VariantResolved_SidesHaveNone()
        {
            var catalog = new Dictionary<string, SurfaceConfig>
            {
                ["stone"] = new SurfaceConfig
                {
                    Top = "Surfaces/stone_top", Side = "Surfaces/stone_side",
                    Look = new SurfaceLook { Size = 4, Rotate = true, Stochastic = true, Variant = "Surfaces/dirt_top", Hue = 0.02f }
                },
                ["grass"] = new SurfaceConfig
                {
                    Top = "Surfaces/grass_top", Side = "Surfaces/dirt_side",
                    Look = new SurfaceLook { Stochastic = true, Variant = "Surfaces/moss_top" }
                }
            };
            var layers = new SurfaceLayers(catalog, Keys);
            var stone = layers.Look(layers.Of("stone").Top);
            Assert.That(stone.Size, Is.EqualTo(4f));
            Assert.That(stone.Variant, Is.EqualTo(3), "вариант — слой его ключа в массиве");
            Assert.That(stone.Flags, Is.EqualTo(SurfaceLayers.LayerLook.FlagRotate), "у плитки стохастики нет");
            Assert.That(layers.Look(layers.Of("stone").Side).None, Is.True, "у бока вида нет");
            var grass = layers.Look(layers.Of("grass").Top);
            Assert.That(grass.Flags, Is.EqualTo(SurfaceLayers.LayerLook.FlagStochastic));
            Assert.That(grass.Variant, Is.EqualTo(SurfaceLayers.Grey));
            Assert.That(layers.Missing, Has.Some.Contains("moss_top"), "нет варианта в массиве — предупреждение");
            Assert.That(layers.Look(SurfaceLayers.Grey).None, Is.True);
        }

        [Test]
        public void Look_RealCatalog_PlatesAreWholeMetres()
        {
            foreach (var kv in Surfaces())
            {
                var look = kv.Value.Look;
                if (look?.Rotate == true)
                    Assert.That(look.Size, Is.EqualTo((float)System.Math.Round(look.Size)), $"{kv.Key}: плитка — целое число плит по 1 м");
            }
        }

        [Test]
        public void Layers_AnyPainted()
        {
            var layers = new SurfaceLayers(Catalog(), Keys);
            Assert.That(layers.AnyPainted(Flat(2, null)), Is.False);
            Assert.That(layers.AnyPainted(Flat(2, "grass")), Is.True);
        }

        // ------------------------------------------------------------------ карта этажа

        [Test]
        public void Map_TopmostBlockPerColumn_WithBorder()
        {
            var level = Flat(3, "grass");
            level.Set(new Int3(1, 1, 1), Block.Cube().WithSurface("stone"));
            level.Set(new Int3(2, 0, 2), Block.Cube()); // не покрашен
            var layers = new SurfaceLayers(Catalog(), Keys);
            var map = SurfaceMap.Build(level, 0, layers);
            Assert.That((map.MinX, map.MinZ, map.Width, map.Height), Is.EqualTo((-1, -1, 5, 5)), "рамка в 1 пиксель");

            byte[] Px(int x, int z) => map.Pixels.Skip(map.IndexOf(x, z) * 4).Take(4).ToArray();
            Assert.That(Px(0, 0), Is.EqualTo(new byte[] { 1, 4, 255, 0 }), "трава, верх 1 м = 4 четверти");
            Assert.That(Px(1, 1), Is.EqualTo(new byte[] { 4, 8, 255, 0 }), "верхний блок столбца — камень на высоте 2");
            Assert.That(Px(2, 2)[0], Is.EqualTo(0), "непокрашенный — грейбокс");
            Assert.That(Px(-1, -1)[2], Is.EqualTo(0), "рамка пустая");
        }

        [Test]
        public void Map_HalfBlockHeight_AndFloorsSeparate()
        {
            var level = new VoxelLevel();
            level.Set(new Int3(0, 0, 0), new Block(BlockShape.Half, 0, null, "sand"));
            level.AddFloor("Этаж 1", 5);
            level.Set(new Int3(0, 5, 0), Block.Cube().WithSurface("grass"));
            var layers = new SurfaceLayers(Catalog(), Keys);
            var f0 = SurfaceMap.Build(level, 0, layers);
            var f1 = SurfaceMap.Build(level, 1, layers);
            Assert.That(f0.Pixels[f0.IndexOf(0, 0) * 4 + 1], Is.EqualTo(2), "полублок: 0.5 м");
            Assert.That(f0.Pixels[f0.IndexOf(0, 0) * 4], Is.EqualTo(6), "песок");
            Assert.That(f1.Pixels[f1.IndexOf(0, 0) * 4], Is.EqualTo(1), "трава этажа 1 только в его карте");
            Assert.That(SurfaceMap.HeightCode(70f), Is.EqualTo((byte)(280 & 255)), "по модулю 256");
        }

        // ------------------------------------------------------------------ россыпь

        private static ScatterConfig Scatter() => Configs().Load<ScatterConfig>(ConfigKeys.Scatter);

        [Test]
        public void Scatter_Deterministic_OnlyWithRule()
        {
            var level = Flat(8, "grass");
            var a = ScatterLayout.Build(level, Surfaces(), null, Scatter());
            var b = ScatterLayout.Build(level, Surfaces(), null, Scatter());
            Assert.That(a.Count, Is.GreaterThan(0));
            Assert.That(a.Select(i => (i.Asset, i.X, i.Z, i.Yaw, i.Scale)), Is.EqualTo(b.Select(i => (i.Asset, i.X, i.Z, i.Yaw, i.Scale))));
            Assert.That(ScatterLayout.Build(Flat(8, "dirt"), Surfaces(), null, Scatter()), Is.Empty, "у земли нет правила");
            Assert.That(ScatterLayout.Build(Flat(8, null), Surfaces(), null, Scatter()), Is.Empty, "непокрашенное");
            Assert.That(a.All(i => i.Y == 1f), Is.True, "на верху блока");
            Assert.That(a.All(i => i.Asset.StartsWith("Nature/")), Is.True, "трава кита природы");
            Assert.That(a.All(i => i.Scale > 0.1f && i.Scale < 0.5f), Is.True, "масштаб штуки из каталога (модели кита крупные)");
        }

        [Test]
        public void Scatter_DensityControlsCount()
        {
            var normal = ScatterLayout.Build(Flat(16, "grass"), Surfaces(), null, Scatter()).Count;
            var dense = ScatterLayout.Build(Flat(16, "grass", ScatterDensity.Dense), Surfaces(), null, Scatter()).Count;
            var none = ScatterLayout.Build(Flat(16, "grass", ScatterDensity.None), Surfaces(), null, Scatter()).Count;
            var rule = Surfaces()["grass"].Scatter;
            Assert.That(normal / 256f, Is.EqualTo(rule.Normal).Within(0.25f), "в среднем normal штук на клетку");
            Assert.That(dense / 256f, Is.EqualTo(rule.Dense).Within(0.25f));
            Assert.That(none, Is.Zero);
        }

        [Test]
        public void Scatter_NotUnderBlockAbove_NotOnDecor_InsideCellMargin()
        {
            var level = Flat(4, "grass", ScatterDensity.Dense);
            level.Set(new Int3(1, 1, 1), Block.Cube());
            var items = ScatterLayout.Build(level, Surfaces(), null, Scatter());
            Assert.That(items.Any(i => i.Cell == new Int3(1, 0, 1)), Is.False, "накрыт блоком");
            Assert.That(items.All(i => i.X - i.Cell.X >= 0.1f - 1e-4f && i.X - i.Cell.X <= 0.9f + 1e-4f), Is.True, "отступ от края");
        }

        [Test]
        public void Scatter_NoneUnderDrawBridgeDeck()
        {
            // Мост по +X с якорем (12, 1, 2): клетки x 4..11, z 2..4 на высоте верха пола.
            var level = Flat(16, "grass", ScatterDensity.Dense);
            level.PutObject(new LevelObject { Id = "drawbridge_1", Kind = LevelObjectKind.DrawBridge, Cell = new Int3(12, 1, 2), Height = 4 });
            var items = ScatterLayout.Build(level, Surfaces(), null, Scatter());
            Assert.That(items.Any(i => i.X >= 4f && i.X <= 12f && i.Z >= 2f && i.Z <= 5f), Is.False, "сквозь доски не растёт");
            Assert.That(items.Any(i => i.X < 2f && i.Z >= 2f && i.Z <= 5f), Is.True, "дальше от моста — как было");
        }

        [Test]
        public void Scatter_ClearedAroundObjects_AndUnderProps()
        {
            var level = Flat(12, "grass", ScatterDensity.Dense);
            level.PutObject(new LevelObject { Id = "bonfire_1", Kind = LevelObjectKind.Bonfire, Cell = new Int3(3, 1, 3) });
            level.PutObject(new LevelObject { Id = "enemy_1", Kind = LevelObjectKind.EnemySpawn, Cell = new Int3(9, 1, 3) });
            level.PutProp(new LevelProp { Id = "rock_big_1", Type = "rock_big", Cell = new Int3(8, 1, 8) });
            var propCatalog = Configs().LoadTable<PropConfig>(ConfigKeys.Props);
            var props = PropBoxes.Build(level, propCatalog);
            var config = Scatter();
            var items = ScatterLayout.Build(level, Surfaces(), props, config);
            var r = config.ClearanceOf(LevelObjectKind.Bonfire);
            Assert.That(r, Is.GreaterThan(1f));
            Assert.That(items.Any(i => Dist(i, 3.5f, 3.5f) < r), Is.False, "у костра чисто");
            Assert.That(items.Any(i => Dist(i, 9.5f, 3.5f) < 0.8f), Is.True, "у врага расчистки нет");
            var box = props[0];
            Assert.That(items.Any(i => i.X > box.MinX && i.X < box.MaxX && i.Z > box.MinZ && i.Z < box.MaxZ), Is.False, "под камнем пусто");
        }

        private static float Dist(ScatterInstance i, float x, float z) =>
            (float)System.Math.Sqrt((i.X - x) * (i.X - x) + (i.Z - z) * (i.Z - z));

        [Test]
        public void ScatterConfig_UnknownKind_Throws()
        {
            var config = new ScatterConfig { Clearance = new Dictionary<string, float> { ["Campfire"] = 1f } };
            Assert.Throws<System.InvalidOperationException>(config.OnConfigLoaded);
        }

        [Test]
        public void Scatter_OnSlope_FollowsSurface()
        {
            var level = new VoxelLevel();
            level.Set(new Int3(0, 0, 0), new Block(BlockShape.SteepSlope, 0, null, "grass", ScatterDensity.Dense));
            var items = ScatterLayout.Build(level, Surfaces(), null, Scatter());
            Assert.That(items, Is.Not.Empty);
            foreach (var i in items)
                Assert.That(i.Y, Is.EqualTo(i.Z).Within(1e-4f), "крутой слоп к +Z: высота = z");
        }

        // ------------------------------------------------------------------ тестовая карта

        [Test]
        public void PaintTestLevel_Loads_WithSurfacesAndScatter()
        {
            var configs = Configs();
            var level = configs.Load<VoxelLevelData>("VoxelLevels/PaintTest").ToLevel();
            var surfaces = configs.LoadTable<SurfaceConfig>(ConfigKeys.Surfaces);
            Assert.That(level.Blocks.Values.Select(b => b.Surface).Where(s => s != null).Distinct(),
                Is.EquivalentTo(new[] { "grass", "dirt", "stone", "sand" }));
            Assert.That(PropRules.Problems(level, surfaces, configs.LoadTable<PropConfig>(ConfigKeys.Props)), Is.Empty);
            var items = ScatterLayout.Build(level, surfaces, PropBoxes.Build(level, configs.LoadTable<PropConfig>(ConfigKeys.Props)), configs.Load<ScatterConfig>(ConfigKeys.Scatter));
            Assert.That(items.Count, Is.GreaterThan(50), "трава кита ушла в GrassLayout — россыпь: цветы, клевер, галька, ракушки");
        }
    }
}
