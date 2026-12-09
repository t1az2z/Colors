"""Сводка сравнения вариантов среза перекрытий (Docs/Floors.html, плейтест FloorsPlaytest).

Берёт кадры Temp/FloorsShots/<метка> (место × угол × вариант), сжимает в JPG и пишет страницу
Temp/FloorsCompare/index.html: просмотр кадров с ползунком «до/после» и план места сверху — какие столбцы скрывает
каждый вариант (та же логика, что FloorCut.cs: перекрытие, связная крыша + к камере + расширение, круг — цилиндр вдоль линии игрок→камера, его след на плоскости среза).

    python Tools/Level/floors_compare_page.py v2
"""
import json
import math
import os
import sys
from collections import deque

from PIL import Image

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
LEVEL = os.path.join(ROOT, "Assets", "StreamingAssets", "Configs", "VoxelLevels", "FloorsTest.json")
CUT = json.load(open(os.path.join(ROOT, "Assets", "StreamingAssets", "Configs", "FloorCut.json"), encoding="utf-8"))
PITCH = math.radians(json.load(open(os.path.join(ROOT, "Assets", "StreamingAssets", "Configs", "Camera.json"), encoding="utf-8"))["pitch"])

# место: (имя, подпись, ноги игрока x, y, z, пол под ногами)
PLACES = [
    ("terraces", "Террасы (открыто)", 10.5, 3, 12.5, 3),
    ("bridge", "Тропа под мостом", 21.5, 1, 15.5, 1),
    ("cave", "Пещера под холмом", 40.5, 1, 10.5, 1),
    ("ruin", "Руина с крышей", 37.5, 1, 27.5, 1),
    ("tower_low", "Башня, низ", 48.5, 1, 26.5, 1),
    ("tower_high", "Башня, второй ярус", 48.5, 5, 26.5, 5),
    ("descent", "Крытый спуск", 27.5, 1.44, 11.5, 1),
]
VARIANTS = [("off", "Выкл."), ("circle", "(а) Круг"), ("circle_h1", "(а) Круг, срез на 1"), ("roof", "(б) Крыша"), ("roof_h1", "(б) Крыша, срез на 1")]
ANGLES = ["с юго-запада", "с северо-запада", "с северо-востока", "с юго-востока"]
WINDOW = 9


def load_columns():
    data = json.load(open(LEVEL, encoding="utf-8"))
    cols = {}
    for b in data["blocks"]:
        p = b.split(",")
        x, y, z, shape = int(p[0]), int(p[1]), int(p[2]), p[3]
        if shape == "D":
            continue
        top = y + (1.0 if shape in ("F", "T") else 0.5)
        cols.setdefault((x, z), []).append((y, top, shape == "F"))
    return cols


COLS = load_columns()


def overhang(c, floor, cut):
    lst = COLS.get(c)
    if not lst:
        return False
    above = any(y >= cut for y, _, _ in lst)
    filled = sum(1 for y, _, full in lst if floor <= y < cut and full)
    return above and filled < cut - floor


def body_columns(x, z, r):
    return [(cx, cz) for cx in range(math.floor(x - r), math.floor(x + r) + 1)
            for cz in range(math.floor(z - r), math.floor(z + r) + 1)]


def toward_camera(fx, fz):
    n = math.hypot(fx, fz)
    bx, bz = -fx / n, -fz / n
    return (int(math.copysign(1, bx)) if abs(bx) >= 0.38 else 0, int(math.copysign(1, bz)) if abs(bz) >= 0.38 else 0)


def roof(x, z, floor, cut, fwd):
    body = [c for c in body_columns(x, z, CUT["bodyRadius"]) if overhang(c, floor, cut)]
    seen = set(body)
    q = deque(body)
    while q and len(seen) < CUT["roofMaxColumns"]:
        cx, cz = q.popleft()
        for n in ((cx + 1, cz), (cx - 1, cz), (cx, cz + 1), (cx, cz - 1)):
            if n not in seen and overhang(n, floor, cut):
                seen.add(n)
                q.append(n)
    if not seen:
        return set()
    dx, dz = toward_camera(*fwd)
    for cx, cz in list(seen):
        for k in range(1, CUT["roofCameraReach"] + 1):
            seen.add((cx + dx * k, cz + dz * k))
    d = CUT["roofDilate"]
    return {(cx + i, cz + j) for cx, cz in seen for i in range(-d, d + 1) for j in range(-d, d + 1)}


