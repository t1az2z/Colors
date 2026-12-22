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
from PIL import Image, ImageDraw
from scipy import ndimage as nd

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
OUT = os.path.join(ROOT, "Docs", "WorldPlan")
ROOM = 1.232     # размеры комнат: 1.12 из первой версии плана и ещё +10%; координаты и ширина троп — прямо в клетках
X0, X1, Z0, Z1 = -236, 284, -146, 176
W, H = X1 - X0 + 1, Z1 - Z0 + 1

# --- формы -----------------------------------------------------------------------------------------------------------
# blob — природная площадка с неровным краем; rect — постройка (прямые углы, поворот в градусах); path — тропа, высота
# меняется от начала к концу на открытой части. Площадки рисуются первыми, тропы заполняют только пустое.
SHAPES = []
BEACHES = []  # номера троп-пляжей: песок, к воде сходит до 0.5, со стороны воды нет бортика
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
    return (round((cx + x * math.cos(a) - z * math.sin(a) + dx), 1), round((cz + x * math.sin(a) + z * math.cos(a) + dz), 1))


def blob(loc, x, z, rx, rz, h, seed=0.0, amp=0.1, rot=0):
    x, z = T(x, z)
    SHAPES.append(dict(t="blob", loc=loc, x=x, z=z, rx=rx * ROOM, rz=rz * ROOM, h=h, seed=seed, amp=amp, rot=rot + GROUP[2]))


def rect(loc, x, z, w, d, h, rot=0):
    x, z = T(x, z)
    SHAPES.append(dict(t="rect", loc=loc, x=x, z=z, w=w * ROOM, d=d * ROOM, h=h, rot=rot + GROUP[2]))


def poly(loc, pts, h):
    """Площадка по нарисованному автором контуру: точки в клетках, углы сглаживаются; h — число или уклон [(z, высота), ...]."""
    SHAPES.append(dict(t="poly", loc=loc, pts=[T(*p) for p in pts], h=h))


