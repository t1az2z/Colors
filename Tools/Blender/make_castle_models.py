"""
Кит руин замка (референсы Art/Concepts/Castle) — FBX в Assets/Game/Art/Models/Castle.

Запуск без окна (из корня проекта; текстуры — заранее Tools/Blender/make_castle_textures.py):
    "C:/Program Files/Blender Foundation/Blender 5.3/blender.exe" -b --factory-startup --python Tools/Blender/make_castle_models.py
    ... --python Tools/Blender/make_castle_models.py -- CastleArch_0 CastleBarrel_0     (только эти)
    ... --python Tools/Blender/make_castle_models.py -- --preview                       (ещё лист превью)

Соглашения как в make_models.py: Blender Z вверх, лицо к -Y (в Unity — +Z), 1 единица = 1 клетка уровня,
начало — центр низа, модель целиком в своей коробке реквизита (размер — в шапке каждой функции).
Слоты материалов (грани отсортированы по слоту: номер сабмеша = слот):
    0 Castle_Stone   атлас Castle_Atlas.png (камень, мох, дерево, металл; плитки — TILE ниже), серый до раскрытия.
    1 Castle_Leaves  Castle_Leaves.png (плющ, лианы, опавшие листья): R — свет, G — сдвиг по палитре листвы, A — вырезка.
Блоки кладки — отдельные коробки с фасками и лёгким дрожанием углов; каждая грань получает плитку атласа целиком
(тон блока случайный, фаски — светлая кромка). Невидимые грани (на земле и прижатые к соседнему блоку) удаляются.
"""

import math
import os
import random
import sys

import bmesh
import bpy
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
PROJECT = os.path.abspath(os.path.join(HERE, "..", ".."))
OUT_FBX = os.path.join(PROJECT, "Assets", "Game", "Art", "Models", "Castle")
OUT_BLEND = os.path.join(PROJECT, "Art", "Blender", "Castle")
TEX = os.path.join(PROJECT, "Assets", "Game", "Art", "Castle", "Textures")

# Плитки атласа 4×4 (make_castle_textures.py).
STONES = [0, 1, 2, 3, 4, 5]
EDGE, CHIP, MOSS, MOSS2, DRIP, GAP = 6, 7, 8, 9, 10, 11
PLANK, PLANK2, HOOP, WOOD_END = 12, 13, 14, 15
INSET = 3.0 / 128.0  # отступ внутри плитки: фильтрация не тянет соседнюю

STONE, LEAVES = 0, 1


# --------------------------------------------------------------------------- материалы

def reset_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def stone_material():
    mat = bpy.data.materials.get("Castle_Stone") or bpy.data.materials.new("Castle_Stone")
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    img = nt.nodes.new("ShaderNodeTexImage")
    img.image = bpy.data.images.load(os.path.join(TEX, "Castle_Atlas.png"), check_existing=True)
    nt.links.new(img.outputs["Color"], bsdf.inputs["Base Color"])
    bsdf.inputs["Roughness"].default_value = 0.9
    return mat


def leaves_material():
    """Превью палитры листвы, как в игре: свет из R, оттенок — по G (+ случайный сдвиг объекта) на осенней палитре."""
    mat = bpy.data.materials.get("Castle_Leaves") or bpy.data.materials.new("Castle_Leaves")
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    out = next(n for n in nt.nodes if n.type == "OUTPUT_MATERIAL")
    img = nt.nodes.new("ShaderNodeTexImage")
    img.image = bpy.data.images.load(os.path.join(TEX, "Castle_Leaves.png"), check_existing=True)
    sep = nt.nodes.new("ShaderNodeSeparateColor")
    nt.links.new(img.outputs["Color"], sep.inputs[0])
    ramp = nt.nodes.new("ShaderNodeValToRGB")
    els = ramp.color_ramp.elements
    els[0].position, els[0].color = 0.0, (0.62, 0.08, 0.05, 1)
    els[1].position, els[1].color = 1.0, (0.85, 0.55, 0.06, 1)
    mid = els.new(0.5)
    mid.color = (0.85, 0.25, 0.04, 1)
    nt.links.new(sep.outputs[1], ramp.inputs[0])
    mul = nt.nodes.new("ShaderNodeMix")
    mul.data_type = "RGBA"
    mul.blend_type = "MULTIPLY"
    mul.inputs[0].default_value = 1.0
    nt.links.new(ramp.outputs[0], mul.inputs[6])
    gain = nt.nodes.new("ShaderNodeMath")
    gain.operation = "MULTIPLY"
    gain.inputs[1].default_value = 1.25
    nt.links.new(sep.outputs[0], gain.inputs[0])
    nt.links.new(gain.outputs[0], mul.inputs[7])
    nt.links.new(mul.outputs[2], bsdf.inputs["Base Color"])
    bsdf.inputs["Roughness"].default_value = 0.8
    # Вырезка по альфе: смесь с прозрачным по порогу 0.5.
    cut = nt.nodes.new("ShaderNodeMath")
    cut.operation = "GREATER_THAN"
    cut.inputs[1].default_value = 0.5
    nt.links.new(img.outputs["Alpha"], cut.inputs[0])
    transp = nt.nodes.new("ShaderNodeBsdfTransparent")
    mix = nt.nodes.new("ShaderNodeMixShader")
    nt.links.new(cut.outputs[0], mix.inputs[0])
    nt.links.new(transp.outputs[0], mix.inputs[1])
    nt.links.new(bsdf.outputs[0], mix.inputs[2])
    nt.links.new(mix.outputs[0], out.inputs["Surface"])
    try:
        mat.surface_render_method = "DITHERED"
    except (AttributeError, TypeError):
        pass
    mat.use_backface_culling = False
    return mat


# --------------------------------------------------------------------------- геометрия

def noise3(p, seed=0):
    x = math.sin(p.x * 12.9898 + p.y * 78.233 + p.z * 37.719 + seed * 4.123) * 43758.5453
    return (x - math.floor(x)) * 2.0 - 1.0


def tile_rect(tile):
    col, row = tile % 4, tile // 4
    u0 = col * 0.25 + INSET * 0.25
    v0 = 1.0 - (row + 1) * 0.25 + INSET * 0.25
    return u0, v0, 0.25 * (1 - 2 * INSET)


