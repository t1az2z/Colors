"""Проверка проходимости мира по манифесту Configs/World/World.json: что игрок достаёт с каждым набором оружия.

Читает файлы регионов (после ручной правки тоже), складывает мир по сдвигам и считает, куда можно дойти пешком:
шаг вверх до 1 куба, спуск до 4 (с 5 уже больно, с 6 — смерть), прыжок через пустоту до 5 клеток на ту же или
меньшую высоту (до 3 — на куб выше). Преграды: синие ящики (меч), оранжевый барьер-терновник (кадило), двери-срезки
(открываются с лица), дверь на ключ (ключ у врага), красные мосты (дробовик), дорожки кинжалов, кольца (шуангоу),
лифты, плот (палка) — точки Raft. Оружие лежит на постаментах (заглушки шуангоу, палки, кадила — тоже), ключ — предметом
на арене врага, с которого он будет падать.

Печатает, в каком порядке находятся предметы, какие костры доступны на каждом шаге, и чего достичь нельзя.
Строгая: код выхода 1, если что-то не сходится — замок обходится или не открывается и с предметом, оружия нет в
Items.json или в мире, барьер неизвестного цвета, дверь-срезку можно обойти рядом с ней или не открыть (лицо недостижимо),
объект стоит не на полу своей клетки, недоступен костёр или предмет.

    python Tools/Level/check_world_greybox.py
"""
import json
import os
import sys
from collections import deque

ROOT = os.path.normpath(os.path.join(os.path.dirname(__file__), "..", ".."))
CONFIGS = os.path.join(ROOT, "Assets", "StreamingAssets", "Configs")
OUTSIDE = os.path.join(ROOT, "Temp", "world_outside.json")   # пишет make_world_greybox.py; нет файла — проверка пропускается
TOP = {"F": 1.0, "H": 0.5, "S": 0.25, "L": 0.25, "T": 0.75, "X": 0.5, "Q": 0.75}
BARRIER_ITEM = {"orange": "censer", "yellow": "daggers", "green": "shuanggou", "red": "shotgun", "blue": "sword",
                "lilac": "stick"}
LINK_ITEM = {"GrappleAnchor": "shuanggou", "FlailRing": "shuanggou", "Raft": "stick"}
# объекты, которые стоят на полу своей клетки
STANDING = {"Bonfire", "WeaponPedestal", "Item", "PlayerSpawn", "ShortcutDoor", "KeyDoor", "Chest"}
# обход двери: от обратной стороны до лицевой не дальше стольких шагов при закрытой двери
BYPASS_STEPS = 24
STEP_UP, SAFE_DROP, GAP, GAP_UP = 1.0, 4.0, 5, 3


def cell(s, off=(0, 0, 0)):
    x, y, z = (int(v) for v in s.split(","))
    return x + off[0], y + off[1], z + off[2]


def load():
    manifest = json.load(open(os.path.join(CONFIGS, "World", "World.json"), encoding="utf-8-sig"))
    surface, objs, pts, climbs = {}, [], [], []
    for reg in manifest["regions"]:
        off = cell(reg["offset"])
        lvl = json.load(open(os.path.join(CONFIGS, reg["level"] + ".json"), encoding="utf-8-sig"))
        rid = reg["id"]

        def gid(i):
            return i if "/" in i else rid + "/" + i
        for b in lvl["blocks"]:
            p = b.split(",")
            x, y, z = int(p[0]) + off[0], int(p[1]) + off[1], int(p[2]) + off[2]
            if p[3] == "D":
                continue
            s = y + TOP.get(p[3], 1.0)
            if s > surface.get((x, z), -1):
                surface[(x, z)] = s
        for o in lvl.get("objects", []):
            o = dict(o)
            o["id"], o["region"] = gid(o["id"]), rid
            o["cell"] = cell(o["cell"], off)
            if o.get("key"):
                o["key"] = gid(o["key"])
            objs.append(o)
        for p in lvl.get("points", []):
            p = dict(p)
            p["id"], p["region"] = gid(p["id"]), rid
            p["cell"] = cell(p["cell"], off)
            if p.get("targetPoint"):
                p["targetPoint"] = gid(p["targetPoint"])
            pts.append(p)
        for c in lvl.get("climbs", []):
            climbs.append({"id": gid(c["id"]), "face": c["face"], "cells": [cell(x, off) for x in c["cells"]]})
    return manifest, surface, objs, pts, climbs


