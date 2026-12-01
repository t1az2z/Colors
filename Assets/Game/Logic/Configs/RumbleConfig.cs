using System.Collections.Generic;
using GameCore;
using GameCore.Config;

namespace ColorsAction.Configs
{
    /// <summary>
    /// Configs/Rumble.json — вибрация геймпада (<see cref="Feedback.RumbleMixer"/>). События — те же id, что у звуков
    /// (Configs/Audio.json): звук игры с id из <see cref="Events"/> заодно коротко включает моторы геймпада. Числа событий —
    /// для «Сильной» вибрации, настройка игрока (Выкл / Слабая / Средняя / Сильная) умножает их на <see cref="Levels"/>.
    /// </summary>
    [Preserve]
    public sealed class RumbleConfig : IConfigPostLoad
    {
        public const string Key = "Rumble";

        /// <summary>false — вибрации нет совсем, что бы ни стояло в настройках.</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>Множитель силы для уровней настройки.</summary>
        public RumbleLevelsConfig Levels { get; set; } = new RumbleLevelsConfig();

        /// <summary>Пробный импульс в настройках, когда меняют уровень (с силой нового уровня).</summary>
        public RumbleEventConfig Preview { get; set; } = new RumbleEventConfig { Low = 0.5f, High = 0.8f, Duration = 0.25f };

        /// <summary>id события (как у звука) → импульс.</summary>
        public Dictionary<string, RumbleEventConfig> Events { get; set; } = new Dictionary<string, RumbleEventConfig>();

        /// <summary>
        /// Удержания — вибрация, пока длится состояние (код зовёт каждый кадр с силой 0..1): <c>pickup.rise</c> — предмет
        /// сцены подбора поднимается, <c>pickup.joy</c> — радость после подбора, <c>charge</c> — удержание атаки у пика заряда.
        /// <c>duration</c>, <c>fade</c>, дальность и кулдаун у них не используются.
        /// </summary>
        public Dictionary<string, RumbleEventConfig> Holds { get; set; } = new Dictionary<string, RumbleEventConfig>();

        /// <summary>За сколько секунд до пика заряда начинается вибрация удержания атаки (заканчивается с окном идеального отпускания).</summary>
        public float ChargeLead { get; set; } = 0.25f;

        public void OnConfigLoaded()
        {
            if (Levels == null)
                Levels = new RumbleLevelsConfig();
            if (Preview == null)
                Preview = new RumbleEventConfig();
            if (Events == null)
                Events = new Dictionary<string, RumbleEventConfig>();
            if (Holds == null)
                Holds = new Dictionary<string, RumbleEventConfig>();
        }
    }

    [Preserve]
    public sealed class RumbleLevelsConfig
    {
        public float Weak { get; set; } = 0.4f;
        public float Medium { get; set; } = 1f;
        /// <summary>Может быть больше 1: события усиливаются, моторы упираются в 1.</summary>
        public float Strong { get; set; } = 1.4f;
    }

    /// <summary>Импульс вибрации одного события.</summary>
    [Preserve]
    public sealed class RumbleEventConfig
    {
        /// <summary>Низкочастотный (тяжёлый, левый) мотор 0..1 — удары, тряска.</summary>
        public float Low { get; set; }

        /// <summary>Высокочастотный (лёгкий, правый) мотор 0..1 — щелчки, звон, «острые» события.</summary>
        public float High { get; set; }

        /// <summary>Длительность, с реального времени.</summary>
        public float Duration { get; set; } = 0.1f;

        /// <summary>Затухание к концу импульса: 0 — ровно всё время, 1 — линейно до нуля.</summary>
        public float Fade { get; set; }

        /// <summary>Источник дальше этого (бл) от игрока — без вибрации; 0 — не зависит от расстояния.</summary>
        public float MaxDistance { get; set; }

        /// <summary>Ближе этого (бл) — полная сила, дальше — линейно слабее до <see cref="MaxDistance"/>.</summary>
        public float MinDistance { get; set; }

        /// <summary>Не чаще, чем раз в столько секунд (серия попаданий дроби — один импульс).</summary>
        public float Cooldown { get; set; }
    }
}
