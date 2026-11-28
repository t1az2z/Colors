"""
Тема сцены подбора предмета — процедурный синтез (numpy), без сэмплов и чужих мелодий.

Настроение: мягко, «игрушечно», минимализм. Тембры: музыкальная шкатулка/челеста (FM-колокольчик),
мягкая маримба, тёплый пэд, тихий низкий пульс. До-мажор (параллельный мажор темы исследования, ля-минор).
Мотив (свой, 5 нот): соль – до – ре – соль – ми (V–I–II–V–III ступени), ответ: ре – ми – до (октавой выше).

Структура по таймлайну сцены (Configs/PickupSequence.json, секунды):
  FREEZE   0.00         мир застыл: высокий пэд нарастает, одна нота колокольчика — почти тишина;
  RISE     0.15–1.50    предмет поднимается: мотив арпеджио вверх, такт за тактом I – IV – V(sus4), каждый такт +1 голос;
  THROW    1.50–2.25    бросок и полёт: V, маримба учащается, разрешение задержания sus4 → 3 перед самым ударом;
  HIT      2.25         удар/надевание: стаккато полного аккорда I и мягкий низкий «тук» точно в кадр удара, короткий вдох тишины;
  JOY      2.40–4.20    крупный план и радость: мотив целиком и разрешённым, ярче, ответ приходит на тонику;
  RETURN   4.10–5.00    возврат камеры: долгий хвост колокольчика на тонике, после конца сцены — ещё ~1 с затухания.

Тайминги — параметры ниже: поменялись тайминги сцены — поправить и перегенерировать.
Запуск:  python Tools/Audio/make_pickup_theme.py  → Assets/Game/Sounds/P0/Music/pickup_theme.wav (48 кГц, 16 бит, стерео)
"""
import os
import wave

import numpy as np

# --- таймлайн сцены (PickupSequence.json) ----------------------------------------------------------
DURATION = 5.0       # длина сцены
TAIL = 1.0           # затухание после конца сцены
RISE_START = 0.15    # item.riseStart
RISE_END = 1.5       # item.riseEnd
THROW = 1.8          # item.throwStart
HIT = 2.25           # item.hitTime — кадр удара
CHEER = 2.4          # player.cheerStart
CHEER_END = 4.2      # player.cheerEnd
RETURN = 4.1         # camera.returnStart

SR = 48000
PEAK_DB = -1.0
SEED = 11

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
OUT = os.path.join(ROOT, "Assets", "Game", "Sounds", "P0", "Music", "pickup_theme.wav")

rng = np.random.default_rng(SEED)
LENGTH = DURATION + TAIL
N = int(SR * LENGTH)
L = np.zeros(N)
R = np.zeros(N)

SEMIS = {"C": 0, "D": 2, "E": 4, "F": 5, "G": 7, "A": 9, "B": 11}


def hz(name):
    """'C5' → Гц (A4 = 440)."""
    return 440.0 * 2 ** ((SEMIS[name[0]] - 9) / 12 + (int(name[1:]) - 4))


def put(sig, start, pan=0.0, gain=1.0):
    i = int(round(start * SR))
    if i >= N or len(sig) == 0:
        return
    sig = sig[: N - i] * gain
    L[i:i + len(sig)] += sig * np.cos((pan + 1) * np.pi / 4)
    R[i:i + len(sig)] += sig * np.sin((pan + 1) * np.pi / 4)


def times(dur):
    return np.arange(int(dur * SR)) / SR


def lowpass(x, cutoff):
    """Фильтр низких частот через БПФ с мягким краем."""
    spec = np.fft.rfft(x)
    f = np.fft.rfftfreq(len(x), 1 / SR)
    spec *= 1 / np.sqrt(1 + (f / cutoff) ** 4)
    return np.fft.irfft(spec, len(x))


def bell(f, dur=2.0, decay=0.9, bright=1.0):
    """Музыкальная шкатулка/челеста: FM 1:3.5 с быстро гаснущим индексом + чистый тон."""
    t = times(dur)
    index = 1.6 * bright * np.exp(-t / 0.12)
    s = np.sin(2 * np.pi * f * t + index * np.sin(2 * np.pi * f * 3.5 * t))
    s += 0.18 * np.sin(2 * np.pi * f * 4.0 * t) * np.exp(-t / 0.08)
    return s * np.clip(t / 0.002, 0, 1) * np.exp(-t / decay)


