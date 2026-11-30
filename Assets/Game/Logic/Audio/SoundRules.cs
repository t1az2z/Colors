using System;
using System.Collections.Generic;

namespace ColorsAction.Audio
{
    /// <summary>Выбор варианта клипа: случайный без повтора подряд, по номеру или серией.</summary>
    public static class SoundPicker
    {
        /// <summary>Случайный вариант из <paramref name="count"/>, не равный <paramref name="last"/> (если вариантов больше одного).</summary>
        /// <param name="random01">Случайное число 0..1 (не включая 1).</param>
        public static int Random(int count, int last, double random01)
        {
            if (count <= 1)
                return 0;
            if (last < 0 || last >= count)
                return Clamp((int)(random01 * count), count);
            // Один из остальных count-1 вариантов: сдвиг за пропущенным last.
            var i = Clamp((int)(random01 * (count - 1)), count - 1);
            return i >= last ? i + 1 : i;
        }

        /// <summary>Вариант по номеру: за пределами — крайний.</summary>
        public static int Index(int count, int index) => count <= 0 ? 0 : Math.Max(0, Math.Min(count - 1, index));

        private static int Clamp(int i, int count) => Math.Max(0, Math.Min(count - 1, i));
    }

    /// <summary>
    /// Серия монет: ноты 01→06 подряд, пока монеты сыплются чаще <see cref="ResetAfter"/>;
    /// после шестой — снова первая, после паузы — тоже с первой.
    /// </summary>
    public sealed class CoinSeries
    {
        private readonly int count;
        private int next;
        private double last = double.NegativeInfinity;

        public CoinSeries(int count, float resetAfter)
        {
            this.count = Math.Max(1, count);
            ResetAfter = resetAfter;
        }

        public float ResetAfter { get; set; }

        /// <summary>Номер ноты (0..count-1) для монеты в момент <paramref name="now"/> (секунды).</summary>
        public int Next(double now)
        {
            if (now - last > ResetAfter)
                next = 0;
            last = now;
            var index = next;
            next = (next + 1) % count;
            return index;
        }
    }

    /// <summary>Громкость и высота звука: категория × событие × приглушение × расстояние.</summary>
    public static class AudioMix
    {
        /// <summary>Громкость голоса 0..1 (общая громкость — отдельно, на AudioListener).</summary>
        public static float Volume(float eventVolume, float categoryVolume, float muffle, float distanceGain) =>
            Clamp01(eventVolume * Clamp01(categoryVolume) * Clamp01(muffle) * Clamp01(distanceGain));

        /// <summary>Громкость категории по ползункам: музыка — <paramref name="music"/>, мир и интерфейс — <paramref name="effects"/>.</summary>
        public static float CategoryVolume(SoundCategory category, float music, float effects) =>
            category == SoundCategory.Music ? Clamp01(music) : Clamp01(effects);

        /// <summary>Затухание с расстоянием: 1 до <paramref name="min"/>, 0 с <paramref name="max"/>, между — плавно. max ≤ 0 — без затухания.</summary>
        public static float DistanceGain(float distance, float min, float max)
        {
            if (max <= 0f)
                return 1f;
            if (distance <= min)
                return 1f;
            if (distance >= max)
                return 0f;
            var t = (distance - min) / Math.Max(0.001f, max - min);
            var k = 1f - t;
            return k * k * (3f - 2f * k);
        }

        /// <summary>Высота: 1 ± <paramref name="spread"/> по <paramref name="random01"/>, умножено на <paramref name="mufflePitch"/>.</summary>
        public static float Pitch(float spread, double random01, float mufflePitch = 1f) =>
            (1f + Math.Max(0f, spread) * (float)(random01 * 2.0 - 1.0)) * mufflePitch;

        /// <summary>
        /// Плавное колебание лупа в [-<paramref name="amount"/>, <paramref name="amount"/>]: два синуса с несоизмеримыми частотами
        /// (повтор не слышен), <paramref name="phase"/> — свой у каждого источника, чтобы два костра не гуляли в такт.
        /// </summary>
        public static float Drift(double time, float speed, float phase, float amount)
        {
            if (amount <= 0f || speed <= 0f)
                return 0f;
            var t = time * speed * 2.0 * Math.PI;
            var v = 0.6 * Math.Sin(t + phase) + 0.4 * Math.Sin(t * 2.37 + phase * 1.7 + 1.3);
            return (float)(v * amount);
        }

