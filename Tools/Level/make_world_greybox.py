"""Драфт всего мира по карте автора: 9 регионов + манифест мира.

Раскладка — world_plan.py (Docs/WorldPlan.html), вода, путь игрока и зоны раскрытия — world_draft.py.
Здесь план превращается в уровень: ступени по 0.25, бортики, преграды, срезки, мосты, дорожки кинжалов, лес и горы вокруг
проходов, море по краям, раскраска, реквизит, зоны.

Пишет:
  Assets/StreamingAssets/Configs/VoxelLevels/World_<Регион>.json  — карты регионов (формат 7), каждая в своих координатах;
  Assets/StreamingAssets/Configs/World/World.json                  — манифест: сдвиг каждого региона в мировых клетках;
  Docs/WorldPlan/built.png                                         — собранный мир сверху.

x — восток, z — север; высота h — уровень пола (верхний блок y = h − 1). Вода в игре — плоскость у дна мира (y 0): всё, что
не блок, — вода, падение в неё смертельно. После ручной правки регионов в редакторе генератор не запускать: он их перепишет.

    python Tools/Level/make_world_greybox.py && python Tools/Level/check_world_greybox.py
"""
import json
import math
import os
import subprocess
import sys

import numpy as np
from PIL import Image
from scipy import ndimage as nd

import world_draft as W
import world_plan as P

ROOT = P.ROOT
LEVELS = os.path.join(ROOT, "Assets", "StreamingAssets", "Configs", "VoxelLevels")
WORLD = os.path.join(ROOT, "Assets", "StreamingAssets", "Configs", "World", "World.json")
REGIONS = {"hub": "Hub", "tutor": "Tutor", "river": "River", "oldcastle": "OldCastle", "newcastle": "NewCastle",
           "cemetery": "Cemetery", "colliseum": "Colliseum", "church": "Church", "belltower": "BellTower"}
START = "tutor"
STONE = {"oldcastle", "newcastle", "cemetery", "colliseum", "church", "belltower"}     # каменные бортики, остальное — природа
YAW = {(0, 1): 0, (1, 0): 90, (0, -1): 180, (-1, 0): 270}        # сторона лица двери
FACE = {(0, 1): 0, (1, 0): 1, (0, -1): 2, (-1, 0): 3}            # грань стены для дорожки кинжалов
SOLID_RIM = 2      # бортик выше пола: прыжок 1.5
OPEN_R = 9         # вокруг проёмов без бортика на столько клеток нет леса — только вода
FOREST_NEAR = 12   # до стольких клеток от площадки лес сомкнутый (шаг 2), дальше шаг 3
FOREST_HIDE = 3    # столько клеток пола у края лес может заслонить от камеры
rnd = np.random.default_rng(11)

P.layout()
P.raster()
H = P.hgt                    # уровень пола, nan — не пол
walls = P.walls.copy()
for s in P.DECOR:            # склепы и башни внутри площадок — стены
    if s.get("t") != "wall":
        a = math.radians(s["rot"])
        dx, dz = P.gx - s["x"], P.gz - s["z"]
        walls |= (np.abs(dx * math.cos(a) + dz * math.sin(a)) <= s["w"] / 2) & \
                 (np.abs(-dx * math.sin(a) + dz * math.cos(a)) <= s["d"] / 2) & ~np.isnan(H)
water, bridge, zone, routes, events = W.build()
pinned = np.zeros_like(walls)
opening = np.zeros_like(walls)     # проёмы: бортика нет
void = np.zeros_like(walls)        # здесь не растёт лес
objects, points, climbs, pillars = [], [], [], []
report = []


def ij(x, z):
    return int(round(z)) - P.Z0, int(round(x)) - P.X0


def box(x0, x1, z0, z1):
    return (P.gx >= x0) & (P.gx <= x1) & (P.gz >= z0) & (P.gz <= z1)


def floor_at(x, z):
    i, j = ij(x, z)
    return 0 <= i < P.H and 0 <= j < P.W and not np.isnan(H[i, j]) and not walls[i, j]


def near_floor(p, edge=2):
    """Ближайшая клетка пола, от которой до края не меньше edge клеток."""
    ok = nd.distance_transform_edt(~np.isnan(H) & ~walls) >= edge
    d = np.hypot(P.gx - p[0], P.gz - p[1])
    i, j = np.unravel_index(np.where(ok, d, 1e9).argmin(), d.shape)
    return j + P.X0, i + P.Z0


def capsule(a, b, r):
    ax, az, bx, bz = *a, *b
    vx, vz = bx - ax, bz - az
    t = np.clip(((P.gx - ax) * vx + (P.gz - az) * vz) / max(1e-6, vx * vx + vz * vz), 0, 1)
    return np.hypot(P.gx - ax - t * vx, P.gz - az - t * vz) <= r


def flat(x, z, r=2.3, h=None):
    """Ровная площадка с целым уровнем под объектом."""
    i, j = ij(x, z)
    h = max(1, round(H[i, j])) if h is None else h      # ниже 1 — вода
    m = (np.hypot(P.gx - x, P.gz - z) <= r) & ~np.isnan(H) & ~walls & (np.abs(H - h) <= 1.5)
    H[m], pinned[m] = h, True
    return int(h)


def set_floor(m, h, loc):
    H[m], walls[m], pinned[m], P.loc[m] = h, False, True, P.LOCS.index(loc)


def obj(kind, x, z, y=None, **kw):
    o = {"kind": kind, "cell": (int(x), int(H[ij(x, z)] if y is None else y), int(z))}
    o.update({k: v for k, v in kw.items() if v is not None})
    objects.append(o)
    return o


# --- переходы ---------------------------------------------------------------------------------------------------------
def red_bridges():
    """Разводной мост: пролёт 8 клеток, 3 ряда; обе стороны на одном уровне."""
    for lane, gap, shores, anchor, yaw, h, locs in (
            (None, box(151, 158, -28, -4), (box(144, 150, -18, -14), box(159, 163, -18, -14)), (159, -17), 0, 22, ("oldcastle", "newcastle")),
            (None, box(85, 92, 24, 43), (box(78, 84, 31, 35), box(93, 97, 31, 35)), (93, 32), 0, 24, ("belltower", "belltower")),
            (None, box(98, 126, 91, 98), (box(109, 113, 85, 90), box(109, 113, 99, 103)), (112, 99), 270, 24, ("cemetery", "cemetery"))):
        H[gap], walls[gap] = np.nan, False
        for m, l in zip(shores, locs):
            set_floor(m, h, l)
        x, z = anchor
        deck = box(x - 9, x, z, z + 2) if yaw == 0 else box(x - 2, x, z - 9, z)
        void[:] |= nd.binary_dilation(deck, iterations=OPEN_R) & np.isnan(H)
        opening[:] |= deck
        objects.append({"kind": "DrawBridge", "cell": (x, h, z), "yaw": yaw or None, "height": 4})


