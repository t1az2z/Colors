"""Текстуры босса «Chroma A» (Docs/Boss/ref1..3): камень, трещины с зелёным светом по стадиям, глаза.

    python Tools/Art/make_boss_textures.py

Пишет в Assets/Game/Art/Boss/Textures:
  BossStone_0..2.png      — цвет камня (UV модели: каждая грань куба — вся картинка): мягкие плиты, светлые
                             кромки, пятна мха; 1 — трещины, 2 — трещин больше и они шире (стадии здоровья).
                             Трещины угловатые (прямые отрезки, резкие изломы, клин с рваным краем), не «жилки».
  BossStoneGlow_0..2.png  — карта свечения: зелёный свет в глубине трещин, узкий ореол (0 — чёрная, свечения нет).
  BossEyes.png            — глаз: тёплое свечение (референс 1).
  BossEyesStun.png        — глаз в стане: квадратная спираль (референс 2).
  BossSwoosh.png          — мягкая полоса для зелёных шлейфов вокруг ромба (референс 3), альфа — форма.
Трещины рисуются крупно: тело на экране ~100 px, тонкие линии бы пропали.
"""
import os

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT = os.path.join(ROOT, "Assets", "Game", "Art", "Boss", "Textures")
SIZE = 512

STONE = np.array([150, 144, 162]) / 255.0       # серо-сиреневый камень
STONE_DARK = np.array([96, 90, 110]) / 255.0
SEAM = np.array([62, 56, 74]) / 255.0
EDGE = np.array([196, 190, 206]) / 255.0
MOSS = np.array([146, 150, 70]) / 255.0
CRACK = np.array([34, 30, 42]) / 255.0
GLOW = np.array([124, 255, 58]) / 255.0
GLOW_HOT = np.array([214, 255, 170]) / 255.0
LIP = np.array([178, 172, 190]) / 255.0


def value_noise(rng, cells, size=SIZE):
    grid = rng.random((cells, cells))
    t = np.arange(size) * cells / size
    i0 = np.floor(t).astype(int)
    f = t - i0
    f = f * f * (3 - 2 * f)
    i1 = (i0 + 1) % cells
    a = grid[np.ix_(i0, i0)]
    b = grid[np.ix_(i0, i1)]
    c = grid[np.ix_(i1, i0)]
    d = grid[np.ix_(i1, i1)]
    fx = f[None, :]
    fy = f[:, None]
    return (a * (1 - fx) + b * fx) * (1 - fy) + (c * (1 - fx) + d * fx) * fy


def fbm(rng, octaves=(4, 8, 16, 32)):
    n = np.zeros((SIZE, SIZE))
    amp, total = 1.0, 0.0
    for cells in octaves:
        n += value_noise(rng, cells) * amp
        total += amp
        amp *= 0.55
    return n / total


def worley_edges(rng, count):
    """Бесшовные «плиты» камня: F2 − F1 клеточного шума (ближе к нулю — граница плит)."""
    pts = rng.random((count, 2))
    yy, xx = np.mgrid[0:SIZE, 0:SIZE] / SIZE
    f1 = np.full((SIZE, SIZE), 9.0)
    f2 = np.full((SIZE, SIZE), 9.0)
    for ox in (-1, 0, 1):
        for oy in (-1, 0, 1):
            for px, py in pts:
                d = np.sqrt((xx - px - ox) ** 2 + (yy - py - oy) ** 2)
                f2 = np.where(d < f1, f1, np.minimum(f2, d))
                f1 = np.minimum(f1, d)
    return f2 - f1


def stone_base(seed):
    """Камень без кирпичей (референс 1): крупные пятна тона, мягкие границы плит, светлые сколы-грани, мох сверху.
    Картинка бесшовная, без резких деталей у краёв — стыки граней куба не видны."""
    rng = np.random.default_rng(seed)
    n = fbm(rng, (3, 6, 12, 24))
    fine = fbm(rng, (32, 64, 128))
    tone = np.clip((n - 0.5) * 1.6 + 0.5, 0, 1)[..., None]
    img = STONE_DARK[None, None, :] * (1 - tone) + STONE[None, None, :] * tone
    img = img + (fine[..., None] - 0.5) * 0.07
    # Плиты: тёмная граница, у границы с одной стороны — светлая кромка (скол на ребре плиты).
    edges = worley_edges(rng, 7)
    seam = np.clip(1 - edges / 0.018, 0, 1) ** 2
    rim = np.clip(1 - np.abs(edges - 0.035) / 0.02, 0, 1) * 0.5
    light = fbm(rng, (8, 16))
    rim = rim * (light > 0.5)
    img = img * (1 - seam[..., None] * 0.18) + SEAM[None, None, :] * seam[..., None] * 0.18
    img = img * (1 - rim[..., None] * 0.2) + EDGE[None, None, :] * rim[..., None] * 0.2
    # Мох редкими пятнами (без полосы сверху — иначе картинка перестанет быть бесшовной).
    moss = fbm(rng, (5, 10, 20))
    m = np.clip((moss - 0.68) * 6.0, 0, 1)[..., None] * 0.8
    img = img * (1 - m * 0.7) + MOSS[None, None, :] * m * 0.7
    return np.clip(img, 0, 1)


