"""
Модели босса «Chroma A» (GDD, раздел 11; референсы Docs/Boss/ref1..3) — FBX в Assets/Game/Art/Models/Boss.

Запуск без окна (из корня проекта):
    "C:/Program Files/Blender Foundation/Blender 5.3/blender.exe" -b --factory-startup --python Tools/Blender/make_boss_models.py

Соглашения те же, что в make_models.py: Blender Z вверх, лицом к -Y; в Unity лицо смотрит по +Z.
Грани отсортированы по слоту материала: номер сабмеша = номер слота (материалы назначает Editor/BossArtBuilder).

    BossBody      куб 1×1×1, начало — центр низа (масштаб в игре — bodySize). Сетка частая: тело гнёт CubeDeformer.
                  0 Stone (каменная оболочка, UV: каждая грань — вся текстура), 1 Eyes (глаза, UV 0..1 на глаз),
                  2 Core (зелёное ядро внутри: видно в сколах), 3 Brow (тёмные брови, злой взгляд — референс 1).
    BossFist      кулак 1×1×1 ребром вперёд, начало — центр низа, большой палец сверху у тела (в Unity +X); правую руку игра отражает.
                  0 Stone, 1 Core.
    BossCrystal   ромб второй стадии: высота и ширина 1, начало — центр (масштаб — crystal.width/height).
                  Объекты: CrystalCore (0 Crystal, 1 Glow — светящиеся грани, 2 Cap — свежий скол),
                  CrystalTip0..5 (уголки: верх, низ, +X, −X, +Y, −Y — отваливаются по здоровью; 0 Crystal, 1 Cap),
                  CrystalCracks1, CrystalCracks2 (трещины по стадиям; 0 Glow).
    BossShard0..2 осколки кольца вокруг ромба (референс 3), длина 1, начало — центр. 0 Stone.
    BossRock0..2  камни груды (лежат на боссе, пока он спит), размер ~1, начало — центр. 0 Stone.
    GreenShard    награда: зелёный осколок, высота 1, начало — низ. 0 Crystal, 1 Glow.
"""

import math
import os
import random

import bmesh
import bpy
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
PROJECT = os.path.abspath(os.path.join(HERE, "..", ".."))
OUT_FBX = os.path.join(PROJECT, "Assets", "Game", "Art", "Models", "Boss")
OUT_BLEND = os.path.join(PROJECT, "Art", "Blender")


# --------------------------------------------------------------------------- общее

def reset_scene():
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete()
    for block in (bpy.data.meshes, bpy.data.materials):
        for item in list(block):
            block.remove(item)


