using System.Collections.Generic;
using System.Linq;
using ColorsAction.Configs;
using ColorsAction.Inventory;
using ColorsAction.Level;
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

        [Test]
        public void RevealConfig_LoadsAndClampsDuration()
        {
            var config = Configs().Load<RevealConfig>(RevealConfig.Key);
            Assert.That(config.Speed, Is.GreaterThan(0f));
            Assert.That(config.DurationFor(0.1f), Is.EqualTo(config.MinDuration));
            Assert.That(config.DurationFor(1000f), Is.EqualTo(config.MaxDuration));
        }

        [Test]
        public void RevealTestLevel_HasThreeTriggeredZonesAndStart_NoProblems()
        {
            var level = Configs().Load<VoxelLevelData>("VoxelLevels/RevealTest").ToLevel();
            Assert.That(level.Zones.Select(z => z.Trigger), Is.EqualTo(new[] { "start", "bonfire_1", "chest_1", "enemyspawn_1" }));
            Assert.That(RevealTriggers.Problems(level), Is.Empty);
            var layout = VoxelPlayLayout.ToLevelConfig(level, null);
            Assert.That(layout.Enemies.Single().Id, Is.EqualTo("enemyspawn_1"), "у врага в игре есть id объекта — по нему его смерть раскрывает зону");
        }
    }
}
