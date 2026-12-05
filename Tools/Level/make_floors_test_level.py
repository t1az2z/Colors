"""Тестовая карта этажности VoxelLevels/FloorsTest (формат 6) для прототипа среза (Docs/Floors.html).

Земля 56x36, верх на высоте 1 (трава). Места, где над игроком бывает перекрытие:
  terraces — террасы в 3 яруса (верх 1, 3, 5), x 2..19, z 8..21, пандусы по 2 клетки в ширину;
  bridge   — тропа под мостом: овраг x 20..22 вдоль Z между западным ярусом (верх 5) и восточным плато (верх 5),
             каменный мост x 20..22, z 14..16 на y 4 (просвет 3 блока); враг на мосту и враг на тропе;
  cave     — пещера под холмом: холм x 34..45, z 4..15 (верх 5), тоннель вдоль X по z 9..10 с залом 4x4 посередине,
             перешеек с плато на холм; враг в зале и враг на холме над ним;
  ruin     — руина с крышей: стены 8x8 (x 34..41, z 24..31) высотой 3, крыша на y 4 с дырой, вход с юга;
  tower    — башня 8x8 (x 45..52, z 22..29): вход с запада, пандусы шириной 2 вдоль южной и восточной стены на второй ярус
             (плита на y 4, верх 5), окна на втором ярусе, крыша на y 9; враг внизу и враг наверху;
  descent  — спуск вниз: крытый пандус в восточном плато (x 27..28) от верха 5 (z 19) к земле (выход на z 10),
             над ним скала верх 8.
Зоны среза (cutZones): пещера, руина, башня (оба яруса), крытый спуск; террасы и тропа под мостом — вне зон (срез там не
работает). Зон раскрытия нет — карта раскрыта целиком. Точки для кадров — в FloorsPlaytest (Unity), здесь только геометрия.

    python Tools/Level/make_floors_test_level.py
"""
import json
import os

W, D = 56, 36

blocks = {}  # (x, y, z) -> строка блока без координат: "F,0,,grass,,stone"


def put(x, y, z, shape="F", rot=0, surface=None, body=None, scatter=None):
    tail = ["", surface or "", "" if scatter is None else str(scatter), body or ""]
    while tail and tail[-1] == "":
        tail.pop()
    blocks[(x, y, z)] = ",".join([shape, str(rot)] + tail)


def clear(x, y, z):
    blocks.pop((x, y, z), None)


def column(x, z, top, surface="grass", body="stone"):
    """Сплошной столбец от y 0 до top − 1 (верх — top). Верхний блок с поверхностью, ниже — тело."""
    for y in range(0, top):
        if y == top - 1:
            put(x, y, z, surface=surface, body=body)
        else:
            put(x, y, z, surface=body)


def box(x0, x1, z0, z1, y0, y1, surface="stone", body=None, scatter=None):
    for x in range(x0, x1 + 1):
        for z in range(z0, z1 + 1):
            for y in range(y0, y1 + 1):
                put(x, y, z, surface=surface, body=body, scatter=scatter)


def carve(x0, x1, z0, z1, y0, y1):
    for x in range(x0, x1 + 1):
        for z in range(z0, z1 + 1):
            for y in range(y0, y1 + 1):
                clear(x, y, z)


def ramp(cells, y_base, rot, surface="dirt", body="stone"):
    """Пандус на 1 блок за 2 клетки на каждый блок подъёма: cells — список (x, z) от низа к верху парами.
    y_base — y нижнего слопа. Под каждым слопом — сплошной столбец до земли."""
    for i, (x, z) in enumerate(cells):
        level = y_base + i // 2
        for y in range(0, level):
            put(x, y, z, surface=body)
        put(x, level, z, "L" if i % 2 == 0 else "T", rot, surface=surface, body=body, scatter=0)


# ---------------------------------------------------------------- земля
for x in range(W):
    for z in range(D):
        put(x, -1, z, surface="stone")
        put(x, 0, z, surface="grass", body="dirt")

# ---------------------------------------------------------------- terraces: ярусы верх 3 и 5
for x in range(8, 20):
    for z in range(8, 22):
        column(x, z, 3)
