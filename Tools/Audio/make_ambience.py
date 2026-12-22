"""
Фон локаций (Configs/RegionMoods.json) — процедурные заготовки (numpy), стерео 48 кГц 16 бит.

hub_wind_loop        — мягкий тёплый ветер на высоте, медленные порывы (Хаб)
cemetery_night_loop  — сверчки вразнобой по сторонам и низкий ночной ветер (Кладбище)
owl_01, owl_02       — далёкая сова, разовые (событие ambient.owl)
day_birds_loop       — птицы вразнобой и едва слышный бриз (Туториал, Река)
high_wind_loop       — сильный ветер с песком (Колизей)
tower_howl_loop      — воющий ветер (Колокольня)
church_drips_loop    — капли и гулкое эхо (Церковь); сам дождь — drizzle_loop
storm_hum_loop       — низкий гул туч (Новый замок)
drizzle_loop         — мелкий дождь (Церковь)
thunder_01..03       — далёкий глухой гром, разовые (событие ambient.thunder)
crow_01, crow_02     — далёкая ворона, разовые (событие ambient.crow)

Лупы бесшовные: шум фильтруется по кругу (FFT), у порывов и сверчков целое число периодов на луп.
Запуск:  python Tools/Audio/make_ambience.py
"""
import os
import wave

import numpy as np

# Помощники — копия из make_combat_sfx.py: тот файл при импорте заново пишет все боевые звуки.
SR = 48000
ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
OUT = os.path.join(ROOT, "Assets", "Game", "Sounds", "P1", "Ambience")
LOOP = 24.0


def t_of(dur):
    return np.arange(int(dur * SR)) / SR


def spectral(x, gain_of_f):
    return np.fft.irfft(np.fft.rfft(x) * gain_of_f(np.fft.rfftfreq(len(x), 1 / SR)), len(x))


def lowpass(x, fc):
    return spectral(x, lambda f: 1 / np.sqrt(1 + (f / fc) ** 4))


def bandpass(x, lo, hi):
    return spectral(lowpass(x, hi), lambda f: 1 / np.sqrt(1 + (lo / np.maximum(f, 1e-3)) ** 4))


def write(name, left, right, peak_db):
    x = np.stack([left, right], 1)
    x = x - x.mean(0)
    x *= 10 ** (peak_db / 20) / np.abs(x).max()
    os.makedirs(OUT, exist_ok=True)
    with wave.open(os.path.join(OUT, name + ".wav"), "wb") as w:
        w.setnchannels(2)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes(np.round(x * 32767).astype(np.int16).tobytes())
    print(name, f"{len(x) / SR:.1f} s, шов {np.abs(x[0] - x[-1]).max():.4f}")


def wind(rng, lo, hi, gusts):
    """Ветер: полоса шума, громкость и яркость ходят медленными волнами (gusts — периодов на луп)."""
    t = t_of(LOOP)

    def phase(k):
        return 2 * np.pi * k * t / LOOP + rng.uniform(0, 6.28)

    swell = 0.6 + 0.25 * np.sin(phase(gusts)) + 0.15 * np.sin(phase(gusts * 2 + 1))
    n = rng.standard_normal(len(t))
    mid = (lo * hi) ** 0.5
    low, high = bandpass(n, lo, mid), bandpass(n, mid, hi)
    return low / low.std() * swell + 0.45 * high / high.std() * swell ** 2


def cricket(rng, freq, chirps, pulses):
    """Сверчок: chirps трелей на луп, в трели pulses коротких импульсов; часть трелей пропущена."""
    t = t_of(LOOP)
    period = LOOP / chirps
    env = np.zeros(len(t))
    m = int(0.022 * SR)
    pulse = np.sin(np.pi * np.arange(m) / m) ** 2
    for c in range(chirps):
        if rng.random() < 0.18:
            continue
        start = c * period + rng.uniform(0, period * 0.15)
        for p in range(pulses):
            i = int((start + p * 0.034) * SR)
            if i + m < len(env):
                env[i:i + m] += pulse * (0.6 + 0.4 * p / pulses)
    return env * (np.sin(2 * np.pi * freq * t) + 0.25 * np.sin(4 * np.pi * freq * t))


def owl(rng, base, notes):
    """Уханье: мягкие ноты с лёгким сходом высоты и дыханием; хвост — рассеянное эхо."""
    x = np.zeros(int(3.6 * SR))
    for at, dur, gain in notes:
        t = t_of(dur)
        f = base * (1 + 0.05 * np.sin(np.pi * t / dur) - 0.04 * t / dur)
        env = np.sin(np.pi * np.clip(t / dur, 0, 1)) ** 0.8
        phase = np.cumsum(f) / SR * 2 * np.pi
        tone = np.sin(phase) + 0.12 * np.sin(2 * phase)
        breath = bandpass(rng.standard_normal(len(t)), base * 0.8, base * 2.5)
        i = int(at * SR)
        x[i:i + len(t)] += gain * env * (tone + 0.06 * breath / breath.std())
    tail = t_of(1.4)
    out = []
    for _ in range(2):
        ir = lowpass(rng.standard_normal(len(tail)), 1600) * np.exp(-tail / 0.35)
        n = len(x) + len(ir)
        wet = np.fft.irfft(np.fft.rfft(x, n) * np.fft.rfft(ir, n), n)[:len(x)]
        y = 0.55 * x + 0.5 * wet / np.abs(wet).max()
        k = int(0.3 * SR)
        y[-k:] *= np.linspace(1, 0, k)
        out.append(y)
    return out


