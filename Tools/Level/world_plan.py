"""План мира −25% (итерация после фидбэка 17.12): раскладка в клетках и карта сверху Docs/WorldPlan.

Данные (SHAPES, GATES, LINKS, FIRES, ITEMS) — основа для перестройки make_world_greybox.py; уровни скрипт не трогает.
Запуск: python Tools/Level/world_plan.py — проверяет проходимость плана, печатает длины путей, пишет Docs/WorldPlan/map.png
и Docs/WorldPlan/plan.json (для страницы). x — на восток, z — на север, 1 клетка = 1 куб.
"""
import heapq
import json
import math
import os
import sys

import numpy as np
from PIL import Image
from scipy import ndimage as nd

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
OUT = os.path.join(ROOT, "Docs", "WorldPlan")
SCALE = 1.12     # общий масштаб раскладки: комнаты и расстояния, ширина троп не меняется
X0, X1, Z0, Z1 = -263, 375, -168, 188
W, H = X1 - X0 + 1, Z1 - Z0 + 1

# --- формы -----------------------------------------------------------------------------------------------------------
# blob — природная площадка с неровным краем; rect — постройка (прямые углы, поворот в градусах); path — тропа, высота
# меняется от начала к концу на открытой части. Площадки рисуются первыми, тропы заполняют только пустое.
SHAPES = []
LAKES = []   # горное озеро: вода внутри скал, только на плоту
DECOR = []   # непроходимые постройки: склепы, башни
GATES = []   # преграда поперёк тропы: предмет, подпись, угол черты
LINKS = []   # переход: (a, b, предмет, подпись, вид)
FIRES = {}   # код: (x, z, имя)
ITEMS = []   # (x, z, код, имя)
POI = {}     # точки для проверки
GROUP = (0, 0, 0, 0, 0)   # поворот и сдвиг группы форм: центр x, z, градусы, dx, dz


def group(cx=0, cz=0, ang=0, dx=0, dz=0):
    global GROUP
    GROUP = (cx, cz, ang, dx, dz)


def T(x, z):
    cx, cz, a, dx, dz = GROUP
    a = math.radians(a)
    x, z = x - cx, z - cz
    return (round((cx + x * math.cos(a) - z * math.sin(a) + dx) * SCALE, 1), round((cz + x * math.sin(a) + z * math.cos(a) + dz) * SCALE, 1))


def blob(loc, x, z, rx, rz, h, seed=0.0, amp=0.1, rot=0):
    x, z = T(x, z)
    SHAPES.append(dict(t="blob", loc=loc, x=x, z=z, rx=rx * SCALE, rz=rz * SCALE, h=h, seed=seed, amp=amp, rot=rot + GROUP[2]))


def rect(loc, x, z, w, d, h, rot=0):
    x, z = T(x, z)
    SHAPES.append(dict(t="rect", loc=loc, x=x, z=z, w=w * SCALE, d=d * SCALE, h=h, rot=rot + GROUP[2]))


def decor(x, z, w, d, h, rot=0):
    x, z = T(x, z)
    DECOR.append(dict(x=x, z=z, w=w, d=d, h=h, rot=rot + GROUP[2]))


def path(loc, pts, w, h0, h1=None, over=False):
    """over — прорезать по площадкам (пандус внутри или на стыке)."""
    SHAPES.append(dict(t="path", loc=loc, pts=[T(*p) for p in pts], w=w, h0=h0, h1=h0 if h1 is None else h1, over=over))


def fire(k, x, z, name):
    FIRES[k] = (*T(x, z), name)


def item(k, x, z, name):
    ITEMS.append((*T(x, z), k, name))


def poi(k, x, z):
    POI[k] = T(x, z)


def gate(x, z, item, title, ang=0, r=5):
    x, z = T(x, z)
    GATES.append(dict(x=x, z=z, item=item, title=title, ang=ang + GROUP[2], r=r))


def link(a, b, item, title, kind, via=(), abs_b=None):
    LINKS.append(dict(a=T(*a), b=abs_b or T(*b), item=item, title=title, kind=kind, via=[T(*v) for v in via]))


