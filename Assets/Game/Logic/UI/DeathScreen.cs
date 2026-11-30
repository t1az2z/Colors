using System;
using System.Collections.Generic;
using ColorsAction.Combat;
using ColorsAction.Configs;

namespace ColorsAction.UI
{
    /// <summary>
    /// Ход экрана смерти по времени от гибели: осколки летят → заливка → экран закрыт (перенос к костру) → раскрытие.
    /// <see cref="Progress"/> — значение для шейдера: 0 — пусто, 1 — закрыто, 2 — клетки ушли тем же порядком.
    /// </summary>
    public sealed class DeathTimeline
    {
        private readonly DeathScreenConfig config;

        public DeathTimeline(DeathScreenConfig config)
        {
            this.config = config ?? throw new ArgumentNullException(nameof(config));
        }

        public float CoverStart => config.ShatterSeconds;
        public float CoverEnd => CoverStart + config.CoverSeconds;
        public float UncoverStart => CoverEnd + config.HoldSeconds;
        public float End => UncoverStart + config.UncoverSeconds;

        /// <summary>Когда игроку возвращается управление.</summary>
        public float ControlTime => UncoverStart + config.UncoverSeconds * config.ControlAt;

        public float Progress(float t)
        {
            if (t <= CoverStart)
                return 0f;
            if (t < CoverEnd)
                return (t - CoverStart) / config.CoverSeconds;
            if (t < UncoverStart)
                return 1f;
            if (t < End)
                return 1f + (t - UncoverStart) / config.UncoverSeconds;
            return 2f;
        }

        /// <summary>Экран закрыт целиком: можно переносить игрока и камеру.</summary>
        public bool Covered(float t) => t >= CoverEnd;

        /// <summary>Заливка видна хоть немного.</summary>
        public bool Visible(float t) => t > CoverStart && t < End;

        public bool Done(float t) => t >= End;
    }

    /// <summary>
    /// Случайный паттерн с весами, не повторяя последние <see cref="DeathScreenConfig.AvoidRecent"/>:
    /// игрок почти каждый раз видит новый.
    /// </summary>
    public sealed class DeathPatternPicker
    {
        private readonly List<DeathPatternConfig> eligible = new List<DeathPatternConfig>();
        private readonly List<string> recent = new List<string>();
        private readonly int avoid;
        private readonly Random rng;

        public DeathPatternPicker(IEnumerable<DeathPatternConfig> patterns, int avoidRecent, Random rng)
        {
            this.rng = rng ?? new Random();
            if (patterns != null)
                foreach (var p in patterns)
                    if (p != null && p.Enabled && p.Weight > 0f)
                        eligible.Add(p);
            avoid = Math.Max(0, Math.Min(avoidRecent, eligible.Count - 1));
        }

        /// <summary>Последние выпавшие id, старые первыми.</summary>
        public IReadOnlyList<string> Recent => recent;

        public int Count => eligible.Count;

        /// <summary>Следующий паттерн; null — нет ни одного включённого.</summary>
        public DeathPatternConfig Next()
        {
            if (eligible.Count == 0)
                return null;
            var total = 0f;
            foreach (var p in eligible)
                if (!recent.Contains(p.Id))
                    total += p.Weight;
            var pick = eligible[eligible.Count - 1];
            if (total > 0f)
            {
                var r = (float)rng.NextDouble() * total;
                foreach (var p in eligible)
                {
                    if (recent.Contains(p.Id))
                        continue;
                    pick = p;
                    r -= p.Weight;
                    if (r < 0f)
                        break;
                }
            }

            recent.Add(pick.Id);
            while (recent.Count > avoid)
                recent.RemoveAt(0);
            return pick;
        }
    }

    /// <summary>
    /// Два цвета заливки: цвет убийцы и цвет, которым его надо бить (напротив на круге — максимальный урон).
    /// Нет убийцы (падение, утопление) — <see cref="Killer"/> null, берутся нейтральные цвета из конфига.
    /// Убийца не на круге — второй цвет нейтральный.
    /// </summary>
    public readonly struct DeathColors
    {
        public readonly string Killer;
        public readonly string Counter;

        public DeathColors(string killer, string counter)
        {
            Killer = killer;
            Counter = counter;
        }

        public static DeathColors Resolve(ColorWheel wheel, string killerColor)
        {
            if (string.IsNullOrEmpty(killerColor) || string.Equals(killerColor, "none", StringComparison.OrdinalIgnoreCase))
                return new DeathColors(null, null);
            return new DeathColors(killerColor, wheel?.Opposite(killerColor));
        }
    }

    /// <summary>Проверки паттернов (для тестов и редактора): пустые/повторные id, куб только на шестиугольной сетке.</summary>
    public static class DeathPatterns
    {
        public static List<string> Problems(DeathScreenConfig config)
        {
            var problems = new List<string>();
            var ids = new HashSet<string>();
            foreach (var p in config?.Patterns ?? new List<DeathPatternConfig>())
            {
                if (string.IsNullOrEmpty(p.Id))
                {
                    problems.Add("pattern without id");
                    continue;
                }

                if (!ids.Add(p.Id))
                    problems.Add($"{p.Id}: duplicate id");
                if ((p.Shape == DeathShape.Cube) != (p.Grid == DeathGrid.Hex))
                    problems.Add($"{p.Id}: shape Cube goes only with grid Hex and back");
            }

            return problems;
        }
    }
}
