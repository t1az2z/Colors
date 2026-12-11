using System.Collections.Generic;
using System.IO;
using System.Linq;
using ColorsAction.Combat;
using ColorsAction.Configs;
using ColorsAction.Progression;
using ColorsAction.Status;
using GameCore;
using GameCore.Config;
using GameCore.Hosting;
using GameCore.Newtonsoft;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>
    /// Прокачка кинжалов: яд копится стаками (<see cref="PoisonRules"/>), на 6 стаках взрывается — урон только носителю;
    /// со 2-го апгрейда тикает, линейно по стакам; 4-й удар (добивающий после паузы) оглушает и даёт ещё 2 стака;
    /// рипост после парирования у кинжалов сам.
    /// </summary>
    public class PoisonTests
    {
        private sealed class Target : IStatusTarget
        {
            public readonly List<float> Hits = new List<float>();
            public void TakeStatusDamage(float amount, StatusEffect source) => Hits.Add(amount);
        }

        private static StatusEffectsConfig Config(float duration = 4f, int maxStacks = 6)
        {
            var config = new StatusEffectsConfig
            {
                Effects = new Dictionary<string, StatusEffectConfig>
                {
                    ["stun"] = new StatusEffectConfig { Kind = StatusEffectKinds.Stun, Duration = 1f },
                    ["poison"] = new StatusEffectConfig
                    {
                        Kind = StatusEffectKinds.Poison, Duration = duration, Stacking = StatusStacking.Stack, MaxStacks = maxStacks
                    }
                }
            };
            config.OnConfigLoaded();
            return config;
        }

        private static void Run(StatusEffects status, float seconds)
        {
            for (float t = 0; t < seconds - 0.0001f; t += 0.02f)
                status.Tick(0.02f);
        }

        private static string ConfigsRoot()
        {
            var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "Assets", "StreamingAssets", "Configs")))
                dir = dir.Parent;
            Assert.That(dir, Is.Not.Null);
            return Path.Combine(dir!.FullName, "Assets", "StreamingAssets", "Configs");
        }

        private static GameHost Host() => new GameHost(new ConsoleLogger(),
            new ConfigInstaller(new FileConfigSource(ConfigsRoot()), new NewtonsoftConfigSerializer()),
            new ColorsActionInstaller());

        [Test]
        public void Stacks_Accumulate_BurstAtSix_DamagesCarrierOnly()
        {
            var poison = new PoisonConfig { BurstStacks = 6, BurstDamagePerStack = 2f };
            var target = new Target();
            var status = new StatusEffects(Config(), target);
            for (int i = 1; i <= 5; i++)
            {
                var hit = PoisonRules.Apply(status, poison, 1, 1f, ticks: false);
                Assert.That(hit.Burst, Is.False);
                Assert.That(hit.Stacks, Is.EqualTo(i));
            }

            var burst = PoisonRules.Apply(status, poison, 1, 1.5f, ticks: false);
            Assert.That(burst.Burst, Is.True, "6th stack bursts");
            Assert.That(burst.BurstStacks, Is.EqualTo(6));
            Assert.That(burst.BurstDamage, Is.EqualTo(2f * 6 * 1.5f).Within(0.001f), "2 per stack × colour");
            Assert.That(PoisonRules.Current(status, poison), Is.EqualTo(0), "poison is removed by the burst");
            Assert.That(target.Hits, Is.Empty, "the burst damage is dealt by the caller, not as a tick");
        }

        [Test]
        public void FinisherStacks_CanBurstAtOnce()
        {
            var poison = new PoisonConfig();
            var status = new StatusEffects(Config());
            PoisonRules.Apply(status, poison, 1, 1f, false);
            PoisonRules.Apply(status, poison, 1, 1f, false);
            PoisonRules.Apply(status, poison, 1, 1f, false);
            var hit = PoisonRules.Apply(status, poison, 3, 1f, false);
            Assert.That(hit.Burst, Is.True, "3 + 3 stacks reach 6");
            Assert.That(hit.BurstDamage, Is.EqualTo(12f).Within(0.001f));
        }

        [Test]
        public void Poison_Expires_AfterFourSeconds()
        {
            var poison = new PoisonConfig();
            var status = new StatusEffects(Config());
            PoisonRules.Apply(status, poison, 2, 1f, false);
            Run(status, 3.9f);
            Assert.That(PoisonRules.Current(status, poison), Is.EqualTo(2));
            PoisonRules.Apply(status, poison, 1, 1f, false);
            Run(status, 3.9f);
            Assert.That(PoisonRules.Current(status, poison), Is.EqualTo(3), "a new stack refreshes the timer");
            Run(status, 0.2f);
            Assert.That(PoisonRules.Current(status, poison), Is.EqualTo(0));
        }

        [Test]
        public void WithoutTickUpgrade_NoDamage_WithIt_LinearPerStack()
        {
            var poison = new PoisonConfig { TickDamagePerStack = 1f, TickInterval = 1f, BurstStacks = 0 };
            var target = new Target();
            var status = new StatusEffects(Config(duration: 10f), target);
            PoisonRules.Apply(status, poison, 3, 1f, ticks: false);
            Run(status, 2.5f);
            Assert.That(target.Hits, Is.Empty, "tier 1: poison does not tick");

            PoisonRules.Apply(status, poison, 1, 2f, ticks: true);
            Run(status, 1.01f);
            Assert.That(target.Hits, Has.Count.EqualTo(1));
            Assert.That(target.Hits[0], Is.EqualTo(1f * 4 * 2f).Within(0.001f), "1 per stack × 4 stacks × colour 2");
            PoisonRules.Apply(status, poison, 2, 2f, ticks: true);
            Run(status, 1f);
            Assert.That(target.Hits.Last(), Is.EqualTo(1f * 6 * 2f).Within(0.001f), "more stacks — more damage");
            var effect = (PoisonEffect)status.Get("poison");
            Assert.That(effect.TickCount, Is.EqualTo(2));
        }

        [Test]
        public void Configs_DaggersPoison_FinisherAndAutoRiposte()
        {
            using var host = Host();
            var configs = host.Container.Resolve<ConfigService>();
            var daggers = configs.LoadTable<ItemConfig>(ConfigKeys.Items).Get("daggers");
            var poison = daggers.Poison;
            Assert.That(poison, Is.Not.Null);
            Assert.That(poison.Upgrade, Is.EqualTo(1));
            Assert.That(poison.TickUpgrade, Is.EqualTo(2));
            Assert.That(poison.BurstStacks, Is.EqualTo(6));
            Assert.That(poison.BurstDamagePerStack, Is.EqualTo(2f));

            var status = configs.Load<StatusEffectsConfig>(StatusEffectsConfig.Key);
            Assert.That(status.TryGet(poison.Effect, out var effect), Is.True);
            Assert.That(effect.Kind, Is.EqualTo(StatusEffectKinds.Poison));
            Assert.That(effect.Duration, Is.EqualTo(4f));
            Assert.That(effect.Stacking, Is.EqualTo(StatusStacking.Stack));
            Assert.That(effect.MaxStacks, Is.GreaterThanOrEqualTo(poison.BurstStacks));

            Assert.That(daggers.Combo.Select(s => s.Motion), Is.EqualTo(new[] { AttackMotion.Stab, AttackMotion.OffStab, AttackMotion.DownStab }),
                "3rd attack is the overhead stab with the left dagger");
            var finisher = daggers.Finisher;
            Assert.That(finisher, Is.Not.Null);
            Assert.That(finisher.Upgrade, Is.EqualTo(3));
            Assert.That(finisher.AfterLastStep, Is.True, "4th attack only after the whole combo and a pause");
            Assert.That(finisher.MinHits, Is.EqualTo(3));
            Assert.That(finisher.Step.Motion, Is.EqualTo(AttackMotion.DoubleStab));
            Assert.That(finisher.Step.Stun, Is.EqualTo(2f));
            Assert.That(finisher.Step.EliteStun, Is.InRange(0.01f, 1.99f), "elites are stunned for less");
            Assert.That(finisher.Step.PoisonStacks, Is.EqualTo(poison.Stacks + 2), "the hit's own stack plus 2");
            Assert.That(daggers.Combo.All(s => s.PoisonStacks < 0), Is.True, "combo hits use the weapon's 1 stack");

            Assert.That(daggers.Riposte.Auto, Is.True, "daggers riposte by themselves after a parry");
            Assert.That(daggers.Riposte.Upgrade, Is.EqualTo(0), "no upgrade needed");
            Assert.That(configs.LoadTable<ItemConfig>(ConfigKeys.Items).Get("sword").Riposte.Auto, Is.False, "the sword keeps the button riposte");
        }

        [Test]
        public void Upgrades_Daggers_PricedLikeSword_PaidWithPoisonVials()
        {
            using var host = Host();
            var configs = host.Container.Resolve<ConfigService>();
            var upgrades = configs.LoadTable<WeaponUpgradeConfig>(ConfigKeys.Upgrades);
            var daggers = upgrades.Get("daggers");
            var sword = upgrades.Get("sword");
            Assert.That(daggers.Resource, Is.EqualTo("poison_vial"));
            Assert.That(daggers.Tiers.Select(t => t.Cost), Is.EqualTo(sword.Tiers.Select(t => t.Cost)));
            Assert.That(daggers.Tiers.Select(t => t.Resources), Is.EqualTo(sword.Tiers.Select(t => t.Resources)));
            var vial = configs.LoadTable<ItemConfig>(ConfigKeys.Items).Get("poison_vial");
            Assert.That(vial.Kind, Is.EqualTo(ItemKind.Resource));
            Assert.That(vial.Color, Is.EqualTo("yellow"), "poison is yellow");
        }

        [Test]
        public void Daggers_GlowLikeBossShots_BothHands()
        {
            using var host = Host();
            var items = host.Container.Resolve<ConfigService>().LoadTable<ItemConfig>(ConfigKeys.Items);
            foreach (var id in new[] { "daggers", "dagger_off" })
            {
                var glow = items.Get(id).Glow;
                Assert.That(glow, Is.Not.Null, id);
                Assert.That(glow.Tint, Is.Not.Empty, id);
                Assert.That(glow.Base, Is.InRange(0.1f, 0.6f), "dark base, like the boss shots");
                Assert.That(glow.Emission, Is.GreaterThan(1f), "HDR glow");
                Assert.That(glow.FinisherFlash, Is.GreaterThan(glow.ComboFlash), "the 4th-hit window flashes brighter");
            }

            Assert.That(items.Get("sword").Glow, Is.Null, "other weapons keep the palette colour");
        }
    }
}
