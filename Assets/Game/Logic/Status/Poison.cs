using System;
using ColorsAction.Configs;

namespace ColorsAction.Status
{
    /// <summary>
    /// Яд (вид <see cref="StatusEffectKinds.Poison"/>): стаки копятся (StatusEffects.json — складывание Stack, предел,
    /// время), сам по себе урона не наносит. Тикать начинает, когда наложивший задал <see cref="TickDamagePerStack"/>
    /// (апгрейд оружия): раз в <see cref="TickInterval"/> — урон × стаки. Взрыв на пределе — <see cref="PoisonRules"/>.
    /// </summary>
    public sealed class PoisonEffect : StatusEffect
    {
        private float sinceTick;

        /// <summary>Урон тика за стак (цвет уже учтён). 0 — яд не тикает.</summary>
        public float TickDamagePerStack { get; set; }

        /// <summary>Тики раз в столько секунд.</summary>
        public float TickInterval { get; set; } = 1f;

        /// <summary>Сколько раз яд уже тикнул и урон последнего тика (для цифр урона и эффекта).</summary>
        public int TickCount { get; private set; }

        public float LastTickDamage { get; private set; }

        /// <summary>Сколько тиков уже показано (цифры урона, пузырьки): ведёт тот, кто показывает.</summary>
        public int ReportedTicks { get; set; }

        protected internal override void OnTick(float deltaTime, IStatusTarget target)
        {
            if (TickDamagePerStack <= 0f || TickInterval <= 0f)
            {
                sinceTick = 0f;
                return;
            }

            sinceTick += deltaTime;
            while (sinceTick >= TickInterval)
            {
                sinceTick -= TickInterval;
                LastTickDamage = TickDamagePerStack * Stacks;
                TickCount++;
                target?.TakeStatusDamage(LastTickDamage, this);
            }
        }
    }

    /// <summary>Итог попадания с ядом.</summary>
    public readonly struct PoisonHit
    {
        /// <summary>Стаков на враге после попадания (после взрыва — 0).</summary>
        public readonly int Stacks;

        /// <summary>Яд взорвался.</summary>
        public readonly bool Burst;

        /// <summary>Сколько стаков взорвалось и урон взрыва (цвет учтён).</summary>
        public readonly int BurstStacks;
        public readonly float BurstDamage;

        public PoisonHit(int stacks, bool burst, int burstStacks, float burstDamage)
        {
            Stacks = stacks;
            Burst = burst;
            BurstStacks = burstStacks;
            BurstDamage = burstDamage;
        }
    }

    /// <summary>Правила яда без движка: наложить стаки, тики по апгрейду, взрыв на пределе.</summary>
    public static class PoisonRules
    {
        /// <summary>
        /// Наложить <paramref name="stacks"/> стаков яда <paramref name="config"/> на носителя <paramref name="status"/>.
        /// <paramref name="colorMultiplier"/> — множитель цвета оружия по цвету врага (к взрыву и тикам);
        /// <paramref name="ticks"/> — апгрейд тиков открыт. На <see cref="PoisonConfig.BurstStacks"/> стаках эффект
        /// снимается, урон взрыва — в итоге (наносит его вызывающий).
        /// </summary>
        public static PoisonHit Apply(StatusEffects status, PoisonConfig config, int stacks, float colorMultiplier, bool ticks)
        {
            if (status == null || config == null || stacks <= 0)
                return new PoisonHit(Current(status, config), false, 0, 0f);
            StatusEffect effect = null;
            for (int i = 0; i < stacks; i++)
                effect = status.Apply(config.Effect);
            if (effect is PoisonEffect poison)
            {
                poison.TickDamagePerStack = ticks ? config.TickDamagePerStack * Math.Max(0f, colorMultiplier) : 0f;
                poison.TickInterval = config.TickInterval;
            }

            var now = effect?.Stacks ?? 0;
            if (config.BurstStacks <= 0 || now < config.BurstStacks)
                return new PoisonHit(now, false, 0, 0f);
            status.Remove(config.Effect);
            return new PoisonHit(0, true, now, config.BurstDamagePerStack * now * Math.Max(0f, colorMultiplier));
        }

        /// <summary>Стаков яда на носителе сейчас.</summary>
        public static int Current(StatusEffects status, PoisonConfig config) =>
            config == null ? 0 : status?.Get(config.Effect)?.Stacks ?? 0;
    }
}
