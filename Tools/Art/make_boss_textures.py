"""Текстуры босса «Chroma A» (Docs/Boss/ref1..3): камень, трещины с зелёным светом по стадиям, глаза.

    python Tools/Art/make_boss_textures.py

Пишет в Assets/Game/Art/Boss/Textures:
  BossStone_0..2.png      — цвет камня (UV модели: каждая грань куба — вся картинка): блоки со швами, светлые
                             кромки, пятна мха; 1 — трещины, 2 — трещин больше и они шире (стадии здоровья).
  BossStoneGlow_0..2.png  — карта свечения: зелёный свет в трещинах и швах (0 — чёрная, свечения нет).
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


# Раскладка каменных блоков на грани (доли 0..1): ряды и швы между блоками, как на референсе 1.
BLOCKS = [
    (0.00, 0.00, 0.55, 0.38), (0.55, 0.00, 1.00, 0.38),
    (0.00, 0.38, 0.32, 0.72), (0.32, 0.38, 0.78, 0.72), (0.78, 0.38, 1.00, 0.72),
    (0.00, 0.72, 0.46, 1.00), (0.46, 0.72, 1.00, 1.00),
]


def stone_base(seed):
    rng = np.random.default_rng(seed)
    n = fbm(rng)
    fine = fbm(rng, (32, 64, 128))
    img = STONE[None, None, :] * (0.82 + 0.3 * n[..., None]) + (fine[..., None] - 0.5) * 0.08
    seam_mask = Image.new("L", (SIZE, SIZE), 0)
    edge_mask = Image.new("L", (SIZE, SIZE), 0)
    shade = np.zeros((SIZE, SIZE))
    ds = ImageDraw.Draw(seam_mask)
    de = ImageDraw.Draw(edge_mask)
    for k, (x0, y0, x1, y1) in enumerate(BLOCKS):
        a = [int(x0 * SIZE), int(y0 * SIZE), int(x1 * SIZE) - 1, int(y1 * SIZE) - 1]
        ds.rectangle(a, outline=255, width=7)
        de.rectangle([a[0] + 7, a[1] + 7, a[2] - 7, a[3] - 7], outline=255, width=6)
        # Блоки чуть разные по тону.
        shade[a[1]:a[3], a[0]:a[2]] = rng.uniform(-0.06, 0.06)
    img = img + shade[..., None]
    seam = np.asarray(seam_mask.filter(ImageFilter.GaussianBlur(1.5)), dtype=float)[..., None] / 255.0
    edge = np.asarray(edge_mask.filter(ImageFilter.GaussianBlur(2.5)), dtype=float)[..., None] / 255.0
    img = img * (1 - edge * 0.5) + EDGE[None, None, :] * edge * 0.5
    img = img * (1 - seam) + SEAM[None, None, :] * seam
    # Мох пятнами: больше сверху картинки (верх грани).
    moss = fbm(rng, (6, 12, 24))
    top = np.linspace(1.0, 0.35, SIZE)[:, None]
    m = np.clip((moss * top - 0.5) * 5.0, 0, 1)[..., None]
    img = img * (1 - m * 0.75) + MOSS[None, None, :] * m * 0.75
    return np.clip(img, 0, 1)


def crack_paths(rng, count, length):
    """Трещины: ломаные от шва или края внутрь блока, иногда с ответвлением."""
    paths = []
    for _ in range(count):
        x, y = rng.uniform(0.1, 0.9) * SIZE, rng.uniform(0.1, 0.9) * SIZE
        ang = rng.uniform(0, 2 * np.pi)
        pts = [(x, y)]
        for _ in range(length):
            ang += rng.normal(0, 0.55)
            step = rng.uniform(18, 34)
            x = np.clip(x + np.cos(ang) * step, 4, SIZE - 4)
            y = np.clip(y + np.sin(ang) * step, 4, SIZE - 4)
            pts.append((x, y))
            if rng.random() < 0.18 and len(pts) > 2:
                bx, by, bang = x, y, ang + rng.choice([-1, 1]) * rng.uniform(0.6, 1.2)
                branch = [(bx, by)]
                for _ in range(rng.integers(2, 5)):
                    bang += rng.normal(0, 0.5)
                    bx = np.clip(bx + np.cos(bang) * 18, 4, SIZE - 4)
                    by = np.clip(by + np.sin(bang) * 18, 4, SIZE - 4)
                    branch.append((bx, by))
                paths.append((branch, 0.6))
        paths.append((pts, 1.0))
    return paths


def draw_paths(paths, width):
    mask = Image.new("L", (SIZE, SIZE), 0)
    d = ImageDraw.Draw(mask)
    for pts, w in paths:
        d.line(pts, fill=255, width=max(2, int(width * w)), joint="curve")
    return mask


def save(arr, name, mode="RGB"):
    os.makedirs(OUT, exist_ok=True)
    data = (np.clip(arr, 0, 1) * 255).astype(np.uint8)
    Image.fromarray(data, mode).save(os.path.join(OUT, name))
    print("wrote", name)


def stone_and_glow():
    base = stone_base(7)
    rng = np.random.default_rng(11)
    light = crack_paths(rng, 3, 7)
    heavy = light + crack_paths(np.random.default_rng(23), 6, 8)
    black = np.zeros((SIZE, SIZE, 3))
    save(base, "BossStone_0.png")
    save(black, "BossStoneGlow_0.png")
    for stage, (paths, width, glow_width, glow_strength) in enumerate([(light, 9, 26, 0.75), (heavy, 13, 34, 1.0)], start=1):
        crack = np.asarray(draw_paths(paths, width).filter(ImageFilter.GaussianBlur(1.2)), dtype=float)[..., None] / 255.0
        img = base * (1 - crack) + CRACK[None, None, :] * crack
        # Внутри трещины тлеет зелёный (виден и без свечения), по краям — тёмный камень.
        core = np.asarray(draw_paths(paths, max(3, width // 3)).filter(ImageFilter.GaussianBlur(1.0)), dtype=float)[..., None] / 255.0
        img = img * (1 - core * 0.85) + GLOW[None, None, :] * core * 0.85
        save(img, f"BossStone_{stage}.png")
        halo = np.asarray(draw_paths(paths, glow_width).filter(ImageFilter.GaussianBlur(glow_width * 0.35)), dtype=float)[..., None] / 255.0
        glow = np.clip(core * 1.0 + halo * 0.55, 0, 1) * glow_strength
        save(GLOW[None, None, :] * glow, f"BossStoneGlow_{stage}.png")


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
