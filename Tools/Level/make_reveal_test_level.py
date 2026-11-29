"""Тестовая карта раскрытия мира VoxelLevels/RevealTest для автопрогона RevealPlaytest (формат 4).

Поле 36x24, верх на высоте 1, всё раскрашено (трава, дорожки земли, камень, песок), россыпь обычная.
Зоны (раздел zones):
  zone_start   — "start", x 0..7,  z 0..11: старт игрока, открыта с начала;
  zone_bonfire — костёр bonfire_1 (12, 6),  x 8..19,  z 0..11: первый отдых;
  zone_chest   — сундук chest_1 (26, 6),    x 20..35, z 0..11: открытие;
  zone_enemy   — враг enemyspawn_1 (18, 17), x 0..35, z 12..21: смерть.
Ряды z 22..23 — вне зон: серые всегда.

    python Tools/Level/make_reveal_test_level.py
"""
import json
import os

W, D = 36, 24


def surface_at(x, z):
    if z in (5, 6) and x < 20:
        return "dirt"
    if 20 <= x < 28 and z < 12:
        return "stone"
    if x >= 28 and z < 12:
        return "sand"
    if 12 <= z < 22 and 14 <= x < 22 and z >= 15:
        return "stone"
    return "grass"


def block(x, y, z, surface=None):
    s = f"{x},{y},{z},F,0"
    return s + ",," + surface if surface else s


def runs(x0, x1, z0, z1):
    return [f"{x0},{z},{x1 - x0 + 1}" for z in range(z0, z1 + 1)]


def main():
    blocks = []
    for x in range(W):
        for z in range(D):
            blocks.append(block(x, -1, z))
            blocks.append(block(x, 0, z, surface_at(x, z)))
    level = {
        "format": 4,
        "name": "RevealTest",
        "floors": [{"id": "f0", "name": "Этаж 0"}],
        "blocks": blocks,
        "objects": [
            {"id": "spawn", "kind": "PlayerSpawn", "cell": "3,1,6", "yaw": 90},
            {"id": "bonfire_1", "kind": "Bonfire", "cell": "12,1,6"},
            {"id": "chest_1", "kind": "Chest", "cell": "26,1,6", "yaw": 270, "item": "metal", "count": 1},
            {"id": "enemyspawn_1", "kind": "EnemySpawn", "cell": "18,1,17", "yaw": 180, "item": "club_cube", "aggroRadius": 2},
        ],
        "points": [],
        "props": [
            {"id": "tree_1", "type": "tree", "cell": "15,1,9"},
            {"id": "rock_big_1", "type": "rock_big", "cell": "30,1,2", "offset": "0.5,0.5"},
        ],
        "zones": [
            {"id": "zone_start", "trigger": "start", "cells": runs(0, 7, 0, 11)},
            {"id": "zone_bonfire", "trigger": "bonfire_1", "cells": runs(8, 19, 0, 11)},
            {"id": "zone_chest", "trigger": "chest_1", "cells": runs(20, 35, 0, 11)},
            {"id": "zone_enemy", "trigger": "enemyspawn_1", "cells": runs(0, 35, 12, 21)},
        ],
    }
    root = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
    path = os.path.join(root, "Assets", "StreamingAssets", "Configs", "VoxelLevels", "RevealTest.json")
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(level, f, ensure_ascii=False, indent=2)
        f.write("\n")
    print(path, len(blocks), "blocks")


if __name__ == "__main__":
    main()