def wall(pts, h, w=3):
    """Стена внутри локации: ломаная толщиной w, верх на высоте h."""
    DECOR.append(dict(t="wall", pts=[T(*p) for p in pts], w=w, h=h))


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
    # Срезки по образцу К4: костёр → комната → следующая комната, из неё дверь обратно к костру и выход дальше.
    # Хаб
    blob("hub", 0, 0, 25.5, 24, 14, 1.3, 0.1)
    fire("К2", 8, -8, "Белая башня")
    decor(0, 1, 7, 7, 43)
    poi("старт", -172, 62)
    # Tutor: зал К1 по контуру автора, костёр в горловине у двери; ящики слева → комната → комната → вход к боссу, сюда же выходит дверь
    blob("tutor", -172, 62, 8, 7, 10, 0.4, 0.12)
    path("tutor", [(-172, 64), (-166, 76), (-150, 78), (-132, 70), (-116, 58)], 6, 10, 12)
    blob("tutor", -162, 104, 10, 9, 12, 2.0, 0.12)
    poly("tutor", [(-127, 58), (-127, 45), (-124, 39.5), (-117.5, 37.5), (-107, 37), (-101.5, 34.5), (-97, 29), (-94.5, 23), (-84.5, 23),
                   (-77, 25.5), (-70, 30), (-64, 37), (-60.5, 45), (-60.5, 53), (-64, 59), (-70, 62), (-87, 63), (-101, 64.5),
                   (-115, 64.5), (-123, 62)], 12)
    blob("tutor", -138, 28, 10.5, 10.5, 12, 2.6, 0.1)
    path("tutor", [(-97, 31.5), (-106, 31), (-116, 31), (-124, 31.5), (-134, 33)], 5, 12)
    blob("tutor", -112, 11, 14, 13, 12, 0.9, 0.08)
    path("tutor", [(-132, 22), (-122, 14)], 7, 12)
    path("tutor", [(-89, 26), (-88.5, 18), (-88, 9)], 7, 12)
    blob("tutor", -60, 9, 17, 16, 12, 1.7, 0.08)
    path("tutor", [(-102, 9), (-76, 10)], 8, 12)
    path("tutor", [(-46, 10), (-36, 8), (-24, 5)], 7, 12, 14)
    fire("К1", -88, 31, "Зал меча")
    item("М", -112, 49, "меч")
    item("Щ", -103, 49, "щит")
    gate(-107, 31, "меч", "ящики", 90)
    gate(-35, 8, "меч", "ящики", 90)
    gate(-88.5, 17.5, "дверь", "срезка: К1 → вход к боссу Tutor", 0)
    poi("перед боссом Tutor", -87, 10)
    poi("тайник 1", -162, 104)
    link((-157, 80), (-160, 94), "шуангоу", "кольца к тайнику 1", "rings")
    # Река у самой воды (вода 0.35): залы 1–2, К3 → комната → комната у мыса, дверь к К3; пологий подъём до 8 к арене босса,
    # обрыв в песчаную низину у воды (упал — погиб или почти погиб), подъём на кинжалах до 8 и спуск к воде и причалу.
    path("river", [(-12, -24), (-7, -35), (-12, -46), (-20, -56)], 7, 14, 2)
    blob("river", -22, -72, 22, 20, 2, 0.8, 0.12, 12)
    blob("river", -62, -108, 18, 16, 1, 2.2, 0.13)
    path("river", [(-38, -86), (-50, -98)], 7, 2, 1)
    blob("river", -72, -70, 12, 11.5, 1, 1.1, 0.12)
    path("river", [(-66, -94), (-70, -80)], 7, 1)
    path("river", [(-44, -70), (-64, -70)], 6, 2, 1)
    blob("river", -121, -72, 20, 17, 8, 3.0, 0.13, -10)
    path("river", [(-82, -71), (-104, -72)], 9, 1, 8, over=True)
    path("river", [(-144, -48), (-126, -45), (-104, -43), (-90, -41)], 10, 1)
    BEACHES.append(len(SHAPES) - 1)
    path("river", [(-133, -32), (-122, -31), (-110, -30)], 9, 8)
    path("river", [(-91, -30), (-84, -30)], 8, 8)
    blob("river", -62, -30, 14, 9, 1, 1.9, 0.13, 8)
    path("river", [(-88, -30), (-78, -30), (-66, -30)], 7, 8, 1, over=True)
    path("river", [(-62, -27), (-61, -19)], 8, 1, over=True)          # причал у воды
    BEACHES.append(len(SHAPES) - 1)
    path("river", [(-52, -31), (-43, -37), (-33, -36), (-28, -26), (-20, -12)], 6, 1, 14)
    path("river", [(-40, -56), (-50, -48), (-58, -38)], 6, 2, 1)
    fire("К3", -20, -68, "У запруды")
    item("К", -124, -60, "кинжалы")
    gate(-14, -36, "меч", "ящики", 10)
    gate(-54, -70, "дверь", "срезка: К3 → комната у мыса", 90)
    gate(-48, -50, "дверь", "срезка: К3 → конец реки", 50)
    gate(-38, -37, "дверь", "срезка: хаб → конец реки", 90)
    link((-125, -55), (-125, -47), "кинжалы", "спуск 7 кубов", "climb")
    link((-116, -42), (-117, -34), "кинжалы", "подъём 7 кубов", "climb")
    link((-107, -30), (-94, -30), "кинжалы", "горизонтальная дорожка над обрывом", "traverse")
    poi("перед боссом реки", -72, -70)
    poi("конец реки", -62, -30)
    poi("тропа за ущельем", -90, -30)
    # Церковь
    blob("church", -160, -32, 10, 12, 7, 0.6, 0.1)
    blob("church", -195, -38, 15, 14, 7, 2.4, 0.08)
    path("church", [(-168, -34), (-182, -36)], 7, 7)
    path("church", [(-194, -26), (-190, -14), (-186, -6)], 7, 7, 8)
    rect("church", -174, 6, 32, 27, 8, 0)
    path("church", [(-162, -24), (-164, -6)], 6, 7, 8)
    path("church", [(-163, 13), (-152, 19), (-142, 26)], 6, 8, 12, over=True)     # от кадила прямо в первую комнату Tutor
    path("church", [(-153, -26), (-151, -13), (-151, 0)], 5, 7, 1)     # от К7 вниз к причалу
    BEACHES.append(len(SHAPES) - 1)
    path("church", [(-188, -49), (-174, -51), (-159, -50)], 6, 7, 1)   # вдоль обрыва к причалу тайника 2
    BEACHES.append(len(SHAPES) - 1)
    blob("church", -164, -80, 9, 8, 1, 1.5, 0.12)
    wall([(-155.5, -9), (-155.5, 8)], 12, 3)      # стена зала над причалом
    wall([(-158, -9), (-158, -22)], 10, 2)         # и между дорогой в зал и спуском: у каждой свой уклон
    fire("К7", -160, -32, "Вход в церковь")
    item("Кд", -184, 14, "кадило")
    gate(-163, -14, "дверь", "срезка: К7 → дверь главного зала", 0)
    gate(-154, 18, "кадило", "терновник: церковь → Tutor", 120, 4)
    link((-135, -32), (-153, -35), "шуангоу", "кольца к церкви", "rings")
    link((-61, -20), (-152, -2), "палка", "плот к церкви", "raft")
    poi("тайник 2", -164, -80)
    poi("зал церкви", -174, 6)
    link((-159, -50), (-164, -73), "палка", "плот к тайнику 2", "raft")
    # Старый замок по рисунку автора: нижний двор → подъём на кинжалах → комната у обрыва → К4 → зал змейкой → вершина
    # (дверь к К4) → арена с ключом; от К4 лифт в хаб, кольца и мост — на самой арене.
    poly("oldcastle", [(25.7, -17.7), (39.5, -26), (54.2, -34.9), (60.1, -37.9), (61.9, -47.2), (73.9, -51.7), (73.9, -67.1), (66.1, -67.1), (47.3, -72.3), (30.6, -72.8), (18.8, -63), (17.3, -51.2), (19.8, -41.3), (17.3, -26.5), (18.8, -20.6)], [(-36, 16), (-25, 14)])
    poly("oldcastle", [(37, 13.4), (44.4, 14.1), (58.2, 14.7), (70, 13.9), (73, 12.9), (73, 3), (69.5, -4.4), (61.6, -7.8), (67, -22.6), (75.9, -34.4), (96.6, -41.3), (105.5, -48.2), (107.4, -59), (99.6, -69.4), (85.8, -70.9), (73.9, -67.4), (73.9, -51.7), (62.1, -47.2), (60.6, -31.5), (57.2, -23.6), (48.8, -11.7), (46.8, -6), (37, -5.3)], 20)
    poly("oldcastle", [(73, 13.9), (72, 19.3), (82.8, 22.5), (93.6, 21.3), (103.5, 15.8), (118.3, 5), (129.6, 3.5), (140.9, 3.5), (147.3, 0.1), (148.3, -9.8), (148.3, -26.5), (143.9, -36.9), (127.1, -42.8), (113.8, -42.8), (96.6, -41.3), (75.9, -34.4), (67, -22.6), (62.1, -8.3), (69.5, -4.4), (73, 3)], 22)
    path("oldcastle", [(68.5, 8), (73, 8), (78.9, 8)], 7, 20, 22, over=True)
    path("oldcastle", [(61.1, -1.4), (65.6, -6.8), (70, -15.7)], 8, 20, 22, over=True)
    wall([(48.3, -6.8), (48.8, -11.7), (57.2, -23.6), (60.6, -31.5), (62.1, -47.4)], 26)
    wall([(61.6, -7.8), (67, -22.6), (75.9, -34.4), (85.8, -38.8), (98.6, -42.1), (101.5, -43.5)], 26)
    wall([(72.8, 15.3), (73, 11.7)], 26)
    wall([(73, 3.8), (71.5, -0.4), (69.5, -4.4), (73.9, -4.6), (85.3, -4.4)], 26)
    wall([(101.5, -2.9), (111.9, -3.4), (113.3, -21.6), (113.8, -43.3)], 26)
    wall([(74.4, -4.9), (75.4, -15.7), (76.9, -24.1), (83.8, -25.7), (93.6, -25.7)], 26)
    wall([(113.3, -15.7), (98.6, -15.7), (84.8, -15.7)], 26)
    wall([(75.1, -57.6), (83.8, -57.6), (92.7, -57.6)], 24)
    poi("вершина замка", 92, 8)
    fire("К4", 50, 5, "Кузница")
    item("кл", 131, -16, "ключ от кладбища")
    gate(73, 8, "дверь", "срезка: К4 → вершина замка", 90)
    link((69, -61.5), (79, -62), "кинжалы", "подъём 4 куба", "climb")
    link((41, 4), (28, 3), "дверь", "лифт: хаб → К4", "lift")
    poi("кольца замка", 136, -4)
    poi("конец моста", 146, -16)
    # Новый замок
    blob("newcastle", 168, -16, 9, 9, 22, 1.2, 0.08)
    blob("newcastle", 184, 13, 11, 9, 22, 2.2, 0.1)
    path("newcastle", [(172, -8), (178, 5)], 7, 22)
    blob("newcastle", 208, -20, 19, 18, 24, 3.3, 0.09)
    path("newcastle", [(186, 8), (200, -8)], 7, 22, 24, over=True)
    path("newcastle", [(172, -17), (192, -18)], 7, 22, 24, over=True)
    path("newcastle", [(222, -14), (238, -8), (245, 6), (244, 22)], 7, 24, 40)
    blob("newcastle", 243, 30, 10, 9, 40, 0.7, 0.1)
    path("newcastle", [(242, 34), (240, 46), (238, 60)], 7, 40, 48)
    rect("newcastle", 236, 78, 38, 34, 48, -8)
    decor(252, 92, 5, 5, 69, -8)
    poi("трон", 236, 76)
    poi("двор К9", 206, -20)
    path("newcastle", [(218, 92), (206, 94.5)], 6, 48)
    path("newcastle", [(198, 97), (190, 101)], 7, 48)
    path("newcastle", [(180, 108), (174, 103), (172, 91)], 7, 46, 42)
    LAKES.append((*T(184, 80), 17, 15))
    rect("newcastle", 190, 48, 32, 28, 42, 14)
    poi("секретный босс", 190, 46)
    fire("К9", 168, -16, "Мост в крепость")
    fire("К10", 243, 30, "Перед тронным залом")
    gate(182, -18, "дверь", "ворота: К9 → двор", 90)
    gate(212, 93, "ключи", "дверь на 3 ключа тайников", 90)
    gate(175, 104, "кадило", "терновник", -30)
    link((158, -16), None, "дробовик", "красный мост", "bridge", abs_b=POI["конец моста"])
    link((204, 94.5), (195, 98), "кинжалы", "горизонтальная дорожка", "traverse")
    link((190, 101), (181, 107), "шуангоу", "кольца", "rings")
    link((173, 90), (187, 64), "палка", "плот через горное озеро", "raft", [(182, 82)])
    # Кладбище по рисунку автора: один остров, стены делят его на коридоры. Костёр → левый коридор → вниз к двери 1 →
    # средний двор → правый коридор → дверь 2 у костра → двор босса, шуангоу → кольца → верхний двор → кольца → К5.
    # Из К5 вниз по кольцам в каморку с дверью 3 — короткая дорога назад к хабу.
    path("cemetery", [(0, 25), (0, 32), (0, 38)], 7, 14, 15)
    poly("cemetery", [(3.8, 34), (-12.1, 34), (-16, 42.4), (-28.9, 53.7), (-38.7, 66.6), (-43.3, 79.4), (-43.3, 92.3), (-38.2, 99.7), (-28.9, 105.1), (-20, 107.9), (-9.1, 109.3), (3.8, 112), (9.7, 115), (14.6, 120.4), (18.6, 126.4), (26.5, 127.1), (35.4, 123.9), (45.3, 121.4), (47.7, 116), (56.1, 105.1), (63.5, 96.2), (66, 84.4), (63, 74.5), (62.5, 67.1), (70.9, 65.6), (77.9, 65.8), (81.8, 61.6), (82.6, 56.7), (78.9, 49.8), (71.9, 42.4), (67, 40.9), (56.1, 39.1), (43.3, 35.5), (35.4, 32), (25.5, 28), (18.6, 28.2), (12.6, 31.5)],
         [(33, 14), (46, 16), (60, 18), (80, 22)])
    poly("cemetery", [(48.7, 115.5), (50.7, 121.9), (54.2, 128.3), (63, 128.6), (72.9, 126.4), (89.7, 125.4), (95.2, 122.4), (96.4, 118.5), (94.2, 107.1), (91.2, 97.2), (83.8, 91.3), (77.4, 90.3), (77.4, 85.9), (81.3, 82.4), (81.8, 77.5), (79.8, 73.7), (67.5, 73.7), (65.5, 78.4), (66, 84.4), (63.5, 96.2), (56.1, 105.1)], 24)
    blob("cemetery", 102, 76, 12, 12, 24, 1.4, 0.1)
    poly("cemetery", [(92.7, 71.5), (98.1, 61.6), (95.2, 52.3), (89.7, 47.3), (77.4, 44.1), (80, 50.3), (83.1, 57.7), (86.6, 67.1)], 24)
    wall([(-21.9, 82.4), (-20, 75.5), (-12.1, 62.6), (-7.1, 51.3), (-2.4, 50.1)], 27)
    wall([(-9.1, 110.1), (-3.2, 97.2), (0.3, 83.4), (1.8, 70.5), (2.8, 59.2)], 27)
    wall([(37, 97), (34, 86), (28, 76), (19, 63), (12.6, 50), (7.5, 50.1)], 27)
    wall([(12.5, 49.3), (14.1, 45.3), (14.4, 42.1)], 25)
    wall([(13.3, 33.8), (12.4, 30)], 25)
    wall([(47.9, 121.9), (47.7, 110.1), (56.1, 105.1), (63.5, 96.2), (66, 84.4), (59, 73.5), (46, 63), (34, 51.5), (28, 43), (27, 39)], 28)
    wall([(73.4, 109.6), (78.9, 109.6)], 28)
    wall([(75.9, 109.6), (75.1, 92.3), (77.9, 85.9), (81.8, 82.2)], 28)
    wall([(77.9, 66.1), (72.9, 63.6), (69.5, 60.2), (70.9, 58.2)], 25)
    wall([(77.2, 52), (79.1, 49.6)], 25)
    wall([(77.9, 66.1), (81.3, 62.1), (82.8, 57.2), (79.1, 49.6), (71.9, 41.4), (70, 38.9)], 28)
    for k, (x, z) in enumerate([(-35, 80), (-32, 95), (-20, 93), (-12, 80), (-18, 102), (8, 86), (16, 101), (22, 82), (30, 115), (47, 93), (50, 79), (31, 62)]):
        decor(x, z, 2 + k % 2, 3, 25, k * 37 % 90 - 30)
    blob("cemetery", 117, 111, 12, 10, 24, 2.9, 0.12)
    poi("босс кладбища", 50, 48)
    poi("тайник 3", 117, 111)
    fire("К11", 0, 42, "Ворота кладбища")
    fire("К5", 104, 74, "Окраина кладбища")
    item("Ш", 60, 51, "шуангоу")
    gate(0, 32, "ключ", "дверь на ключ", 0)
    gate(2.5, 50, "дверь", "срезка: К11 → средний двор", 0)
    gate(14, 38, "дверь", "срезка: К11 → шуангоу", 90)
    gate(74, 55, "дверь", "срезка: К5 → К11 и хаб", -45, 3)
    link((67, 64.5), (72, 76.5), "шуангоу", "кольца в верхний двор", "rings")
    link((83.3, 92.8), (94.5, 85.5), "шуангоу", "кольца к К5", "rings")
    link((77.5, 59.7), (90, 70.5), "шуангоу", "кольца: К5 → каморка с дверью", "rings")
    link((105, 89), (111, 101), "дробовик", "красный мост к тайнику 3", "bridge")
    # Колокольня
    path("belltower", [(112, 77), (130, 79)], 7, 24)
    blob("belltower", 142, 79, 16, 14, 24, 2.4, 0.1)
    blob("belltower", 107, 37, 11, 13, 24, 0.8, 0.08)
    path("belltower", [(138, 68), (124, 59), (110, 46)], 8, 24)
    rect("belltower", 142, 30, 30, 30, 24, 8)
    group(142, 30, 8)
    q = lambda *p: [(142 + x * 1.232, 30 + z * 1.232) for x, z in p]
    rect("belltower", 142, 30, 17, 17, 40)
    path("belltower", q((-12, 2), (-12, -11), (-1, -11.5), (12, -11), (12, 0), (12, 11), (0, 12), (-11, 11), (-11, 5)), 5, 24, 39, over=True)
    path("belltower", q((-13, 5), (-4, 4)), 3, 39, 40, over=True)
    group()
    path("belltower", [(114, 32), (127, 31)], 6, 24)
    path("belltower", [(82, 33), (62, 29), (42, 23), (20, 13)], 7, 22, 14)
    fire("К8", 106, 38, "Подножие колокольни")
    fire("КБ колокольни", 133, 41, "Под площадкой колокола")
    item("Д", 142, 30, "дробовик")
    gate(121, 78, "кадило", "терновник, тёмный проход", 90)
    link((94, 34), (83, 33), "дробовик", "красный мост: хаб → К8", "bridge")
    link((140, 14), None, "босс", "кольца после босса", "rings", abs_b=POI["кольца замка"])
    # Колизей
    blob("colliseum", -62, 102, 9, 9, 30, 1.0, 0.1)
    path("colliseum", [(-66, 107), (-76, 122)], 8, 30, 34)
    blob("colliseum", -80, 128, 9, 9, 34, 0.3, 0.08)
    blob("colliseum", -114, 126, 28, 24, 38, 1.1, 0.03)
    blob("colliseum", -114, 126, 21, 17, 34, 1.1, 0.03)
    path("colliseum", [(-77, 131), (-89, 127), (-99, 126)], 6, 34, over=True)
    path("colliseum", [(-77, 128), (-83, 117), (-94, 108), (-104, 101)], 5, 34, 38, over=True)
    path("colliseum", [(-126, 136), (-136, 142)], 5, 34, 38, over=True)
    blob("colliseum", -97, 88, 9, 6, 26, 2.2, 0.12)
    blob("colliseum", -78, 80, 8, 6, 15, 1.2, 0.12)
    blob("colliseum", -57, 71, 7, 6, 3, 2.9, 0.12)
    blob("hub", -44, 42, 8, 6, 3, 0.4, 0.12)
    path("hub", [(-40, 38), (-31, 28), (-17, 15)], 6, 3, 14)
    fire("К6", -80, 131, "Ворота арены")
    item("П", -114, 127, "палка")
    link((-39, 94), (-52, 100), "кинжалы", "подъём 8 кубов", "climb")
    link((-104, 99), (-100, 92), "кинжалы", "спуск к воде тремя стенами", "climb")
    link((-90, 85), (-85, 82), "кинжалы", "", "climb")
    link((-71, 77), (-65, 73), "кинжалы", "", "climb")
    poi("выход Колизея", -104, 100)
    gate(-89, 112, "дверь", "срезка: К6 → выход к плоту", 70, 8)
    link((-54, 65), (-48, 48), "палка", "плот к хабу", "raft")


