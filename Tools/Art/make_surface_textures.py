"""Текстуры поверхностей раскраски (Configs/Surfaces.json): заглушки и упаковка в массив текстур.

Каждый ключ вида из каталога (`top`/`side`/`look.variant`, например "Surfaces/grass_top") — картинка
Assets/Game/Art/Surfaces/<имя>.png или Assets/Game/Art/Textures/<имя>.png (настоящие текстуры): RGB — цвет, альфа — высота рельефа (по ней шейдер ColorsAction/Terrain
делает неровную границу между поверхностями). Все картинки складываются в одну полосу
Assets/Game/Resources/Surfaces/SurfaceArray.png (кадр под кадром), Unity импортирует её как Texture2DArray
(Editor/SurfaceArrayPostprocessor), порядок кадров — Resources/Surfaces/SurfaceArrayKeys.json.

    python Tools/Art/make_surface_textures.py          # нарисовать заглушки для ключей без картинки и упаковать
    python Tools/Art/make_surface_textures.py --force  # перерисовать все заглушки
    python Tools/Art/make_surface_textures.py --pack   # только упаковать (картинки положили руками)
    python Tools/Art/make_surface_textures.py --stats  # только средние цвета кадров (colors) в SurfaceArrayKeys.json

В SurfaceArrayKeys.json кроме порядка кадров — средний цвет каждого кадра (colors): по нему тест логики проверяет,
что раскрытые поверхности не сливаются с грейбоксом (SurfaceContrast, Reveal.json "contrast").

Настоящие текстуры: положить PNG в Art/Textures (бесшовные, высота в альфе; без альфы — высота = яркость),
указать имя в Surfaces.json и запустить с --pack. Кадр массива — PACK_SIZE (512), картинки подгоняются.
"""
import json
import os
import sys

import numpy as np
from PIL import Image

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
CATALOG = os.path.join(ROOT, "Assets", "StreamingAssets", "Configs", "Surfaces.json")
SOURCES = os.path.join(ROOT, "Assets", "Game", "Art", "Surfaces")
TEXTURES = os.path.join(ROOT, "Assets", "Game", "Art", "Textures")
OUT_DIR = os.path.join(ROOT, "Assets", "Game", "Resources", "Surfaces")
SIZE = 256       # заглушки
PACK_SIZE = 512  # кадр массива


# ---------------------------------------------------------------- шум (бесшовный)

def value_noise(rng, cells, size=SIZE):
    """Бесшовный value noise: случайная сетка cells×cells, кубическая интерполяция с переносом через край."""
    grid = rng.random((cells, cells))
    t = np.arange(size) * cells / size
    i0 = np.floor(t).astype(int)
    f = t - i0
    f = f * f * (3 - 2 * f)
    i1 = (i0 + 1) % cells
    i0 %= cells
    a = grid[np.ix_(i0, i0)]
    b = grid[np.ix_(i0, i1)]
    c = grid[np.ix_(i1, i0)]
    d = grid[np.ix_(i1, i1)]
    fy = f[:, None]
    fx = f[None, :]
    return (a * (1 - fx) + b * fx) * (1 - fy) + (c * (1 - fx) + d * fx) * fy


def fbm(rng, base=4, octaves=4, gain=0.5):
    total = np.zeros((SIZE, SIZE))
    amp, norm = 1.0, 0.0
    for o in range(octaves):
        total += value_noise(rng, base * 2 ** o) * amp
        norm += amp
        amp *= gain
    return total / norm


def voronoi(rng, count, size=SIZE):
    """Бесшовные ячейки: расстояние до ближайшей и второй точки, номер ячейки."""
    pts = rng.random((count, 2)) * size
    yy, xx = np.mgrid[0:size, 0:size].astype(float)
    d1 = np.full((size, size), 1e9)
    d2 = np.full((size, size), 1e9)
    idx = np.zeros((size, size), int)
    for k, (px, py) in enumerate(pts):
        dx = np.abs(xx - px)
        dy = np.abs(yy - py)
        dx = np.minimum(dx, size - dx)
        dy = np.minimum(dy, size - dy)
        d = np.sqrt(dx * dx + dy * dy)
        closer = d < d1
        d2 = np.where(closer, d1, np.minimum(d2, d))
        idx = np.where(closer, k, idx)
        d1 = np.where(closer, d, d1)
    return d1, d2, idx


def lerp_color(a, b, t):
    a = np.array(a, float)
    b = np.array(b, float)
    return a + (b - a) * t[..., None]


def hex_rgb(h):
    h = h.lstrip("#")
    return tuple(int(h[i:i + 2], 16) for i in (0, 2, 4))


def speckles(rng, count, radius, size=SIZE):
    """Маска кружков-крапинок (бесшовная)."""
    m = np.zeros((size, size))
    yy, xx = np.mgrid[0:size, 0:size].astype(float)
    for _ in range(count):
        px, py = rng.random(2) * size
        r = radius * (0.6 + 0.8 * rng.random())
        dx = np.abs(xx - px)
        dy = np.abs(yy - py)
        dx = np.minimum(dx, size - dx)
        dy = np.minimum(dy, size - dy)
        m = np.maximum(m, np.clip(1 - np.sqrt(dx * dx + dy * dy) / r, 0, 1))
    return m


