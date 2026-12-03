using System.Collections.Generic;
using System.IO;
using ColorsAction.Configs;
using ColorsAction.Level;
using ColorsAction.Progression;
using ColorsAction.States;
using ColorsAction.UI;
using ColorsAction.WorldTime;
using GameCore;
using GameCore.Config;
using GameCore.Hosting;
using GameCore.Newtonsoft;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>Отлёт камеры на раскрытие зоны: конфиг, подбор кадра, меню костра ждёт отлёта.</summary>
    public class RevealCinematicTests
    {
        private static string ConfigsRoot()
        {
            var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "Assets", "StreamingAssets", "Configs")))
                dir = dir.Parent;
            Assert.That(dir, Is.Not.Null);
            return Path.Combine(dir!.FullName, "Assets", "StreamingAssets", "Configs");
        }

        private static GameHost CreateHost() =>
            new GameHost(new ConsoleLogger(),
                new ConfigInstaller(new FileConfigSource(ConfigsRoot()), new NewtonsoftConfigSerializer()),
                new ColorsActionInstaller());

        private static RevealZone Square(int x0, int z0, int size)
        {
            var zone = new RevealZone { Id = "z", Trigger = "t" };
            for (int x = x0; x < x0 + size; x++)
                for (int z = z0; z < z0 + size; z++)
                    zone.Cells.Add(new Column(x, z));
            return zone;
        }

        [Test]
        public void Config_LoadsFromGame()
        {
            using var host = CreateHost();
            var config = host.Container.Resolve<ConfigService>().Load<RevealCinematicConfig>(RevealCinematicConfig.Key);
            Assert.That(config.Enabled, Is.True);
            Assert.That(config.Pitch, Is.GreaterThan(35f), "steeper than the normal camera");
            Assert.That(config.MaxDistance, Is.GreaterThanOrEqualTo(config.MinDistance));
            Assert.That(config.HoldFor(0.1f), Is.EqualTo(config.HoldMin));
            Assert.That(config.HoldFor(100f), Is.EqualTo(config.HoldMax));
        }

        [Test]
        public void Config_RejectsBrokenValues()
        {
            Assert.Throws<System.InvalidOperationException>(() => new RevealCinematicConfig { FlyOut = 0f }.OnConfigLoaded());
            Assert.Throws<System.InvalidOperationException>(() => new RevealCinematicConfig { RingStart = 1.5f }.OnConfigLoaded());
            Assert.Throws<System.InvalidOperationException>(() => new RevealCinematicConfig { MinDistance = 50f, MaxDistance = 40f }.OnConfigLoaded());
            Assert.DoesNotThrow(() => new RevealCinematicConfig().OnConfigLoaded());
        }

        [Test]
        public void Frame_LooksFromRingTowardZoneCenter_LimitedShift()
        {
            var config = new RevealCinematicConfig { FocusShift = 0.5f, MaxFocusShift = 3f };
            // Кольцо у края зоны 20×20, центр зоны в 10 м по X.
            var frame = RevealFraming.Frame(new[] { (0.5f, 10f) }, new[] { Square(0, 0, 20) }, config, 25f, 16f / 9f);
            Assert.That(frame.StartX, Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(frame.StartZ, Is.EqualTo(10f).Within(1e-4f));
            Assert.That(frame.EndX - frame.StartX, Is.EqualTo(3f).Within(1e-3f), "shift toward the centre, clamped to maxFocusShift");
            Assert.That(frame.EndZ, Is.EqualTo(10f).Within(1e-3f));
        }

        [Test]
        public void Frame_DistanceGrowsWithZone_WithinLimits()
        {
            var config = new RevealCinematicConfig();
            var small = RevealFraming.Frame(new[] { (2f, 2f) }, new[] { Square(0, 0, 4) }, config, 25f, 16f / 9f);
            var mid = RevealFraming.Frame(new[] { (10f, 10f) }, new[] { Square(0, 0, 20) }, config, 25f, 16f / 9f);
            var huge = RevealFraming.Frame(new[] { (100f, 100f) }, new[] { Square(0, 0, 200) }, config, 25f, 16f / 9f);
            Assert.That(small.Distance, Is.EqualTo(config.MinDistance), "small zone — not closer than minDistance");
            Assert.That(mid.Distance, Is.GreaterThan(small.Distance));
            Assert.That(huge.Radius, Is.EqualTo(config.MaxFitRadius), "huge zone is shown partly");
            Assert.That(huge.Distance, Is.LessThanOrEqualTo(config.MaxDistance));
        }

        [Test]
        public void Frame_SeveralRings_AverageOrigin()
        {
            var frame = RevealFraming.Frame(new[] { (0f, 0f), (10f, 4f) }, new List<RevealZone>(), new RevealCinematicConfig(), 25f, 1.5f);
            Assert.That(frame.StartX, Is.EqualTo(5f).Within(1e-4f));
            Assert.That(frame.StartZ, Is.EqualTo(2f).Within(1e-4f));
            Assert.That(frame.EndX, Is.EqualTo(5f).Within(1e-4f), "no cells — no shift");
        }

        [Test]
        public void DistanceFor_FitsCircleInNarrowLens()
        {
            var config = new RevealCinematicConfig { Pitch = 90f - 1e-3f, FitMargin = 1f, MinDistance = 0.1f, MaxDistance = 1000f };
            // Вид почти сверху, вертикальный угол 90°: круг радиуса 10 входит с расстояния 10.
            Assert.That(RevealFraming.DistanceFor(10f, config, 90f, 1f), Is.EqualTo(10f).Within(0.01f));
        }

        [Test]
        public void BonfireMenu_WaitsForRevealCinematic()
        {
            using var host = CreateHost();
            host.Start<BootState>();
            var gate = host.Container.Resolve<CinematicGate>();
            gate.Busy = true;
            host.Events.Publish(new BonfireRestRequested("b"));
            for (var i = 0; i < 200; i++)
                host.Tick(0.05f);
            Assert.That(host.Container.Resolve<WorldClock>().IsSkipping, Is.False, "time skip is over");
            Assert.That(host.Screens.IsOpen<BonfireScreenViewModel>(), Is.False, "menu waits for the fly-out");
            Assert.That(((BonfireState)host.States.Current).Resting, Is.True);

            gate.Busy = false;
            host.Tick(0.05f);
            Assert.That(host.Screens.IsOpen<BonfireScreenViewModel>(), Is.True, "menu opens after the fly-out");
        }
    }
}
