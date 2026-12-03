"""
Осыпь у краёв раскрытых блоков (шаг 4б раскрытия мира): мелкие камни у подножия стен и на углах уступов.

Запуск без окна (из корня проекта):
    "C:/Program Files/Blender Foundation/Blender 5.3/blender.exe" -b --factory-startup --python Tools/Blender/make_rubble.py

Всё строится кодом и детерминированно (свой seed на модель): поменяй числа и запусти снова.
Модели — Assets/Game/Art/Models/Rubble/Rubble_<i>.fbx, один слот материала (камень). Префабы с материалом
(ColorsAction/Foliage, панч при раскрытии) — Unity: ColorsAction → Art → Build Rubble Kit (RubbleKitBuilder),
Resources/Rubble/Rubble_<i>. Раскладка в мире — Logic EdgeRubble (Reveal.json edges.rubble).

Соглашения как у make_models.py: Blender Z вверх, экспорт Y вверх / -Z вперёд с запечёнными осями.
Начало координат — середина основания (камень чуть утоплен, чтобы не висел над неровным верхом).
Размер — около 0.3 м по большей стороне при масштабе 1; россыпь масштабирует (edges.rubble minScale/maxScale).
"""

import math
import os
import random

import bmesh
import bpy

HERE = os.path.dirname(os.path.abspath(__file__))
PROJECT = os.path.abspath(os.path.join(HERE, "..", ".."))
OUT_FBX = os.path.join(PROJECT, "Assets", "Game", "Art", "Models", "Rubble")
PREVIEW = os.path.join(PROJECT, "Temp", "RubblePreview.png")

# (имя, seed, размер x/y/z в м, подразбиение (1 — 20 граней, 2 — 80), неровность, сколько штук в кучке)
MODELS = [
    ("Rubble_0", 11, (0.30, 0.24, 0.17), 2, 0.22, 1),  # плоский камень
    ("Rubble_1", 23, (0.24, 0.22, 0.20), 2, 0.25, 1),  # округлый
    ("Rubble_2", 37, (0.34, 0.20, 0.14), 2, 0.20, 1),  # вытянутый скол
    ("Rubble_3", 51, (0.16, 0.14, 0.11), 1, 0.25, 3),  # кучка мелких сколов
    ("Rubble_4", 67, (0.20, 0.18, 0.24), 2, 0.28, 1),  # угловатый обломок
]


def reset_scene():
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete()
    for block in (bpy.data.meshes, bpy.data.materials):
        for item in list(block):
            block.remove(item)


def stone_material():
    mat = bpy.data.materials.get("Stone") or bpy.data.materials.new("Stone")
    mat.use_nodes = True
    bsdf = next(n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    rgba = (0.62, 0.60, 0.57, 1.0)
    bsdf.inputs["Base Color"].default_value = rgba
    bsdf.inputs["Roughness"].default_value = 0.85
    mat.diffuse_color = rgba
    return mat


def rock(bm, rnd, size, subdiv, rough, offset):
    """Камень: икосфера с детерминированным сдвигом вершин, приплюснута снизу, грани плоские."""
    geom = bmesh.ops.create_icosphere(bm, subdivisions=subdiv, radius=0.5)
    verts = [v for v in geom["verts"]]
    for v in verts:
        n = v.co.normalized()
        k = 1.0 + rough * (rnd.random() * 2.0 - 1.0)
        v.co = n * 0.5 * k
    sx, sy, sz = size
    for v in verts:
        v.co.x *= sx
        v.co.y *= sy
        v.co.z *= sz
        # низ срезан: камень лежит, а не стоит на острие
        v.co.z = max(v.co.z, -sz * 0.3)
        v.co.z += sz * 0.22
        v.co.x += offset[0]
        v.co.y += offset[1]
    # поворот вокруг вертикали, чтобы кучка не была одинаковой
    a = rnd.random() * math.tau
    ca, sa = math.cos(a), math.sin(a)
    for v in verts:
        x, y = v.co.x - offset[0], v.co.y - offset[1]
        v.co.x = offset[0] + x * ca - y * sa
        v.co.y = offset[1] + x * sa + y * ca


def build(name, seed, size, subdiv, rough, count, mat):
    rnd = random.Random(seed)
    bm = bmesh.new()
    if count == 1:
        rock(bm, rnd, size, subdiv, rough, (0.0, 0.0))
    else:
        for i in range(count):
            s = 0.6 + 0.4 * rnd.random()
            ang = i / count * math.tau + rnd.random() * 0.8
            d = 0.07 + 0.05 * rnd.random()
            rock(bm, rnd, (size[0] * s, size[1] * s, size[2] * s), subdiv, rough, (math.cos(ang) * d, math.sin(ang) * d))
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    mesh = bpy.data.meshes.new(name)
    bm.to_mesh(mesh)
    bm.free()
    for p in mesh.polygons:
        p.use_smooth = False
    mesh.materials.append(mat)
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    return obj


def export(obj, filename):
    os.makedirs(OUT_FBX, exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    tri = obj.modifiers.new("Triangulate", "TRIANGULATE")
    bpy.context.view_layer.objects.active = obj
    path = os.path.join(OUT_FBX, filename)
    bpy.ops.export_scene.fbx(
        filepath=path, use_selection=True, object_types={"MESH"}, apply_scale_options="FBX_SCALE_ALL",
        axis_forward="-Z", axis_up="Y", bake_space_transform=True, use_mesh_modifiers=True,
        mesh_smooth_type="FACE", add_leaf_bones=False, bake_anim=False, use_tspace=False, path_mode="STRIP")
    obj.modifiers.remove(tri)
    return path


def tri_count(obj):
    return sum(len(p.vertices) - 2 for p in obj.data.polygons)


def main():
    reset_scene()
    mat = stone_material()
    for name, seed, size, subdiv, rough, count in MODELS:
        obj = build(name, seed, size, subdiv, rough, count, mat)
        path = export(obj, name + ".fbx")
        print(f"{name}: {tri_count(obj)} tris -> {path}")


main()
