using System;
using System.Collections.Generic;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Музыка поверх обычной (<see cref="AudioService"/>): тема боя с боссом (<see cref="BossTheme"/>, ставит
    /// <see cref="BossController"/>) и тишина у костра перед боссом (<see cref="Quiet"/>, зоны <see cref="BossBonfireZone"/>).
    /// В тишине остаётся эмбиент — и в игре, и в главном меню.
    /// </summary>
    public static class MusicOverride
    {
        private static readonly List<Func<bool>> quiet = new List<Func<bool>>();

        /// <summary>Тема боя с боссом (ключ клипа), null — боя нет. Глушит остальную музыку и боевой слой.</summary>
        public static string BossTheme { get; set; }

        /// <summary>Хоть одна зона тишины сейчас действует (игрок у костра перед непобеждённым боссом).</summary>
        public static bool Quiet
        {
            get
            {
                for (int i = quiet.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        if (quiet[i]())
                            return true;
                    }
                    catch (Exception)
                    {
                        // Зона живёт на объекте сцены, который уже уничтожен (перезагрузка сцены): просто не считаем её.
                    }
                }

                return false;
            }
        }

        /// <summary>Зарегистрировать зону тишины: <paramref name="active"/> опрашивается каждый кадр музыки.</summary>
        public static void AddQuiet(Func<bool> active)
        {
            if (active != null && !quiet.Contains(active))
                quiet.Add(active);
        }

        public static void RemoveQuiet(Func<bool> active) => quiet.Remove(active);
    }
}
