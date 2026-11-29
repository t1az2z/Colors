"""Тестовая арена босса VoxelLevels/BossTest для автопрогона BossPlaytest (формат 5).

Ровная арена 24x24 (верх 0) в стене высотой 3. На юге — точка старта игрока и костёр перед боссом (галочка
beforeBoss: в радиусе 8 нет музыки). В центре — босс «golem» (Configs/Bosses.json), смотрит на юг, к игроку.
Старт в 12 кубах от босса: дальше радиуса пробуждения (7), ближе радиуса возврата (20).

    python Tools/Level/make_boss_test_level.py
"""
import json
import os

SIZE = 24
WALL = 3


def main():
    blocks = []
    for x in range(-1, SIZE + 1):
        for z in range(-1, SIZE + 1):
            blocks.append(f"{x},-1,{z},F,0")
            if x < 0 or z < 0 or x >= SIZE or z >= SIZE:
                for y in range(0, WALL):
                    blocks.append(f"{x},{y},{z},F,0")
    c = SIZE // 2
    level = {
        "format": 5,
        "name": "BossTest",
        "floors": [{"id": "f0", "name": "Этаж 0"}],
        "blocks": blocks,
        "objects": [
            {"id": "spawn", "kind": "PlayerSpawn", "cell": f"{c},0,1", "yaw": 0},
            {"id": "bonfire_boss", "kind": "Bonfire", "cell": f"{c + 2},0,1", "beforeBoss": True},
            {"id": "boss_1", "kind": "Boss", "cell": f"{c},0,{c + 1}", "yaw": 180, "item": "golem"},
        ],
        "points": [],
    }
    root = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
    path = os.path.join(root, "Assets", "StreamingAssets", "Configs", "VoxelLevels", "BossTest.json")
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(level, f, ensure_ascii=False, indent=2)
        f.write("\n")
    print(path)


if __name__ == "__main__":
    main()