# ------------------------------------------------------------------ трещины
# Трещина в камне, а не жилка: ломаная из прямых отрезков с резкими изломами (зигзаг вокруг общего направления),
# клин — широкий у начала и сходится в точку, край чёткий и рваный; ответвления отходят под острым углом.
# Внутри — тёмный провал, в глубине — зелёный свет; вдоль края местами светлые сколы камня.
# Рисуется в двойном размере и уменьшается — края чёткие, но без лесенки. Картинка бесшовная (рисуется с переносом).

SS = 2
BIG = SIZE * SS


def crack_lines(rng, x, y, ang, length, width, depth=0):
    """Одна трещина с ответвлениями: список (точки, ширины в точках)."""
    pts = [(x, y)]
    base, side, left = ang, rng.choice((-1, 1)), length
    while left > 8 or len(pts) < 2:
        seg = min(max(left, 8.0), rng.uniform(14, 50))
        if rng.random() < 0.65:
            side = -side
        a = base + side * np.radians(rng.uniform(8, 42))
        x, y = x + np.cos(a) * seg, y + np.sin(a) * seg
        pts.append((x, y))
        left -= seg
        base += np.radians(rng.normal(0, 10))
    n = len(pts)
    # Клин сужается к концу; по пути щель то раскрывается, то сходится — свет виден пятнами, а не ровной жилкой.
    widths = [width * (1 - i / (n - 1)) ** 0.85 * (rng.uniform(0.65, 1.15) if 0 < i < n - 1 else 1.0) + 0.6
              for i in range(n)]
    out = [(pts, widths)]
    if depth < 1:
        for i in range(1, n - 1):
            if rng.random() < 0.3:
                (x0, y0), (x1, y1) = pts[i], pts[i + 1]
                bang = np.arctan2(y1 - y0, x1 - x0) + rng.choice((-1, 1)) * np.radians(rng.uniform(35, 70))
                out += crack_lines(rng, x0, y0, bang, length * rng.uniform(0.25, 0.45), widths[i] * 0.55, depth + 1)
    return out


def impact(rng, x, y, arms, length, width):
    """Место удара: рваная выбоина и трещины лучами от неё."""
    lines = []
    a0 = rng.uniform(0, 2 * np.pi)
    for k in range(arms):
        # Один луч главный, остальные короче и уже — не «звёздочка».
        ang = a0 + 2 * np.pi * k / arms + rng.uniform(-0.45, 0.45)
        f = 1.0 if k == 0 else rng.uniform(0.4, 0.75)
        lines += crack_lines(rng, x, y, ang, length * f, width * (1.0 if k == 0 else rng.uniform(0.6, 0.85)))
    corners = rng.integers(6, 9)
    r = width * 0.9
    pit = [(x + np.cos(a) * r * rng.uniform(0.7, 1.25), y + np.sin(a) * r * rng.uniform(0.7, 1.25))
           for a in np.sort(rng.uniform(0, 2 * np.pi, corners))]
    return lines, (pit, r)


def wrapped_far(points, x, y, min_dist):
    for px, py in points:
        dx = min(abs(px - x), SIZE - abs(px - x))
        dy = min(abs(py - y), SIZE - abs(py - y))
        if dx * dx + dy * dy < min_dist * min_dist:
            return False
    return True


def crack_set(rng, impacts, singles, taken):
    """Набор трещин стадии: удары с лучами и отдельные длинные трещины, места не теснятся друг к другу."""
    lines, pits = [], []
    for k in range(impacts + singles):
        for _ in range(60):
            x, y = rng.uniform(0, SIZE), rng.uniform(0, SIZE)
            if wrapped_far(taken, x, y, SIZE * 0.3):
                break
        taken.append((x, y))
        if k < impacts:
            l, pit = impact(rng, x, y, 3, rng.uniform(100, 150), rng.uniform(14, 17))
            lines += l
            pits.append(pit)
        else:
            lines += crack_lines(rng, x, y, rng.uniform(0, 2 * np.pi), rng.uniform(200, 260), rng.uniform(12, 15))
    return lines, pits


