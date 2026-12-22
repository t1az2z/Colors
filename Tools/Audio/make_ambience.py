"""
Фон локаций (Configs/RegionMoods.json) — процедурные заготовки (numpy), стерео 48 кГц 16 бит.

hub_wind_loop        — мягкий тёплый ветер на высоте, медленные порывы (Хаб)
cemetery_night_loop  — сверчки вразнобой по сторонам и низкий ночной ветер (Кладбище)
owl_01, owl_02       — далёкая сова, разовые (событие ambient.owl)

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


if __name__ == "__main__":
    main()
