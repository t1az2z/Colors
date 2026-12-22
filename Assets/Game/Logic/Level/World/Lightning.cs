using System;
using ColorsAction.Configs;

namespace ColorsAction.Level
{
    /// <summary>
    /// Зарницы над локацией (<see cref="MoodLightning"/>): вспышка из двух мягких импульсов раз в
    /// <c>minDelay</c>..<c>maxDelay</c> секунд, гром — через паузу после неё. Не чаще двух импульсов на вспышку, пауза
    /// между вспышками от 4 с: частое мигание опасно для светочувствительных.
    /// </summary>
    public sealed class Lightning
    {
        /// <summary>Сколько длится вспышка, с.</summary>
        public const float Duration = 0.9f;

        private readonly MoodLightning config;
        private readonly Random random;
        private float untilFlash;
        private float flash = Duration;
        private float untilThunder = -1f;
        private float power;

        /// <summary>Яркость вспышки сейчас, 0..1 (уже умножена на силу из конфига).</summary>
        public float Level => flash < Duration ? Shape(flash) * power : 0f;

        public Lightning(MoodLightning config, int seed)
        {
            this.config = config;
            random = new Random(seed);
            untilFlash = Range(config.MinDelay, config.MaxDelay) * 0.5f;
        }

        /// <param name="active">Над локацией ли игрок; нет — новых вспышек нет, начатая догорает.</param>
        /// <returns>true — в этот кадр гремит гром.</returns>
        public bool Tick(float dt, bool active)
        {
            if (flash < Duration)
                flash += dt;
            if (active && (untilFlash -= dt) <= 0f)
            {
                Strike();
                untilFlash = Range(config.MinDelay, config.MaxDelay);
            }

            if (untilThunder < 0f)
                return false;
            untilThunder -= dt;
            return untilThunder < 0f;
        }

        /// <summary>Вспышка прямо сейчас.</summary>
        public void Strike()
        {
            flash = 0f;
            power = config.Strength * Range(0.6f, 1f);
            untilThunder = Range(config.MinThunder, config.MaxThunder);
        }

        /// <summary>Два импульса: слабый предвестник и главный с долгим затуханием.</summary>
        public static float Shape(float t)
        {
            if (t < 0f || t >= Duration)
                return 0f;
            var first = 0.5f * Pulse(t, 0.05f, 0.07f);
            var second = Pulse(t - 0.22f, 0.05f, 0.2f);
            return Math.Min(1f, first + second) * (1f - t / Duration * 0.2f) * Math.Min(1f, (Duration - t) / 0.15f);
        }

        private static float Pulse(float t, float rise, float decay) =>
            t <= 0f ? 0f : t < rise ? t / rise : (float)Math.Exp(-(t - rise) / decay);

        private float Range(float min, float max) => min + (max - min) * (float)random.NextDouble();
    }
}
