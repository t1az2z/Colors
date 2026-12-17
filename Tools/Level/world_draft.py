"""Черновик мира поверх плана (world_plan.py): вода по рисунку автора, мосты над ней и блоки раскрытия визуала.

Блок раскрытия = путь игрока от предыдущей точки интереса (оружие, дверь-срезка, первое цветовое препятствие) до текущей
плюс всё, что к этому пути ближе всего. Картинка — Docs/WorldPlan/draft.png, данные — Docs/WorldPlan/draft.json.

    python Tools/Level/world_draft.py
"""
import json
import math
import os
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFont
from scipy import ndimage as nd

import world_plan as P

# русла по красным линиям автора (перенесены со скриншота карты: 2.655 точки на клетку)
RIVERS = [
    [(-173, 45), (-158, 22), (-144, 3), (-123, -7), (-95, -15)],
    [(-95, -13), (-74, -18), (-51, -18), (-33, -25), (-16, -32), (5, -47), (16, -66), (24, -81), (30, -104), (42, -150)],
    [(-95, -15), (-85, -23), (-78, -38), (-66, -52), (-55, -67), (-50, -82), (-42, -94), (-28, -106), (-8, -114), (18, -124), (44, -150)],
    [(-143, 7), (-144, -12), (-145, -30), (-152, -64), (-152, -91), (-145, -128), (-144, -146)],
    [(-236, -75), (-210, -72), (-187, -69), (-170, -62), (-152, -55)],
    [(-236, 70), (-200, 62), (-185, 52), (-173, 45)],
]
RIVER_W = 11
NEAR = 9         # клеток в сторону от пути, которые блок раскрытия забирает целиком
# вода под плотами, где русла рядом нет
PONDS = [(-164, -72, 22, 20), (-51, 56, 13, 12)]

def events():
    """Путь игрока отрезками: (подпись, вид, точка события, [(откуда, куда, что есть), ...]) в порядке прохождения.

    Раскрывают мир только двери, срезки, костры и подбор оружия. Блок события — путь к нему от прошлого события; последние
    отрезки с пометкой «вперёд» — участок за событием, на котором своих событий нет.
    """
    F, I, O = P.F, P.I, P.POI
    S, M, K, SH, C, D, ST, d = "меч", "кинжалы", "ключ", "шуангоу", "кадило", "дробовик", "палка", "дверь"
    G = lambda t: next((g["x"], g["z"]) for g in P.GATES if g["title"] == t)
    L = lambda t, e="a": next(l[e] for l in P.LINKS if l["title"] == t)
    d1, dm, dr, dh = (G("срезка: " + t) for t in ("К1 → вход к боссу Tutor", "К3 → комната у мыса", "К3 → конец реки", "хаб → конец реки"))
    d4, gate, c1, c2, c3 = G("срезка: К4 → вершина замка"), G("дверь на ключ"), G("срезка: К11 → средний двор"), \
        G("срезка: К11 → шуангоу"), G("срезка: К5 → К11 и хаб")
    d6, d7, d9 = G("срезка: К6 → выход к плоту"), G("срезка: К7 → дверь главного зала"), G("ворота: К9 → двор")
    castle = {S, M}
    cem = {S, M, K}
    chu = cem | {SH}
    late = chu | {C}
    last = late | {D}
    return [
        ("меч и щит", "оружие", I("М"), [(O["старт"], I("М"), set())]),
        ("костёр К1", "костёр", F("К1"), [(I("М"), F("К1"), set())]),
        ("срезка К1", "дверь", d1, [(F("К1"), O["перед боссом Tutor"], {S}), (O["перед боссом Tutor"], d1, {S})]),
        ("костёр К2, хаб", "костёр", F("К2"), [(O["перед боссом Tutor"], F("К2"), {S})]),
        ("костёр К3", "костёр", F("К3"), [(F("К2"), F("К3"), {S})]),
        ("срезка К3 у мыса", "дверь", dm, [(F("К3"), O["перед боссом реки"], {S}), (O["перед боссом реки"], dm, {S})]),
        ("кинжалы", "оружие", I("К"), [(O["перед боссом реки"], I("К"), {S})]),
        ("срезка К3 — конец реки", "дверь", dr, [(I("К"), O["конец реки"], castle), (O["конец реки"], dr, castle)]),
        ("срезка хаб — конец реки", "дверь", dh, [(O["конец реки"], dh, castle), (dh, F("К2"), castle | {d})]),
        ("костёр К4", "костёр", F("К4"), [(F("К2"), F("К4"), castle)]),
        ("срезка К4 — вершина", "дверь", d4, [(F("К4"), O["вершина замка"], castle), (O["вершина замка"], d4, castle)]),
        ("ворота кладбища", "дверь", gate, [(O["вершина замка"], I("кл"), castle), (F("К2"), gate, castle)]),
        ("костёр К11", "костёр", F("К11"), [(gate, F("К11"), cem)]),
        ("срезка К11 — средний двор", "дверь", c1, [(F("К11"), (8, 62), cem), ((8, 62), c1, cem)]),
        ("срезка К11 — шуангоу", "дверь", c2, [((8, 62), (21, 41), cem), ((21, 41), c2, cem)]),
        ("шуангоу", "оружие", I("Ш"), [((21, 41), I("Ш"), cem)]),
        ("костёр К5", "костёр", F("К5"), [(I("Ш"), F("К5"), chu)]),
        ("срезка К5 — ворота", "дверь", c3, [(F("К5"), (80, 56), chu), ((80, 56), c3, chu)]),
        ("костёр К6", "костёр", F("К6"), [((-30, 90), F("К6"), chu)]),
        ("палка", "оружие", I("П"), [(F("К6"), I("П"), chu)]),
        ("срезка К6, спуск к плоту", "дверь", d6, [(I("П"), O["выход Колизея"], chu), (O["выход Колизея"], d6, chu),
                                                  (O["выход Колизея"], F("К2"), {M, ST, S})]),
        ("костёр К7", "костёр", F("К7"), [(L("кольца к церкви"), F("К7"), chu)]),
        ("кадило", "оружие", I("Кд"), [(F("К7"), I("Кд"), chu), (I("Кд"), (-142, 26), late)]),
        ("срезка К7", "дверь", d7, [(I("Кд"), O["зал церкви"], late), (O["зал церкви"], d7, late)]),
        ("костёр К8", "костёр", F("К8"), [(F("К5"), F("К8"), late)]),
        ("костёр КБ, колокольня", "костёр", F("КБ колокольни"), [(F("К8"), F("КБ колокольни"), late)]),
        ("дробовик", "оружие", I("Д"), [(F("КБ колокольни"), I("Д"), late), (F("К8"), F("К2"), {D, S})]),
        ("костёр К9", "костёр", F("К9"), [(O["конец моста"], F("К9"), last)]),
        ("срезка К9", "дверь", d9, [(F("К9"), O["двор К9"], last), (O["двор К9"], d9, last)]),
        ("костёр К10", "костёр", F("К10"), [(O["двор К9"], F("К10"), last)]),
        ("дверь первого ключа", "дверь", (212, 93), [(F("К10"), O["трон"], last), (O["трон"], (214, 93), last)]),
        ("дверь третьего ключа", "дверь", (208, 94), [((208, 94), O["секретный босс"], P.ALL)]),
    ]