for x in range(14, 20):
    for z in range(8, 22):
        column(x, z, 5)
# пандус земля → ярус 1 (верх 1 → 3), поднимается к +X (поворот 1), z 12..13
for z in (12, 13):
    ramp([(4, z), (5, z), (6, z), (7, z)], 1, 1)
# пандус ярус 1 → ярус 2 (верх 3 → 5), z 16..17
for z in (16, 17):
    ramp([(10, z), (11, z), (12, z), (13, z)], 3, 1)

# ---------------------------------------------------------------- bridge: тропа в овраге и восточное плато
for x in range(20, 23):
    for z in range(D):
        put(x, 0, z, surface="dirt", scatter=0)
for x in range(23, 32):
    for z in range(10, 22):
        column(x, z, 5)
# мост: каменный настил на y 4 (верх 5), брусчатка
for x in range(20, 23):
    for z in range(14, 17):
        put(x, 4, z, surface="cobble", body="stone", scatter=0)

# ---------------------------------------------------------------- descent: крытый пандус в плато, скала над ним
for x in range(25, 31):
    for z in range(11, 19):
        for y in range(5, 8):
            put(x, y, z, surface="stone" if y == 7 else "stone")
carve(27, 28, 10, 18, 1, 6)
for x in (27, 28):
    ramp([(x, z) for z in range(11, 19)], 1, 0)
    # выход к земле на z 10: столбец пуст до земли
    put(x, 0, 10, surface="dirt", scatter=0)

# ---------------------------------------------------------------- cave: холм с тоннелем, перешеек с плато
for x in range(34, 46):
    for z in range(4, 16):
        column(x, z, 5)
for x in (32, 33):
    for z in (12, 13):
        column(x, z, 5)
carve(34, 45, 9, 10, 1, 2)       # тоннель 2x2
carve(38, 41, 8, 11, 1, 3)       # зал 4x4 высотой 3
for x in range(34, 46):
    for z in range(8, 12):
        if (x, 0, z) in blocks and (x, 1, z) not in blocks:
            put(x, 0, z, surface="stone", body="stone", scatter=0)

# ---------------------------------------------------------------- ruin: стены 8x8 высотой 3, крыша y 4 с дырой
box(34, 41, 24, 31, 1, 3, surface="ruins", body="stone")
carve(35, 40, 25, 30, 1, 3)      # внутри 6x6
carve(37, 38, 24, 24, 1, 2)      # вход с юга 2x2
box(34, 41, 24, 31, 4, 4, surface="ruins", body="stone", scatter=0)
carve(39, 40, 29, 30, 4, 4)      # дыра в крыше
for x in range(35, 41):
    for z in range(25, 31):
        put(x, 0, z, surface="cobble", body="stone", scatter=0)

# ---------------------------------------------------------------- tower: 8x8, крыша y 9
box(45, 52, 22, 29, 1, 8, surface="stone")
carve(46, 51, 23, 28, 1, 8)      # внутри 6x6 до крыши
carve(45, 45, 25, 26, 1, 2)      # вход с запада
box(45, 52, 22, 29, 9, 9, surface="ruins", body="stone", scatter=0)
for x in range(46, 52):
    for z in range(23, 29):
        put(x, 0, z, surface="cobble", body="stone", scatter=0)
# пандусы шириной 2 и с ровным подходом к нижнему краю (враг 0.9 м на пандус сбоку не заходит)
# пандус 1: южные ряды z 23..24, x 47..50 к +X (верх 1 → 3), подход с x 46; площадка x 51, z 23..24 (верх 3)
for z in (23, 24):
    ramp([(47, z), (48, z), (49, z), (50, z)], 1, 1, surface="cobble")
    for y in (1, 2):
        put(51, y, z, surface="cobble" if y == 2 else "stone", body="stone", scatter=0)
# перила у нижнего края пандуса 1: карта пути пускает на нижний слоп сбоку, а враг туда не взбирается (см. Floors.html)
put(47, 1, 25, surface="stone", body="stone", scatter=0)
# пандус 2: восточные ряды x 50..51, z 25..28 к +Z (верх 3 → 5), подход с z 24 (верх пандуса 1 и площадка)
for x in (50, 51):
    ramp([(x, z) for z in range(25, 29)], 3, 0, surface="cobble")