FACE = {0: (0, 1), 1: (1, 0), 2: (0, -1), 3: (-1, 0)}
STEP = {0: (1, 0), 90: (0, -1), 180: (-1, 0), 270: (0, 1)}
ACROSS = {0: (0, 1), 90: (1, 0), 180: (0, -1), 270: (-1, 0)}


def snap(yaw):
    return int(round((yaw or 0) / 90.0)) % 4 * 90


def main():
    manifest, surface, objs, pts, climbs = load()
    blocked = {}     # (x, z) -> условие прохода: ("item", name) | ("door", id) | ("bridge", id)
    doors, bridges = {}, {}
    pickups = []     # (item, (x, z))
    bonfires = []
    keyline = {}     # id клетки двери на ключ -> id первой клетки её линии
    kd = {o["id"]: o["cell"] for o in objs if o["kind"] == "KeyDoor"}
    for i in kd:
        if i in keyline:
            continue
        stack = [i]
        while stack:
            a = stack.pop()
            keyline[a] = i
            stack += [b for b in kd if b not in keyline and abs(kd[a][0] - kd[b][0]) + abs(kd[a][2] - kd[b][2]) == 1]
    for o in objs:
        x, y, z = o["cell"]
        k = o["kind"]
        if k == "CrateStack":
            dx, dz = STEP[snap(o.get("yaw"))]
            for i in range(2):
                blocked[(x + dx * i, z + dz * i)] = ("item", "sword")
        elif k == "Barrier":
            blocked[(x, z)] = ("item", BARRIER_ITEM.get(o.get("color"), "never"))
        elif k == "ShortcutDoor":
            blocked[(x, z)] = ("door", o["id"])
            fx, fz = {0: (0, 1), 90: (1, 0), 180: (0, -1), 270: (-1, 0)}[snap(o.get("yaw"))]
            doors[o["id"]] = ((x + fx, z + fz), (x, z))
        elif k == "KeyDoor":
            blocked[(x, z)] = ("item", "key:" + keyline[o["id"]])   # широкая дверь — одна, ключ от любой её клетки
        elif k == "DrawBridge":
            yaw = snap(o.get("yaw"))
            ax, az = STEP[yaw]
            cx, cz = ACROSS[yaw]
            cells = [(x - ax * 8 + ax * i + cx * j, z - az * 8 + az * i + cz * j) for i in range(8) for j in range(3)]
            near = [(x - ax * 9 + cx * j, z - az * 9 + cz * j) for j in range(3)] + [(x + cx * j, z + cz * j) for j in range(3)]
            bridges[o["id"]] = (y, cells, near)
        elif k in ("WeaponPedestal", "Item"):
            pickups.append(("key:" + keyline[o["key"]] if o.get("key") else o["item"], (x, z)))
        elif k == "EnemySpawn" and o.get("key"):
            pickups.append(("key:" + keyline[o["key"]], (x, z)))
        elif k == "Bonfire":
            bonfires.append((o["id"], (x, z), o.get("beforeBoss", False)))
    links = []       # (a, b, item, two_way)
    broken = []
    came = {}        # откуда пришли в клетку при последнем обходе

    def trail(c):
        """Как игрок попал в клетку: точки пути через каждые 6 шагов и каждый прыжок или переход."""
        way = [c]
        while way[-1] in came:
            way.append(came[way[-1]])
        way = way[::-1]
        keep = [k for k in range(len(way)) if k % 8 == 0 or k and abs(way[k][0] - way[k - 1][0]) + abs(way[k][1] - way[k - 1][1]) > 1]
        return " ".join(f"{way[k]}@{surface.get(way[k], 0):g}" for k in keep[-22:])
    byid = {p["id"]: p for p in pts}
    for p in pts:
        if p.get("targetPoint") and p["targetPoint"] in byid:
            item = LINK_ITEM.get(p["action"])
            if p["action"] == "Lift":
                item = "lift:" + p["id"]      # лифт-срезка: работает, когда игрок побывал у точки A (наверху)
            q = byid[p["targetPoint"]]
            links.append(((p["cell"][0], p["cell"][2]), (q["cell"][0], q["cell"][2]), item, p.get("twoWay", False)))
    for c in climbs:
        fx, fz = FACE[c["face"]]
        ends = []
        cs = c["cells"]
        for (x, y, z), prev in ((cs[0], cs[1]), (cs[-1], cs[-2])):
            if prev[1] == y:        # горизонтальная дорожка: выход вбок, на клетку за последним выступом
                side = (2 * x - prev[0] + fx, 2 * z - prev[2] + fz)
                if surface.get(side) == y:
                    ends.append(side)
                continue
            front = (x + fx, z + fz)
            if abs(surface.get(front, -99) - y) <= 1.01:
                ends.append(front)
            elif abs(surface.get((x, z), -99) - (y + 1)) <= 0.01:
                ends.append((x, z))
        if len(ends) == 2:
            links.append((ends[0], ends[1], "daggers", True))
        else:
            broken.append("дорожка без двух выходов: " + c["id"])

    def reach(items, opened, start, limit=None, closed=()):
        lowered = {b for b in bridges if "shotgun" in items and b in opened}
        bridge_cells = {}
        for b in lowered:
            y, cells, _ = bridges[b]
            for c in cells:
                bridge_cells[c] = y
        def surf(c):
            if c in bridge_cells:
                return bridge_cells[c]
            return surface.get(c)
        def passable(c):
            if c in closed:
                return False
            g = blocked.get(c)
            if not g:
                return True
            if g[0] == "item":
                return g[1] in items
            if g[0] == "door":
                return g[1] in opened
            return False
        seen = {start}
        depth = {start: 0}
        came.clear()
        q = deque([start])
        adj = {}
        for a, b, item, two in links:
            if item is None or item in items or item in opened:
                adj.setdefault(a, []).append(b)
                if two:
                    adj.setdefault(b, []).append(a)
        while q:
            c = q.popleft()
            if limit is not None and depth[c] >= limit:
                continue
            s = surf(c)
            nxt = list(adj.get(c, []))
            for dx, dz in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                n = (c[0] + dx, c[1] + dz)
                sn = surf(n)
                if sn is not None:
                    if sn - s <= STEP_UP + 1e-3 and s - sn <= SAFE_DROP + 1e-3:
                        nxt.append(n)
                    continue
                for g in range(2, GAP + 2):      # прыжок через пустоту
                    m = (c[0] + dx * g, c[1] + dz * g)
                    sm = surf(m)
                    if sm is None:
                        continue
                    if (sm <= s + 1e-3 or (g <= GAP_UP + 1 and sm <= s + 1 + 1e-3)) and s - sm <= SAFE_DROP:
                        nxt.append(m)
                    break
            for n in nxt:
                if n not in seen and surf(n) is not None and passable(n):
                    seen.add(n)
                    depth[n] = depth[c] + 1
                    came[n] = c
                    q.append(n)
        return seen

    spawn = next(o for o in objs if o["kind"] == "PlayerSpawn" and o["region"] == manifest["start"])
    start = (spawn["cell"][0], spawn["cell"][2])
    items, opened = set(), set()
    order = []
    while True:
        changed = True
        while changed:
            changed = False
            seen = reach(items, opened, start)
            for d, (front, own) in doors.items():
                if d not in opened and front in seen:
                    opened.add(d)
                    changed = True
            for a, _, item, _ in links:
                if item and item.startswith("lift:") and item not in opened and a in seen:
                    opened.add(item)
                    changed = True
            for b, (_, _, near) in bridges.items():
                if b not in opened and any(c in seen for c in near):
                    opened.add(b)
                    changed = "shotgun" in items or changed
        new = [(it, c) for it, c in pickups if it not in items and c in seen]
        if not new:
            break
        it, c = new[0]
        before = {b for b, bc, _ in bonfires if bc in seen}
        items.add(it)
        seen2 = reach(items, opened, start)
        after = {b for b, bc, _ in bonfires if bc in seen2}
        order.append((it, sorted(before), sorted(after - before)))
    print("Порядок находок (жадно, первое доступное):")
    for it, before, gained in order:
        print(f"  {it:22s} до: {len(before):2d} костров; новые после: {', '.join(gained) or '—'}")
    seen = reach(items, opened, start)
    missing = [b for b, bc, _ in bonfires if bc not in seen]
    print("Недоступные в конце костры:", ", ".join(missing) or "нет")
    print("Не найдены предметы:", ", ".join(sorted({it for it, _ in pickups} - items)) or "нет")
    print("Закрытые двери-срезки:", ", ".join(sorted(set(doors) - opened)) or "нет")

    def reach_with(have):
        op = set()
        while True:
            sn = reach(have, op, start)
            n = len(op)
            for d, (front, _) in doors.items():
                if front in sn:
                    op.add(d)
            for a, _, item, _ in links:
                if item and item.startswith("lift:") and a in sn:
                    op.add(item)
            for b, (_, _, near) in bridges.items():
                if any(c in sn for c in near):
                    op.add(b)
            if len(op) == n:
                return sn

    print("Замки раньше ключа (точка не должна быть доступна без предмета):")
    ok = True
    gate = next(v for k, v in keyline.items() if k.startswith("cemetery/"))
    fix = lambda i: i.replace("@cemetery", gate)
    secret = [k for k in sorted(set(keyline.values())) if not k.startswith("cemetery/")]
    full_set = [fix(i) for i in ALL]
    expect = [(n, p, fix(need), [fix(i) for i in have]) for n, p, need, have in EXPECT]
    keys3 = ["key:" + k for k in secret]
    expect += [(f"секретный босс без ключа {k + 1}", (190, 46), q, full_set + [i for i in keys3 if i != q]) for k, q in enumerate(keys3)]
    for tool in ("daggers", "shuanggou", "censer", "stick"):     # путь к секретному боссу требует всех способов прохода
        expect.append(("путь к секретному боссу от трона", (190, 46), tool, None))
    for name, spot, need, have in expect:
        if have is None:
            have = [i for i in full_set + keys3 if i != need]
        got = spot in reach_with(set(have))
        got_with = spot in reach_with(set(have) | {need})
        status = "ок" if (not got and got_with) else ("ОБХОД" if got else "НЕ ДОЙТИ И С ПРЕДМЕТОМ")
        ok &= status == "ок"
        print(f"  {status:22s} {name} — нужен {need}")
        if got:
            reach_with(set(have))
            print("      путь:", trail(spot))

    problems = broken
    for p in pts:
        x, y, z = p["cell"]
        if surface.get((x, z)) != y:
            problems.append(f"{p['id']}: переход на высоте {y}, а пол клетки — {surface.get((x, z))}")
    # за бортик не выйти: лес вокруг (его отметил генератор) недостижим с любым набором предметов
    if os.path.exists(OUTSIDE):
        outside = set(map(tuple, json.load(open(OUTSIDE))))
        leak = sorted(reach_with(items) & outside)
        if leak:
            print("      путь за бортик:", trail(leak[0]))
            problems.append(f"можно выйти за бортик: {len(leak)} клеток, например {leak[:: max(1, len(leak) // 6)]}")
        print("Клеток окружения, куда можно попасть:", len(leak))
    if missing:
        problems.append("недоступны костры: " + ", ".join(missing))
    lost = sorted({it for it, _ in pickups} - items)
    if lost:
        problems.append("не найдены предметы: " + ", ".join(lost))

    # оружие и предметы: есть в Items.json и лежат в мире
    known = json.load(open(os.path.join(CONFIGS, "Items.json"), encoding="utf-8-sig"))
    placed = {it for it, _ in pickups}
    needed = {need for _, _, need, _ in expect} | set(BARRIER_ITEM.values()) | set(LINK_ITEM.values()) - {"never"}
    needed |= {g[1] for g in blocked.values() if g[0] == "item"}
    needed |= {it for _, _, it, _ in links if it and not it.startswith("lift:")}
    for it in sorted(needed | placed):
        if it == "never":
            problems.append("барьер неизвестного цвета (нечем открыть)")
        elif it.split(":")[0] not in known:
            problems.append(f"предмета {it} нет в Items.json")
        elif it not in placed and it != "shield":
            problems.append(f"{it} нигде не лежит в мире")
    for o in objs:
        if o["kind"] == "Barrier" and o.get("color") not in BARRIER_ITEM:
            problems.append(f"{o['id']}: барьер цвета {o.get('color')} — нечем открыть")

    # объекты на полу своей клетки (не в блоке и не в воздухе)
    for o in objs:
        if o["kind"] in STANDING:
            x, y, z = o["cell"]
            if surface.get((x, z)) != y:
                problems.append(f"{o['id']}: стоит на высоте {y}, а пол клетки — {surface.get((x, z))}")

    # двери-срезки: лицо достижимо, и обойти дверь рядом с ней нельзя (дверь закрыта, всё остальное открыто)
    full = reach_with(items)
    all_open = set(doors) | set(bridges) | {it for _, _, it, _ in links if it and it.startswith("lift:")}
    groups, done = [], set()
    for d in sorted(doors):
        if d in done:
            continue
        grp, stack = [], [d]
        done.add(d)
        while stack:
            g = stack.pop()
            grp.append(g)
            gx, gz = doors[g][1]
            for e in doors:
                ex, ez = doors[e][1]
                if e not in done and abs(ex - gx) + abs(ez - gz) == 1 and \
                        (doors[e][0][0] - ex, doors[e][0][1] - ez) == (doors[g][0][0] - gx, doors[g][0][1] - gz):
                    done.add(e)
                    stack.append(e)
        groups.append(sorted(grp))
    print("Двери-срезки:")
    for grp in groups:
        cells = {doors[g][1] for g in grp}
        fronts = {doors[g][0] for g in grp}
        backs = {(2 * doors[g][1][0] - doors[g][0][0], 2 * doors[g][1][1] - doors[g][0][1]) for g in grp}
        name = grp[0] + (f" (×{len(grp)})" if len(grp) > 1 else "")
        status = "ок"
        if not any(f in full for f in fronts):
            status = "лицо недостижимо — дверь не открыть"
        else:
            lvl = surface.get(doors[grp[0]][1], 0)
            back = next((b for b in sorted(backs) if abs(surface.get(b, -99) - lvl) <= 1.01), None)
            near = reach(items, all_open - set(grp), back, limit=BYPASS_STEPS, closed=cells) if back else set()
            if fronts & near:
                print("      обход:", trail(sorted(fronts & near)[0]))
                status = f"обходится рядом (до {BYPASS_STEPS} шагов) — дверь ничего не закрывает"
        if status != "ок":
            problems.append(f"{name}: {status}")
        print(f"  {status:30s} {name}")

    ok &= not problems
    if problems:
        print("Ошибки:")
        for p in problems:
            print("  " + p)
    print("Итог:", "всё сходится" if ok else "есть расхождения")
    return ok