def wedge(pts, widths, scale, rng, jag, offset=0.0):
    """Контуры клина по отрезкам: углы острые (стык по биссектрисе), край — мелкие рваные ступеньки."""
    n = len(pts)
    normals = []
    for i in range(n - 1):
        dx, dy = pts[i + 1][0] - pts[i][0], pts[i + 1][1] - pts[i][1]
        ln = np.hypot(dx, dy) or 1.0
        normals.append((-dy / ln, dx / ln))
    miters = []
    for i in range(n):
        if i == 0 or i == n - 1:
            mx, my = normals[min(i, n - 2)]
            k = 1.0
        else:
            ax, ay = normals[i - 1]
            bx, by = normals[i]
            mx, my = ax + bx, ay + by
            ln = np.hypot(mx, my) or 1.0
            mx, my = mx / ln, my / ln
            k = 1.0 / max(0.55, mx * bx + my * by)
        miters.append((mx * k, my * k))
    polys = []
    for i in range(n - 1):
        (x0, y0), (x1, y1) = pts[i], pts[i + 1]
        nx, ny = normals[i]
        steps = max(1, int(np.hypot(x1 - x0, y1 - y0) / 6))
        left, right = [], []
        for s in range(steps + 1):
            t = s / steps
            w = max(0.0, (widths[i] * (1 - t) + widths[i + 1] * t) * scale - offset) * 0.5
            px, py = x0 + (x1 - x0) * t, y0 + (y1 - y0) * t
            if s == 0 or s == steps:
                mx, my = miters[i if s == 0 else i + 1]
                left.append((px + mx * w, py + my * w))
                right.append((px - mx * w, py - my * w))
            else:
                left.append((px + nx * w * (1 + rng.uniform(-jag, jag)), py + ny * w * (1 + rng.uniform(-jag, jag))))
                right.append((px - nx * w * (1 + rng.uniform(-jag, jag)), py - ny * w * (1 + rng.uniform(-jag, jag))))
        if max(np.hypot(a[0] - b[0], a[1] - b[1]) for a, b in zip(left, right)) < 0.25:
            continue  # щель здесь сошлась — нулевой многоугольник PIL нарисовал бы линией
        polys.append(left + right[::-1])
    return polys


def fill_wrapped(draw, poly, fill):
    """Многоугольник с переносом через края (в масштабе SS)."""
    for ox in (-SIZE, 0, SIZE):
        for oy in (-SIZE, 0, SIZE):
            draw.polygon([((x + ox) * SS, (y + oy) * SS) for x, y in poly], fill=fill)


def draw_cracks(base, lines, pits, scale, seed):
    """Камень с трещинами и маска свечения (0..1) того же размера."""
    rng = np.random.default_rng(seed)
    big = Image.fromarray((np.clip(base, 0, 1) * 255).astype(np.uint8), "RGB").resize((BIG, BIG), Image.BICUBIC)
    glow = Image.new("L", (BIG, BIG), 0)
    d = ImageDraw.Draw(big)
    g = ImageDraw.Draw(glow)
    col = lambda c: tuple(int(v * 255) for v in c)
    # Светлая кромка скола с одной стороны (свет сверху-слева): край камня у трещины отбит.
    for pts, widths in lines:
        for poly in wedge(pts, widths, scale, rng, 0.45, -4.5):
            fill_wrapped(d, [(x - 2.0, y - 2.0) for x, y in poly], col(LIP))
    # Тень у края (чуть шире провала) → тёмный провал → зелёный свет из глубины только там, где щель широкая
    # (узкие места и концы — просто тёмные) → светлая сердцевина в самых широких местах.
    # (доля ширины, минус пикселей, цвет, свечение)
    layers = [(1.0, -3.0, col(SEAM), 0), (1.0, 0.0, col(CRACK), 20), (0.55, 3.5, col(GLOW), 255), (0.3, 2.5, col(GLOW_HOT), 255)]
    for k, (w, off, fill, light) in enumerate(layers):
        for pts, widths in lines:
            for poly in wedge(pts, widths, scale * w, rng, 0.35 if k < 2 else 0.25, off):
                fill_wrapped(d, poly, fill)
                if light:
                    fill_wrapped(g, poly, light)
        for pit, r in pits:
            cx = sum(p[0] for p in pit) / len(pit)
            cy = sum(p[1] for p in pit) / len(pit)
            f = max(0.0, (r * scale * w - off * 0.5) / r)
            poly = [(cx + (x - cx) * f, cy + (y - cy) * f) for x, y in pit]
            fill_wrapped(d, poly, fill)
            if light:
                fill_wrapped(g, poly, light)
    img = np.asarray(big.resize((SIZE, SIZE), Image.LANCZOS), dtype=float) / 255.0
    # Свет держится у провала: узкий ореол, без мягких «жилок».
    core = glow.resize((SIZE, SIZE), Image.LANCZOS)
    halo = core.filter(ImageFilter.GaussianBlur(2.5))
    mask = np.clip(np.asarray(core, dtype=float) / 255.0 + np.asarray(halo, dtype=float) / 255.0 * 0.35, 0, 1)
    return img, mask