def echo(rng, x, amount, seconds=0.35):
    """Сухой звук и рассеянное эхо поля: пара каналов."""
    tail = t_of(seconds * 4)
    out = []
    for _ in range(2):
        ir = lowpass(rng.standard_normal(len(tail)), 2500) * np.exp(-tail / seconds)
        n = len(x) + len(ir)
        wet = np.fft.irfft(np.fft.rfft(x, n) * np.fft.rfft(ir, n), n)[:len(x)]
        y = (1 - amount) * x + amount * wet / max(1e-9, np.abs(wet).max())
        k = int(0.2 * SR)
        y[-k:] *= np.linspace(1, 0, k)
        out.append(y)
    return out


def bird(rng, base, songs, syllables, sweep):
    """Птица: songs коротких песен на луп, в песне syllables свистов со скольжением высоты."""
    x = np.zeros(int(LOOP * SR))
    for s in range(songs):
        at = (s + rng.uniform(0.1, 0.8)) * LOOP / songs
        gain = rng.uniform(0.5, 1)
        for k in range(syllables + rng.integers(-1, 2)):
            dur = rng.uniform(0.05, 0.11)
            t = t_of(dur)
            f = base * (1 + rng.uniform(-0.08, 0.08)) * (1 + sweep * (t / dur - 0.5) * (1 if k % 2 else -1))
            tone = np.sin(2 * np.pi * np.cumsum(f) / SR) * np.sin(np.pi * t / dur) ** 1.5
            i = int(at * SR) + int(k * 0.14 * SR)
            idx = (i + np.arange(len(t))) % len(x)
            x[idx] += gain * tone
    return x


def crow(rng, caws):
    """Карканье: пилообразный тон с хрипом, полоса 900–2600 Гц."""
    x = np.zeros(int(2.8 * SR))
    for at, dur, gain in caws:
        t = t_of(dur)
        f = 520 * (1 - 0.22 * t / dur) * (1 + 0.03 * np.sin(2 * np.pi * 38 * t))
        phase = np.cumsum(f) / SR
        saw = 2 * (phase % 1) - 1
        rasp = 0.7 + 0.5 * lowpass(rng.standard_normal(len(t)), 90) * 12
        i = int(at * SR)
        x[i:i + len(t)] += gain * bandpass(saw * rasp, 900, 2600) * np.sin(np.pi * np.clip(t / dur, 0, 1)) ** 0.6
    return echo(rng, x / np.abs(x).max(), 0.55, 0.45)


def day(seed):
    """Фон солнечных локаций."""
    rng = np.random.default_rng(seed)
    left, right = 0.05 * wind(rng, 200, 1800, 2), 0.05 * wind(rng, 200, 1800, 2)
    for base, songs, syllables, sweep, pan, gain in ((3100, 5, 4, 0.25, 0.15, 1.0), (4200, 4, 6, 0.12, 0.85, 0.7),
                                                     (2500, 3, 3, 0.4, 0.6, 0.6), (5200, 5, 5, 0.18, 0.35, 0.35)):
        b = bird(rng, base, songs, syllables, sweep) * gain
        wet = np.roll(lowpass(b, 3000), int(0.11 * SR)) * 0.35
        left += b * np.sqrt(1 - pan) + wet * 0.8
        right += b * np.sqrt(pan) + wet
    write("day_birds_loop", left, right, -9)

    left, right = wind(rng, 90, 900, 4), wind(rng, 90, 900, 4)
    t = t_of(LOOP)
    gust = (0.5 + 0.5 * np.sin(2 * np.pi * 3 * t / LOOP + 1)) ** 3
    for ch in (left, right):
        hiss = bandpass(rng.standard_normal(len(t)), 2500, 7000)
        ch += 0.5 * gust * hiss / hiss.std()
    write("high_wind_loop", left, right, -9)

    write("crow_01", *crow(rng, ((0.1, 0.34, 0.9), (0.62, 0.38, 1.0))), -8)
    write("crow_02", *crow(rng, ((0.1, 0.3, 0.7), (0.5, 0.3, 0.9), (0.9, 0.45, 1.0))), -8)


def ring_echo(rng, x, seconds):
    """Эхо каменного зала по кругу (луп остаётся бесшовным): пара каналов."""
    tail = np.zeros(len(x))
    n = int(min(LOOP, seconds * 5) * SR)
    out = []
    for _ in range(2):
        tail[:n] = lowpass(rng.standard_normal(n), 3500) * np.exp(-np.arange(n) / SR / seconds)
        wet = np.fft.irfft(np.fft.rfft(x) * np.fft.rfft(tail), len(x))
        out.append(wet / np.abs(wet).max())
    return out


