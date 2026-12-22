using System;
using GameCore;
using GameCore.Config;

namespace ColorsAction.Configs
{
    /// <summary>
    /// Configs/PropBreak.json — разрушаемый реквизит (<see cref="PropConfig.Breakable"/>: бочки, малые ящики).
    /// Ломается любым оружием, кувырком и приземлением игрока сверху, осколки — доски цвета <see cref="PropConfig.Icon"/>.
    /// </summary>
    [Preserve]
    public sealed class PropBreakConfig : IConfigPostLoad
    {
        public const string Key = "PropBreak";

        /// <summary>Здоровье. 1 — ломается с одного удара любым оружием.</summary>
        public float Hp { get; set; } = 1f;

        /// <summary>Ломается ли кувырком (и коротким отскоком) игрока.</summary>
        public bool Roll { get; set; } = true;

        /// <summary>Ломается ли, когда игрок приземляется сверху (прыжок, падение).</summary>
        public bool Land { get; set; } = true;

        /// <summary>С какой высоты (м) надо упасть, чтобы сломать: сход с соседней ступеньки не ломает.</summary>
        public float LandMinFall { get; set; } = 0.1f;

        /// <summary>Ломает ли приземление с высоты <paramref name="fallHeight"/>.</summary>
        public bool BreaksOnLanding(float fallHeight) => Land && fallHeight >= LandMinFall;

        /// <summary>Сколько досок-обломков разлетается при разрушении.</summary>
        public int Pieces { get; set; } = 9;

        /// <summary>Сколько мелких щепок.</summary>
        public int Chips { get; set; } = 8;

        /// <summary>Скорость разлёта досок (м/с) и время до исчезновения (с).</summary>
        public float Force { get; set; } = 4f;

        public float DebrisLife { get; set; } = 2.2f;

        /// <summary>Дрожь от удара, который не разбил (если Hp больше одного удара): амплитуда, м, и время, с.</summary>
        public float ShakeAmount { get; set; } = 0.05f;

        public float ShakeTime { get; set; } = 0.2f;

        /// <summary>Звуки (банк Audio.json): удар без разрушения и разрушение.</summary>
        public string HitSound { get; set; } = "world.crate_hit";

        public string BreakSound { get; set; } = "world.prop_break";

        public void OnConfigLoaded()
        {
            if (Hp <= 0f)
                throw new InvalidOperationException("PropBreak: hp must be > 0");
            LandMinFall = Math.Max(0f, LandMinFall);
            Pieces = Math.Max(0, Pieces);
            Chips = Math.Max(0, Chips);
        }
    }
}
