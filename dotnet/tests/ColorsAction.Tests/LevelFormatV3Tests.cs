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
    /// Формат уровня 3 (Docs/LevelFormat.md): поверхность и плотность россыпи у блока, раздел реквизита, каталоги
    /// Surfaces.json и Props.json, чтение файлов форматов 1 и 2.
    /// </summary>
    public class LevelFormatV3Tests
    {
        private static readonly NewtonsoftConfigSerializer Serializer = new NewtonsoftConfigSerializer();

        private static ConfigService Configs() =>
            new ConfigService(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer());

        private static VoxelLevel RoundTrip(VoxelLevel level)
        {
            var json = Serializer.Serialize(VoxelLevelData.From(level));
            var data = (VoxelLevelData)Serializer.Deserialize(json, typeof(VoxelLevelData));
            return data.ToLevel();
        }

        private static VoxelLevel Flat(int size)
        {
            var level = new VoxelLevel();
            for (int x = 0; x < size; x++)
            for (int z = 0; z < size; z++)
                level.Set(new Int3(x, 0, z), Block.Cube());
            return level;
        }

        // ------------------------------------------------------------------ строка блока

        [TestCase("1,2,3,F,0", null, null, ScatterDensity.Normal)]
        [TestCase("1,2,3,F,0,red", "red", null, ScatterDensity.Normal)]
        [TestCase("1,2,3,F,0,,grass", null, "grass", ScatterDensity.Normal)]
        [TestCase("1,2,3,F,0,red,grass", "red", "grass", ScatterDensity.Normal)]
        [TestCase("1,2,3,F,0,,grass,2", null, "grass", ScatterDensity.Dense)]
        [TestCase("1,2,3,F,0,,,0", null, null, ScatterDensity.None)]
        public void BlockString_RoundTrip(string text, string color, string surface, ScatterDensity scatter)
        {
            var (cell, block) = VoxelLevelData.ParseBlock(text);
            Assert.That(cell, Is.EqualTo(new Int3(1, 2, 3)));
            Assert.That(block.Color, Is.EqualTo(color));
            Assert.That(block.Surface, Is.EqualTo(surface));
            Assert.That(block.Scatter, Is.EqualTo(scatter));
            Assert.That(VoxelLevelData.FormatBlock(cell, block), Is.EqualTo(text), "запись та же, хвостовые пустые поля не пишутся");
        }

        [Test]
        public void BlockString_NormalScatterWrittenAsOne_ReadsAsDefault()
        {
            var (_, block) = VoxelLevelData.ParseBlock("0,0,0,H,2,,stone,1");
            Assert.That(block.Scatter, Is.EqualTo(ScatterDensity.Normal));
            Assert.That(VoxelLevelData.FormatBlock(Int3.Zero, block), Is.EqualTo("0,0,0,H,2,,stone"));
        }

        [Test]
        public void BlockString_UnknownScatter_Throws()
        {
            Assert.Throws<System.FormatException>(() => VoxelLevelData.ParseBlock("0,0,0,F,0,,grass,9"));
        }

        [Test]
        public void Block_ColorAndSurfaceAreIndependent()
        {
            var b = new Block(BlockShape.Slope, 1, "red", "grass", ScatterDensity.Dense);
            Assert.That(b.WithColor(null).Surface, Is.EqualTo("grass"), "смена цвета не трогает раскраску");
            Assert.That(b.WithColor(null).Scatter, Is.EqualTo(ScatterDensity.Dense));
            Assert.That(b.WithSurface(null).Color, Is.EqualTo("red"), "снятие раскраски не трогает цвет");
            Assert.That(b.WithRotation(3).Surface, Is.EqualTo("grass"));
            Assert.That(b, Is.Not.EqualTo(b.WithSurface("stone")), "поверхность входит в равенство блоков — правка попадёт в историю");
            Assert.That(b, Is.Not.EqualTo(b.WithScatter(ScatterDensity.None)));
        }

        // ------------------------------------------------------------------ файл

        [Test]
        public void Level_RoundTrip_KeepsSurfacesScatterAndProps()
        {
            var level = Flat(4);
            level.Set(new Int3(1, 0, 1), new Block(BlockShape.Full, 0, null, "grass", ScatterDensity.Dense));
            level.Set(new Int3(2, 0, 1), new Block(BlockShape.Full, 0, "blue", "stone", ScatterDensity.None));
            level.PutProp(new LevelProp { Id = "tree_1", Type = "tree", Cell = new Int3(0, 1, 0), Yaw = 90f, Variant = 2 });
            level.PutProp(new LevelProp
            {
                Id = "rock_big_1", Type = "rock_big", Cell = new Int3(2, 1, 2), OffsetX = 0.5f, OffsetZ = -0.25f,
                Size = new PropSize(2.5f, 2f, 1.25f), Yaw = 180f
            });

            var data = VoxelLevelData.From(level);
            Assert.That(data.Format, Is.EqualTo(VoxelLevelData.CurrentFormat));
            var loaded = RoundTrip(level);

            loaded.TryGet(new Int3(1, 0, 1), out var grass);
            Assert.That(grass, Is.EqualTo(new Block(BlockShape.Full, 0, null, "grass", ScatterDensity.Dense)));
            loaded.TryGet(new Int3(2, 0, 1), out var stone);
            Assert.That(stone, Is.EqualTo(new Block(BlockShape.Full, 0, "blue", "stone", ScatterDensity.None)));

            Assert.That(loaded.Props.Count, Is.EqualTo(2));
            var tree = loaded.FindProp("tree_1");
            Assert.That(tree.Type, Is.EqualTo("tree"));
            Assert.That(tree.Cell, Is.EqualTo(new Int3(0, 1, 0)));
            Assert.That(tree.Size, Is.Null, "размер не задан — берётся из каталога");
            Assert.That(tree.OffsetX, Is.Zero);
            Assert.That(tree.Yaw, Is.EqualTo(90f));
            Assert.That(tree.Variant, Is.EqualTo(2));
            var rock = loaded.FindProp("rock_big_1");
            Assert.That(rock.OffsetX, Is.EqualTo(0.5f));
            Assert.That(rock.OffsetZ, Is.EqualTo(-0.25f));
            Assert.That(rock.Size, Is.EqualTo(new PropSize(2.5f, 2f, 1.25f)));
            Assert.That(rock.Yaw, Is.EqualTo(180f));
        }

        [Test]
        public void Level_WithoutProps_DoesNotWritePropsSection()
        {
            var json = Serializer.Serialize(VoxelLevelData.From(Flat(2)));
            Assert.That(json, Does.Not.Contain("Props"));
            Assert.That(json, Does.Contain($"\"Format\": {VoxelLevelData.CurrentFormat}"));
        }

        [Test]
        public void Props_WrittenCompactly()
        {
            var level = Flat(1);
            level.PutProp(new LevelProp { Id = "p", Type = "fence", Cell = new Int3(0, 1, 0), OffsetX = -0.25f, Size = new PropSize(1f, 0.25f, 1f) });
            var prop = VoxelLevelData.From(level).Props.Single();
            Assert.That(prop.Offset, Is.EqualTo("-0.25,0"));
            Assert.That(prop.Size, Is.EqualTo("1,0.25,1"));
            prop = VoxelLevelData.WriteProp(new LevelProp { Id = "q", Type = "tree", Cell = Int3.Zero });
            Assert.That(prop.Offset, Is.Null, "нулевой сдвиг не пишется");
            Assert.That(prop.Size, Is.Null, "размер типа не пишется");
        }

        /// <summary>Веб-редактор пишет ключи с маленькой буквы и опускает пустые поля — читаем так же.</summary>
        [Test]
        public void WebEditorJson_Reads()
        {
            const string json = @"{
  ""format"": 3,
  ""name"": ""Web"",
  ""floors"": [ { ""id"": ""f0"", ""name"": ""Этаж 0"" } ],
  ""blocks"": [ ""0,0,0,F,0"", ""1,0,0,F,0,,grass"", ""2,0,0,F,0,,grass,0"" ],
  ""objects"": [ { ""id"": ""spawn"", ""kind"": 0, ""cell"": ""0,1,0"" } ],
  ""props"": [
    { ""id"": ""tree_1"", ""type"": ""tree"", ""cell"": ""1,1,0"", ""variant"": 1 },
    { ""id"": ""fence_1"", ""type"": ""fence"", ""cell"": ""2,1,0"", ""offset"": ""0,0.5"", ""size"": ""1,0.25,1"", ""yaw"": 90 }
  ]
}";
            var level = ((VoxelLevelData)Serializer.Deserialize(json, typeof(VoxelLevelData))).ToLevel();
            level.TryGet(new Int3(2, 0, 0), out var b);
            Assert.That(b.Surface, Is.EqualTo("grass"));
            Assert.That(b.Scatter, Is.EqualTo(ScatterDensity.None));
            Assert.That(level.FindProp("tree_1").Variant, Is.EqualTo(1));
            var fence = level.FindProp("fence_1");
            Assert.That(fence.OffsetZ, Is.EqualTo(0.5f));
            Assert.That(fence.Yaw, Is.EqualTo(90f));
        }

        [Test]
        public void Format2File_ReadsWithoutSurfacesAndProps()
        {
            const string json = @"{ ""format"": 2, ""name"": ""Old"", ""blocks"": [ ""0,0,0,F,0"", ""1,0,0,H,0,red"" ],
  ""objects"": [ { ""id"": ""spawn"", ""kind"": 0, ""cell"": ""0,1,0"" } ] }";
            var data = (VoxelLevelData)Serializer.Deserialize(json, typeof(VoxelLevelData));
            var level = data.ToLevel();
            Assert.That(level.Props, Is.Empty);
            Assert.That(level.Blocks.Values.All(b => b.Surface == null && b.Scatter == ScatterDensity.Normal));
            level.TryGet(new Int3(1, 0, 0), out var red);
            Assert.That(red.Color, Is.EqualTo("red"));
            Assert.That(VoxelLevelData.From(level).Format, Is.EqualTo(VoxelLevelData.CurrentFormat), "сохраняется уже в текущем формате");
        }

        /// <summary>Все карты проекта (форматы 2 и 3) переживают чтение и запись без потерь.</summary>
        [Test]
        public void ProjectLevels_RoundTripLossless()
        {
            var configs = Configs();
            foreach (var file in Directory.GetFiles(Path.Combine(TestPaths.ConfigsRoot(), LevelKeys.VoxelFolder), "*.json"))
            {
                var key = LevelKeys.VoxelFolder + "/" + Path.GetFileNameWithoutExtension(file);
                var level = configs.Load<VoxelLevelData>(key).ToLevel();
                var again = RoundTrip(level);
                Assert.That(again.BlockCount, Is.EqualTo(level.BlockCount), key);
                foreach (var kv in level.Blocks)
                {
                    Assert.That(again.TryGet(kv.Key, out var b), Is.True, key);
                    Assert.That(b, Is.EqualTo(kv.Value), key + " " + kv.Key);
                }

                Assert.That(again.Objects.Count, Is.EqualTo(level.Objects.Count), key);
                Assert.That(again.Props.Count, Is.EqualTo(level.Props.Count), key);
            }
        }

        [Test]
        public void Reset_CopiesProps_ForNavigationCopy()
        {
            var level = Flat(1);
            level.PutProp(new LevelProp { Id = "t", Type = "tree", Cell = new Int3(0, 1, 0) });
            var copy = new VoxelLevel();
            copy.Reset(level.Name, level.Blocks, level.Floors, level.Objects, level.Points, level.Props.Select(p => p.Clone()));
            Assert.That(copy.FindProp("t"), Is.Not.Null);
            Assert.That(copy.NewPropId("tree"), Is.EqualTo("tree_1"));
            Assert.That(level.NewPropId("tree"), Is.EqualTo("tree_1"), "id 't' не мешает tree_1");
            level.PutProp(new LevelProp { Id = "tree_1", Type = "tree", Cell = Int3.Zero });
            Assert.That(level.NewPropId("tree"), Is.EqualTo("tree_2"));
            Assert.That(level.RemoveProp("t"), Is.True);
            Assert.That(level.Props.Count, Is.EqualTo(1));
        }

        // ------------------------------------------------------------------ каталоги

        [Test]
        public void Catalogs_Load()
        {
            var configs = Configs();
            var surfaces = configs.LoadTable<SurfaceConfig>(ConfigKeys.Surfaces);
            var props = configs.LoadTable<PropConfig>(ConfigKeys.Props);

            var grass = surfaces.Get("grass");
            Assert.That(grass.Name, Is.EqualTo("Трава"));
            Assert.That(grass.Side, Is.Not.Empty, "бока задаёт поверхность");
            Assert.That(grass.Scatter.PerCell(ScatterDensity.Normal), Is.GreaterThan(0f));
            Assert.That(grass.Scatter.PerCell(ScatterDensity.Dense), Is.GreaterThan(grass.Scatter.PerCell(ScatterDensity.Normal)));
            Assert.That(grass.Scatter.PerCell(ScatterDensity.None), Is.Zero);
            Assert.That(surfaces.Get("sand").Scatter, Is.Null, "у песка россыпи нет");

            foreach (var id in new[] { "tree", "rock_big", "fence" })
            {
                var p = props.Get(id);
                Assert.That(p.Id, Is.EqualTo(id));
                Assert.That(p.Blocking, Is.True, id);
                Assert.That(p.Variants, Is.GreaterThanOrEqualTo(1), id);
                Assert.That(p.Asset, Is.Not.Empty, id);
            }

            Assert.That(props.Get("rock_big").SizeValue, Is.EqualTo(new PropSize(2f, 2f, 1.5f)));
            Assert.That(props.Get("tree").AssetFor(2), Is.EqualTo("Props/Nature/tree_2"));
            Assert.That(props.Get("tree").AssetFor(9), Is.EqualTo("Props/Nature/tree_4"), "вариант за пределами — последний");
        }

        /// <summary>Поверхности и реквизит в картах проекта есть в каталогах, блокирующий реквизит не стоит в блоках.</summary>
        [Test]
        public void ProjectLevels_HaveNoArtProblems()
        {
            var configs = Configs();
            var catalog = configs.LoadTable<PropConfig>(ConfigKeys.Props);
            var props = Table(catalog, catalog.Keys.ToArray());
            // все поверхности Surfaces.json: карты (CastleTest — cobble, ruins) красят не только базовыми
            var surfaceTable = configs.LoadTable<SurfaceConfig>(ConfigKeys.Surfaces);
            var surfaces = Table(surfaceTable, surfaceTable.Keys.ToArray());
            foreach (var file in Directory.GetFiles(Path.Combine(TestPaths.ConfigsRoot(), LevelKeys.VoxelFolder), "*.json"))
            {
                var key = LevelKeys.VoxelFolder + "/" + Path.GetFileNameWithoutExtension(file);
                var problems = PropRules.Problems(configs.Load<VoxelLevelData>(key).ToLevel(), surfaces, props);
                Assert.That(problems, Is.Empty, key);
            }
        }

        private static Dictionary<string, T> Table<T>(ConfigTable<T> table, IEnumerable<string> ids) where T : class =>
            ids.ToDictionary(id => id, id => table.Get(id));

        // ------------------------------------------------------------------ правила реквизита

        private static PropConfig Type(bool blocking, string size = "1,1,1", int variants = 1)
        {
            var t = new PropConfig { Id = blocking ? "wall" : "bush", Blocking = blocking, Size = size, Variants = variants };
            t.OnConfigLoaded();
            return t;
        }

        [Test]
        public void Normalize_SnapsToSteps()
        {
            var prop = new LevelProp { Id = "p", Type = "x", OffsetX = 0.3f, OffsetZ = -0.9f, Size = new PropSize(1.1f, 0.05f, 2.4f), Yaw = 50f, Variant = 7 };
            PropRules.Normalize(prop, Type(blocking: false, variants: 3));
            Assert.That(prop.OffsetX, Is.EqualTo(0.25f));
            Assert.That(prop.OffsetZ, Is.EqualTo(-0.5f), "сдвиг не дальше половины клетки");
            Assert.That(prop.Size, Is.EqualTo(new PropSize(1f, 0.25f, 2.5f)), "размер шагом 0.25, не меньше шага");
            Assert.That(prop.Yaw, Is.EqualTo(45f), "декоративный — по 15°");
            Assert.That(prop.Variant, Is.EqualTo(2));

            prop.Yaw = -50f;
            PropRules.Normalize(prop, Type(blocking: true));
            Assert.That(prop.Yaw, Is.EqualTo(270f), "блокирующий — по 90°, угол в 0..360");
            Assert.That(prop.Variant, Is.Zero);
        }

        [Test]
        public void Cells_BlockingFootprint()
        {
            var rock = Type(blocking: true, size: "2,2,1.5");
            // 2×2 со сдвигом на полклетки: центр на углу клеток — ровно 4 клетки, высота ⌈1.5⌉ = 2.
            var prop = new LevelProp { Cell = new Int3(5, 1, 5), OffsetX = 0.5f, OffsetZ = 0.5f };
            var cells = PropRules.Cells(prop, rock);
            Assert.That(cells.Count, Is.EqualTo(8));
            Assert.That(cells, Does.Contain(new Int3(5, 1, 5)).And.Contain(new Int3(6, 2, 6)));
            Assert.That(cells, Does.Not.Contain(new Int3(4, 1, 5)));

            // Ограда 1×0.25, повёрнутая на 90°, тянется по Z; на краю клетки по X задевает обе клетки.
            var fence = Type(blocking: true, size: "1,0.25,1");
            var edge = new LevelProp { Cell = new Int3(0, 0, 0), OffsetX = 0.5f, Yaw = 90f };
            Assert.That(PropRules.Cells(edge, fence), Is.EquivalentTo(new[] { new Int3(0, 0, 0), new Int3(1, 0, 0) }));
            var centered = new LevelProp { Cell = new Int3(0, 0, 0), Yaw = 90f };
            Assert.That(PropRules.Cells(centered, fence), Is.EquivalentTo(new[] { new Int3(0, 0, 0) }));

            Assert.That(PropRules.Cells(prop, Type(blocking: false)), Is.Empty, "декоративный клеток не занимает");
        }

        [Test]
        public void Problems_Reported()
        {
            var level = Flat(3);
            level.Set(new Int3(0, 0, 0), new Block(BlockShape.Full, 0, null, "lava"));
            level.Set(new Int3(2, 1, 2), Block.Cube());
            level.PutProp(new LevelProp { Id = "a", Type = "nope", Cell = new Int3(0, 1, 0) });
            level.PutProp(new LevelProp { Id = "b", Type = "wall", Cell = new Int3(2, 1, 2) });
            level.PutProp(new LevelProp { Id = "c", Type = "wall", Cell = new Int3(1, 1, 1), Variant = 3 });
            level.PutProp(new LevelProp { Id = "d", Type = "wall", Cell = new Int3(1, 1, 1) });
            var surfaces = new Dictionary<string, SurfaceConfig> { ["grass"] = new SurfaceConfig { Id = "grass" } };
            var props = new Dictionary<string, PropConfig> { ["wall"] = Type(blocking: true) };

            var problems = PropRules.Problems(level, surfaces, props);
            Assert.That(problems, Has.Some.Contains("'lava'"));
            Assert.That(problems, Has.Some.Contains("'a'").And.Some.Contains("'nope'"));
            Assert.That(problems, Has.Some.Contains("'b'").And.Some.Contains("занята блоком"));
            Assert.That(problems, Has.Some.Contains("варианта 3"));
            Assert.That(problems, Has.Some.Contains("'d'").And.Some.Contains("реквизитом 'c'"));
            Assert.That(problems.Count, Is.EqualTo(5));
        }
    }
}
