"""Тестовая карта реквизита VoxelLevels/PropTest для автопрогона PropPlaytest (формат 3).

Плато 14x8 (поверхность 1) и низина 14x6 (поверхность 0) за обрывом в 1 блок. По краю обрыва (граница z = 8)
стоит ряд ограды (fence 1x0.25x1, сдвиг 0.5 к краю), на плато — большой камень 2x2 и дерево. Враг-обрубок на плато
с радиусом агро 6. Без ограды он спрыгнул бы к игроку в низину (обычный враг спрыгивает на 1), с ней — не замечает.

    python Tools/Level/make_prop_test_level.py
"""
import json
import os

W = 14
PLATEAU = 8   # z = 0..7, верх 1
LOW = 6       # z = 8..13, верх 0


def main():
    blocks = []
    for x in range(W):
        for z in range(PLATEAU + LOW):
            blocks.append(f"{x},-1,{z},F,0")
            if z < PLATEAU:
                blocks.append(f"{x},0,{z},F,0")
    props = [{"id": f"fence_{x + 1}", "type": "fence", "cell": f"{x},1,{PLATEAU - 1}", "offset": "0,0.5"} for x in range(W)]
    props.append({"id": "rock_big_1", "type": "rock_big", "cell": "5,1,1", "offset": "0.5,0.5"})
    props.append({"id": "tree_1", "type": "tree", "cell": "10,1,2", "variant": 1})
    level = {
        "format": 3,
        "name": "PropTest",
        "floors": [{"id": "f0", "name": "Этаж 0"}],
        "blocks": blocks,
        "objects": [
            {"id": "spawn", "kind": "PlayerSpawn", "cell": "1,1,1", "yaw": 0},
            {"id": "enemyspawn_1", "kind": "EnemySpawn", "cell": "11,1,6", "yaw": 180, "item": "club_cube", "aggroRadius": 6},
        ],
        "points": [],
        "props": props,
    }
    root = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
    path = os.path.join(root, "Assets", "StreamingAssets", "Configs", "VoxelLevels", "PropTest.json")
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(level, f, ensure_ascii=False, indent=2)
        f.write("\n")
    print(path)


if __name__ == "__main__":
    main()