        /// <summary>Значение приглушения: от 1 (нет) до <paramref name="target"/>, шагом за <paramref name="fade"/> секунд.</summary>
        public static float Approach(float value, float target, float dt, float fade)
        {
            if (fade <= 0f)
                return target;
            var step = dt / fade;
            return value < target ? Math.Min(target, value + step) : Math.Max(target, value - step);
        }

        /// <summary>Приглушение мира: 1 — обычно, <paramref name="amount"/> 0..1 — доля пути к глухому значению <paramref name="muffled"/>.</summary>
        public static float Muffled(float amount, float muffled) => 1f + (muffled - 1f) * Clamp01(amount);

        /// <summary>Громкость боевого слоя: к 1 за <paramref name="fadeIn"/> в бою, к 0 за <paramref name="fadeOut"/> после.</summary>
        public static float CombatGain(float gain, bool inCombat, float dt, float fadeIn, float fadeOut) =>
            Approach(gain, inCombat ? 1f : 0f, dt, inCombat ? fadeIn : fadeOut);

        public static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
    }

    /// <summary>Голос пула для выбора: занят ли, приоритет, когда начался, какое событие.</summary>
    public struct VoiceSlot
    {
        public bool Busy;
        public int Priority;
        public double Started;
        public string Event;
    }

    /// <summary>
    /// Лимит голосов: свободный голос; копий события больше <c>maxInstances</c> — вытесняется самая старая копия;
    /// всё занято — самый низкий приоритет (среди равных — самый старый), если он не выше нового звука.
    /// </summary>
    public static class VoiceAllocator
    {
        /// <summary>Индекс голоса для нового звука или -1 — звук не играет.</summary>
        public static int Choose(IReadOnlyList<VoiceSlot> voices, string eventId, int priority, int maxInstances)
        {
            if (voices == null || voices.Count == 0)
                return -1;
            if (maxInstances > 0)
            {
                var copies = 0;
                var oldest = -1;
                for (int i = 0; i < voices.Count; i++)
                {
                    if (!voices[i].Busy || voices[i].Event != eventId)
                        continue;
                    copies++;
                    if (oldest < 0 || voices[i].Started < voices[oldest].Started)
                        oldest = i;
                }

                if (copies >= maxInstances)
                    return oldest;
            }

            var victim = -1;
            for (int i = 0; i < voices.Count; i++)
            {
                if (!voices[i].Busy)
                    return i;
                if (victim < 0 || voices[i].Priority < voices[victim].Priority ||
                    (voices[i].Priority == voices[victim].Priority && voices[i].Started < voices[victim].Started))
                    victim = i;
            }

            return voices[victim].Priority <= priority ? victim : -1;
        }
    }

    /// <summary>
    /// Две дорожки музыки с плавным переходом: новая тема входит на свободной дорожке, старая уходит.
    /// <see cref="Track"/> и <see cref="Gain"/> — что и как громко играет каждая дорожка.
    /// </summary>
    public sealed class MusicCrossfade
    {
        private readonly string[] tracks = new string[2];
        private readonly float[] gains = new float[2];
        private int current;

        /// <summary>Тема дорожки (null — тишина).</summary>
        public string Track(int slot) => tracks[slot];

        /// <summary>Громкость дорожки 0..1.</summary>
        public float Gain(int slot) => gains[slot];

        /// <summary>Сейчас звучащая (или входящая) тема.</summary>
        public string Current => tracks[current];

        /// <summary>Дорожка, на которой только что сменилась тема (её надо перезапустить), иначе -1.</summary>
        public int Started { get; private set; } = -1;

        /// <summary>Сменить тему. Та же — ничего; уходящая тема, которая ещё звучит, возвращается без перезапуска.</summary>
        public void Play(string track)
        {
            Started = -1;
            if (tracks[current] == track)
                return;
            var other = 1 - current;
            current = other;
            if (tracks[other] == track && gains[other] > 0f)
                return;
            tracks[other] = track;
            gains[other] = 0f;
            Started = other;
        }

        /// <summary>Кадр перехода: текущая дорожка к 1, другая к 0 за <paramref name="fade"/> секунд.</summary>
        public void Tick(float dt, float fade)
        {
            gains[current] = AudioMix.Approach(gains[current], tracks[current] != null ? 1f : 0f, dt, fade);
            var other = 1 - current;
            gains[other] = AudioMix.Approach(gains[other], 0f, dt, fade);
            if (gains[other] <= 0f)
                tracks[other] = null;
        }
    }
}
