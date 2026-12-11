"""Грейбокс всего мира по плану Docs/WorldGreybox.html (v13): 9 регионов + манифест мира.

Пишет:
  Assets/StreamingAssets/Configs/VoxelLevels/World_<Регион>.json  — карты регионов (формат 7), каждая в своих координатах;
  Assets/StreamingAssets/Configs/World/World.json                  — манифест: сдвиг каждого региона в мировых клетках.

Раскладка задаётся ниже в мировых клетках (хаб в (0, 0), север = +Z). Высота площадки h — уровень пола: стоят в клетке
y = h, верхний блок — y = h − 1. Под полом блоки идут вниз только до соседнего пола (до 0 у края), поэтому карта
полая снизу, как остров над водой: вода в игре — плоскость у дна мира (y 0), всё, что не пол, — море.

Генератор — для первой сборки. После ручной правки регионов в веб-редакторе его больше не запускают: он перепишет файлы.

    python Tools/Level/make_world_greybox.py
"""
import json
import os

ROOT = os.path.normpath(os.path.join(os.path.dirname(__file__), "..", ".."))
LEVELS = os.path.join(ROOT, "Assets", "StreamingAssets", "Configs", "VoxelLevels")
WORLD = os.path.join(ROOT, "Assets", "StreamingAssets", "Configs", "World", "World.json")

# id региона → имя файла (World_<Name>.json) и подпись
REGIONS = {
    "hub": ("Hub", "Хаб"),
    "tutor": ("Tutor", "Tutor"),
    "river": ("River", "River"),
    "oldcastle": ("OldCastle", "Old castle"),
    "newcastle": ("NewCastle", "New castle"),
    "cemetery": ("Cemetery", "Cemetery"),
    "colliseum": ("Colliseum", "Colliseum"),
    "church": ("Church", "Church"),
    "belltower": ("BellTower", "Bell Tower"),
}
START = "tutor"
RIM = 3          # высота бортика по краю площадки над пустотой
DIRS = {"N": (0, 1, 0), "E": (1, 0, 1), "S": (0, -1, 2), "W": (-1, 0, 3)}  # dx, dz, rot слопа (куда поднимается)

cols = {}       # (x, z) -> {"h", "top", "region", "rim", "color"}
extra = []      # (x, y, z, shape, rot, color, region) — блоки поверх столбцов (стены, столбы, башни)
objects = {r: [] for r in REGIONS}
points = {r: [] for r in REGIONS}
climbs = {r: [] for r in REGIONS}
counters = {}
overlaps = {}   # (регион, регион) -> клеток: площадка одного региона перезаписала другой


def nid(region, prefix):
    k = (region, prefix)
    counters[k] = counters.get(k, 0) + 1
    return f"{prefix}_{counters[k]}"


def rng(a, b):
    return range(min(a, b), max(a, b) + 1)


# ---------- геометрия ----------

def put(x, z, r):
    old = cols.get((x, z))
    if old and old["region"] != r:
        k = (old["region"], r)
        overlaps[k] = overlaps.get(k, 0) + 1


def floor(r, x0, x1, z0, z1, h, rim=True, color=None):
    """Площадка: прямоугольник x0..x1 × z0..z1 (включительно) на уровне h."""
    for x in rng(x0, x1):
        for z in rng(z0, z1):
            put(x, z, r)
            cols[(x, z)] = {"h": h, "top": None, "region": r, "rim": rim, "color": color}


