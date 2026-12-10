using ColorsAction.Combat;
using ColorsAction.Configs;
using ColorsAction.Status;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Эффекты попадания оружием по врагу, кроме урона: оглушение удара (<see cref="AttackStepConfig.Stun"/>, у элитных —
    /// <see cref="AttackStepConfig.EliteStun"/>) и яд оружия (<see cref="ItemConfig.Poison"/>, кинжалы): стаки копятся,
    /// на пределе яд взрывается зелёным облаком — урон только носителю (<see cref="PoisonRules"/>); после апгрейда яд
    /// тикает — цифры урона и пузырьки ставит <see cref="UpdatePoisonTicks"/>.
    /// </summary>
    public sealed partial class PlayerCombat
    {
        /// <summary>Эффект облака взрыва яда и пузырьков тика (Resources/Fx).</summary>
        public const string PoisonCloudFx = "PoisonCloud";
        public const string PoisonTickFx = "PoisonBubbles";

        /// <summary>Цвет яда: облако, пузырьки, цифры урона.</summary>
        public static readonly Color PoisonColor = new Color(0.37f, 0.85f, 0.29f, 1f);

        /// <summary>Счётчики для автотестов: взрывы яда, урон последнего, тики яда, оглушения ударом.</summary>
        public int PoisonBursts { get; private set; }
        public float LastPoisonBurstDamage { get; private set; }
        public int PoisonTicksSeen { get; private set; }
        public int StunsApplied { get; private set; }

        /// <summary>Попадание оружием <paramref name="weapon"/> ударом <paramref name="step"/>: оглушение и яд.</summary>
        private void ApplyHitEffects(IHittable target, ItemConfig weapon, AttackStepConfig step)
        {
            if (!(target is EnemyController enemy) || enemy == null || enemy.Dead)
                return;
            ApplyStun(enemy, step);
            ApplyPoison(enemy, weapon, step != null && step.PoisonStacks >= 0 ? step.PoisonStacks : (int?)null);
        }

        /// <summary>Оглушение ударом: обычный враг — <see cref="AttackStepConfig.Stun"/>, элитный — <see cref="AttackStepConfig.EliteStun"/>.</summary>
        private void ApplyStun(EnemyController enemy, AttackStepConfig step)
        {
            if (step == null || enemy.Status == null || enemy.Brain.Riposted)
                return;
            var seconds = enemy.Brain.Config.Elite ? step.EliteStun : step.Stun;
            if (seconds <= 0f)
                return;
            enemy.Status.Apply(StatusEffectsConfig.StunId, seconds);
            StunsApplied++;
        }

        /// <summary>
        /// Яд оружия: <paramref name="stepStacks"/> стаков (не задано — <see cref="PoisonConfig.Stacks"/>), если апгрейд яда
        /// открыт; тики — с апгрейда <see cref="PoisonConfig.TickUpgrade"/>; на пределе — взрыв.
        /// </summary>
        private void ApplyPoison(EnemyController enemy, ItemConfig weapon, int? stepStacks)
        {
            var config = weapon?.Poison;
            if (config == null || enemy.Status == null || enemy.Dead || !HasUpgrade(weapon, config.Upgrade))
                return;
            var stacks = stepStacks ?? config.Stacks;
            if (stacks <= 0)
                return;
            var color = rules.Apply(1f, weapon.Color, enemy.ColorId);
            var hit = PoisonRules.Apply(enemy.Status, config, stacks, color.ColorMultiplier, HasUpgrade(weapon, config.TickUpgrade));
            if (hit.Burst)
                PoisonBurst(enemy, weapon, hit, color.Effect);
        }

        /// <summary>Яд взорвался: зелёное облако на враге и урон только ему.</summary>
        private void PoisonBurst(EnemyController enemy, ItemConfig weapon, PoisonHit hit, ColorEffect effect)
        {
            PoisonBursts++;
            LastPoisonBurstDamage = hit.BurstDamage;
            var at = enemy.HitPoint;
            ParticleFx.Play(PoisonCloudFx, enemy.transform.position + Vector3.up * (enemy.Size * 0.45f), PoisonColor, Mathf.Max(0.8f, enemy.Size));
            GameAudio.Play("poison.burst", at);
            var away = Flat(enemy.transform.position - transform.position);
            enemy.ReceiveHit(new HitInfo
            {
                Damage = hit.BurstDamage,
                ColorBonus = false,
                WeaponColor = PoisonColor,
                Direction = away.sqrMagnitude > 0.0001f ? away.normalized : controller.Forward,
                Point = at,
                Knockback = 0f,
                WeaponId = weapon.Id,
                Reaction = weapon.HitReaction,
                Poise = 0f
            });
            events.Publish(new DamageDealt(at, hit.BurstDamage, effect, PoisonColor));
        }

        /// <summary>Тики яда на врагах: цифра урона и пузырьки на каждый новый тик.</summary>
        private void UpdatePoisonTicks()
        {
            foreach (var enemy in EnemyController.All)
            {
                if (enemy == null || enemy.Status == null)
                    continue;
                var active = enemy.Status.Active;
                for (int i = 0; i < active.Count; i++)
                {
                    if (!(active[i] is PoisonEffect poison) || poison.TickCount == poison.ReportedTicks)
                        continue;
                    poison.ReportedTicks = poison.TickCount;
                    PoisonTicksSeen++;
                    ParticleFx.Play(PoisonTickFx, enemy.HitPoint, PoisonColor, Mathf.Max(0.8f, enemy.Size));
                    events.Publish(new DamageDealt(enemy.HitPoint, poison.LastTickDamage, ColorEffect.Neutral, PoisonColor));
                }
            }
        }
    }
}
