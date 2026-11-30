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
    # NaN (деление на ноль в огибающей) превращается в int16-нули — файл тишины без ошибки; ловим сразу.
    if not np.isfinite(x).all() or np.abs(x).max() == 0:
        raise ValueError(f"{name}: сигнал пустой или содержит NaN")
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


def heavy(x, drive=2.2):
    """Плотность и вес: мягкое насыщение (tanh) — громче середина и низ, транзиент не размывается."""
    return np.tanh(drive * x / (np.abs(x).max() + 1e-9))


def sub_drop(dur, f0, f1, decay, at=0.0):
    """Тяжёлый саб-удар: синус, высота сходит с f0 к f1 — «вес» удара (кино-«бум»), начинается в момент at."""
    t = t_of(dur)
    tv = np.clip(t - at, 0, None)
    f = f1 + (f0 - f1) * np.exp(-tv / 0.03)
    ph = 2 * np.pi * np.cumsum(f * (t >= at)) / SR
    return np.sin(ph) * np.exp(-tv / decay) * np.clip(tv / 0.002, 0, 1) * (t >= at)


def riposte_stab():
    """
    Клинок входит во врага (v2, тяжелее): резкий щелчок-транзиент, короткий яркий скрежет по входу,
    хруст керамики, двойной тяжёлый удар (корпус + саб с падающей высотой) и длинный низкий хвост.
    """
    rng = np.random.default_rng(811)
    dur = 0.9
    t = t_of(dur)
    entry = 0.7 * scrape(rng, dur, 0.0, 0.05, 2200, 6500) + 0.2 * lowpass(metal_ring(rng, dur, 900, 0.12), 4000)
    meat = body(rng, dur, 0.06, 150, 1200, [(rng.uniform(380, 460), 6, 0.5)])
    # саб даёт вес на наушниках; 150–400 Гц (thump 190 и корпус) — на динамиках планшета/телефона
    impact = 1.0 * sub_drop(dur, 110, 42, 0.32) + 0.8 * thump(dur, 96, 0.06, 0.1) + 0.7 * thump(dur, 190, 0.05, 0.08)
    second = 0.6 * body(rng, dur, 0.04, 120, 700) * (t > 0.045) + 0.7 * sub_drop(dur, 80, 45, 0.18, at=0.05)
    tail = lowpass(rng.standard_normal(len(t)), 130) * np.exp(-t / 0.3) * np.clip(t / 0.02, 0, 1)
    s = (1.6 * click(rng, dur, 1.5, 2500) + 0.9 * crack(rng, dur, 5, 1800, 5000) + 1.3 * entry
         + 1.5 * crunch(rng, dur, 11, 0.1) + 1.6 * meat + impact + second + 0.6 * tail)
    return heavy(lowpass(s, 7500), 2.4)


def riposte_shove():
    """
    Щит сталкивает врага с меча (v2, резче и тяжелее): хлёсткий щелчок точно в момент контакта,
    гулкий деревянно-металлический удар щита, тяжёлый саб «бум» и шорох выходящего клинка.
    """
    rng = np.random.default_rng(812)
    dur = 0.7
    t = t_of(dur)
    # удар точно в момент контакта щита (замах щитом теперь видно в анимации — свой воздух перед ударом не нужен)
    hit_at = 0.0
    n_at = int(hit_at * SR)
    pre = (bandpass(rng.standard_normal(len(t)), 400, 2500) * np.clip(t / hit_at, 0, 1) ** 2 * (t < hit_at) * 0.4
           if hit_at > 0 else np.zeros(len(t)))  # hit_at = 0 давал 0/0 → NaN → файл из тишины
    board = body(rng, dur, 0.05, 200, 2000, [(rng.uniform(560, 640), 7, 0.6), (rng.uniform(1150, 1300), 10, 0.3)])
    bonk = 0.25 * lowpass(metal_ring(rng, dur, 420, 0.07), 2500)
    smack = 1.6 * click(rng, dur, 1.2, 2200) + 1.0 * crack(rng, dur, 4, 1500, 4500)
    boom = 1.0 * sub_drop(dur, 120, 48, 0.24) + 0.7 * thump(dur, 82, 0.07, 0.1) + 0.7 * thump(dur, 210, 0.045, 0.08)
    out = 0.35 * scrape(rng, dur, 0.03, 0.12, 2400, 6000)
    main = smack + 1.6 * board + 1.5 * bonk + boom + out
    s = pre + np.concatenate([np.zeros(n_at), main[:len(main) - n_at]])
    return heavy(lowpass(s, 7000), 2.3)


def formant(x, freqs):
    """Гласная: сумма резонансов (частота, ширина, усиление) поверх источника."""
    return spectral(x, lambda f: sum(g * np.exp(-0.5 * ((f - fc) / bw) ** 2) for fc, bw, g in freqs))


