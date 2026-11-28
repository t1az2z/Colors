"""
Боевые звуки v2 — процедурный синтез (numpy), без сэмплов. Направление: вес и тактильность, без «мультяшности»
(без пружинок, свипов высоты и тональных пиков).

Попадания = три слоя:
  щелчок      — острый транзиент 1–3 мс (шум через ВЧ-фильтр);
  тело        — плотный шум средних частот с быстрым экспоненциальным спадом + немного резонанса твёрдого пластика/керамики
                (пара узких резонансов);
  удар        — короткий низкий «тук» (синус ~60–75 Гц, почти без смены высоты).
  Сильный — больше низа, сверху короткий яркий металлический звон (негармоничные частичные), чуть длиннее.
  Слабый  — глухой (НЧ-фильтр), тише, без звона.
  Дробовик — тело плотнее и «зернистее» (короткие всплески дроби).
  Варианты отличаются зерном шума и резонансами, не высотой.
Агро — низкий нарастающий «вдох» фильтрованного шума + приглушённый диссонанс (тритон), тёмный, ~0.5 с.
Парирование (parry_v3, v2 оставлен для сравнения) — сухой лязг стали о сталь в духе Sekiro: транзиент, плотная группа
  частичных 1.5–4 кГц с быстрым спадом, «искра» 20–40 мс, удар 150–300 Гц; без колокола и мерцания, выше 7 кГц почти пусто, 0.38 с.
Бэкстаб (riposte_stab / riposte_shove, без суффикса) — клинок проваливается во врага: скрежет стали по входу, хруст
  керамики (куб трескается) мелкими щелчками, тяжёлый мясистый удар 55–60 Гц с долгим низким хвостом, 0.7 с; толчок щитом —
  глухой плотный удар доски/металла 80–90 Гц и короткий выход клинка (шорох стали), 0.4 с.
Опыт 01–06 — мягкие стеклянные «тики» 60–120 мс, тихо, пентатоника вверх маленькими шагами.

Файлы пишутся рядом со старыми с суффиксом _v2 (старые остаются для сравнения): 48 кГц, 16 бит, моно, пик −3 dBFS.
Запуск:  python Tools/Audio/make_combat_sfx.py [часть имени ...]
  без аргументов — все звуки; с аргументами — пишутся только файлы, в имени которых есть одна из частей
  (например `python Tools/Audio/make_combat_sfx.py riposte` — только бэкстаб, остальные файлы не трогаются).
"""
import os
import sys
import wave

import numpy as np

SR = 48000
PEAK_DB = -3.0
ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
# Куда писать: по умолчанию прямо в пак; COMBAT_SFX_OUT=<папка> — в другую (например Temp/AudioGen, пока редактор занят).
SOUNDS = os.environ.get("COMBAT_SFX_OUT") or os.path.join(ROOT, "Assets", "Game", "Sounds", "P0")


def t_of(dur):
    return np.arange(int(dur * SR)) / SR


def spectral(x, gain_of_f):
    """Фильтр в частотной области: gain_of_f(f) → множитель."""
    spec = np.fft.rfft(x)
    f = np.fft.rfftfreq(len(x), 1 / SR)
    return np.fft.irfft(spec * gain_of_f(f), len(x))


def lowpass(x, fc, order=2):
    return spectral(x, lambda f: 1 / np.sqrt(1 + (f / fc) ** (2 * order)))


def highpass(x, fc, order=2):
    return spectral(x, lambda f: 1 / np.sqrt(1 + (fc / np.maximum(f, 1e-3)) ** (2 * order)))


def bandpass(x, lo, hi):
    return highpass(lowpass(x, hi), lo)


def resonator(x, freq, q):
    """Узкий резонанс (гауссов пик в спектре) — «звон» материала."""
    bw = freq / q
    return spectral(x, lambda f: np.exp(-0.5 * ((f - freq) / bw) ** 2))


ONLY = sys.argv[1:]


