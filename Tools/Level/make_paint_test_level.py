"""Тестовая карта раскраски VoxelLevels/PaintTest для автопрогона SurfacePlaytest (формат 3).

Поле 32x24, верх на высоте 1:
  x 0..15  — трава (у x < 5 «густо», пятно 9..11 x 2..4 — «нет»), через неё дорожка земли по z = 11..12;
  x 16..23 — камень, часть (x 19..23, z 0..9) поднята на 1 — обрыв не должен «перетекать» в низ;
  x 24..31 — песок, полублоки ниже;
  z 20..23 — не покрашено (серый мир): переход трава → серое;
  красный блок с травой (поверхность главнее цвета) и красный непокрашенный рядом;
  слоп травы наверх к поднятому камню.
Объекты: старт, костёр, сундук, подсказка, дверь-срезка, предмет — вокруг них россыпь убирается.
Реквизит: дерево и камень — под ними россыпи нет.

    python Tools/Level/make_paint_test_level.py
"""
import json
import os

W, D = 32, 24


def surface_at(x, z):
    if z >= 20:
        return None
    if x < 16:
        return "dirt" if z in (11, 12) else "grass"
    if x < 24:
        return "stone"
    return "sand"


def scatter_at(x, z):
    if x < 5:
        return 2
    if 9 <= x <= 11 and 2 <= z <= 4:
        return 0
    return 1


def block(x, y, z, shape="F", rot=0, color="", surface=None, scatter=1):
    fields = [str(x), str(y), str(z), shape, str(rot), color or "", surface or "", "" if scatter == 1 else str(scatter)]
    while fields and fields[-1] == "":
        fields.pop()
    return ",".join(fields)


def main():
    blocks = []
    for x in range(W):
        for z in range(D):
            blocks.append(block(x, -1, z))
            s = surface_at(x, z)
            sc = scatter_at(x, z) if s else 1
            if 24 <= x and z < 20:
                blocks.append(block(x, 0, z, "H", surface=s, scatter=sc))  # песок ниже: полублок
                continue
            raised = 19 <= x <= 23 and z <= 9
            color = "red" if (x, z) in ((6, 8), (7, 8)) else ""
            surf = s if (x, z) != (7, 8) else None
            blocks.append(block(x, 0, z, color=color, surface=surf, scatter=sc))
            if raised:
                blocks.append(block(x, 1, z, surface=s, scatter=sc))
    # Слоп травы к поднятому камню: клетка (18, 1, 5), подъём к +X (поворот 1).
    blocks.append(block(18, 1, 5, "X", 1, surface="grass"))

    level = {
        "format": 3,
        "name": "PaintTest",
        "floors": [{"id": "f0", "name": "Этаж 0"}],
        "blocks": blocks,
        "objects": [
            {"id": "spawn", "kind": "PlayerSpawn", "cell": "3,1,8", "yaw": 45},
            {"id": "bonfire_1", "kind": "Bonfire", "cell": "8,1,15"},
            {"id": "chest_1", "kind": "Chest", "cell": "13,1,6", "yaw": 180, "item": "metal", "count": 1},
            {"id": "hint_1", "kind": "Hint", "cell": "4,1,4", "item": "roll"},
            {"id": "shortcutdoor_1", "kind": "ShortcutDoor", "cell": "14,1,17", "height": 2},
            {"id": "item_1", "kind": "Item", "cell": "17,1,14", "item": "flask"},
        ],
        "points": [],
        "props": [
            {"id": "tree_1", "type": "tree", "cell": "11,1,9"},
            {"id": "rock_big_1", "type": "rock_big", "cell": "20,1,15", "offset": "0.5,0.5"},
        ],
    }
    root = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
    path = os.path.join(root, "Assets", "StreamingAssets", "Configs", "VoxelLevels", "PaintTest.json")
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(level, f, ensure_ascii=False, indent=2)
        f.write("\n")
    print(path, len(blocks), "blocks")


if __name__ == "__main__":
    main()