def marimba(f, dur=0.6):
    """Мягкая маримба: основной тон + 4-я гармоника, короткое затухание."""
    t = times(dur)
    s = np.sin(2 * np.pi * f * t) * np.exp(-t / 0.22) + 0.3 * np.sin(2 * np.pi * f * 4 * t) * np.exp(-t / 0.03)
    return s * np.clip(t / 0.003, 0, 1)


def pad(notes, dur, attack, release, cutoff=1400):
    """Тёплый пэд: расстроенные пилы через НЧ-фильтр, плавные края."""
    t = times(dur)
    s = np.zeros(len(t))
    for name in notes:
        for det in (-0.08, 0.0, 0.09):
            ph = (hz(name) * 2 ** (det / 12) * t + rng.uniform()) % 1.0
            s += 2 * ph - 1
    s = lowpass(s, cutoff) / (3 * len(notes))
    edge = np.clip(t / attack, 0, 1) * np.clip((dur - t) / release, 0, 1)
    return s * edge ** 1.5


def thump(dur=0.5):
    """Мягкий низкий удар: синус с падающей высотой."""
    t = times(dur)
    f = 58 * (1 + 1.2 * np.exp(-t / 0.035))
    return np.sin(2 * np.pi * np.cumsum(f) / SR) * np.exp(-t / 0.16) * np.clip(t / 0.002, 0, 1)


def pulse(start, end, step, gain):
    """Тихий низкий пульс на долях."""
    for at in np.arange(start, end, step):
        put(thump(0.35), at, 0.0, gain)


# --- FREEZE: высокий пэд и одна нота ---------------------------------------------------------------
put(pad(["G5", "C6"], RISE_START + 0.9, 0.6, 0.5, 2400), 0.0, 0.0, 0.10)
put(bell(hz("G6"), 2.0, 1.1), 0.02, 0.25, 0.20)

# --- RISE: мотив арпеджио вверх, I – IV – V(sus4), каждый такт +1 голос -------------------------------
BAR = (RISE_END - RISE_START) / 3
MOTIF = ["G4", "C5", "D5", "G5", "E5"]
bars = [
    (["C3", "G3", "E4"], [0], "I"),                                    # один голос — колокольчик
    (["F3", "C4", "A4"], [0, 12], "IV"),                               # + октава выше
    (["G3", "D4", "C5"], [0, 12, 7], "Vsus4"),                         # + квинта, задержание (до вместо си)
]
for b, (chord, voices, _) in enumerate(bars):
    start = RISE_START + b * BAR
    put(pad(chord, BAR + 0.25, 0.12, 0.2), start, 0.0, 0.13 + 0.03 * b)
    step = BAR / len(MOTIF)
    shift = [0, 5, 7][b]  # мотив по ступеням аккорда: I, IV, V
    for k, name in enumerate(MOTIF):
        f = hz(name) * 2 ** (shift / 12)
        for v, interval in enumerate(voices):
            put(bell(f * 2 ** (interval / 12), 1.4, 0.7, 0.8 + 0.1 * b), start + k * step + v * 0.012,
                pan=-0.4 + 0.2 * k, gain=0.13 / (1 + 0.4 * v))
pulse(RISE_START, RISE_END, BAR / 2, 0.12)

# --- THROW: V, маримба учащается, sus4 → 3 перед ударом ---------------------------------------------
put(pad(["G3", "D4", "C5"], (HIT - 0.25) - RISE_END, 0.05, 0.1), RISE_END, 0.0, 0.2)
put(pad(["G3", "D4", "B4", "F5"], 0.27, 0.03, 0.02), HIT - 0.25, 0.0, 0.22)   # задержание разрешилось
beats = RISE_END + np.cumsum(np.geomspace(0.16, 0.05, 12))
beats = beats[beats < HIT - 0.03]
for k, at in enumerate(beats):
    put(marimba(hz(["G4", "B4", "D5", "F5"][k % 4]) * (2 if k > 6 else 1)), at, pan=(k % 2 * 2 - 1) * 0.35, gain=0.14)
pulse(RISE_END, HIT - 0.05, 0.15, 0.10)

# --- HIT: стаккато полного аккорда I + низкий «тук» точно в кадр удара, затем вдох --------------------
put(thump(0.7), HIT, 0.0, 0.62)
for name, pan in [("C4", -0.3), ("E4", 0.3), ("G4", -0.15), ("C5", 0.15), ("E5", -0.25), ("G5", 0.3), ("C6", 0.0)]:
    stab = bell(hz(name), 0.18, 0.08, 1.2) + 0.6 * marimba(hz(name), 0.18)
    stab *= np.clip((0.18 - times(0.18)) / 0.04, 0, 1)  # стаккато
    put(stab, HIT, pan, 0.11)
