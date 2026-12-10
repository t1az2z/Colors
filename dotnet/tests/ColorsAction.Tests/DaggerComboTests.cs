using System;
using System.Linq;
using ColorsAction.Combat;
using ColorsAction.Configs;
using GameCore.Config;
using GameCore.Newtonsoft;
using NUnit.Framework;

namespace ColorsAction.Tests
{
    /// <summary>
    /// Кинжалы: серия из трёх ударов (укол правым, укол левым, удар левым сверху вниз; двойной удар — 4-й после паузы,
    /// с 3-го апгрейда) и блок второй рукой —
    /// гасит 20% урона (игрок получает 80%), парирование как у щита.
    /// </summary>
    public class DaggerComboTests
    {
        private static ItemConfig Item(string id) =>
            new ConfigService(new FileConfigSource(TestPaths.ConfigsRoot()), new NewtonsoftConfigSerializer())
                .LoadTable<ItemConfig>(ConfigKeys.Items).Get(id);

        [Test]
        public void Daggers_ComboIsRightStab_LeftStab_DownStab()
        {
            var daggers = Item("daggers");
            Assert.That(daggers.Combo.Select(s => s.Motion),
                Is.EqualTo(new[] { AttackMotion.Stab, AttackMotion.OffStab, AttackMotion.DownStab }));
            Assert.That(daggers.Combo[2].DamageMultiplier, Is.GreaterThan(daggers.Combo[0].DamageMultiplier),
                "удар сверху — финальный, сильнее уколов");
            Assert.That(daggers.Finisher?.Step?.Motion, Is.EqualTo(AttackMotion.DoubleStab), "двойной удар — 4-й, после паузы");
            Assert.That(daggers.Offhand, Is.EqualTo("dagger_off"));
        }

        [Test]
        public void DaggerOffhand_GuardsInsteadOfAttacking()
        {
            var off = Item("dagger_off");
            Assert.That(off.Combo, Is.Empty, "левый кинжал не бьёт сам: ПКМ — блок");
            Assert.That(off.Guard, Is.Not.Null);
            Assert.That(off.Guard.Absorb, Is.EqualTo(0.2f).Within(1e-4f));
        }

        [Test]
        public void GuardBlock_PlayerTakes80PercentDamage()
        {
            var guard = Item("dagger_off").Guard;
            var outcome = BlockRules.Resolve(10f, guard.Absorb, 100f, 10f, guard.BlockCostMultiplier);
            Assert.That(outcome.Held, Is.True);
            Assert.That(outcome.Damage, Is.EqualTo(8f).Within(1e-4f));
        }

        [Test]
        public void Guard_ValidatesRanges()
        {
            Assert.Throws<InvalidOperationException>(() => new GuardConfig { Absorb = 1.5f }.Validate("x"));
            Assert.Throws<InvalidOperationException>(() => new GuardConfig { Angle = 0f }.Validate("x"));
            Assert.DoesNotThrow(() => new GuardConfig().Validate("x"));
        }
    }
}