class Kit:
    """Один меш: bmesh + выпуклые «тела» блоков для отсечения прижатых граней."""

    def __init__(self, seed):
        self.bm = bmesh.new()
        self.uv = self.bm.loops.layers.uv.verify()
        self.solids = []      # (planes, owner) — плоскости исходной коробки до фасок
        self.owner = {}       # грань → номер тела
        self.r = random.Random(seed)
        self.next_id = 0

    # ---- UV

    def face_tile(self, f, tile, rot=0, u_part=(0.0, 1.0)):
        """Грань целиком в плитку: на боках v — вверх (подтёки мха сверху), на верхах — по осям мира.
        u_part — доля плитки по u (одна доска из четырёх: (k / 4, (k + 1) / 4))."""
        n = f.normal
        if abs(n.z) < 0.7:
            v_axis = Vector((0, 0, 1))
            u_axis = v_axis.cross(n).normalized()
            v_axis = n.cross(u_axis).normalized()
        else:
            u_axis = Vector((1, 0, 0))
            v_axis = n.cross(u_axis).normalized() if n.z > 0 else u_axis.cross(n).normalized()
        if rot:
            a = rot * math.pi / 2
            u_axis, v_axis = u_axis * math.cos(a) + v_axis * math.sin(a), v_axis * math.cos(a) - u_axis * math.sin(a)
        us = [l.vert.co.dot(u_axis) for l in f.loops]
        vs = [l.vert.co.dot(v_axis) for l in f.loops]
        u_lo, u_hi, v_lo, v_hi = min(us), max(us), min(vs), max(vs)
        du, dv = max(u_hi - u_lo, 1e-5), max(v_hi - v_lo, 1e-5)
        u0, v0, s = tile_rect(tile)
        for l, u, v in zip(f.loops, us, vs):
            l[self.uv].uv = (u0 + (u_part[0] + (u - u_lo) / du * (u_part[1] - u_part[0])) * s, v0 + (v - v_lo) / dv * s)

    def plank_tile(self, f, tile, grain):
        """Одна доска плитки (четверть по u) на грань, волокна (v плитки) — вдоль оси grain ("x"/"y").
        Торцы (грань поперёк волокон) — плитка WOOD_END."""
        axis = Vector((1, 0, 0)) if grain == "x" else Vector((0, 1, 0))
        n = f.normal
        if abs(n.dot(axis)) > 0.7:
            self.face_tile(f, WOOD_END)
            return
        v_axis = axis
        u_axis = n.cross(v_axis).normalized()
        us = [l.vert.co.dot(u_axis) for l in f.loops]
        vs = [l.vert.co.dot(v_axis) for l in f.loops]
        u_lo, u_hi, v_lo, v_hi = min(us), max(us), min(vs), max(vs)
        du, dv = max(u_hi - u_lo, 1e-5), max(v_hi - v_lo, 1e-5)
        u0, v0, s = tile_rect(tile)
        board = self.r.randrange(4)
        for l, u, v in zip(f.loops, us, vs):
            l[self.uv].uv = (u0 + (board + (u - u_lo) / du) / 4 * s, v0 + (v - v_lo) / dv * s)

    # ---- тела

    def _register(self, faces, planes):
        sid = self.next_id
        self.next_id += 1
        self.solids.append(planes)
        for f in faces:
            self.owner[f] = sid
        return sid

    def block(self, lo, hi, tone=None, bevel=0.045, jitter=0.018, moss=False, rot_z=0.0, tilt=(0.0, 0.0), solid=True,
              top=None, sides=None, grain=None):
        """Блок кладки: коробка lo..hi с фасками; rot_z/tilt — поворот вокруг центра низа (градусы).
        tone — плитка камня (по умолчанию случайная), moss — мох сверху и подтёки по бокам.
        grain — доска с волокнами вдоль оси "x" или "y" (горизонтальная): на каждой грани одна доска плитки,
        развёрнутая вдоль длинной стороны."""
        r = self.r
        # Дрожание углов — малое: грани остаются почти плоскими (без «ломаных» треугольников при плоском свете).
        jitter *= 0.25
        lo, hi = Vector(lo), Vector(hi)
        before = set(self.bm.faces)
        geom = bmesh.ops.create_cube(self.bm, size=1.0)
        c = (lo + hi) * 0.5
        s = hi - lo
        for v in geom["verts"]:
            v.co = Vector((c.x + v.co.x * s.x, c.y + v.co.y * s.y, c.z + v.co.z * s.z))
        verts = list(geom["verts"])
        box_faces = [f for f in self.bm.faces if f not in before]
        bmesh.ops.recalc_face_normals(self.bm, faces=box_faces)
        main = {f: f.normal.copy() for f in box_faces}
        edges = list({e for v in verts for e in v.link_edges})
        bev = []
        if bevel > 0:
            res = bmesh.ops.bevel(self.bm, geom=edges, offset=min(bevel, min(s) * 0.3), segments=1, affect="EDGES",
                                  profile=0.5)
            bev = res["faces"]
        new_faces = [f for f in self.bm.faces if f not in before]
        new_verts = {v for f in new_faces for v in f.verts}
        seed = r.randint(0, 9999)
        for v in new_verts:
            v.co += Vector((noise3(v.co, seed), noise3(v.co, seed + 1), noise3(v.co, seed + 2) * 0.6)) * jitter
        # Поворот вокруг центра низа.
        pivot = Vector((c.x, c.y, lo.z))
        m = Matrix.Translation(pivot) @ Matrix.Rotation(math.radians(rot_z), 4, "Z") @ \
            Matrix.Rotation(math.radians(tilt[0]), 4, "X") @ Matrix.Rotation(math.radians(tilt[1]), 4, "Y") @ \
            Matrix.Translation(-pivot)
        if rot_z or tilt[0] or tilt[1]:
            bmesh.ops.transform(self.bm, matrix=m, verts=list(new_verts))
        tone = tone if tone is not None else r.choice(STONES)
        bmesh.ops.recalc_face_normals(self.bm, faces=new_faces)
        bev_set = set(bev)
        for f in new_faces:
            f.material_index = STONE
            if f in bev_set:
                self.face_tile(f, EDGE)
                continue
            nz = f.normal.z
            if grain is not None:
                self.plank_tile(f, top if nz > 0.7 else (sides if sides is not None else tone), grain)
                continue
            if nz > 0.7:
                self.face_tile(f, top if top is not None else tone, r.randint(0, 3))
            elif nz < -0.7:
                self.face_tile(f, tone)
            else:
                self.face_tile(f, sides if sides is not None else tone)
        if solid:
            rot = m.to_3x3()
            planes = []
            for axis in range(3):
                for sign in (-1, 1):
                    n = Vector((0, 0, 0))
                    n[axis] = sign
                    p = c.copy()
                    p[axis] = hi[axis] if sign > 0 else lo[axis]
                    planes.append((m @ p, (rot @ n).normalized()))
            self._register(new_faces, planes)
        if moss:
            self.moss_cap(Vector((lo.x, lo.y, hi.z)), Vector((hi.x, hi.y, hi.z)), m)
        return new_faces

    def moss_cap(self, lo, hi, m=None, thick=0.11):
        """Мох на верхе блока lo..hi (z — hi.z): 1–3 бугристых клока неровной формы, часть свешивается за край."""
        r = self.r
        sx, sy = hi.x - lo.x, hi.y - lo.y
        faces = []
        for _ in range(r.choice((1, 2, 2, 3))):
            # Центр клока — ближе к краю: бахрома свисает по боку блока.
            cx = r.uniform(lo.x + sx * 0.3, hi.x - sx * 0.3)
            cy = r.choice((lo.y + sy * 0.3, hi.y - sy * 0.3, (lo.y + hi.y) * 0.5))
            ru = r.uniform(0.25, 0.38) * sx
            rv = r.uniform(0.25, 0.38) * sy
            faces += self.moss_pad(Vector((cx, cy, hi.z)), Vector((1, 0, 0)), Vector((0, 1, 0)), Vector((0, 0, 1)),
                                   ru, rv, thick * r.uniform(0.75, 1.1), m)
        return faces

    def moss_pad(self, centre, u_axis, v_axis, normal, ru, rv, thick=0.1, m=None):
        """Клок мха: неровный овал (радиусы ru × rv по u_axis/v_axis), подушка горбом к центру, кочки по кольцам;
        по краю бахрома свисает по -normal неровными языками (как на рефах)."""
        r = self.r
        bm = self.bm
        seg = 10
        seed = r.randint(0, 9999)
        shape = [1.0 + 0.22 * noise3(Vector((i, seed, 0)), seed) for i in range(seg)]
        top = bm.verts.new(centre + normal * thick * r.uniform(0.9, 1.15))
        rings = []
        for frac, lift in ((0.5, 0.82), (0.82, 0.48), (1.0, 0.04)):
            ring = []
            for i in range(seg):
                a = 2 * math.pi * i / seg
                k = shape[i] * frac
                bump = 1.0 + 0.3 * noise3(Vector((i, frac * 10, seed)), seed + 1) if frac < 1 else 1.0
                p = centre + u_axis * math.cos(a) * ru * k + v_axis * math.sin(a) * rv * k + normal * thick * lift * bump
                ring.append(bm.verts.new(p))
            rings.append(ring)
        faces = [bm.faces.new((top, rings[0][i], rings[0][(i + 1) % seg])) for i in range(seg)]
        for a_ring, b_ring in zip(rings, rings[1:]):
            for i in range(seg):
                j = (i + 1) % seg
                faces.append(bm.faces.new((a_ring[i], b_ring[i], b_ring[j], a_ring[j])))
        uv = self.uv
        u0, v0, s = tile_rect(r.choice((MOSS, MOSS2)))
        for f in faces:
            for l in f.loops:
                d = l.vert.co - centre
                l[uv].uv = (u0 + (d.dot(u_axis) / (ru * 2.6) + 0.5) * s, v0 + (d.dot(v_axis) / (rv * 2.6) + 0.5) * s)
        rim = rings[-1]
        lower = []
        for i, v in enumerate(rim):
            out = v.co - centre
            out = (out - normal * out.dot(normal)).normalized()
            drop = r.uniform(0.06, 0.1) if r.random() < 0.6 else r.uniform(0.15, 0.26)
            lower.append(bm.verts.new(v.co - normal * drop + out * 0.01))
        skirt = []
        for i in range(seg):
            j = (i + 1) % seg
            skirt.append(bm.faces.new((rim[i], rim[j], lower[j], lower[i])))
        if m is not None:
            bmesh.ops.transform(bm, matrix=m, verts=list({v for f in faces + skirt for v in f.verts}))
        bmesh.ops.recalc_face_normals(bm, faces=faces + skirt)
        for f in faces + skirt:
            f.material_index = STONE
        for f in skirt:
            self.face_tile(f, MOSS2)
        return faces + skirt

    def wedge(self, centre, r0, r1, a0, a1, y0, y1, tone=None, bevel=0.04, jitter=0.015, moss=False):
        """Клинчатый камень арки в плоскости XZ: кольцо r0..r1 от угла a0 до a1 (рад, 0 — +X), толщина y0..y1."""
        r = self.r
        jitter *= 0.25
        cx, cz = centre
        pts = []
        for rad, ang in ((r0, a0), (r1, a0), (r1, a1), (r0, a1)):
            pts.append((cx + math.cos(ang) * rad, cz + math.sin(ang) * rad))
        before = set(self.bm.faces)
        front = [self.bm.verts.new((x, y0, z)) for x, z in pts]
        back = [self.bm.verts.new((x, y1, z)) for x, z in pts]
        fs = [self.bm.faces.new(front), self.bm.faces.new(list(reversed(back)))]
        for i in range(4):
            j = (i + 1) % 4
            fs.append(self.bm.faces.new((front[i], back[i], back[j], front[j])))
        bmesh.ops.recalc_face_normals(self.bm, faces=fs)
        # Плоскости тела — до фасок.
        planes = [(f.calc_center_median().copy(), f.normal.copy()) for f in fs]
        edges = list({e for f in fs for e in f.edges})
        res = bmesh.ops.bevel(self.bm, geom=edges, offset=bevel, segments=1, affect="EDGES", profile=0.5)
        bev = set(res["faces"])
        new_faces = [f for f in self.bm.faces if f not in before]
        seed = r.randint(0, 9999)
        for v in {v for f in new_faces for v in f.verts}:
            v.co += Vector((noise3(v.co, seed), noise3(v.co, seed + 1), noise3(v.co, seed + 2))) * jitter
        bmesh.ops.recalc_face_normals(self.bm, faces=new_faces)
        tone = tone if tone is not None else r.choice(STONES)
        mid = (a0 + a1) * 0.5
        outward = Vector((math.cos(mid), 0, math.sin(mid)))
        for f in new_faces:
            f.material_index = STONE
            if f in bev:
                self.face_tile(f, EDGE)
            else:
                self.face_tile(f, tone)
        self._register(new_faces, planes)
        if moss:
            tangent = Vector((-math.sin(mid), 0, math.cos(mid)))
            arc = (a1 - a0) * r1
            self.moss_pad(Vector((cx + math.cos(mid) * r1, (y0 + y1) * 0.5, cz + math.sin(mid) * r1)), tangent,
                          Vector((0, 1, 0)), outward, arc * 0.62, (y1 - y0) * 0.6, 0.1)
        return new_faces

    def cylinder(self, centre, radius, z0, z1, sides=10, tone=None, bevel=0.03, jitter=0.012, top_cut=None, tiles=None,
                 radius_top=None, solid=True, moss=False):
        """Барабан колонны (или клёпка бочки): многогранник; top_cut(angle) → высота верха (обломанный верх)."""
        r = self.r
        jitter *= 0.25
        cx, cy = centre
        rt = radius_top if radius_top is not None else radius
        before = set(self.bm.faces)
        ring0, ring1 = [], []
        for i in range(sides):
            a = 2 * math.pi * i / sides
            ring0.append(self.bm.verts.new((cx + math.cos(a) * radius, cy + math.sin(a) * radius, z0)))
            z = top_cut(a) if top_cut else z1
            ring1.append(self.bm.verts.new((cx + math.cos(a) * rt, cy + math.sin(a) * rt, z)))
        fs = [self.bm.faces.new(list(reversed(ring0))), self.bm.faces.new(ring1)]
        for i in range(sides):
            j = (i + 1) % sides
            fs.append(self.bm.faces.new((ring0[i], ring0[j], ring1[j], ring1[i])))
        bmesh.ops.recalc_face_normals(self.bm, faces=fs)
        planes = [(f.calc_center_median().copy(), f.normal.copy()) for f in fs]
        bev = set()
        if bevel > 0:
            caps = [e for f in fs[:2] for e in f.edges]
            res = bmesh.ops.bevel(self.bm, geom=caps, offset=bevel, segments=1, affect="EDGES", profile=0.5)
            bev = set(res["faces"])
        new_faces = [f for f in self.bm.faces if f not in before]
        seed = r.randint(0, 9999)
        for v in {v for f in new_faces for v in f.verts}:
            v.co += Vector((noise3(v.co, seed), noise3(v.co, seed + 1), noise3(v.co, seed + 2) * 0.5)) * jitter
        bmesh.ops.recalc_face_normals(self.bm, faces=new_faces)
        tone = tone if tone is not None else r.choice(STONES)
        for f in new_faces:
            f.material_index = STONE
            if tiles:
                self.face_tile(f, tiles(f, f in bev))
            elif f in bev:
                self.face_tile(f, EDGE)
            elif f.normal.z > 0.6:
                self.face_tile(f, MOSS if moss else (CHIP if top_cut else tone))
            else:
                self.face_tile(f, DRIP if moss else tone)
        if solid:
            self._register(new_faces, planes)
        return new_faces

    # ---- листва

    def leaf(self, pos, normal, size, cell=None, tilt=30.0, spin=None):
        """Лист-карточка у поверхности: плоскость вдоль поверхности, отогнута наружу на tilt°; ячейка текстуры листьев."""
        r = self.r
        n = Vector(normal).normalized()
        up = Vector((0, 0, 1)) if abs(n.z) < 0.9 else Vector((0, 1, 0))
        u = up.cross(n).normalized()
        v = n.cross(u).normalized()
        spin = r.uniform(-math.pi, math.pi) if spin is None else spin
        u, v = u * math.cos(spin) + v * math.sin(spin), v * math.cos(spin) - u * math.sin(spin)
        t = math.radians(tilt + r.uniform(-12, 12))
        # Отгиб: верхняя кромка листа уходит от поверхности.
        v2 = v * math.cos(t) + n * math.sin(t)
        h = size * 0.5
        base = Vector(pos) + n * 0.02
        corners = [base - u * h - v2 * h, base + u * h - v2 * h, base + u * h + v2 * h, base - u * h + v2 * h]
        vs = [self.bm.verts.new(c) for c in corners]
        f = self.bm.faces.new(vs)
        f.material_index = LEAVES
        cell = r.choice((0, 1, 2, 2, 3, 3)) if cell is None else cell
        cu, cv = (cell % 2) * 0.5, 1.0 - (cell // 2 + 1) * 0.5
        for l, (a, b) in zip(f.loops, ((0, 0), (1, 0), (1, 1), (0, 1))):
            l[self.uv].uv = (cu + a * 0.5, cv + b * 0.5)
        return f

    def ivy(self, start, normal, up, length, steps=9, size=(0.30, 0.46), spread=0.18, density=2, wander=0.25):
        """Плющ: побег от start вдоль поверхности (normal) в сторону up, листья по обе стороны."""
        r = self.r
        n = Vector(normal).normalized()
        d = Vector(up).normalized()
        side = d.cross(n).normalized()
        p = Vector(start)
        step = length / steps
        for i in range(steps):
            p = p + d * step + side * r.uniform(-wander, wander) * step
            for _ in range(density):
                off = side * r.uniform(-spread, spread) + d * r.uniform(-step * 0.4, step * 0.4)
                self.leaf(p + off, n, r.uniform(*size) * (1.0 - 0.35 * i / steps))

    def fallen_leaves(self, lo, hi, z, count):
        r = self.r
        for _ in range(count):
            p = Vector((r.uniform(lo[0], hi[0]), r.uniform(lo[1], hi[1]), z + 0.005))
            self.leaf(p, (0, 0, 1), r.uniform(0.14, 0.22), cell=r.choice((0, 1)), tilt=0.0)

    # ---- сборка

    def cull_hidden(self):
        """Удалить грани на земле и грани, прижатые к соседнему телу (центр чуть снаружи грани — внутри соседа)."""
        dead = []
        for f in self.bm.faces:
            if f.material_index != STONE:
                continue
            c = f.calc_center_median()
            if f.normal.z < -0.9 and c.z < 0.02:
                dead.append(f)
                continue
            owner = self.owner.get(f)
            # Грань прижата, только если вся она (углы, чуть к центру) внутри одного соседа: частично закрытые остаются.
            probes = [l.vert.co + (c - l.vert.co).normalized() * 0.012 + f.normal * 0.035 for l in f.loops] + [c + f.normal * 0.035]
            for sid, planes in enumerate(self.solids):
                if sid == owner:
                    continue
                if all(all((q - p).dot(nn) < -0.005 for p, nn in planes) for q in probes):
                    dead.append(f)
                    break
        bmesh.ops.delete(self.bm, geom=dead, context="FACES")

    def finish(self, name):
        self.cull_hidden()
        bm = self.bm
        bm.faces.sort(key=lambda f: f.material_index)
        bm.faces.index_update()
        mesh = bpy.data.meshes.new(name)
        bm.to_mesh(mesh)
        bm.free()
        obj = bpy.data.objects.new(name, mesh)
        bpy.context.collection.objects.link(obj)
        mesh.materials.append(stone_material())
        mesh.materials.append(leaves_material())
        for poly in mesh.polygons:
            poly.use_smooth = False
        return obj


# --------------------------------------------------------------------------- модели

def pillar(k, x, y, top, plinth=1.0, shaft=0.78, rows=(0.7, 0.65, 0.7), impost=0.3, moss_top=False):
    """Опора: цоколь plinth×plinth×0.3, ствол из блоков rows, импост сверху; верх импоста — top."""
    h = plinth * 0.5
    k.block((x - h, y - h, 0.0), (x + h, y + h, 0.3), tone=5)
    z = 0.3
    scale = (top - impost - z) / sum(rows)
    for i, rh in enumerate(rows):
        hh = rh * scale
        w = shaft * 0.5 * k.r.uniform(0.97, 1.03)
        k.block((x - w, y - w, z), (x + w, y + w, z + hh), rot_z=k.r.uniform(-2.5, 2.5))
        z += hh
    k.block((x - h, y - h * 0.95, z), (x + h, y + h * 0.95, top), tone=2, moss=moss_top)


def make_arch_0():
    """Целая арка (референс Arches, справа внизу): коробка 4×1×4.5 (X×Y×Z), проём 2 шириной и ~2.6 до пяты."""
    k = Kit(1)
    spring = 2.65
    pillar(k, -1.5, 0.0, spring)
    pillar(k, 1.5, 0.0, spring)
    r0, r1, n = 1.0, 1.82, 9
    for i in range(n):
        a0 = math.pi * i / n
        a1 = math.pi * (i + 1) / n
        key = i == n // 2
        k.wedge((0.0, spring), r0 - (0.04 if key else 0), r1 + (0.12 if key else 0), a0, a1,
                -0.42 - (0.04 if key else 0), 0.42 + (0.04 if key else 0), moss=i in (3, 4, 5))
    # Плющ: по левой опоре вверх и на арку; лиана свисает справа с кольца.
    k.ivy((-1.75, -0.45, 0.1), (0, -1, 0), (0.15, 0, 1), 2.8, steps=9, size=(0.46, 0.68), density=3, spread=0.22)
    k.ivy((-1.35, -0.47, 2.8), (0, -1, 0), (0.6, 0, 0.8), 1.1, steps=4, size=(0.41, 0.57), density=3)
    k.ivy((1.6, -0.48, 3.45), (0, -1, 0), (0.15, 0, -1), 1.5, steps=6, size=(0.35, 0.49), density=2, spread=0.1)
    # Обломки у опор.
    k.block((-0.9, -0.48, 0.0), (-0.6, -0.2, 0.22), rot_z=24, tone=3, solid=False)
    k.block((0.95, 0.12, 0.0), (1.2, 0.4, 0.16), rot_z=-12, tone=1, solid=False)
    k.fallen_leaves((-1.0, -0.5), (1.0, 0.5), 0.0, 6)
    return [k.finish("CastleArch_0")]


def make_column_0():
    """Квадратная колонна с ромбом (референс Columns, первая): коробка 1×1×3.25."""
    k = Kit(2)
    k.block((-0.5, -0.5, 0.0), (0.5, 0.5, 0.2), tone=5, bevel=0.035)
    k.block((-0.44, -0.44, 0.2), (0.44, 0.44, 0.45), tone=4)
    z = 0.45
    for i, h in enumerate((0.8, 0.75, 0.8)):
        k.block((-0.34, -0.34, z), (0.34, 0.34, z + h), rot_z=k.r.uniform(-2, 2), tone=(0, 2, 1)[i])
        z += h
    # Ромб на среднем блоке спереди.
    d = 0.13
    c = Vector((0.0, -0.345, 1.62))
    k.block((c.x - d, c.y - 0.03, c.z - d), (c.x + d, c.y + 0.01, c.z + d), tone=EDGE, bevel=0.025, jitter=0.0,
            tilt=(0.0, 45.0), solid=False, sides=EDGE)
    k.block((c.x - d * 0.55, c.y - 0.045, c.z - d * 0.55), (c.x + d * 0.55, c.y - 0.02, c.z + d * 0.55), tone=GAP,
            bevel=0.0, jitter=0.0, tilt=(0.0, 45.0), solid=False, sides=GAP, top=GAP)
    k.block((-0.42, -0.42, z), (0.42, 0.42, z + 0.15), tone=4)
    z += 0.15
    k.block((-0.5, -0.5, z), (0.02, 0.5, 3.25), tone=0, moss=True)
    k.block((0.02, -0.5, z), (0.5, 0.5, 3.22), tone=2, rot_z=1.5)
    k.ivy((-0.25, -0.36, 0.3), (0, -1, 0), (0.05, 0, 1), 2.6, steps=8, size=(0.41, 0.59), spread=0.14, density=3)
    k.fallen_leaves((-0.45, -0.5), (0.45, -0.3), 0.2, 3)
    return [k.finish("CastleColumn_0")]


def make_column_1():
    """Сломанная круглая колонна (референс Columns, вторая): коробка 1×1×2.3, верх обломан наискось."""
    k = Kit(3)
    k.block((-0.5, -0.5, 0.0), (0.5, 0.5, 0.22), tone=5)
    k.cylinder((0, 0), 0.46, 0.22, 0.4, sides=12, tone=4, radius_top=0.42)
    z = 0.4
    for i, h in enumerate((0.62, 0.6)):
        k.cylinder((0, 0), 0.36, z, z + h, sides=12, radius_top=0.355)
        z += h

    def broken(a):
        return z + 0.3 + 0.55 * max(0.0, math.cos(a - 2.2)) + 0.16 * noise3(Vector((a, 0, 0)), 5)

    k.cylinder((0, 0), 0.355, z, z, sides=12, top_cut=broken, radius_top=0.34, bevel=0.02)
    k.block((0.15, -0.5, 0.22), (0.42, -0.27, 0.38), rot_z=30, tone=CHIP, solid=False)
    k.block((-0.48, 0.18, 0.22), (-0.3, 0.4, 0.33), rot_z=-15, tone=3, solid=False)
    k.ivy((0.0, -0.37, 0.4), (0, -1, 0), (-0.2, 0, 1), 1.5, steps=5, size=(0.38, 0.54), spread=0.12, density=2)
    k.fallen_leaves((-0.45, -0.5), (0.45, -0.25), 0.22, 3)
    return [k.finish("CastleColumn_1")]


def make_stairs_0():
    """Лестница (референс Walls, лестница): коробка 2×2×1, 4 ступени по 0.25 (шагаются без прыжка), подъём к +Y."""
    k = Kit(4)
    for step in range(4):
        y0 = -1.0 + 0.5 * step
        z1 = 0.25 * (step + 1)
        split = k.r.uniform(-0.25, 0.25)
        for xa, xb in ((-1.0, split), (split, 1.0)):
            k.block((xa, y0, 0.0), (xb, y0 + 0.5, z1), bevel=0.04, jitter=0.012, moss=(step == 3 and xa < 0))
    k.ivy((-1.0, -0.9, 0.05), (-1, 0, 0), (0, 0.5, 0.86), 1.3, steps=4, size=(0.38, 0.54), density=2)
    for step in range(4):
        k.fallen_leaves((-0.9, -0.95 + 0.5 * step), (0.9, -0.6 + 0.5 * step), 0.25 * (step + 1), 2)
    return [k.finish("CastleStairs_0")]


def make_barrel_0():
    """Бочка (дерево с обручами, мох на крышке): коробка 1×1×1, бочка Ø~0.8 × 0.95.
    Клёпка = одна грань кольца (одна доска плитки, сквозная по высоте), крышка — 4 доски с щелями."""
    k = Kit(5)
    barrel_body(k, moss=True)
    k.fallen_leaves((-0.45, -0.5), (0.45, -0.38), 0.0, 2)
    return [k.finish("CastleBarrel_0")]


def make_barrel_side_0():
    """Бочка на боку: коробка 1×0.75×0.75 — та же бочка, уменьшенная до 0.9, ось вдоль X, у торцов — днища."""
    k = Kit(31)
    before = set(k.bm.verts)
    barrel_body(k, moss=False, bottom=True)
    scale = 0.9
    verts = [v for v in k.bm.verts if v not in before]
    # Z → X: ось бочки лежит вдоль X, середина — в начале координат, нижняя клёпка касается земли.
    m = Matrix.Translation((-0.95 * scale * 0.5, 0.0, 0.41 * scale)) @ Matrix.Rotation(math.radians(90), 4, "Y") @         Matrix.Scale(scale, 4)
    bmesh.ops.transform(k.bm, matrix=m, verts=verts)
    k.fallen_leaves((-0.45, -0.36), (0.45, -0.3), 0.0, 2)
    return [k.finish("CastleBarrelSide_0")]


def make_crate_small_0():
    """Малый ящик-решётка 1×1 по образцу стопки ящиков (CrateStack): коробка 1×1×1, ящик 0.88 × 0.96.
    Четыре угловые стойки (темнее), на каждой стороне три доски с просветами, дно из трёх досок, верх открыт."""
    k = Kit(32)
    hx = hz = 0.44           # половина ящика (как HalfZ у CrateStack)
    h = 0.96                 # высота (2 × HalfY)
    slat, frame, gap = 0.05, 0.12, 0.09
    slat_h = (h - 2 * gap) / 3
    post_x, post_z = hx - frame * 0.5, hz - frame * 0.5
    for sx in (-1, 1):
        for sy in (-1, 1):
            cx, cy = sx * post_x, sy * post_z
            k.block((cx - frame / 2, cy - frame / 2, 0.0), (cx + frame / 2, cy + frame / 2, h),
                    tone=PLANK2, top=WOOD_END, sides=PLANK2, bevel=0.0, jitter=0.0, solid=False)
    for i in range(3):
        z0 = i * (slat_h + gap)
        z1 = z0 + slat_h
        tone = PLANK if i % 2 == 0 else PLANK2
        for s_ in (-1, 1):
            # Стороны ±Y: доски снаружи стоек, на всю длину; ±X — между ними.
            y = s_ * (hz + slat * 0.5)
            k.block((-hx - slat, y - slat / 2, z0), (hx + slat, y + slat / 2, z1),
                    tone=tone, top=tone, sides=tone, bevel=0.0, jitter=0.0, solid=False, grain="x")
            x = s_ * (hx + slat * 0.5)
            k.block((x - slat / 2, -hz, z0), (x + slat / 2, hz, z1),
                    tone=tone, top=tone, sides=tone, bevel=0.0, jitter=0.0, solid=False, grain="y")
    # Дно: три доски вдоль X с просветами — видно сверху через открытый верх.
    bottom_w = (2 * hz - 2 * gap) / 3
    for i in range(3):
        y0 = -hz + i * (bottom_w + gap)
        k.block((-hx + frame, y0, 0.0), (hx - frame, y0 + bottom_w, slat),
                tone=PLANK, top=PLANK, sides=PLANK2, bevel=0.0, jitter=0.0, solid=False, grain="x")
    k.fallen_leaves((-0.42, -0.5), (0.42, -0.46), 0.0, 1)
    return [k.finish("CastleCrateSmall_0")]


def barrel_body(k, moss=True, bottom=False):
    """Бочка Ø~0.8 × 0.95, низ — z = 0. bottom — днище снизу (у лежащей бочки торец виден)."""
    sides = 12
    top = 0.95
    rings = [(0.0, 0.34), (0.2, 0.39), (0.47, 0.41), (0.74, 0.39), (top, 0.34)]
    bm = k.bm
    uv = k.uv
    before = set(bm.faces)
    loops = []
    # Клёпки чуть разной толщины: у каждой свой радиус (рельеф на стыках).
    bulge = [1.0 + k.r.uniform(-0.015, 0.015) for _ in range(sides)]
    for z, rad in rings:
        ring = []
        for i in range(sides):
            a = 2 * math.pi * i / sides
            ring.append(bm.verts.new((math.cos(a) * rad * bulge[i], math.sin(a) * rad * bulge[i], z)))
        loops.append(ring)
    staves = []
    for i in range(sides):
        plank = k.r.randrange(4)
        tile = PLANK if k.r.random() < 0.5 else PLANK2
        u0, v0, s = tile_rect(tile)
        for a in range(len(rings) - 1):
            j = (i + 1) % sides
            f = bm.faces.new((loops[a][i], loops[a][j], loops[a + 1][j], loops[a + 1][i]))
            f.material_index = STONE
            for l, uu in zip(f.loops, (0.0, 1.0, 1.0, 0.0)):
                l[uv].uv = (u0 + (plank + uu) / 4 * s, v0 + l.vert.co.z / top * s)
            staves.append(f)
    # Кромка над крышкой (клёпки выше крышки) и тёмное дно под досками крышки.
    lid_z = top - 0.04
    inner = [bm.verts.new((v.co.x * 0.88, v.co.y * 0.88, top)) for v in loops[-1]]
    inner_low = [bm.verts.new((v.co.x * 0.88, v.co.y * 0.88, lid_z - 0.02)) for v in loops[-1]]
    rim = []
    for i in range(sides):
        j = (i + 1) % sides
        rim.append(bm.faces.new((loops[-1][i], loops[-1][j], inner[j], inner[i])))
        rim.append(bm.faces.new((inner[i], inner[j], inner_low[j], inner_low[i])))
    floor = bm.faces.new(list(reversed(inner_low)))
    bmesh.ops.recalc_face_normals(bm, faces=[f for f in bm.faces if f not in before])
    for f in rim:
        f.material_index = STONE
        k.face_tile(f, PLANK2, u_part=(0.0, 0.25))
    floor.material_index = STONE
    k.face_tile(floor, GAP)
    # Доски крышки: круг ∩ полоса, между досками щели (видно тёмное дно).
    rad = 0.34 * 0.88
    n = 4
    w = 2 * rad / n
    for p in range(n):
        xa, xb = -rad + p * w + 0.008, -rad + (p + 1) * w - 0.008
        pts = []
        steps = 8
        for t in range(steps + 1):
            x = xa + (xb - xa) * t / steps
            pts.append((x, -math.sqrt(max(rad * rad - x * x, 0.0)) * 0.99))
        for t in range(steps, -1, -1):
            x = xa + (xb - xa) * t / steps
            pts.append((x, math.sqrt(max(rad * rad - x * x, 0.0)) * 0.99))
        h = lid_z + k.r.uniform(-0.006, 0.008)
        tilt = k.r.uniform(-0.01, 0.01)
        f = bm.faces.new([bm.verts.new((x, y, h + tilt * y)) for x, y in pts])
        f.material_index = STONE
        if f.normal.z < 0:
            f.normal_flip()
        u0, v0, s = tile_rect(PLANK if p % 2 else PLANK2)
        plank = k.r.randrange(4)
        for l in f.loops:
            co = l.vert.co
            l[uv].uv = (u0 + (plank + (co.x - xa) / (xb - xa)) / 4 * s, v0 + (co.y + rad) / (2 * rad) * s)
    # Обручи: тонкие кольца поверх клёпок.
    for z, r_ in ((0.16, 0.39), (0.76, 0.39)):
        k.cylinder((0, 0), r_ + 0.022, z - 0.035, z + 0.035, sides=sides, bevel=0.0, jitter=0.0, solid=False,
                   tiles=lambda f, b: HOOP)
    if moss:
        k.moss_pad(Vector((-0.08, 0.1, lid_z)), Vector((1, 0, 0)), Vector((0, 1, 0)), Vector((0, 0, 1)), 0.17, 0.14, 0.07)
    if bottom:
        # Днище: доски торца на уровне нижнего кольца, чуть утоплены.
        base = [bm.verts.new((v.co.x * 0.97, v.co.y * 0.97, 0.025)) for v in loops[0]]
        f = bm.faces.new(list(reversed(base)))
        f.material_index = STONE
        k.face_tile(f, WOOD_END)
        for i in range(sides):
            j = (i + 1) % sides
            g = bm.faces.new((loops[0][j], loops[0][i], base[i], base[j]))
            g.material_index = STONE
            k.face_tile(g, PLANK2, u_part=(0.0, 0.25))


def make_ivy_0():
    """Плющ-наклейка на стену: коробка 1×0.25×2.5; стена — за плоскостью y = +0.1, листья смотрят к -Y."""
    k = Kit(6)
    k.ivy((0.0, 0.1, 0.0), (0, -1, 0), (0, 0, 1), 2.3, steps=8, size=(0.43, 0.65), spread=0.22, density=3, wander=0.35)
    k.ivy((0.05, 0.1, 0.9), (0, -1, 0), (0.7, 0, 0.7), 0.6, steps=2, size=(0.38, 0.54), density=3)
    k.ivy((-0.05, 0.1, 1.4), (0, -1, 0), (-0.7, 0, 0.7), 0.6, steps=2, size=(0.38, 0.54), density=3)
    return [k.finish("CastleIvy_0")]


def make_ivy_1():
    """Лианы, свисающие с кромки стены: коробка 1×0.25×2, начало — низ (кромка — на высоте 2)."""
    k = Kit(7)
    for x, length in ((-0.32, 1.5), (0.02, 1.1), (0.3, 1.8)):
        k.ivy((x, 0.1, 2.0), (0, -1, 0), (0, 0, -1), length, steps=int(length * 4), size=(0.32, 0.49), spread=0.08,
              density=2, wander=0.15)
    k.ivy((-0.4, 0.1, 1.98), (0, -1, 0), (1, 0, 0), 0.8, steps=3, size=(0.41, 0.57), spread=0.06, density=3)
    return [k.finish("CastleIvy_1")]


def brick_wall(k, x0, x1, y0, y1, z0, z1, row=0.5, profile=None, moss=0.25, rough=0.03):
    """Кладка: ряды по row, блоки 0.5..1 со сдвигом швов через ряд; блок с верхом выше profile(x) не кладётся
    (обломанный верх), у части блоков верхнего ряда — мох. Возвращает высоту верха по столбцам блоков."""
    r = k.r
    z = z0
    rows = max(1, round((z1 - z0) / row))
    h = (z1 - z0) / rows
    for ri in range(rows):
        x = x0
        first = True
        while x < x1 - 1e-3:
            w = r.choice((0.5, 0.75, 1.0)) if not (first and ri % 2) else 0.5
            first = False
            xb = min(x1, x + w)
            if x1 - xb < 0.3:
                xb = x1
            top = z + h
            limit = profile((x + xb) * 0.5) if profile else z1
            if top <= limit + 1e-3:
                above = profile((x + xb) * 0.5) if profile else z1
                is_top = ri == rows - 1 or top + h > above + 1e-3
                out = r.uniform(-rough, rough)
                k.block((x, y0 + out, z), (xb, y1 - r.uniform(-rough, rough), top), rot_z=r.uniform(-1.2, 1.2),
                        moss=is_top and r.random() < moss)
            x = xb
        z += h


def make_arch_1():
    """Обломанная арка (референс Arches, слева вверху): коробка 4×1×4.25 — левая опора и половина кольца, справа пенёк."""
    k = Kit(11)
    spring = 2.65
    pillar(k, -1.5, 0.0, spring)
    # Правая опора: цоколь и один блок, наверху скол.
    k.block((-0.5 + 1.5, -0.5, 0.0), (0.5 + 1.5, 0.5, 0.3), tone=5)
    k.block((-0.39 + 1.5, -0.39, 0.3), (0.39 + 1.5, 0.39, 0.95), rot_z=4, moss=True)
    r0, r1, n = 1.0, 1.82, 9
    for i in range(n - 1, n - 6, -1):
        a0, a1 = math.pi * i / n, math.pi * (i + 1) / n
        k.wedge((0.0, spring), r0, r1, a0, a1, -0.42, 0.42, moss=i in (5, 4))
    # Обломок кольца на земле.
    k.block((0.2, -0.45, 0.0), (0.75, -0.05, 0.38), rot_z=28, tilt=(0, 12), tone=1, solid=False)
    k.block((-0.6, 0.1, 0.0), (-0.3, 0.42, 0.2), rot_z=-20, tone=CHIP, solid=False)
    k.ivy((-1.8, -0.46, 0.1), (0, -1, 0), (0.1, 0, 1), 3.0, steps=9, size=(0.46, 0.66), density=3, spread=0.22)
    k.ivy((1.2, -0.42, 0.35), (0, -1, 0), (0.2, 0, 1), 0.6, steps=2, size=(0.4, 0.55), density=3)
    k.fallen_leaves((-1.0, -0.5), (1.0, 0.5), 0.0, 5)
    return [k.finish("CastleArch_1")]


def make_arch_2():
    """Двойная арка (референс Arches, вверху третья): коробка 7×1×4.6 — три опоры, два проёма по 2, кладка над кольцами,
    правый край верха обрушен."""
    k = Kit(12)
    spring = 2.65
    for x in (-3.0, 0.0, 3.0):
        pillar(k, x, 0.0, spring)
    r0, r1, n = 1.0, 1.6, 7
    for cx in (-1.5, 1.5):
        for i in range(n):
            a0, a1 = math.pi * i / n, math.pi * (i + 1) / n
            k.wedge((cx, spring), r0, r1, a0, a1, -0.4, 0.4)
    # Пазухи над опорами и верхний ряд; справа обрушено.
    k.block((-3.5, -0.4, spring), (-3.1, 0.4, spring + 1.6), tone=3)
    k.block((3.1, -0.4, spring), (3.5, 0.4, spring + 1.0), tone=3)
    k.block((-0.45, -0.4, spring + 0.2), (0.45, 0.4, spring + 1.6), tone=4)
    top = spring + 1.6

    def profile(x):
        return top + 0.4 if x < 1.4 else (top + 0.4 if x < 2.0 else top - 0.6)

    brick_wall(k, -3.5, 3.5, -0.42, 0.42, top, top + 0.4, row=0.4, profile=profile, moss=0.5)
    k.ivy((-0.3, -0.46, 0.2), (0, -1, 0), (0.05, 0, 1), 2.6, steps=8, size=(0.44, 0.62), density=3, spread=0.2)
    k.ivy((-3.3, -0.44, 4.2), (0, -1, 0), (0.1, 0, -1), 1.6, steps=5, size=(0.36, 0.5), density=2, spread=0.1)
    k.fallen_leaves((-3.4, -0.5), (3.4, 0.5), 0.0, 8)
    return [k.finish("CastleArch_2")]


def make_arch_3():
    """Готический портал (референс Arches, вверху второй): коробка 4×1×5.5 — стрельчатое кольцо на опорах,
    шпили на опорах, ромб в замке."""
    k = Kit(13)
    spring = 2.6
    pillar(k, -1.5, 0.0, spring, rows=(0.6, 0.6, 0.6, 0.6))
    pillar(k, 1.5, 0.0, spring, rows=(0.6, 0.6, 0.6, 0.6))
    span = 2.0
    r0, r1, n = span, span + 0.7, 5
    apex = math.acos(0.5)  # равносторонняя стрельчатая: дуги из точек пят противоположных сторон
    for side in (-1, 1):
        cx = -side * 1.0  # левая дуга — из правой пяты
        for i in range(n):
            t0, t1 = i / n, (i + 1) / n
            if side < 0:
                a0, a1 = math.pi - apex * t1, math.pi - apex * t0
            else:
                a0, a1 = apex * t0, apex * t1
            k.wedge((cx, spring), r0, r1, a0, a1, -0.4, 0.4, moss=(i == n - 1 and side < 0))
    peak = spring + math.sin(apex) * r1
    # Замковый камень с ромбом.
    k.block((-0.28, -0.46, peak - 0.65), (0.28, 0.46, peak - 0.1), tone=2)
    d = 0.12
    k.block((-d, -0.5, peak - 0.38 - d), (d, -0.44, peak - 0.38 + d), tone=EDGE, bevel=0.02, jitter=0.0,
            tilt=(0.0, 45.0), solid=False, sides=EDGE, top=EDGE)
    # Шпили на опорах: подставка и пирамида.
    for x in (-1.5, 1.5):
        z = spring + 1.45
        k.block((x - 0.42, -0.42, spring), (x + 0.42, 0.42, z), tone=1)
        k.block((x - 0.3, -0.3, z), (x + 0.3, 0.3, z + 0.25), tone=4)
        spire = k.cylinder((x, 0.0), 0.24, z + 0.25, z + 1.1, sides=4, radius_top=0.02, bevel=0.0, jitter=0.0)
    k.ivy((-1.75, -0.45, 0.1), (0, -1, 0), (0.12, 0, 1), 3.4, steps=10, size=(0.46, 0.66), density=3, spread=0.22)
    k.ivy((1.7, -0.45, 0.1), (0, -1, 0), (-0.05, 0, 1), 1.0, steps=3, size=(0.4, 0.55), density=3)
    k.fallen_leaves((-1.0, -0.5), (1.0, 0.5), 0.0, 6)
    return [k.finish("CastleArch_3")]


def make_column_2():
    """Круглая колонна с капителью (референс Columns, четвёртая): коробка 1×1×3.25."""
    k = Kit(14)
    k.block((-0.5, -0.5, 0.0), (0.5, 0.5, 0.22), tone=5)
    k.cylinder((0, 0), 0.44, 0.22, 0.42, sides=12, tone=4, radius_top=0.4)
    z = 0.42
    for h in (0.72, 0.7, 0.68):
        k.cylinder((0, 0), 0.33, z, z + h, sides=12, radius_top=0.325)
        z += h
    k.cylinder((0, 0), 0.34, z, z + 0.22, sides=12, radius_top=0.47, tone=2)
    z += 0.22
    k.block((-0.5, -0.5, z), (0.0, 0.5, 3.25), tone=0, moss=True)
    k.block((0.0, -0.5, z), (0.5, 0.5, 3.21), tone=3, rot_z=-2)
    k.ivy((0.15, -0.34, 0.45), (0, -1, 0), (-0.1, 0, 1), 2.3, steps=7, size=(0.38, 0.54), spread=0.12, density=3)
    k.fallen_leaves((-0.45, -0.5), (0.45, -0.3), 0.22, 2)
    return [k.finish("CastleColumn_2")]


def make_column_3():
    """Сломанная квадратная колонна (референс Columns, седьмая): коробка 1×1×2.4 — верхний блок сдвинут и сколот."""
    k = Kit(15)
    k.block((-0.5, -0.5, 0.0), (0.5, 0.5, 0.25), tone=5)
    k.block((-0.42, -0.42, 0.25), (0.42, 0.42, 0.45), tone=4)
    k.block((-0.34, -0.34, 0.45), (0.34, 0.34, 1.2), tone=0)
    k.block((-0.36, -0.36, 1.2), (0.36, 0.36, 1.4), tone=4)
    k.block((-0.32, -0.33, 1.4), (0.3, 0.31, 1.95), rot_z=7, tone=2, moss=True)
    k.block((-0.3, -0.26, 1.95), (0.12, 0.28, 2.38), rot_z=-5, tilt=(4, -6), tone=CHIP)
    k.block((0.18, -0.5, 0.25), (0.45, -0.25, 0.42), rot_z=35, tone=3, solid=False)
    k.ivy((0.2, -0.36, 0.5), (0, -1, 0), (0.05, 0, 1), 1.5, steps=5, size=(0.36, 0.5), spread=0.1, density=2)
    return [k.finish("CastleColumn_3")]


def make_column_fallen():
    """Упавшая колонна (референс Columns, пятая): коробка 3×1×0.85 — два барабана лежат вдоль X, рядом обломки."""
    k = Kit(16)
    turn = Matrix.Rotation(math.radians(90), 4, "Y")
    for x0, x1, roll in ((-1.5, -0.2, 8), (-0.1, 1.15, -14)):
        before = set(k.bm.faces)
        k.cylinder((0, 0), 0.36, 0.0, x1 - x0, sides=12, radius_top=0.35, solid=False)
        faces = [f for f in k.bm.faces if f not in before]
        verts = list({v for f in faces for v in f.verts})
        m = Matrix.Translation((x0, 0.0, 0.36)) @ Matrix.Rotation(math.radians(roll), 4, "X") @ turn
        bmesh.ops.transform(k.bm, matrix=m, verts=verts)
    # Капитель отдельно, на боку.
    k.block((1.2, -0.42, 0.0), (1.5, 0.42, 0.72), rot_z=12, tone=2, moss=True, solid=False)
    k.block((-0.25, -0.5, 0.0), (0.05, -0.28, 0.16), rot_z=20, tone=CHIP, solid=False)
    k.moss_pad(Vector((-0.8, 0.05, 0.71)), Vector((1, 0, 0)), Vector((0, 1, 0)), Vector((0, 0, 1)), 0.3, 0.2, 0.08)
    k.fallen_leaves((-1.4, -0.5), (1.4, 0.5), 0.0, 6)
    return [k.finish("CastleColumnFallen_0")]


def make_pedestal():
    """Постамент (референс Columns, третья): коробка 1×1×1.25 — ступенчатая база, блок с ромбом, плита сверху."""
    k = Kit(17)
    k.block((-0.5, -0.5, 0.0), (0.5, 0.5, 0.2), tone=5)
    k.block((-0.42, -0.42, 0.2), (0.42, 0.42, 0.35), tone=4)
    k.block((-0.34, -0.34, 0.35), (0.34, 0.34, 0.95), tone=0)
    d = 0.11
    k.block((-d, -0.37, 0.65 - d), (d, -0.33, 0.65 + d), tone=EDGE, bevel=0.02, jitter=0.0, tilt=(0.0, 45.0),
            solid=False, sides=EDGE, top=EDGE)
    k.block((-0.46, -0.46, 0.95), (0.46, 0.46, 1.25), tone=2, moss=True)
    k.fallen_leaves((-0.3, -0.3), (0.3, 0.3), 1.25, 2)
    return [k.finish("CastlePedestal_0")]


def make_stairs_1():
    """Лестница с бортиками (референс Walls, лестница): коробка 2×2×1.25 — ступени 1.5 шириной по 0.25,
    бортики 0.25 по бокам на ступень выше."""
    k = Kit(18)
    for step in range(4):
        y0 = -1.0 + 0.5 * step
        z1 = 0.25 * (step + 1)
        k.block((-0.75, y0, 0.0), (0.75, y0 + 0.5, z1), bevel=0.04, jitter=0.012)
        for xa, xb in ((-1.0, -0.75), (0.75, 1.0)):
            k.block((xa, y0, 0.0), (xb, y0 + 0.5, z1 + 0.25), bevel=0.035, jitter=0.01, moss=step == 3 and xa < 0)
    k.ivy((-1.0, -0.9, 0.05), (-1, 0, 0), (0, 0.5, 0.86), 1.4, steps=4, size=(0.38, 0.54), density=2)
    for step in range(4):
        k.fallen_leaves((-0.6, -0.95 + 0.5 * step), (0.6, -0.6 + 0.5 * step), 0.25 * (step + 1), 2)
    return [k.finish("CastleStairs_1")]


def make_wall(name, seed, profile=None, crenel=False, moss=0.25):
    """Стена 2×1×3 (референс Walls): кладка рядами по 0.5; profile — обломанный верх, crenel — зубцы."""
    k = Kit(seed)
    height = 2.5 if crenel else 3.0
    brick_wall(k, -1.0, 1.0, -0.5, 0.5, 0.0, height, profile=profile, moss=moss)
    if crenel:
        for x0, x1 in ((-1.0, -0.45), (0.45, 1.0)):
            k.block((x0, -0.5, height), (x1, 0.5, height + 0.5), moss=k.r.random() < 0.4)
        k.block((-0.45, -0.46, height), (0.45, 0.46, height + 0.12), tone=4)
    return k


def make_wall_0():
    """Стена, прямой сегмент: коробка 2×1×3."""
    k = make_wall("CastleWall_0", 19)
    k.ivy((-0.6, -0.52, 0.1), (0, -1, 0), (0.15, 0, 1), 2.6, steps=8, size=(0.44, 0.62), density=3, spread=0.22)
    k.fallen_leaves((-0.9, -0.5), (0.9, -0.35), 0.0, 3)
    return [k.finish("CastleWall_0")]


def make_wall_1():
    """Стена с зубцами: коробка 2×1×3."""
    k = make_wall("CastleWall_1", 20, crenel=True)
    k.ivy((0.6, -0.52, 2.5), (0, -1, 0), (0.0, 0, -1), 1.4, steps=5, size=(0.36, 0.5), density=2, spread=0.12)
    return [k.finish("CastleWall_1")]


def make_wall_2():
    """Обломанная стена: коробка 2×1×3, верх ступенями вниз к +X."""
    k = make_wall("CastleWall_2", 21, profile=lambda x: 3.0 if x < -0.3 else (2.0 if x < 0.4 else 1.0), moss=0.6)
    k.block((0.55, -0.5, 0.0), (0.95, -0.15, 0.3), rot_z=25, tone=3, solid=False)
    k.ivy((-0.8, -0.52, 0.1), (0, -1, 0), (0.1, 0, 1), 2.7, steps=8, size=(0.44, 0.62), density=3, spread=0.2)
    k.fallen_leaves((0.0, -0.5), (0.9, 0.5), 1.0, 3)
    return [k.finish("CastleWall_2")]


def make_wall_corner():
    """Угол стены (референс Walls, первый): коробка 2×2×3 — стены по задней (+Y) и левой (−X) сторонам, толщина 1,
    верх обломан к краям."""
    k = Kit(22)
    brick_wall(k, -1.0, 1.0, 0.0, 1.0, 0.0, 3.0, profile=lambda x: 3.0 if x < 0.2 else 2.0, moss=0.5)
    # Левая стена: передняя левая клетка.
    brick_wall(k, -1.0, 0.0, -1.0, 0.0, 0.0, 3.0, profile=lambda x: 2.5, moss=0.5)
    k.ivy((-0.2, -0.02, 0.1), (0, -1, 0), (0.1, 0, 1), 2.4, steps=7, size=(0.42, 0.6), density=3, spread=0.2)
    k.fallen_leaves((-0.9, -0.9), (0.9, -0.1), 0.0, 4)
    return [k.finish("CastleWallCorner_0")]


def make_barrel_1():
    """Разбитая бочка: коробка 1×1×1 — клёпки обломаны на разной высоте, без крышки, внутри темно, две клёпки на земле."""
    k = Kit(23)
    sides = 12
    rings = [(0.0, 0.34), (0.2, 0.39), (0.47, 0.41), (0.74, 0.39), (0.95, 0.34)]
    bm, uv = k.bm, k.uv
    heights = [k.r.choice((0.95, 0.95, 0.8, 0.62, 0.45)) for _ in range(sides)]
    heights[3] = heights[4] = 0.35

    def radius_at(z):
        for (za, ra), (zb, rb) in zip(rings, rings[1:]):
            if z <= zb + 1e-6:
                t = (z - za) / (zb - za)
                return ra + (rb - ra) * t
        return rings[-1][1]

    for i in range(sides):
        j = (i + 1) % sides
        top = heights[i] + k.r.uniform(-0.04, 0.02)
        zs = [z for z, _ in rings if z < top - 0.05] + [top]
        a0, a1 = 2 * math.pi * i / sides, 2 * math.pi * j / sides
        plank = k.r.randrange(4)
        u0, v0, s = tile_rect(PLANK if i % 2 else PLANK2)
        for wall, scale in ((False, 1.0), (True, 0.93)):
            for za, zb in zip(zs, zs[1:]):
                ra, rb = radius_at(za) * scale, radius_at(zb) * scale
                quad = [(a0, za, ra), (a1, za, ra), (a1, zb, rb), (a0, zb, rb)]
                vs = [bm.verts.new((math.cos(a) * rr, math.sin(a) * rr, z)) for a, z, rr in quad]
                f = bm.faces.new(list(reversed(vs)) if wall else vs)
                f.material_index = STONE
                for l, uu in zip(f.loops, (0.0, 1.0, 1.0, 0.0) if not wall else (0.0, 1.0, 1.0, 0.0)):
                    l[uv].uv = (u0 + (plank + uu) / 4 * s, v0 + min(l.vert.co.z / 0.95, 1.0) * s * (0.55 if wall else 1.0))
        # Торец клёпки по верху слома.
        ra, ri = radius_at(top), radius_at(top) * 0.93
        cap = [bm.verts.new((math.cos(a) * rr, math.sin(a) * rr, top)) for a, rr in ((a0, ra), (a1, ra), (a1, ri), (a0, ri))]
        f = bm.faces.new(cap)
        f.material_index = STONE
        if f.normal.z < 0:
            f.normal_flip()
        k.face_tile(f, WOOD_END)
    # Дно внутри.
    floor = bm.faces.new([bm.verts.new((math.cos(2 * math.pi * i / sides) * 0.33, math.sin(2 * math.pi * i / sides) * 0.33, 0.05))
                          for i in range(sides)])
    floor.material_index = STONE
    k.face_tile(floor, GAP)
    for z in (0.16,):
        k.cylinder((0, 0), 0.412, z - 0.035, z + 0.035, sides=sides, bevel=0.0, jitter=0.0, solid=False, tiles=lambda f, b: HOOP)
    # Отлетевшие клёпки и обруч на земле.
    for x, y, ang in ((0.3, -0.38, 20), (-0.36, -0.4, -35)):
        k.block((x - 0.06, y - 0.28, 0.0), (x + 0.06, y + 0.28, 0.035), rot_z=ang, tone=PLANK, bevel=0.01, jitter=0.0,
                solid=False, top=PLANK, sides=PLANK2)
    k.fallen_leaves((-0.4, -0.3), (0.4, 0.3), 0.06, 2)
    return [k.finish("CastleBarrel_1")]


def make_ivy_2():
    """Широкий плющ по стене: коробка 2×0.25×2.5, стена — за плоскостью y = +0.1."""
    k = Kit(24)
    for x, length in ((-0.6, 2.2), (0.1, 2.5), (0.7, 1.6)):
        k.ivy((x, 0.1, 0.0), (0, -1, 0), (0, 0, 1), length, steps=7, size=(0.42, 0.62), spread=0.2, density=3, wander=0.4)
    k.ivy((-0.6, 0.1, 1.3), (0, -1, 0), (1, 0, 0.3), 1.2, steps=4, size=(0.36, 0.5), density=2)
    return [k.finish("CastleIvy_2")]


def fence_rail(k, x0, x1, z, tone, rot_z=0.0, tilt=(0.0, 0.0), h=0.13, d=0.07, y=0.0):
    """Жердь ограды: доска вдоль X (волокна вдоль), x0..x1, низ — z."""
    k.block((x0, y - d / 2, z), (x1, y + d / 2, z + h), tone=tone, top=tone, sides=tone, bevel=0.012, jitter=0.0,
            solid=False, grain="x", rot_z=rot_z, tilt=tilt)


def make_fence_0():
    """Пролёт ограды (коробка 1 × 0.25 × 1, столбы ставит игра на концы — CastleFencePost): две жерди по всей длине,
    концы уходят в столбы."""
    k = Kit(41)
    fence_rail(k, -0.5, 0.5, 0.30, PLANK, rot_z=0.8)
    fence_rail(k, -0.5, 0.5, 0.66, PLANK2, rot_z=-0.6, tilt=(0.0, 0.7))
    return [k.finish("CastleFence_0")]


def make_fence_1():
    """Пролёт ограды, нижняя жердь сломана: левая половина висит наискось, правый обломок торчит из столба."""
    k = Kit(42)
    fence_rail(k, -0.5, 0.5, 0.66, PLANK, rot_z=-0.5)
    fence_rail(k, -0.53, 0.17, 0.28, PLANK2, tilt=(0.0, 24.0))
    fence_rail(k, 0.32, 0.5, 0.31, PLANK, tilt=(0.0, -6.0))
    k.fallen_leaves((-0.3, -0.1), (0.35, 0.1), 0.0, 2)
    return [k.finish("CastleFence_1")]


def fence_post(k, h, rot_z=0.0, tilt=(0.0, 0.0), w=0.2):
    k.block((-w / 2, -w / 2, 0.0), (w / 2, w / 2, h), tone=PLANK2, top=WOOD_END, sides=PLANK2, bevel=0.025,
            jitter=0.0, solid=False, rot_z=rot_z, tilt=tilt)


def make_fence_post_0():
    """Столб ограды (коробка 0.25 × 0.25 × 1): брус 0.2 с шапкой."""
    k = Kit(43)
    fence_post(k, 0.94)
    k.block((-0.12, -0.12, 0.94), (0.12, 0.12, 1.0), tone=PLANK, top=WOOD_END, sides=PLANK, bevel=0.02, jitter=0.0,
            solid=False, grain="x")
    return [k.finish("CastleFencePost_0")]


def make_fence_post_1():
    """Столб ограды, чуть покосившийся и ниже, без шапки."""
    k = Kit(44)
    fence_post(k, 0.95, rot_z=7.0, tilt=(1.5, -2.0))
    return [k.finish("CastleFencePost_1")]


BUILDERS = {
    "CastleArch_0": make_arch_0,
    "CastleArch_1": make_arch_1,
    "CastleArch_2": make_arch_2,
    "CastleArch_3": make_arch_3,
    "CastleColumn_0": make_column_0,
    "CastleColumn_1": make_column_1,
    "CastleColumn_2": make_column_2,
    "CastleColumn_3": make_column_3,
    "CastleColumnFallen_0": make_column_fallen,
    "CastlePedestal_0": make_pedestal,
    "CastleStairs_0": make_stairs_0,
    "CastleStairs_1": make_stairs_1,
    "CastleWall_0": make_wall_0,
    "CastleWall_1": make_wall_1,
    "CastleWall_2": make_wall_2,
    "CastleWallCorner_0": make_wall_corner,
    "CastleBarrel_0": make_barrel_0,
    "CastleBarrel_1": make_barrel_1,
    "CastleBarrelSide_0": make_barrel_side_0,
    "CastleCrateSmall_0": make_crate_small_0,
    "CastleFence_0": make_fence_0,
    "CastleFence_1": make_fence_1,
    "CastleFencePost_0": make_fence_post_0,
    "CastleFencePost_1": make_fence_post_1,
    "CastleIvy_0": make_ivy_0,
    "CastleIvy_1": make_ivy_1,
    "CastleIvy_2": make_ivy_2,
}

# Листы превью (--preview): Art/Blender/Previews/<лист>.png.
SHEETS = {
    "CastleArches": ["CastleArch_0", "CastleArch_1", "CastleArch_2", "CastleArch_3"],
    "CastleColumns": ["CastleColumn_0", "CastleColumn_1", "CastleColumn_2", "CastleColumn_3", "CastleColumnFallen_0",
                      "CastlePedestal_0"],
    "CastleWalls": ["CastleWall_0", "CastleWall_1", "CastleWall_2", "CastleWallCorner_0", "CastleStairs_0", "CastleStairs_1"],
    "CastleFence": ["CastleFencePost_0", "CastleFence_0", "CastleFencePost_1", "CastleFence_1"],
    "CastleProps": ["CastleBarrel_0", "CastleBarrel_1", "CastleBarrelSide_0", "CastleCrateSmall_0", "CastleIvy_0", "CastleIvy_1", "CastleIvy_2"],
}


# --------------------------------------------------------------------------- экспорт и превью

def export(obj, filename):
    os.makedirs(OUT_FBX, exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    tri = obj.modifiers.new("Triangulate", "TRIANGULATE")
    tri.quad_method = "BEAUTY"
    tri.ngon_method = "BEAUTY"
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


def render_sheet(objs, path):
    """Лист превью: модели в ряд, ортокамера с наклоном 35° и поворотом 45° (как в игре), солнце, светлый фон."""
    scene = bpy.context.scene
    x = 0.0
    for o in objs:
        lo = min(v.co.x for v in o.data.vertices)
        hi = max(v.co.x for v in o.data.vertices)
        o.location.x = x - lo
        x += (hi - lo) + 0.8
    for e in ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT"):
        try:
            scene.render.engine = e
            break
        except TypeError:
            continue
    world = bpy.data.worlds.new("w")
    scene.world = world
    world.use_nodes = True
    bg = next(n for n in world.node_tree.nodes if n.type == "BACKGROUND")
    bg.inputs[0].default_value = (0.82, 0.82, 0.84, 1)
    bg.inputs[1].default_value = 0.7
    scene.view_settings.view_transform = "Standard"
    sun = bpy.data.objects.new("sun", bpy.data.lights.new("sun", "SUN"))
    sun.data.energy = 2.6
    sun.data.angle = math.radians(8)
    sun.rotation_euler = (math.radians(50), 0, math.radians(-35))
    scene.collection.objects.link(sun)
    ground = bpy.data.meshes.new("ground")
    gbm = bmesh.new()
    bmesh.ops.create_grid(gbm, x_segments=1, y_segments=1, size=60)
    gbm.to_mesh(ground)
    gobj = bpy.data.objects.new("ground", ground)
    gmat = bpy.data.materials.new("ground")
    gmat.use_nodes = True
    next(n for n in gmat.node_tree.nodes if n.type == "BSDF_PRINCIPLED").inputs["Base Color"].default_value = (0.78, 0.77, 0.75, 1)
    ground.materials.append(gmat)
    scene.collection.objects.link(gobj)
    cam_data = bpy.data.cameras.new("cam")
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = x * 0.92
    cam = bpy.data.objects.new("cam", cam_data)
    scene.collection.objects.link(cam)
    centre = Vector((x * 0.5 - 0.4, 0, 1.4))
    d = Vector((math.sin(math.radians(-25)) * math.cos(math.radians(32)), -math.cos(math.radians(-25)) * math.cos(math.radians(32)),
                math.sin(math.radians(32))))
    cam.location = centre + d * 40
    cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
    scene.camera = cam
    scene.render.resolution_x = 2000
    scene.render.resolution_y = 900
    # Кадр по всем вершинам в пространстве камеры: модели целиком, поля 4%.
    bpy.context.view_layer.update()
    inv = cam.matrix_world.inverted()
    pts = [inv @ (o.matrix_world @ v.co) for o in objs for v in o.data.vertices]
    lo_x, hi_x = min(p.x for p in pts), max(p.x for p in pts)
    lo_y, hi_y = min(p.y for p in pts), max(p.y for p in pts)
    aspect = scene.render.resolution_x / scene.render.resolution_y
    cam_data.ortho_scale = max(hi_x - lo_x, (hi_y - lo_y) * aspect) * 1.08
    cam.location += cam.matrix_world.to_3x3() @ Vector(((lo_x + hi_x) * 0.5, (lo_y + hi_y) * 0.5, 0.0))
    scene.render.film_transparent = False
    try:
        scene.eevee.taa_render_samples = 32
    except AttributeError:
        pass
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)


def main():
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    preview = "--preview" in args
    only = [a for a in args if not a.startswith("--")]
    os.makedirs(OUT_BLEND, exist_ok=True)
    report = []
    for name, build in BUILDERS.items():
        if only and name not in only:
            continue
        reset_scene()
        obj = build()[0]
        export(obj, name + ".fbx")
        bpy.ops.wm.save_as_mainfile(filepath=os.path.join(OUT_BLEND, name + ".blend"))
        dims = obj.dimensions
        report.append(f"{name}: {tri_count(obj)} tris, {dims.x:.2f}×{dims.y:.2f}×{dims.z:.2f}")
    if preview:
        for sheet, names in SHEETS.items():
            names = [n for n in names if not only or n in only]
            if not names:
                continue
            reset_scene()
            objs = []
            for name in names:
                with bpy.data.libraries.load(os.path.join(OUT_BLEND, name + ".blend")) as (src, dst):
                    dst.objects = [name]
                for o in dst.objects:
                    bpy.context.collection.objects.link(o)
                    objs.append(o)
            render_sheet(objs, os.path.join(PROJECT, "Art", "Blender", "Previews", sheet + ".png"))
    print("\n".join(report))
    print("done")


if __name__ == "__main__":
    main()
