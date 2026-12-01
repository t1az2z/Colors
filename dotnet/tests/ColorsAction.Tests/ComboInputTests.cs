using ColorsAction.Combat;
using ColorsAction.Configs;
using GameCore.Config;
using GameCore.Newtonsoft;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>Окна ввода продолжения серии: буфер, фиксация позы, возврат, окно после удара; поля удара поверх оружия.</summary>
    public class ComboInputTests
    {
        private static ConfigService Configs() =>
            new ConfigService(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer());

        [Test]
        public void Defaults_KeepOldBehaviour_FromLegacyComboWindow()
        {
            var sword = new ItemConfig { ComboWindow = 0f };
            var w = ComboWindows.For(sword, new AttackStepConfig());
            Assert.That(w.Buffer, Is.LessThan(0f), "whole step is buffered");
            Assert.That(w.BufferedAt, Is.EqualTo(0.4f));
            Assert.That(w.Recovery, Is.EqualTo(ComboRecoveryPress.Restart));
            Assert.That(w.After, Is.EqualTo(0f));

            var shield = new ItemConfig { ComboWindow = 0.3f };
            w = ComboWindows.For(shield, new AttackStepConfig());
            Assert.That(w.Recovery, Is.EqualTo(ComboRecoveryPress.Continue), "window after the step => press on recovery continues");
            Assert.That(w.After, Is.EqualTo(0.3f));
        }

        [Test]
        public void StepFields_OverrideWeaponFields_OneByOne()
        {
            var item = new ItemConfig
            {
                ComboWindow = 5f,
                ComboInput = new ComboInputConfig { Buffer = 0.2f, BufferedAt = 0.5f, Recovery = ComboRecoveryPress.Ignore, After = 0.1f }
            };
            var step = new AttackStepConfig { ComboInput = new ComboInputConfig { BufferedAt = 0f, After = 0.6f } };
            var w = ComboWindows.For(item, step);
            Assert.That(w.Buffer, Is.EqualTo(0.2f), "not set on the step => weapon");
            Assert.That(w.BufferedAt, Is.EqualTo(0f));
            Assert.That(w.Recovery, Is.EqualTo(ComboRecoveryPress.Ignore));
            Assert.That(w.After, Is.EqualTo(0.6f), "step after wins over weapon after and legacy comboWindow");
            Assert.That(ComboWindows.For(item, new AttackStepConfig()).After, Is.EqualTo(0.1f), "weapon after wins over legacy comboWindow");
        }

        [Test]
        public void Classify_ByPhase()
        {
            // Фиксация с 0.3 до 0.5 с.
            const float holdStart = 0.3f, hold = 0.2f;
            var buffered = new ComboWindows(0.1f, 0.5f, ComboRecoveryPress.Continue, 0f);
            Assert.That(buffered.Classify(0.1f, holdStart, hold), Is.EqualTo(ComboPress.Ignore), "earlier than the buffer");
            Assert.That(buffered.Classify(0.25f, holdStart, hold), Is.EqualTo(ComboPress.Queue));
            Assert.That(buffered.Classify(0.35f, holdStart, hold), Is.EqualTo(ComboPress.Now), "in the hold");
            Assert.That(buffered.Classify(0.6f, holdStart, hold), Is.EqualTo(ComboPress.Queue), "recovery: continue after the step");
            Assert.That(new ComboWindows(-1f, 0.4f, ComboRecoveryPress.ContinueNow, 0f).Classify(0f, holdStart, hold), Is.EqualTo(ComboPress.Queue), "negative buffer: whole step");
            Assert.That(new ComboWindows(-1f, 0.4f, ComboRecoveryPress.ContinueNow, 0f).Classify(0.6f, holdStart, hold), Is.EqualTo(ComboPress.Now));
            Assert.That(new ComboWindows(-1f, 0.4f, ComboRecoveryPress.Restart, 0f).Classify(0.6f, holdStart, hold), Is.EqualTo(ComboPress.Restart));
            Assert.That(new ComboWindows(-1f, 0.4f, ComboRecoveryPress.Ignore, 0f).Classify(0.6f, holdStart, hold), Is.EqualTo(ComboPress.Ignore));

            Assert.That(buffered.QueuedFires(0.39f, holdStart, hold), Is.False, "half of the hold not reached");
            Assert.That(buffered.QueuedFires(0.41f, holdStart, hold), Is.True);
            Assert.That(buffered.QueuedFires(0.55f, holdStart, hold), Is.False, "after the hold — fires at the end of the step instead");
        }

        [Test]
        public void ItemsJson_SwordAndShield_HaveComboInput()
        {
            var items = Configs().LoadTable<ItemConfig>(ConfigKeys.Items);
            foreach (var id in new[] { "sword", "shield" })
            {
                var item = items.Get(id);
                Assert.That(item.ComboInput, Is.Not.Null, id);
                Assert.That(item.ComboInput.After, Is.Not.Null, id + ": window after the step moved from comboWindow");
            }

            Assert.That(ComboWindows.For(items.Get("shield"), items.Get("shield").Combo[0]).Recovery, Is.EqualTo(ComboRecoveryPress.Continue),
                "shield combo: tap on recovery continues the series");
        }

        [Test]
        public void Validate_RejectsBadValues()
        {
            Assert.Throws<System.InvalidOperationException>(() => new ComboInputConfig { BufferedAt = 1.5f }.Validate("x"));
            Assert.Throws<System.InvalidOperationException>(() => new ComboInputConfig { After = -1f }.Validate("x"));
            Assert.DoesNotThrow(() => new ComboInputConfig { Buffer = -1f }.Validate("x"));
        }
    }
}