def strata(rng, bands, wobble=0.04):
    """Горизонтальные слои (для боков): 0..1 по высоте с волной."""
    yy, xx = np.mgrid[0:SIZE, 0:SIZE].astype(float) / SIZE
    wave = (value_noise(rng, 4) - 0.5) * wobble * 2
    return ((yy + wave) * bands) % 1.0


# ---------------------------------------------------------------- заглушки

def grass_top(rng):
    n = fbm(rng, 3, 4)
    fine = fbm(rng, 16, 2)
    col = lerp_color(hex_rgb("#5E9A3F"), hex_rgb("#86BE57"), np.clip(n * 1.4 - 0.2, 0, 1))
    blades = speckles(rng, 260, 2.2)
    col = col * (0.9 + 0.2 * fine[..., None])
    col = col + (np.array(hex_rgb("#A6D46E")) - col) * (blades * 0.5)[..., None]
    height = np.clip(0.35 + 0.4 * n + 0.35 * blades, 0, 1)
    return col, height


def dirt_top(rng):
    n = fbm(rng, 4, 4)
    col = lerp_color(hex_rgb("#7A5A3E"), hex_rgb("#9A7652"), n)
    pebbles = speckles(rng, 70, 3.5)
    col = col + (np.array(hex_rgb("#B39A7A")) - col) * (pebbles * 0.6)[..., None]
    height = np.clip(0.25 + 0.3 * n + 0.45 * pebbles, 0, 1)
    return col, height


def dirt_side(rng):
    s = strata(rng, 4)
    n = fbm(rng, 4, 3)
    band = (np.floor(((np.mgrid[0:SIZE, 0:SIZE][0] / SIZE) + (value_noise(rng, 4) - 0.5) * 0.06) * 4) % 2)
    col = lerp_color(hex_rgb("#6E4F36"), hex_rgb("#8A6646"), np.clip(0.3 * band + 0.7 * n, 0, 1))
    line = np.clip(1 - np.abs(s - 0.5) * 12, 0, 1)
    col = col * (1 - 0.18 * line[..., None])
    pebbles = speckles(rng, 45, 3.0)
    col = col + (np.array(hex_rgb("#A58C6C")) - col) * (pebbles * 0.55)[..., None]
    height = np.clip(0.4 + 0.3 * n + 0.3 * pebbles - 0.3 * line, 0, 1)
    return col, height


def stone_top(rng):
    d1, d2, idx = voronoi(rng, 22)
    edge = np.clip((d2 - d1) / 6.0, 0, 1)
    shade = rng.random(22)[idx]
    n = fbm(rng, 8, 3)
    col = lerp_color(hex_rgb("#7D828A"), hex_rgb("#A3A8AF"), np.clip(0.6 * shade + 0.4 * n, 0, 1))
    col = col * (0.55 + 0.45 * edge[..., None])
    height = np.clip(edge * (0.6 + 0.4 * shade), 0, 1)
    return col, height


def stone_side(rng):
    yy, xx = np.mgrid[0:SIZE, 0:SIZE].astype(float)
    rows = 4
    rh = SIZE / rows
    row = np.floor(yy / rh)
    offset = (row % 2) * (SIZE / 4)
    bw = SIZE / 2
    bx = ((xx + offset) % bw) / bw
    by = (yy % rh) / rh
    gap = np.minimum(np.minimum(bx, 1 - bx) * bw, np.minimum(by, 1 - by) * rh)
    edge = np.clip(gap / 4.0, 0, 1)
    n = fbm(rng, 8, 3)
    shade = value_noise(rng, 8)
    col = lerp_color(hex_rgb("#6F747C"), hex_rgb("#959AA2"), np.clip(0.5 * shade + 0.5 * n, 0, 1))
    col = col * (0.55 + 0.45 * edge[..., None])
    height = np.clip(edge * (0.7 + 0.3 * n), 0, 1)
    return col, height


def sand_top(rng):
    yy, xx = np.mgrid[0:SIZE, 0:SIZE].astype(float) / SIZE
    warp = value_noise(rng, 3)
    ripple = 0.5 + 0.5 * np.sin((xx * 6 + yy * 2 + warp * 1.5) * 2 * np.pi)
    n = fbm(rng, 6, 3)
    col = lerp_color(hex_rgb("#CDB57E"), hex_rgb("#E6D3A0"), np.clip(0.45 * ripple + 0.55 * n, 0, 1))
    grains = speckles(rng, 120, 1.4)
    col = col * (1 - 0.12 * grains[..., None])
    height = np.clip(0.3 + 0.4 * ripple * n + 0.2 * n, 0, 1)
    return col, height