def finish(x, name, fade_in=0.0005, fade_out=0.01, suffix="_v2"):
    if ONLY and not any(part in name for part in ONLY):
        return
    x = highpass(x - x.mean(), 30, 2)
    t = t_of(len(x) / SR)
    x = x * np.clip(t / fade_in, 0, 1) * np.clip((t[-1] - t) / fade_out, 0, 1)
    x *= 10 ** (PEAK_DB / 20) / np.abs(x).max()
    pcm = np.round(x * 32767).astype(np.int16)
    path = os.path.join(SOUNDS, name + suffix + ".wav")
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with wave.open(path, "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes(pcm.tobytes())
    print(f"{os.path.relpath(path, ROOT)}  {len(x) / SR:.3f} s")


# ------------------------------------------------------------------ слои

def click(rng, dur, ms=2.0, bright=6000):
    t = t_of(dur)
    n = highpass(rng.standard_normal(len(t)), bright)
    return n * np.exp(-t / (ms / 1000))


def body(rng, dur, decay, lo=500, hi=3500, res=(), grit=0.0):
    """Плотное тело: полосовой шум с быстрым спадом + резонансы материала; grit — зерно дроби."""
    t = t_of(dur)
    n = rng.standard_normal(len(t))
    if grit > 0:
        bursts = np.zeros(len(t))
        for at in rng.uniform(0, 0.03, 9):
            i = int(at * SR)
            bursts[i:i + 90] += rng.uniform(0.6, 1.4)
        n *= 1 + grit * lowpass(bursts, 3000)
    b = bandpass(n, lo, hi)
    for freq, q, g in res:
        b += g * resonator(n, freq, q) * 4
    return b * np.exp(-t / decay)


def thump(dur, freq, decay, drop=0.15):
    """Низкий удар: синус, высота почти постоянна (drop — лёгкий сход в начале, без «пружинки»)."""
    t = t_of(dur)
    f = freq * (1 + drop * np.exp(-t / 0.008))
    return np.sin(2 * np.pi * np.cumsum(f) / SR) * np.exp(-t / decay) * np.clip(t / 0.0015, 0, 1)


def metal_ring(rng, dur, base, decay, ratios=(1.0, 2.76, 5.40, 8.93, 13.34), spread=0.004):
    """Звон металла: негармоничные частичные (свободная пластина/брусок), верхние гаснут быстрее."""
    t = t_of(dur)
    s = np.zeros(len(t))
    for k, r in enumerate(ratios):
        f = base * r * (1 + rng.uniform(-spread, spread))
        s += np.sin(2 * np.pi * f * t + rng.uniform(0, 6)) * np.exp(-t / (decay / (1 + 0.8 * k))) / (1 + 0.6 * k)
    return s


# ------------------------------------------------------------------ попадания

def crack(rng, dur, ms=7.0, lo=2000, hi=6000):
    """«Хлёст»: очень короткий яркий всплеск шума с резкой атакой (щелчок кнута/рассечённого воздуха)."""
    t = t_of(dur)
    n = bandpass(rng.standard_normal(len(t)), lo, hi)
    return n * np.exp(-t / (ms / 1000)) * np.clip(t / 0.0004, 0, 1)


def hit(seed, kind="normal", weapon="sword"):
    rng = np.random.default_rng(seed)
    dur = {"weak": 0.16, "normal": 0.14, "strong": 0.22}[kind]
    # резонанс твёрдого материала — свой у каждого зерна (варианты различаются тембром, не высотой)
    res = [(rng.uniform(900, 1400), 9, 0.35), (rng.uniform(2100, 2900), 12, 0.25)]
    grit = 1.2 if weapon == "shotgun" else 0.0
    lo, hi = (350, 2600) if weapon == "shotgun" else (450, 3400)
    s = 0.9 * click(rng, dur, 1.5 if weapon == "sword" else 2.5)
    # Хлёсткость обычного и сильного удара: короткий яркий всплеск сверху, тело короче и плотнее, низ суше.
    snappy = kind != "weak"
    if snappy:
        s += (1.1 if weapon == "sword" else 0.8) * crack(rng, dur)
    body_decay = (0.022 if snappy else 0.035) if weapon == "sword" else (0.03 if snappy else 0.045)
    s += body(rng, dur, body_decay, lo, hi, res, grit)
    s += {"weak": 0.5, "normal": 0.6, "strong": 1.1}[kind] * thump(dur, 72 if weapon == "sword" else 62, 0.04 if kind != "strong" else 0.06)
    if kind == "strong":
        # приглушённый короткий звон: ниже по частоте, тише, быстро гаснет и срезан сверху
        # звон на ~9 дБ тише прежнего (0.22 → 0.08), спад ~0.12 с, срезан сверху; лишний низ остаётся — сильный тяжелее
        s += 0.08 * lowpass(metal_ring(rng, dur, rng.uniform(1300, 1500), 0.12), 3500)
    if kind == "weak":
        s = lowpass(s, 1400) * 0.7
    return s


for i in range(3):
    finish(hit(100 + i, "normal"), f"SwordShield/sword_hit_{i + 1:02d}")
finish(hit(200, "normal"), "ColorHits/sword_normal")
finish(hit(201, "strong"), "ColorHits/sword_strong")
finish(hit(202, "weak"), "ColorHits/sword_weak")
finish(hit(300, "normal", "shotgun"), "ColorHits/shotgun_normal")
finish(hit(301, "strong", "shotgun"), "ColorHits/shotgun_strong")
finish(hit(302, "weak", "shotgun"), "ColorHits/shotgun_weak")


def strong_layer():
    """Слой поверх сильного попадания (антипод): низ, плотный короткий шум и едва заметный приглушённый звон."""
    rng = np.random.default_rng(400)
    dur = 0.3
    # меньше звона: металл тихий, короткий, срезан сверху; основу даёт низ и плотный короткий шум
    ring = 0.18 * lowpass(metal_ring(rng, dur, 1150, 0.12), 3000)  # было 0.5 и спад 0.14 — на ~9 дБ тише
    return 1.2 * thump(dur, 55, 0.09, 0.1) + ring + 0.35 * body(rng, dur, 0.03, 300, 2000) + 0.25 * click(rng, dur, 2.0)


finish(strong_layer(), "ColorHits/strong_layer")


# ------------------------------------------------------------------ агро

def aggro():
    rng = np.random.default_rng(500)
    dur = 0.55
    t = t_of(dur)
    swell = np.sin(np.pi * np.clip(t / dur, 0, 1)) ** 1.5           # вдох: нарастает и уходит
    breath = lowpass(rng.standard_normal(len(t)), 700) * swell
    tone = np.zeros(len(t))
    for f in (98.0, 138.6):                                         # соль2 и до#3 — тритон
        tone += np.sin(2 * np.pi * f * t) + 0.35 * np.sin(2 * np.pi * 2 * f * t + 1.0)
    tone = lowpass(tone, 600) * np.clip(t / 0.06, 0, 1) * np.exp(-np.maximum(0, t - 0.15) / 0.18)
    return 0.8 * breath + 0.6 * tone + 0.25 * thump(dur, 50, 0.08, 0.05)


finish(aggro(), "Enemies/aggro", fade_out=0.05)


# ------------------------------------------------------------------ парирование

def parry():
    """
    v3 — отражение клинком (в духе Sekiro, своё): сухой лязг стали о сталь, не колокол. Жёсткий транзиент 1–2 мс,
    плотный короткий всплеск негармоничных частичных 1.5–4 кГц (большая часть энергии уходит к 0.15 с, слабый хвост
    до ~0.38 с), короткий скрежет-«искра» 20–40 мс, плотный низко-средний удар 150–300 Гц; выше 7 кГц почти ничего.
    """
    rng = np.random.default_rng(601)
    dur = 0.38
    t = t_of(dur)
    strike = click(rng, dur, 1.5, 2500)
    clang = metal_ring(rng, dur, 1550, 0.075, (1.0, 1.34, 1.71, 2.08, 2.47), 0.004)   # тесная группа — «лязг»
    clang += 0.3 * metal_ring(rng, dur, 1550, 0.16, (1.0, 1.19), 0.002)                 # еле слышный хвост
    sizzle = bandpass(rng.standard_normal(len(t)), 2000, 6000) * np.exp(-t / 0.012) * np.clip(t / 0.002, 0, 1)
    knock = bandpass(rng.standard_normal(len(t)), 150, 320) * np.exp(-t / 0.03) + 0.6 * thump(dur, 190, 0.035, 0.05)
    s = 0.8 * strike + 0.8 * clang + 0.45 * sizzle + 0.9 * knock
    return lowpass(s, 6500)


finish(parry(), "SwordShield/parry", fade_out=0.05, suffix="_v3")


# ------------------------------------------------------------------ бэкстаб

def scrape(rng, dur, start, length, lo=1800, hi=5200):
    """Скрежет стали: полосовой шум с мелкой зернистой модуляцией, нарастает и гаснет за length секунд от start."""
    t = t_of(dur)
    n = bandpass(rng.standard_normal(len(t)), lo, hi)
    grain = 1 + 0.6 * lowpass(rng.standard_normal(len(t)), 90)
    u = np.clip((t - start) / length, 0, 1)
    env = np.where((t >= start) & (t <= start + length), np.sin(np.pi * u) ** 0.7, 0.0)
    return n * grain * env


def crunch(rng, dur, count=9, spread=0.12, lo=700, hi=4200):
    """Хруст керамики: серия коротких щелчков разной силы с плотным началом — куб трескается вокруг клинка."""
    t = t_of(dur)
    s = np.zeros(len(t))
    for k in range(count):
        at = spread * (k / count) ** 1.6 + rng.uniform(0, 0.006)
        i = int(at * SR)
        n = min(len(t) - i, int(0.012 * SR))
        burst = bandpass(rng.standard_normal(len(t)), lo, hi)[:n] * np.exp(-np.arange(n) / SR / 0.0025)
        s[i:i + n] += burst * rng.uniform(0.4, 1.0) * (1 - 0.6 * k / count)
    return s


def riposte_stab():
    """Клинок входит во врага: короткий скрежет по входу, хруст, тяжёлый удар и низкий хвост."""
    rng = np.random.default_rng(801)
    dur = 0.7
    t = t_of(dur)
    entry = 0.55 * scrape(rng, dur, 0.0, 0.06) + 0.12 * lowpass(metal_ring(rng, dur, 980, 0.09), 3200)
    meat = body(rng, dur, 0.07, 180, 1300, [(rng.uniform(420, 520), 6, 0.4)])
    impact = 1.3 * thump(dur, 57, 0.16, 0.12) + 0.5 * thump(dur, 114, 0.05, 0.05)
    tail = lowpass(rng.standard_normal(len(t)), 160) * np.exp(-t / 0.22) * np.clip(t / 0.02, 0, 1)
    s = 0.7 * click(rng, dur, 2.5, 3000) + entry + 0.9 * crunch(rng, dur) + 0.9 * meat + impact + 0.5 * tail
    return lowpass(s, 7000)


def riposte_shove():
    """Щит сталкивает врага: глухой плотный удар и шорох выходящего клинка."""
    rng = np.random.default_rng(802)
    dur = 0.4
    t = t_of(dur)
    board = body(rng, dur, 0.045, 220, 1900, [(rng.uniform(600, 700), 7, 0.45), (rng.uniform(1250, 1400), 10, 0.2)])
    impact = 1.1 * thump(dur, 86, 0.075, 0.1)
    out = 0.3 * scrape(rng, dur, 0.0, 0.09, 2400, 6000)
    s = 0.8 * click(rng, dur, 2.0, 2500) + board + impact + out
    return lowpass(s, 6500)


finish(riposte_stab(), "SwordShield/riposte_stab", fade_out=0.08, suffix="")
finish(riposte_shove(), "SwordShield/riposte_shove", fade_out=0.05, suffix="")


# ------------------------------------------------------------------ опыт 01–06

def xp_tick(f, seed):
    rng = np.random.default_rng(seed)
    dur = 0.11
    t = t_of(dur)
    # стекло: чистый тон + негармоничный обертон, мягкая атака (без квадратных волн)
    s = np.sin(2 * np.pi * f * t) + 0.3 * np.sin(2 * np.pi * f * 2.91 * t) * np.exp(-t / 0.02)
    s *= np.clip(t / 0.004, 0, 1) * np.exp(-t / 0.035)
    s += 0.15 * highpass(rng.standard_normal(len(t)), 6000) * np.exp(-t / 0.004)
    return s


PENTATONIC = [1046.5, 1174.7, 1318.5, 1568.0, 1760.0, 2093.0]   # до6 ре6 ми6 соль6 ля6 до7
for i, f in enumerate(PENTATONIC):
    x = xp_tick(f, 700 + i)
    finish(x, f"Items/coin_pickup_{i + 1:02d}", fade_in=0.002, fade_out=0.01)
