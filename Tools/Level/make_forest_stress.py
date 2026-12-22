"""Тестовый мир World/ForestStress: деревьев в кадре заведомо больше, чем в настоящем мире.

Четыре лесных квадрата с породами и палитрами разных локаций вокруг башни; с её верха видно весь лес.
Замер — меню ColorsAction → Debug → Run Forest Perf (Stress). Запуск: python Tools/Level/make_forest_stress.py [сторона квадрата]
"""
import json
import math
import os
import random
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
CONFIGS = os.path.join(ROOT, "Assets", "StreamingAssets", "Configs")
SIDE = int(sys.argv[1]) if len(sys.argv) > 1 else 128
TOWER, TOWER_TOP = 4, 44                     # полширины и высота башни
QUADS = {                                    # регион (его палитра листвы): сдвиг, породы — как SPECIES в make_world_greybox.py
    "river": (-SIDE, -SIDE, ("tree",)),
    "oldcastle": (0, -SIDE, ("tree",)),
    "newcastle": (0, 0, ("tree", "tree", "tree", "pine")),
    "cemetery": (-SIDE, 0, ("dead_tree", "dead_tree", "dead_tree", "twisted_tree")),
}


def height(x, z):
    return 5 + round(2 * math.sin(x / 11) + 2 * math.cos(z / 13))


def dump(path, data):
    with open(os.path.join(CONFIGS, path + ".json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump(data, f, ensure_ascii=False, indent=1)
        f.write("\n")


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    rng = random.Random(7)
    regions, total = [], 0
    for region, (ox, oz, kinds) in QUADS.items():
        blocks, props, taken = [], [], set()
        cells = [(x, z) for z in range(SIDE) for x in range(SIDE)]
        for x, z in cells:
            wx, wz = x + ox, z + oz
            tower = -TOWER <= wx < TOWER and -TOWER <= wz < TOWER
            top = TOWER_TOP if tower else height(wx, wz)
            for y in range(height(wx, wz) - 2, top + 1):
                blocks.append((y, z, x, f"{x},{y},{z},F,0,," + (",,stone" if tower else "grass,0,stone")))
        rng.shuffle(cells)
        for x, z in cells:                   # шаг посадки — как у края настоящих локаций: соседние клетки свободны
            wx, wz = x + ox, z + oz
            if max(abs(wx), abs(wz)) < TOWER + 3 or any((x + i, z + j) in taken for i in (-1, 0, 1) for j in (-1, 0, 1)):
                continue
            taken.add((x, z))
            kind = rng.choice(kinds)
            prop = {"id": f"{kind}_{len(props) + 1}", "type": kind, "cell": f"{x},{height(wx, wz) + 1},{z}",
                    "size": "1,1,%g" % (3.5 + rng.randrange(11) * 0.25), "yaw": rng.randrange(4) * 90}
            variant = rng.randrange(5)
            if variant:
                prop["variant"] = variant
            props.append(prop)
        objects = []
        if region == "newcastle":
            objects.append({"id": "spawn", "kind": "PlayerSpawn", "cell": f"1,{TOWER_TOP + 1},1", "height": 2})
        name = f"VoxelLevels/ForestStress_{region}"
        dump(name, {"format": 7, "name": f"ForestStress_{region}", "floors": [{"id": "f0", "name": "Этаж 0"}],
                    "blocks": [b[3] for b in sorted(blocks)], "objects": objects, "points": [], "props": props,
                    "zones": [], "cutZones": [], "climbs": []})
        regions.append({"id": region, "level": name, "offset": f"{ox},0,{oz}"})
        total += len(props)
    dump("World/ForestStress", {"format": 1, "name": "Тест леса", "start": "newcastle", "regions": regions})
    print(f"деревьев {total}, сторона мира {SIDE * 2}")


if __name__ == "__main__":
    main()