# Проверки плана (мировые клетки x, z): место, предмет, без которого туда не попасть, и что у игрока уже есть.
BASE = ["sword", "shield"]
CEM = "key:@cemetery"           # ключ от ворот кладбища
ALL = BASE + ["daggers", CEM, "shuanggou", "censer", "shotgun", "stick"]
no = lambda *x: [i for i in ALL if i not in x]
EXPECT = [
    ("хаб из Tutor", (0, 20), "sword", ["shield"]),
    ("К3 из хаба", (-20, -62), "sword", ["shield"]),
    ("К4", (50, 10), "daggers", BASE),
    ("ключ от кладбища", (128, -14), "daggers", BASE),
    ("тропа за ущельем", (-88, -30), "daggers", BASE),
    ("ворота кладбища", (4, 43), CEM, BASE + ["daggers"]),
    ("К6, Колизей", (-78, 126), "daggers", BASE + [CEM]),
    ("К5", (104, 70), "shuanggou", BASE + ["daggers", CEM]),
    ("церковь по кольцам", (-195, -38), "shuanggou", BASE + ["daggers"]),
    ("церковь на плоту", (-195, -38), "stick", BASE + ["daggers"]),
    ("от кадила в Tutor", (-195, -38), "censer", BASE),
    ("тайник 1", (-162, 104), "shuanggou", BASE),
    ("тайник 2", (-164, -80), "stick", no("stick")),
    ("тайник 3", (117, 111), "shotgun", no("shotgun")),
    ("К8", (106, 34), "censer", no("censer", "shotgun")),
    ("К9", (168, -12), "shotgun", no("shotgun")),
]


if __name__ == "__main__":
    sys.exit(0 if main() else 1)