def sand_side(rng):
    s = strata(rng, 6, 0.03)
    n = fbm(rng, 6, 3)
    line = np.clip(1 - np.abs(s - 0.5) * 10, 0, 1)
    col = lerp_color(hex_rgb("#BFA46D"), hex_rgb("#D8C28C"), n)
    col = col * (1 - 0.12 * line[..., None])
    height = np.clip(0.4 + 0.4 * n - 0.2 * line, 0, 1)
    return col, height


def grey_stub(rng):
    n = fbm(rng, 4, 3)
    col = lerp_color((150, 150, 155), (185, 185, 190), n)
    return col, n


STUBS = {
    "grass_top": grass_top,
    "dirt_top": dirt_top,
    "dirt_side": dirt_side,
    "stone_top": stone_top,
    "stone_side": stone_side,
    "sand_top": sand_top,
    "sand_side": sand_side,
}


# ---------------------------------------------------------------- каталог и упаковка

def catalog_keys():
    with open(CATALOG, encoding="utf-8") as f:
        catalog = json.load(f)
    keys = []
    for sid, s in catalog.items():
        for key in (s.get("top"), s.get("side"), (s.get("look") or {}).get("variant")):
            if key and key not in keys:
                keys.append(key)
    return keys


def file_name(key):
    return key.split("/")[-1] + ".png"


def source_path(key):
    """Картинка ключа: настоящая текстура из Art/Textures важнее заглушки из Art/Surfaces."""
    real = os.path.join(TEXTURES, file_name(key))
    return real if os.path.exists(real) else os.path.join(SOURCES, file_name(key))


def write_stub(key):
    name = key.split("/")[-1]
    seed = sum(ord(c) * (i + 1) for i, c in enumerate(name))
    rng = np.random.default_rng(seed)
    col, height = STUBS.get(name, grey_stub)(rng)
    rgba = np.dstack([np.clip(col, 0, 255), np.clip(height, 0, 1) * 255]).astype(np.uint8)
    os.makedirs(SOURCES, exist_ok=True)
    path = os.path.join(SOURCES, file_name(key))
    Image.fromarray(rgba, "RGBA").save(path)
    print("stub", path)


def load_tile(path, size):
    img = Image.open(path)
    if img.mode != "RGBA":
        rgb = img.convert("RGB")
        height = rgb.convert("L")
        img = rgb.copy()
        img.putalpha(height)
    if img.size != (size, size):
        img = img.resize((size, size), Image.LANCZOS)
    return img


def pack(keys):
    paths = [source_path(k) for k in keys]
    missing = [p for p in paths if not os.path.exists(p)]
    if missing:
        raise SystemExit("нет картинок: " + ", ".join(missing))
    size = PACK_SIZE
    strip = Image.new("RGBA", (size, size * len(keys)))
    for i, p in enumerate(paths):
        strip.paste(load_tile(p, size), (0, i * size))
    os.makedirs(OUT_DIR, exist_ok=True)
    strip_path = os.path.join(OUT_DIR, "SurfaceArray.png")
    strip.save(strip_path)
    write_keys(keys, size, strip)
    print("packed", strip_path, f"{len(keys)} x {size}px")


def mean_colors(strip, count, size):
    """Средний цвет каждого кадра: среднее в линейном пространстве, записано hex в sRGB (для правила контраста
    раскрытых поверхностей с грейбоксом — SurfaceContrast в логике, тест SurfaceContrastTests)."""
    rgb = np.asarray(strip.convert("RGB"), dtype=np.float64) / 255.0
    lin = np.where(rgb <= 0.04045, rgb / 12.92, ((rgb + 0.055) / 1.055) ** 2.4)
    colors = []
    for i in range(count):
        m = lin[i * size:(i + 1) * size].reshape(-1, 3).mean(axis=0)
        s = np.where(m <= 0.0031308, m * 12.92, 1.055 * m ** (1 / 2.4) - 0.055)
        colors.append("#%02X%02X%02X" % tuple(int(round(v * 255)) for v in np.clip(s, 0, 1)))
    return colors


def write_keys(keys, size, strip):
    with open(os.path.join(OUT_DIR, "SurfaceArrayKeys.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump({"size": size, "keys": keys, "colors": mean_colors(strip, len(keys), size)}, f, ensure_ascii=False, indent=2)
        f.write("\n")


def stats():
    """Только средние цвета кадров уже упакованного массива (сам массив не перезаписывается)."""
    with open(os.path.join(OUT_DIR, "SurfaceArrayKeys.json"), encoding="utf-8") as f:
        data = json.load(f)
    strip = Image.open(os.path.join(OUT_DIR, "SurfaceArray.png"))
    write_keys(data["keys"], data["size"], strip)
    print("colors", len(data["keys"]))


def main():
    args = sys.argv[1:]
    if "--stats" in args:
        stats()
        return
    keys = catalog_keys()
    if "--pack" not in args:
        for key in keys:
            path = source_path(key)
            if path.startswith(TEXTURES):
                continue
            if "--force" in args or not os.path.exists(path):
                write_stub(key)
    pack(keys)


if __name__ == "__main__":
    main()
