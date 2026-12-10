using System.Collections.Generic;
using System.IO;
using ColorsAction.Combat;
using ColorsAction.Configs;
using GameCore;
using GameCore.Config;
using GameCore.Hosting;
using GameCore.Newtonsoft;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>
    /// Бэкстаб только у кинжалов: меч берёт лишь ошеломлённого (рипост), кинжалы — и спокойного со спины; с кинжалами
    /// враги хуже слышат игрока (<see cref="StealthConfig"/>).
    /// </summary>
    public class StealthBackstabTests
    {
        private static string ConfigsRoot()
        {
            var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "Assets", "StreamingAssets", "Configs")))
                dir = dir.Parent;
            Assert.That(dir, Is.Not.Null);
            return Path.Combine(dir!.FullName, "Assets", "StreamingAssets", "Configs");
        }

        private static ItemConfig Item(string id)
        {
            using var host = new GameHost(new ConsoleLogger(),
                new ConfigInstaller(new FileConfigSource(ConfigsRoot()), new NewtonsoftConfigSerializer()),
                new ColorsActionInstaller());
            return host.Container.Resolve<ConfigService>().LoadTable<ItemConfig>(ConfigKeys.Items).Get(id);
        }

        private static EnemyConfig Club() => new EnemyConfig
        {
            Id = "club_cube", MaxHealth = 40, LoseRadius = 13, AlertDuration = 0.1f,
            Attacks = new List<EnemyAttackConfig> { new EnemyAttackConfig { Windup = 1f, Strike = 0.1f, Range = 1.5f } }
        };

        private static CombatDirector Director() => new CombatDirector(new CombatConfig { MaxAttackers = 1, AttackerGap = 0.4f });

        [Test]
        public void Items_SwordAndShieldHaveNoBackstab_DaggersDo()
        {
            var sword = Item("sword");
            Assert.That(sword.Riposte, Is.Not.Null, "sword keeps the riposte on a stunned enemy");
            Assert.That(sword.Riposte.AllowsUnstunned, Is.False, "no backstab on an unstunned enemy with the sword");
            Assert.That(RiposteRules.SideOf(sword.Riposte, 0f, 1f, 0f, -1f, stunned: false), Is.Null, "sword: calm enemy from behind");
            Assert.That(RiposteRules.SideOf(sword.Riposte, 0f, 1f, 0f, -1f, stunned: true), Is.EqualTo(RiposteSide.Back), "sword: stunned from behind");
            Assert.That(Item("shield").Riposte, Is.Null, "shield has no backstab of its own");
            Assert.That(sword.Stealth, Is.Null, "sword is not quiet");

            var daggers = Item("daggers");
            Assert.That(daggers.Riposte, Is.Not.Null);
            Assert.That(daggers.Riposte.AllowsUnstunned, Is.True, "daggers backstab any enemy from behind");
            Assert.That(RiposteRules.SideOf(daggers.Riposte, 0f, 1f, 0f, -1f, stunned: false), Is.EqualTo(RiposteSide.Back));
            Assert.That(RiposteRules.SideOf(daggers.Riposte, 0f, 1f, 0f, 1f, stunned: false), Is.Null, "not from the front");
            Assert.That(daggers.Stealth, Is.Not.Null, "daggers are quiet");
            Assert.That(daggers.Stealth.WalkFraction, Is.GreaterThan(1f), "a normal walk with daggers is silent");
            Assert.That(daggers.Stealth.HearingRadius, Is.LessThan(1f));
        }

        [Test]
        public void Hearing_WithDaggers_WalkSilent_RunHeardOnlyCloser()
        {
            var hearing = new HearingConfig { WalkFraction = 0.51f };
            var stealth = new StealthConfig { WalkFraction = 1.05f, HearingRadius = 0.5f };
            Assert.That(hearing.Audible(false, 1f), Is.True, "normal walk — heard");
            Assert.That(hearing.Audible(false, 1f, stealth), Is.False, "normal walk with daggers — silent");
            Assert.That(hearing.Audible(true, 1.6f, stealth), Is.True, "running with daggers — heard");
            Assert.That(hearing.HearingRadius(8f), Is.EqualTo(8f));
            Assert.That(hearing.HearingRadius(8f, stealth), Is.EqualTo(4f));

            var brain = new EnemyBrain(1, Club(), Director(), 1, aggroRadius: 8f, hearing: hearing);
            Assert.That(brain.Perceives(5f, 0f, 180f, true, false, 1f), Is.True, "walking behind without daggers — heard");
            Assert.That(brain.Perceives(5f, 0f, 180f, true, false, 1f, stealth), Is.False, "walking behind with daggers — not heard");
            Assert.That(brain.Perceives(2f, 0f, 180f, true, false, 1f, stealth), Is.False, "walking up to backstab range — not heard");
            Assert.That(brain.Perceives(6f, 0f, 180f, true, true, 1.6f), Is.True, "running at 6 m without daggers — heard");
            Assert.That(brain.Perceives(6f, 0f, 180f, true, true, 1.6f, stealth), Is.False, "running at 6 m with daggers — outside half radius");
            Assert.That(brain.Perceives(3f, 0f, 180f, true, true, 1.6f, stealth), Is.True, "running at 3 m with daggers — heard");
            Assert.That(brain.Perceives(1.1f, 0f, 180f, true, false, 0f, stealth), Is.True, "right behind — noticed anyway (touch)");
            Assert.That(brain.Perceives(5f, 0f, 0f, true, false, 1f, stealth), Is.True, "in view — seen anyway");
        }

        [Test]
        public void StealthConfig_ValidateClampsRadius()
        {
            var stealth = new StealthConfig { HearingRadius = 2f };
            stealth.Validate("daggers");
            Assert.That(stealth.HearingRadius, Is.EqualTo(1f));
            Assert.Throws<System.InvalidOperationException>(() => new StealthConfig { WalkFraction = -1f }.Validate("daggers"));
        }
    }
}
