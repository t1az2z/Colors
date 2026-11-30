"""Тестовая карта кита руин замка VoxelLevels/CastleTest для CastlePlaytest (формат 5).

Луг 24x20 (поверхность 1, трава «ruins», дорожки из брусчатки) и две каменные площадки высотой 1 (z 2..5),
на которые ведут лестницы кита (простая и с бортиками). Ряд арок (целая, двойная, готический портал) поперёк луга,
у задней стены — стены, угол, плющ и лианы, справа — колонны, упавшая колонна, постамент, бочки (стоя и на боку),
малые ящики, деревья и кусты кита природы (листва под палитрой Foliage.json).

    python Tools/Level/make_castle_test_level.py
"""
import json
import os

W, D = 24, 20
PLATFORMS = [(3, 8, 2, 6), (8, 13, 2, 6)]  # x0, x1, z0, z1 — площадки высотой 1 за лестницами
PATH_Z = 10


def main():
    blocks = []
    for x in range(W):
        for z in range(D):
            blocks.append(f"{x},-1,{z},F,0")
            surface = "cobble" if z in (PATH_Z, PATH_Z + 1) else "ruins"
            raised = any(x0 <= x < x1 and z0 <= z < z1 for x0, x1, z0, z1 in PLATFORMS)
            blocks.append(f"{x},0,{z},F,0,,{'stone' if raised else surface},,stone")
            if raised:
                blocks.append(f"{x},1,{z},F,0,,stone,0,stone")

    def prop(pid, ptype, cell, offset=None, yaw=0, variant=0):
        p = {"id": pid, "type": ptype, "cell": cell}
        if offset:
            p["offset"] = offset
        if yaw:
            p["yaw"] = yaw
        if variant:
            p["variant"] = variant
        return p

    props = [
        # Арки поперёк луга (проходы — по дорожке z 10..11 и сквозь проёмы).
        prop("arch_1", "castle_arch", "3,1,13", "0.5,0"),
        prop("arch_2", "castle_arch_double", "11,1,13"),
        prop("arch_3", "castle_portal", "19,1,13", "0.5,0"),
        prop("arch_4", "castle_arch_broken", "22,1,9", "0,0.5", yaw=90),
        # Задняя стена: целая, с зубцами, обломанная, угол; плющ и лианы на её лице (смотрят к −Z).
        prop("wall_1", "castle_wall", "3,1,17", "0.5,0"),
        prop("wall_2", "castle_wall", "5,1,17", "0.5,0", variant=1),
        prop("wall_3", "castle_wall_broken", "7,1,17", "0.5,0"),
        prop("wall_4", "castle_wall_corner", "9,1,17", "0.5,0.5"),
        prop("ivy_1", "castle_ivy", "3,1,16", "0.5,0.25", yaw=180),
        prop("vines_1", "castle_vines", "5,1,16", "0.5,0.25", yaw=180),
        prop("ivy_2", "castle_ivy_wide", "7,1,16", "0.5,0.25", yaw=180),
        # Колонны и обломки.
        prop("column_1", "castle_column", "14,1,17"),
        prop("column_2", "castle_column", "16,1,17", variant=1),
        prop("column_3", "castle_column_broken", "18,1,17"),
        prop("column_4", "castle_column_broken", "20,1,17", variant=1),
        prop("fallen_1", "castle_column_fallen", "17,1,7"),
        prop("pedestal_1", "castle_pedestal", "21,1,7"),
        # Лестницы на площадки (лицо +Z: нижняя ступень к лугу).
        prop("stairs_1", "castle_stairs", "4,1,6", "0.5,0.5"),
        prop("stairs_2", "castle_stairs_rail", "9,1,6", "0.5,0.5"),
        prop("barrel_1", "castle_barrel", "14,1,5"),
        prop("barrel_2", "castle_barrel", "15,1,4", variant=1),
        prop("barrel_3", "castle_barrel", "14,1,3"),
        # Разрушаемые (Props.json breakable): бочка на боку и малый ящик у бочек, ещё ящик на дорожке — под кувырок.
        prop("barrel_side_1", "castle_barrel_side", "15,1,6"),
        prop("crate_small_1", "castle_crate_small", "13,1,7"),
        prop("crate_small_2", "castle_crate_small", "12,1,7"),
        # Кит природы: листва под палитру.
        prop("tree_1", "tree", "18,1,3"),
        prop("tree_2", "tree", "21,1,4", variant=2),
        prop("bush_1", "bush", "17,1,1"),
        prop("bush_2", "bush", "20,1,1", variant=1),
    ]
    level = {
        "format": 5,
        "name": "CastleTest",
        "floors": [{"id": "f0", "name": "Этаж 0"}],
        "blocks": blocks,
        "objects": [{"id": "spawn", "kind": "PlayerSpawn", "cell": f"12,1,{PATH_Z}", "yaw": 0}],
        "points": [],
        "props": props,
    }
    root = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
    path = os.path.join(root, "Assets", "StreamingAssets", "Configs", "VoxelLevels", "CastleTest.json")
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(level, f, ensure_ascii=False, indent=2)
        f.write("\n")
    print(path)


if __name__ == "__main__":
    main()
