using System;
using ColorsAction.Configs;

namespace ColorsAction.Combat
{
    /// <summary>Фаза бэкстаба (<see cref="RiposteConfig"/>), по порядку.</summary>
    public enum RipostePhase
    {
        None,
        /// <summary>Подтянуться к врагу и развернуться к нему.</summary>
        Align,
        /// <summary>Замах, как у укола: клинок назад к боку.</summary>
        Windup,
        /// <summary>Выпад: клинок входит во врага; в конце — урон.</summary>
        Thrust,
        /// <summary>Враг висит на мече.</summary>
        Impale,
        /// <summary>Удар щитом, меч выходит; в конце — отброс врага.</summary>
        Shove,
        /// <summary>Возврат в стойку.</summary>
        Recovery
    }

    /// <summary>Правила бэкстаба без движка.</summary>
    public static class RiposteRules
    {
        /// <summary>
        /// Игрок за спиной врага: направление от врага к игроку (<paramref name="toPlayerX"/>, <paramref name="toPlayerZ"/>)
        /// отклоняется от оси спины (против взгляда врага <paramref name="forwardX"/>, <paramref name="forwardZ"/>) не больше
        /// чем на половину <paramref name="behindAngle"/>. 360 и больше — откуда угодно.
        /// </summary>
        public static bool IsBehind(float forwardX, float forwardZ, float toPlayerX, float toPlayerZ, float behindAngle)
        {
            if (behindAngle >= 360f)
                return true;
            var f = Math.Sqrt(forwardX * forwardX + forwardZ * forwardZ);
            var t = Math.Sqrt(toPlayerX * toPlayerX + toPlayerZ * toPlayerZ);
            if (f < 1e-6 || t < 1e-6)
                return false;
            var cos = -(forwardX * toPlayerX + forwardZ * toPlayerZ) / (f * t);
            var angle = Math.Acos(Math.Max(-1.0, Math.Min(1.0, cos))) * 180.0 / Math.PI;
            return angle <= behindAngle * 0.5f + 1e-4;
        }

        /// <summary>
        /// Игрок перед лицом врага: направление от врага к игроку отклоняется от взгляда врага не больше чем на половину
        /// <paramref name="frontAngle"/>. 0 и меньше — никогда, 360 и больше — откуда угодно.
        /// </summary>
        public static bool IsInFront(float forwardX, float forwardZ, float toPlayerX, float toPlayerZ, float frontAngle) =>
            frontAngle > 0f && IsBehind(-forwardX, -forwardZ, toPlayerX, toPlayerZ, frontAngle);

        /// <summary>
        /// Откуда можно взять врага. Ошеломлённого (<paramref name="stunned"/>): из-за спины — бэкстаб
        /// (<see cref="RiposteConfig.BehindAngle"/>, он важнее), спереди — рипост (<see cref="RiposteConfig.FrontAngle"/>).
        /// Неошеломлённого (спокойного или в бою) — только из-за спины и только если
        /// <see cref="RiposteConfig.AllowsUnstunned"/>. Иначе <c>null</c>.
        /// </summary>
        public static RiposteSide? SideOf(RiposteConfig config, float forwardX, float forwardZ, float toPlayerX, float toPlayerZ,
            bool stunned = true)
        {
            if (config == null || (!stunned && !config.AllowsUnstunned))
                return null;
            if (IsBehind(forwardX, forwardZ, toPlayerX, toPlayerZ, config.BehindAngle))
                return RiposteSide.Back;
            if (stunned && IsInFront(forwardX, forwardZ, toPlayerX, toPlayerZ, config.FrontAngle))
                return RiposteSide.Front;
            return null;
        }

        /// <summary>
        /// Множитель урона приёма к удару серии <see cref="RiposteConfig.BaseStep"/>: по ошеломлённому со спины —
        /// <see cref="RiposteConfig.DamageMultiplier"/>, спереди — <see cref="RiposteConfig.FrontDamageMultiplier"/>,
        /// по неошеломлённому — <see cref="RiposteConfig.UnstunnedDamageMultiplier"/>.
        /// </summary>
        public static float DamageMultiplier(RiposteConfig config, RiposteSide side, bool stunned)
        {
            if (config == null)
                return 0f;
            if (!stunned)
                return Math.Max(0f, config.UnstunnedDamageMultiplier);
            return side == RiposteSide.Front ? config.FrontDamageMultiplier : config.DamageMultiplier;
        }
    }

