using System.Collections.Generic;
using System.Linq;
using ColorsAction.Level;
using GameCore.Newtonsoft;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>Зоны раскрытия мира в формате 4 (Docs/LevelFormat.md, раздел «Зоны раскрытия»).</summary>
    public class RevealZoneTests
    {
        private static readonly NewtonsoftConfigSerializer Serializer = new NewtonsoftConfigSerializer();

        private static VoxelLevel RoundTrip(VoxelLevel level)
        {
            var json = Serializer.Serialize(VoxelLevelData.From(level));
            return ((VoxelLevelData)Serializer.Deserialize(json, typeof(VoxelLevelData))).ToLevel();
        }

        private static RevealZone Zone(string id, string trigger, params (int x, int z)[] cells)
        {
            var z = new RevealZone { Id = id, Trigger = trigger };
            foreach (var c in cells)
                z.Cells.Add(new Column(c.x, c.z));
            return z;
        }

        private static VoxelLevel WithObjects()
        {
            var level = new VoxelLevel();
            level.PutObject(new LevelObject { Id = "bonfire_1", Kind = LevelObjectKind.Bonfire, Cell = new Int3(0, 1, 0) });
            level.PutObject(new LevelObject { Id = "chest_1", Kind = LevelObjectKind.Chest, Cell = new Int3(1, 1, 0) });
            level.PutObject(new LevelObject { Id = "enemy_1", Kind = LevelObjectKind.EnemySpawn, Cell = new Int3(2, 1, 0), Item = "club_cube" });
            level.PutObject(new LevelObject { Id = "dummy_1", Kind = LevelObjectKind.EnemySpawn, Cell = new Int3(3, 1, 0), Item = VoxelPlayLayout.DummyType });
            level.PutObject(new LevelObject { Id = "hint_1", Kind = LevelObjectKind.Hint, Cell = new Int3(4, 1, 0), Item = "roll" });
            return level;
        }

        [Test]
        public void Runs_CompactAlongX_SortedByZThenX()
        {
            var z = Zone("zone_1", "start", (0, 0), (1, 0), (2, 0), (5, 0), (-1, 3), (0, 3));
            Assert.That(z.ToRuns(), Is.EqualTo(new[] { "0,0,3", "5,0,1", "-1,3,2" }));
            var back = new RevealZone();
            back.AddRuns(z.ToRuns());
            Assert.That(back.Cells, Is.EquivalentTo(z.Cells));
            back.AddRuns(new[] { "9,9" });
            Assert.That(back.Cells.Contains(new Column(9, 9)), Is.True, "длина не задана — 1");
        }

        [Test]
        public void File_RoundTrip_KeepsOrderAndTriggers()
        {
            var level = WithObjects();
            level.PutZone(Zone("zone_2", "chest_1", (3, 3), (4, 3)));
            level.PutZone(Zone("zone_1", "start", (0, 0)));
            var data = VoxelLevelData.From(level);
            Assert.That(data.Format, Is.EqualTo(VoxelLevelData.CurrentFormat));
            Assert.That(data.Zones.Select(z => z.Id), Is.EqualTo(new[] { "zone_2", "zone_1" }));
            Assert.That(data.Zones[0].Cells, Is.EqualTo(new[] { "3,3,2" }));
            var loaded = RoundTrip(level);
            Assert.That(loaded.Zones.Select(z => (z.Id, z.Trigger, z.Cells.Count)), Is.EqualTo(new[] { ("zone_2", "chest_1", 2), ("zone_1", "start", 1) }));
            Assert.That(loaded.Zones[1].OpenAtStart, Is.True);
        }

        [Test]
        public void File_NoZones_SectionNotWritten_OldFilesLoad()
        {
            var json = Serializer.Serialize(VoxelLevelData.From(new VoxelLevel()));
            Assert.That(json, Does.Not.Contain("Zones"));
            var v3 = @"{ ""format"": 3, ""name"": ""Old"", ""blocks"": [ ""0,0,0,F,0,,grass"" ] }";
            var level = ((VoxelLevelData)Serializer.Deserialize(v3, typeof(VoxelLevelData))).ToLevel();
            Assert.That(level.Zones, Is.Empty);
        }

        [Test]
        public void File_ReadsHandWrittenJson()
        {
            var json = @"{ ""format"": 4, ""name"": ""Z"", ""blocks"": [],
  ""zones"": [ { ""id"": ""zone_1"", ""trigger"": ""bonfire_1"", ""cells"": [ ""0,0,4"", ""0,1,4"" ] } ] }";
            var level = ((VoxelLevelData)Serializer.Deserialize(json, typeof(VoxelLevelData))).ToLevel();
            Assert.That(level.Zones, Has.Count.EqualTo(1));
            Assert.That(level.Zones[0].Cells, Has.Count.EqualTo(8));
            Assert.That(level.Zones[0].Trigger, Is.EqualTo("bonfire_1"));
        }

        [Test]
        public void Triggers_AllowedKinds()
        {
            var level = WithObjects();
            Assert.That(RevealTriggers.CanTrigger(level.FindObject("bonfire_1")), Is.True);
            Assert.That(RevealTriggers.CanTrigger(level.FindObject("chest_1")), Is.True);
            Assert.That(RevealTriggers.CanTrigger(level.FindObject("enemy_1")), Is.True);
            Assert.That(RevealTriggers.CanTrigger(level.FindObject("dummy_1")), Is.False, "манекен не умирает насовсем");
            Assert.That(RevealTriggers.CanTrigger(level.FindObject("hint_1")), Is.False);
        }

        [Test]
        public void Problems_ListedForEditors()
        {
            var level = WithObjects();
            level.PutZone(Zone("zone_1", "bonfire_1", (0, 0), (1, 0)));
            level.PutZone(Zone("zone_2", "hint_1", (1, 0), (2, 0)));
            level.PutZone(Zone("zone_3", null, (5, 5)));
            level.PutZone(Zone("zone_4", "gone_1"));
            level.PutZone(Zone("zone_5", "start", (7, 7)));
            level.PutObject(new LevelObject { Id = "pedestal_1", Kind = LevelObjectKind.WeaponPedestal, Cell = new Int3(8, 1, 0) });
            level.PutZone(Zone("zone_6", "pedestal_1", (8, 8)));
            var problems = RevealTriggers.Problems(level);
            Assert.That(problems, Has.Some.Contains("zone_2").And.Contains("не может"));
            Assert.That(problems, Has.Some.Contains("zone_3").And.Contains("нет триггера"));
            Assert.That(problems, Has.Some.Contains("zone_4").And.Contains("не найден"));
            Assert.That(problems, Has.Some.Contains("zone_4").And.Contains("нет клеток"));
            Assert.That(problems, Has.Some.Contains("zone_1 и zone_2"));
            Assert.That(problems, Has.Some.Contains("zone_6").And.Contains("не выбран предмет"));
            Assert.That(problems.Any(p => p.Contains("zone_5")), Is.False, "start — без предупреждений");
        }

        [Test]
        public void KeyDoor_IsTrigger_LineSharesIt_WarnsWithoutKey()
        {
            var level = WithObjects();
            level.PutObject(new LevelObject { Id = "keydoor_1", Kind = LevelObjectKind.KeyDoor, Cell = new Int3(0, 1, 5), Height = 3 });
            level.PutObject(new LevelObject { Id = "keydoor_2", Kind = LevelObjectKind.KeyDoor, Cell = new Int3(1, 1, 5), Height = 3 });
            Assert.That(RevealTriggers.CanTrigger(level.FindObject("keydoor_1")), Is.True);
            Assert.That(RevealTriggers.DoorLine(level, "keydoor_2"), Is.EquivalentTo(new[] { "keydoor_1", "keydoor_2" }));
            Assert.That(RevealTriggers.DoorLine(level, "chest_1"), Is.EqualTo(new[] { "chest_1" }));
            level.PutZone(Zone("zone_1", "keydoor_2", (0, 6)));
            Assert.That(RevealTriggers.Problems(level), Has.Some.Contains("zone_1").And.Contains("ключа"));
            // Ключ от соседней клетки той же широкой двери — подходит.
            var enemy = level.FindObject("enemy_1").Clone();
            enemy.Key = "keydoor_1";
            level.PutObject(enemy);
            Assert.That(RevealTriggers.Problems(level), Is.Empty);
        }

        [Test]
        public void IndexByColumn_FirstZoneWins_OutsideIsZero()
        {
            var level = WithObjects();
            level.PutZone(Zone("zone_1", "start", (0, 0), (1, 0)));
            level.PutZone(Zone("zone_2", "chest_1", (1, 0), (2, 0)));
            var map = RevealTriggers.IndexByColumn(level);
            Assert.That(map[new Column(0, 0)], Is.EqualTo(1));
            Assert.That(map[new Column(1, 0)], Is.EqualTo(1));
            Assert.That(map[new Column(2, 0)], Is.EqualTo(2));
            Assert.That(map.ContainsKey(new Column(9, 9)), Is.False);
        }

        [Test]
        public void Model_PutKeepsPlace_NewIdAndRemove()
        {
            var level = new VoxelLevel();
            level.PutZone(Zone(level.NewZoneId(), "start"));
            level.PutZone(Zone(level.NewZoneId(), "start"));
            Assert.That(level.Zones.Select(z => z.Id), Is.EqualTo(new[] { "zone_1", "zone_2" }));
            level.PutZone(Zone("zone_1", "chest_1", (1, 1)));
            Assert.That(level.Zones[0].Trigger, Is.EqualTo("chest_1"), "замена на месте — номер зоны не меняется");
            Assert.That(level.RemoveZone("zone_2"), Is.True);
            Assert.That(level.Zones, Has.Count.EqualTo(1));
        }
    }
}
