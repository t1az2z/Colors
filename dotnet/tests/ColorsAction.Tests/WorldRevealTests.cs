using System.Collections.Generic;
using System.Linq;
using ColorsAction.Configs;
using ColorsAction.Inventory;
using ColorsAction.Level;
using ColorsAction.Save;
using GameCore.Config;
using GameCore.Events;
using GameCore.Newtonsoft;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>Раскрытие мира в игре: <see cref="WorldReveal"/>, Reveal.json, тестовая карта RevealTest.</summary>
    public class WorldRevealTests
    {
        private static ConfigService Configs() =>
            new ConfigService(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer());

        private static GameSession Session()
        {
            var configs = Configs();
            return new GameSession(configs, new ItemDatabase(configs), new EventBus());
        }

        private static VoxelLevel Level()
        {
            var level = new VoxelLevel();
            level.PutObject(new LevelObject { Id = "bonfire_1", Kind = LevelObjectKind.Bonfire, Cell = new Int3(0, 1, 0) });
            level.PutObject(new LevelObject { Id = "chest_1", Kind = LevelObjectKind.Chest, Cell = new Int3(10, 1, 0) });
            level.PutObject(new LevelObject { Id = "item_1", Kind = LevelObjectKind.Item, Cell = new Int3(20, 1, 0), Item = "flask" });
            level.PutObject(new LevelObject { Id = "door_1", Kind = LevelObjectKind.ShortcutDoor, Cell = new Int3(30, 1, 0) });
            foreach (var (id, trigger, x) in new[] { ("z_start", "start", 40), ("z_bonfire", "bonfire_1", 0), ("z_chest", "chest_1", 10), ("z_item", "item_1", 20), ("z_door", "door_1", 30), ("z_bonfire2", "bonfire_1", 50) })
            {
                var zone = new RevealZone { Id = id, Trigger = trigger };
                for (int i = 0; i < 4; i++)
                    zone.Cells.Add(new Column(x + i, 0));
                level.PutZone(zone);
            }

            return level;
        }

        [Test]
        public void StartZonesOpen_OthersAndOutsideClosed()
        {
            var reveal = new WorldReveal(Level(), Session());
            Assert.That(reveal.AllOpen, Is.False);
            Assert.That(reveal.IsRevealed(reveal.IndexOf("z_start")), Is.True);
            Assert.That(reveal.IsRevealed(reveal.IndexOf("z_bonfire")), Is.False);
            Assert.That(reveal.IsRevealed(0), Is.False, "вне зон — серый мир");
        }

        [Test]
        public void LevelWithoutZones_AllOpen()
        {
            var reveal = new WorldReveal(new VoxelLevel(), Session());
            Assert.That(reveal.AllOpen, Is.True);
            Assert.That(reveal.IsRevealed(0), Is.True);
        }

        [Test]
        public void Fire_RevealsAllZonesOfTrigger_Once()
        {
            var session = Session();
            var reveal = new WorldReveal(Level(), session);
            var fired = new List<(int, string, bool)>();
            reveal.Revealed += (i, z, a) => fired.Add((i, z.Id, a));
            Assert.That(reveal.Fire("bonfire_1"), Is.EqualTo(2), "две зоны у одного костра");
            Assert.That(fired.Select(f => f.Item2), Is.EqualTo(new[] { "z_bonfire", "z_bonfire2" }));
            Assert.That(fired.All(f => f.Item3), Is.True, "с анимацией");
            Assert.That(session.RevealedZones, Is.EquivalentTo(new[] { "z_bonfire", "z_bonfire2" }));
            Assert.That(reveal.Fire("bonfire_1"), Is.Zero, "второй отдых ничего не меняет");
            Assert.That(reveal.Fire("start"), Is.Zero);
            Assert.That(reveal.Fire("unknown"), Is.Zero);
        }

        [Test]
        public void Check_ReadsSessionSets()
        {
            var session = Session();
            var reveal = new WorldReveal(Level(), session);
            Assert.That(reveal.Check(), Is.Zero);
            session.OpenedChests.Add("chest_1");
            session.PickedItems.Add("item_1");
            session.OpenedShortcuts.Add("door_1");
            Assert.That(reveal.Check(), Is.EqualTo(3));
            Assert.That(reveal.IsRevealed(reveal.IndexOf("z_chest")) && reveal.IsRevealed(reveal.IndexOf("z_item")) && reveal.IsRevealed(reveal.IndexOf("z_door")), Is.True);
            Assert.That(reveal.IsRevealed(reveal.IndexOf("z_bonfire")), Is.False, "костёр — только событием отдыха");
            Assert.That(reveal.Check(), Is.Zero);
        }

        /// <summary>Линия из трёх дверей вплотную (x = 0..2, лицом в +Z) и зона, привязанная к средней.</summary>
        private static VoxelLevel DoorLineLevel(LevelObjectKind kind)
        {
            var level = new VoxelLevel();
            for (int x = 0; x < 3; x++)
                level.PutObject(new LevelObject { Id = "d" + x, Kind = kind, Cell = new Int3(x, 1, 0), Height = 3 });
            // Отдельная дверь в стороне — не из линии.
            level.PutObject(new LevelObject { Id = "far", Kind = kind, Cell = new Int3(10, 1, 0), Height = 3 });
            var zone = new RevealZone { Id = "z_line", Trigger = "d1" };
            zone.Cells.Add(new Column(0, 5));
            level.PutZone(zone);
            return level;
        }

        [Test]
        public void BossZone_RevealedByPickingUpTheDrop_NotByVictory()
        {
            var level = new VoxelLevel();
            level.PutObject(new LevelObject { Id = "boss_1", Kind = LevelObjectKind.Boss, Cell = new Int3(0, 1, 0), Item = "golem" });
            var zone = new RevealZone { Id = "z_boss", Trigger = "boss_1" };
            zone.Cells.Add(new Column(0, 5));
            level.PutZone(zone);
            var session = Session();
            var reveal = new WorldReveal(level, session);
            session.DefeatedBosses.Add("boss_1");
            Assert.That(reveal.Check(), Is.Zero, "победа ещё не раскрывает зону — награда лежит на земле");
            session.PickedItems.Add(LevelBoss.DropSaveIdOf("boss_1"));
            Assert.That(reveal.Check(), Is.EqualTo(1), "подобран зелёный осколок — зона босса раскрыта");
            Assert.That(session.RevealedZones, Is.EquivalentTo(new[] { "z_boss" }));
        }

        [Test]
        public void PlacedGreenShard_RevealsZoneOnPickup()
        {
            var level = new VoxelLevel();
            level.PutObject(new LevelObject { Id = "shard_1", Kind = LevelObjectKind.Item, Cell = new Int3(0, 1, 0), Item = "green_shard" });
            var zone = new RevealZone { Id = "z_shard", Trigger = "shard_1" };
            zone.Cells.Add(new Column(0, 5));
            level.PutZone(zone);
            Assert.That(RevealTriggers.Problems(level), Is.Empty, "осколок на карте — подходящий триггер");
            var layout = VoxelPlayLayout.ToLevelConfig(level, null);
            Assert.That(layout.Items.Single().SaveId, Is.EqualTo("shard_1"), "подбор пишется по id объекта");
            var session = Session();
            var reveal = new WorldReveal(level, session);
            Assert.That(reveal.Check(), Is.Zero);
            session.PickedItems.Add("shard_1");
            Assert.That(reveal.Check(), Is.EqualTo(1), "подобран осколок — зона раскрыта");
        }

        [Test]
        public void GreenShard_PlaysPickupScene()
        {
            var configs = Configs();
            var items = new ItemDatabase(configs);
            var scene = configs.Load<PickupSequenceConfig>(PickupSequenceConfig.Key);
            Assert.That(scene.Plays(items.Get("green_shard"), false), Is.True, "награда босса подбирается сценой, как фласка");
            Assert.That(scene.Plays(items.Get("green_shard"), true), Is.False, "второй осколок — без сцены");
            Assert.That(scene.Plays(items.Get("metal"), false), Is.False, "обычный ресурс — без сцены");
        }

        [Test]
        public void KeyDoorLine_AnyDoorOpened_RevealsZone()
        {
            var session = Session();
            var reveal = new WorldReveal(DoorLineLevel(LevelObjectKind.KeyDoor), session);
            session.OpenedKeyDoors.Add("far");
            Assert.That(reveal.Check(), Is.Zero, "дверь не из линии");
            session.OpenedKeyDoors.Add("d2");
            Assert.That(reveal.Check(), Is.EqualTo(1), "открыта крайняя дверь линии — триггер на средней выполнен");
            Assert.That(session.RevealedZones, Is.EquivalentTo(new[] { "z_line" }));
            Assert.That(reveal.Check(), Is.Zero);
        }

        [Test]
        public void ShortcutDoorLine_AnyDoorOpenedOrFired_RevealsZone()
        {
            var session = Session();
            var reveal = new WorldReveal(DoorLineLevel(LevelObjectKind.ShortcutDoor), session);
            Assert.That(reveal.Fire("far"), Is.Zero);
            Assert.That(reveal.Fire("d0"), Is.EqualTo(1), "событие любой двери линии");
            var other = Session();
            var reveal2 = new WorldReveal(DoorLineLevel(LevelObjectKind.ShortcutDoor), other);
            other.OpenedShortcuts.Add("d0");
            Assert.That(reveal2.Check(), Is.EqualTo(1));
        }

        [Test]
        public void KeyDoorLine_SaveWithOneOpenedCell_RevealsZoneAfterLoad()
        {
            var session = Session();
            session.OpenedKeyDoors.Add("d0");
            var data = SaveSnapshot.Capture(session, null, "VoxelLevels/Test");
            Assert.That(data.Levels["VoxelLevels/Test"].Zones, Is.Empty, "зона ещё не раскрыта — в сохранении только дверь");
            var loaded = Session();
            SaveSnapshot.Apply(data, loaded, null, "VoxelLevels/Test", new ItemDatabase(Configs()));
            var reveal = new WorldReveal(DoorLineLevel(LevelObjectKind.KeyDoor), loaded);
            var animated = new List<bool>();
            reveal.Revealed += (i, z, a) => animated.Add(a);
            Assert.That(reveal.Check(false), Is.EqualTo(1), "после загрузки зона узнаётся по любой открытой клетке линии");
            Assert.That(animated, Is.EqualTo(new[] { false }), "из сохранения — без анимации");

            var again = Session();
            SaveSnapshot.Apply(SaveSnapshot.Capture(loaded, null, "VoxelLevels/Test"), again, null, "VoxelLevels/Test", new ItemDatabase(Configs()));
            Assert.That(again.RevealedZones, Is.EquivalentTo(new[] { "z_line" }), "раскрытая зона уходит в сохранение");
        }

        [Test]
        public void SavedZones_RevealedWithoutEvent()
        {
            var session = Session();
            session.RevealedZones.Add("z_chest");
            var reveal = new WorldReveal(Level(), session);
            Assert.That(reveal.IsRevealed(reveal.IndexOf("z_chest")), Is.True);
        }

        [Test]
        public void OriginAndMaxRadius()
        {
            var level = Level();
            var reveal = new WorldReveal(level, Session());
            var zone = level.FindZone("z_chest");
            Assert.That(reveal.Origin(zone), Is.EqualTo(new Int3(10, 1, 0)));
            Assert.That(reveal.Origin(level.FindZone("z_start")), Is.Null);
            // Столбцы 10..13 в ряду 0, центр кольца — середина клетки (10.5, 0.5): дальний угол (14, 0) или (14, 1).
            Assert.That(WorldReveal.MaxRadius(zone, 10.5f, 0.5f), Is.EqualTo((float)System.Math.Sqrt(3.5 * 3.5 + 0.5 * 0.5)).Within(1e-4f));
        }

        /// <summary>Мост с якорем (12, 0, 2) по +X: середина — первая клетка дальней створки, средний ряд, (8, 0, 3).</summary>
        private static VoxelLevel BridgeLevel()
        {
            var level = new VoxelLevel();
            level.PutObject(new LevelObject { Id = "drawbridge_1", Kind = LevelObjectKind.DrawBridge, Cell = new Int3(12, 0, 2), Height = 4 });
            var zone = new RevealZone { Id = "z_far", Trigger = "drawbridge_1" };
            for (int x = 4; x < 18; x++)
                zone.Cells.Add(new Column(x, 3));
            level.PutZone(zone);
            return level;
        }

        [Test]
        public void DrawBridge_IsTrigger_RingFromBridgeMiddle()
        {
            var level = BridgeLevel();
            Assert.That(RevealTriggers.CanTrigger(level.FindObject("drawbridge_1")), Is.True);
            Assert.That(RevealTriggers.Problems(level), Is.Empty);
            var reveal = new WorldReveal(level, Session());
            Assert.That(reveal.Origin(level.FindZone("z_far")), Is.EqualTo(new Int3(8, 0, 3)), "не якорь (12, 0, 2), а место, где ложится створка");
            Assert.That(WorldReveal.BridgeMiddle(new Int3(2, 0, 12), 270f), Is.EqualTo(new Int3(1, 0, 8)), "мост по +Z: начало (2, 0, 4), ширина по −X");
        }

        [Test]
        public void DrawBridge_LoweredInPlay_WaitsForLanding_LoadedOpensQuietly()
        {
            var session = Session();
            var reveal = new WorldReveal(BridgeLevel(), session);
            var fired = new List<bool>();
            reveal.Revealed += (i, z, animate) => fired.Add(animate);
            // Цепи порваны — мост уже в OpenedBridges, но зона ждёт удара створки о берег (Fire из DrawBridge).
            session.OpenedBridges.Add("drawbridge_1");
            Assert.That(reveal.Check(), Is.Zero, "в игре опрос наборов мост не раскрывает");
            Assert.That(reveal.Fire("drawbridge_1"), Is.EqualTo(1));
            Assert.That(fired, Is.EqualTo(new[] { true }));

            // Загрузка: мост опущен в сохранении — зона открыта сразу, без анимации.
            var loaded = Session();
            loaded.OpenedBridges.Add("drawbridge_1");
            var again = new WorldReveal(BridgeLevel(), loaded);
            var quiet = new List<bool>();
            again.Revealed += (i, z, animate) => quiet.Add(animate);
            Assert.That(again.Check(false), Is.EqualTo(1));
            Assert.That(quiet, Is.EqualTo(new[] { false }));
            Assert.That(again.IsRevealed(again.IndexOf("z_far")), Is.True);
        }

        [Test]
        public void VerticalSlice3_BridgeRevealsItsSurroundings()
        {
            var level = Configs().Load<VoxelLevelData>("VoxelLevels/VerticalSlice3").ToLevel();
            var zone = level.FindZone("BridgeZone");
            Assert.That(zone, Is.Not.Null);
            Assert.That(zone.Trigger, Is.EqualTo("drawbridge_1"));
            var middle = WorldReveal.BridgeMiddle(level.FindObject("drawbridge_1").Cell, level.FindObject("drawbridge_1").Yaw);
            Assert.That(zone.Cells.Contains(new Column(middle.X, middle.Z)), Is.True, "середина моста в его зоне");
            Assert.That(RevealTriggers.Problems(level).Where(p => p.Contains("BridgeZone")), Is.Empty);
        }

        [Test]
        public void RevealConfig_LoadsAndClampsDuration()
        {
            var config = Configs().Load<RevealConfig>(RevealConfig.Key);
            Assert.That(config.Speed, Is.GreaterThan(0f));
            Assert.That(config.DurationFor(0.1f), Is.EqualTo(config.MinDuration));
            Assert.That(config.DurationFor(1000f), Is.EqualTo(config.MaxDuration));
        }

        [Test]
        public void RevealTestLevel_HasFourTriggeredZonesAndStart_NoProblems()
        {
            var level = Configs().Load<VoxelLevelData>("VoxelLevels/RevealTest").ToLevel();
            Assert.That(level.Zones.Select(z => z.Trigger), Is.EqualTo(new[] { "start", "bonfire_1", "chest_1", "enemyspawn_1", "item_shard" }));
            Assert.That(RevealTriggers.Problems(level), Is.Empty);
            var layout = VoxelPlayLayout.ToLevelConfig(level, null);
            Assert.That(layout.Enemies.Single().Id, Is.EqualTo("enemyspawn_1"), "у врага в игре есть id объекта — по нему его смерть раскрывает зону");
        }
    }
}
