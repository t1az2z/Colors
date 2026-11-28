using System.Collections.Generic;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Общая прозрачность HUD от нескольких источников (костёр, …): каждый просит свою цель и скорость, итог —
    /// произведение. Применяет тот, кто владеет CanvasGroup HUD (<see cref="MainMenuStage"/>: alpha = меню × <see cref="Alpha"/>).
    /// </summary>
    public static class HudFade
    {
        private sealed class Request
        {
            public float Value = 1f;
            public float Target = 1f;
            public float Seconds;
        }

        private static readonly Dictionary<object, Request> Requests = new();
        private static int lastFrame = -1;

        /// <summary>Источник <paramref name="owner"/> хочет HUD с прозрачностью <paramref name="alpha"/> за <paramref name="seconds"/> с.</summary>
        public static void Set(object owner, float alpha, float seconds)
        {
            if (!Requests.TryGetValue(owner, out var r))
                Requests[owner] = r = new Request();
            r.Target = Mathf.Clamp01(alpha);
            r.Seconds = seconds;
            if (seconds <= 0f)
                r.Value = r.Target;
        }

        /// <summary>Итоговая прозрачность (двигается к целям по реальному времени раз в кадр).</summary>
        public static float Alpha
        {
            get
            {
                if (lastFrame != Time.frameCount)
                {
                    lastFrame = Time.frameCount;
                    foreach (var r in Requests.Values)
                        r.Value = r.Seconds <= 0f ? r.Target : Mathf.MoveTowards(r.Value, r.Target, Time.unscaledDeltaTime / r.Seconds);
                }

                var a = 1f;
                foreach (var r in Requests.Values)
                    a *= r.Value;
                return a;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            Requests.Clear();
            lastFrame = -1;
        }
    }
}
