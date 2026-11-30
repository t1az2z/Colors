"""
Иконка награды за босса — зелёный осколок (Items.json green_shard) — из модели Art/Blender/GreenShard.blend
(её строит make_boss_models.py) в Assets/Game/Art/UI/Icons/GreenShard.png: прозрачный фон, 256×256, вид 3/4.

    "C:/Program Files/Blender Foundation/Blender 5.3/blender.exe" -b --factory-startup --python Tools/Blender/render_boss_icon.py
"""

import os

import bpy
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
PROJECT = os.path.abspath(os.path.join(HERE, "..", ".."))
BLEND = os.path.join(PROJECT, "Art", "Blender", "GreenShard.blend")
OUT = os.path.join(PROJECT, "Assets", "Game", "Art", "UI", "Icons", "GreenShard.png")

bpy.ops.wm.open_mainfile(filepath=BLEND)
scene = bpy.context.scene
obj = next(o for o in scene.objects if o.type == "MESH")
obj.rotation_euler = (0.0, 0.25, 0.5)
bpy.context.view_layer.update()
corners = [obj.matrix_world @ Vector(c) for c in obj.bound_box]
lo = Vector((min(c.x for c in corners), min(c.y for c in corners), min(c.z for c in corners)))
hi = Vector((max(c.x for c in corners), max(c.y for c in corners), max(c.z for c in corners)))
center = (lo + hi) / 2
size = (hi - lo).length

# Цвета для иконки: кристалл ярче, светящиеся рёбра — почти белые.
for m in obj.data.materials:
    bsdf = next(n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    rgba = (0.22, 0.75, 0.2, 1) if m.name.startswith("Crystal") else (0.75, 1.0, 0.45, 1)
    bsdf.inputs["Base Color"].default_value = rgba
    m.diffuse_color = rgba

cam_data = bpy.data.cameras.new("cam")
cam_data.type = "ORTHO"
cam_data.ortho_scale = size * 0.95
cam = bpy.data.objects.new("cam", cam_data)
scene.collection.objects.link(cam)
direction = Vector((0.6, -1.5, 0.35)).normalized()
cam.location = center + direction * size * 3
cam.rotation_euler = (center - cam.location).to_track_quat("-Z", "Y").to_euler()
scene.camera = cam
try:
    scene.render.engine = "BLENDER_WORKBENCH"
except TypeError:
    pass
shading = scene.display.shading
shading.color_type = "MATERIAL"
shading.light = "STUDIO"
shading.show_cavity = True
shading.cavity_type = "WORLD"
shading.show_object_outline = True
shading.object_outline_color = (0.05, 0.16, 0.05)
scene.render.film_transparent = True
scene.render.resolution_x = 256
scene.render.resolution_y = 256
scene.render.image_settings.file_format = "PNG"
scene.render.image_settings.color_mode = "RGBA"
scene.render.filepath = OUT
bpy.ops.render.render(write_still=True)
print("icon", OUT)
