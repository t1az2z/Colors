using System.Collections.Generic;
using System.Linq;
using ColorsAction.Configs;
using ColorsAction.Level;
using ColorsAction.Level.Navigation;
using ColorsAction.Save;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>Мир из регионов (стриминг, шаг 2): сборка по манифесту, id с префиксом, куски 64×64, раскладки по кускам, сохранение.</summary>
    public class WorldLayoutTests
    {
        private static VoxelLevelData Region(string name, int size, params LevelObject[] objects)
        {
            var level = new VoxelLevel();
            var blocks = new List<KeyValuePair<Int3, Block?>>();
            for (int x = 0; x < size; x++)
            for (int z = 0; z < size; z++)
                blocks.Add(new KeyValuePair<Int3, Block?>(new Int3(x, 0, z), new Block(BlockShape.Full)));
            level.SetMany(blocks);
            level.Name = name;
            foreach (var o in objects)
                level.PutObject(o);
            return VoxelLevelData.From(level);
        }

        private static WorldBuild Build(WorldManifest manifest, Dictionary<string, VoxelLevelData> files) =>
            WorldLayout.Build(manifest, k => files.TryGetValue(k, out var d) ? d : null);

        private static WorldManifest Manifest(params (string id, string level, string offset)[] regions)
        {
            var m = new WorldManifest { Name = "тест" };
            foreach (var r in regions)
                m.Regions.Add(new WorldRegionData { Id = r.id, Level = r.level, Offset = r.offset });
            return m;
        }

        [Test]
        public void Regions_AreShifted_AndIdsGetRegionPrefix()
        {
            var a = Region("A", 4,
                new LevelObject { Id = "spawn", Kind = LevelObjectKind.PlayerSpawn, Cell = new Int3(1, 1, 1) },
                new LevelObject { Id = "bonfire_1", Kind = LevelObjectKind.Bonfire, Cell = new Int3(2, 1, 2) });
            var b = Region("B", 4,
                new LevelObject { Id = "spawn", Kind = LevelObjectKind.PlayerSpawn, Cell = new Int3(0, 1, 0) },
                new LevelObject { Id = "door_1", Kind = LevelObjectKind.KeyDoor, Cell = new Int3(1, 1, 1) },
                new LevelObject { Id = "enemy_1", Kind = LevelObjectKind.EnemySpawn, Cell = new Int3(2, 1, 2), Item = "club_cube", Key = "door_1" },
                new LevelObject { Id = "enemy_2", Kind = LevelObjectKind.EnemySpawn, Cell = new Int3(3, 1, 3), Item = "club_cube", Key = "a/bonfire_1" });
            (b.Zones ??= new List<VoxelLevelData.ZoneData>()).Add(new VoxelLevelData.ZoneData { Id = "zone_1", Trigger = "enemy_1", Cells = new List<string> { "0,3,1" } });

            var world = Build(Manifest(("a", "L/A", "0,0,0"), ("b", "L/B", "100,2,-50")),
                new Dictionary<string, VoxelLevelData> { ["L/A"] = a, ["L/B"] = b });
            var level = world.Level;

            Assert.That(level.BlockCount, Is.EqualTo(32));
            Assert.That(level.Has(new Int3(103, 2, -47)), Is.True);
            Assert.That(level.Objects.Count(o => o.Kind == LevelObjectKind.PlayerSpawn), Is.EqualTo(1), "спавн только стартового региона");
            Assert.That(level.FindObject("spawn").Cell, Is.EqualTo(new Int3(1, 1, 1)));
            Assert.That(level.FindObject("b/enemy_1").Cell, Is.EqualTo(new Int3(102, 3, -48)));
            Assert.That(level.FindObject("b/enemy_1").Key, Is.EqualTo("b/door_1"));
            Assert.That(level.FindObject("b/enemy_2").Key, Is.EqualTo("a/bonfire_1"), "ссылка в чужой регион не меняется");
            Assert.That(level.Zones[0].Id, Is.EqualTo("b/zone_1"));
            Assert.That(level.Zones[0].Trigger, Is.EqualTo("b/enemy_1"));
            Assert.That(level.Zones[0].Cells.Single(), Is.EqualTo(new Column(100, -47)));
            Assert.That(world.Region("b").Min, Is.EqualTo(new Int3(100, 2, -50)));
            Assert.That(world.RegionOf("b/door_1").Id, Is.EqualTo("b"));
            Assert.That(world.Problems, Is.Empty, string.Join("\n", world.Problems));
        }

        [Test]
        public void Problems_Overlap_MissingFile_BadReference()
        {
            var a = Region("A", 4, new LevelObject { Id = "enemy_1", Kind = LevelObjectKind.EnemySpawn, Cell = new Int3(1, 1, 1), Item = "club_cube", Key = "door_x" });
            var world = Build(Manifest(("a", "L/A", "0,0,0"), ("b", "L/A", "2,0,0"), ("c", "L/None", "0,0,0"), ("a", "L/A", "50,0,0")),
                new Dictionary<string, VoxelLevelData> { ["L/A"] = a });
            Assert.That(world.Problems.Any(p => p.Contains("пересекаются") && p.Contains("8 клеток")), Is.True, string.Join("\n", world.Problems));
            Assert.That(world.Problems.Any(p => p.Contains("L/None")), Is.True);
            Assert.That(world.Problems.Any(p => p.Contains("повторяется")), Is.True);
            Assert.That(world.Problems.Any(p => p.Contains("a/door_x")), Is.True);
            Assert.That(world.Regions.Select(r => r.Id), Is.EqualTo(new[] { "a", "b" }));
        }

        [Test]
        public void ChunkKey_FloorsNegativeCells()
        {
            Assert.That(ChunkKey.Of(0, 63), Is.EqualTo(new ChunkKey(0, 0)));
            Assert.That(ChunkKey.Of(64, -1), Is.EqualTo(new ChunkKey(1, -1)));
            Assert.That(ChunkKey.Of(-64, -65), Is.EqualTo(new ChunkKey(-1, -2)));
            Assert.That(new ChunkKey(-1, 0).MinX, Is.EqualTo(-64));
            Assert.That(new ChunkKey(-1, 0).MaxX, Is.EqualTo(-1));
        }

        [Test]
        public void Chunks_SplitBlocks_AndNumberZonesLocally()
        {
            var level = new VoxelLevel();
            var blocks = new List<KeyValuePair<Int3, Block?>>();
            for (int x = 0; x < 130; x++)
                blocks.Add(new KeyValuePair<Int3, Block?>(new Int3(x, 0, 0), new Block(BlockShape.Full)));
            level.SetMany(blocks);
            for (int i = 0; i < 70; i++)
            {
                var z = new RevealZone { Id = "z" + i, Trigger = RevealZone.StartTrigger };
                z.Cells.Add(new Column(i < 69 ? 10 : 100, 0));
                level.PutZone(z);
            }

            var chunks = WorldChunks.Build(level);
            Assert.That(chunks.All.Count, Is.EqualTo(3));
            Assert.That(chunks.All.Values.Sum(c => c.Blocks.Count), Is.EqualTo(130));
            Assert.That(chunks.Get(new ChunkKey(1, 0)).Blocks.Count, Is.EqualTo(64));
            var second = chunks.Get(new ChunkKey(1, 0));
            Assert.That(second.Zones, Is.EqualTo(new[] { 70 }));
            Assert.That(second.LocalZone(70), Is.EqualTo(1));
            Assert.That(second.WorldZone(1), Is.EqualTo(70));
            Assert.That(second.LocalZone(5), Is.EqualTo(0));
            Assert.That(chunks.Problems.Single(), Does.Contain("кусок 0,0"), "69 зон в одном куске не влезают в 63");
        }

        // ------------------------------------------------------------------ раскладки по кускам на настоящей карте

        private static (VoxelLevel level, List<PropBox> boxes, IReadOnlyDictionary<string, PropConfig> catalog, ScatterConfig scatter) Slice()
        {
            var configs = WorldScaleBenchmark.Configs();
            var level = configs.Load<VoxelLevelData>("VoxelLevels/VerticalSlice3").ToLevel();
            var catalog = configs.LoadTable<PropConfig>(ConfigKeys.Props);
            return (level, PropBoxes.Build(level, catalog), catalog, configs.Load<ScatterConfig>(ConfigKeys.Scatter));
        }

        [Test]
        public void Grass_ByChunks_EqualsWholeLevel()
        {
            var (level, boxes, _, scatter) = Slice();
            var grass = WorldScaleBenchmark.Configs().Load<GrassConfig>(GrassConfig.Key);
            var whole = GrassLayout.Build(level, grass, boxes, scatter);
            var ctx = LayoutContext.Create(level, boxes, scatter);
            var parts = WorldChunks.Build(level, boxes).All.Values.SelectMany(c => GrassLayout.Build(ctx, grass, c.Blocks)).ToList();
            Assert.That(whole.Count, Is.GreaterThan(1000));
            Assert.That(parts.Select(Key).OrderBy(s => s), Is.EqualTo(whole.Select(Key).OrderBy(s => s)));

            static string Key(GrassClump c) => $"{c.X:F4},{c.Y:F4},{c.Z:F4},{c.Height:F4},{c.WallDistance:F4}";
        }

        [Test]
        public void Scatter_ByChunks_EqualsWholeLevel()
        {
            var (level, boxes, _, scatter) = Slice();
            var surfaces = WorldScaleBenchmark.Configs().LoadTable<SurfaceConfig>(ConfigKeys.Surfaces);
            var whole = ScatterLayout.Build(level, surfaces, boxes, scatter);
            var ctx = LayoutContext.Create(level, boxes, scatter);
            var parts = WorldChunks.Build(level, boxes).All.Values.SelectMany(c => ScatterLayout.Build(ctx, surfaces, c.Blocks)).ToList();
            Assert.That(whole.Count, Is.GreaterThan(100));
            Assert.That(parts.Select(Key).OrderBy(s => s), Is.EqualTo(whole.Select(Key).OrderBy(s => s)));

            static string Key(ScatterInstance s) => $"{s.Asset},{s.X:F4},{s.Y:F4},{s.Z:F4}";
        }

        [Test]
        public void NavGraph_Barriers_MatchLevelBarrierAt()
        {
            var (level, _, catalog, _) = Slice();
            var graph = NavGraph.Build(level, new NavBuildSettings { Props = catalog });
            var checkedBarriers = 0;
            foreach (var node in graph.Nodes)
            {
                var expected = level.BarrierAt(node.Stand)?.Id;
                if (expected == null)
                    continue;
                Assert.That(node.Barrier, Is.EqualTo(expected), $"узел {node.Stand}");
                checkedBarriers++;
            }

            Assert.That(checkedBarriers, Is.GreaterThan(0));
        }

        // ------------------------------------------------------------------ слоты зон для шейдера

        [Test]
        public void RevealSlots_SmallLevel_AreIdentity()
        {
            var level = WorldScaleBenchmark.Configs().Load<VoxelLevelData>("VoxelLevels/VerticalSlice3").ToLevel();
            var slots = RevealSlots.Build(level);
            Assert.That(slots.Identity, Is.True);
            Assert.That(slots.SlotOf(5), Is.EqualTo(5));
            Assert.That(RevealSlots.ByColumn(level), Is.EqualTo(RevealTriggers.IndexByColumn(level)));
        }

        [Test]
        public void RevealSlots_World_NeighboursDiffer_AndWindowSeesThem()
        {
            var configs = WorldScaleBenchmark.Configs();
            var one = configs.Load<VoxelLevelData>("VoxelLevels/VerticalSlice3").ToLevel();
            var (min, max) = one.Bounds();
            var world = WorldLayout.Build(WorldScaleBenchmark.Copies("VoxelLevels/VerticalSlice3", 9, max.X - min.X + 1, max.Z - min.Z + 1),
                k => configs.Load<VoxelLevelData>(k)).Level;
            Assert.That(world.Zones.Count, Is.GreaterThan(RevealSlots.Max));

            var slots = RevealSlots.Build(world);
            Assert.That(slots.Identity, Is.False);
            Assert.That(slots.Problems, Is.Empty, string.Join("\n", slots.Problems));
            var index = RevealTriggers.IndexByColumn(world);
            var bySlot = RevealSlots.ByColumn(world);
            var window = new int[RevealSlots.Max + 1];
            var checkedColumns = 0;
            // в любой точке мира столбцы в ±32 м видят в окне свою зону под своим слотом
            foreach (var kv in index)
            {
                if ((kv.Key.X * 7 + kv.Key.Z * 13) % 97 != 0)
                    continue;
                var fx = kv.Key.X + 0.5f;
                var fz = kv.Key.Z + 0.5f;
                slots.Window(fx, fz, window);
                for (int dz = -30; dz <= 30; dz += 6)
                for (int dx = -30; dx <= 30; dx += 6)
                {
                    var c = new Column(kv.Key.X + dx, kv.Key.Z + dz);
                    if (!index.TryGetValue(c, out var zone))
                        continue;
                    Assert.That(window[bySlot[c]], Is.EqualTo(zone), $"фокус {kv.Key.X},{kv.Key.Z}, столбец {c.X},{c.Z}");
                    checkedColumns++;
                }
            }

            Assert.That(checkedColumns, Is.GreaterThan(1000));
        }

        // ------------------------------------------------------------------ сохранение по регионам

        private static readonly List<WorldRegionData> SaveRegions = new List<WorldRegionData>
        {
            new WorldRegionData { Id = "river", Level = "VoxelLevels/World/River", Offset = "100,0,0" },
            new WorldRegionData { Id = "slice", Level = "VoxelLevels/VerticalSlice3", Offset = "0,0,0" }
        };

        [Test]
        public void Save_SplitByRegion_AndMergeBack()
        {
            var data = new SaveData();
            var world = data.LevelOf(WorldManifest.Key, true);
            world.LastBonfire = "river/bonfire_2";
            world.Crates = new List<string> { "river/crate_1", "slice/crate_3", "orphan" };
            world.Zones = new List<string> { "slice/zone_1" };
            world.DroppedKeys = new List<string> { "river/door_1" };
            world.GroundKeys = new List<SavedGroundKey> { new SavedGroundKey { Door = "river/door_1", X = 105.5f, Y = 2f, Z = 3f } };

            WorldSave.Split(data, WorldManifest.Key, SaveRegions);

            var river = data.LevelOf("VoxelLevels/World/River", false);
            Assert.That(river.Crates, Is.EqualTo(new[] { "crate_1" }));
            Assert.That(river.LastBonfire, Is.EqualTo("bonfire_2"));
            Assert.That(river.GroundKeys.Single().Door, Is.EqualTo("door_1"));
            Assert.That(river.GroundKeys.Single().X, Is.EqualTo(5.5f), "позиция ключа — в координатах региона");
            Assert.That(data.LevelOf("VoxelLevels/VerticalSlice3", false).Zones, Is.EqualTo(new[] { "zone_1" }));
            Assert.That(data.LevelOf("VoxelLevels/VerticalSlice3", false).LastBonfire, Is.Null);
            Assert.That(data.LevelOf(WorldManifest.Key, false).Crates, Is.EqualTo(new[] { "orphan" }));

            var merged = WorldSave.Merge(data, WorldManifest.Key, SaveRegions);
            Assert.That(merged.LastBonfire, Is.EqualTo("river/bonfire_2"));
            Assert.That(merged.Crates, Is.EquivalentTo(new[] { "river/crate_1", "slice/crate_3", "orphan" }));
            Assert.That(merged.GroundKeys.Single().X, Is.EqualTo(105.5f));
            Assert.That(merged.DroppedKeys, Is.EqualTo(new[] { "river/door_1" }));
        }

        [Test]
        public void Save_OldSliceSave_ReadsAsRegion()
        {
            var data = new SaveData();
            var old = data.LevelOf("VoxelLevels/VerticalSlice3", true);
            old.LastBonfire = "bonfire_1";
            old.Shortcuts = new List<string> { "door_3" };
            var merged = WorldSave.Merge(data, WorldManifest.Key, SaveRegions);
            Assert.That(merged.LastBonfire, Is.EqualTo("slice/bonfire_1"));
            Assert.That(merged.Shortcuts, Is.EqualTo(new[] { "slice/door_3" }));
        }

        [Test]
        public void Save_RegionsSharingOneFile_KeepSeparateState()
        {
            var regions = new List<WorldRegionData>
            {
                new WorldRegionData { Id = "c0", Level = "VoxelLevels/VerticalSlice3", Offset = "0,0,0" },
                new WorldRegionData { Id = "c1", Level = "VoxelLevels/VerticalSlice3", Offset = "111,0,0" }
            };
            var data = new SaveData();
            var world = data.LevelOf(WorldManifest.Key, true);
            world.Crates = new List<string> { "c0/crate_1", "c1/crate_2" };

            WorldSave.Split(data, WorldManifest.Key, regions);

            Assert.That(data.LevelOf("VoxelLevels/VerticalSlice3", false).Crates, Is.EqualTo(new[] { "crate_1" }));
            var merged = WorldSave.Merge(data, WorldManifest.Key, regions);
            Assert.That(merged.Crates, Is.EquivalentTo(new[] { "c0/crate_1", "c1/crate_2" }));
        }
    }
}