def stroke(lines, w):
    im = Image.new("L", (P.W * 4, P.H * 4))
    dr = ImageDraw.Draw(im)
    for ln in lines:
        c = [((x - P.X0) * 4, (z - P.Z0) * 4) for x, z in P.spline(ln)]
        dr.line(c, fill=255, width=w * 4, joint="curve")
    return np.array(im.resize((P.W, P.H), Image.BOX)) > 127


def flood(cells, walk):
    """Длина пути по полу от ближайшей клетки маршрута (стены обходятся)."""
    q = np.full((P.H, P.W), 1e9)
    on = np.zeros((P.H, P.W), bool)
    for c in cells:
        on[c] = True
    plus, full = nd.generate_binary_structure(2, 1), np.ones((3, 3), bool)
    for k in range(90):
        q[on & (q > 1e8)] = k
        on = nd.binary_dilation(on, full if k % 2 else plus) & walk
    return q


def build():
    """Возвращает (вода, мосты, номер блока по клеткам, события)."""
    floor = ~np.isnan(P.hgt)
    raft = [[l["a"], *l["via"], l["b"]] for l in P.LINKS if l["kind"] == "raft" and l["title"] != "плот через горное озеро"]
    river = stroke(RIVERS, RIVER_W)
    water = river | stroke(raft, 9)
    for x, z, rx, rz in PONDS:
        water |= np.hypot((P.gx - x) / rx, (P.gz - z) / rz) < 1
    for x, z, rx, rz in P.LAKES:
        water |= np.hypot((P.gx - x) / rx, (P.gz - z) / rz) < 1
    disk = np.hypot(*np.mgrid[-5:6, -5:6]) <= 5.3
    bridge = river & floor & ~nd.binary_opening(floor, disk)     # мост — узкий проход над водой, край комнаты просто суша
    water &= ~floor
    bars = P.barrier_cells()
    ev, dist = events(), None
    zone = np.full((P.H, P.W), -1)
    best = np.full((P.H, P.W), 1e9)
    walk = floor & ~P.walls
    routes = []
    for i, (name, kind, at, segs) in enumerate(ev):
        way = []
        for a, b, have in segs:
            near = bars if b != at else {k: v for k, v in bars.items() if math.dist((k[1] + P.X0, k[0] + P.Z0), at) > 9}
            d, r = P.route(a, b, have, near)
            if d is None:
                print("НЕТ ПУТИ", name, a, b)
                continue
            way.append(r)
        routes.append(way)
        cells = [c for r in way for c in r]
        # комната раскрывается целиком первым событием, чей путь через неё идёт; большие острова со стенами — по пути
        for n in {P.sid[c] for c in cells}:
            if P.SHAPES[n]["t"] in ("blob", "rect") and sum(P.sid[c] == n for c in cells) > 5:
                m = (P.sid == n) & (best > 0)
                zone[m], best[m] = i, 0
        q = flood(cells, walk)
        q[q <= NEAR] = 0.5
        zone[q < best], best = np.where(q < best, i, zone)[q < best], np.minimum(best, q)
    # острова, через которые путь не идёт (тайники), остаются закрытыми
    lab, _ = nd.label(floor, np.ones((3, 3)))
    for k in set(lab[(zone < 0) & walk]):
        if (zone[lab == k] < 0).mean() > 0.9:
            zone[lab == k] = -2
    idx = nd.distance_transform_edt(zone == -1, return_distances=False, return_indices=True)
    zone = zone[tuple(idx)]
    return water, bridge, zone, routes, ev


