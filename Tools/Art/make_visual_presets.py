"""Текстуры визуальных пресетов F1 и F3 из тех же картинок, что и SurfaceArray (make_surface_textures.py).

    python Tools/Art/make_visual_presets.py            # обе полосы
    python Tools/Art/make_visual_presets.py --preview  # ещё и лист Temp/VisualPresets/sheet.png

Resources/Visual/SurfaceNormals.png — карты нормалей (F1): кадр на ключ SurfaceArrayKeys.json и последним кадром
бетон серого мира. RG — наклон рельефа (0.5 — ровно, край диапазона — SLOPE_RANGE), B — затенение впадин, A — блеск.
Resources/Visual/SurfacePixels.png — пиксель-арт (F3): тот же порядок кадров, картинка ужата до TEXELS пикселей на метр и
переведена в палитру из нескольких цветов; альфа — высота, как у SurfaceArray.
Импорт полос в Texture2DArray — Editor/SurfaceArrayPostprocessor. Перезапускать после make_surface_textures.py.
"""
import json
import os
import sys

import numpy as np
from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_surface_textures as surfaces  # noqa: E402

OUT = os.path.join(surfaces.ROOT, "Assets", "Game", "Resources", "Visual")
SIZE = 512
SLOPE_RANGE = 2.0     # VisualPreset.hlsl, VISUAL_SLOPE_RANGE
TEXELS = 16           # пикселей на метр (VisualPresets.json texelsPerMeter)
PIXEL_FRAME = 128
DEFAULT_SIZE = 2.0    # м на текстуру без look.size и на боках (1 / _SurfaceTiling)
COLORS = 6            # цветов в палитре кадра

# вид рельефа по имени: (крутизна — 95-й процентиль наклона, доля крупных форм, блеск)
RELIEF = {"grass": (0.55, 0.45, 0.06), "dirt": (0.5, 0.5, 0.08), "sand": (0.35, 0.4, 0.16),
          "cobble": (1.0, 0.7, 0.34), "marble": (0.4, 0.5, 0.6), "stone": (0.8, 0.45, 0.3)}


def kind(name):
    n = name.lower()
    if n in ("stone2",) or "cobble" in n:
        return "cobble"
    for k in ("grass", "dirt", "sand", "marble"):
        if k in n and "sandstone" not in n:
            return k
    return "dirt" if "path" in n else "stone"


def blur(a, sigma):
    """Размытие по кругу (текстуры бесшовные)."""
    fy, fx = np.fft.fftfreq(a.shape[0])[:, None], np.fft.rfftfreq(a.shape[1])[None, :]
    return np.fft.irfft2(np.fft.rfft2(a) * np.exp(-2 * (np.pi * sigma) ** 2 * (fx ** 2 + fy ** 2)), a.shape)