def layout():
    # Хаб
    blob("hub", 0, 0, 37, 35, 14, 1.3, 0.11)
    fire("К2", 9, -9, "Белая башня")
    decor(0, 1, 7, 7, 43)
    poi("старт", -172, -2)
    # Tutor: прежняя планировка, уменьшен, без уступа-петли
    blob("tutor", -172, -2, 8, 7, 10, 0.4, 0.12)
    path("tutor", [(-172, 0), (-178, 18), (-172, 38), (-158, 51), (-138, 44), (-128, 36)], 6, 10, 12)
    blob("tutor", -156, 74, 10, 9, 12, 2.0, 0.12)
    rect("tutor", -126, 32, 26, 25, 12, 6)
    blob("tutor", -127, -5, 14, 13, 12, 0.9, 0.1)
    path("tutor", [(-126, 22), (-127, 2)], 6, 12)
    blob("tutor", -88, 3, 17, 16, 12, 1.7, 0.09)
    path("tutor", [(-118, -8), (-96, 0)], 7, 12)
    path("tutor", [(-134, -2), (-152, 2), (-166, 18), (-176, 22)], 5, 12, 11)
    path("tutor", [(-76, 3), (-56, 5), (-34, 2)], 7, 12, 14)
    fire("К1", -122, 36, "Зал меча")
    fire("КБ Tutor", -109, -5, "Перед стражем Tutor")
    item("М", -130, 27, "меч")
    item("Щ", -122, 27, "щит")
    gate(-126, 15, "меч", "ящики", 0)
    gate(-62, 4, "меч", "ящики", 90)
    gate(-157, 8, "дверь", "срезка Tutor", 60)
    poi("тайник 1", -156, 74)
    link((-158, 49), (-157, 67), "шуангоу", "кольца к тайнику 1", "rings")
    # Река
    path("river", [(-22, -26), (-29, -44), (-34, -60), (-38, -74)], 7, 14, 3)
    blob("river", -42, -84, 22, 20, 3, 0.8, 0.14, 12)
    blob("river", -82, -112, 18, 16, 3, 2.2, 0.15)
    path("river", [(-48, -98), (-60, -110), (-70, -113)], 5, 3)
    blob("river", -112, -87, 9, 9, 3, 1.1, 0.14)
    path("river", [(-94, -117), (-112, -112), (-117, -100), (-113, -90)], 7, 3)
    path("river", [(-60, -82), (-76, -82), (-92, -83), (-106, -86)], 5, 3)
    blob("river", -141, -87, 20, 17, 9, 3.0, 0.15, -10)
    path("river", [(-113, -87), (-128, -87)], 9, 3, 9, over=True)
    path("river", [(-166, -71), (-143, -66), (-122, -61), (-106, -55)], 10, 3)
    path("river", [(-155, -55), (-141, -53), (-124, -49)], 9, 8)
    path("river", [(-111, -44), (-100, -40)], 8, 8)
    blob("river", -82, -30, 14, 9, 3, 1.9, 0.15, 10)
    path("river", [(-101, -40), (-92, -38), (-82, -32)], 7, 8, 3, over=True)
    path("river", [(-88, -30), (-106, -30), (-122, -31)], 6, 3)
    path("river", [(-74, -29), (-56, -24), (-32, -16)], 6, 3, 14)
    path("river", [(-50, -70), (-64, -62), (-82, -53), (-101, -41)], 5, 3, 8)
    fire("К3", -46, -80, "У запруды")
    fire("КБ реки", -113, -88, "Тропа к мысу")
    item("К", -146, -76, "кинжалы")
    gate(-27, -38, "меч", "ящики", 15)
    gate(-84, -82, "дверь", "срезка: К3 → тропа к мысу", 90)
    gate(-90, -48, "дверь", "срезка: К3 → конец реки", 60)
    gate(-48, -22, "дверь", "срезка: хаб → конец реки", 70)
    link((-147, -73), (-147, -67), "кинжалы", "спуск 6 кубов", "climb")
    link((-131, -64), (-133, -52), "кинжалы", "подъём 5 кубов", "climb")
    link((-121, -48), (-110, -44), "кинжалы", "горизонтальная дорожка над обрывом", "traverse")
    poi("конец реки", -82, -30)
    poi("тропа за ущельем", -104, -42)
    # Церковь
    blob("church", -177, -58, 10, 12, 7, 0.6, 0.12)
    blob("church", -203, -68, 15, 14, 7, 2.4, 0.1)
    path("church", [(-184, -62), (-192, -65)], 7, 7)
    path("church", [(-208, -58), (-213, -46), (-208, -34), (-198, -30)], 6, 7, 8)
    rect("church", -190, -27, 32, 27, 8, 0)
    path("church", [(-180, -50), (-184, -38)], 5, 7, 8)
    path("church", [(-176, -22), (-160, -23), (-140, -27), (-120, -31)], 5, 8, 3)
    blob("church", -176, -106, 9, 8, 3, 1.5, 0.14)
    fire("К7", -177, -56, "Вход в церковь")
    item("Кд", -200, -20, "кадило")
    gate(-183, -42, "дверь", "срезка: К7 → дверь главного зала", 10)
    gate(-166, -23, "кадило", "терновник", 90)
    link((-154, -55), (-168, -57), "шуангоу", "кольца к церкви", "rings")
    link((-121, -33), (-169, -51), "палка", "плот к церкви", "raft", [(-140, -39), (-158, -42)])
    poi("тайник 2", -176, -106)
    poi("зал церкви", -190, -27)
    link((-176, -68), (-176, -99), "палка", "плот к тайнику 2", "raft", [(-168, -84)])
    # Старый замок: вся группа повёрнута, чтобы цепочка на восток не шла по линейке
    group(62, 0, -12)
    path("oldcastle", [(20, 5), (34, 6), (52, 3), (72, 0)], 8, 14, 16)
    blob("oldcastle", 90, -1, 24, 18, 16, 2.1, 0.12)
    rect("oldcastle", 108, 21, 84, 6, 20, 0)
    rect("oldcastle", 78, 32, 18, 17, 20, 0)
    rect("oldcastle", 84, 58, 33, 25, 20, 0)
    path("oldcastle", [(80, 38), (82, 48)], 6, 20)
    rect("oldcastle", 110, 41, 18, 16, 20, 0)
    path("oldcastle", [(84, 35), (104, 38)], 5, 20)
    rect("oldcastle", 157, 38, 26, 24, 22, 0)
    path("oldcastle", [(143, 21), (150, 24), (156, 32)], 7, 20, 22, over=True)
    path("oldcastle", [(148, 42), (116, 42)], 5, 22, 20)
    path("oldcastle", [(160, 48), (155, 64), (156, 76)], 7, 22)
    blob("oldcastle", 156, 82, 9, 8, 22, 0.5, 0.12)
    path("oldcastle", [(160, 28), (172, 16), (182, 4)], 8, 22)
    rect("oldcastle", 186, 2, 22, 14, 22, 0)
    fire("К4", 77, 33, "Кузница")
    item("кл", 157, 41, "ключ от кладбища")
    gate(98, 37, "дверь", "срезка: К4 → вершина замка", 80)
    link((100, 13), (100, 20), "кинжалы", "подъём 4 куба", "climb")
    link((78, 11), (78, 21), "дверь", "лифт: хаб → К4", "lift")
    poi("кольца замка", 156, 88)
    poi("конец моста", 197, 2)
    # Новый замок
    group(0, 0, 0, -3, -28)
    blob("newcastle", 216, 2, 9, 9, 22, 1.2, 0.1)
    blob("newcastle", 246, 2, 19, 18, 24, 3.3, 0.11)
    path("newcastle", [(219, 2), (232, 2)], 7, 22, 24, over=True)
    path("newcastle", [(214, 8), (219, 24), (234, 30), (247, 18)], 7, 22, 25)
    path("newcastle", [(260, 8), (278, 14), (290, 24), (293, 38)], 7, 24, 40)
    blob("newcastle", 294, 46, 10, 9, 40, 0.7, 0.1)
    path("newcastle", [(294, 52), (291, 64), (290, 76)], 7, 40, 48)
    rect("newcastle", 290, 91, 38, 34, 48, -8)
    decor(303, 101, 5, 5, 69, -8)
    poi("трон", 290, 88)
    poi("двор К9", 246, 2)
    poi("секретный босс", 214, 60)
    path("newcastle", [(273, 94), (262, 96)], 6, 48)
    path("newcastle", [(252, 98), (243, 102)], 7, 48)
    path("newcastle", [(231, 106), (222, 106), (212, 99)], 7, 46, 42)
    LAKES.append((*T(213, 87), 17, 14))
    rect("newcastle", 214, 60, 32, 28, 42, 14)
    fire("К9", 215, 5, "Мост в крепость")
    fire("К10", 294, 46, "Перед тронным залом")
    gate(226, 2, "дверь", "ворота: К9 → двор", 90)
    gate(266, 95, "ключи", "дверь на 3 ключа тайников", 90)
    gate(218, 104, "кадило", "терновник", 60)
    link((208, 2), None, "дробовик", "красный мост", "bridge", abs_b=POI["конец моста"])
    link((263, 96), (251, 98), "кинжалы", "горизонтальная дорожка", "traverse")
    link((244, 102), (231, 106), "шуангоу", "кольца", "rings")
    link((211, 98), (212, 74), "палка", "плот через горное озеро", "raft")
    # Кладбище
    group()
    path("cemetery", [(0, 34), (0, 46), (-2, 56)], 7, 14, 18)
    blob("cemetery", -2, 60, 15, 8, 18, 0.9, 0.12)
    path("cemetery", [(-10, 62), (-15, 72), (-12, 82)], 7, 18, 22)
    blob("cemetery", -4, 92, 23, 18, 22, 2.7, 0.14, 15)
    for k, (x, z) in enumerate([(-18, 97), (-12, 86), (-6, 101), (0, 91), (6, 98), (9, 84), (-21, 88), (14, 93), (-3, 81), (-12, 104)]):
        decor(x, z, 2 + k % 2, 3, 24, k * 37 % 90 - 30)
    blob("cemetery", 27, 112, 15, 14, 22, 0.3, 0.12)
    path("cemetery", [(10, 102), (22, 110)], 9, 22)
    rect("cemetery", 60, 117, 34, 29, 24, -6)
    path("cemetery", [(36, 114), (50, 116)], 8, 22, 24, over=True)
    blob("cemetery", 88, 112, 12, 12, 24, 1.4, 0.12)
    path("cemetery", [(74, 115), (84, 113)], 7, 24)
    path("cemetery", [(76, 94), (66, 86), (50, 76), (30, 66), (8, 60)], 6, 22, 18)
    blob("cemetery", 92, 142, 12, 10, 24, 2.9, 0.13)
    poi("тайник 3", 92, 142)
    fire("КБ кладбища", 37, 113, "Вход в склеп")
    fire("К5", 90, 114, "Окраина кладбища")
    item("Ш", 84, 118, "шуангоу")
    gate(0, 44, "ключ", "дверь на ключ", 0)
    gate(16, 62, "дверь", "срезка: хаб → К5", 75)
    link((82, 103), (75, 93), "шуангоу", "кольца через провал", "rings")
    link((90, 122), (91, 134), "дробовик", "красный мост к тайнику 3", "bridge")
    # Колокольня
    path("belltower", [(98, 111), (112, 108), (122, 106)], 6, 24)
    blob("belltower", 130, 104, 16, 15, 24, 2.4, 0.12)
    blob("belltower", 157, 101, 11, 13, 24, 0.8, 0.1)
    path("belltower", [(142, 103), (152, 102)], 8, 24)
    rect("belltower", 182, 101, 30, 30, 24, 8)
    group(182, 101, 8)
    rect("belltower", 182, 101, 17, 17, 40)
    path("belltower", [(170, 103), (170, 90), (181, 89.5), (194, 90), (194, 101), (194, 112), (182, 113), (171, 112), (171, 106)], 5, 24, 39, over=True)
    path("belltower", [(169, 106), (178, 105)], 3, 39, 40, over=True)
    group()
    path("belltower", [(160, 100), (171, 100)], 6, 24)
    path("belltower", [(155, 79), (136, 80), (110, 83), (84, 80), (62, 66), (44, 46), (31, 32), (20, 22)], 7, 22, 14)
    fire("К8", 157, 104, "Подножие колокольни")
    fire("КБ колокольни", 174, 111, "Под площадкой колокола")
    item("Д", 182, 101, "дробовик")
    gate(108, 109, "кадило", "терновник, тёмный проход", 75)
    link((156, 89), (155, 81), "дробовик", "красный мост: хаб → К8", "bridge")
    link((180, 88), None, "босс", "кольца после босса", "rings", abs_b=POI["кольца замка"])
    # Колизей
    path("colliseum", [(-25, 92), (-35, 92)], 6, 22)
    blob("colliseum", -49, 93, 9, 9, 30, 1.0, 0.12)
    path("colliseum", [(-56, 96), (-68, 103)], 7, 30, 34)
    blob("colliseum", -74, 106, 9, 9, 34, 0.3, 0.1)
    blob("colliseum", -104, 98, 28, 24, 38, 1.1, 0.03)
    blob("colliseum", -104, 98, 21, 17, 34, 1.1, 0.03)
    path("colliseum", [(-74, 102), (-84, 99), (-92, 98)], 6, 34, over=True)
    path("colliseum", [(-74, 100), (-79, 91), (-88, 83), (-96, 78)], 5, 34, 38, over=True)
    path("colliseum", [(-114, 106), (-122, 111)], 5, 34, 38, over=True)
    blob("colliseum", -104, 65, 9, 6, 26, 2.2, 0.15)
    blob("colliseum", -92, 55, 8, 6, 15, 1.2, 0.15)
    blob("colliseum", -78, 46, 8, 6, 3, 2.9, 0.15)
    blob("hub", -46, 30, 8, 6, 3, 0.4, 0.15)
    path("hub", [(-42, 28), (-30, 20), (-22, 12)], 6, 3, 14)
    fire("К6", -74, 108, "Ворота арены")
    item("П", -104, 99, "палка")
    link((-35, 92), (-41, 92), "кинжалы", "подъём 8 кубов", "climb")
    link((-105, 76), (-105, 69), "кинжалы", "спуск к воде тремя стенами", "climb")
    link((-99, 61), (-96, 58), "кинжалы", "", "climb")
    link((-87, 52), (-83, 49), "кинжалы", "", "climb")
    poi("выход Колизея", -105, 76)
    gate(-88, 83, "дверь", "срезка: К6 → выход к плоту", 70, 4)
    link((-72, 43), (-52, 32), "палка", "плот к хабу", "raft")


