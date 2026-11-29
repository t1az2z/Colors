using System;
using GameCore;
using GameCore.Config;

namespace ColorsAction.Configs
{
    /// <summary>
    /// Configs/Reveal.json — эффект раскрытия зоны мира (<see cref="Level.WorldReveal"/>): кольцо от объекта-триггера
    /// до краёв зоны, белая кромка на границе, панч скейла у россыпи. Шейдеры — ColorsAction/Terrain и /Scatter.
    /// </summary>
    [Preserve]
    public sealed class RevealConfig : IConfigPostLoad
    {
        public const string Key = "Reveal";

        /// <summary>Скорость кольца, м/с.</summary>
        public float Speed { get; set; } = 8f;

        /// <summary>Самое короткое и самое долгое раскрытие, с: маленькая зона не мелькает, большая не тянется.</summary>
        public float MinDuration { get; set; } = 1.2f;

        public float MaxDuration { get; set; } = 4f;

        /// <summary>Пауза перед стартом кольца, с (успеть увидеть, что сработало).</summary>
        public float Delay { get; set; } = 0.25f;

        /// <summary>Ширина белой кромки, м.</summary>
        public float EdgeWidth { get; set; } = 0.7f;

        /// <summary>Яркость кромки (больше 1 — светится в bloom).</summary>
        public float EdgeIntensity { get; set; } = 2.2f;

        /// <summary>Цвет кромки (hex).</summary>
        public string EdgeColor { get; set; } = "#FFFFFF";

        /// <summary>Неровность кольца, м: кромка не идеальный круг.</summary>
        public float EdgeNoise { get; set; } = 0.35f;

        /// <summary>Сколько длится панч скейла у появляющейся россыпи, с.</summary>
        public float PunchDuration { get; set; } = 0.45f;

        /// <summary>Сила перелёта панча (0 — без перелёта, 1.7 — около 10%, 3 — около 25%).</summary>
        public float PunchOvershoot { get; set; } = 2.4f;

        public void OnConfigLoaded()
        {
            Speed = Math.Max(0.1f, Speed);
            MinDuration = Math.Max(0f, MinDuration);
            MaxDuration = Math.Max(MinDuration, MaxDuration);
            Delay = Math.Max(0f, Delay);
            EdgeWidth = Math.Max(0.01f, EdgeWidth);
            PunchDuration = Math.Max(0.01f, PunchDuration);
        }

        /// <summary>Длительность раскрытия зоны радиусом <paramref name="radius"/>, с.</summary>
        public float DurationFor(float radius) => Math.Min(MaxDuration, Math.Max(MinDuration, radius / Speed));
    }
}