def picture(water, bridge, zone, routes, ev, S_=4):
    up = lambda m: np.kron(m[::-1], np.ones((S_, S_), m.dtype))
    img = np.array(P.draw(S_)).astype(float)
    floor = up(~np.isnan(P.hgt))
    w = nd.gaussian_filter(up(water).astype(float), S_ * 0.7) > 0.5
    rng = np.random.default_rng(4)
    tex = nd.gaussian_filter(rng.standard_normal(floor.shape), S_ * 1.1)
    tex /= tex.std()
    land = ~floor & ~w
    img[land] = np.array([128, 152, 104]) + tex[land][:, None] * 9
    img[w & ~floor] = np.array([70, 170, 196]) + tex[w & ~floor][:, None] * 4
    z = up(zone)
    hues = [(i * 0.381966) % 1 for i in range(len(ev))]
    import colorsys
    z = np.where(z < 0, len(ev), z)
    hues.append(0)
    pal = np.array([colorsys.hsv_to_rgb(h, 0.75, 0.95) for h in hues]) * 255
    pal[-1] = 205
    img[floor] = img[floor] * 0.58 + pal[z[floor]] * 0.42
    edge = np.zeros_like(floor)
    edge[:, 1:] |= z[:, 1:] != z[:, :-1]
    edge[1:] |= z[1:] != z[:-1]
    img[nd.binary_dilation(edge) & floor] = 255
    b = up(bridge)
    stripe = (np.indices(b.shape).sum(0) // S_) % 3 == 0
    img[b & stripe] = np.array([96, 62, 40])
    im = Image.fromarray(np.clip(img, 0, 255).astype(np.uint8))
    dr = ImageDraw.Draw(im)
    f = ImageFont.truetype("arialbd.ttf", 22)
    for way in routes:
        for r in way:
            pts = [((c[1] + 0.5) * S_, (P.H - c[0] - 0.5) * S_) for c in r]
            pts = [tuple(v) for v in nd.uniform_filter1d(np.array(pts), 9, axis=0, mode="nearest")]
            dr.line(pts, fill=(250, 250, 250), width=7, joint="curve")
            dr.line(pts, fill=(190, 30, 40), width=4, joint="curve")
            for k in range(22, len(pts) - 2, 36):
                (xa, ya), (xb, yb) = pts[k - 4], pts[k]
                n = math.hypot(xb - xa, yb - ya) or 1
                ux, uy = (xb - xa) / n, (yb - ya) / n
                dr.polygon([(xb + ux * 9, yb + uy * 9), (xb - uy * 8, yb + ux * 8), (xb + uy * 8, yb - ux * 8)], fill=(190, 30, 40), outline="white")
    for i, e in enumerate(ev):
        x, y = (e[2][0] - P.X0) * S_, (P.Z1 - e[2][1]) * S_
        dr.ellipse((x - 16, y - 16, x + 16, y + 16), fill={"костёр": (214, 96, 20), "оружие": (30, 90, 190)}.get(e[1], (30, 30, 38)), outline="white", width=2)
        dr.text((x, y), str(i + 1), fill="white", font=f, anchor="mm")
    big = Image.new("RGB", (im.width, im.height + 240), (28, 30, 36))
    big.paste(im)
    im, dr = big, ImageDraw.Draw(big)
    for i, e in enumerate(ev):
        x, y = 30 + i // 8 * 520, P.H * S_ + 24 + i % 8 * 26
        dr.rectangle((x, y - 9, x + 18, y + 9), fill=tuple(int(v) for v in pal[i]))
        dr.text((x + 28, y), "%d  %s" % (i + 1, e[0]), fill="white", font=f, anchor="lm")
    return im


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    P.layout()
    P.raster()
    water, bridge, zone, routes, ev = build()
    floor = ~np.isnan(P.hgt)
    lab, n = nd.label(bridge, np.ones((3, 3)))
    for k in range(1, n + 1):
        i, j = np.nonzero(lab == k)
        print("мост", k, "клеток", len(i), "центр", round(j.mean() + P.X0), round(i.mean() + P.Z0), "уровни", sorted(set(P.hgt[lab == k].astype(int))),
              {P.LOCS[q] for q in set(P.loc[lab == k])})
    for i, e in enumerate(ev):
        print(i + 1, e[0], int(((zone == i) & floor).sum()))
    picture(water, bridge, zone, routes, ev).save(os.path.join(P.OUT, "draft.png"), optimize=True)


if __name__ == "__main__":
    main()
