using System;
using GameCore;
using GameCore.Config;

namespace ColorsAction.Configs
{
    /// <summary>
    /// Configs/RevealCinematic.json — отлёт камеры на раскрытие зоны мира (ключ <see cref="Key"/>). Кольцо раскрытия
    /// не стартует сразу, а ждёт своей очереди: пока идёт сцена подбора, инвентарь, пауза — ждёт; потом мир застывает,
    /// камера за <see cref="FlyOut"/> отъезжает вверх и назад к месту, откуда идёт кольцо, кольцо стартует на подлёте,
    /// камера держит кадр, ведя взгляд к центру зоны, и за <see cref="FlyBack"/> возвращается. Пропуск — Esc / Start.
    /// Все времена — секунды реального времени.
    /// </summary>
    [Preserve]
    public sealed class RevealCinematicConfig : IConfigPostLoad
    {
        public const string Key = "RevealCinematic";

        /// <summary>Выключено — кольцо идёт сразу, как раньше, без отлёта.</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>Пауза от срабатывания триггера в игре до отлёта (враг успевает расколоться, дверь — тронуться).</summary>
        public float StartDelay { get; set; } = 0.5f;

        /// <summary>У костра: пауза от начала отдыха до отлёта (персонаж садится, огонь вспыхивает).</summary>
        public float BonfireDelay { get; set; } = 0.8f;

        /// <summary>Отлёт: камера от персонажа к кадру раскрытия.</summary>
        public float FlyOut { get; set; } = 1.1f;

        /// <summary>Доля отлёта, на которой стартует кольцо (камера почти на месте).</summary>
        public float RingStart { get; set; } = 0.75f;

        /// <summary>Кадр держится, пока кольцо не пройдёт эту долю своего пути, но не меньше <see cref="HoldMin"/> и не больше <see cref="HoldMax"/> от старта кольца.</summary>
        public float HoldRingFraction { get; set; } = 0.8f;

        public float HoldMin { get; set; } = 1.4f;

        public float HoldMax { get; set; } = 3.6f;

        /// <summary>Возврат камеры к персонажу.</summary>
        public float FlyBack { get; set; } = 0.9f;

        /// <summary>Пропуск (Esc / Start): возврат быстрее, кольца доигрывают во столько раз быстрее.</summary>
        public float SkipFlyBack { get; set; } = 0.45f;

        public float SkipRingSpeed { get; set; } = 4f;

        /// <summary>Наклон камеры в кадре раскрытия, градусы (обычный — 35).</summary>
        public float Pitch { get; set; } = 52f;

        /// <summary>Расстояние камеры в кадре: подбирается по размеру зоны в этих пределах, м.</summary>
        public float MinDistance { get; set; } = 24f;

        public float MaxDistance { get; set; } = 48f;

        /// <summary>Запас кадра вокруг зоны (1 — впритык).</summary>
        public float FitMargin { get; set; } = 1.15f;

        /// <summary>Какая доля столбцов зоны должна попасть в кадр (дальние хвосты большой зоны не тянут камеру).</summary>
        public float FitCoverage { get; set; } = 0.8f;

        /// <summary>Радиус зоны для подбора кадра не больше этого, м: огромную зону показывает частично.</summary>
        public float MaxFitRadius { get; set; } = 12f;

        /// <summary>Взгляд за время кадра смещается от точки кольца к центру зоны на эту долю, но не дальше <see cref="MaxFocusShift"/> м.</summary>
        public float FocusShift { get; set; } = 0.35f;

        public float MaxFocusShift { get; set; } = 6f;

        /// <summary>Точка взгляда над верхом клетки триггера, м.</summary>
        public float LookHeight { get; set; } = 0.5f;

        /// <summary>Пока держится кадр, камера чуть наезжает: расстояние в конце кадра — эта доля от начала.</summary>
        public float HoldZoom { get; set; } = 0.92f;

        /// <summary>HUD гаснет и возвращается за столько секунд.</summary>
        public float HudFade { get; set; } = 0.3f;

        public void OnConfigLoaded()
        {
            if (StartDelay < 0f || BonfireDelay < 0f || FlyOut <= 0f || FlyBack <= 0f || SkipFlyBack <= 0f)
                throw new InvalidOperationException("RevealCinematic: delays >= 0, flyOut, flyBack, skipFlyBack > 0");
            if (RingStart < 0f || RingStart > 1f || HoldRingFraction < 0f || HoldRingFraction > 1f || FitCoverage <= 0f || FitCoverage > 1f)
                throw new InvalidOperationException("RevealCinematic: ringStart, holdRingFraction, fitCoverage within 0..1");
            if (HoldMin < 0f || HoldMax < HoldMin)
                throw new InvalidOperationException("RevealCinematic: expected 0 <= holdMin <= holdMax");
            if (MinDistance <= 0f || MaxDistance < MinDistance || FitMargin <= 0f || MaxFitRadius <= 0f)
                throw new InvalidOperationException("RevealCinematic: expected 0 < minDistance <= maxDistance, fitMargin and maxFitRadius > 0");
            if (Pitch <= 0f || Pitch >= 89f || SkipRingSpeed < 1f || HoldZoom <= 0f)
                throw new InvalidOperationException("RevealCinematic: pitch within 0..89, skipRingSpeed >= 1, holdZoom > 0");
        }

        /// <summary>Сколько держать кадр после старта кольца длиной <paramref name="ringDuration"/> с.</summary>
        public float HoldFor(float ringDuration)
        {
            var t = ringDuration * HoldRingFraction;
            return t < HoldMin ? HoldMin : t > HoldMax ? HoldMax : t;
        }
    }
}