# --- растр -----------------------------------------------------------------------------------------------------------
gz, gx = np.mgrid[Z0:Z1 + 1, X0:X1 + 1].astype(float)
hgt = np.full((H, W), np.nan)
built = np.zeros((H, W), bool)
LOCS = ["hub", "tutor", "river", "church", "oldcastle", "newcastle", "cemetery", "colliseum", "belltower"]
loc = np.full((H, W), -1)


def spline(pts, step=0.25):
    """Гладкая кривая через точки (Catmull–Rom)."""
    p = [pts[0]] + list(pts) + [pts[-1]]
    out = []
    for i in range(1, len(p) - 2):
        a, b, c, d = (np.array(q, float) for q in p[i - 1:i + 3])
        n = max(2, int(np.hypot(*(c - b)) / step))
        for k in range(n):
            t = k / n
            out.append(0.5 * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (3 * b - a - 3 * c + d) * t ** 3))
    out.append(np.array(pts[-1], float))
    return np.array(out)


def raster():
    noise = nd.gaussian_filter(np.random.default_rng(7).standard_normal((H, W)), 4.5)
    noise /= noise.std()
    for s in SHAPES:
        if s["t"] == "path":
            continue
        a = math.radians(s["rot"])
        dx, dz = gx - s["x"], gz - s["z"]
        u, v = dx * math.cos(a) + dz * math.sin(a), -dx * math.sin(a) + dz * math.cos(a)
        if s["t"] == "rect":
            m = (np.abs(u) <= s["w"] / 2) & (np.abs(v) <= s["d"] / 2)
        else:
            th = np.arctan2(v / s["rz"], u / s["rx"])
            k = 1 + s["amp"] * (0.6 * np.sin(2 * th + s["seed"] * 3) + 0.5 * np.sin(3 * th + s["seed"] * 7)
                                + 0.3 * np.sin(5 * th + s["seed"] * 11)) + noise * 1.1 / max(s["rx"], s["rz"])
            m = np.hypot(u / s["rx"], v / s["rz"]) <= k
        hgt[m], loc[m], built[m] = s["h"], LOCS.index(s["loc"]), s["t"] == "rect"
    for s in SHAPES:
        if s["t"] != "path":
            continue
        c = spline(s["pts"])
        ix = np.clip(np.rint(c[:, 0] - X0).astype(int), 0, W - 1)
        iz = np.clip(np.rint(c[:, 1] - Z0).astype(int), 0, H - 1)
        free = np.isnan(hgt[iz, ix]) | s["over"]
        d = np.concatenate([[0], np.cumsum(np.hypot(*np.diff(c, axis=0).T))])
        if not free.any():
            continue
        # высота меняется только там, где тропа идёт по воздуху между площадками; 2 клетки у краёв — ровные
        lo, hi = d[free][0] + 1.5, d[free][-1] - 1.5
        t = np.clip((d - lo) / max(1, hi - lo), 0, 1)
        hc = np.rint(s["h0"] + (s["h1"] - s["h0"]) * t)
        best = np.full((H, W), 1e9)
        bh = np.zeros((H, W))
        for i in range(0, len(c), 2):
            x, z = c[i]
            r = int(s["w"]) + 2
            xa, za = max(0, int(x - X0) - r), max(0, int(z - Z0) - r)
            sl = (slice(za, za + 2 * r + 2), slice(xa, xa + 2 * r + 2))
            q = np.hypot(gx[sl] - x, gz[sl] - z)
            better = q < best[sl]
            best[sl][better] = q[better]
            bh[sl][better] = hc[i]
        wide = 0 if s["over"] else np.clip(0.4 + noise * 0.8, -0.4, 2)     # природная тропа то шире, то уже
        m = (best <= s["w"] / 2 + wide) & (np.isnan(hgt) | s["over"])
        hgt[m], loc[m] = bh[m], LOCS.index(s["loc"])
    for s in DECOR:
        a = math.radians(s["rot"])
        dx, dz = gx - s["x"], gz - s["z"]
        m = (np.abs(dx * math.cos(a) + dz * math.sin(a)) <= s["w"] / 2) & (np.abs(-dx * math.sin(a) + dz * math.cos(a)) <= s["d"] / 2)
        m &= ~np.isnan(hgt)
        hgt[m], built[m] = s["h"], True