def ramp(r, x0, x1, z0, z1, h0, d, rim=True):
    """Пандус: поднимается на 1 куб за 2 клетки в сторону d (N/E/S/W) от уровня h0. Длина вдоль d должна быть чётной."""
    dx, dz, rot = DIRS[d]
    xs, zs = list(rng(x0, x1)), list(rng(z0, z1))
    for x in xs:
        for z in zs:
            if dx:
                i = (x - xs[0]) if dx > 0 else (xs[-1] - x)
            else:
                i = (z - zs[0]) if dz > 0 else (zs[-1] - z)
            put(x, z, r)
            cols[(x, z)] = {"h": h0 + i // 2, "top": ("L" if i % 2 == 0 else "T", rot), "region": r, "rim": rim, "color": None}


def steps(r, x0, x1, z0, z1, h0, d, every, rim=True):
    """Уступы по 1 кубу (запрыгнуть можно) каждые `every` клеток в сторону d."""
    dx, dz, _ = DIRS[d]
    xs, zs = list(rng(x0, x1)), list(rng(z0, z1))
    for x in xs:
        for z in zs:
            if dx:
                i = (x - xs[0]) if dx > 0 else (xs[-1] - x)
            else:
                i = (z - zs[0]) if dz > 0 else (zs[-1] - z)
            cols[(x, z)] = {"h": h0 + i // every, "top": None, "region": r, "rim": rim, "color": None}


def hole(x0, x1, z0, z1):
    for x in rng(x0, x1):
        for z in rng(z0, z1):
            cols.pop((x, z), None)


def solid(r, x0, x1, z0, z1, y0, y1, color=None):
    """Сплошной объём поверх пола (стены, склепы, башни): блоки y0..y1."""
    for x in rng(x0, x1):
        for z in rng(z0, z1):
            for y in range(y0, y1 + 1):
                extra.append((x, y, z, "F", 0, color, r))


def pillar(r, x, z, h, color="green"):
    """Цветной столб из воды (заглушка кольца шуангоу)."""
    solid(r, x, x, z, z, 0, h - 1, color)


# ---------- объекты ----------

def obj(r, kind, cell, **kw):
    o = {"id": kw.pop("id", None) or nid(r, kind.lower()), "kind": kind, "cell": "%d,%d,%d" % cell}
    for k, v in kw.items():
        if v is not None:
            o[k] = v
    objects[r].append(o)
    return o["id"]


def bonfire(r, cell, before_boss=False):
    return obj(r, "Bonfire", cell, height=2, beforeBoss=True if before_boss else None)


def hint(r, cell, item, yaw=0):
    return obj(r, "Hint", cell, item=item, height=2, yaw=yaw or None)


def pedestal(r, cell, item, yaw=0):
    return obj(r, "WeaponPedestal", cell, item=item, height=2, yaw=yaw or None)


def crates(r, x, y, z, yaw, count):
    """Ряд стопок синих ящиков (каждая — 2 клетки в сторону yaw), высота 2 ящика."""
    sx, sz = {0: (1, 0), 90: (0, -1), 180: (-1, 0), 270: (0, 1)}[yaw]
    for i in range(count):
        obj(r, "CrateStack", (x + sx * 2 * i, y, z + sz * 2 * i), height=2, yaw=yaw or None)


def row(r, kind, xs, zs, y, **kw):
    for x in xs:
        for z in zs:
            obj(r, kind, (x, y, z), **kw)


def thorns(r, xs, zs, y):
    """Терновник: оранжевый барьер (заглушка, сжигает кадило)."""
    row(r, "Barrier", xs, zs, y, color="orange", height=3)


def point(r, action, cell, target=None, two_way=None, pid=None):
    p = {"id": pid or nid(r, action.lower()), "action": action, "cell": "%d,%d,%d" % cell}
    if target:
        p["targetPoint"] = target
    if two_way:
        p["twoWay"] = True
    points[r].append(p)
    return p["id"]


def link(r, action, a, b, two_way=False):
    pb = nid(r, action.lower())
    pa = nid(r, action.lower())
    point(r, action, b, pid=pb)
    point(r, action, a, target=pb, two_way=two_way, pid=pa)


def rings(r, a, b, pillars, two_way=True):
    """Кольца шуангоу: связь крюка A → B (обычно в обе стороны) и зелёные столбы в провале."""
    link(r, "GrappleAnchor", a, b, two_way=two_way)
    for (x, z, h) in pillars:
        pillar(r, x, z, h)


def climb(r, face, cells):
    climbs[r].append({"id": nid(r, "climb"), "face": face, "cells": ["%d,%d,%d" % c for c in cells]})


def vclimb(r, face, x, z, y0, y1):
    climb(r, face, [(x, y, z) for y in range(y0, y1 + 1)])


# =====================================================================================================================
# Раскладка. Проходы 8 клеток с бортиками (внутри 6), узкие места 5–6.
# =====================================================================================================================

def hub():
    r = "hub"
    floor(r, -50, 50, -50, 50, 8)                   # площадь
    solid(r, -5, 4, -5, 4, 8, 39)                   # Белая башня до y 40
    bonfire(r, (12, 8, -12))                        # К2
    hint(r, (14, 8, -6), "gbAlchemist")
    obj(r, "PlayerSpawn", (10, 8, -16), id="spawn", yaw=0, height=2)
    floor(r, -70, -51, -4, 3, 8)                    # запад → Tutor
    floor(r, -50, -43, -60, -51, 8)                 # юго-запад → River
    floor(r, -70, -51, -60, -53, 8)
    crates(r, -66, 8, -59, 270, 3)                  # синие ящики хаба к реке
    floor(r, -8, -1, -70, -51, 8)                   # юг: срезка из конца реки
    row(r, "ShortcutDoor", range(-7, -1), [-69], 8, yaw=180, height=3)   # открывается с реки (лицо −Z)
    floor(r, 51, 70, -4, 3, 8)                      # восток → Old castle
    floor(r, -4, 3, 51, 70, 8)                      # север → Cemetery
    row(r, "KeyDoor", range(-3, 3), [60], 8, height=3)
    floor(r, 51, 58, 45, 58, 8)                     # северо-восток: площадка у пропасти, мост с колокольни
    floor(r, 58, 58, 50, 54, 8, rim=False)
    hint(r, (55, 8, 52), "gbBridgeFromTower")


def tutor():
    r = "tutor"
    floor(r, -255, -236, -45, -26, 2)               # пещера пробуждения
    obj(r, "PlayerSpawn", (-246, 2, -36), id="spawn", yaw=0, height=2)
    # уступы: по 1 кубу, одна дыра 2 клетки
    floor(r, -250, -243, -25, -6, 2)
    floor(r, -250, -243, -5, 9, 3)
    floor(r, -250, -243, 10, 24, 4)
    floor(r, -250, -243, 27, 54, 4)
    floor(r, -249, -244, 24, 24, 4, rim=False)      # края дыры без бортика
    floor(r, -249, -244, 27, 27, 4, rim=False)
    hint(r, (-246, 2, -12), "jump")
    hint(r, (-246, 4, 20), "run")
    # край пропасти, пропасть 10 клеток на север, тайник 1 за ней
    floor(r, -250, -243, 55, 70, 4)
    floor(r, -242, -202, 55, 70, 4, rim=False)
    floor(r, -230, -205, 81, 105, 4)                # тайник 1 (секрет)
    floor(r, -230, -205, 81, 81, 4, rim=False)
    rings(r, (-218, 4, 70), (-218, 4, 81), [(-221, 74, 9), (-215, 77, 9)])
    # зал меча 32×32, К1
    floor(r, -205, -198, 52, 54, 4)
    floor(r, -200, -169, 20, 51, 4)
    bonfire(r, (-180, 4, 40))                       # К1
    pedestal(r, (-185, 4, 30), "sword")
    pedestal(r, (-189, 4, 30), "shield")
    floor(r, -188, -181, 0, 19, 4)                  # выход из зала на юг, ящики сразу за постаментом
    crates(r, -187, 4, 15, 0, 3)
    # руины 32×40 — арена элиты
    floor(r, -200, -169, -40, -1, 4)
    hint(r, (-185, 4, -20), "gbElite")
    # петля 1: подъём на уступ над залом и спрыгнуть к К1 (4 куба)
    floor(r, -168, -156, -36, -29, 4)
    ramp(r, -168, -161, -28, -21, 4, "N")
    floor(r, -168, -161, -20, 45, 8)
    # петля 2: ход из руин к уступам, дверь-срезка открывается со стороны руин
    floor(r, -222, -201, -20, -13, 4)
    floor(r, -222, -215, -12, 9, 3)
    floor(r, -242, -223, 2, 9, 3)
    row(r, "ShortcutDoor", [-242], range(3, 9), 3, yaw=90, height=3)
    # арена босса 44×44 перед выходом, КБ у входа
    floor(r, -155, -112, -36, 13, 4)
    bonfire(r, (-158, 4, -33), before_boss=True)
    hint(r, (-133, 4, -8), "gbBoss")
    # выход в хаб: пандус 4 → 8, синие ящики поперёк
    ramp(r, -111, -104, -4, 3, 4, "E")
    floor(r, -103, -71, -4, 3, 8)
    crates(r, -90, 8, -3, 270, 3)


def river():
    r = "river"
    obj(r, "PlayerSpawn", (-80, 8, -56), id="spawn", yaw=270, height=2)
    # спуск от хаба: на запад и пандусом вниз 8 → 3
    floor(r, -95, -71, -60, -53, 8)
    floor(r, -95, -88, -68, -61, 8)
    ramp(r, -95, -88, -78, -69, 3, "N")
    floor(r, -95, -88, -109, -79, 3)
    # верхний плёс 70×50, К3
    floor(r, -160, -90, -160, -110, 3)
    bonfire(r, (-120, 3, -125))                     # К3
    # петля 2: верхняя тропа на 7 над плёсом, спрыгнуть к К3 (4 куба)
    ramp(r, -168, -161, -128, -121, 3, "N")
    floor(r, -168, -161, -120, -102, 7)
    floor(r, -160, -100, -109, -102, 7)
    # камни-брод: камни 3×3 с промежутками 2
    for i in range(11):
        x, z = -166 - 5 * i, -143 + (1 if i % 2 else -1)
        floor(r, x - 1, x + 1, z - 1, z + 1, 3, rim=False)
    floor(r, -160, -160, -151, -137, 3, rim=False)  # края у брода без бортика
    # запруда 40×40 — арена элиты, плотина через реку (вода z −175…−162)
    floor(r, -260, -221, -160, -121, 3)
    floor(r, -221, -221, -151, -139, 3, rim=False)
    hint(r, (-240, 3, -140), "gbElite")
    floor(r, -245, -238, -175, -161, 3)
    # южный берег, уровень 4
    floor(r, -255, -200, -200, -176, 4)
    floor(r, -199, -121, -200, -193, 4)
    bonfire(r, (-240, 4, -198), before_boss=True)
    # петля 1: бревно через реку к К3, дверь открывается с юга
    floor(r, -131, -128, -192, -161, 4)
    row(r, "ShortcutDoor", range(-130, -128), [-188], 4, yaw=180, height=3)
    # мыс с кинжалами — арена босса 50×50 на уровне 11
    ramp(r, -255, -242, -230, -201, 4, "W")
    floor(r, -305, -256, -230, -181, 11, rim=False)
    hint(r, (-280, 11, -205), "gbBoss")
    pedestal(r, (-290, 11, -228), "daggers", yaw=180)
    # ущелье прямо за постаментом: 11 клеток, дно на уровне 1 (с 10 кубов — смерть)
    floor(r, -305, -256, -241, -231, 1)
    vclimb(r, 2, -292, -230, 1, 10)                 # вниз по стене мыса (грань −Z)
    # скальная тропа на уровне 8 по южному краю, подъём из ущелья дорожкой с поворотом
    floor(r, -305, -256, -260, -242, 8, rim=False)
    climb(r, 0, [(-286, 1, -242), (-286, 2, -242), (-286, 3, -242), (-286, 4, -242),
                 (-285, 4, -242), (-284, 4, -242), (-284, 5, -242), (-284, 6, -242), (-284, 7, -242)])
    floor(r, -255, -161, -260, -253, 8)
    ramp(r, -160, -151, -260, -253, 3, "W")         # вниз на восток к концу реки
    # конец реки: плот, кольца через воду к церкви
    floor(r, -150, -121, -260, -253, 3)
    floor(r, -120, -87, -260, -235, 3, rim=False)
    hint(r, (-114, 3, -245), "gbRaft")
    floor(r, -120, -117, -248, -243, 3, rim=False, color="lilac")   # плот у причала (заглушка)
    rings(r, (-104, 3, -260), (-104, 3, -274), [(-104, -267, 8)])
    # срезка в хаб: тоннель на восток и на север, дверь в хаб открывается с этой стороны
    floor(r, -86, -1, -252, -245, 3)
    floor(r, -8, -1, -244, -91, 3)
    ramp(r, -8, -1, -90, -81, 3, "N")
    floor(r, -8, -1, -80, -71, 8)
    # тайник 2: остров ниже по течению, только на плоту
    floor(r, -300, -261, -300, -267, 3)


def church():
    r = "church"
    obj(r, "PlayerSpawn", (-104, 3, -280), id="spawn", yaw=180, height=2)
    floor(r, -112, -96, -288, -274, 3)              # причал
    floor(r, -112, -96, -274, -274, 3, rim=False)
    floor(r, -130, -91, -328, -289, 4)              # церковный двор 40×40 — арена элиты
    hint(r, (-110, 4, -308), "gbElite")
    floor(r, -120, -101, -340, -329, 4)             # притвор, К7 у двери босса
    bonfire(r, (-110, 4, -334), before_boss=True)
    floor(r, -140, -97, -385, -341, 4)              # неф 44×44 — арена босса, кадило
    hint(r, (-118, 4, -363), "gbBoss")
    hint(r, (-118, 4, -380), "gbCenser")
    # петля 1: боковая капелла → дверь к К7
    floor(r, -160, -131, -320, -300, 4)
    floor(r, -160, -153, -336, -321, 4)
    floor(r, -152, -121, -336, -331, 4)
    row(r, "ShortcutDoor", [-121], range(-335, -331), 4, yaw=270, height=3)
    # петля 2: крипта вдоль восточной стены, дверь к К7
    floor(r, -90, -83, -336, -300, 4)
    floor(r, -100, -91, -336, -331, 4)
    row(r, "ShortcutDoor", [-100], range(-335, -331), 4, yaw=90, height=3)
    # задняя дверь: терновник, тропа на восток и на север к тоннелю реки (там терновник ещё раз)
    floor(r, -96, -90, -370, -363, 4)
    thorns(r, [-96], range(-369, -363), 4)
    floor(r, -89, -9, -370, -363, 4)
    floor(r, -8, -1, -370, -253, 4)
    thorns(r, range(-7, -1), [-256], 4)


def oldcastle():
    r = "oldcastle"
    obj(r, "PlayerSpawn", (95, 8, 0), id="spawn", yaw=90, height=2)
    floor(r, 71, 89, -4, 3, 8)                      # из хаба
    floor(r, 90, 159, -25, 24, 8)                   # двор 70×50
    # стена кинжалов 6 кубов на галерею
    floor(r, 90, 199, 25, 30, 14)                   # галерея на стене
    vclimb(r, 2, 125, 25, 8, 13)
    # кузница 26×26, К4; лифт-срезка во двор у выхода в хаб (Ш2)
    floor(r, 90, 115, 31, 56, 14)
    bonfire(r, (104, 14, 44))                       # К4
    hint(r, (108, 14, 50), "gbSmith")
    link(r, "Lift", (93, 14, 28), (93, 8, 20), two_way=True)
    # донжон 34×34 — элита с ключом от кладбища
    ramp(r, 200, 203, 25, 30, 14, "E")
    floor(r, 204, 241, 25, 30, 16)
    floor(r, 212, 219, 31, 39, 16)
    floor(r, 200, 233, 40, 73, 16)
    obj(r, "EnemySpawn", (216, 16, 60), item="elite_sword", key="hub/keydoor_1", yaw=180, aggroRadius=10.5)
    # петля 2: из донжона во внутренний двор и дверью в кузницу
    floor(r, 151, 199, 50, 55, 16)
    ramp(r, 147, 150, 50, 55, 14, "E")
    floor(r, 120, 146, 40, 64, 14)
    floor(r, 116, 119, 45, 50, 14)
    row(r, "ShortcutDoor", [116], range(46, 50), 14, yaw=90, height=3)
    # большой зал за кузницей — арена босса
    floor(r, 98, 105, 57, 69, 14)
    floor(r, 90, 139, 70, 105, 14)
    hint(r, (115, 14, 88), "gbBoss")
    # предмостная башня: красный мост на восток в New castle (пропасть x 280…287)
    floor(r, 234, 241, -4, 24, 16)
    floor(r, 242, 279, -10, 9, 16)
    floor(r, 279, 279, -2, 2, 16, rim=False)
    obj(r, "DrawBridge", (288, 16, -1), id="drawbridge_newcastle", height=4)
    # северный уступ: сюда прилетают кольца с колокольни
    floor(r, 226, 233, 74, 89, 16)
    floor(r, 226, 249, 90, 103, 16)
    floor(r, 226, 249, 103, 103, 16, rim=False)


def newcastle():
    r = "newcastle"
    obj(r, "PlayerSpawn", (296, 16, 0), id="spawn", yaw=90, height=2)
    floor(r, 288, 309, -10, 9, 16)                  # конец моста, К9
    floor(r, 288, 288, -2, 2, 16, rim=False)
    bonfire(r, (298, 16, 6))                        # К9
    floor(r, 310, 315, -4, 3, 16)                   # ворота: решётка открывается со двора (срезка к К9)
    row(r, "ShortcutDoor", [312], range(-3, 3), 16, yaw=90, height=3)
    floor(r, 316, 365, -25, 24, 16)                 # двор 50×50 — арена элиты
    hint(r, (340, 16, 0), "gbElite")
    # петля К9: стены → спрыгнуть во двор (4 куба)
    ramp(r, 302, 309, 10, 17, 16, "N")
    floor(r, 302, 315, 18, 32, 20)
    floor(r, 316, 365, 25, 32, 20)
    # «экзамен»: ящики → стена кинжалов → кольца → терновник → подъём
    floor(r, 366, 385, -4, 3, 16)
    crates(r, 375, 16, -3, 270, 3)
    floor(r, 386, 405, -4, 3, 21)
    floor(r, 405, 405, -2, 2, 21, rim=False)
    vclimb(r, 3, 386, 0, 16, 20)
    rings(r, (405, 21, 0), (414, 21, 0), [(409, 0, 25)])
    floor(r, 414, 433, -4, 3, 21)
    floor(r, 414, 414, -2, 2, 21, rim=False)
    thorns(r, [425], range(-3, 3), 21)
    ramp(r, 434, 451, -4, 3, 21, "E")
    floor(r, 452, 471, -10, 9, 30)                  # К10 перед троном
    bonfire(r, (462, 30, 0))                        # К10
    link(r, "Lift", (468, 30, -8), (300, 16, -8), two_way=True)   # Ш7: лифт к К9
    floor(r, 458, 465, 10, 19, 30)
    floor(r, 437, 486, 20, 69, 30)                  # тронный зал 50×50 — финальный босс
    hint(r, (461, 30, 45), "gbBoss")
    floor(r, 458, 465, 70, 85, 30)                  # закрытый ход к секретному боссу
    row(r, "ShortcutDoor", range(459, 465), [72], 30, yaw=0, height=3)
    hint(r, (461, 30, 80), "gbSecretBoss")


def cemetery():
    r = "cemetery"
    obj(r, "PlayerSpawn", (0, 8, 75), id="spawn", yaw=0, height=2)
    floor(r, -13, 12, 71, 90, 8)                    # ворота
    floor(r, -35, 34, 91, 160, 8)                   # аллеи склепов
    for cx in (-28, -12, 4, 20):
        for cz in (98, 116, 134, 150):
            solid(r, cx, cx + 5, cz, cz + 7, 8, 11)  # склепы 6×8, высота 4
    floor(r, -20, 19, 161, 200, 8)                  # площадь — арена элиты
    hint(r, (0, 8, 180), "gbElite")
    # оссуарий — арена босса, КБ в преддверии; часовня с К5 за ним
    ramp(r, -4, 3, 197, 200, 8, "N")
    bonfire(r, (8, 8, 196), before_boss=True)
    floor(r, -25, 24, 201, 249, 10)
    hint(r, (0, 10, 225), "gbBoss")
    floor(r, 25, 58, 210, 243, 10)                  # часовня 34×34
    floor(r, 25, 58, 210, 210, 10, rim=False)
    bonfire(r, (45, 10, 230))                       # К5
    hint(r, (35, 10, 236), "gbShuanggou")
    # провал рухнувшего склепа 10 клеток, по кольцам к калитке-срезке у ворот (Ш3)
    rings(r, (40, 10, 210), (40, 10, 199), [(37, 205, 13)])
    floor(r, 30, 47, 185, 199, 10, rim=False)
    floor(r, 40, 47, 101, 184, 10)
    ramp(r, 40, 47, 97, 100, 8, "N")
    floor(r, 40, 47, 75, 96, 8)
    floor(r, 13, 39, 75, 82, 8)
    row(r, "ShortcutDoor", [13], range(76, 82), 8, yaw=90, height=3)
    # петля 2: из часовни на террасу за оссуарием и спрыгнуть на площадь (2 куба, назад не забраться)
    floor(r, 40, 47, 244, 251, 10)
    floor(r, -42, 58, 251, 258, 10)
    floor(r, -42, -36, 193, 250, 10)
    floor(r, -42, -21, 193, 200, 10)
    floor(r, -21, -21, 193, 200, 10, rim=False)
    # западная стена 8 кубов: дорожка кинжалов к Colliseum
    floor(r, -61, -36, 120, 127, 8)
    # тьма с терновником на северо-восток (к колокольне)
    floor(r, 59, 80, 220, 227, 10)
    thorns(r, [70], range(221, 227), 10)
    hint(r, (76, 10, 224), "gbDarkness")
    # северный обрыв: красный мост через пропасть 8 к тайнику 3
    floor(r, -24, -18, 258, 258, 10, rim=False)
    obj(r, "DrawBridge", (-20, 10, 267), id="drawbridge_secret3", yaw=270, height=4)
    floor(r, -50, -1, 267, 302, 10)                 # тайник 3 (секрет)
    floor(r, -24, -18, 267, 267, 10, rim=False)


def colliseum():
    r = "colliseum"
    floor(r, -90, -62, 110, 140, 16)                # площадка подъёма
    vclimb(r, 1, -62, 124, 8, 15)                   # стена кинжалов с кладбища (грань +X)
    obj(r, "PlayerSpawn", (-80, 16, 125), id="spawn", yaw=270, height=2)
    link(r, "Lift", (-66, 16, 116), (-58, 8, 123), two_way=True)   # Ш4: лифт вниз на кладбище
    ramp(r, -98, -91, 130, 137, 16, "W")
    floor(r, -130, -99, 130, 137, 20)
    floor(r, -150, -131, 130, 170, 20)              # ворота, К6
    bonfire(r, (-140, 20, 140))                     # К6
    floor(r, -200, -151, 161, 210, 20)              # арена 50×50: волны, приз — палка
    hint(r, (-175, 20, 185), "gbStick")
    hint(r, (-160, 20, 168), "gbMerchant")
    # трибуны по кругу: подъём с арены и калитка к К6
    ramp(r, -208, -201, 161, 168, 20, "N")
    floor(r, -208, -201, 169, 217, 24)
    floor(r, -200, -135, 211, 217, 24)
    ramp(r, -142, -135, 203, 210, 20, "N")
    floor(r, -142, -135, 171, 202, 20)
    row(r, "ShortcutDoor", range(-141, -135), [172], 20, yaw=0, height=3)


def belltower():
    r = "belltower"
    floor(r, 81, 130, 200, 249, 10)                 # тёмная аллея — арена элиты
    hint(r, (84, 10, 224), "gbDarkness")
    hint(r, (105, 10, 225), "gbElite")
    floor(r, 131, 170, 200, 239, 10)                # подножие, К8
    bonfire(r, (150, 10, 220))                      # К8
    obj(r, "PlayerSpawn", (145, 10, 215), id="spawn", yaw=90, height=2)
    # башня: ядро 24×24 до 34, вокруг кольцо-пандус шириной 6 (юг → восток → север → запад)
    x0, z0 = 171, 203
    floor(r, x0 + 6, x0 + 29, z0 + 6, z0 + 29, 34)  # верх: площадка колокола (арена босса)
    hint(r, (x0 + 18, 34, z0 + 18), "gbBoss")
    pedestal(r, (x0 + 18, 34, z0 + 24), "shotgun")
    floor(r, x0, x0 + 5, z0, z0 + 5, 10)
    ramp(r, x0 + 6, x0 + 17, z0, z0 + 5, 10, "E")
    floor(r, x0 + 18, x0 + 35, z0, z0 + 5, 16)
    ramp(r, x0 + 30, x0 + 35, z0 + 6, z0 + 17, 16, "N")
    floor(r, x0 + 30, x0 + 35, z0 + 18, z0 + 35, 22)
    ramp(r, x0 + 18, x0 + 29, z0 + 30, z0 + 35, 22, "W")
    floor(r, x0 + 6, x0 + 17, z0 + 30, z0 + 35, 28)
    floor(r, x0, x0 + 5, z0 + 18, z0 + 35, 28)
    ramp(r, x0, x0 + 5, z0 + 6, z0 + 17, 28, "S")   # 28 → 34 к югу, с верха пандуса — шаг на ядро
    bonfire(r, (x0 + 2, 28, z0 + 24), before_boss=True)
    # балкон: цепочка колец на юг к северному уступу Old castle
    floor(r, x0 + 36, x0 + 45, z0 + 18, z0 + 27, 22, rim=False)
    rings(r, (x0 + 40, 22, z0 + 18), (240, 16, 103), [(216, 183, 24), (221, 160, 22), (226, 125, 20)], two_way=False)
    # виадук с красным мостом в хаб (Ш6): мост поднят с этой стороны, дробовик роняет его к хабу
    floor(r, 67, 150, 192, 199, 10)
    floor(r, 67, 74, 70, 191, 10)
    ramp(r, 67, 74, 66, 69, 8, "N")
    floor(r, 67, 74, 45, 65, 8)
    floor(r, 67, 67, 50, 54, 8, rim=False)
    obj(r, "DrawBridge", (67, 8, 51), id="drawbridge_hub", height=4)


# =====================================================================================================================

def build_blocks():
    blocks = {r: [] for r in REGIONS}

    def nh(x, z):
        c = cols.get((x, z))
        return c["h"] if c else 0

    for (x, z), c in cols.items():
        h, r = c["h"], c["region"]
        if h <= 0:
            h = c["h"] = 1
        bottom = min(min(nh(x + 1, z), nh(x - 1, z), nh(x, z + 1), nh(x, z - 1)), h - 1)
        color = c["color"] or ""
        for y in range(max(0, bottom), h):
            blocks[r].append((x, y, z, "F", 0, color if y == h - 1 else ""))
        top_y = h
        if c["top"]:
            shape, rot = c["top"]
            blocks[r].append((x, h, z, shape, rot, ""))
            top_y = h + 1
        if c["rim"] and any((x + dx, z + dz) not in cols for dx, dz in ((1, 0), (-1, 0), (0, 1), (0, -1))):
            for y in range(top_y, top_y + RIM):
                blocks[r].append((x, y, z, "F", 0, ""))
    for (x, y, z, s, rot, color, r) in extra:
        blocks[r].append((x, y, z, s, rot, color or ""))
    # дубли (поздний перекрывает ранний)
    out = {}
    for r, bl in blocks.items():
        d = {}
        for b in bl:
            d[(b[0], b[1], b[2])] = b
        out[r] = list(d.values())
    return out


def shift(cell, off):
    x, y, z = map(int, cell.split(","))
    return "%d,%d,%d" % (x - off[0], y, z - off[1])


def main():
    hub()
    tutor()
    river()
    church()
    oldcastle()
    newcastle()
    cemetery()
    colliseum()
    belltower()
    blocks = build_blocks()
    for (a, b), n in overlaps.items():
        print(f"ВНИМАНИЕ: {b} перекрыл {a}: {n} клеток")

    manifest = {"format": 1, "name": "Мир (грейбокс)", "start": START, "regions": []}
    total = 0
    for r, (name, title) in REGIONS.items():
        bl = blocks[r]
        ox, oz = min(b[0] for b in bl), min(b[2] for b in bl)
        off = (ox, oz)

        def bs(b):
            x, y, z, s, rot, color = b
            t = f"{x - ox},{y},{z - oz},{s},{rot}"
            return t + ("," + color if color else "")

        objs = []
        for o in objects[r]:
            o = dict(o)
            o["cell"] = shift(o["cell"], off)
            objs.append(o)
        pts = []
        for p in points[r]:
            p = dict(p)
            p["cell"] = shift(p["cell"], off)
            pts.append(p)
        cls = [{"id": c["id"], "face": c["face"], "cells": [shift(x, off) for x in c["cells"]]} for c in climbs[r]]
        level = {
            "format": 7,
            "name": f"World_{name}",
            "floors": [{"id": "f0", "name": "Этаж 0"}],
            "blocks": [bs(b) for b in sorted(bl, key=lambda b: (b[1], b[2], b[0]))],
            "objects": objs,
            "points": pts,
            "props": [],
            "zones": [],
            "cutZones": [],
            "climbs": cls,
        }
        path = os.path.join(LEVELS, f"World_{name}.json")
        with open(path, "w", encoding="utf-8", newline="\n") as f:
            json.dump(level, f, ensure_ascii=False, indent=1)
            f.write("\n")
        manifest["regions"].append({"id": r, "level": f"VoxelLevels/World_{name}", "offset": f"{ox},0,{oz}"})
        total += len(bl)
        print(f"{name:10s} offset {ox:5d},{oz:5d}  blocks {len(bl):6d}  objects {len(objs):3d}  points {len(pts)}  climbs {len(cls)}")
    os.makedirs(os.path.dirname(WORLD), exist_ok=True)
    with open(WORLD, "w", encoding="utf-8", newline="\n") as f:
        json.dump(manifest, f, ensure_ascii=False, indent=2)
        f.write("\n")
    print("total blocks", total)


if __name__ == "__main__":
    main()
