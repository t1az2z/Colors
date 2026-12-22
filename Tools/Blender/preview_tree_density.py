"""
Густота деревьев картинками: участок у первого костра каждой локации по настоящей карте World_*.json,
три варианта (a — как сейчас, b — гуще, c — густо). Камера та же, что у Docs/WorldShots/near_*_bonfire_1.jpg.

    blender -b --factory-startup --python Tools/Blender/preview_tree_density.py -- [регион ...]
Результат — Docs/TreeDensity/<регион>_<a|b|c>.jpg и counts.json. Упрощённая геометрия: без травы, кустов и построек из пропсов.
"""
import json
import math
import os
import random
import sys

import bpy
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
CONF = os.path.join(ROOT, "Assets", "StreamingAssets", "Configs")
KIT = os.path.join(ROOT, "Assets", "Game", "Art", "External", "Stylized Nature MegaKit[Standard]", "FBX (Unity)")
OUT = os.path.join(ROOT, "Docs", "TreeDensity")
# деревьев на 100 клеток участка в вариантах b и c
REGIONS = {"hub": ("Hub", 0.8, 1.6), "tutor": ("Tutor", 2.5, 4.5), "river": ("River", 3, 5.5), "oldcastle": ("OldCastle", 1.5, 3), "cemetery": ("Cemetery", 1.5, 3),
           "colliseum": ("Colliseum", 2.4, 3.6), "church": ("Church", 2.5, 4.5), "belltower": ("BellTower", 2.8, 4), "newcastle": ("NewCastle", 2.2, 4)}
MODEL = {"tree": "CommonTree", "pine": "Pine", "twisted_tree": "TwistedTree", "dead_tree": "DeadTree"}
HEIGHT = {"twisted_tree": 6, "dead_tree": 5}
GROUND = {"grass": "#7FA03C", "ruins": "#9BA06A", "cobble": "#9C9A7E", "dirt": "#9A6A48", "sand": "#D9C38A", "stone": "#9A979C"}
TINT = {"hub": {"grass": "#C9A648", "ruins": "#E0A498", "cobble": "#E0A498", "stone": "#E9A3A3", "body": "#D9CCC0"},
        "tutor": {"grass": "#B5A034"}, "river": {"grass": "#8FB032", "body": "#6E7060"},
        "cemetery": {"grass": "#6B7048", "stone": "#5A5F7C", "cobble": "#3E4258", "dirt": "#5A4C42", "body": "#4E4A5C"},
        "colliseum": {"grass": "#B4A65A", "body": "#BDB4C2"}, "belltower": {"grass": "#78644E", "body": "#6A4A48"}, "newcastle": {"stone": "#6A666C", "body": "#55515A"}}
SHAPE = {"F": 1, "S": .75, "H": .5, "Q": .25}


def helpers():
    """Функции материалов и цвета из соседнего скрипта, без его рендеров."""
    src = open(os.path.join(HERE, "preview_nature_kit.py"), encoding="utf-8").read().split("\nos.makedirs(OUT")[0]
    ns = {"__file__": os.path.join(HERE, "preview_nature_kit.py")}
    exec(compile(src, "preview_nature_kit.py", "exec"), ns)
    return ns


K = helpers()
PALETTE = json.load(open(os.path.join(CONF, "Foliage.json"), encoding="utf-8-sig"))["regions"]


def flat(color):
    m = bpy.data.materials.new(color)
    m.use_nodes = True
    b = next(x for x in m.node_tree.nodes if x.type == "BSDF_PRINCIPLED").inputs
    b["Base Color"].default_value, b["Roughness"].default_value = K["lin"](color), 1
    return m


def cells(name):
    d = json.load(open(os.path.join(CONF, "VoxelLevels", f"World_{name}.json"), encoding="utf-8-sig"))
    blocks, top = {}, {}
    for b in d["blocks"]:
        f = (b.split(",") + [""] * 9)[:9]
        x, y, z = map(int, f[:3])
        blocks[x, y, z] = (SHAPE.get(f[3], 1), f[6] or f[8] or "stone")
        if (x, z) not in top or y > top[x, z][0]:
            top[x, z] = (y, y + SHAPE.get(f[3], 1), f[6] or f[8] or "stone")
    return d, blocks, top