def climb_wall(a, b):
    """Дорожка кинжалов вверх-вниз: стена поперёк главной оси, у подножия — ровный пол."""
    pa, pb = P.snap(a), P.snap(b)
    if H[pa] < H[pb]:
        a, b, pa, pb = b, a, pb, pa
    hi, lo = round(H[pa]), round(H[pb])
    dx, dz = b[0] - a[0], b[1] - a[1]
    d = (int(np.sign(dx)), 0) if abs(dx) >= abs(dz) else (0, int(np.sign(dz)))
    x, z = pa[1] + P.X0, pa[0] + P.Z0
    n = 0
    while floor_at(x + d[0], z + d[1]) and abs(H[ij(x + d[0], z + d[1])] - hi) < 0.6:
        x, z, n = x + d[0], z + d[1], n + 1
        assert n < 40, (a, b)
    side = (abs(d[1]), abs(d[0]))
    for k in range(-3, 4):
        for s in range(1, 30):     # от стены до нижней площадки — пол внизу
            cx, cz = x + d[0] * s + side[0] * k, z + d[1] * s + side[1] * k
            i, j = ij(cx, cz)
            if not np.isnan(H[i, j]) and abs(H[i, j] - lo) < 0.6 and s > 3:
                break
            H[i, j], walls[i, j], pinned[i, j], P.loc[i, j] = lo, False, True, P.loc[pb]
        i, j = ij(x + side[0] * k, z + side[1] * k)
        H[i, j], walls[i, j], pinned[i, j], P.loc[i, j] = hi, False, True, P.loc[pa]
    climbs.append({"face": FACE[d], "cells": [(x, y, z) for y in range(lo, hi)]})
    report.append(f"дорожка {lo}→{hi} у ({x}, {z})")


def beaches():
    """Песок у воды: последние клетки к руслу сходят до 0.5, бортика и леса со стороны воды нет — упавший не заперт."""
    dw = nd.distance_transform_edt(~water)
    for n in P.BEACHES:
        m = (P.sid == n) & ~np.isnan(H) & ~walls & (H <= 1.01)
        free = m & ~pinned
        for far, h in ((5, 1), (3.2, 0.75), (1.8, 0.5)) if n == P.BEACHES[0] else ((5, 1), (1.8, 0.75)):     # причал ровнее
            H[free & (dw <= far)] = h
        pinned[:] |= free & (dw <= 5)
        bridge[m] = False            # конец причала над руслом — песок, а не мост
        side = nd.binary_dilation(m & (dw <= 3.2), np.ones((3, 3), bool), iterations=2) & np.isnan(H) & (dw <= 2.5)
        opening[:] |= side
        void[:] |= nd.binary_dilation(side, iterations=OPEN_R) & np.isnan(H)


def traverse(a, b):
    """Горизонтальная дорожка над обрывом вдоль стены к северу от неё."""
    best = None
    sx = 1 if b[0] > a[0] else -1
    h = round(H[P.snap(a)])
    for z in range(int(min(a[1], b[1])) - 1, int(max(a[1], b[1])) + 2):
        xs = [x for x in range(int(min(a[0], b[0])) - 4, int(max(a[0], b[0])) + 5)]
        gap = [x for x in xs if not floor_at(x, z)]
        if gap and gap == list(range(gap[0], gap[-1] + 1)) and gap[0] > xs[0] and gap[-1] < xs[-1]:
            if best is None or len(gap) < len(best[1]):
                best = (z, gap)
    z, gap = best
    if sx < 0:
        gap = gap[::-1]
    for x in gap:
        i, j = ij(x, z + 1)
        H[i, j], walls[i, j] = h + 3, True
        P.loc[i, j] = P.loc[P.snap(a)]
    for x in (gap[0] - sx, gap[-1] + sx):
        flat(x, z, 1.6, h)
    lane = box(min(gap), max(gap), z, z)
    opening[:] |= box(min(gap) - 1, max(gap) + 1, z, z)
    void[:] |= nd.binary_dilation(lane, iterations=OPEN_R) & np.isnan(H)
    climbs.append({"face": 2, "cells": [(x, h, z + 1) for x in gap]})
    report.append(f"горизонтальная дорожка: {len(gap)} клеток на высоте {h} у ({gap[0]}, {z})")


def point_links():
    action = {"rings": "GrappleAnchor", "raft": "Raft", "lift": "Lift"}
    for l in P.LINKS:
        if l["kind"] not in action:
            continue
        a, b = near_floor(l["a"]), near_floor(l["b"])
        ha, hb = flat(*a), flat(*b)
        if l["kind"] != "lift":
            way = [a, *l["via"], b]
            for p, q in zip(way, way[1:]):
                opening[:] |= capsule(p, q, 1.5 if l["kind"] == "raft" and max(ha, hb) <= 1 else 2.5)
                void[:] |= capsule(p, q, OPEN_R) & np.isnan(H)
        if l["kind"] == "rings":
            n = math.dist(a, b)
            ux, uz = (b[0] - a[0]) / n, (b[1] - a[1]) / n
            for k, t in enumerate((0.36, 0.64)):
                s = 3 if k else -3
                pillars.append((round(a[0] + ux * n * t - uz * s), round(a[1] + uz * n * t + ux * s), max(ha, hb) + 3))
        points.append((action[l["kind"]], (a[0], ha, a[1]), (b[0], hb, b[1]), l["item"] != "босс"))


