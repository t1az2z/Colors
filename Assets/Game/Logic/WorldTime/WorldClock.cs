using System;
using ColorsAction.Configs;
using GameCore.Ticking;

namespace ColorsAction.WorldTime
{
    /// <summary>
    /// Игровое время суток — одно на весь мир (у каждой локации только свой вид часов, профиль суток в Unity).
    /// Идёт по игровому времени (пауза и сцена подбора его останавливают) и только пока <c>canRun</c> — в игре,
    /// инвентаре и у костра, но не в главном меню и паузе. Сутки — <see cref="DayNightConfig.CycleMinutes"/>.
    /// <see cref="DayNightConfig.Enabled"/> = false — часы стоят. <see cref="BeginSkip"/> — быстрая промотка (костёр): заданные часы за заданные секунды, потом обычный ход.
    /// </summary>
    public sealed class WorldClock : ITickable
    {
        private readonly Func<bool> canRun;
        private float skipLeft;
        private float skipRate;

        public WorldClock(DayNightConfig config, Func<bool> canRun = null)
        {
            Config = config ?? new DayNightConfig();
            this.canRun = canRun;
            Hour = Wrap(Config.StartHour);
        }

        public DayNightConfig Config { get; }

        /// <summary>Час суток 0..24 (дробный).</summary>
        public float Hour { get; private set; }

        /// <summary>Сколько раз сутки перешли через полночь.</summary>
        public int Day { get; private set; }

        /// <summary>Доля суток 0..1 (0 — полночь).</summary>
        public float DayFraction => Hour / 24f;

        /// <summary>Идёт промотка (<see cref="BeginSkip"/>).</summary>
        public bool IsSkipping => skipLeft > 0f;

        /// <summary>Игровых часов за секунду обычного хода.</summary>
        public float HoursPerSecond => 24f / (Config.CycleMinutes * 60f);

        public static float Wrap(float hour)
        {
            hour %= 24f;
            return hour < 0f ? hour + 24f : hour;
        }

        public void Tick(float deltaTime)
        {
            if (deltaTime <= 0f || !Config.Enabled)
                return;
            if (IsSkipping)
            {
                var step = Math.Min(skipLeft, skipRate * deltaTime);
                skipLeft -= step;
                if (skipLeft < 1e-5f)
                    skipLeft = 0f;
                Advance(step);
                return;
            }

            if (canRun == null || canRun())
                Advance(HoursPerSecond * deltaTime);
        }

        /// <summary>Промотать <paramref name="hours"/> часов за <paramref name="seconds"/> секунд (0 — сразу).</summary>
        public void BeginSkip(float hours, float seconds)
        {
            if (hours <= 0f || !Config.Enabled)
                return;
            if (seconds <= 0f)
            {
                Advance(hours);
                skipLeft = 0f;
                return;
            }

            skipLeft = hours;
            skipRate = hours / seconds;
        }

        /// <summary>Поставить час (отладка, сохранения).</summary>
        public void SetHour(float hour)
        {
            Hour = Wrap(hour);
            skipLeft = 0f;
        }

        /// <summary>Восстановить час и номер дня (загрузка сохранения), промотка сбрасывается. Часы выключены — час остаётся стартовым.</summary>
        public void Restore(float hour, int day)
        {
            SetHour(Config.Enabled ? hour : Config.StartHour);
            Day = Math.Max(0, day);
        }

        private void Advance(float hours)
        {
            var next = Hour + hours;
            while (next >= 24f)
            {
                next -= 24f;
                Day++;
            }

            Hour = next;
        }
    }
}