def terrain(region, blocks, center):
    colors = {**GROUND, "body": "#8A8790", **TINT.get(region, {})}
    names = list(colors)
    verts, faces, mats = [], [], []

    def quad(pts, m):
        faces.append(range(len(verts), len(verts) + 4))
        verts.extend(pts)
        mats.append(names.index(m))
    for (x, y, z), (h, surf) in blocks.items():
        if abs(x - center[0]) > 75 or abs(z - center[1]) > 75:
            continue
        t = y + h
        if (x, y + 1, z) not in blocks:
            quad([(x, z, t), (x + 1, z, t), (x + 1, z + 1, t), (x, z + 1, t)], surf if surf in colors else "stone")
        for dx, dz, p in ((-1, 0, ((0, 1), (0, 0))), (1, 0, ((1, 0), (1, 1))), (0, -1, ((0, 0), (1, 0))), (0, 1, ((1, 1), (0, 1)))):
            n = blocks.get((x + dx, y, z + dz))
            if n is None or n[0] < h:
                (ax, az), (bx, bz) = p
                quad([(x + ax, z + az, y), (x + bx, z + bz, y), (x + bx, z + bz, t), (x + ax, z + az, t)], "body")
    mesh = bpy.data.meshes.new("terrain")
    mesh.from_pydata(verts, [], [list(f) for f in faces])
    for n in names:
        mesh.materials.append(flat(colors[n]))
    mesh.polygons.foreach_set("material_index", mats)
    bpy.context.scene.collection.objects.link(bpy.data.objects.new("terrain", mesh))


class Forest:
    """Каждая модель импортируется один раз, дальше экземпляры коллекции."""
    def __init__(self, palette):
        self.palette, self.kinds, self.placed = palette, {}, []

    def source(self, model):
        if model not in self.kinds:
            before = set(bpy.data.objects)
            bpy.ops.import_scene.fbx(filepath=os.path.join(KIT, model + ".fbx"))
            new = [o for o in bpy.data.objects if o not in before]
            bpy.context.view_layer.update()
            col = bpy.data.collections.new(model)
            pts = []
            for o in new:
                if o.type == "MESH":
                    pts += [o.matrix_world @ Vector(c) for c in o.bound_box]
                    for s in o.material_slots:
                        if s.material:
                            s.material = K["material"](s.material.name, self.palette)
                for c in list(o.users_collection):
                    c.objects.unlink(o)
                col.objects.link(o)
            lo, hi = min(p.z for p in pts), max(p.z for p in pts)
            col.instance_offset = (0, 0, lo)
            self.kinds[model] = col, hi - lo
        return self.kinds[model]

    def show(self, trees):
        for o in self.placed:
            bpy.data.objects.remove(o)
        self.placed = []
        for x, z, y, kind, h, variant, yaw in trees:
            col, full = self.source(f"{MODEL[kind]}_{variant % 5 + 1}")
            o = bpy.data.objects.new("t", None)
            o.instance_type, o.instance_collection = "COLLECTION", col
            o.scale = [h / full] * 3
            o.location, o.rotation_euler = (x + .5, z + .5, y), (0, 0, yaw)
            bpy.context.scene.collection.objects.link(o)
            self.placed.append(o)


def camera(s, target):
    cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
    cam.data.sensor_fit, cam.data.angle, cam.data.clip_end = "VERTICAL", math.radians(26), 400
    # игра смотрит в сторону +x +z под углом 35° с 80 м
    look = Vector((math.cos(math.radians(35)) / math.sqrt(2), math.cos(math.radians(35)) / math.sqrt(2), -math.sin(math.radians(35))))
    cam.location = target - look * 80
    cam.rotation_euler = look.to_track_quat("-Z", "Y").to_euler()
    s.collection.objects.link(cam)
    s.camera = cam
    bpy.context.view_layer.update()
    return cam


def in_frame(s, cam, p):
    from bpy_extras.object_utils import world_to_camera_view
    v = world_to_camera_view(s, cam, p)
    return 0 < v.x < 1 and 0 < v.y < 1 and v.z > 0


