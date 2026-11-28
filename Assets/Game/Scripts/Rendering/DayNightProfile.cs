using System;
using System.Collections.Generic;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Профиль суток локации: ключевые пресеты атмосферы по часам (ночь, рассвет, день, закат…) и путь солнца и луны.
    /// <see cref="Atmosphere"/> смешивает два соседних ключа по часу (<see cref="WorldTime.WorldClock"/> в игре,
    /// <see cref="previewHour"/> в редакторе). Время одно на весь мир, профиль у каждой локации свой.
    /// </summary>
    [CreateAssetMenu(menuName = "ColorsAction/Day Night Profile", fileName = "DayNight")]
    public sealed class DayNightProfile : ScriptableObject
    {
        [Serializable]
        public sealed class Key
        {
            [Range(0f, 24f)] public float hour;
            public AtmospherePreset preset;
        }

        [Tooltip("Ключи по часам (по возрастанию). Между соседними — плавное смешивание, после последнего — к первому через полночь.")]
        public List<Key> keys = new();

        [Header("Солнце и луна")]
        [Tooltip("Восход: солнце над горизонтом с этого часа…")]
        [Range(0f, 24f)] public float sunrise = 6f;
        [Tooltip("…до заката. Остальное время светит луна (тот же направленный свет, цвет и сила — из ночного пресета).")]
        [Range(0f, 24f)] public float sunset = 19f;
        [Tooltip("Высота светила в зените, градусы.")]
        [Range(10f, 90f)] public float maxPitch = 62f;
        [Tooltip("Высота у горизонта, градусы (ниже — длинные тени через всю карту).")]
        [Range(0f, 45f)] public float minPitch = 14f;
        [Tooltip("Поворот пути светила вокруг вертикали (середина дня), градусы.")]
        [Range(-180f, 180f)] public float yaw = -40f;
        [Tooltip("На сколько градусов светило уходит в стороны с утра до вечера.")]
        [Range(0f, 120f)] public float yawSwing = 70f;
        [Tooltip("Доля дуги у горизонта, на которой свет гаснет и разгорается (скрывает смену солнца на луну).")]
        [Range(0.01f, 0.3f)] public float horizonFade = 0.06f;

        [Header("Редактор")]
        [Tooltip("Час для предпросмотра без Play Mode.")]
        [Range(0f, 24f)] public float previewHour = 9f;

        /// <summary>Два ключа и доля между ними для часа (null, если ключей нет).</summary>
        public bool Evaluate(float hour, out AtmospherePreset a, out AtmospherePreset b, out float t)
        {
            a = b = null;
            t = 0f;
            var count = 0;
            foreach (var k in keys)
                if (k != null && k.preset != null)
                    count++;
            if (count == 0)
                return false;

            Key prev = null, next = null;
            Key first = null, last = null;
            foreach (var k in keys)
            {
                if (k == null || k.preset == null)
                    continue;
                if (first == null || k.hour < first.hour) first = k;
                if (last == null || k.hour > last.hour) last = k;
                if (k.hour <= hour && (prev == null || k.hour > prev.hour)) prev = k;
                if (k.hour > hour && (next == null || k.hour < next.hour)) next = k;
            }

            prev ??= last; // до первого ключа — хвост вчерашних суток
            next ??= first;
            var span = next.hour - prev.hour;
            if (span <= 0f) span += 24f;
            var since = hour - prev.hour;
            if (since < 0f) since += 24f;
            a = prev.preset;
            b = next.preset;
            t = span > 0f ? Mathf.Clamp01(since / span) : 0f;
            t = t * t * (3f - 2f * t);
            return true;
        }

        /// <summary>
        /// Направление светила и множитель его силы: днём — солнце по дуге восход → закат, ночью — луна по такой же дуге;
        /// у горизонта свет гаснет, поэтому смена солнца на луну не видна.
        /// </summary>
        public void Light(float hour, out float pitch, out float yawAngle, out float intensity)
        {
            var dayLength = Mathf.Repeat(sunset - sunrise, 24f);
            if (dayLength <= 0f) dayLength = 12f;
            var sinceRise = Mathf.Repeat(hour - sunrise, 24f);
            float s;
            if (sinceRise < dayLength)
                s = sinceRise / dayLength;
            else
                s = (sinceRise - dayLength) / Mathf.Max(0.01f, 24f - dayLength);
            var arc = Mathf.Sin(s * Mathf.PI);
            pitch = Mathf.Lerp(minPitch, maxPitch, arc);
            yawAngle = yaw + Mathf.Lerp(-yawSwing, yawSwing, s);
            var edge = Mathf.Min(s, 1f - s) / horizonFade;
            intensity = Mathf.Clamp01(edge);
            intensity = intensity * intensity * (3f - 2f * intensity);
        }

        public static event Action<DayNightProfile> Changed;

        private void OnValidate() => Changed?.Invoke(this);
    }
}