# --- проверка --------------------------------------------------------------------------------------------------------
def snap(p, r=6):
    """Ближайшая клетка пола к точке."""
    x, z = p
    b = None
    for dz in range(-r, r + 1):
        for dx in range(-r, r + 1):
            i, j = int(z - Z0 + dz), int(x - X0 + dx)
            if 0 <= i < H and 0 <= j < W and not np.isnan(hgt[i, j]):
                d = math.hypot(dx, dz)
                if b is None or d < b[0]:
                    b = (d, (i, j))
    assert b, "нет пола у %s" % (p,)
    return b[1]


def barrier_cells():
    out = {}
    for g in GATES:
        a = math.radians(g["ang"])
        ux, uz = math.cos(a), math.sin(a)
        for k in np.arange(-g["r"] - 2, g["r"] + 2.1, 0.4):
            for w in (-0.5, 0, 0.5):
                x, z = g["x"] + ux * k - uz * w, g["z"] + uz * k + ux * w
                out[(int(round(z - Z0)), int(round(x - X0)))] = g["item"]
    return out


def route(a, b, have, bars):
    """Кратчайший путь: шаг вверх до 1, вниз до 4; преграды и переходы — только со своим предметом."""
    s, t = snap(a), snap(b)
    jump = {}
    for l in LINKS:
        if l["item"] in have:
            p, q = snap(l["a"]), snap(l["b"])
            w = math.hypot(p[0] - q[0], p[1] - q[1])
            jump.setdefault(p, []).append((q, w))
            jump.setdefault(q, []).append((p, w))
    dist, prev, heap = {s: 0}, {}, [(0, s)]
    while heap:
        d, n = heapq.heappop(heap)
        if n == t:
            r = [n]
            while r[-1] != s:
                r.append(prev[r[-1]])
            return d, r[::-1]
        if d > dist[n]:
            continue
        i, j = n
        nx = list(jump.get(n, []))
        for di in (-1, 0, 1):
            for dj in (-1, 0, 1):
                q = (i + di, j + dj)
                if (di or dj) and 0 <= q[0] < H and 0 <= q[1] < W and not np.isnan(hgt[q]):
                    if bars.get(q, None) is not None and bars[q] not in have:
                        continue
                    up = hgt[q] - hgt[n]
                    if -4 <= up <= 1:
                        nx.append((q, math.hypot(di, dj)))
        for q, w in nx:
            if d + w < dist.get(q, 1e9):
                dist[q], prev[q] = d + w, n
                heapq.heappush(heap, (d + w, q))
    return None, []