def save(arr, name, mode="RGB"):
    os.makedirs(OUT, exist_ok=True)
    data = (np.clip(arr, 0, 1) * 255).astype(np.uint8)
    Image.fromarray(data, mode).save(os.path.join(OUT, name))
    print("wrote", name)


def stone_and_glow():
    base = stone_base(7)
    taken = []
    # Стадия 1 — пара ударов и одна длинная трещина; стадия 2 — те же, шире, и к ним новые.
    light_lines, light_pits = crack_set(np.random.default_rng(11), 2, 1, taken)
    more_lines, more_pits = crack_set(np.random.default_rng(23), 2, 2, taken)
    black = np.zeros((SIZE, SIZE, 3))
    save(base, "BossStone_0.png")
    save(black, "BossStoneGlow_0.png")
    stages = [(light_lines, light_pits, 1.0, 0.8), (light_lines + more_lines, light_pits + more_pits, 1.3, 1.0)]
    for stage, (lines, pits, scale, glow_strength) in enumerate(stages, start=1):
        img, mask = draw_cracks(base, lines, pits, scale, 100 + stage)
        save(img, f"BossStone_{stage}.png")
        save(GLOW[None, None, :] * mask[..., None] * glow_strength, f"BossStoneGlow_{stage}.png")


def eyes():
    s = 128
    yy, xx = np.mgrid[0:s, 0:s] / (s - 1)
    # Тёплое свечение: ярче к центру.
    d = np.sqrt(((xx - 0.5) * 1.3) ** 2 + ((yy - 0.55) * 1.8) ** 2)
    core = np.clip(1.15 - d * 1.4, 0, 1)
    c0 = np.array([255, 170, 70]) / 255.0
    c1 = np.array([255, 246, 200]) / 255.0
    img = c0[None, None, :] * (1 - core[..., None]) + c1[None, None, :] * core[..., None]
    data = (np.clip(img, 0, 1) * 255).astype(np.uint8)
    os.makedirs(OUT, exist_ok=True)
    Image.fromarray(data, "RGB").save(os.path.join(OUT, "BossEyes.png"))
    print("wrote BossEyes.png")

    # Стан: квадратная спираль тёплого цвета на тёмном (референс 2): от внешнего угла внутрь.
    img = Image.new("RGB", (s, s), (40, 30, 26))
    d = ImageDraw.Draw(img)
    w, gap = 10, 21
    left, top, right, bottom = 14, 14, s - 15, s - 15
    pts = [(left, bottom)]
    while True:
        pts += [(left, top), (right, top), (right, bottom)]
        left += gap
        if right - left < gap:
            break
        pts.append((left, bottom))
        top += gap
        right -= gap
        bottom -= gap
        if bottom - top < gap:
            break
    d.line(pts, fill=(255, 214, 120), width=w, joint="curve")
    img = img.filter(ImageFilter.GaussianBlur(0.8))
    img.save(os.path.join(OUT, "BossEyesStun.png"))
    print("wrote BossEyesStun.png")


def swoosh():
    w, h = 256, 64
    x = np.linspace(0, 1, w)[None, :]
    y = np.linspace(-1, 1, h)[:, None]
    # Яркий край на одной стороне ленты, хвост гаснет к другому концу.
    profile = np.clip(1 - np.abs(y) ** 1.5, 0, 1)
    tail = np.clip(x ** 0.7, 0, 1) * np.clip((1 - x) * 8, 0, 1)
    a = profile * tail
    rgba = np.zeros((h, w, 4))
    rgba[..., :3] = 1.0
    rgba[..., 3] = a
    data = (np.clip(rgba, 0, 1) * 255).astype(np.uint8)
    os.makedirs(OUT, exist_ok=True)
    Image.fromarray(data, "RGBA").save(os.path.join(OUT, "BossSwoosh.png"))
    print("wrote BossSwoosh.png")


if __name__ == "__main__":
    stone_and_glow()
    eyes()
    swoosh()