# плита второго яруса на y 4 (верх 5) над x 46..49, z 25..28
box(46, 49, 25, 28, 4, 4, surface="cobble", body="stone", scatter=0)
# окна второго яруса: север (z 29, x 48..49) и запад (x 45, z 26..27), y 5..6
carve(48, 49, 29, 29, 5, 6)
carve(45, 45, 26, 27, 5, 6)


def prop(pid, ptype, cell, offset=None, yaw=0, variant=0):
    p = {"id": pid, "type": ptype, "cell": cell}
    if offset:
        p["offset"] = offset
    if yaw:
        p["yaw"] = yaw
    if variant:
        p["variant"] = variant
    return p


def enemy(eid, cell, yaw=0, etype="club_cube", aggro=7):
    return {"id": eid, "kind": "EnemySpawn", "cell": cell, "yaw": yaw, "item": etype, "aggroRadius": aggro}


def runs(x0, x1, z0, z1):
    """Прямоугольник столбцов отрезками по X (ColumnRuns.ToRuns)."""
    return [f"{x0},{z},{x1 - x0 + 1}" for z in range(z0, z1 + 1)]


def cut_zone(zid, x0, x1, z0, z1, floor_from, floor_to, height=1):
    return {"id": zid, "floorFrom": floor_from, "floorTo": floor_to, "heightAbove": height, "cells": runs(x0, x1, z0, z1)}


# зоны среза: на клетку шире входа, чтобы круг успевал появиться у порога
CUT_ZONES = [
    cut_zone("cut_cave", 33, 46, 8, 11, 1, 1),
    cut_zone("cut_ruin", 34, 41, 23, 31, 1, 1),
    cut_zone("cut_tower", 44, 52, 22, 29, 1, 5),
    cut_zone("cut_descent", 26, 29, 9, 18, 1, 4),
]


def main():
    props = [
        # деревья на ярусах и на холме над пещерой (крона над тоннелем — тоже «крыша»)
        prop("tree_1", "tree", "16,5,19"),
        prop("tree_2", "pine", "29,5,20", variant=1),
        prop("tree_3", "tree", "40,5,10", variant=2),
        prop("bush_1", "bush", "42,5,13"),
        prop("bush_2", "bush", "11,3,10", variant=1),
        # руина: колонны внутри, плющ на южной стене
        prop("column_1", "castle_column_broken", "36,1,29"),
        prop("column_2", "castle_column_broken", "39,1,26", variant=1),
        prop("ivy_1", "castle_ivy", "35,1,23", "0,0.375", yaw=180),
        # башня: бочки внизу, ящик наверху
        prop("barrel_1", "castle_barrel", "46,1,28"),
        prop("barrel_2", "castle_barrel", "47,1,28", variant=1),
        prop("crate_1", "castle_crate_small", "46,5,28"),
    ]
    objects = [
        {"id": "spawn", "kind": "PlayerSpawn", "cell": "3,1,4", "yaw": 45},
        enemy("e_bridge", "21,5,15", yaw=90),
        enemy("e_path", "21,1,19", yaw=180),
        enemy("e_cave", "40,1,10", yaw=270),
        enemy("e_hill", "38,5,9", yaw=0),
        enemy("e_ruin", "37,1,28", yaw=180),
        enemy("e_tower_low", "48,1,26", yaw=180),
        enemy("e_tower_high", "48,5,27", yaw=180),
    ]
    level = {
        "format": 6,
        "name": "FloorsTest",
        "floors": [{"id": "f0", "name": "Этаж 0"}],
        "blocks": [f"{x},{y},{z},{b}" for (x, y, z), b in sorted(blocks.items(), key=lambda kv: (kv[0][1], kv[0][2], kv[0][0]))],
        "objects": objects,
        "points": [],
        "props": props,
        "cutZones": CUT_ZONES,
    }
    root = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
    path = os.path.join(root, "Assets", "StreamingAssets", "Configs", "VoxelLevels", "FloorsTest.json")
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(level, f, ensure_ascii=False, indent=2)
        f.write("\n")
    print(path, len(blocks), "blocks")


if __name__ == "__main__":
    main()
