using System.Collections.Generic;
using System.Linq;
using ColorsAction.Combat;
using ColorsAction.Configs;
using ColorsAction.Inventory;
using ColorsAction.Progression;
using GameCore;
using GameCore.Config;
using GameCore.Hosting;
using GameCore.Newtonsoft;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>Приёмы оружия: заряд, отложенный добивающий, удар в прыжке, удары за апгрейдами, окно эффекта.</summary>
    public class WeaponMovesTests
    {
        private static ChargeConfig Charge() => new ChargeConfig
        {
            Time = 0.3f, MaxHold = 0.2f, DamageMultiplier = 2f, KnockbackMultiplier = 1.5f, StaminaCost = 10f
        };

        [Test]
        public void Charge_TapReleasesWithoutBonus()
        {
            var charge = new AttackCharge();
            charge.Begin(Charge());
            Assert.That(charge.Tick(0.016f, held: false, _ => true), Is.EqualTo(ChargeEvent.Released));
            Assert.That(charge.Active, Is.False);
            Assert.That(charge.Full, Is.False);
            Assert.That(charge.DamageMultiplier, Is.EqualTo(1f));
        }

        [Test]
        public void Charge_HoldReachesFull_SpendsStamina_ThenReleasesOnButtonUp()
        {
            var charge = new AttackCharge();
            var spent = 0f;
            charge.Begin(Charge());
            Assert.That(charge.Tick(0.2f, true, c => { spent += c; return true; }), Is.EqualTo(ChargeEvent.None));
            Assert.That(charge.Level, Is.EqualTo(0.2f / 0.3f).Within(1e-4f));
            Assert.That(spent, Is.Zero, "stamina is paid only for a full charge");
            Assert.That(charge.Tick(0.15f, true, c => { spent += c; return true; }), Is.EqualTo(ChargeEvent.Charged));
            Assert.That(spent, Is.EqualTo(10f));
            Assert.That(charge.Full && charge.Active, Is.True);
            Assert.That(charge.Tick(0.05f, false, _ => true), Is.EqualTo(ChargeEvent.Released));
            Assert.That(charge.DamageMultiplier, Is.EqualTo(2f));
            Assert.That(charge.KnockbackMultiplier, Is.EqualTo(1.5f));
            charge.Reset();
            Assert.That(charge.DamageMultiplier, Is.EqualTo(1f), "bonus lasts until the next attack");
        }

        [Test]
        public void Charge_FullChargeHeldTooLong_ReleasesItself()
        {
            var charge = new AttackCharge();
            charge.Begin(Charge());
            Assert.That(charge.Tick(0.3f, true, _ => true), Is.EqualTo(ChargeEvent.Charged));
            Assert.That(charge.Tick(0.1f, true, _ => true), Is.EqualTo(ChargeEvent.None));
            Assert.That(charge.Tick(0.11f, true, _ => true), Is.EqualTo(ChargeEvent.Released));
            Assert.That(charge.Full, Is.True);
        }

        [Test]
        public void Charge_Heat_FullInFlash_CoolsAlongFalloff()
        {
            var config = new ChargeConfig { Time = 0.3f, MaxHold = 1f, PerfectWindow = 0.1f, Falloff = 0.2f, DamageMultiplier = 2f, HeldMultiplier = 1.4f };
            var charge = new AttackCharge();
            charge.Begin(config);
            charge.Tick(0.2f, true, _ => true);
            Assert.That(charge.Heat, Is.Zero, "no heat before the peak");
            charge.Tick(0.1f, true, _ => true);
            Assert.That(charge.Heat, Is.EqualTo(1f), "white-hot at the peak");
            charge.Tick(0.1f, true, _ => true);
            Assert.That(charge.Heat, Is.EqualTo(1f), "still hot through the flash window");
            charge.Tick(0.1f, true, _ => true);
            Assert.That(charge.Heat, Is.EqualTo(0.5f).Within(1e-4f), "half way down the damage falloff");
            charge.Tick(0.2f, true, _ => true);
            Assert.That(charge.Heat, Is.Zero, "cold once the bonus has decayed");
        }

        [Test]
        public void Charge_NoStamina_ReleasesWithoutBonus()
        {
            var charge = new AttackCharge();
            charge.Begin(Charge());
            Assert.That(charge.Tick(0.5f, true, _ => false), Is.EqualTo(ChargeEvent.Released));
            Assert.That(charge.Full, Is.False);
            Assert.That(charge.DamageMultiplier, Is.EqualTo(1f));
        }

        [Test]
        public void Charge_ReleaseInFlash_FullBonus_HeldLonger_Decays()
        {
            var config = new ChargeConfig
            {
                Time = 0.3f, MaxHold = 1f, PerfectWindow = 0.1f, Falloff = 0.2f, DamageMultiplier = 2f, HeldMultiplier = 1.4f,
                KnockbackMultiplier = 3f, StaminaCost = 0f
            };
            var charge = new AttackCharge();
            charge.Begin(config);
            Assert.That(charge.Tick(0.3f, true, _ => true), Is.EqualTo(ChargeEvent.Charged));
            Assert.That(charge.InPerfectWindow, Is.True);
            charge.Tick(0.05f, true, _ => true);
            Assert.That(charge.Tick(0.01f, false, _ => true), Is.EqualTo(ChargeEvent.Released));
            Assert.That(charge.Perfect, Is.True);
            Assert.That(charge.DamageMultiplier, Is.EqualTo(2f).Within(1e-4f));
            Assert.That(charge.KnockbackMultiplier, Is.EqualTo(3f).Within(1e-4f));

            // Передержали: середина спада — урон посередине между 2 и 1.4, отбрасывание спадает той же долей бонуса
            // (передержка 1.4 — это 40% бонуса: отбрасывание ×1.8, середина между 3 и 1.8 — 2.4).
            charge.Begin(config);
            charge.Tick(0.3f, true, _ => true);
            charge.Tick(0.2f, true, _ => true);
            charge.Tick(0f, false, _ => true);
            Assert.That(charge.Perfect, Is.False);
            Assert.That(charge.DamageMultiplier, Is.EqualTo(1.7f).Within(1e-3f));
            Assert.That(charge.KnockbackMultiplier, Is.EqualTo(2.4f).Within(1e-3f));

            // После спада — множитель передержки.
            charge.Begin(config);
            charge.Tick(0.3f, true, _ => true);
            charge.Tick(0.6f, true, _ => true);
            charge.Tick(0f, false, _ => true);
            Assert.That(charge.DamageMultiplier, Is.EqualTo(1.4f).Within(1e-4f));
        }

        [Test]
        public void ChargeFor_StepFlagUsesWeaponCharge_OwnChargeWins()
        {
            var shared = new ChargeConfig();
            var own = new ChargeConfig();
            var item = new ItemConfig { Charge = shared };
            Assert.That(item.ChargeFor(new AttackStepConfig()), Is.Null);
            Assert.That(item.ChargeFor(new AttackStepConfig { Chargeable = true }), Is.SameAs(shared));
            Assert.That(item.ChargeFor(new AttackStepConfig { Charge = own }), Is.SameAs(own));
            Assert.That(new ItemConfig().ChargeFor(new AttackStepConfig { Chargeable = true }), Is.Null);
        }

        private static FinisherConfig Finisher() => new FinisherConfig
        {
            MinHits = 2, DelayMin = 0.1f, DelayMax = 0.5f, Step = new AttackStepConfig()
        };

        [Test]
        public void Finisher_NeedsEnoughHitsAndAPauseInsideTheWindow()
        {
            var config = Finisher();
            var f = new ComboFinisher();
            f.ComboAttack(continuing: false);
            f.ComboWindowClosed(1f);
            Assert.That(f.Ready(config, 1.2f), Is.False, "one hit is not enough");

            f.ComboAttack(continuing: false);
            f.ComboAttack(continuing: true);
            Assert.That(f.Chain, Is.EqualTo(2));
            Assert.That(f.Ready(config, 1.2f), Is.False, "combo window still open");
            f.ComboWindowClosed(2f);
            Assert.That(f.Ready(config, 2.05f), Is.False, "too early — that is just a late combo press");
            Assert.That(f.Ready(config, 2.6f), Is.False, "too late — the pause is over");
            Assert.That(f.TryTrigger(config, 2.3f), Is.True);
            Assert.That(f.Chain, Is.Zero);
            Assert.That(f.TryTrigger(config, 2.31f), Is.False, "finisher resets the chain");
        }

        [Test]
        public void Finisher_NewChainRestartsCounting()
        {
            var config = Finisher();
            var f = new ComboFinisher();
            f.ComboAttack(false);
            f.ComboAttack(true);
            f.ComboAttack(false);
            f.ComboWindowClosed(0f);
            Assert.That(f.Ready(config, 0.2f), Is.False);
        }

        [Test]
        public void ComboSteps_SkipLockedSteps_AndWrap()
        {
            var combo = new List<AttackStepConfig>
            {
                new AttackStepConfig(), new AttackStepConfig(), new AttackStepConfig { Upgrade = 2 }, new AttackStepConfig { Upgrade = 1 }
            };
            var level = 0;
            bool Has(int tier) => level >= tier;
            Assert.That(ComboSteps.NextUnlocked(combo, 2, Has), Is.EqualTo(0), "locked third and fourth — back to the first");
            level = 1;
            Assert.That(ComboSteps.NextUnlocked(combo, 2, Has), Is.EqualTo(3));
            Assert.That(ComboSteps.NextUnlocked(combo, 4, Has), Is.EqualTo(0));
            level = 2;
            Assert.That(ComboSteps.NextUnlocked(combo, 2, Has), Is.EqualTo(2));
            Assert.That(ComboSteps.NextUnlocked(new List<AttackStepConfig> { new AttackStepConfig { Upgrade = 3 } }, 0, Has), Is.EqualTo(-1));
        }

        [Test]
        public void Plunge_RaisesThenFliesUntilGround()
        {
            var config = new PlungeConfig { Hang = 0.1f, MinHeight = 0.3f };
            Assert.That(PlungeAttack.CanStart(config, grounded: false, heightAboveGround: 0.2f), Is.False);
            Assert.That(PlungeAttack.CanStart(config, grounded: true, heightAboveGround: 5f), Is.False);
            Assert.That(PlungeAttack.CanStart(config, grounded: false, heightAboveGround: 0.6f), Is.True);

            var plunge = new PlungeAttack();
            plunge.Start(config);
            Assert.That(plunge.Tick(0.05f, false), Is.False);
            Assert.That(plunge.Phase, Is.EqualTo(PlungePhase.Hang));
            Assert.That(plunge.Tick(0.06f, false), Is.False);
            Assert.That(plunge.Phase, Is.EqualTo(PlungePhase.Fall));
            Assert.That(plunge.Tick(0.02f, true), Is.True, "landing frame");
            Assert.That(plunge.Phase, Is.EqualTo(PlungePhase.Landed));
            Assert.That(plunge.Tick(0.02f, true), Is.False, "impact happens once");
        }

        [Test]
        public void Plunge_ToStep_IsAnAreaChop()
        {
            var step = new PlungeConfig { Hang = 0.1f, Radius = 2f, DamageMultiplier = 1.5f, LandHold = 0.2f, Recovery = 0.3f }.ToStep();
            Assert.That(step.Motion, Is.EqualTo(AttackMotion.Chop));
            Assert.That(step.Windup, Is.EqualTo(0.1f));
            Assert.That(step.Range, Is.EqualTo(2f));
            Assert.That(step.Arc, Is.EqualTo(360f));
            Assert.That(step.Hold, Is.EqualTo(0.2f));
            Assert.That(step.Duration, Is.EqualTo(0.1f + step.Strike + 0.3f).Within(1e-5f));
        }

        [Test]
        public void FxWindow_DefaultsToOldBehaviour_AndCanBeTrimmed()
        {
            var step = new AttackStepConfig { Windup = 0.2f, Strike = 0.1f, Hold = 0.2f, Recovery = 0.1f };
            step.Normalize();
            step.FxWindow(out var from, out var to);
            Assert.That(from, Is.EqualTo(0.2f - 0.04f).Within(1e-5f));
            Assert.That(to, Is.EqualTo(0.3f + 0.2f + 0.048f).Within(1e-5f));

            step.FxFrom = 0.25f;
            step.FxTo = 0.5f;
            step.Normalize();
            Assert.That(step.FxActive(0.14f), Is.False);
            Assert.That(step.FxActive(0.16f), Is.True);
            Assert.That(step.FxActive(0.31f), Is.False, "total 0.6 s: effect ends at 0.3 s");

            step.FxFrom = 0.8f;
            step.FxTo = 0.4f;
            step.Normalize();
            Assert.That(step.FxTo, Is.EqualTo(0.8f), "reversed range collapses forward");
        }

        private static GameHost CreateHost() =>
            new GameHost(new ConsoleLogger(),
                new ConfigInstaller(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer()),
                new ColorsActionInstaller());

        [Test]
        public void Sword_ThrustThird_ChargedChopBehindUpgrade1_ChargeBehindUpgrade3_NoFinisher()
        {
            using var host = CreateHost();
            var sword = host.Container.Resolve<ItemDatabase>().Get("sword");
            Assert.That(sword.Combo.Count, Is.GreaterThanOrEqualTo(4));
            Assert.That(sword.Combo[2].Motion, Is.EqualTo(AttackMotion.Thrust));
            Assert.That(sword.Combo[2].Upgrade, Is.Zero);
            // Балансные правки: заряжаются все удары комбо (общий заряд меча), четвёртый — тоже.
            for (int i = 0; i < 3; i++)
                Assert.That(sword.ChargeFor(sword.Combo[i]), Is.SameAs(sword.Charge), $"combo step {i + 1} charges");
            Assert.That(sword.Combo[3].Chargeable, Is.True);
            Assert.That(sword.ChargeFor(sword.Combo[3]), Is.SameAs(sword.Charge));
            Assert.That(sword.Charge.Upgrade, Is.EqualTo(3));
            Assert.That(sword.Charge.PerfectWindow, Is.GreaterThan(0f));
            Assert.That(sword.Charge.HeldMultiplier, Is.LessThan(sword.Charge.DamageMultiplier));
            Assert.That(sword.Combo[3].Motion, Is.EqualTo(AttackMotion.Chop));
            Assert.That(sword.Combo[3].Upgrade, Is.EqualTo(1));
            Assert.That(sword.Finisher, Is.Null, "tier 2 is the shield combo now, the hop-back attack is gone");
            Assert.That(sword.Plunge, Is.Not.Null);
            Assert.That(sword.Plunge.Upgrade, Is.Zero, "the sword jump attack needs no upgrade");
            Assert.That(sword.Plunge.Motion, Is.EqualTo(AttackMotion.Chop));

            var upgrades = new WeaponUpgrades();
            Assert.That(ComboSteps.NextUnlocked(sword.Combo, 3, t => upgrades.Has("sword", t)), Is.EqualTo(0));
            upgrades.Set("sword", 1);
            Assert.That(ComboSteps.NextUnlocked(sword.Combo, 3, t => upgrades.Has("sword", t)), Is.EqualTo(3));
        }

        [Test]
        public void Shield_ComboOfThreeAndAirSmash_OpenWithSwordTier2()
        {
            using var host = CreateHost();
            var items = host.Container.Resolve<ItemDatabase>();
            var shield = items.Get("shield");
            Assert.That(items.OffhandOf(items.Get("sword")), Is.SameAs(shield), "the shield is the sword's second hand");
            Assert.That(shield.Combo.Select(s => s.Motion), Is.EqualTo(new[] { AttackMotion.SlashLeft, AttackMotion.SlashRight, AttackMotion.Uppercut }),
                "left-to-right, backhand right-to-left, uppercut");
            Assert.That(shield.Combo.All(s => s.Upgrade == 2), Is.True, "the whole shield combo is sword tier 2");
            Assert.That(shield.Damage, Is.GreaterThan(0f));
            var jump = host.Container.Resolve<ConfigService>().Load<PlayerConfig>(ConfigKeys.Player).JumpHeight;
            Assert.That(shield.Combo[2].Hop, Is.EqualTo(jump).Within(1e-4), "the uppercut lifts the player to the jump height");
            Assert.That(shield.Combo[0].Hop, Is.Zero);
            Assert.That(shield.Combo[1].Hop, Is.Zero);

            Assert.That(shield.Plunge, Is.Not.Null, "4th hit: shield smash from the air");
            Assert.That(shield.Plunge.Upgrade, Is.EqualTo(2));
            Assert.That(shield.Plunge.Motion, Is.EqualTo(AttackMotion.DownSmash));
            Assert.That(shield.Plunge.ToStep().Motion, Is.EqualTo(AttackMotion.DownSmash));
            Assert.That(shield.Plunge.Radius, Is.GreaterThan(items.Get("sword").Plunge.Radius), "area hit, knocks enemies aside");
            Assert.That(shield.Plunge.Knockback, Is.GreaterThan(0f));

            // Ступени щита — ступени меча: до 2-й серия щита закрыта (короткое нажатие ничего не начинает).
            var upgrades = new WeaponUpgrades();
            upgrades.Set("sword", 1);
            Assert.That(ComboSteps.NextUnlocked(shield.Combo, 0, t => upgrades.Has("sword", t)), Is.EqualTo(-1));
            upgrades.Set("sword", 2);
            Assert.That(ComboSteps.NextUnlocked(shield.Combo, 0, t => upgrades.Has("sword", t)), Is.EqualTo(0));
            Assert.That(ComboSteps.NextUnlocked(shield.Combo, 3, t => upgrades.Has("sword", t)), Is.EqualTo(0), "after the uppercut the combo starts over");

            var tier = host.Container.Resolve<ConfigService>().LoadTable<WeaponUpgradeConfig>(ConfigKeys.Upgrades).Get("sword").Tier(2);
            Assert.That(tier.Name, Is.EqualTo("Комбо щита"));
        }
    }
}
