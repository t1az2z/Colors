using System;
using System.Collections.Generic;
using ColorsAction.Configs;
using ColorsAction.Settings;

namespace ColorsAction.Feedback
{
    /// <summary>
    /// Смешивание импульсов вибрации без движка: события (<see cref="RumbleConfig.Events"/>) складываются в список
    /// активных импульсов, моторы в кадре — максимум по ним (не сумма: серия ударов не разгоняет моторы до 1).
    /// Сила умножается на уровень настройки (<see cref="LevelGain"/>) и на расстояние до источника.
    /// </summary>
    public sealed class RumbleMixer
    {
        private struct Pulse
        {
            public float Low;
            public float High;
            public double Start;
            public double End;
            public float Fade;
            public bool Ui;
        }

        private readonly List<Pulse> pulses = new List<Pulse>();
        private readonly Dictionary<string, double> lastAt = new Dictionary<string, double>();
        private readonly RumbleConfig config;

        public RumbleMixer(RumbleConfig config) => this.config = config ?? new RumbleConfig();

        public RumbleConfig Config => config;

        /// <summary>Есть активные импульсы.</summary>
        public bool Active => pulses.Count > 0;

        public static float LevelGain(RumbleConfig config, VibrationLevel level)
        {
            if (config == null || !config.Enabled)
                return 0f;
            var levels = config.Levels ?? new RumbleLevelsConfig();
            switch (level)
            {
                case VibrationLevel.Weak: return Clamp01(levels.Weak);
                case VibrationLevel.Medium: return Clamp01(levels.Medium);
                case VibrationLevel.Strong: return Clamp01(levels.Strong);
                default: return 0f;
            }
        }

        /// <summary>Множитель силы по расстоянию до источника: 1 ближе <c>MinDistance</c>, 0 дальше <c>MaxDistance</c>.</summary>
        public static float DistanceGain(RumbleEventConfig e, float distance)
        {
            if (e == null || e.MaxDistance <= 0f || distance <= e.MinDistance)
                return 1f;
            if (distance >= e.MaxDistance)
                return 0f;
            var span = e.MaxDistance - e.MinDistance;
            return span <= 0f ? 0f : 1f - (distance - e.MinDistance) / span;
        }

        /// <summary>
        /// Событие игры (id звука). Нет в конфиге, слишком далеко, на кулдауне или уровень «Выкл» — false.
        /// <paramref name="distance"/> — до игрока, бл (0 — у самого игрока или без точки).
        /// </summary>
        public bool Trigger(string id, float distance, VibrationLevel level, double now)
        {
            if (string.IsNullOrEmpty(id) || config.Events == null || !config.Events.TryGetValue(id, out var e) || e == null)
                return false;
            var gain = LevelGain(config, level) * DistanceGain(e, distance);
            if (gain <= 0f)
                return false;
            if (e.Cooldown > 0f && lastAt.TryGetValue(id, out var last) && now - last < e.Cooldown)
                return false;
            lastAt[id] = now;
            Add(e.Low * gain, e.High * gain, e.Duration, e.Fade, now, false);
            return true;
        }

        /// <summary>Пробный импульс настроек (<see cref="RumbleConfig.Preview"/>) с силой уровня; переживает паузу.</summary>
        public bool Preview(VibrationLevel level, double now)
        {
            var e = config.Preview;
            var gain = LevelGain(config, level);
            if (e == null || gain <= 0f)
                return false;
            Add(e.Low * gain, e.High * gain, e.Duration, e.Fade, now, true);
            return true;
        }

        /// <summary>Импульс напрямую (без конфига): <paramref name="ui"/> — из меню, переживает паузу.</summary>
        public void Add(float low, float high, float duration, float fade, double now, bool ui)
        {
            low = Clamp01(low);
            high = Clamp01(high);
            if (low <= 0f && high <= 0f)
                return;
            pulses.Add(new Pulse
            {
                Low = low,
                High = high,
                Start = now,
                End = now + Math.Max(0.01f, duration),
                Fade = Clamp01(fade),
                Ui = ui
            });
        }

        /// <summary>Моторы сейчас (0..1); закончившиеся импульсы убираются.</summary>
        public void Sample(double now, out float low, out float high)
        {
            low = 0f;
            high = 0f;
            for (int i = pulses.Count - 1; i >= 0; i--)
            {
                var p = pulses[i];
                if (now >= p.End)
                {
                    pulses.RemoveAt(i);
                    continue;
                }

                var t = (float)((now - p.Start) / (p.End - p.Start));
                var envelope = 1f - p.Fade * Clamp01(t);
                low = Math.Max(low, p.Low * envelope);
                high = Math.Max(high, p.High * envelope);
            }
        }

        /// <summary>Убрать импульсы игры (пауза), оставить импульсы меню.</summary>
        public void ClearGameplay() => pulses.RemoveAll(p => !p.Ui);

        public void Clear() => pulses.Clear();

        private static float Clamp01(float v) => float.IsNaN(v) ? 0f : Math.Max(0f, Math.Min(1f, v));
    }
}
