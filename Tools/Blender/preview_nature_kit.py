"""
Листы «что уже есть» из природного кита для Docs/ObjectPlan_ChatGPT.pdf: деревья, мелочь, листва по локациям (kit_*.jpg, leaves_*.jpg).

    blender -b --factory-startup --python Tools/Blender/preview_nature_kit.py
Размеры как в игре (высота из Props.json), рядом куб 1 м. Результат — Docs/ObjectPlan/kit_*.jpg
"""
import json
import math
import os

import bpy
from mathutils import Vector

ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
KIT = os.path.join(ROOT, "Assets", "Game", "Art", "External", "Stylized Nature MegaKit[Standard]")
OUT = os.path.join(ROOT, "Docs", "ObjectPlan")
TEX = {"Leaves_NormalTree": "Leaves_NormalTree_C", "Leaves_TwistedTree": "Leaves_TwistedTree_C", "Leaves_Pine": "Leaf_Pine_C",
       "Rocks": "Rocks_Diffuse", "PathRocks": "PathRocks_Diffuse"}
FOLIAGE = json.load(open(os.path.join(ROOT, "Assets", "StreamingAssets", "Configs", "Foliage.json"), encoding="utf-8-sig"))["regions"]


def lin(h):
    c = [int(h[i:i + 2], 16) / 255 for i in (1, 3, 5)]
    return [x / 12.92 if x <= 0.04045 else ((x + 0.055) / 1.055) ** 2.4 for x in c] + [1]


def material(name, palette=None):
    key = name.split(".")[0]
    mat = bpy.data.materials.new(key + "_" + (palette[0] if palette else ""))
    mat.use_nodes = True
    n, l = mat.node_tree.nodes, mat.node_tree.links
    bsdf = next(x for x in n if x.type == "BSDF_PRINCIPLED")
    bsdf.inputs["Roughness"].default_value = 1
    path = os.path.join(KIT, "Textures", TEX.get(key, key) + ".png")
    if not os.path.exists(path):
        bsdf.inputs["Base Color"].default_value = lin("#8FBF3F")
        return mat
    img = n.new("ShaderNodeTexImage")
    img.image = bpy.data.images.load(path, check_existing=True)
    l.new(img.outputs["Color"], bsdf.inputs["Base Color"])
    if "Bark" not in key and "Rocks" not in key:
        cut = n.new("ShaderNodeMath")
        cut.operation = "GREATER_THAN"
        cut.inputs[1].default_value = 0.4
        l.new(img.outputs["Alpha"], cut.inputs[0])
        l.new(cut.outputs[0], bsdf.inputs["Alpha"])
    if palette and "Leaves" in key:
        coord, sep, ramp = n.new("ShaderNodeTexCoord"), n.new("ShaderNodeSeparateXYZ"), n.new("ShaderNodeValToRGB")
        l.new(coord.outputs["Normal"], sep.inputs[0])
        half = n.new("ShaderNodeMapRange")
        half.inputs["From Min"].default_value = -0.8
        l.new(sep.outputs[2], half.inputs["Value"])
        l.new(half.outputs[0], ramp.inputs[0])
        ramp.color_ramp.elements[0].color, ramp.color_ramp.elements[1].color = lin(palette[0]), lin(palette[2])
        ramp.color_ramp.elements.new(0.5).color = lin(palette[1])
        l.new(ramp.outputs[0], bsdf.inputs["Base Color"])
    return mat


def add(model, x, y, height, palette=None):
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=os.path.join(KIT, "FBX (Unity)", model + ".fbx"))
    new = [o for o in bpy.data.objects if o not in before]
    bpy.context.view_layer.update()
    meshes = [o for o in new if o.type == "MESH"]
    pts = [o.matrix_world @ Vector(c) for o in meshes for c in o.bound_box]
    lo, hi = min(p.z for p in pts), max(p.z for p in pts)
    k = height / (hi - lo)
    root = bpy.data.objects.new("root", None)
    bpy.context.scene.collection.objects.link(root)
    for o in new:
        if o.parent is None:
            o.parent = root
    cx, cy = (min(p.x for p in pts) + max(p.x for p in pts)) / 2, (min(p.y for p in pts) + max(p.y for p in pts)) / 2
    root.scale = (k, k, k)
    root.location = (x - cx * k, y - cy * k, -lo * k)
    for o in meshes:
        for s in o.material_slots:
            if s.material:
                s.material = material(s.material.name, palette)