ALL = {"меч", "кинжалы", "шуангоу", "кадило", "дробовик", "палка", "ключ", "ключи", "дверь", "босс"}


def F(k):
    return FIRES[k][:2]


def I(k):
    return next(i[:2] for i in ITEMS if i[2] == k)


def check():
    bars = barrier_cells()
    ok = True
    # порядок: предмет → что должно быть достижимо и что ещё закрыто (двери-срезки закрыты)
    order = [("меч", set(), [I("М")], [F("К2")]),
             ("кинжалы", {"меч"}, [I("К"), F("КБ реки")], [POI["тропа за ущельем"], I("кл")]),
             ("ключ", {"меч", "кинжалы"}, [I("кл"), F("К4"), POI["конец реки"]], [F("К5"), F("К7"), F("К6")]),
             ("шуангоу", {"меч", "кинжалы", "ключ"}, [I("Ш"), F("К6"), I("П")], [F("К7"), F("К8")]),
             ("кадило", {"меч", "кинжалы", "ключ", "шуангоу"}, [I("Кд"), POI["тайник 1"]], [F("К8"), F("К9")]),
             ("дробовик", {"меч", "кинжалы", "ключ", "шуангоу", "кадило"}, [I("Д")], [F("К9"), POI["тайник 3"]]),
             ("финал", {"меч", "кинжалы", "ключ", "шуангоу", "кадило", "дробовик"}, [F("К9"), POI["трон"], POI["тайник 3"]],
              [POI["секретный босс"], POI["тайник 2"]]),
             ("секрет", {"меч", "кинжалы", "ключ", "шуангоу", "кадило", "дробовик", "палка"}, [POI["тайник 2"]], [POI["секретный босс"]]),
             ("всё", ALL, [POI["секретный босс"], POI["кольца замка"]], [])]
    start = POI["старт"]
    for name, have, yes, no in order:
        for p in yes:
            if route(start, p, have, bars)[0] is None:
                ok = False
                print("НЕ ДОЙТИ", name, p)
                break
        for p in no:
            if route(start, p, have, bars)[0] is not None:
                ok = False
                print("ОБХОД", name, p)
    legs = [("Хаб → первый зал реки", F("К2"), F("К3"), {"меч"}, 238),
            ("Хаб → конец реки по срезке", F("К2"), POI["конец реки"], {"меч", "дверь"}, None),
            ("Хаб → вход в склеп", F("К2"), F("КБ кладбища"), {"меч", "ключ"}, 266),
            ("Окраина кладбища → Колизей", F("К5"), F("К6"), {"меч", "кинжалы", "ключ", "шуангоу", "дверь"}, 307),
            ("Колокольня → хаб по мосту", F("К8"), F("К2"), {"дробовик", "меч"}, 384),
            ("Кузница → мост в Новый замок", F("К4"), F("К9"), {"меч", "кинжалы", "дробовик"}, 242),
            ("Костёр у мыса → вход в церковь", F("КБ реки"), F("К7"), {"меч", "кинжалы", "шуангоу"}, 340)]
    res = []
    for n, a, b, have, old in legs:
        d, _ = route(a, b, have, bars)
        res.append((n, old, d and round(d)))
    loops = [("К3", "тропа к мысу", F("К3"), F("КБ реки"), {"меч"}),
             ("К3", "конец реки", F("К3"), POI["конец реки"], {"меч", "кинжалы"}),
             ("К2 (хаб)", "конец реки", F("К2"), POI["конец реки"], {"меч", "кинжалы"}),
             ("К7", "главный зал церкви", F("К7"), POI["зал церкви"], set()),
             ("К2 (хаб)", "кузница", F("К2"), F("К4"), {"кинжалы"}),
             ("К2 (хаб)", "окраина кладбища", F("К2"), F("К5"), {"ключ", "шуангоу"}),
             ("К6", "плот из Колизея", F("К6"), POI["выход Колизея"], set()),
             ("К9", "двор Нового замка", F("К9"), POI["двор К9"], set())]
    lres = []
    for k, to, a, b, have in loops:
        d0, _ = route(a, b, have, bars)
        d1, _ = route(a, b, have | {"дверь"}, bars)
        lres.append((k, to, d0 and round(d0), d1 and round(d1)))
    main = []
    for a, b, have in ((start, I("М"), set()), (I("М"), F("К2"), {"меч"}), (F("К2"), F("К3"), {"меч"}),
                       (F("К3"), I("К"), {"меч"}), (I("К"), F("К2"), {"меч", "кинжалы", "дверь"}),
                       (F("К2"), I("кл"), {"меч", "кинжалы"}), (I("кл"), F("К2"), {"меч", "кинжалы", "дверь"}),
                       (F("К2"), I("Ш"), {"ключ"}), (I("Ш"), F("К2"), {"ключ", "шуангоу", "дверь"}),
                       (F("К2"), I("Кд"), {"шуангоу", "кинжалы", "дверь"}), (I("Кд"), F("К2"), {"кадило", "дверь"}),
                       (F("К2"), I("Д"), {"шуангоу", "кадило", "ключ", "дверь"}), (I("Д"), F("К9"), ALL),
                       (F("К9"), POI["трон"], {"дробовик", "дверь"})):
        d, r = route(a, b, have, bars)
        if d is None:
            ok = False
            print("НЕТ ОСНОВНОГО ПУТИ", a, b)
        main.append([(j + X0, i + Z0) for i, j in r])
    return ok, res, lres, main