# --- преграды ----------------------------------------------------------------------------------------------------------
OPENER = {"срезка: К1 → вход к боссу Tutor": (-87, 10), "срезка: К3 → комната у мыса": (-72, -70), "срезка: К3 → конец реки": (-62, -30),
          "срезка: хаб → конец реки": (-62, -30), "срезка: К7 → дверь главного зала": (-174, 6), "срезка: К4 → вершина замка": (92, 8),
          "срезка: К11 → средний двор": (8, 62), "срезка: К11 → шуангоу": (24, 40), "срезка: К5 → К11 и хаб": (84, 56),
          "срезка: К6 → выход к плоту": (-104, 101), "ворота: К9 → двор": (206, -20)}


def span(x, z, d):
    """Сколько клеток пола подряд через точку вдоль оси d: список клеток."""
    out = [(x, z)]
    for s in (1, -1):
        k = 1
        while floor_at(x + d[0] * s * k, z + d[1] * s * k) and k < 25 and \
                abs(H[ij(x + d[0] * s * k, z + d[1] * s * k)] - H[ij(x + d[0] * s * (k - 1), z + d[1] * s * (k - 1))]) <= 1.01:
            out.append((x + d[0] * s * k, z + d[1] * s * k))
            k += 1
    return sorted(out)


def gate_line(x, z, ang, most=6):
    """Клетки преграды поперёк прохода (по самой узкой оси) и ось; лишняя ширина застраивается стеной."""
    x, z = near_floor((x, z), 1)
    a = math.radians(ang)
    pref = (1, 0) if abs(math.cos(a)) >= abs(math.sin(a)) else (0, 1)
    d = min(((1, 0), (0, 1)), key=lambda q: len(span(x, z, q)) + (0 if q == pref else 3))
    line = span(x, z, d)
    h = round(H[ij(x, z)])
    n = (d[1], d[0])
    for cx, cz in line:
        for k in (-1, 0, 1):
            if floor_at(cx + n[0] * k, cz + n[1] * k):
                i, j = ij(cx + n[0] * k, cz + n[1] * k)
                H[i, j], pinned[i, j] = h, True
    c = line.index((x, z))
    i0 = min(max(0, c - most // 2), max(0, len(line) - most))
    door = line[i0:i0 + most]
    for q in line:
        if q not in door:
            H[ij(*q)], walls[ij(*q)] = h + 4, True
    for (cx, cz), k in ((line[0], -1), (line[-1], 1)):     # рядом уступ: стена заходит на него, чтобы по склону преграду не обойти
        for n in (1, 2, 3):
            q = (cx + d[0] * k * n, cz + d[1] * k * n)
            if not floor_at(*q):
                break
            H[ij(*q)], walls[ij(*q)] = max(h + 4, math.ceil(H[ij(*q)]) + 2), True
    return door, d, h


def gates():
    for g in P.GATES:
        t = g["title"]
        if g["item"] == "ключи":
            for k, x in enumerate((212, 210, 208)):
                door, d, h = gate_line(x, 93.2 + k * 0.4, 90)
                for q in door:
                    obj("KeyDoor", *q, y=h, height=3, tag=f"тайник {k + 1}")
            continue
        door, d, h = gate_line(g["x"], g["z"], g["ang"])
        if g["item"] == "меч" and len(door) % 2:
            q = door.pop()
            H[ij(*q)], walls[ij(*q)] = h + 4, True
        report.append(f"{t}: {len(door)} клеток по оси {'x' if d[0] else 'z'} на высоте {h}")
        if g["item"] == "меч":
            for q in (door[::2] if d[0] else door[1::2]):
                obj("CrateStack", *q, y=h, height=2, yaw=None if d[0] else 90)
        elif g["item"] == "кадило":
            for q in door:
                obj("Barrier", *q, y=h, color="orange", height=3)
        elif g["item"] == "ключ":
            for q in door:
                obj("KeyDoor", *q, y=h, height=3, tag="кладбище")
        else:
            o = OPENER[t]
            s = 1 if (o[0] - g["x"]) * d[1] + (o[1] - g["z"]) * d[0] > 0 else -1
            for q in door:
                obj("ShortcutDoor", *q, y=h, height=3, yaw=YAW[(d[1] * s, d[0] * s)] or None)


def standing():
    for k, (x, z, name) in P.FIRES.items():
        x, z = near_floor((x, z), 3)
        flat(x, z, 3.2)
        obj("Bonfire", x, z, height=2, beforeBoss=True if k == "КБ колокольни" else None, tag=k)
    weapon = {"М": "sword", "Щ": "shield", "К": "daggers", "Ш": "shuanggou", "П": "stick", "Кд": "censer", "Д": "shotgun"}
    for x, z, k, name in P.ITEMS:
        x, z = near_floor((x, z), 3)
        flat(x, z)
        if k == "кл":
            obj("Item", x, z, item="key", height=1, key="кладбище")
        else:
            obj("WeaponPedestal", x, z, item=weapon[k], height=2)
    for k in (1, 2, 3):
        x, z = near_floor(P.POI[f"тайник {k}"], 3)
        flat(x, z)
        obj("Item", x, z, item="key", height=1, key=f"тайник {k}")
    for (x, z), key in (((-60, 9), "gbBoss"), ((-118, -76), "gbBoss"), ((46, 47), "gbBoss"), ((-172, 4), "gbBoss"), ((236, 74), "gbBoss"),
                        ((190, 46), "gbSecretBoss"), ((14, -2), "gbAlchemist"), ((56, 8), "gbSmith"), ((-84, 124), "gbMerchant")):
        x, z = near_floor((x, z), 2)
        flat(x, z, 1.5)
        obj("Hint", x, z, item=key, height=2)


def linked():
    """Соседние клетки одного склона: (сдвиг, маска). Обрывы и уступы (больше блока) склоном не считаются."""
    ok = ~np.isnan(H) & ~walls
    h = np.where(ok, H, 0.0)
    for s in ((0, 1), (0, -1), (1, 0), (-1, 0)):
        gap = np.abs(np.roll(h, s, (0, 1)) - h)
        near = pinned | np.roll(pinned, s, (0, 1))
        yield s, ok & np.roll(ok, s, (0, 1)) & ((gap <= 1.01) | near & (gap <= 1.8))


def corners(links):
    """Переходы наискосок: клетка связана, если связаны оба угла. С ними склоны скругляются, а не выходят пирамидами."""
    m = {s: q for s, q in links}
    for a in ((0, 1), (0, -1)):
        for b in ((1, 0), (-1, 0)):
            yield (b[0], a[1]), m[a] & np.roll(m[b], a, (0, 1)) & m[b] & np.roll(m[a], b, (0, 1))


def spread(h, links, sign):
    """Самая высокая (sign 1) или низкая (−1) поверхность с шагом не больше 0.25, прижатая к h."""
    h = h * sign
    links = [(s, m, 0.25) for s, m in links] + [(s, m, 0.34) for s, m in corners(links)]
    for _ in range(400):
        new = h
        for s, m, step in links:
            new = np.where(m, np.minimum(new, np.roll(h, s, (0, 1)) + step), new)
        if (new == h).all():
            break
        h = new
    return h * sign


def relax():
    """Склоны не круче 0.25 на клетку: по ним игрок идёт, не прыгая. Крутой подъём забирает часть площадок сверху и снизу."""
    ok = ~np.isnan(H) & ~walls
    links = list(linked())
    h = np.where(ok, H, 0.0)
    h = (spread(h, links, 1) + spread(h, links, -1)) / 2
    top = spread(np.where(pinned & ok, H, 999), links, 1)         # закреплённые площадки остаются на своём уровне
    low = spread(np.where(pinned & ok, H, -999), links, -1)
    h = np.where(top < low, (top + low) / 2, np.clip(h, low, top))
    m = ok & ~pinned
    H[m] = np.floor(h[m] * 4 + 0.5) / 4


def soften():
    """Где между соседними ровными площадками не хватило места на склон — площадки сужаются до клеток самих объектов."""
    core = np.zeros_like(walls)
    for o in objects:
        core[ij(o["cell"][0], o["cell"][2])] = True
    for _, a, b, _ in points:
        core[ij(a[0], a[2])] = core[ij(b[0], b[2])] = True
    for c in climbs:
        for x, _, z in c["cells"]:
            i, j = ij(x, z)
            core[i - 1:i + 2, j - 1:j + 2] = True
    core |= nd.binary_dilation(opening, iterations=2)
    for _ in range(3):
        ok = ~np.isnan(H) & ~walls
        steep = np.zeros_like(ok)
        for s, m in linked():
            steep |= m & (np.abs(np.roll(np.nan_to_num(H), s, (0, 1)) - np.nan_to_num(H)) > 0.3)
        free = nd.binary_dilation(steep, iterations=3) & pinned & ~core
        if not free.any():
            break
        pinned[free] = False
        relax()


# --- окружение ---------------------------------------------------------------------------------------------------------
def scenery():
    """Бортики, лес, горы, море. Возвращает (высота столбца, вид столбца: 0 нет, 1 пол, 2 стена, 3 бортик, 4 земля вокруг)."""
    floor = ~np.isnan(H)
    top = np.where(floor, H, np.nan)
    kind = np.where(floor, np.where(walls, 2, 1), 0)
    walk = floor & ~walls
    rim = nd.binary_dilation(walk, np.ones((3, 3), bool)) & ~floor & ~opening
    nb = nd.maximum_filter(np.where(walk, np.ceil(H), -99), 3)
    top[rim], kind[rim] = nb[rim] + SOLID_RIM, 3
    idx = nd.distance_transform_edt(~floor, return_distances=False, return_indices=True)
    loc = P.loc[tuple(idx)]
    stone = np.isin(loc, [P.LOCS.index(l) for l in STONE])
    xz = (P.gx + P.gz).astype(int)
    top[rim & stone] += (xz % 2 == 0)[rim & stone]                # зубцы
    tall = np.isin(loc, [P.LOCS.index(l) for l in ("church", "colliseum", "newcastle")]) & P_big(loc)
    top[rim & tall & (xz % 6 == 0)] += 5                          # опоры разрушенных стен
    d = nd.distance_transform_edt(~floor)
    n1 = nd.gaussian_filter(rnd.standard_normal(H.shape), 13)
    n1 = np.clip(0.5 + n1 / n1.std() / 3.2, 0, 1)
    n2 = nd.gaussian_filter(rnd.standard_normal(H.shape), 3)
    n2 /= n2.std()
    disk = np.hypot(*np.mgrid[-13:14, -13:14]) <= 13
    pad = 14
    closed = nd.binary_erosion(nd.binary_dilation(np.pad(floor, pad), disk), disk)[pad:-pad, pad:-pad]
    dw = nd.distance_transform_edt(~W.stroke(W.RIVERS, W.RIVER_W))     # берега русел: река читается как река, а не как залив
    bank = (dw <= 7 + 9 * n1) & (d <= 46) & (P.gx < 60)
    land = (closed | bank | (d <= 5 + 20 * n1)) & ~floor & ~rim & ~void & ~water
    land &= nd.binary_opening(land, np.ones((3, 3), bool))
    base = nd.gaussian_filter(np.where(floor, np.nan_to_num(H), 0)[tuple(idx)], 5) - 4 + n2 * 0.7
    # горы — восток и юго-восток, растут от проходов вдаль
    m = np.clip((P.gx - 95) / 60, 0, 1)
    ridge = 1 - np.abs(nd.gaussian_filter(rnd.standard_normal(H.shape), 6) / 0.047)
    base += m * np.clip((d - 4) / 14, 0, 1) * np.clip(6 + 9 * ridge, 0, 17)
    dw = nd.distance_transform_edt(~water)
    base = np.minimum(base, 1 + dw * 0.9 + n2 * 0.3)
    top[land], kind[land] = np.maximum(1, np.rint(base))[land], 4
    for x, z, h in pillars:
        i, j = ij(x, z)
        if kind[i, j] in (0, 4):
            top[i, j], kind[i, j] = h, 5
    return top, kind, loc, d


def P_big(loc):
    """Опоры стен ставим только у больших залов, не вдоль троп."""
    rooms = np.isin(P.sid, [n for n, s in enumerate(P.SHAPES) if s["t"] == "rect" or (s["t"] == "blob" and s["loc"] == "colliseum" and s["rx"] > 20)])
    return nd.binary_dilation(rooms, np.ones((3, 3), bool))


def surfaces(top, kind, loc):
    """Поверхность верха, россыпь и тело для каждого столбца."""
    L = P.LOCS.index
    road = np.zeros_like(walls)
    for way in routes:
        for r in way:
            for c in r:
                road[c] = True
    dr = nd.distance_transform_edt(~road)
    n = nd.gaussian_filter(rnd.standard_normal(H.shape), 2.2)
    n /= n.std()
    path = dr < 1.9 + n * 0.5
    su = np.full(H.shape, "grass", object)
    sc = np.full(H.shape, "", object)
    body = np.full(H.shape, "stone", object)
    fl = kind == 1
    rule = {"hub": ("stone", "ruins", "grass", 0.2, 1.1), "tutor": ("dirt", "ruins", "grass", 0.9, 9), "river": ("dirt", "grass", "grass", 9, 9),
            "church": ("stone", "cobble", "grass", -0.2, 0.7), "oldcastle": ("stone", "ruins", "grass", 0.1, 0.9),
            "newcastle": ("stone", "stone", "cobble", 9, 9), "cemetery": ("cobble", "dirt", "grass", -0.1, 0.5),
            "colliseum": ("dirt", "cobble", "grass", 0.4, 1.0), "belltower": ("cobble", "dirt", "stone", 0.2, 1.0)}
    for l, (p, a, b, t0, t1) in rule.items():
        m = fl & (loc == L(l))
        su[m & (n < t0)] = b if l in ("tutor",) else a
        su[m & (n >= t0)] = b if l not in ("tutor",) else a
        if l in ("hub", "church", "oldcastle"):
            su[m & (n < t0) & (np.abs(n) > 0.9)] = p
        su[m & path] = p
    rooms = {("rect", "church"): "stone", ("rect", "newcastle"): "stone", ("rect", "belltower"): "stone"}
    for k, s in enumerate(P.SHAPES):
        if (s["t"], s["loc"]) in rooms:
            su[fl & (P.sid == k)] = rooms[(s["t"], s["loc"])]
        if s["t"] == "blob" and s["loc"] == "colliseum" and s["h"] == 34 and s["rx"] > 20:
            su[fl & (P.sid == k)] = "sand"
        if s["t"] == "blob" and s["loc"] == "colliseum" and s["h"] == 38:
            su[fl & (P.sid == k)] = "stone"
    low = fl & (H <= 1.01) & np.isin(loc, [L("river"), L("church")])     # низины у воды — песок, в залах Реки — полосой у русла
    su[low & (nd.binary_dilation(np.isin(P.sid, P.BEACHES), iterations=5) | (nd.distance_transform_edt(~water) < 4 + n * 1.5))] = "sand"
    su[bridge & fl] = "stone"
    st = np.isin(loc, [L(l) for l in STONE])
    su[(kind == 2) | ((kind == 3) & st)] = "stone"
    su[(kind == 2) & (loc == L("cemetery")) & (n > 0.6)] = "grass"
    m = kind == 4
    sc[m] = "0"
    su[m & np.isin(loc, [L("cemetery"), L("belltower")]) & (n > 0.2)] = "dirt"
    su[m & (P.gx > 95) & ((top > 26) | (n > 0.9) | (np.abs(top - nd.uniform_filter(np.nan_to_num(top), 3)) > 1.2))] = "stone"
    su[m & (top <= 1) & (n > 0)] = "sand"
    return su, sc, body


# Породы по концептам локаций (Docs/LocationVisuals); нет в списке — круглые лиственные цвета локации (Foliage.json).
SPECIES = {"cemetery": ("dead_tree", "dead_tree", "dead_tree", "twisted_tree"), "belltower": ("dead_tree",),
           "church": ("tree", "tree", "twisted_tree"), "colliseum": ("tree", "tree", "twisted_tree"),
           "newcastle": ("tree", "tree", "tree", "pine")}


def forest(top, kind, loc, d, taken, add):
    """Густой лес за бортиком: закрывает задник, но не героя. Внутри игровой зоны деревьев нет.

    Рядом с площадкой деревья ниже: верхушка не выше линии взгляда камеры (35°) на пол в FOREST_HIDE клетках от края.
    Свой генератор случайных чисел — остальной реквизит от густоты леса не зависит.
    """
    rng = np.random.default_rng(23)
    idx = nd.distance_transform_edt(np.isnan(H), return_distances=False, return_indices=True)
    floor = nd.minimum_filter(np.where(np.isnan(H), 99, H), 7)
    floor = np.where(floor < 99, floor, H[tuple(idx)])
    clear = np.zeros_like(walls)                      # траектории колец, крюков и плота
    for _, a, b, _ in points:
        clear |= capsule((a[0], a[2]), (b[0], b[2]), 3)
    light = {"tree": (1, 2, 3, 4), "pine": (1, 3, 4, 4), "dead_tree": (0, 1, 2, 3, 4), "twisted_tree": (0, 1, 2, 3, 4)}
    cells = np.argwhere((kind == 4) & (d >= 2.8) & ~clear)
    rng.shuffle(cells)
    n = 0
    for i, j in cells:
        if not 1 < i < P.H - 2 or not 1 < j < P.W - 2 or top[i, j] <= 1 and rng.random() < 0.8:
            continue
        gap = 1 if d[i, j] < FOREST_NEAR else 2
        if taken[i - gap:i + gap + 1, j - gap:j + gap + 1].any():
            continue
        around = top[i - 1:i + 2, j - 1:j + 2]
        if np.isnan(around).any() or around.max() - around.min() > 3:
            continue
        tall = min(3.5 + rng.integers(11) * 0.25, floor[i, j] + 0.7 * (d[i, j] + FOREST_HIDE) - top[i, j])
        if tall < 2.5:
            continue
        taken[i, j] = True
        t = str(rng.choice(SPECIES.get(P.LOCS[loc[i, j]], ("tree",))))
        add(t, i, j, "1,1,%g" % (math.floor(tall * 4) / 4), rng.integers(4) * 90, variant=int(rng.choice(light[t])))
        n += 1
    report.append(f"лес за бортиком: +{n} деревьев")


def make_props(top, kind, loc, d):
    """Лес и горы вокруг, немного реквизита у стен внутри. Основной путь и объекты остаются чистыми."""
    out = []
    busy = np.zeros_like(walls)
    for o in objects:
        x, _, z = o["cell"]
        busy |= np.hypot(P.gx - x, P.gz - z) < (4 if o["kind"] in ("Bonfire", "WeaponPedestal", "Item", "Hint") else 3)
    for _, a, b, _ in points:
        for x, _, z in (a, b):
            busy |= np.hypot(P.gx - x, P.gz - z) < 4
    for c in climbs:
        for x, _, z in c["cells"]:
            busy |= np.hypot(P.gx - x, P.gz - z) < 4
    for way in routes:
        for r in way:
            m = np.zeros_like(walls)
            for c in r:
                m[c] = True
            busy |= nd.binary_dilation(m, iterations=3)

    def add(t, i, j, size=None, yaw=0, variants=1, variant=None):
        p = {"type": t, "cell": (j + P.X0, int(top[i, j]), i + P.Z0)}
        if size:
            p["size"] = size
        if yaw:
            p["yaw"] = int(yaw)
        v = int(rnd.integers(variants)) if variant is None else variant
        if v:
            p["variant"] = v
        out.append(p)

    name = lambda i, j: P.LOCS[loc[i, j]]
    taken = np.zeros_like(walls)
    cells = np.argwhere((kind == 4) & (d <= 20))
    rnd.shuffle(cells)
    trees = {"cemetery": ("dead_tree", "dead_tree", "twisted_tree", "pine"), "belltower": ("dead_tree", "pine", "dead_tree"),
             "newcastle": ("pine", "pine", "rock_big"), "oldcastle": ("tree", "tree", "pine", "rock_big"), "hub": ("tree", "tree", "bush"),
             "colliseum": ("pine", "tree", "rock_big")}
    for i, j in cells:
        gap = 2 if d[i, j] < 9 else 3
        if d[i, j] < 2.2 or taken[max(0, i - gap):i + gap + 1, max(0, j - gap):j + gap + 1].any():
            continue
        if rnd.random() < 0.35 or not 0 < i < P.H - 1 or not 0 < j < P.W - 1:
            continue
        around = top[i - 1:i + 2, j - 1:j + 2]
        if np.isnan(around).any() or around.max() - around.min() > 2:
            continue
        t = rnd.choice(trees.get(name(i, j), ("tree", "tree", "tree", "pine", "bush")))
        if t in ("tree", "pine"):                    # порода — по концепту; бросок выше не трогаем, чтобы не сдвинуть остальное
            own = SPECIES.get(name(i, j), ("tree",))
            t = own[(i * 7 + j * 3) % len(own)]
            t = "dead_tree" if t == "twisted_tree" else t
        taken[i, j] = True
        if t in ("rock_big", "twisted_tree"):
            if around.max() != around.min():
                continue
            add(t, i, j, None, rnd.integers(4) * 90, 3 if t == "rock_big" else 5)
        elif t == "bush":
            add(t, i, j, None, rnd.integers(24) * 15, 2)
        else:
            add(t, i, j, "1,1,%g" % (3.5 + rnd.integers(9) * 0.25), rnd.integers(4) * 90, 5)
    ground = kind == 1
    di = nd.distance_transform_edt(ground)
    whole = H == np.floor(np.nan_to_num(H, nan=0.5))
    flatm = nd.maximum_filter(np.nan_to_num(H), 3) == nd.minimum_filter(np.nan_to_num(H, nan=99), 3)
    edge = np.argwhere(ground & ~busy & whole & (di >= 1) & (di < 3))
    rnd.shuffle(edge)
    wallside = {"oldcastle": (("castle_column", None, 2), ("castle_column_broken", None, 2), ("castle_barrel", None, 2), ("castle_crate_small", None, 1), ("bush", None, 2), ("flowers", None, 2)),
                "church": (("castle_column", None, 2), ("castle_column_broken", None, 2), ("fern", None, 1)),
                "colliseum": (("castle_column_broken", None, 2), ("castle_barrel", None, 2), ("bush", None, 2)),
                "newcastle": (("castle_column", "1,1,4", 2), ("castle_pedestal", None, 1)),
                "hub": (("bush", None, 2), ("flowers", None, 2), ("castle_crate_small", None, 1)),
                "belltower": (("castle_column_broken", None, 2), ("rock_small", None, 1), ("bush", None, 2)),
                "cemetery": (("castle_wall", "0.75,0.25,1", 2), ("mushroom", None, 2), ("fern", None, 1))}
    nature = (("bush", None, 2), ("fern", None, 1), ("flowers", None, 2), ("plant", None, 3), ("bush", None, 2), ("tree", "1,1,4", 5))
    for i, j in edge:
        if taken[max(0, i - 2):i + 3, max(0, j - 2):j + 3].any() or rnd.random() < 0.45 or not flatm[i, j] and di[i, j] > 1.5:
            continue
        t, size, v = (lambda s: s[int(rnd.integers(len(s)))])(wallside.get(name(i, j), nature))
        if t == "rock_small":
            continue
        taken[i, j] = True
        if t == "tree":      # деревья внутри мешают ходить — они только за бортиком; место остаётся пустым
            rnd.integers(4), rnd.integers(v)
            continue
        soft = t in ("bush", "fern", "flowers", "plant", "mushroom")
        add(t, i, j, size, rnd.integers(24) * 15 if soft else rnd.integers(4) * 90, v)
    # надгробия рядами по всему кладбищу
    for i, j in np.argwhere(ground & ~busy & whole & flatm & (di >= 2.5) & (loc == P.LOCS.index("cemetery"))):
        if (i % 5 == 0) and (j % 4 == 0) and not taken[i - 1:i + 2, j - 1:j + 2].any() and rnd.random() < 0.6:
            taken[i, j] = True
            add("castle_wall", i, j, "0.75,0.25,%g" % (0.75 + rnd.integers(3) * 0.25), 0, 2)
    forest(top, kind, loc, d, taken, add)
    return out


def blocks_of(top, kind, loc, su, sc, body):
    """Блоки столбцов: только видимая толща — до нижнего соседа, без соседа — до воды."""
    SH = {0.25: "S", 0.5: "H", 0.75: "Q"}
    thin = bridge & (kind == 1) | ((kind == 3) & water & nd.binary_dilation(bridge, np.ones((3, 3), bool)))
    base = np.where(np.isnan(top) | thin, 0, np.floor(np.nan_to_num(top)))
    low = np.minimum.reduce([np.roll(base, s, (0, 1)) for s in ((0, 1), (0, -1), (1, 0), (-1, 0))])
    out = {r: [] for r in P.LOCS}
    for i, j in np.argwhere(kind > 0):
        h = top[i, j]
        y1 = int(math.floor(h))
        f = round(h - y1, 2)
        b = max(0, int(min(low[i, j], y1 - 1)))
        if thin[i, j]:
            b = y1 - (1 if kind[i, j] == 1 else SOLID_RIM + 1)
        x, z, r = int(j + P.X0), int(i + P.Z0), P.LOCS[loc[i, j]]
        s, c, t = su[i, j], sc[i, j], body[i, j]
        cap = ["", s, c, t if t != s else ""]
        green = kind[i, j] == 5
        n = y1 if f else y1 - 1
        for y in range(b, n + 1):
            shape = SH[f] if y == n and f else "F"
            tail = ["green"] if green and y > n - 2 else (cap if y == n else ["", "", "", t])
            while tail and not tail[-1]:
                tail = tail[:-1]
            out[r].append((x, y, z, shape, ",".join(tail)))
    return out


def committed(file):
    """JSON из последнего коммита."""
    name = os.path.relpath(file, ROOT).replace(os.sep, "/")
    return json.loads(subprocess.run(["git", "-C", ROOT, "show", "HEAD:" + name], capture_output=True, check=True).stdout.decode("utf-8-sig"))


def columns(blocks, ox, oz):
    """(x, z) мира → блоки столбца, чтобы сравнить старый и новый регион."""
    out = {}
    for b in blocks:
        x, y, z, rest = b.split(",", 3)
        out.setdefault((int(x) + ox, int(z) + oz), []).append((y, rest))
    return out


def runs(cells):
    """Столбцы → отрезки "x,z,длина"."""
    out, rows = [], {}
    for x, z in cells:
        rows.setdefault(z, []).append(x)
    for z in sorted(rows):
        xs = sorted(rows[z])
        a = p = xs[0]
        for x in xs[1:] + [None]:
            if x != p + 1 if x is not None else True:
                out.append((a, z, p - a + 1))
                a = x
            p = x
    return out


def picture(top, kind, su, props):
    col = {"grass": (122, 158, 84), "dirt": (150, 118, 84), "stone": (158, 158, 164), "sand": (222, 200, 150), "ruins": (160, 168, 120), "cobble": (150, 150, 130)}
    img = np.full((*kind.shape, 3), (92, 176, 204), float)
    m = kind > 0
    img[m] = np.array([col[s] for s in su[m]])
    img[kind == 4] *= 0.72
    img[(kind == 2) | (kind == 3)] *= 0.62
    t = np.nan_to_num(top)
    img *= np.clip(1 + (t - np.roll(np.roll(t, -1, 0), 1, 1)) * 0.07, 0.6, 1.25)[..., None]
    for p in props:
        i, j = ij(p["cell"][0], p["cell"][2])
        img[i, j] = {"pine": (36, 84, 60), "tree": (50, 106, 40), "dead_tree": (92, 70, 54)}.get(p["type"], (230, 120, 60) if kind[i, j] == 1 else (70, 100, 60))
    for o in objects:
        i, j = ij(o["cell"][0], o["cell"][2])
        img[i, j] = {"Bonfire": (255, 110, 0), "WeaponPedestal": (40, 60, 255), "Item": (255, 220, 0), "CrateStack": (30, 80, 230),
                     "Barrier": (255, 130, 0), "DrawBridge": (230, 20, 20)}.get(o["kind"], (20, 20, 20))
    Image.fromarray(np.clip(img, 0, 255).astype(np.uint8)[::-1]).resize((P.W * 4, P.H * 4), Image.NEAREST).save(os.path.join(P.OUT, "built.png"), optimize=True)


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    only = set(sys.argv[1:])           # python make_world_greybox.py river church — реквизит заново только в этих регионах
    assert only <= set(REGIONS), only
    red_bridges()
    for l in P.LINKS:
        if l["kind"] == "climb":
            climb_wall(l["a"], l["b"])
    H[box(182, 188, 88, 116)] = np.nan      # провал под секретными кольцами
    H[box(197, 203, 86, 106)] = np.nan      # обрыв под секретной дорожкой: не перепрыгнуть
    for l in P.LINKS:
        if l["kind"] == "traverse":
            traverse(l["a"], l["b"])
    beaches()
    relax()
    standing()
    point_links()
    gates()
    relax()
    soften()
    top, kind, loc, d = scenery()
    su, sc, body = surfaces(top, kind, loc)
    props = make_props(top, kind, loc, d)
    blocks = blocks_of(top, kind, loc, su, sc, body)
    spawns = {"tutor": P.POI["старт"]}
    for o in objects:
        r = P.LOCS[loc[ij(o["cell"][0], o["cell"][2])]]
        if o["kind"] == "Bonfire" and r not in spawns:
            spawns[r] = (o["cell"][0] + 2, o["cell"][2])
    for r, p in spawns.items():
        x, z = near_floor(p, 2)
        objects.append({"kind": "PlayerSpawn", "cell": (x, flat(x, z, 1.2), z), "height": 2, "id": "spawn"})
    # id: вид_номер в регионе; у костров порядок игрока
    fires = {"К11": 0, "К5": 1, "К8": 0, "КБ колокольни": 1, "К9": 0, "К10": 1}
    objects.sort(key=lambda o: fires.get(o.get("tag"), 0) if o["kind"] == "Bonfire" else 0)
    count, where = {}, {}
    for o in objects:
        r = P.LOCS[loc[ij(o["cell"][0], o["cell"][2])]]
        o["region"] = r
        if "id" not in o:
            k = (r, o["kind"].lower())
            count[k] = count.get(k, 0) + 1
            o["id"] = f"{k[1]}_{count[k]}"
        if o["kind"] == "KeyDoor":
            where.setdefault(o["tag"], f"{r}/{o['id']}")
    for o in objects:
        if "key" in o:
            o["key"] = where[o["key"]]
    kinds = {"костёр": ("Bonfire",), "оружие": ("WeaponPedestal",), "дверь": ("ShortcutDoor", "KeyDoor")}
    trigger = []
    for e in events:
        o = min((o for o in objects if o["kind"] in kinds[e[1]]), key=lambda o: math.dist((o["cell"][0], o["cell"][2]), e[2]))
        assert math.dist((o["cell"][0], o["cell"][2]), e[2]) < 8, (e[0], o)
        trigger.append(f"{o['region']}/{o['id']}")
    # тайники: закрытый остров вокруг ключа (зона −2 драфта с окружением) раскрывается подбором этого ключа
    caches, _ = nd.label(zone == -2)
    for k in (1, 2, 3):
        at = P.POI[f"тайник {k}"]
        o = min((o for o in objects if o["kind"] == "Item" and o.get("item") == "key"),
                key=lambda o: math.dist((o["cell"][0], o["cell"][2]), at))
        assert math.dist((o["cell"][0], o["cell"][2]), at) < 8, (k, o)
        n = caches[ij(o["cell"][0], o["cell"][2])]
        assert n > 0, f"тайник {k}: ключ не на закрытом острове"
        zone[caches == n] = len(trigger)
        trigger.append(f"{o['region']}/{o['id']}")
    # зоны накрывают и окружение: столбец берёт зону ближайшего пола
    old_offset = {r["id"]: r["offset"] for r in committed(WORLD)["regions"]} if only else {}
    manifest = {"format": 1, "name": "Мир (драфт)", "start": START, "regions": []}
    total = 0
    for r, name in REGIONS.items():
        bl = blocks[r]
        ox, oz = min(b[0] for b in bl), min(b[2] for b in bl)
        sh = lambda c: "%d,%d,%d" % (c[0] - ox, c[1], c[2] - oz)
        objs = [{"id": o["id"], "kind": o["kind"], "cell": sh(o["cell"]),
                 **{k: v for k, v in o.items() if k not in ("id", "kind", "cell", "region", "tag") and v is not None}} for o in objects if o["region"] == r]
        pts = []
        for n, (act, a, b, both) in enumerate(points):
            for me, other, tag in ((a, b, "a"), (b, a, "b")):
                if P.LOCS[loc[ij(me[0], me[2])]] != r:
                    continue
                p = {"id": f"{act.lower()}_{n + 1}{tag}", "action": act, "cell": sh(me)}
                if tag == "a":
                    p["targetPoint"] = f"{P.LOCS[loc[ij(b[0], b[2])]]}/{act.lower()}_{n + 1}b"
                    if both:       # кольца с колокольни в старый замок — пока только вниз
                        p["twoWay"] = True
                pts.append(p)
        cls = [{"id": f"climb_{n + 1}", "face": c["face"], "cells": [sh(q) for q in c["cells"]]}
               for n, c in enumerate(climbs) if P.LOCS[loc[ij(c["cells"][0][0], c["cells"][0][2])]] == r]
        num, prs = {}, []
        for p in props:
            if P.LOCS[loc[ij(p["cell"][0], p["cell"][2])]] == r:
                num[p["type"]] = num.get(p["type"], 0) + 1
                prs.append({"id": f"{p['type']}_{num[p['type']]}", **p, "cell": sh(p["cell"])})
        zs = []
        mine = (kind > 0) & (loc == P.LOCS.index(r))
        for n, t in enumerate(trigger):
            cells = [(j + P.X0 - ox, i + P.Z0 - oz) for i, j in np.argwhere(mine & (zone == n))]
            if cells:
                zs.append({"id": f"zone_{n + 1}", "trigger": t.split("/")[1] if t.startswith(r + "/") else t,
                           "cells": ["%d,%d,%d" % q for q in runs(cells)]})
        level = {"format": 7, "name": f"World_{name}", "floors": [{"id": "f0", "name": "Этаж 0"}],
                 "blocks": [f"{x - ox},{y},{z - oz},{s},0" + ("," + t if t else "") for x, y, z, s, t in sorted(bl, key=lambda b: (b[1], b[2], b[0]))],
                 "objects": objs, "points": pts, "props": prs, "zones": zs, "cutZones": [], "climbs": cls}
        file = os.path.join(LEVELS, f"World_{name}.json")
        if only and r not in only:       # регион не просили: реквизит последнего коммита остаётся везде, где столбец не изменился
            old = committed(file)
            px, _, pz = map(int, old_offset[r].split(","))
            was, now = columns(old["blocks"], px, pz), columns(level["blocks"], ox, oz)
            level["props"] = prs = []
            for p in old["props"]:
                x, y, z = map(int, p["cell"].split(","))
                at = (x + px, z + pz)
                if was.get(at) == now.get(at):
                    prs.append({**p, "cell": f"{at[0] - ox},{y},{at[1] - oz}"})
            print(f"  прежний реквизит: {len(prs)} из {len(old['props'])}")
        with open(file, "w", encoding="utf-8", newline="\n") as f:
            json.dump(level, f, ensure_ascii=False, indent=1)
            f.write("\n")
        manifest["regions"].append({"id": r, "level": f"VoxelLevels/World_{name}", "offset": f"{ox},0,{oz}"})
        total += len(bl)
        print(f"{name:10s} сдвиг {ox:5d},{oz:5d}  блоков {len(bl):6d}  объектов {len(objs):3d}  точек {len(pts)}  реквизита {len(prs)}  зон {len(zs)}")
    with open(WORLD, "w", encoding="utf-8", newline="\n") as f:
        json.dump(manifest, f, ensure_ascii=False, indent=2)
        f.write("\n")
    picture(top, kind, su, props)
    if os.path.isdir(os.path.join(ROOT, "Temp")):     # для check_world_greybox.py: клетки, куда игрок попасть не должен
        out = [(int(j + P.X0), int(i + P.Z0)) for i, j in np.argwhere((kind == 4) | (kind == 3))]
        json.dump(out, open(os.path.join(ROOT, "Temp", "world_outside.json"), "w"))
    print("\n".join(report))
    print("всего блоков", total, "| реквизита", len(props), "| столбцов: пол", int((kind == 1).sum()), "вокруг", int((kind == 4).sum()), "| зон", len(trigger))
    # ступени выше 0.3 на тропах: там придётся прыгать
    walk = kind == 1
    for s, ax in (((0, 1), 1), ((1, 0), 0)):
        n = np.roll(np.where(walk, top, np.nan), -1, ax)
        dd = np.abs(n - top)
        jump = walk & (dd > 0.3) & (dd <= 1.01)
        print("ступеней выше шага по оси", "x" if ax else "z", int(jump.sum()), [(int(j + P.X0), int(i + P.Z0)) for i, j in np.argwhere(jump)[::max(1, int(jump.sum()) // 12)]])


if __name__ == "__main__":
    main()