def stagger():
    """
    Оглушение врага: глухой тычок «под дых» и короткий выдох «уф» без голоса-слов. Тычок — низкий мягкий удар
    в плотное тело (без звона); выдох — гудящий источник с падающей высотой через форманты «у», под ним дыхание,
    в конце мягкий «ф» (верхний шум), всё приглушено.
    """
    rng = np.random.default_rng(903)
    dur = 0.55
    t = t_of(dur)
    punch = 1.2 * thump(dur, 68, 0.07, 0.25) + 0.7 * body(rng, dur, 0.03, 120, 900, [(rng.uniform(260, 320), 5, 0.4)])
    start = 0.03
    tv = np.clip(t - start, 0, None)
    pitch = 150 - 45 * (1 - np.exp(-tv / 0.12))
    phase = 2 * np.pi * np.cumsum(pitch) / SR
    buzz = sum(np.sin(k * phase) / k ** 1.2 for k in range(1, 18))
    breath = rng.standard_normal(len(t))
    src = 0.55 * buzz + 0.6 * lowpass(breath, 2500)
    vowel = formant(src, [(320, 70, 1.0), (760, 110, 0.55), (2400, 300, 0.08)])
    env = np.clip(tv / 0.018, 0, 1) * np.exp(-tv / 0.11) * (t >= start)
    f_tail = highpass(rng.standard_normal(len(t)), 1800) * np.exp(-np.clip(t - 0.14, 0, None) / 0.07) * np.clip((t - 0.1) / 0.06, 0, 1)
    s = punch + 0.9 * vowel * env / (np.abs(vowel).max() + 1e-9) + 0.12 * lowpass(f_tail, 5000)
    return lowpass(s, 3800)


def riposte_start():
    """
    Начало бэкстаба (v2, чётче и тяжелее), по мотивам захвата в спину из «душевных» игр: резкий глухой захват
    (щелчок + корпус + саб «вумп»), ясный «шинг» клинка (скрежет и звон металла), затем нарастающий низкий гул
    и воздух замаха; гул обрывается к уколу (~0,45 с), чтобы укол прозвучал на тишине.
    """
    rng = np.random.default_rng(914)
    dur = 0.62
    t = t_of(dur)
    grab = (1.2 * sub_drop(dur, 130, 55, 0.12) + 0.7 * thump(dur, 200, 0.045, 0.1)
            + 1.4 * body(rng, dur, 0.03, 150, 1500, [(rng.uniform(520, 600), 6, 0.5)]))
    shing = np.zeros(len(t))
    i = int(0.06 * SR)
    shing[i:] = (0.8 * scrape(rng, dur, 0.0, 0.09, 3000, 8000)
                 + 0.55 * lowpass(metal_ring(rng, dur, 1320, 0.2), 6500))[:len(t) - i]
    swell = np.clip((t - 0.1) / 0.32, 0, 1) ** 2 * np.clip((0.46 - t) / 0.02, 0, 1)
    air = bandpass(rng.standard_normal(len(t)), 250, 2000) * swell * 0.45
    drone = (np.sin(2 * np.pi * 44 * t) + 0.6 * np.sin(2 * np.pi * 88 * t) + 0.25 * np.sin(2 * np.pi * 132 * t)
             + 0.3 * np.sin(2 * np.pi * 176 * t) + 0.15 * np.sin(2 * np.pi * 264 * t)) * swell * 0.8
    s = click(rng, dur, 1.5, 2500) + grab + shing + air + drone
    return heavy(lowpass(s, 8000), 2.0)


def riposte_shove_v3():
    """
    Толчок щитом v3 — акцент именно в момент удара: громкий хлёсткий «шлёп» в середине (300–2500 Гц, его слышно
    на любом динамике), щелчок кромки щита, плотный удар корпуса 140 Гц и саб «бум» под ним. Насыщение слабое,
    чтобы пик удара оставался острым (у v2 он размывался).
    """
    rng = np.random.default_rng(822)
    dur = 0.6
    t = t_of(dur)
    thwack = 2.2 * body(rng, dur, 0.022, 300, 2500, [(rng.uniform(620, 700), 6, 0.8), (rng.uniform(1300, 1450), 9, 0.4)])
    rim = 0.35 * lowpass(metal_ring(rng, dur, 520, 0.05), 3500)
    snap = 2.0 * click(rng, dur, 1.0, 2000) + 1.4 * crack(rng, dur, 3.5, 1500, 5000)
    punch = 1.2 * thump(dur, 140, 0.05, 0.25) + 1.0 * sub_drop(dur, 110, 46, 0.22)
    out = 0.3 * scrape(rng, dur, 0.02, 0.12, 2400, 6000)
    s = snap + thwack + rim + punch + out
    return heavy(lowpass(s, 8000), 1.3)


finish(riposte_shove_v3(), "SwordShield/riposte_shove", fade_out=0.08, suffix="_v3")
finish(riposte_start(), "SwordShield/riposte_start", fade_out=0.06)
finish(stagger(), "Enemies/stagger", fade_out=0.08)
finish(riposte_stab(), "SwordShield/riposte_stab", fade_out=0.1)
finish(riposte_shove(), "SwordShield/riposte_shove", fade_out=0.08)