namespace ColorsAction.Tests
{
    /// <summary>Удар в прыжке ждёт вершины прыжка.</summary>
    public class PlungeApexTests
    {
        [Test]
        public void Check_WaitsWhileRising_StartsAfterApex()
        {
            var config = new ColorsAction.Configs.PlungeConfig { MinHeight = 0.35f, WaitApex = true, ApexSpeed = 0.5f };
            Assert.That(ColorsAction.Combat.PlungeAttack.Check(config, false, 1f, 3f), Is.EqualTo(ColorsAction.Combat.PlungeStart.Wait), "rising");
            Assert.That(ColorsAction.Combat.PlungeAttack.Check(config, false, 0.1f, 3f), Is.EqualTo(ColorsAction.Combat.PlungeStart.No), "rising but below the window: the press is not remembered");
            Assert.That(ColorsAction.Combat.PlungeAttack.Check(config, false, 1f, 0.4f), Is.EqualTo(ColorsAction.Combat.PlungeStart.Now), "apex");
            Assert.That(ColorsAction.Combat.PlungeAttack.Check(config, false, 0.2f, -2f), Is.EqualTo(ColorsAction.Combat.PlungeStart.No), "falling and too low");
            Assert.That(ColorsAction.Combat.PlungeAttack.Check(config, true, 1f, 0f), Is.EqualTo(ColorsAction.Combat.PlungeStart.No), "grounded");
            config.WaitApex = false;
            Assert.That(ColorsAction.Combat.PlungeAttack.Check(config, false, 1f, 3f), Is.EqualTo(ColorsAction.Combat.PlungeStart.Now), "without the rule: at once");
        }

        [Test]
        public void ItemsJson_SwordAndShieldPlunge_WaitApex_ShieldRollsOnShoulder()
        {
            var items = new GameCore.Config.ConfigService(new GameCore.Config.FileConfigSource(TestPaths.ConfigsRoot()), new GameCore.Newtonsoft.NewtonsoftConfigSerializer())
                .LoadTable<ColorsAction.Configs.ItemConfig>(ColorsAction.Configs.ConfigKeys.Items);
            Assert.That(items.Get("sword").Plunge.WaitApex, Is.True);
            Assert.That(items.Get("shield").Plunge.WaitApex, Is.True);
            Assert.That(items.Get("shield").Plunge.BodyRoll, Is.GreaterThan(45f), "shield plunge falls on the shield shoulder");
        }
    }
}
