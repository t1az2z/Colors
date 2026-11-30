"""
Текстуры кита руин замка (референсы Art/Concepts/Castle) — Pillow + numpy, без Blender:

    python Tools/Blender/make_castle_textures.py

Assets/Game/Art/Castle/Textures/
    Castle_Atlas.png   512×512, сетка 4×4 плиток по 128 (номер плитки = строка * 4 + столбец, строка 0 — верх картинки):
                       0..5  камень, тона кладки (нейтральный светло-серый, чуть тёплый — как камни кита, не сиреневый),
                       6     светлая кромка (фаски блоков), 7 скол (свежий камень, светлее),
                       8, 9  мох, 10 камень с подтёками мха сверху (бок под мшистым верхом), 11 тёмная щель,
                       12, 13 доски (бочка), 14 обруч (тёмный металл), 15 торец доски.
                       Каждая грань блока получает свою плитку целиком (TILES в make_castle_models.py).
    Castle_Leaves.png  512×512 RGBA, 2×2 ячейки: 0 большой лист, 1 лист поуже, 2 гроздь из трёх, 3 гроздь из четырёх мелких.
                       R — светотень листа (серым: цвет даёт палитра листвы в шейдере), G — сдвиг по палитре у каждого
                       листа (в грозди листья разных оттенков), B = R, A — вырезка.
"""

import math
import os
import random

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

HERE = os.path.dirname(os.path.abspath(__file__))
PROJECT = os.path.abspath(os.path.join(HERE, "..", ".."))
OUT = os.path.join(PROJECT, "Assets", "Game", "Art", "Castle", "Textures")

TILE = 128
ATLAS = 512

rng = np.random.default_rng(7)


def value_noise(size, cells, seed):
    """Гладкий шум [0..1]: решётка cells×cells, билинейно (бесшовно внутри плитки не нужно — плитка на грань целиком)."""
    r = np.random.default_rng(seed)
    grid = r.random((cells + 1, cells + 1))
    xs = np.linspace(0, cells, size, endpoint=False)
    i = xs.astype(int)
    f = xs - i
    f = f * f * (3 - 2 * f)
    a = grid[i][:, i]
    b = grid[i][:, i + 1]
    c = grid[i + 1][:, i]
    d = grid[i + 1][:, i + 1]
    fx = f[None, :]
    fy = f[:, None]
    return (a * (1 - fx) + b * fx) * (1 - fy) + (c * (1 - fx) + d * fx) * fy


def fbm(size, seed, octaves=((4, 0.55), (9, 0.3), (23, 0.15))):
    out = np.zeros((size, size))
    for k, (cells, w) in enumerate(octaves):
        out += value_noise(size, cells, seed * 13 + k) * w
    return out


def crack(d, x, y, ang, length, width, dark, light, r, depth=0):
    """Трещина: ломаная из прямых отрезков с резкими изломами, клин сужается к концу; светлая кромка с одной стороны.
    Рисуется поверх уже размытого камня — края чёткие."""
    pts = [(x, y)]
    left = length
    while left > 4:
        seg = min(left, r.uniform(9, 20))
        ang += math.radians(r.choice((-1, 1)) * r.uniform(25, 55))
        x += math.cos(ang) * seg
        y += math.sin(ang) * seg
        pts.append((x, y))
        left -= seg
    n = len(pts)
    poly_a, poly_b = [], []
    for i, (px, py) in enumerate(pts):
        if i < n - 1:
            dx, dy = pts[i + 1][0] - px, pts[i + 1][1] - py
        else:
            dx, dy = px - pts[i - 1][0], py - pts[i - 1][1]
        ln = math.hypot(dx, dy) or 1.0
        nx, ny = -dy / ln, dx / ln
        w = width * (1 - i / max(n - 1, 1)) * 0.5 + 0.35
        poly_a.append((px + nx * w, py + ny * w))
        poly_b.append((px - nx * w, py - ny * w))
    d.line([(px + 1.2, py + 1.2) for px, py in poly_b], fill=light, width=1)
    d.polygon(poly_a + list(reversed(poly_b)), fill=dark)
    if depth == 0 and n > 2 and r.random() < 0.7:
        bx, by = pts[r.randrange(1, n - 1)]
        crack(d, bx, by, ang + r.choice((-1, 1)) * math.radians(r.uniform(50, 80)), length * 0.45, width * 0.6,
              dark, light, r, 1)


