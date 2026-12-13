"""Карта мира сверху с цветом высоты и отмывкой рельефа + изометрические виды формы каждой локации.
Читает манифест Configs/World/World.json и регионы VoxelLevels/World_*.json (как check_world_greybox).

    python Tools/Level/render_world_shapes.py [папка]      # по умолчанию Docs/WorldShapes

Пишет world_top.png и <регион>.png (вид с юго-запада, север — вверх-вправо).
"""
import json
import os
import sys

from PIL import Image, ImageDraw, ImageFont

sys.path.insert(0, os.path.dirname(__file__))
import check_world_greybox as cw  # noqa: E402

OUT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(cw.ROOT, "Docs", "WorldShapes")
TITLES = {"world": "Весь мир", "hub": "Хаб", "tutor": "Tutor", "river": "River", "oldcastle": "Old castle", "newcastle": "New castle",
          "cemetery": "Cemetery", "colliseum": "Colliseum", "church": "Church", "belltower": "Bell Tower"}
WATER = (150, 192, 226)
# цвет высоты: низина зеленоватая → холмы охра → вершины тёмно-бурые → снег
RAMP = [(0, (196, 214, 178)), (8, (220, 222, 182)), (14, (232, 218, 176)), (22, (214, 186, 140)),
        (30, (186, 150, 110)), (40, (150, 116, 90)), (50, (120, 98, 86)), (70, (236, 234, 230))]
COLORS = {"blue": (47, 111, 224), "lilac": (138, 85, 201), "red": (224, 65, 58), "yellow": (232, 184, 33),
          "green": (47, 166, 90), "orange": (240, 138, 36), "teal": (30, 160, 160)}


def hcol(h):
    for (a, ca), (b, cb) in zip(RAMP, RAMP[1:]):
        if h <= b:
            t = max(0.0, (h - a) / (b - a))
            return tuple(int(ca[i] + (cb[i] - ca[i]) * t) for i in range(3))
    return RAMP[-1][1]


def shade(c, k):
    return tuple(max(0, min(255, int(v * k))) for v in c)


def font(size, bold=False):
    try:
        return ImageFont.truetype("segoeuib.ttf" if bold else "segoeui.ttf", size)
    except OSError:
        return ImageFont.load_default()


def load_regions():
    manifest = json.load(open(os.path.join(cw.CONFIGS, "World", "World.json"), encoding="utf-8-sig"))
    regs = {}
    for reg in manifest["regions"]:
        off = cw.cell(reg["offset"])
        lvl = json.load(open(os.path.join(cw.CONFIGS, reg["level"] + ".json"), encoding="utf-8-sig"))
        surf, color = {}, {}
        for b in lvl["blocks"]:
            p = b.split(",")
            if p[3] == "D":
                continue
            x, y, z = int(p[0]) + off[0], int(p[1]) + off[1], int(p[2]) + off[2]
            s = y + cw.TOP.get(p[3], 1.0)
            if s > surf.get((x, z), -1):
                surf[(x, z)] = s
                color[(x, z)] = p[5] if len(p) > 5 and p[5] in COLORS else None
        objs = [dict(o, cell=cw.cell(o["cell"], off)) for o in lvl.get("objects", [])]
        regs[reg["id"]] = (surf, color, objs)
    return regs