# ------------------------------------------------------------------ реакции врага (v3): заметил игрока, получил урон

def voice(rng, dur, start, p0, p1, glide, vowel, decay, attack=0.012):
    """Короткий «голос» куба без слов: гудящий источник с плавной сменой высоты через форманты гласной + дыхание."""
    t = t_of(dur)
    tv = np.clip(t - start, 0, None)
    pitch = p0 + (p1 - p0) * (1 - np.exp(-tv / glide))
    phase = 2 * np.pi * np.cumsum(pitch) / SR
    buzz = sum(np.sin(k * phase) / k ** 1.15 for k in range(1, 22))
    src = 0.6 * buzz + 0.45 * lowpass(rng.standard_normal(len(t)), 3000)
    v = formant(src, vowel)
    env = np.clip(tv / attack, 0, 1) * np.exp(-tv / decay) * (t >= start)
    return v * env / (np.abs(v).max() + 1e-9)


def aggro_v3():
    """
    Заметил игрока: отчётливое короткое «Хм?!» — вдох-подхват, затем голос с подъёмом высоты (130 → 200 Гц) через
    форманты «э», под ним глухой притоп (куб подпрыгнул) и короткий хруст керамики. Ярче v2 (энергия 1–3 кГц), 0.42 с.
    """
    rng = np.random.default_rng(1201)
    dur = 0.42
    t = t_of(dur)
    inhale = bandpass(rng.standard_normal(len(t)), 900, 4500) * np.clip(t / 0.05, 0, 1) * np.exp(-np.clip(t - 0.05, 0, None) / 0.02)
    hm = voice(rng, dur, 0.05, 130, 205, 0.09, [(520, 90, 1.0), (1750, 220, 0.6), (2600, 320, 0.25)], 0.12)
    stomp = 0.9 * thump(dur, 72, 0.05, 0.2)
    tick = 0.35 * crunch(rng, dur, count=4, spread=0.03, lo=1500, hi=5000)
    s = 0.25 * inhale + 1.0 * hm + stomp + tick
    return lowpass(s, 6500)


def hurt(seed):
    """
    Получил урон: короткий сдавленный «кх» (голос падает 210 → 150 Гц, форманты «а» с прижатым верхом) и треск
    керамики — куб трескается. Варианты — разный треск и чуть разная высота, 0.26 с.
    """
    rng = np.random.default_rng(seed)
    dur = 0.26
    p = rng.uniform(0.93, 1.08)
    grunt = voice(rng, dur, 0.008, 215 * p, 150 * p, 0.05, [(700, 110, 1.0), (1200, 160, 0.7), (2500, 300, 0.2)], 0.06, 0.006)
    split = 0.6 * crack(rng, dur, 5.0, 2500, 7000) + 0.5 * crunch(rng, dur, count=6, spread=0.05, lo=1800, hi=6000)
    knock = 0.5 * thump(dur, 95 * p, 0.03, 0.2)
    return lowpass(1.0 * grunt + split + knock, 7000)


def aggro_v4():
    """
    Заметил игрока (v4, мультяшнее и выше v3, без паузы в начале): сразу щелчок-«поп», короткое «уп?!» — голос
    взлетает 330 → 760 Гц через форманты «у» → «и», сверху лёгкий стеклянный «динь» на вершине подъёма. 0.3 с.
    """
    rng = np.random.default_rng(1401)
    dur = 0.3
    t = t_of(dur)
    pitch = 330 + 430 * (1 - np.exp(-t / 0.055))
    phase = 2 * np.pi * np.cumsum(pitch) / SR
    buzz = sum(np.sin(k * phase) / k ** 1.6 for k in range(1, 12))
    mix = np.clip(t / 0.1, 0, 1)                                     # «у» → «и»
    u = formant(buzz, [(380, 90, 1.0), (900, 140, 0.45), (2300, 300, 0.1)])
    i = formant(buzz, [(420, 90, 0.9), (2200, 260, 0.75), (3000, 350, 0.3)])
    v = (1 - mix) * u / (np.abs(u).max() + 1e-9) + mix * i / (np.abs(i).max() + 1e-9)
    env = np.clip(t / 0.004, 0, 1) * np.exp(-np.clip(t - 0.09, 0, None) / 0.06)
    pop = click(rng, dur, 1.5, 2500) * 0.5 + 0.6 * thump(dur, 180, 0.018, 0.4)
    ding = 0.22 * np.sin(2 * np.pi * 1520 * t) * np.clip((t - 0.06) / 0.005, 0, 1) * np.exp(-np.clip(t - 0.06, 0, None) / 0.07)
    return lowpass(v * env + pop + ding, 8000)


finish(aggro_v3(), "Enemies/aggro", fade_out=0.05, suffix="_v3")
finish(aggro_v4(), "Enemies/aggro", fade_in=0.0002, fade_out=0.04, suffix="_v4")
for i in range(3):
    finish(hurt(1300 + i), f"Enemies/hurt_{i + 1:02d}", fade_out=0.04, suffix="")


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
