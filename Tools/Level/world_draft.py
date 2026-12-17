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

S, M, K, SH, C, D, ST = "меч", "кинжалы", "ключ", "шуангоу", "кадило", "дробовик", "палка"
G = lambda t: next((g["x"], g["z"]) for g in P.GATES if g["title"] == t)
L = lambda t, e="a": next(l[e] for l in P.LINKS if l["title"] == t)


def events():
    """(подпись, откуда, точка события, что есть у игрока) в порядке прохождения."""
    F, I, O = P.F, P.I, P.POI
    d = "дверь"
    k1, k3 = G("срезка: К1 → вход к боссу Tutor"), G("срезка: К3 → комната у мыса")
    spusk = [l for l in P.LINKS if l["kind"] == "climb"]
    down = [l for l in spusk if l["title"] == "спуск к воде тремя стенами"][0]
    return [
        ("меч и щит", O["старт"], I("М"), set()),
        ("ящики в Tutor", I("М"), (-107, 31), {S}),
        ("дверь-срезка К1", (-107, 31), k1, {S}),
        ("ящики у хаба", k1, (-35, 8), {S}),
        ("ящики к реке", (-35, 8), (-13, -32), {S}),
        ("дверь К3 у мыса", (-13, -32), k3, {S}),
        ("кинжалы", k3, I("К"), {S, d}),
        ("спуск в ущелье", I("К"), L("спуск 6 кубов", "b"), {S, M}),
        ("подъём на тропу", L("спуск 6 кубов", "b"), L("подъём 5 кубов", "b"), {M}),
        ("дорожка над обрывом", L("подъём 5 кубов", "b"), L("горизонтальная дорожка над обрывом", "b"), {M}),
        ("дверь К3 — конец реки", L("горизонтальная дорожка над обрывом", "b"), G("срезка: К3 → конец реки"), {M}),
        ("дверь хаб — конец реки", O["конец реки"], G("срезка: хаб → конец реки"), {M}),
        ("подъём в замок", F("К2"), L("подъём 4 куба", "b"), {M}),
        ("лифт хаб — К4", L("подъём 4 куба", "b"), L("лифт: хаб → К4"), {M}),
        ("дверь К4 — вершина", F("К4"), G("срезка: К4 → вершина замка"), {M}),
        ("ключ от кладбища", G("срезка: К4 → вершина замка"), I("кл"), {M, d}),
        ("ворота кладбища", F("К2"), G("дверь на ключ"), {K}),
        ("дверь 1 кладбища", F("К11"), G("срезка: К11 → средний двор"), {K}),
        ("дверь 2 кладбища", G("срезка: К11 → средний двор"), G("срезка: К11 → шуангоу"), {K}),
        ("шуангоу", G("срезка: К11 → шуангоу"), I("Ш"), {K, d}),
        ("кольца в верхний двор", I("Ш"), L("кольца в верхний двор", "b"), {SH}),
        ("кольца к К5", L("кольца в верхний двор", "b"), L("кольца к К5", "b"), {SH}),
        ("дверь 3 кладбища", F("К5"), G("срезка: К5 → К11 и хаб"), {SH}),
        ("подъём к Колизею", (-38, 92), L("подъём 8 кубов", "b"), {M}),
        ("палка", L("подъём 8 кубов", "b"), I("П"), {M}),
        ("дверь К6", I("П"), G("срезка: К6 → выход к плоту"), {M}),
        ("спуск к воде", down["a"], (-57, 71), {M}),
        ("плот к хабу", L("плот к хабу"), L("плот к хабу", "b"), {ST}),
        ("кольца к церкви", L("кольца к церкви"), L("кольца к церкви", "b"), {SH}),
        ("кадило", F("К7"), I("Кд"), {SH}),
        ("дверь К7", I("Кд"), G("срезка: К7 → дверь главного зала"), {SH}),
        ("терновник к Tutor", I("Кд"), (-145, 24), {C}),
        ("кольца к тайнику 1", L("кольца к тайнику 1"), O["тайник 1"], {SH}),
        ("плот к тайнику 2", L("плот к тайнику 2"), O["тайник 2"], {ST}),
        ("терновник к колокольне", F("К5"), (121, 78), {C}),
        ("дробовик", (121, 78), I("Д"), {C}),
        ("красный мост в хаб", F("К8"), (52, 26), {D}),
        ("кольца к старому замку", (140, 14), O["кольца замка"], {"босс"}),
        ("мост в Новый замок", O["конец моста"], F("К9"), {D}),
        ("дверь К9", F("К9"), G("ворота: К9 → двор"), set()),
        ("тронный зал", G("ворота: К9 → двор"), O["трон"], {d}),
        ("красный мост к тайнику 3", L("красный мост к тайнику 3"), O["тайник 3"], {D}),
        ("дверь трёх ключей", O["трон"], (212, 93), {"ключи"}),
        ("секретная дорожка", (212, 93), (198, 97), P.ALL),
        ("секретные кольца", (190, 101), (180, 107), P.ALL),
        ("секретный терновник", (180, 107), (173, 98), P.ALL),
        ("плот к секретному боссу", (173, 92), O["секретный босс"], P.ALL),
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
    for i, (name, a, b, have) in enumerate(ev):
        near = {k: v for k, v in bars.items() if math.dist((k[1] + P.X0, k[0] + P.Z0), b) > 9}
        d, r = P.route(a, b, have | {S}, near)
        if d is None:
            print("НЕТ ПУТИ", name)
            r = [P.snap(a), P.snap(b)]
        q = flood(r, walk)
        q[q <= NEAR] = 0        # вокруг пути блок забирает всё сразу, раньше пройденное не перехватывается
        zone[q < best], best = i, np.minimum(best, q)
    idx = nd.distance_transform_edt(zone < 0, return_distances=False, return_indices=True)
    zone = zone[tuple(idx)]
    return water, bridge, zone, best, ev


def picture(water, bridge, zone, ev, S_=4):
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
    pal = np.array([colorsys.hsv_to_rgb(h, 0.75, 0.95) for h in hues]) * 255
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
    big = Image.new("RGB", (im.width, im.height + 330), (28, 30, 36))
    big.paste(im)
    im, dr = big, ImageDraw.Draw(big)
    for i, e in enumerate(ev):
        x, y = 30 + i // 12 * 520, P.H * S_ + 24 + i % 12 * 25
        dr.rectangle((x, y - 9, x + 18, y + 9), fill=tuple(int(v) for v in pal[i]))
        dr.text((x + 28, y), "%d  %s" % (i + 1, e[0]), fill="white", font=f, anchor="lm")
    for i, e in enumerate(ev):
        x, y = (e[2][0] - P.X0) * S_, (P.Z1 - e[2][1]) * S_
        dr.ellipse((x - 16, y - 16, x + 16, y + 16), fill=(30, 30, 38), outline="white", width=2)
        dr.text((x, y), str(i + 1), fill="white", font=f, anchor="mm")
    return im


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    P.layout()
    P.raster()
    water, bridge, zone, best, ev = build()
    floor = ~np.isnan(P.hgt)
    lab, n = nd.label(bridge, np.ones((3, 3)))
    for k in range(1, n + 1):
        i, j = np.nonzero(lab == k)
        print("мост", k, "клеток", len(i), "центр", round(j.mean() + P.X0), round(i.mean() + P.Z0), "уровни", sorted(set(P.hgt[lab == k].astype(int))),
              {P.LOCS[q] for q in set(P.loc[lab == k])})
    for i, e in enumerate(ev):
        print(i + 1, e[0], int(((zone == i) & floor).sum()))
    picture(water, bridge, zone, ev).save(os.path.join(P.OUT, "draft.png"), optimize=True)


if __name__ == "__main__":
    main()