def cube(x, y):
    bpy.ops.mesh.primitive_cube_add(size=1, location=(x, y, 0.5))
    o = bpy.context.object
    b = o.modifiers.new("b", "BEVEL")
    b.width, b.segments = 0.08, 4
    m = bpy.data.materials.new("cube")
    m.use_nodes = True
    next(x for x in m.node_tree.nodes if x.type == "BSDF_PRINCIPLED").inputs["Base Color"].default_value = lin("#B9BCC4")
    o.data.materials.append(m)


def scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    s = bpy.context.scene
    w = bpy.data.worlds.new("w")
    s.world = w
    w.use_nodes = True
    next(x for x in w.node_tree.nodes if x.type == "BACKGROUND").inputs[0].default_value = lin("#C9C4DA")
    sun = bpy.data.objects.new("sun", bpy.data.lights.new("sun", "SUN"))
    sun.data.energy, sun.data.color, sun.data.angle = 3.0, (1, 0.93, 0.82), 0.03
    sun.rotation_euler = (math.radians(42), 0, math.radians(-35))
    s.collection.objects.link(sun)
    bpy.ops.mesh.primitive_plane_add(size=400)
    m = bpy.data.materials.new("floor")
    m.use_nodes = True
    f = next(x for x in m.node_tree.nodes if x.type == "BSDF_PRINCIPLED").inputs
    f["Base Color"].default_value, f["Roughness"].default_value = lin("#B4B0BC"), 1
    bpy.context.object.data.materials.append(m)
    return s


def shoot(s, name, center, width, aspect):
    cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
    cam.data.type, cam.data.ortho_scale = "ORTHO", width
    d = Vector((0, -math.cos(math.radians(30)), math.sin(math.radians(30))))
    cam.location = Vector(center) + d * 80
    cam.rotation_euler = (-d).to_track_quat("-Z", "Y").to_euler()
    cam.data.clip_end = 400
    s.collection.objects.link(cam)
    s.camera = cam
    try:
        s.render.engine = "BLENDER_EEVEE"
    except TypeError:
        s.render.engine = "BLENDER_EEVEE_NEXT"
    s.view_settings.view_transform = "Standard"
    size = 1200 if name.startswith("leaves") else 2000
    s.render.resolution_x, s.render.resolution_y = size, round(size / aspect)
    s.render.image_settings.file_format = "JPEG"
    s.render.image_settings.quality = 90
    s.render.filepath = os.path.join(OUT, name + ".jpg")
    bpy.ops.render.render(write_still=True)


os.makedirs(OUT, exist_ok=True)
s = scene()
for row, (kind, h) in enumerate((("CommonTree", 4.6), ("Pine", 4.6), ("TwistedTree", 6), ("DeadTree", 5))):
    for i in range(5):
        add(f"{kind}_{i + 1}", (row % 2) * 24 + i * 4.6, -(row // 2) * 14, h)
cube(-3.2, 0)
cube(-3.2, -14)
shoot(s, "kit_trees", (19.6, -7, 2.4), 50, 3.4)

s = scene()
small = [("Bush_Common", 1), ("Bush_Common_Flowers", 1), ("Fern_1", .5), ("Plant_1", .5), ("Plant_1_Big", .75), ("Plant_7_Big", .2), ("Flower_3_Group", .7),
         ("Flower_4_Group", .7), ("Mushroom_Common", .3), ("Mushroom_Laetiporus", .4), ("Clover_1", .3), ("Rock_Medium_1", 1.4), ("Rock_Medium_2", 1.3), ("Rock_Medium_3", 1.6)]
for i, (m, h) in enumerate(small):
    add(m, (i % 7) * 2.3, -(i // 7) * 4.2, h)
cube(-1.9, 0)
shoot(s, "kit_small", (6.2, -2.1, .4), 18.6, 3.8)

s = scene()
for i, p in enumerate(FOLIAGE.values()):
    add("CommonTree_1", i * 4.6, 0, 4.6, p)
cube(-3, 0)
shoot(s, "kit_leaves", (17.6, 0, 2), 46, 8)

for region, p in FOLIAGE.items():
    s = scene()
    for i, (m, h) in enumerate((("CommonTree_1", 4.6), ("CommonTree_3", 4.6), ("TwistedTree_1", 6), ("Bush_Common", 1))):
        add(m, (0, 3.6, 8.2, 11.6)[i], 0, h, p)
    cube(-2.6, 0)
    shoot(s, "leaves_" + region, (4.9, 0, 2.5), 17.5, 2.3)