def top_map(regs, path, S=2):
    surf = {}
    owner = {}
    for rid, (s, _, _) in regs.items():
        for c, h in s.items():
            if h > surf.get(c, -1):
                surf[c] = h
                owner[c] = rid
    xs = [c[0] for c in surf]
    zs = [c[1] for c in surf]
    x0, x1, z0, z1 = min(xs) - 12, max(xs) + 12, min(zs) - 12, max(zs) + 40
    img = Image.new("RGB", ((x1 - x0 + 1) * S, (z1 - z0 + 1) * S), WATER)
    d = ImageDraw.Draw(img)

    def px(x, z):
        return (x - x0) * S, (z1 - z) * S
    for (x, z), h in surf.items():
        # отмывка: свет с северо-запада
        dzx = h - surf.get((x - 1, z), 0)
        dzn = h - surf.get((x, z + 1), 0)
        k = 1.0 + max(-0.35, min(0.25, 0.05 * (dzx + dzn)))
        if surf.get((x + 1, z), 0) < h - 1.5 or surf.get((x, z - 1), 0) < h - 1.5:
            k *= 0.78                          # тень под обрывом на юго-восток
        X, Y = px(x, z)
        d.rectangle([X, Y, X + S - 1, Y + S - 1], fill=shade(hcol(h), k))
    # подписи регионов: по центру масс
    big, small = font(13 * S, True), font(8 * S)
    for rid, (s, _, objs) in regs.items():
        floor = [h for h in s.values()]
        cx = sum(c[0] for c in s) / len(s)
        cz = sum(c[1] for c in s) / len(s)
        lo, hi = int(min(floor)), int(max(floor))
        X, Y = px(cx, cz)
        name = TITLES.get(rid, rid)
        for dx, dy in ((-1, -1), (1, 1), (-1, 1), (1, -1)):
            d.text((X + dx * S, Y + dy * S), name, font=big, fill=(255, 255, 255), anchor="mm")
        d.text((X, Y), name, font=big, fill=(35, 35, 40), anchor="mm")
        d.text((X, Y + 11 * S), "y %d–%d" % (lo, hi - 3), font=small, fill=(35, 35, 40), anchor="mm")
        for o in objs:
            if o["kind"] == "Bonfire":
                bx, by = px(o["cell"][0], o["cell"][2])
                r = 3 * S
                d.polygon([(bx, by - r), (bx - r, by + r), (bx + r, by + r)], fill=(214, 72, 20), outline=(255, 255, 255))
            elif o["kind"] == "DrawBridge":
                bx, by = px(o["cell"][0], o["cell"][2])
                d.ellipse([bx - 5 * S, by - 5 * S, bx + 5 * S, by + 5 * S], outline=COLORS["red"], width=S)
    # легенда высот
    lx, ly = 20 * S, img.height - 26 * S
    d.text((lx, ly - 10 * S), "Высота пола (кубы). Север вверху. ▲ костры, ○ красные мосты", font=small, fill=(35, 35, 40))
    for i, h in enumerate(range(0, 72, 2)):
        d.rectangle([lx + i * 9 * S, ly, lx + (i + 1) * 9 * S, ly + 8 * S], fill=hcol(h))
        if h % 10 == 0:
            d.text((lx + i * 9 * S, ly + 9 * S), str(h), font=small, fill=(35, 35, 40))
    img.save(path)
    return img.size


def iso(rid, data, path, A=3, B=1.5, C=3.0):
    """Вид с юго-запада: экран вправо = юго-восток, вверх = северо-восток; столбики с двумя видимыми гранями."""
    surf, color, objs = data
    if not surf:
        return None
    pts = [((x - z) * A, -(x + z) * B - h * C) for (x, z), h in surf.items()]
    minu = min(p[0] for p in pts) - 40
    maxu = max(p[0] for p in pts) + 40
    minv = min(p[1] for p in pts) - 90
    maxv = max(p[1] for p in pts) + 50
    W, H = int(maxu - minu), int(maxv - minv)
    img = Image.new("RGB", (W, H), (214, 230, 242))
    d = ImageDraw.Draw(img)

    def P(x, z, y):
        return ((x - z) * A - minu, -(x + z) * B - y * C - minv)
    # вода на уровне 0
    for (x, z) in surf:
        pass
    order = sorted(surf.items(), key=lambda kv: -(kv[0][0] + kv[0][1]))   # дальние (северо-восток) первыми
    for (x, z), h in order:
        c = COLORS[color[(x, z)]] if color.get((x, z)) else hcol(h)
        # западная грань (−X): до соседа на западе
        hw = min(surf.get((x - 1, z), 0), h)
        if hw < h:
            d.polygon([P(x, z, h), P(x, z + 1, h), P(x, z + 1, hw), P(x, z, hw)], fill=shade(c, 0.72))
        # южная грань (−Z)
        hs = min(surf.get((x, z - 1), 0), h)
        if hs < h:
            d.polygon([P(x, z, h), P(x + 1, z, h), P(x + 1, z, hs), P(x, z, hs)], fill=shade(c, 0.86))
        d.polygon([P(x, z, h), P(x + 1, z, h), P(x + 1, z + 1, h), P(x, z + 1, h)], fill=c)
    for o in objs:
        x, y, z = o["cell"]
        X, Y = P(x + 0.5, z + 0.5, y)
        if o["kind"] == "Bonfire":
            d.polygon([(X, Y - 14), (X - 6, Y), (X + 6, Y)], fill=(214, 72, 20), outline=(255, 255, 255))
        elif o["kind"] == "PlayerSpawn":
            pass
    lo, hi = int(min(surf.values())), int(max(surf.values()))
    d.text((16, 12), TITLES.get(rid, rid), font=font(30, True), fill=(35, 35, 40))
    d.text((16, 50), "высота %d–%d (с бортиками) · вид с юго-запада, ▲ костры" % (lo, hi), font=font(16), fill=(80, 80, 88))
    img.save(path)
    return img.size


def main():
    os.makedirs(OUT, exist_ok=True)
    regs = load_regions()
    print("world_top", top_map(regs, os.path.join(OUT, "world_top.png")))
    allr = ({}, {}, [])
    for rid, (s, c, o) in regs.items():
        allr[0].update(s)
        allr[1].update(c)
        allr[2].extend(o)
    print("world_iso", iso("world", allr, os.path.join(OUT, "world_iso.png"), A=1.2, B=0.6, C=1.2))
    for rid, data in regs.items():
        print(rid, iso(rid, data, os.path.join(OUT, rid + ".png")))


if __name__ == "__main__":
    main()
