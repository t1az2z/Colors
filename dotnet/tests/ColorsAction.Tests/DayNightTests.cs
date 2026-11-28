using ColorsAction.Configs;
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
    /// <summary>Цикл дня и ночи: ход часов, переход через полночь, промотка у костра и меню после неё.</summary>
    public class DayNightTests
    {
        private static GameHost CreateHost() =>
            new GameHost(new ConsoleLogger(),
                new ConfigInstaller(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer()),
                new ColorsActionInstaller());

        [Test]
        public void Config_Loads_FifteenMinuteCycle()
        {
            var configs = new ConfigService(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer());
            var config = configs.Load<DayNightConfig>(DayNightConfig.Key);
            Assert.That(config.CycleMinutes, Is.EqualTo(15f));
            Assert.That(config.BonfireSkipHours, Is.EqualTo(3f));
            Assert.That(config.BonfireMenuFadeSeconds, Is.EqualTo(1f));
        }

        [Test]
        public void Clock_FullCycleTakesConfiguredMinutes_AndWrapsAtMidnight()
        {
            var clock = new WorldClock(new DayNightConfig { CycleMinutes = 15f, StartHour = 23f });
            clock.Tick(15f * 60f / 24f); // один игровой час
            Assert.That(clock.Hour, Is.EqualTo(0f).Within(1e-3f));
            Assert.That(clock.Day, Is.EqualTo(1));
            clock.Tick(15f * 60f / 2f);
            Assert.That(clock.Hour, Is.EqualTo(12f).Within(1e-2f));
        }

        [Test]
        public void Clock_StopsWhenNotAllowed()
        {
            var run = false;
            var clock = new WorldClock(new DayNightConfig { StartHour = 10f }, () => run);
            clock.Tick(100f);
            Assert.That(clock.Hour, Is.EqualTo(10f));
            run = true;
            clock.Tick(100f);
            Assert.That(clock.Hour, Is.GreaterThan(10f));
        }

        [Test]
        public void Skip_AdvancesGivenHoursOverGivenSeconds()
        {
            var clock = new WorldClock(new DayNightConfig { StartHour = 22f }, () => false);
            clock.BeginSkip(3f, 3f);
            Assert.That(clock.IsSkipping, Is.True);
            clock.Tick(1.5f);
            Assert.That(clock.Hour, Is.EqualTo(23.5f).Within(1e-3f));
            clock.Tick(10f);
            Assert.That(clock.IsSkipping, Is.False);
            Assert.That(clock.Hour, Is.EqualTo(1f).Within(1e-3f), "skip does not overshoot, runs even when the clock is stopped");
            Assert.That(clock.Day, Is.EqualTo(1));
        }

        [Test]
        public void Bonfire_SkipsThreeHours_ThenOpensMenu()
        {
            using var host = CreateHost();
            host.Start<BootState>();
            var clock = host.Container.Resolve<WorldClock>();
            clock.SetHour(9f);
            host.Events.Publish(new BonfireRestRequested("b"));
            Assert.That(host.States.Current, Is.InstanceOf<BonfireState>());
            Assert.That(host.Screens.IsOpen<BonfireScreenViewModel>(), Is.False, "menu waits for the time skip");
            Assert.That(((BonfireState)host.States.Current).Resting, Is.True);

            for (var i = 0; i < 200 && !host.Screens.IsOpen<BonfireScreenViewModel>(); i++)
                host.Tick(0.05f);
            Assert.That(host.Screens.IsOpen<BonfireScreenViewModel>(), Is.True);
            Assert.That(clock.Hour, Is.EqualTo(12f).Within(0.05f), "three hours forward");
        }
    }
}