    /// <summary>С какой стороны взят враг.</summary>
    public enum RiposteSide
    {
        /// <summary>Бэкстаб: удар в спину.</summary>
        Back,
        /// <summary>Рипост: удар в лицо, та же сцена спереди.</summary>
        Front
    }

    /// <summary>
    /// Ход бэкстаба без движка: фазы по времени и два события — удар клинком (<see cref="Stabbed"/>, конец выпада) и
    /// толчок щитом (<see cref="Shoved"/>, конец удара щитом). Каждое срабатывает ровно один раз, даже если длинный кадр
    /// перескочил фазу целиком.
    /// </summary>
    public sealed class RiposteTimeline
    {
        private bool stabDone;
        private bool shoveDone;

        public RiposteConfig Config { get; private set; }
        public float Time { get; private set; }
        public bool Active => Config != null;
        public RipostePhase Phase { get; private set; }

        /// <summary>Прогресс текущей фазы 0..1.</summary>
        public float PhaseProgress { get; private set; }

        /// <summary>В этом тике клинок вошёл во врага (урон, звук, фриз-кадры).</summary>
        public bool Stabbed { get; private set; }

        /// <summary>В этом тике щит толкнул врага (отброс, звук).</summary>
        public bool Shoved { get; private set; }

        /// <summary>В этом тике бэкстаб закончился.</summary>
        public bool Finished { get; private set; }

        /// <summary>Время удара клинком и толчка щитом от начала, секунды.</summary>
        public float StabTime => Config == null ? 0f : Config.Align + Config.Windup + Config.Thrust;
        public float ShoveTime => Config == null ? 0f : StabTime + Config.Impale + Config.Shove;

        public void Start(RiposteConfig config)
        {
            Config = config ?? throw new ArgumentNullException(nameof(config));
            Time = 0f;
            stabDone = false;
            shoveDone = false;
            Stabbed = Shoved = Finished = false;
            UpdatePhase();
        }

        /// <summary>Прервать (враг исчез): события не сработают.</summary>
        public void Stop()
        {
            Config = null;
            Phase = RipostePhase.None;
            PhaseProgress = 0f;
            Stabbed = Shoved = false;
        }

        public void Tick(float deltaTime)
        {
            Stabbed = Shoved = Finished = false;
            if (Config == null)
                return;
            Time += Math.Max(0f, deltaTime);
            if (!stabDone && Time >= StabTime)
            {
                stabDone = true;
                Stabbed = true;
            }

            if (!shoveDone && Time >= ShoveTime)
            {
                shoveDone = true;
                Shoved = true;
            }

            if (Time >= Config.Duration)
            {
                Finished = true;
                Config = null;
                Phase = RipostePhase.None;
                PhaseProgress = 1f;
                return;
            }

            UpdatePhase();
        }

        private void UpdatePhase()
        {
            var c = Config;
            var t = Time;
            var phases = new[]
            {
                (RipostePhase.Align, c.Align), (RipostePhase.Windup, c.Windup), (RipostePhase.Thrust, c.Thrust),
                (RipostePhase.Impale, c.Impale), (RipostePhase.Shove, c.Shove), (RipostePhase.Recovery, c.Recovery)
            };
            foreach (var (phase, length) in phases)
            {
                if (t < length)
                {
                    Phase = phase;
                    PhaseProgress = length <= 0f ? 1f : t / length;
                    return;
                }

                t -= length;
            }

            Phase = RipostePhase.Recovery;
            PhaseProgress = 1f;
        }

        /// <summary>
        /// Урон бэкстаба: урон удара серии <see cref="RiposteConfig.BaseStep"/> × множитель
        /// (<see cref="RiposteRules.DamageMultiplier"/>): по ошеломлённому — <see cref="RiposteConfig.DamageMultiplier"/>,
        /// рипост спереди — <see cref="RiposteConfig.FrontDamageMultiplier"/>, по неошеломлённому (<paramref name="stunned"/> = false) —
        /// <see cref="RiposteConfig.UnstunnedDamageMultiplier"/>.
        /// </summary>
        public static HitResult Damage(DamageRules rules, ItemConfig weapon, RiposteConfig config, string targetColor,
            RiposteSide side = RiposteSide.Back, bool stunned = true)
        {
            if (rules == null || weapon == null || config == null || weapon.Combo.Count == 0)
                return new HitResult(0f, 1f, ColorEffect.Neutral);
            var step = weapon.Combo[Math.Min(config.BaseStep, weapon.Combo.Count - 1)];
            var hit = rules.Calculate(weapon, step, targetColor);
            return hit.WithDamage(hit.Damage * RiposteRules.DamageMultiplier(config, side, stunned));
        }
    }
}
