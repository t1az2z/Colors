using System.Linq;
using ColorsAction.Configs;
using ColorsAction.Level;
using GameCore.Config;
using GameCore.Newtonsoft;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>Пятна вокруг костров (<see cref="RevealSpots"/>, Reveal.json <c>bonfire</c>).</summary>
    public class RevealSpotTests
    {
        private static ConfigService Configs() =>
            new ConfigService(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer());

        private static VoxelLevel Level(bool withZone = true)
        {
            var level = new VoxelLevel();
            for (int x = -4; x <= 4; x++)
            for (int z = -4; z <= 4; z++)
                level.Set(new Int3(x, 0, z), new Block(BlockShape.Full, surface: x < 3 ? "grass" : null));
            level.PutObject(new LevelObject { Id = "bonfire_1", Kind = LevelObjectKind.Bonfire, Cell = new Int3(0, 1, 0) });
            level.PutObject(new LevelObject { Id = "bonfire_boss", Kind = LevelObjectKind.Bonfire, Cell = new Int3(3, 1, 3), BeforeBoss = true });
            level.PutObject(new LevelObject { Id = "chest_1", Kind = LevelObjectKind.Chest, Cell = new Int3(-3, 1, -3) });
            if (withZone)
            {
                var zone = new RevealZone { Id = "z", Trigger = "bonfire_1" };
                zone.Cells.Add(new Column(0, 0));
                level.PutZone(zone);
            }

            return level;
        }

        [Test]
        public void Config_HasBonfireRadiusAboutTwoCells()
        {
            var config = Configs().Load<RevealConfig>(RevealConfig.Key);
            Assert.That(config.Bonfire.Radius, Is.InRange(1.5f, 2.5f));
            Assert.That(config.Bonfire.Noise, Is.GreaterThan(0f), "рваная кромка");
        }

        [Test]
        public void Config_LightOfClosedZones_ColdAndModerate()
        {
            var light = Configs().Load<RevealConfig>(RevealConfig.Key).Light;
            Assert.That(light.Enabled, Is.True);
            var cold = SurfaceColor.ParseOrWhite(light.Cold);
            var warm = SurfaceColor.ParseOrWhite(light.Warm);
            Assert.That(cold.B, Is.GreaterThan(cold.R), "закрытое — холоднее");
            Assert.That(warm.R, Is.GreaterThan(warm.B), "раскрытое — теплее");
            Assert.That(cold.R, Is.GreaterThan(0.75f), "умеренно, не синий фильтр");
            Assert.That(light.Flatten, Is.InRange(0.1f, 0.6f));
            Assert.That(light.ShadowLift, Is.InRange(0f, 0.6f));
        }

        [Test]
        public void Config_ClosedZonesPaler_OpenSlightlyRicher()
        {
            var light = Configs().Load<RevealConfig>(RevealConfig.Key).Light;
            Assert.That(light.ClosedSaturation, Is.InRange(0.3f, 0.9f), "закрытое заметно бледнее, но не ч/б");
            Assert.That(light.OpenSaturation, Is.InRange(1f, 1.25f), "раскрытое — лёгкий подъём");
            Assert.That(light.Flatten, Is.GreaterThanOrEqualTo(0.4f), "свет закрытых зон заметно ровнее");
            Assert.That(light.ShadowLift, Is.GreaterThanOrEqualTo(0.3f), "тени закрытых зон заметно бледнее");
        }

        [Test]
        public void LightConfig_SaturationClamped()
        {
            var c = new RevealConfig { Light = new RevealLightConfig { ClosedSaturation = -1f, OpenSaturation = 5f } };
            c.OnConfigLoaded();
            Assert.That(c.Light.ClosedSaturation, Is.EqualTo(0f));
            Assert.That(c.Light.OpenSaturation, Is.EqualTo(1.5f));
            c = new RevealConfig { Light = new RevealLightConfig { ClosedSaturation = 2f, OpenSaturation = 0.5f } };
            c.OnConfigLoaded();
            Assert.That(c.Light.ClosedSaturation, Is.EqualTo(1f), "закрытое не ярче исходного");
            Assert.That(c.Light.OpenSaturation, Is.EqualTo(1f), "раскрытое не бледнее исходного");
        }

        [Test]
        public void LightConfig_ClosedNeutralClampedAndOnInShippedConfig()
        {
            var c = new RevealConfig { Light = new RevealLightConfig { ClosedNeutral = 3f } };
            c.OnConfigLoaded();
            Assert.That(c.Light.ClosedNeutral, Is.EqualTo(1f));
            c = new RevealConfig { Light = new RevealLightConfig { ClosedNeutral = -1f } };
            c.OnConfigLoaded();
            Assert.That(c.Light.ClosedNeutral, Is.EqualTo(0f));
            var light = Configs().Load<RevealConfig>(RevealConfig.Key).Light;
            Assert.That(light.ClosedNeutral, Is.GreaterThanOrEqualTo(0.8f), "в закрытых зонах время суток не перекрашивает мост и ящики");
        }

        [Test]
        public void LightConfig_ClosedObjectTintGreyerThanWhiteAndBadValueIsWhite()
        {
            var light = Configs().Load<RevealConfig>(RevealConfig.Key).Light;
            Assert.That(SurfaceColor.TryParse(light.ClosedObjectTint, out var tint), Is.True);
            Assert.That(tint.R, Is.InRange(0.45f, 0.9f), "(линейное) объекты закрытых зон серее белого, но не тёмные");
            var c = new RevealConfig { Light = new RevealLightConfig { ClosedObjectTint = "grey" } };
            c.OnConfigLoaded();
            Assert.That(c.Light.ClosedObjectTint, Is.EqualTo("#FFFFFF"));
        }

        [Test]
        public void LightConfig_BadValuesNormalized()
        {
            var c = new RevealConfig { Light = new RevealLightConfig { Cold = "blue", Flatten = 3f, Mid = -1f } };
            c.OnConfigLoaded();
            Assert.That(c.Light.Cold, Is.EqualTo("#FFFFFF"));
            Assert.That(c.Light.Flatten, Is.EqualTo(1f));
            Assert.That(c.Light.Mid, Is.GreaterThan(0f));
        }

        [Test]
        public void EveryBonfire_IncludingBeforeBoss_GetsSpotAtFloorTop()
        {
            var spots = RevealSpots.Bonfires(Level(), new RevealSpotConfig { Radius = 2f });
            Assert.That(spots, Has.Count.EqualTo(2), "оба костра, сундук — нет");
            Assert.That(spots[0].X, Is.EqualTo(0.5f));
            Assert.That(spots[0].Z, Is.EqualTo(0.5f));
            Assert.That(spots[0].Y, Is.EqualTo(1f), "верх пола под костром");
            Assert.That(spots[0].Radius, Is.EqualTo(2f));
        }

        [Test]
        public void LevelWithoutZones_NoSpots_NothingChanges()
        {
            Assert.That(RevealSpots.Bonfires(Level(withZone: false), new RevealSpotConfig()), Is.Empty);
        }

        [Test]
        public void ZeroRadius_NoSpots()
        {
            Assert.That(RevealSpots.Bonfires(Level(), new RevealSpotConfig { Radius = 0f }), Is.Empty);
        }

        [Test]
        public void Unpainted_ListsGreyboxTopsInCircle()
        {
            var level = Level();
            var spots = RevealSpots.Bonfires(level, new RevealSpotConfig { Radius = 2f });
            Assert.That(RevealSpots.Unpainted(level, spots[0], 0.6f), Is.Empty, "у первого костра всё раскрашено (x < 3)");
            var grey = RevealSpots.Unpainted(level, spots[1], 0.6f);
            Assert.That(grey, Is.Not.Empty, "у второго — грейбокс без поверхности");
            Assert.That(grey.All(c => c.Y == 0));
        }

        [Test]
        public void RevealTestLevel_BonfiresGetSpots()
        {
            var level = Configs().Load<VoxelLevelData>("VoxelLevels/RevealTest").ToLevel();
            var config = Configs().Load<RevealConfig>(RevealConfig.Key).Bonfire;
            var spots = RevealSpots.Bonfires(level, config);
            Assert.That(spots.Count, Is.EqualTo(level.Objects.Count(o => o.Kind == LevelObjectKind.Bonfire)));
            Assert.That(spots, Is.Not.Empty);
            foreach (var s in spots)
                TestContext.Out.WriteLine($"{s}: без раскраски {RevealSpots.Unpainted(level, s, config.HeightTolerance).Count}");
        }
    }
}