def material(name, rgba):
    mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = next(n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    bsdf.inputs["Base Color"].default_value = rgba
    mat.diffuse_color = rgba
    return mat


MAT = {}


def mats(*names):
    colors = {
        "Stone": (0.42, 0.40, 0.48, 1), "Eyes": (1.0, 0.7, 0.3, 1), "Core": (0.3, 1.0, 0.15, 1),
        "Brow": (0.05, 0.04, 0.06, 1), "Crystal": (0.15, 0.5, 0.15, 1), "Glow": (0.5, 1.0, 0.2, 1),
        "Cap": (0.6, 1.0, 0.3, 1),
    }
    return [MAT.setdefault(n, material(n, colors[n])) for n in names]


def noise3(p, seed=0):
    """Детерминированный шум в [-1, 1] по координате: общие вершины смещаются одинаково (без дыр)."""
    x = math.sin(p.x * 12.9898 + p.y * 78.233 + p.z * 37.719 + seed * 4.123) * 43758.5453
    return (x - math.floor(x)) * 2.0 - 1.0


def finish(bm, name, materials, sort=True):
    """Объект из bmesh: нормали наружу, грани по слотам (номер сабмеша = слот), плоское затенение (камень гранями)."""
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    if sort:
        bm.faces.sort(key=lambda f: f.material_index)
        bm.faces.index_update()
    mesh = bpy.data.meshes.new(name)
    bm.to_mesh(mesh)
    bm.free()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    for m in materials:
        mesh.materials.append(m)
    for poly in mesh.polygons:
        poly.use_smooth = False
    return obj


def cube_uv(bm, faces, lo, hi, rotate=True):
    """UV кубической проекцией: грань куба [lo..hi] — вся текстура; соседние грани повёрнуты, чтобы не повторялись."""
    uv = bm.loops.layers.uv.verify()
    size = Vector((hi.x - lo.x, hi.y - lo.y, hi.z - lo.z))
    for f in faces:
        n = f.normal
        ax = max(range(3), key=lambda i: abs(n[i]))
        u_axis, v_axis = [(1, 2), (0, 2), (0, 1)][ax]
        turn = (ax * 2 + (1 if n[ax] > 0 else 0)) % 4 if rotate else 0
        for loop in f.loops:
            p = loop.vert.co
            u = (p[u_axis] - lo[u_axis]) / size[u_axis]
            v = (p[v_axis] - lo[v_axis]) / size[v_axis]
            if n[ax] < 0 and ax != 2:
                u = 1 - u
            for _ in range(turn):
                u, v = v, 1 - u
            loop[uv].uv = (u, v)


def planar_uv(bm, faces, lo, hi, axes=(0, 2)):
    uv = bm.loops.layers.uv.verify()
    for f in faces:
        for loop in f.loops:
            p = loop.vert.co
            loop[uv].uv = ((p[axes[0]] - lo[0]) / (hi[0] - lo[0]), (p[axes[1]] - lo[1]) / (hi[1] - lo[1]))


def rounded_grid_cube(bm, half, cuts, radius, mat_index, jitter, seed, center_z, center_xy=(0.0, 0.0)):
    """Скруглённый куб с частой сеткой (как тело игрока) и неровной каменной поверхностью."""
    before = set(bm.faces)
    geom = bmesh.ops.create_cube(bm, size=half * 2)
    verts = geom["verts"]
    edges = list({e for v in verts for e in v.link_edges})
    bmesh.ops.subdivide_edges(bm, edges=edges, cuts=cuts, use_grid_fill=True)
    new_faces = [f for f in bm.faces if f not in before]
    new_verts = {v for f in new_faces for v in f.verts}
    inner = half - radius
    for v in new_verts:
        p = v.co.copy()
        q = Vector((max(-inner, min(inner, p.x)), max(-inner, min(inner, p.y)), max(-inner, min(inner, p.z))))
        d = p - q
        if d.length > 1e-6:
            n = d.normalized()
            v.co = q + n * radius
        else:
            ax = max(range(3), key=lambda i: abs(p[i]))
            n = Vector((0, 0, 0))
            n[ax] = 1 if p[ax] > 0 else -1
        # Каменная неровность: крупные «плиты» и мелкая рябь.
        big = noise3(Vector((round(p.x * 3) / 3, round(p.y * 3) / 3, round(p.z * 3) / 3)), seed)
        small = noise3(p, seed + 1)
        v.co += n * (big * jitter * 0.6 + small * jitter * 0.4)
    for v in new_verts:
        v.co.z += center_z
        v.co.x += center_xy[0]
        v.co.y += center_xy[1]
    for f in new_faces:
        f.material_index = mat_index
    return new_faces


def add_box(bm, lo, hi, mat_index, bevel=0.0, cuts=0, jitter=0.0, seed=0):
    before = set(bm.faces)
    geom = bmesh.ops.create_cube(bm, size=1.0)
    c = (Vector(lo) + Vector(hi)) * 0.5
    s = Vector(hi) - Vector(lo)
    for v in geom["verts"]:
        v.co = Vector((c.x + v.co.x * s.x, c.y + v.co.y * s.y, c.z + v.co.z * s.z))
    new_verts = list(geom["verts"])
    if cuts > 0:
        edges = list({e for v in new_verts for e in v.link_edges})
        res = bmesh.ops.subdivide_edges(bm, edges=edges, cuts=cuts, use_grid_fill=True)
        new_verts = list({v for f in bm.faces if f not in before for v in f.verts})
    if bevel > 0:
        edges = list({e for v in new_verts for e in v.link_edges if e.verts[0] in new_verts and e.verts[1] in new_verts})
        sharp = [e for e in edges if len(e.link_faces) == 2 and e.calc_face_angle(0) > math.radians(40)]
        bmesh.ops.bevel(bm, geom=sharp, offset=bevel, segments=1, affect="EDGES", profile=0.5)
    new_faces = [f for f in bm.faces if f not in before]
    if jitter > 0:
        for v in {v for f in new_faces for v in f.verts}:
            d = v.co - c
            v.co += d.normalized() * noise3(v.co, seed) * jitter if d.length > 1e-6 else Vector()
    for f in new_faces:
        f.material_index = mat_index
    return new_faces


def prism(bm, outline, y0, y1, mat_index):
    """Плоская пластина по контуру в плоскости XZ (лицом к -Y) от y0 до y1."""
    before = set(bm.faces)
    front = [bm.verts.new((x, y0, z)) for x, z in outline]
    back = [bm.verts.new((x, y1, z)) for x, z in outline]
    bm.faces.new(list(reversed(front)))
    bm.faces.new(back)
    n = len(outline)
    for i in range(n):
        j = (i + 1) % n
        bm.faces.new((front[i], front[j], back[j], back[i]))
    new_faces = [f for f in bm.faces if f not in before]
    for f in new_faces:
        f.material_index = mat_index
    bmesh.ops.recalc_face_normals(bm, faces=new_faces)
    return new_faces


def bar(bm, a, b, thick, mat_index, out=None):
    """Тонкий брусок от a до b (светящиеся грани и трещины ромба). out — куда выдвинуть (наружу от поверхности)."""
    a, b = Vector(a), Vector(b)
    d = (b - a)
    if d.length < 1e-5:
        return []
    d.normalize()
    up = Vector(out).normalized() if out is not None else Vector((0, 0, 1))
    if abs(d.dot(up)) > 0.95:
        up = Vector((1, 0, 0))
    side = d.cross(up).normalized() * thick * 0.5
    norm = side.cross(d).normalized() * thick * 0.5
    if out is not None and norm.dot(Vector(out)) < 0:
        norm = -norm
    lift = norm * 1.0
    corners = []
    for p in (a, b):
        corners.append([p + lift + s * side + t * norm for s, t in ((-1, -1), (1, -1), (1, 1), (-1, 1))])
    vs = [[bm.verts.new(c) for c in ring] for ring in corners]
    faces = [bm.faces.new(list(reversed(vs[0]))), bm.faces.new(vs[1])]
    for i in range(4):
        j = (i + 1) % 4
        faces.append(bm.faces.new((vs[0][i], vs[0][j], vs[1][j], vs[1][i])))
    for f in faces:
        f.material_index = mat_index
    bmesh.ops.recalc_face_normals(bm, faces=faces)
    return faces


def export(objs, filename):
    os.makedirs(OUT_FBX, exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
        if not any(m.type == "TRIANGULATE" for m in o.modifiers):
            tri = o.modifiers.new("Triangulate", "TRIANGULATE")
            tri.quad_method = "BEAUTY"
            tri.ngon_method = "BEAUTY"
    bpy.context.view_layer.objects.active = objs[0]
    path = os.path.join(OUT_FBX, filename)
    bpy.ops.export_scene.fbx(
        filepath=path, use_selection=True, object_types={"MESH"}, apply_scale_options="FBX_SCALE_ALL",
        axis_forward="-Z", axis_up="Y", bake_space_transform=True, use_mesh_modifiers=True,
        mesh_smooth_type="FACE", add_leaf_bones=False, bake_anim=False, use_tspace=False)
    print("exported", path)


# --------------------------------------------------------------------------- тело

def make_body():
    bm = bmesh.new()
    shell = rounded_grid_cube(bm, 0.5, 9, 0.07, 0, 0.018, 3, 0.5)
    cube_uv(bm, shell, Vector((-0.5, -0.5, 0.0)), Vector((0.5, 0.5, 1.0)))
    # Зелёное ядро внутри: в сколах (CubeDeformer вдавливает углы оболочки) оно проступает наружу.
    core = rounded_grid_cube(bm, 0.43, 3, 0.03, 2, 0.01, 9, 0.5)
    cube_uv(bm, core, Vector((-0.43, -0.43, 0.07)), Vector((0.43, 0.43, 0.93)), rotate=False)

    # Глаза: щели со скошенным верхом (злой взгляд, референс 1); UV 0..1 на каждый глаз.
    front = -0.5 - 0.008
    for side in (-1, 1):
        x0, x1 = 0.08 * side, 0.27 * side
        lo, hi = (min(x0, x1), 0.52), (max(x0, x1), 0.63)
        inner_top, outer_top = 0.61, 0.66
        outline = [(x0, 0.53), (x1, 0.53), (x1, outer_top), (x0, inner_top)] if side > 0 else \
                  [(x1, 0.53), (x0, 0.53), (x0, inner_top), (x1, outer_top)]
        eye = prism(bm, outline, front - 0.01, front + 0.03, 1)
        planar_uv(bm, eye, (lo[0], lo[1]), (hi[0], hi[1] + 0.05))
        # Бровь: тёмный клин над глазом, к носу ниже.
        brow = [(x0 - 0.01 * side, inner_top + 0.005), (x1 + 0.02 * side, outer_top + 0.005),
                (x1 + 0.02 * side, outer_top + 0.07), (x0 - 0.01 * side, inner_top + 0.045)]
        if side < 0:
            brow = list(reversed(brow))
        bf = prism(bm, brow, front - 0.03, front + 0.03, 3)
        planar_uv(bm, bf, (-0.5, 0.0), (0.5, 1.0))
    return [finish(bm, "BossBody", mats("Stone", "Eyes", "Core", "Brow"))]


# --------------------------------------------------------------------------- кулак

def make_fist():
    """Кулак ребром вперёд (референс 1): большой палец сверху у тела, четыре пальца — поперечные бруски на передней грани
    один над другим, ладонь смотрит к телу. Сторона тела — -X в Blender: при импорте в Unity ось X отражается, и там это
    +X — внутренняя сторона левой руки; правую руку игра отражает."""
    bm = bmesh.new()
    parts = []
    parts += add_box(bm, (-0.42, -0.22, 0.0), (0.5, 0.5, 0.86), 0, bevel=0.05, cuts=2, jitter=0.02, seed=1)
    for i in range(4):
        z0 = 0.03 + i * 0.205
        parts += add_box(bm, (-0.4, -0.5, z0), (0.44, -0.18, z0 + 0.19), 0, bevel=0.04, cuts=1, jitter=0.015, seed=10 + i)
    # Большой палец лежит сверху поперёк верхнего пальца, ближе к телу.
    parts += add_box(bm, (-0.5, -0.47, 0.8), (-0.02, 0.08, 1.0), 0, bevel=0.04, cuts=1, jitter=0.015, seed=20)
    cube_uv(bm, parts, Vector((-0.5, -0.5, 0.0)), Vector((0.5, 0.5, 1.0)))
    # Ядро — внутри ладони: под камнем его не видно, пока кулак цел.
    core = rounded_grid_cube(bm, 0.3, 2, 0.03, 1, 0.01, 5, 0.43, (0.04, 0.14))
    cube_uv(bm, core, Vector((-0.26, -0.16, 0.13)), Vector((0.34, 0.44, 0.73)), rotate=False)
    return [finish(bm, "BossFist", mats("Stone", "Core"))]


# --------------------------------------------------------------------------- ромб

AXES = [Vector((0, 0, 1)), Vector((0, 0, -1)), Vector((1, 0, 0)), Vector((-1, 0, 0)), Vector((0, 1, 0)), Vector((0, -1, 0))]
CUT = 0.55  # уголок — всё дальше 0.55 от центра по своей оси (в долях вершины 0.5)


def octa_faces():
    """Октаэдр (вершины на осях, 0.5) с гранями, разбитыми на 4 треугольника; середины рёбер выдвинуты — огранка."""
    top, bottom = Vector((0, 0, 0.5)), Vector((0, 0, -0.5))
    ring = [Vector((0.5, 0, 0)), Vector((0, 0.5, 0)), Vector((-0.5, 0, 0)), Vector((0, -0.5, 0))]
    tris = []
    for i in range(4):
        a, b = ring[i], ring[(i + 1) % 4]
        tris.append((top, a, b))
        tris.append((bottom, b, a))
    out = []
    mids = {}

    def mid(p, q):
        key = tuple(sorted((tuple(round(c, 4) for c in p), tuple(round(c, 4) for c in q))))
        if key not in mids:
            m = (p + q) * 0.5
            # Выдвинуть к поверхности описанной «сферы» чуть-чуть: грани ломаются, но остаются плоскими кусками.
            m = m + m.normalized() * 0.035
            mids[key] = m
        return mids[key]

    for a, b, c in tris:
        ab, bc, ca = mid(a, b), mid(b, c), mid(c, a)
        out += [(a, ab, ca), (ab, b, bc), (ca, bc, c), (ab, bc, ca)]
    return out, tris


def make_crystal():
    facets, big = octa_faces()
    objs = []

    def build(keep):
        bm = bmesh.new()
        cache = {}

        def vert(p):
            k = tuple(round(c, 5) for c in p)
            if k not in cache:
                cache[k] = bm.verts.new(p)
            return cache[k]

        for a, b, c in facets:
            f = bm.faces.new((vert(a), vert(b), vert(c)))
            f.material_index = 0
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
        keep(bm)
        return bm

    def cap_holes(bm, mat_index):
        edges = [e for e in bm.edges if e.is_boundary]
        if edges:
            res = bmesh.ops.holes_fill(bm, edges=edges, sides=0)
            for f in res["faces"]:
                f.material_index = mat_index

    # Ядро: все шесть уголков отрезаны, срезы — слот Cap (светится, когда уголок отвалился).
    def core_keep(bm):
        for ax in AXES:
            geom = bm.verts[:] + bm.edges[:] + bm.faces[:]
            bmesh.ops.bisect_plane(bm, geom=geom, dist=1e-5, plane_co=ax * 0.5 * CUT, plane_no=ax, clear_outer=True)
            cap_holes(bm, 2)

    # Светящиеся грани (референс 3): рёбра огранки. Кусок ребра у уголка принадлежит уголку и пропадает вместе с ним.
    glow = {"core": []}
    for i in range(len(AXES)):
        glow[i] = []
    done = set()
    for a, b, c in facets:
        for p, q in ((a, b), (b, c), (c, a)):
            key = tuple(sorted((tuple(round(x, 4) for x in p), tuple(round(x, 4) for x in q))))
            if key in done:
                continue
            done.add(key)
            for owner, pa, pb in segment_parts(p, q):
                glow[owner].append((pa, pb, (p + q) * 0.5))

    bm = build(core_keep)
    for pa, pb, out in glow["core"]:
        bar(bm, pa, pb, 0.014, 1, out=out)
    objs.append(finish(bm, "CrystalCore", mats("Crystal", "Glow", "Cap")))

    for i, ax in enumerate(AXES):
        def tip_keep(bm, ax=ax):
            geom = bm.verts[:] + bm.edges[:] + bm.faces[:]
            bmesh.ops.bisect_plane(bm, geom=geom, dist=1e-5, plane_co=ax * 0.5 * CUT, plane_no=ax, clear_inner=True)
            cap_holes(bm, 2)

        bm = build(tip_keep)
        for pa, pb, out in glow[i]:
            bar(bm, pa, pb, 0.014, 1, out=out)
        objs.append(finish(bm, f"CrystalTip{i}", mats("Crystal", "Glow", "Cap")))

    # Трещины по стадиям: ломаные по граням внутри среза, чуть над поверхностью.
    for stage, count in ((1, 5), (2, 12)):
        rng = random.Random(40 + stage)
        bm = bmesh.new()
        for _ in range(count):
            a, b, c = big[rng.randrange(len(big))]
            n = (b - a).cross(c - a).normalized()
            if n.dot(a + b + c) < 0:
                n = -n
            u, v = rng.random(), rng.random()
            if u + v > 1:
                u, v = 1 - u, 1 - v
            p = a + (b - a) * u + (c - a) * v
            for _ in range(3):
                u2, v2 = min(0.98, max(0.02, u + rng.uniform(-0.25, 0.25))), min(0.98, max(0.02, v + rng.uniform(-0.25, 0.25)))
                if u2 + v2 > 1:
                    u2, v2 = 1 - u2, 1 - v2
                q = a + (b - a) * u2 + (c - a) * v2
                pa, pb = clip_segment(p + n * 0.02, q + n * 0.02)
                if pa is not None:
                    bar(bm, pa, pb, 0.022, 0, out=n)
                p, u, v = q, u2, v2
        objs.append(finish(bm, f"CrystalCracks{stage}", mats("Glow")))
    return objs


def segment_parts(p, q):
    """Ребро по кускам: внутри всех срезов — ядро ("core"), за срезом уголка i — уголок i."""
    lim = 0.5 * CUT
    d = q - p
    ts = [0.0, 1.0]
    for i in range(3):
        for sign in (1, -1):
            if abs(d[i]) > 1e-9:
                t = (sign * lim - p[i]) / d[i]
                if 0.0 < t < 1.0:
                    ts.append(t)
    ts.sort()
    parts = []
    for t0, t1 in zip(ts, ts[1:]):
        if t1 - t0 < 0.02:
            continue
        m = p + d * ((t0 + t1) * 0.5)
        owner = "core"
        for k, ax in enumerate(AXES):
            if m.dot(ax) > lim:
                owner = k
                break
        parts.append((owner, p + d * t0, p + d * t1))
    return parts


def clip_segment(p, q):
    """Отрезок внутри всех срезов уголков (|координата| ≤ 0.5·CUT по каждой оси); снаружи целиком — None."""
    lim = 0.5 * CUT - 0.01
    t0, t1 = 0.0, 1.0
    d = q - p
    for i in range(3):
        for sign in (1, -1):
            # sign * (p + d t)[i] <= lim
            num = lim - sign * p[i]
            den = sign * d[i]
            if abs(den) < 1e-9:
                if num < 0:
                    return None, None
                continue
            t = num / den
            if den > 0:
                t1 = min(t1, t)
            else:
                t0 = max(t0, t)
    if t1 - t0 < 0.02:
        return None, None
    return p + d * t0, p + d * t1


# --------------------------------------------------------------------------- осколки, камни, награда

def make_shards():
    objs = []
    for k in range(3):
        rng = random.Random(70 + k)
        bm = bmesh.new()
        sides = 5
        ring = []
        for i in range(sides):
            a = i / sides * math.tau + rng.uniform(-0.3, 0.3)
            r = rng.uniform(0.16, 0.26)
            ring.append(Vector((math.cos(a) * r, math.sin(a) * r * 0.7, 0.0)))
        mid = [bm.verts.new(p + Vector((0, 0, rng.uniform(-0.05, 0.05)))) for p in ring]
        tip_a = bm.verts.new((rng.uniform(-0.05, 0.05), rng.uniform(-0.04, 0.04), 0.5))
        tip_b = bm.verts.new((rng.uniform(-0.05, 0.05), rng.uniform(-0.04, 0.04), -0.5 * rng.uniform(0.6, 0.9)))
        for i in range(sides):
            j = (i + 1) % sides
            bm.faces.new((mid[i], mid[j], tip_a))
            bm.faces.new((mid[j], mid[i], tip_b))
        for f in bm.faces:
            f.material_index = 0
        cube_uv(bm, bm.faces[:], Vector((-0.3, -0.3, -0.5)), Vector((0.3, 0.3, 0.5)), rotate=False)
        objs.append(finish(bm, f"BossShard{k}", mats("Stone")))
    return objs


def make_rocks():
    objs = []
    for k in range(3):
        rng = random.Random(90 + k)
        bm = bmesh.new()
        sx, sy, sz = rng.uniform(0.8, 1.0), rng.uniform(0.7, 1.0), rng.uniform(0.55, 0.8)
        faces = add_box(bm, (-0.5 * sx, -0.5 * sy, -0.5 * sz), (0.5 * sx, 0.5 * sy, 0.5 * sz), 0, bevel=0.08, cuts=1,
                        jitter=0.07, seed=30 + k)
        # Камню — свой кусок текстуры, а не вся она: на мелких камнях не видно повтора.
        cube_uv(bm, faces, Vector((-0.5, -0.5, -0.5)), Vector((0.5, 0.5, 0.5)))
        uv = bm.loops.layers.uv.verify()
        piece, off = 0.3, (rng.uniform(0, 0.7), rng.uniform(0, 0.7))
        for f in faces:
            for loop in f.loops:
                u, v = loop[uv].uv
                loop[uv].uv = (off[0] + u * piece, off[1] + v * piece)
        objs.append(finish(bm, f"BossRock{k}", mats("Stone")))
    return objs


def make_green_shard():
    facets, _ = octa_faces()
    bm = bmesh.new()
    cache = {}

    def vert(p):
        q = Vector((p.x * 0.5, p.y * 0.5, p.z + 0.5))
        k = tuple(round(c, 5) for c in q)
        if k not in cache:
            cache[k] = bm.verts.new(q)
        return cache[k]

    for a, b, c in facets:
        bm.faces.new((vert(a), vert(b), vert(c))).material_index = 0
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    # Светятся только рёбра октаэдра: на маленьком предмете частая огранка рябила бы.
    _, big = octa_faces()
    done = set()
    for a, b, c in big:
        for p, q in ((a, b), (b, c), (c, a)):
            key = tuple(sorted((tuple(p), tuple(q))))
            if key in done:
                continue
            done.add(key)
            pa = Vector((p.x * 0.5, p.y * 0.5, p.z + 0.5))
            pb = Vector((q.x * 0.5, q.y * 0.5, q.z + 0.5))
            bar(bm, pa, pb, 0.035, 1, out=(pa + pb) * 0.5 - Vector((0, 0, 0.5)))
    return [finish(bm, "GreenShard", mats("Crystal", "Glow"))]


# --------------------------------------------------------------------------- запуск

BUILDERS = {
    "BossBody": make_body,
    "BossFist": make_fist,
    "BossCrystal": make_crystal,
    "BossShards": make_shards,
    "BossRocks": make_rocks,
    "GreenShard": make_green_shard,
}


def main():
    import sys
    os.makedirs(OUT_BLEND, exist_ok=True)
    only = [a for a in sys.argv[sys.argv.index("--") + 1:]] if "--" in sys.argv else []
    for name, build in BUILDERS.items():
        if only and name not in only:
            continue
        reset_scene()
        MAT.clear()
        objs = build()
        export(objs, name + ".fbx")
        bpy.ops.wm.save_as_mainfile(filepath=os.path.join(OUT_BLEND, name + ".blend"))
    print("done")


if __name__ == "__main__":
    main()
