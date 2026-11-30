using System;
using System.Collections.Generic;
using System.Linq;
using ColorsAction.Combat;
using ColorsAction.Configs;
using ColorsAction.UI;
using GameCore.Config;
using GameCore.Newtonsoft;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>Экран смерти: DeathScreen.json, таймлайн, выбор паттерна без повторов, цвета убийцы и подсказки.</summary>
    public class DeathScreenTests
    {
        private static ConfigService Configs() =>
            new ConfigService(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer());

        [Test]
        public void Config_Loads_AtLeast30Patterns_NoProblems()
        {
            var config = Configs().Load<DeathScreenConfig>(DeathScreenConfig.Key);
            Assert.That(config.Enabled, Is.True);
            Assert.That(config.Patterns.Count(p => p.Enabled), Is.GreaterThanOrEqualTo(30));
            Assert.That(DeathPatterns.Problems(config), Is.Empty);
            // Все порядки и формы где-то использованы: иначе код шейдера мёртвый.
            foreach (DeathOrder order in Enum.GetValues(typeof(DeathOrder)))
                Assert.That(config.Patterns.Any(p => p.Order == order), $"order {order} is used");
            foreach (DeathShape shape in Enum.GetValues(typeof(DeathShape)))
                Assert.That(config.Patterns.Any(p => p.Shape == shape), $"shape {shape} is used");
            foreach (DeathSplit split in Enum.GetValues(typeof(DeathSplit)))
                Assert.That(config.Patterns.Any(p => p.Split == split), $"split {split} is used");
        }

        [Test]
        public void Config_DeathIsQuick()
        {
            var config = Configs().Load<DeathScreenConfig>(DeathScreenConfig.Key);
            var timeline = new DeathTimeline(config);
            Assert.That(timeline.ControlTime, Is.LessThanOrEqualTo(2f), "игрок снова управляет кубом быстрее, чем раньше (2.5 с)");
        }

        [Test]
        public void Timeline_CoversThenUncovers()
        {
            var config = new DeathScreenConfig { ShatterSeconds = 0.5f, CoverSeconds = 0.4f, HoldSeconds = 0.1f, UncoverSeconds = 0.4f, ControlAt = 0.5f };
            config.OnConfigLoaded();
            var t = new DeathTimeline(config);
            Assert.That(t.Progress(0.2f), Is.EqualTo(0f));
            Assert.That(t.Visible(0.2f), Is.False);
            Assert.That(t.Progress(0.7f), Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(t.Covered(0.85f), Is.False);
            Assert.That(t.Covered(0.9f), Is.True);
            Assert.That(t.Progress(0.95f), Is.EqualTo(1f));
            Assert.That(t.Progress(1.2f), Is.EqualTo(1.5f).Within(1e-4f));
            Assert.That(t.ControlTime, Is.EqualTo(1.2f).Within(1e-4f));
            Assert.That(t.Progress(5f), Is.EqualTo(2f));
            Assert.That(t.Done(1.4f), Is.True);
            Assert.That(t.Visible(1.4f), Is.False);
        }

        [Test]
        public void Picker_NoRepeatsWhileFreshOnesRemain()
        {
            var patterns = Enumerable.Range(0, 40).Select(i => new DeathPatternConfig { Id = "p" + i }).ToList();
            var picker = new DeathPatternPicker(patterns, 30, new Random(7));
            var seen = new List<string>();
            for (int i = 0; i < 31; i++)
                seen.Add(picker.Next().Id);
            Assert.That(seen.Distinct().Count(), Is.EqualTo(31), "31 смерть подряд — 31 разный паттерн");
            for (int i = 0; i < 200; i++)
            {
                var id = picker.Next().Id;
                Assert.That(seen.Skip(seen.Count - 30), Does.Not.Contain(id), "не повторяет последние 30");
                seen.Add(id);
            }
        }

        [Test]
        public void Picker_SkipsDisabledAndZeroWeight_SingleRepeats()
        {
            var patterns = new List<DeathPatternConfig>
            {
                new DeathPatternConfig { Id = "a" },
                new DeathPatternConfig { Id = "off", Enabled = false },
                new DeathPatternConfig { Id = "zero", Weight = 0f }
            };
            var picker = new DeathPatternPicker(patterns, 30, new Random(1));
            for (int i = 0; i < 5; i++)
                Assert.That(picker.Next().Id, Is.EqualTo("a"));
            Assert.That(new DeathPatternPicker(new List<DeathPatternConfig>(), 5, new Random(1)).Next(), Is.Null);
        }

        [Test]
        public void Picker_RespectsWeights()
        {
            var patterns = new List<DeathPatternConfig>
            {
                new DeathPatternConfig { Id = "heavy", Weight = 9f },
                new DeathPatternConfig { Id = "light", Weight = 1f }
            };
            var picker = new DeathPatternPicker(patterns, 0, new Random(3));
            var heavy = Enumerable.Range(0, 2000).Count(_ => picker.Next().Id == "heavy");
            Assert.That(heavy, Is.InRange(1700, 1900));
        }

        [Test]
        public void Colors_KillerAndOppositeOnWheel()
        {
            var wheel = new ColorWheel(Configs().Load<CombatConfig>(ConfigKeys.Combat));
            var red = DeathColors.Resolve(wheel, "red");
            Assert.That(red.Killer, Is.EqualTo("red"));
            Assert.That(red.Counter, Is.EqualTo("green"));
            Assert.That(DeathColors.Resolve(wheel, "orange").Counter, Is.EqualTo("blue"));
            Assert.That(DeathColors.Resolve(wheel, null).Killer, Is.Null);
            Assert.That(DeathColors.Resolve(wheel, "none").Killer, Is.Null);
            var teal = DeathColors.Resolve(wheel, "teal");
            Assert.That(teal.Killer, Is.EqualTo("teal"));
            Assert.That(teal.Counter, Is.Null, "цвета нет на круге — вторая половина нейтральная");
        }

        [Test]
        public void Problems_FindsDuplicatesAndCubeOutsideHex()
        {
            var config = new DeathScreenConfig
            {
                Patterns = new List<DeathPatternConfig>
                {
                    new DeathPatternConfig { Id = "a" },
                    new DeathPatternConfig { Id = "a" },
                    new DeathPatternConfig { Id = "b", Shape = DeathShape.Cube },
                    new DeathPatternConfig { Id = "c", Grid = DeathGrid.Hex }
                }
            };
            Assert.That(DeathPatterns.Problems(config).Count, Is.EqualTo(3));
        }
    }
}