# --- растр -----------------------------------------------------------------------------------------------------------
gz, gx = np.mgrid[Z0:Z1 + 1, X0:X1 + 1].astype(float)
hgt = np.full((H, W), np.nan)
built = np.zeros((H, W), bool)
LOCS = ["hub", "tutor", "river", "church", "oldcastle", "newcastle", "cemetery", "colliseum", "belltower"]
loc = np.full((H, W), -1)
sid = np.full((H, W), -1)           # номер фигуры SHAPES, которой принадлежит клетка
walls = np.zeros((H, W), bool)     # стены внутри локаций, на карте темнее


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
    for n, s in enumerate(SHAPES):
        if s["t"] == "path":
            continue
        if s["t"] == "poly":
            p = s["pts"]
            c = spline(p[-2:] + p + p[:2])
            on = np.flatnonzero(np.hypot(*(c - np.array(p[0])).T) < 1e-6)
            c = c[on[0]:on[-1]]     # ровно один оборот
            im = Image.new("1", (W, H))
            ImageDraw.Draw(im).polygon([(x - X0, z - Z0) for x, z in c], fill=1)
            m = np.array(im)
            h = s["h"] if np.isscalar(s["h"]) else np.rint(np.interp(gz, *zip(*s["h"])) * 4)[m] / 4
            hgt[m], loc[m], built[m] = h, LOCS.index(s["loc"]), False
            sid[m] = n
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
        sid[m] = n
    for n, s in enumerate(SHAPES):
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
        hc = np.rint((s["h0"] + (s["h1"] - s["h0"]) * t) * 4) / 4     # ступени по 0.25 — шагаются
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
        hgt[m], loc[m], sid[m] = bh[m], LOCS.index(s["loc"]), n
    for s in DECOR:
        if s.get("t") == "wall":
            c = spline(s["pts"])
            m = np.zeros((H, W), bool)
            for x, z in c[::2]:
                m |= np.hypot(gx - x, gz - z) <= s["w"] / 2
            m &= ~np.isnan(hgt)
            hgt[m], walls[m] = s["h"], True
            continue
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
             ("подъём замка", {"меч"}, [F("К2")], [I("кл"), F("К4")]),
             ("кинжалы", {"меч"}, [I("К"), POI["перед боссом реки"]], [POI["тропа за ущельем"], I("кл")]),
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
            ("Хаб → шуангоу по срезке", F("К2"), I("Ш"), {"меч", "ключ", "дверь"}, None),
            ("Окраина кладбища → Колизей", F("К5"), F("К6"), {"меч", "кинжалы", "ключ", "шуангоу", "дверь"}, 307),
            ("Колокольня → хаб по мосту", F("К8"), F("К2"), {"дробовик", "меч"}, 384),
            ("Кузница → мост в Новый замок", F("К4"), F("К9"), {"меч", "кинжалы", "дробовик"}, 242),
            ("Кадило → хаб", I("Кд"), F("К2"), {"меч", "кадило"}, None),
            ("Кинжалы → вход в церковь", I("К"), F("К7"), {"меч", "кинжалы", "шуангоу"}, None)]
    res = []
    for n, a, b, have, old in legs:
        d, _ = route(a, b, have, bars)
        res.append((n, old, d and round(d)))
    loops = [("К1", "вход к боссу Tutor", F("К1"), POI["перед боссом Tutor"], {"меч"}),
             ("К3", "комната перед боссом реки", F("К3"), POI["перед боссом реки"], {"меч"}),
             ("К3", "конец реки", F("К3"), POI["конец реки"], {"меч", "кинжалы"}),
             ("К2 (хаб)", "конец реки", F("К2"), POI["конец реки"], {"меч", "кинжалы"}),
             ("К7", "главный зал церкви", F("К7"), POI["зал церкви"], set()),
             ("К2 (хаб)", "кузница", F("К2"), F("К4"), {"кинжалы"}),
             ("К4", "вершина замка", F("К4"), POI["вершина замка"], set()),
             ("К11", "средний двор кладбища", F("К11"), (8, 62), set()),
             ("К11", "шуангоу", F("К11"), I("Ш"), set()),
             ("К5", "К11 у ворот кладбища", F("К5"), F("К11"), {"шуангоу"}),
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
                       (F("К2"), I("Кд"), {"шуангоу", "кинжалы", "дверь"}), (I("Кд"), F("К2"), {"меч", "кадило", "дверь"}),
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
    wm = nd.gaussian_filter(np.kron(walls[::-1], np.ones((S, S))).astype(float), S * 0.8) > 0.5
    col[wm] = col[wm] * 0.35 + np.array([112, 88, 78]) * 0.65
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