def stone_tile(base, seed, cracks=1, chips=4):
    """Плитка камня: ровный тон с мягкими пятнами (как на рефах — «крашеный» блок), угловатые трещины, светлые сколы."""
    n = fbm(TILE, seed)
    img = np.array(base, dtype=float)[None, None, :] * (0.93 + 0.14 * n[..., None])
    # Мягкое затемнение к краям: блок читается отдельным, фаски светлее (плитка 6).
    yy, xx = np.mgrid[0:TILE, 0:TILE] / (TILE - 1)
    edge = np.minimum(np.minimum(xx, 1 - xx), np.minimum(yy, 1 - yy))
    img *= (0.94 + 0.06 * np.clip(edge / 0.12, 0, 1))[..., None]
    pil = Image.fromarray(np.clip(img, 0, 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(0.6))
    d = ImageDraw.Draw(pil)
    r = random.Random(seed)
    dark = tuple(int(c * 0.62) for c in base)
    light = tuple(min(255, int(c * 1.12)) for c in base)
    for _ in range(cracks):
        # От края плитки внутрь: трещина начинается со стыка блока.
        side = r.randrange(4)
        t = r.uniform(25, 103)
        x, y, ang = [(t, 0, math.pi / 2), (127, t, math.pi), (t, 127, -math.pi / 2), (0, t, 0.0)][side]
        crack(d, x, y, ang + r.uniform(-0.4, 0.4), r.uniform(45, 75), r.uniform(2.5, 3.5), dark, light, r)
    for _ in range(chips):
        cx, cy, s = r.uniform(10, 118), r.uniform(10, 118), r.uniform(3, 6)
        d.polygon([(cx - s, cy), (cx - s * 0.2, cy - s * 0.8), (cx + s, cy - s * 0.1), (cx + s * 0.3, cy + s * 0.7)], fill=light)
    return pil


def moss_tile(seed, base=(98, 112, 56), light=(128, 138, 66)):
    n = fbm(TILE, seed, ((6, 0.5), (15, 0.35), (40, 0.15)))
    t = np.clip((n - 0.35) * 2.2, 0, 1)[..., None]
    img = np.array(base, float) * (1 - t) + np.array(light, float) * t
    img *= (0.92 + 0.1 * value_noise(TILE, 50, seed + 5))[..., None]
    return Image.fromarray(np.clip(img, 0, 255).astype(np.uint8))


def moss_drip_tile(stone, moss, seed):
    """Бок под мшистым верхом: сверху полоса мха, вниз неровные подтёки (v вверх — верх грани = верх плитки)."""
    r = random.Random(seed)
    mask = Image.new("L", (TILE, TILE), 0)
    d = ImageDraw.Draw(mask)
    top = [(0, 0)]
    x = 0
    while x < TILE:
        w = r.uniform(10, 24)
        depth = r.uniform(18, 34) if r.random() < 0.6 else r.uniform(40, 70)
        top += [(x, r.uniform(14, 22)), (x + w * 0.3, depth), (x + w * 0.7, depth), (x + w, r.uniform(14, 22))]
        x += w
    top += [(TILE, 0)]
    d.polygon(top, fill=255)
    mask = mask.filter(ImageFilter.GaussianBlur(1.2))
    return Image.composite(moss, stone, mask)


def plank_tile(base, seed):
    """Доски вертикально (по v), 4 доски на плитку, волокна вдоль."""
    r = np.random.default_rng(seed)
    img = np.zeros((TILE, TILE, 3))
    grain = value_noise(TILE, 40, seed)
    grain = np.repeat(grain[:1, :], TILE, axis=0) * 0.5 + value_noise(TILE, 6, seed + 1) * 0.5
    for k in range(4):
        x0, x1 = k * 32, (k + 1) * 32
        tone = r.uniform(0.9, 1.08)
        img[:, x0:x1] = np.array(base, float) * tone
        img[:, x0:x0 + 2] *= 0.6
        img[:, x1 - 2:x1] *= 0.8
    img *= (0.88 + 0.2 * grain)[..., None]
    return Image.fromarray(np.clip(img, 0, 255).astype(np.uint8))


def flat_tile(color, seed, amount=0.08):
    n = fbm(TILE, seed)
    img = np.array(color, float)[None, None, :] * (1 - amount + 2 * amount * n[..., None])
    return Image.fromarray(np.clip(img, 0, 255).astype(np.uint8))


def make_atlas():
    stone_tones = [(156, 151, 144), (148, 144, 139), (162, 156, 147), (142, 140, 137), (153, 146, 137), (134, 130, 124)]
    tiles = [stone_tile(c, 100 + i, cracks=1 if i % 2 else 0, chips=1 + i % 2) for i, c in enumerate(stone_tones)]
    tiles.append(flat_tile((170, 165, 157), 200, 0.04))          # 6 кромка
    tiles.append(flat_tile((178, 172, 163), 201, 0.1))           # 7 скол
    moss_a = moss_tile(300)
    tiles += [moss_a, moss_tile(301, (90, 104, 52), (118, 128, 62))]  # 8, 9
    tiles.append(moss_drip_tile(tiles[0], moss_a, 302))          # 10
    tiles.append(flat_tile((96, 92, 88), 303, 0.06))             # 11 щель
    tiles.append(plank_tile((128, 100, 74), 400))                # 12 доски
    tiles.append(plank_tile((116, 92, 70), 401))                 # 13
    tiles.append(flat_tile((86, 86, 90), 402, 0.12))             # 14 обруч
    end = flat_tile((140, 112, 84), 403, 0.06)                   # 15 торец: кольца
    d = ImageDraw.Draw(end)
    for rad in range(8, 64, 9):
        d.ellipse((64 - rad, 64 - rad, 64 + rad, 64 + rad), outline=(118, 92, 68), width=1)
    tiles.append(end)

    atlas = Image.new("RGB", (ATLAS, ATLAS))
    for i, t in enumerate(tiles):
        atlas.paste(t, ((i % 4) * TILE, (i // 4) * TILE))
    return atlas


# --------------------------------------------------------------------------- листья

def maple_outline(cx, cy, size, angle, r):
    """Кленовый лист: 5 лопастей с зубцами, черешок вниз. Возвращает многоугольник."""
    pts = []
    lobes = [(-90, 1.0), (-90 + 62, 0.86), (-90 - 62, 0.86), (-90 + 125, 0.55), (-90 - 125, 0.55)]
    steps = 120
    for k in range(steps):
        th = -math.pi + 2 * math.pi * k / steps
        deg = math.degrees(th)
        rad = 0.42
        for centre, length in lobes:
            dd = abs((deg - centre + 180) % 360 - 180)
            if dd < 34:
                lobe = length * (1 - (dd / 34) ** 1.6) ** 0.9
                teeth = 0.06 * abs(math.sin(math.radians(dd) * 9))
                rad = max(rad, lobe - teeth)
        rad *= size * (1 + r.uniform(-0.03, 0.03))
        a = th + angle
        pts.append((cx + math.cos(a) * rad, cy + math.sin(a) * rad))
    return pts


def draw_leaf(rgb, alpha, cx, cy, size, angle, offset, r, scale):
    """Лист на холсте ×scale: светотень в R (центр светлее, прожилки темнее), сдвиг палитры в G."""
    s = scale
    poly = [(x * s, y * s) for x, y in maple_outline(cx, cy, size, angle, r)]
    mask = Image.new("L", rgb.size, 0)
    ImageDraw.Draw(mask).polygon(poly, fill=255)
    w, h = rgb.size
    yy, xx = np.mgrid[0:h, 0:w]
    dist = np.sqrt((xx - cx * s) ** 2 + (yy - cy * s) ** 2) / (size * s)
    shade = np.clip(0.95 - 0.35 * dist, 0.45, 1.0)
    # Половинки листа чуть разные по свету (объём «складки» по центральной жилке).
    side = np.sign((xx - cx * s) * math.cos(angle + math.pi / 2) + (yy - cy * s) * math.sin(angle + math.pi / 2))
    shade *= 1 - 0.06 * (side > 0)
    layer = np.zeros((h, w, 3), dtype=np.uint8)
    layer[..., 0] = (shade * 255).astype(np.uint8)
    layer[..., 1] = int(offset * 255)
    layer[..., 2] = layer[..., 0]
    veins = Image.new("L", rgb.size, 0)
    vd = ImageDraw.Draw(veins)
    for centre, length in ((-90, 0.95), (-28, 0.8), (-152, 0.8), (35, 0.5), (-215, 0.5)):
        a = math.radians(centre) + angle
        vd.line([(cx * s, cy * s), ((cx + math.cos(a) * size * length) * s, (cy + math.sin(a) * size * length) * s)],
                fill=255, width=max(1, int(s * 1.4)))
    a = math.radians(90) + angle  # черешок
    vd.line([(cx * s, cy * s), ((cx + math.cos(a) * size * 0.45) * s, (cy + math.sin(a) * size * 0.45) * s)],
            fill=255, width=max(1, int(s * 2.2)))
    vein = np.array(veins, float) / 255.0
    layer[..., 0] = (layer[..., 0] * (1 - 0.28 * vein)).astype(np.uint8)
    layer[..., 2] = layer[..., 0]
    leaf = Image.fromarray(layer)
    stem_mask = Image.new("L", rgb.size, 0)
    ImageDraw.Draw(stem_mask).line(
        [(cx * s, cy * s), ((cx + math.cos(a) * size * 0.45) * s, (cy + math.sin(a) * size * 0.45) * s)],
        fill=255, width=max(1, int(s * 2.2)))
    full = Image.composite(Image.new("L", rgb.size, 255), mask, stem_mask)
    rgb.paste(leaf, (0, 0), full)
    alpha.paste(255, (0, 0), full)


def make_leaves():
    scale = 4
    size = 512
    rgb = Image.new("RGB", (size * scale, size * scale), (128, 128, 128))
    alpha = Image.new("L", (size * scale, size * scale), 0)
    r = random.Random(11)
    cells = {
        0: [(128, 124, 112, 0.0, 0.5)],
        1: [(128, 126, 104, 0.3, 0.2)],
        2: [(92, 152, 72, -0.6, 0.1), (168, 148, 70, 0.7, 0.85), (128, 92, 74, 0.05, 0.45)],
        3: [(76, 82, 56, -0.4, 0.95), (178, 90, 56, 0.5, 0.3), (82, 176, 56, -0.9, 0.6), (174, 176, 56, 0.9, 0.05)],
    }
    for cell, leaves in cells.items():
        ox, oy = (cell % 2) * 256, (cell // 2) * 256
        for cx, cy, s, ang, off in leaves:
            draw_leaf(rgb, alpha, ox + cx, oy + cy, s, ang, off, r, scale)
    rgb = rgb.resize((size, size), Image.LANCZOS)
    alpha = alpha.resize((size, size), Image.LANCZOS)
    # Цвет под прозрачными краями — от соседних листьев (без серой каймы при фильтрации).
    a = np.array(alpha, float) / 255.0
    c = np.array(rgb, float)
    premul = Image.fromarray(np.clip(c * a[..., None], 0, 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(6))
    wsum = np.array(Image.fromarray((a * 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(6)), float)[..., None] / 255.0
    fill = np.where(wsum > 0.004, np.array(premul, float) / np.maximum(wsum, 0.004), c)
    c = c * a[..., None] + fill * (1 - a[..., None])
    out = Image.fromarray(np.clip(c, 0, 255).astype(np.uint8)).convert("RGBA")
    out.putalpha(alpha)
    return out


def main():
    os.makedirs(OUT, exist_ok=True)
    make_atlas().save(os.path.join(OUT, "Castle_Atlas.png"))
    make_leaves().save(os.path.join(OUT, "Castle_Leaves.png"))
    print("textures ->", OUT)


if __name__ == "__main__":
    main()