def slopes(h):
    """Наклон по осям u и v (v — вверх, строки картинки — вниз)."""
    return (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * 0.5, -(np.roll(h, -1, 0) - np.roll(h, 1, 0)) * 0.5


def grain(seed, amount):
    """Зерно камня поверх крупного рельефа: плиты и кирпич между швами не гладкие."""
    rng = np.random.default_rng(seed)
    h = sum(surfaces.value_noise(rng, cells, SIZE) * amp for cells, amp in ((23, 1.0), (61, 0.5), (110, 0.3)))
    du, dv = slopes(h)
    g = np.dstack([du, dv])
    return g * amount / (np.percentile(np.hypot(du, dv), 95) + 1e-6)


def normal_frame(height, steep, coarse, gloss, seed=1):
    fine, big = blur(height, 1.3), blur(height, 5.0)
    out = np.zeros(height.shape + (2,))
    for layer, share in ((fine, 1.0 - coarse), (big, coarse)):
        du, dv = slopes(layer)
        k = np.percentile(np.hypot(du, dv), 95) + 1e-6
        out += np.dstack([du, dv]) / k * share
    out *= steep / (np.percentile(np.hypot(out[..., 0], out[..., 1]), 95) + 1e-6)
    out += grain(seed, 0.22)
    out = np.clip(out, -SLOPE_RANGE, SLOPE_RANGE) / SLOPE_RANGE * 0.5 + 0.5
    # впадины: точка ниже окрестности
    dip = blur(height, 9.0) - fine
    cavity = 1.0 - np.clip(dip / (np.percentile(np.abs(dip), 97) + 1e-6), 0, 1) * 0.55
    shine = np.clip(gloss * (0.6 + 0.8 * fine / (fine.max() + 1e-6)), 0, 1)
    return (np.dstack([out, cavity, shine]) * 255 + 0.5).astype(np.uint8)


def concrete():
    rng = np.random.default_rng(7)
    h = np.zeros((SIZE, SIZE))
    for cells, amp in ((5, 1.0), (11, 0.6), (37, 0.35), (90, 0.25)):
        h += surfaces.value_noise(rng, cells, SIZE) * amp
    pits = surfaces.speckles(rng, 90, 5.0, SIZE)
    return normal_frame(h / 2.2 - pits * 0.35, 0.3, 0.4, 0.22)


def palette_of(px, k):
    """k-means в пространстве с упором на яркость; старт — по квантилям яркости, результат детерминирован."""
    w = np.array([0.9, 1.3, 0.7])
    p = px * w
    order = np.argsort(p.sum(1))
    c = p[order[((np.arange(k) + 0.5) / k * len(order)).astype(int)]]
    for _ in range(14):
        idx = ((p[:, None] - c[None]) ** 2).sum(2).argmin(1)
        for i in range(k):
            if (idx == i).any():
                c[i] = p[idx == i].mean(0)
    idx = ((p[:, None] - c[None]) ** 2).sum(2).argmin(1)
    return c / w, idx


def pixel_frame(img, metres, name):
    n = max(8, int(round(metres * TEXELS)))
    rgba = np.asarray(img, float) / 255
    # тёмные швы не тонут в среднем: среднее, сдвинутое к минимуму клетки
    big = np.asarray(img.resize((n * 8, n * 8), Image.LANCZOS), float).reshape(n, 8, n, 8, 4) / 255
    mean, low = big.mean((1, 3)), np.percentile(big, 15, axis=(1, 3))
    small = mean[..., :3] * 0.72 + low[..., :3] * 0.28
    base = rgba[..., :3].mean((0, 1))
    small = small + (base - small.mean((0, 1)))
    small = base + (small - base) * 1.35
    # рисунок пикселями: травинки, камешки, зерно — иначе ровные места выглядят замыленными
    rng = np.random.default_rng(sum(map(ord, name)))
    tone = (rng.random((n, n)) - 0.5) * 0.07
    k = kind(name)
    if k in ("grass", "dirt", "sand"):
        for _ in range(int(n * n * (0.09 if k == "grass" else 0.03))):
            x, y = rng.integers(0, n, 2)
            lift = rng.choice([0.17, -0.13])
            for j in range(rng.integers(2, 4) if k == "grass" else 1):
                tone[(y + j) % n, x] = lift * (1 - 0.3 * j)
    small = np.clip(small * (1 + tone[..., None] * (1.6 if k == "grass" else 1.0)), 0, 1)
    colors, idx = palette_of(small.reshape(-1, 3), COLORS)
    # тени холоднее, свет теплее — как в рисованной палитре
    lum = colors @ np.array([0.3, 0.59, 0.11])
    t = ((lum - lum.mean()) / (np.ptp(lum) + 1e-6))[:, None]
    colors = np.clip(colors * (1 + t * np.array([0.12, 0.05, -0.12])), 0, 1)
    rgb = colors[idx].reshape(n, n, 3)
    out = np.dstack([rgb, mean[..., 3]])
    frame = Image.fromarray((out * 255 + 0.5).astype(np.uint8), "RGBA")
    return frame.resize((PIXEL_FRAME, PIXEL_FRAME), Image.NEAREST)


def metres_per_key():
    with open(surfaces.CATALOG, encoding="utf-8") as f:
        catalog = json.load(f)
    sizes = {}
    for s in catalog.values():
        look = s.get("look") or {}
        size = look.get("size") or DEFAULT_SIZE
        for key, m in ((s.get("top"), size), (look.get("variant"), size), (s.get("side"), DEFAULT_SIZE)):
            if key:
                sizes.setdefault(key, m)
    return sizes


def main():
    with open(os.path.join(surfaces.OUT_DIR, "SurfaceArrayKeys.json"), encoding="utf-8") as f:
        keys = json.load(f)["keys"]
    sizes = metres_per_key()
    normals = Image.new("RGBA", (SIZE, SIZE * (len(keys) + 1)))
    pixels = Image.new("RGBA", (PIXEL_FRAME, PIXEL_FRAME * len(keys)))
    for i, key in enumerate(keys):
        img = surfaces.load_tile(surfaces.source_path(key), SIZE)
        name = key.split("/")[-1]
        height = np.asarray(img, float)[..., 3] / 255
        normals.paste(Image.fromarray(normal_frame(height, *RELIEF[kind(name)], seed=i + 1), "RGBA"), (0, i * SIZE))
        pixels.paste(pixel_frame(img, sizes.get(key, DEFAULT_SIZE), name), (0, i * PIXEL_FRAME))
    normals.paste(Image.fromarray(concrete(), "RGBA"), (0, len(keys) * SIZE))
    os.makedirs(OUT, exist_ok=True)
    normals.save(os.path.join(OUT, "SurfaceNormals.png"))
    pixels.save(os.path.join(OUT, "SurfacePixels.png"))
    print("packed", OUT, len(keys))
    if "--preview" in sys.argv:
        cell = 200
        sheet = Image.new("RGB", (cell * 7, cell * 3 * 3))
        for i in range(len(keys)):
            x, y = (i % 7) * cell, (i // 7) * cell * 3
            src = surfaces.load_tile(surfaces.source_path(keys[i]), SIZE)
            tiles = (src, normals.crop((0, i * SIZE, SIZE, (i + 1) * SIZE)),
                     pixels.crop((0, i * PIXEL_FRAME, PIXEL_FRAME, (i + 1) * PIXEL_FRAME)))
            for j, t in enumerate(tiles):
                sheet.paste(t.convert("RGB").resize((cell - 4, cell - 4), Image.NEAREST if j == 2 else Image.LANCZOS), (x, y + j * cell))
        path = os.path.join(surfaces.ROOT, "Temp", "VisualPresets")
        os.makedirs(path, exist_ok=True)
        sheet.save(os.path.join(path, "sheet.png"))


if __name__ == "__main__":
    main()