def axis_distance(p, o, a):
    """Расстояние от точки до луча o + a·t, t ≥ 0 (как FloorCutAxisDistance в FloorCut.hlsl)."""
    v = [p[k] - o[k] for k in range(3)]
    t = max(0.0, sum(v[k] * a[k] for k in range(3)))
    return math.sqrt(sum((v[k] - a[k] * t) ** 2 for k in range(3)))


def circle(x, y, z, floor, cut, fwd):
    if not any(overhang(c, floor, cut) for c in body_columns(x, z, CUT["bodyRadius"])):
        return {}
    # ось цилиндра — от центра тела к камере (наклон Camera.json), на плоскости среза — эллипс, вытянутый к камере
    o = (x, y + 0.5, z)
    ax = (-fwd[0] * math.cos(PITCH), math.sin(PITCH), -fwd[1] * math.cos(PITCH))
    out = {}
    r, soft = CUT["radius"], CUT["softness"]
    reach = int(math.ceil((r + abs(cut - o[1])) / math.sin(PITCH))) + 2
    for i in range(math.floor(x) - reach, math.floor(x) + reach + 1):
        for j in range(math.floor(z) - reach, math.floor(z) + reach + 1):
            d = axis_distance((i + 0.5, cut, j + 0.5), o, ax)
            a = max(0.0, min(1.0, (r - d) / soft)) if soft > 1e-3 else (1.0 if d < r else 0.0)
            if a > 0:
                out[(i, j)] = round(a, 2)
    return out


def top_of(c):
    lst = COLS.get(c)
    return max(t for _, t, _ in lst) if lst else 0


def place_data(name, x, y, z, floor):
    x0, z0 = int(x) - WINDOW, int(z) - WINDOW
    size = WINDOW * 2 + 1
    tops = [[round(top_of((x0 + i, z0 + j)), 1) for i in range(size)] for j in range(size)]
    # пустота под перекрытием: столбец, где над полом игрока есть пустая клетка и сверху блок (пещера, мост)
    hollow = [[1 if overhang((x0 + i, z0 + j), floor, floor + 2) else 0 for i in range(size)] for j in range(size)]
    sets = []
    for a in range(4):
        yaw = math.radians(45 + 90 * a)
        fwd = (math.sin(yaw), math.cos(yaw))
        entry = {}
        for v, h in (("circle", 2), ("circle_h1", 1), ("roof", 2), ("roof_h1", 1)):
            cut = floor + h
            if v.startswith("circle"):
                cells = circle(x, y, z, floor, cut, fwd)
                entry[v] = [[c[0] - x0, c[1] - z0, w] for c, w in cells.items()]
            else:
                cells = roof(x, z, floor, cut, fwd)
                entry[v] = [[c[0] - x0, c[1] - z0, 1] for c in cells]
        sets.append(entry)
    return {"x0": x0, "z0": z0, "px": x - x0, "pz": z - z0, "floor": floor, "tops": tops, "hollow": hollow, "sets": sets}


def main():
    label = sys.argv[1] if len(sys.argv) > 1 else "v2"
    src = os.path.join(ROOT, "Temp", "FloorsShots", label)
    out = os.path.join(ROOT, "Temp", "FloorsCompare")
    os.makedirs(os.path.join(out, "shots"), exist_ok=True)
    for name, *_ in PLACES:
        for a in range(4):
            for v, _ in VARIANTS:
                im = Image.open(os.path.join(src, f"{name}_{a}_{v}.png")).convert("RGB").resize((960, 540), Image.LANCZOS)
                im.save(os.path.join(out, "shots", f"{name}_{a}_{v}.jpg"), quality=80, optimize=True)
    data = {
        "places": [{"id": n, "title": t, **place_data(n, x, y, z, f)} for n, t, x, y, z, f in PLACES],
        "variants": [{"id": v, "title": t} for v, t in VARIANTS],
        "angles": ANGLES,
        "cut": CUT,
    }
    page = open(os.path.join(os.path.dirname(__file__), "floors_compare_template.html"), encoding="utf-8").read()
    page = page.replace("/*DATA*/null", json.dumps(data, ensure_ascii=False, separators=(",", ":")))
    open(os.path.join(out, "index.html"), "w", encoding="utf-8", newline="\n").write(page)
    print(out)


if __name__ == "__main__":
    main()