# --- картинка --------------------------------------------------------------------------------------------------------
RAMP = [(3, (183, 205, 160)), (8, (206, 214, 170)), (14, (233, 222, 186)), (20, (226, 201, 158)), (24, (212, 180, 138)),
        (34, (186, 152, 120)), (40, (168, 136, 118)), (48, (150, 122, 116))]


def draw(S=4):
    """Рельеф: цвет — высота, свет с северо-запада, тень и пена на воде."""
    hs = np.kron(np.nan_to_num(hgt, nan=0)[::-1], np.ones((S, S)))
    land = np.kron((~np.isnan(hgt))[::-1], np.ones((S, S), bool))
    # край природы сгладить, у построек — точные прямые стены
    land2 = nd.gaussian_filter(land.astype(float), S * 0.8) > 0.5
    py, px = np.mgrid[0:H * S, 0:W * S].astype(np.float32)
    cx, cz = (px + 0.5) / S + X0 - 0.5, Z1 + 0.5 - (py + 0.5) / S
    for s in SHAPES:
        if s["t"] == "rect":
            a = math.radians(s["rot"])
            dx, dz = cx - s["x"], cz - s["z"]
            land2 |= (np.abs(dx * math.cos(a) + dz * math.sin(a)) <= s["w"] / 2) & (np.abs(-dx * math.sin(a) + dz * math.cos(a)) <= s["d"] / 2)
    idx = nd.distance_transform_edt(~land, return_distances=False, return_indices=True)
    hs = np.where(land2, hs[tuple(idx)], 0)
    col = np.stack([np.interp(hs, [r[0] for r in RAMP], [r[1][k] for r in RAMP]) for k in range(3)], -1)
    grain = nd.gaussian_filter(np.random.default_rng(3).standard_normal(hs.shape), S * 1.5)
    col += (grain / grain.std() * 2.2)[..., None]
    # скос света
    soft = nd.gaussian_filter(hs, S * 0.7)
    gy, gx_ = np.gradient(soft)
    sh = np.clip((gx_ + gy) * 0.9 * (4 / S), -1, 1) * -1
    col *= (1 - 0.0 + np.clip(-sh, 0, 1) * 0.16 - np.clip(sh, 0, 1) * 0.42)[..., None]
    # тени от высокого на низкое
    shade = np.zeros_like(hs, bool)
    for k in range(1, 12):
        sh_ = np.roll(np.roll(hs, k * S // 2, 0), k * S // 2, 1)
        shade |= sh_ - hs > k * 1.2 + 1.5
    d = nd.distance_transform_edt(~land2) / S
    water = np.stack([np.interp(d, [0, 1.2, 4, 14, 45], v) for v in ((226, 176, 150, 128, 112), (240, 211, 192, 174, 160), (245, 232, 220, 208, 198))], -1)
    wave = nd.gaussian_filter(np.random.default_rng(5).standard_normal(hs.shape), (S * 1.2, S * 5))
    water += (wave / wave.std() * 2.0)[..., None]
    # отмель вокруг суши: декор под водой, ходить нельзя
    reef = nd.gaussian_filter(nd.zoom(nd.gaussian_filter((~np.isnan(hgt))[::-1].astype(float), 9)
                                      + 0.05 * nd.gaussian_filter(np.random.default_rng(9).standard_normal((H, W)), 5) * 12, S, order=1), S)
    k = np.clip((reef - 0.2) / 0.16, 0, 1)[..., None] * 0.55
    water = water * (1 - k) + np.array([196, 214, 190]) * k
    out = np.where(land2[..., None], col, water)
    for x, z, rx, rz in LAKES:
        e = np.hypot((cx - x) / rx, (cz - z) / rz) + 0.05 * np.sin(5 * np.arctan2(cz - z, cx - x) + 1)
        rock = (e < 1.2) & ~land2
        out[rock] = np.array([132, 112, 110]) * 1.0
        lake = (e < 1) & ~land2
        out[lake] = water[lake] * 0.4 + np.array([126, 176, 206]) * 0.6
    f = nd.gaussian_filter(shade.astype(float), S * 0.6)
    out *= (1 - f * np.where(land2, 0.24, 0.2))[..., None]
    edge = land2 & ~nd.binary_erosion(land2, iterations=max(1, S // 3))
    out[edge] = out[edge] * 0.72
    return Image.fromarray(np.clip(out, 0, 255).astype(np.uint8))


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    layout()
    raster()
    ok, legs, loops, mroute = check()
    os.makedirs(OUT, exist_ok=True)
    draw().save(os.path.join(OUT, "map.png"), optimize=True)
    Image.fromarray((~np.isnan(hgt))[::-1]).save(os.path.join(OUT, "mask.png"), optimize=True)
    total = sum(sum(math.hypot(a[0] - b[0], a[1] - b[1]) for a, b in zip(r, r[1:])) for r in mroute)
    json.dump(dict(box=[X0, X1, Z0, Z1], gates=GATES, links=LINKS, fires=FIRES, items=ITEMS, legs=legs, loops=loops,
                   main=[[p for p in r[::4]] + [r[-1]] for r in mroute if r], total=round(total),
                   floor=int((~np.isnan(hgt)).sum())),
              open(os.path.join(OUT, "plan.json"), "w", encoding="utf-8"), ensure_ascii=False, default=int)
    print("проходимость:", "сходится" if ok else "ОШИБКИ", "| основной путь", round(total), "| клеток пола", int((~np.isnan(hgt)).sum()))
    for r in legs + loops:
        print(" ", r)
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
