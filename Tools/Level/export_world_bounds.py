"""Границы регионов мира (мировые клетки) для Unity-кадров WorldShotsPlaytest: Temp/world_region_bounds.txt.
Строка: id minX minY minZ maxX maxY maxZ (по верхним поверхностям блоков).

    python Tools/Level/export_world_bounds.py
"""
import os
import sys

sys.path.insert(0, os.path.dirname(__file__))
import render_world_shapes as rw  # noqa: E402

regs = rw.load_regions()
lines = []
for rid, (surf, _, _) in regs.items():
    xs = [k[0] for k in surf]
    zs = [k[1] for k in surf]
    ys = list(surf.values())
    lines.append("%s %d %d %d %d %d %d" % (rid, min(xs), int(min(ys)), min(zs), max(xs) + 1, int(max(ys) + 0.99), max(zs) + 1))
out = os.path.join(rw.cw.ROOT, "Temp", "world_region_bounds.txt")
open(out, "w", encoding="utf-8").write("\n".join(lines) + "\n")
print("\n".join(lines))
