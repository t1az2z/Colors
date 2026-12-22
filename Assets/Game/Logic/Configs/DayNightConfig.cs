using System;
using GameCore;
using GameCore.Config;

namespace ColorsAction.Configs
{
    /// <summary>
    /// Configs/DayNight.json — цикл дня и ночи (<see cref="ColorsAction.WorldTime.WorldClock"/>): длина суток в реальных
    /// минутах, стартовый час, промотка времени у костра и проявление меню костра. Как выглядит каждый час — Unity-ассет
    /// профиля суток локации (DayNightProfile).
    /// </summary>
    [Preserve]
    public sealed class DayNightConfig : IConfigPostLoad
    {
        public const string Key = "DayNight";

        /// <summary>
        /// Идёт ли время. false — часы стоят на <see cref="StartHour"/>, промотки у костра нет, час из сохранения не
        /// берётся: вид задаёт настроение локации (<see cref="RegionMoodsConfig"/>).
        /// </summary>
        public bool Enabled { get; set; } = true;

        /// <summary>Полные сутки, реальные минуты игрового времени (пауза и замедления их растягивают).</summary>
        public float CycleMinutes { get; set; } = 15f;

        /// <summary>Час, с которого начинается игра (0..24).</summary>
        public float StartHour { get; set; } = 9f;

        /// <summary>На сколько часов вперёд проматывается время, когда игрок садится у костра.</summary>
        public float BonfireSkipHours { get; set; } = 3f;

        /// <summary>За сколько секунд проходит промотка у костра (0 — сразу).</summary>
        public float BonfireSkipSeconds { get; set; } = 3f;

        /// <summary>Меню костра проявляется за столько секунд после промотки (0 — сразу).</summary>
        public float BonfireMenuFadeSeconds { get; set; } = 1f;

        public void OnConfigLoaded()
        {
            CycleMinutes = Math.Max(0.1f, CycleMinutes);
            StartHour = WorldTime.WorldClock.Wrap(StartHour);
            BonfireSkipHours = Math.Max(0f, Math.Min(24f, BonfireSkipHours));
            BonfireSkipSeconds = Math.Max(0f, BonfireSkipSeconds);
            BonfireMenuFadeSeconds = Math.Max(0f, BonfireMenuFadeSeconds);
        }
    }
}