def gloom(seed):
    """Фон мрачных локаций."""
    rng = np.random.default_rng(seed)
    t = t_of(LOOP)

    # вой: узкие полосы шума, высота медленно ходит — шум умножается на несущую с целым числом периодов на луп
    left, right = 0.35 * wind(rng, 60, 600, 3), 0.35 * wind(rng, 60, 600, 3)
    for base, k, pan in ((310, 2, 0.3), (415, 3, 0.7), (235, 1, 0.5)):
        f = base * (1 + 0.16 * np.sin(2 * np.pi * k * t / LOOP + rng.uniform(0, 6.28)))
        phase = np.cumsum(f) / SR
        phase *= round(phase[-1]) / phase[-1]
        breath = lowpass(rng.standard_normal(len(t)), 9)
        swell = np.clip(0.5 + 0.5 * np.sin(2 * np.pi * (k + 1) * t / LOOP + rng.uniform(0, 6.28)), 0, 1) ** 2
        tone = np.sin(2 * np.pi * phase) * (0.6 + 0.4 * breath / breath.std()) * swell
        left += 0.8 * tone * np.sqrt(1 - pan)
        right += 0.8 * tone * np.sqrt(pan)
    write("tower_howl_loop", left, right, -9)

    drops = np.zeros(len(t))
    for _ in range(26):
        d = t_of(0.07)
        f = rng.uniform(900, 2300)
        tick = np.sin(2 * np.pi * f * d * (1 + 2.5 * d)) * np.exp(-d / 0.014) * rng.uniform(0.3, 1)
        i = (int(rng.uniform(0, LOOP) * SR) + np.arange(len(d))) % len(drops)
        drops[i] += tick
    a, b = ring_echo(rng, drops, 0.9)
    air_l, air_r = wind(rng, 60, 320, 2), wind(rng, 60, 320, 2)
    write("church_drips_loop", 0.5 * drops + 0.8 * a + 0.05 * air_l, 0.5 * drops + 0.8 * b + 0.05 * air_r, -9)

    write("storm_hum_loop", wind(rng, 35, 260, 2) + 0.12 * wind(rng, 200, 1200, 3), wind(rng, 35, 260, 2) + 0.12 * wind(rng, 200, 1200, 3), -9)


def weather(seed):
    rng = np.random.default_rng(seed)
    n = int(LOOP * SR)
    out = []
    for _ in range(2):
        # редкие щелчки капель поверх ровного шороха
        ticks = np.zeros(n)
        at = rng.integers(0, n, 5200)
        np.add.at(ticks, at, rng.standard_normal(len(at)) * rng.uniform(0.2, 1, len(at)) ** 2)
        ticks = bandpass(ticks, 1500, 8000)
        hiss = bandpass(rng.standard_normal(n), 1800, 9000)
        out.append(ticks / ticks.std() + 0.45 * hiss / hiss.std())
    write("drizzle_loop", out[0], out[1], -9)

    for k, seconds in enumerate((6.5, 7.5, 5.5)):
        t = t_of(seconds)
        env = np.zeros(len(t))
        for _ in range(7):  # раскаты: несколько горбов, первый сильнее
            c = rng.uniform(0.2, seconds * 0.55)
            env += rng.uniform(0.3, 1) * np.exp(-0.5 * ((t - c) / rng.uniform(0.2, 0.7)) ** 2)
        env *= np.minimum(1, t / 0.15) * np.exp(-t / (seconds * 0.4)) * np.minimum(1, (seconds - t) / 1.0)
        pair = []
        for _ in range(2):
            low, mid = bandpass(rng.standard_normal(len(t)), 28, 130), bandpass(rng.standard_normal(len(t)), 90, 420)
            pair.append(env * (low / low.std() + 0.25 * mid / mid.std()))
        write(f"thunder_0{k + 1}", pair[0], pair[1], -6)


def main():
    rng = np.random.default_rng(22)
    write("hub_wind_loop", wind(rng, 160, 1400, 3), wind(rng, 160, 1400, 3), -9)

    left, right = 0.12 * wind(rng, 70, 500, 2), 0.12 * wind(rng, 70, 500, 2)
    for freq, chirps, pulses, pan, gain in ((4150, 26, 4, 0.2, 1.0), (4480, 21, 5, 0.8, 0.8),
                                            (3900, 33, 3, 0.55, 0.45), (4800, 17, 6, 0.05, 0.35)):
        c = cricket(rng, freq, chirps, pulses) * gain
        left += c * np.sqrt(1 - pan)
        right += c * np.sqrt(pan)
    write("cemetery_night_loop", left, right, -9)

    write("owl_01", *owl(rng, 370, ((0.1, 0.32, 0.8), (0.62, 0.16, 0.6), (0.9, 0.75, 1.0))), -8)
    write("owl_02", *owl(rng, 345, ((0.1, 0.55, 0.9), (0.95, 0.7, 1.0))), -8)
    day(23)
    gloom(24)
    weather(25)


if __name__ == "__main__":
    main()
