"""
Звуки разводного моста (DrawBridge): исходник — World/bridge_lower.wav (скрип механизма, перебор цепи, «бум» в 2.33 с).
Целиком он не совпадал с анимацией: створка падает за ~1.4 с (Bridges.json: fallDelay 0.18 + падение 72° → 0°), а удар
в файле звучал на секунду позже. Поэтому файл режется на две части, а удар играет DrawBridge.Land в момент касания:
  bridge_fall.wav  — последние FALL_LEN с до удара (скрип и цепь), конец мягко гаснет; играет, когда цепи лопнули;
  bridge_land.wav  — сам удар с хвостом; играет при первом касании земли (отскоки — тише, тот же файл).
И синтез (numpy):
  bridge_chain_snap.wav — звон цепи: резкий щелчок разрыва, звон стальных звеньев (негармоничные частичные) и
                          россыпь звонких «дзынь» падающих звеньев, ~1.1 с.
Запуск: python Tools/Audio/make_bridge_sfx.py   (48 кГц, 16 бит, моно, пик −3 dBFS; исходник не меняется)
"""
import os
import wave

import numpy as np

SR = 48000
PEAK_DB = -3.0
ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
WORLD = os.path.join(ROOT, "Assets", "Game", "Sounds", "P0", "World")

IMPACT = 2.352      # с: начало удара в bridge_lower.wav (слабая атака 2.33, основной удар 2.36 — с него и режем)
FALL_LEN = 1.45     # с: длина скрипа до удара ≈ время от разрыва цепей до касания


def read(path):
    with wave.open(path) as w:
        assert w.getsampwidth() == 2
        x = np.frombuffer(w.readframes(w.getnframes()), dtype=np.int16).reshape(-1, w.getnchannels()).mean(1)
        assert w.getframerate() == SR
    return x / 32768.0


def write(x, name, fade_in=0.004, fade_out=0.04):
    t = np.arange(len(x)) / SR
    x = x - x.mean()
    x = x * np.clip(t / fade_in, 0, 1) * np.clip((t[-1] - t) / fade_out, 0, 1)
    x *= 10 ** (PEAK_DB / 20) / np.abs(x).max()
    path = os.path.join(WORLD, name + ".wav")
    with wave.open(path, "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes(np.round(x * 32767).astype(np.int16).tobytes())
    print(f"{os.path.relpath(path, ROOT)}  {len(x) / SR:.3f} s")


def spectral(x, gain_of_f):
    spec = np.fft.rfft(x)
    f = np.fft.rfftfreq(len(x), 1 / SR)
    return np.fft.irfft(spec * gain_of_f(f), len(x))


def bandpass(x, lo, hi):
    return spectral(x, lambda f: 1 / np.sqrt(1 + (f / hi) ** 4) / np.sqrt(1 + (lo / np.maximum(f, 1e-3)) ** 4))


def ring(rng, n, base, decay, ratios=(1.0, 2.76, 5.40, 8.93), spread=0.01):
    """Звон стального звена: негармоничные частичные, верхние гаснут быстрее."""
    t = np.arange(n) / SR
    s = np.zeros(n)
    for k, r in enumerate(ratios):
        f = base * r * (1 + rng.uniform(-spread, spread))
        s += np.sin(2 * np.pi * f * t + rng.uniform(0, 6)) * np.exp(-t / (decay / (1 + 0.9 * k))) / (1 + 0.5 * k)
    return s * np.clip(t / 0.0006, 0, 1)


def chain_snap():
    rng = np.random.default_rng(7)
    dur = 1.15
    n = int(dur * SR)
    t = np.arange(n) / SR
    out = np.zeros(n)
    # Разрыв: очень короткий яркий щелчок + удар металла о металл.
    out += 0.9 * bandpass(rng.standard_normal(n), 2500, 9000) * np.exp(-t / 0.004)
    out += 0.7 * bandpass(rng.standard_normal(n), 400, 2500) * np.exp(-t / 0.02)
    out += 0.8 * ring(rng, n, 1850, 0.35)
    out += 0.5 * ring(rng, n, 2630, 0.25)
    # Звенья: перебор сразу после разрыва (цепь хлещет), потом редкие звонкие падения звеньев на камень.
    hits = list(np.sort(rng.uniform(0.02, 0.22, 7))) + list(np.sort(rng.uniform(0.35, 0.95, 6)))
    for i, at in enumerate(hits):
        start = int(at * SR)
        m = n - start
        g = rng.uniform(0.25, 0.5) * (0.6 if i >= 7 else 1.0)
        seg = ring(rng, m, rng.uniform(2200, 4200), rng.uniform(0.06, 0.14))
        seg += 0.6 * bandpass(rng.standard_normal(m), 3000, 9000) * np.exp(-np.arange(m) / SR / 0.002)
        out[start:] += g * seg
    return out


def main():
    src = read(os.path.join(WORLD, "bridge_lower.wav"))
    cut = int(IMPACT * SR)
    write(src[cut - int(FALL_LEN * SR):cut], "bridge_fall", fade_in=0.08, fade_out=0.06)
    write(src[cut:], "bridge_land", fade_in=0.002, fade_out=0.08)
    write(chain_snap(), "bridge_chain_snap", fade_in=0.0005, fade_out=0.05)


if __name__ == "__main__":
    main()