# вдох тишины HIT+0.18 … CHEER — ничего не начинается

# --- JOY: мотив целиком, ярче, ответ на тонику ---------------------------------------------------------
phrase = [("G5", 0.00, 0.20), ("C6", 0.20, 0.20), ("D6", 0.40, 0.20), ("G6", 0.60, 0.30), ("E6", 0.90, 0.40),
          ("D6", 1.30, 0.20), ("E6", 1.50, 0.20), ("C6", 1.70, 0.0)]
chords = [(0.00, ["C3", "G3", "E4", "C5"]), (0.60, ["F3", "C4", "A4"]), (1.30, ["G3", "D4", "B4"]),
          (1.70, ["C3", "G3", "E4", "G4", "C5"])]
for k, (at, notes) in enumerate(chords):
    end = chords[k + 1][0] if k + 1 < len(chords) else LENGTH - CHEER
    put(pad(notes, end - at + 0.2, 0.06, 0.3 if k + 1 < len(chords) else 1.2, 1700), CHEER + at, 0.0, 0.21)
for name, at, _ in phrase:
    last = name == "C6" and at > 1.6
    put(bell(hz(name), 3.2 if last else 1.6, 1.6 if last else 0.75, 1.1), CHEER + at, 0.1, 0.3 if last else 0.25)
    put(marimba(hz(name) / 2, 0.5), CHEER + at, -0.2, 0.11)
for k, at in enumerate(np.arange(CHEER + 0.1, CHEER + 1.7, 0.2)):   # искры сверху
    put(bell(hz(["E7", "G6", "C7", "G6"][k % 4]), 0.4, 0.15, 0.6), at, (k % 2 * 2 - 1) * 0.7, 0.04)
pulse(CHEER, CHEER + 1.7, 0.4, 0.09)

# --- RETURN: долгий хвост тоники -----------------------------------------------------------------------
put(bell(hz("C7"), LENGTH - RETURN, 1.4, 0.5), RETURN, -0.2, 0.06)
put(bell(hz("G6"), LENGTH - RETURN - 0.1, 1.3, 0.5), RETURN + 0.1, 0.25, 0.05)


# --- реверб: свёртка с синтетическим хвостом (экспоненциально гаснущий шум) ----------------------------
def reverb(x, seconds=1.6, mix=0.25, seed=0):
    ir_t = times(seconds)
    ir = np.random.default_rng(seed).standard_normal(len(ir_t)) * np.exp(-ir_t / (seconds / 6.9))
    ir = lowpass(ir, 6000)
    ir /= np.sqrt((ir ** 2).sum())
    n = len(x) + len(ir)
    wet = np.fft.irfft(np.fft.rfft(x, n) * np.fft.rfft(ir, n), n)[: len(x)]
    return x * (1 - mix) + wet * mix * 3.0


L = reverb(L, seed=1)
R = reverb(R, seed=2)

# --- без постоянной составляющей, короткие края, пик -1 dBFS ---------------------------------------------
def highpass(x, cutoff=25):
    spec = np.fft.rfft(x - x.mean())
    f = np.fft.rfftfreq(len(x), 1 / SR)
    spec *= 1 / np.sqrt(1 + (cutoff / np.maximum(f, 1e-3)) ** 4)
    return np.fft.irfft(spec, len(x))


t = times(LENGTH)
edges = np.clip(t / 0.005, 0, 1) * np.clip((LENGTH - t) / 0.05, 0, 1)
stereo = np.stack([highpass(L) * edges, highpass(R) * edges], axis=1)
stereo *= 10 ** (PEAK_DB / 20) / np.abs(stereo).max()
pcm = np.round(stereo * 32767).astype(np.int16)
os.makedirs(os.path.dirname(OUT), exist_ok=True)
with wave.open(OUT, "wb") as w:
    w.setnchannels(2)
    w.setsampwidth(2)
    w.setframerate(SR)
    w.writeframes(pcm.tobytes())
peak = 20 * np.log10(np.abs(pcm).max() / 32767)
print(f"written {OUT}: {LENGTH:.2f} s, peak {peak:.2f} dBFS, DC {pcm.mean(axis=0) / 32767}")