def thicken(rng, trees, top, seen, need, blocked, mix, roads):
    """Досаживает деревья группами по 3–7 на ровную землю в стороне от дорог, предметов и обрывов."""
    taken = {(t[0], t[1]) for t in trees}

    def ok(c, soft):
        if c not in top or c in blocked or top[c][2] not in soft:
            return False
        near = [(c[0] + i, c[1] + j) for i in (-1, 0, 1) for j in (-1, 0, 1)]
        if any(n not in top or abs(top[n][1] - top[c][1]) > .5 or top[n][2] in roads for n in near):
            return False
        return all(max(abs(c[0] - t[0]), abs(c[1] - t[1])) >= 2 for t in taken)
    trees, groups = list(trees), []
    for soft, apart in ((("grass",), 7), (("grass",), 5), (("grass", "ruins", "cobble", "stone", "dirt"), 6)):
        for _ in range(4000):
            if need <= 0:
                return trees
            seed = rng.choice(seen)
            if not ok(seed, soft) or any(math.dist(seed, g) < apart for g in groups):
                continue
            groups.append(seed)
            for _ in range(min(need, rng.randint(3, 7))):
                spots = [c for c in ((seed[0] + i, seed[1] + j) for i in range(-4, 5) for j in range(-4, 5)) if ok(c, soft)]
                if not spots:
                    break
                c = min(rng.sample(spots, min(4, len(spots))), key=lambda q: math.dist(q, seed))
                kind = rng.choice(mix)
                trees.append((*c, top[c][1], kind, HEIGHT.get(kind, 4.6) * rng.uniform(.8, 1.2), rng.randrange(5), rng.uniform(0, 6.28)))
                taken.add(c)
                need -= 1
        groups = []
    return trees


def run(region):
    name, *densities = REGIONS[region]
    d, blocks, top = cells(name)
    fire = next(o for o in d["objects"] if o["id"] == "bonfire_1")
    fx, fy, fz = map(int, fire["cell"].split(","))
    s = K["scene"]()
    bpy.data.objects.remove(next(o for o in bpy.data.objects if o.type == "MESH"))
    s.render.engine = "BLENDER_EEVEE" if bpy.app.version[0] >= 5 else "BLENDER_EEVEE_NEXT"
    s.view_settings.view_transform = "Standard"
    s.render.resolution_x, s.render.resolution_y = 1280, 720
    s.render.image_settings.file_format, s.render.image_settings.quality = "JPEG", 86
    cam = camera(s, Vector((fx + .5, fz + .5, fy)))
    terrain(region, blocks, (fx, fz))
    K["cube"](fx + 2.5, fz - .5)
    hero = bpy.context.object
    hero.location.z = top.get((fx + 2, fz - 1), (0, fy))[1] + .5
    hero.data.materials[0] = flat("#F4F4F8")
    bpy.ops.mesh.primitive_uv_sphere_add(radius=.5, location=(fx + .5, fz + .5, fy + .4))
    glow = flat("#FF8A2E")
    e = next(x for x in glow.node_tree.nodes if x.type == "BSDF_PRINCIPLED").inputs
    e["Emission Color"].default_value, e["Emission Strength"].default_value = K["lin"]("#FF8A2E"), 4
    bpy.context.object.data.materials.append(glow)

    now, mix = [], []
    for p in d["props"]:
        if p["type"] in MODEL:
            x, y, z = map(int, p["cell"].split(","))
            h = float(p["size"].split(",")[2]) if p.get("size") else HEIGHT.get(p["type"], 4)
            mix.append(p["type"])
            now.append((x, z, top.get((x, z), (0, y))[1] if abs(top.get((x, z), (0, y))[1] - y) <= 1 else y, p["type"], h, p.get("variant", 0), math.radians(p.get("yaw", 0))))
    blocked = set()
    for o in d["objects"] + d["points"] + [p for p in d["props"] if p["type"].startswith("castle")]:
        x, _, z = map(int, o["cell"].split(","))
        r = 4 if o.get("kind") == "Bonfire" else 3 if o.get("kind") else 1
        blocked |= {(x + i, z + j) for i in range(-r, r + 1) for j in range(-r, r + 1)}
    seen = [c for c, t in top.items() if in_frame(s, cam, Vector((c[0] + .5, c[1] + .5, t[1])))]
    inside = [t for t in now if (t[0], t[1]) in set(seen)]
    forest, counts, trees = Forest(PALETTE[region]), {"cells": len(seen)}, now
    for letter, density in zip("abc", [None] + densities):
        if density:
            have = len([t for t in trees if (t[0], t[1]) in set(seen)])
            trees = thicken(random.Random(7), trees, top, seen, round(density * len(seen) / 100) - have, blocked, mix, () if region == "cemetery" else ("dirt",))
        forest.show(trees)
        counts[letter] = len([t for t in trees if (t[0], t[1]) in set(seen)])
        s.render.filepath = os.path.join(OUT, f"{region}_{letter}.jpg")
        bpy.ops.render.render(write_still=True)
    print("DENSITY", region, counts, "now", len(inside))
    return counts


os.makedirs(OUT, exist_ok=True)
path = os.path.join(OUT, "counts.json")
result = json.load(open(path)) if os.path.exists(path) else {}
for r in (sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else None) or REGIONS:
    result[r] = run(r)
    json.dump(result, open(path, "w"), indent=1)
