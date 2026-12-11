"""Картинка мира сверху по манифесту Configs/World/World.json: высота пола оттенком серого, вода, регионы, костры, оружие,
преграды. Север вверху. Пишет PNG (по умолчанию Docs/WorldGreybox_top.png).

    python Tools/Level/render_world_greybox.py [out.png] [масштаб]
"""
import os
import sys

from PIL import Image, ImageDraw, ImageFont

sys.path.insert(0, os.path.dirname(__file__))
import check_world_greybox as cw  # noqa: E402

ROOT = cw.ROOT
OUT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(ROOT, "Docs", "WorldGreybox_top.png")
S = int(sys.argv[2]) if len(sys.argv) > 2 else 2
COLORS = {"blue": (47, 111, 224), "lilac": (138, 85, 201), "red": (224, 65, 58), "yellow": (232, 184, 33),
          "green": (47, 166, 90), "orange": (240, 138, 36), "teal": (30, 160, 160)}
TITLES = {"hub": "Хаб", "tutor": "Tutor", "river": "River", "oldcastle": "Old castle", "newcastle": "New castle",
          "cemetery": "Cemetery", "colliseum": "Colliseum", "church": "Church", "belltower": "Bell Tower"}


def main():
    manifest, surface, objs, pts, climbs = cw.load()
    regions = {}
    import json
    for reg in manifest["regions"]:
        off = cw.cell(reg["offset"])
        lvl = json.load(open(os.path.join(cw.CONFIGS, reg["level"] + ".json"), encoding="utf-8-sig"))
        xs, zs = [], []
        colored = {}
        for b in lvl["blocks"]:
            p = b.split(",")
            x, z = int(p[0]) + off[0], int(p[2]) + off[2]
            xs.append(x)
            zs.append(z)
            if len(p) > 5 and p[5] in COLORS:
                colored[(x, z)] = p[5]
        regions[reg["id"]] = (min(xs), max(xs), min(zs), max(zs), colored)
    x0 = min(r[0] for r in regions.values()) - 10
    x1 = max(r[1] for r in regions.values()) + 10
    z0 = min(r[2] for r in regions.values()) - 10
    z1 = max(r[3] for r in regions.values()) + 10
    w, h = (x1 - x0 + 1) * S, (z1 - z0 + 1) * S
    img = Image.new("RGB", (w, h), (214, 232, 244))
    d = ImageDraw.Draw(img)

    def px(x, z):
        return (x - x0) * S, (z1 - z) * S

    hmax = max(surface.values())
    for (x, z), s in surface.items():
        t = max(0.0, min(1.0, s / hmax))
        g = int(235 - 150 * t)
        c = (g, g, g - 6)
        for reg in regions.values():
            if (x, z) in reg[4]:
                c = COLORS[reg[4][(x, z)]]
        X, Y = px(x, z)
        d.rectangle([X, Y, X + S - 1, Y + S - 1], fill=c)
    try:
        font = ImageFont.truetype("segoeuib.ttf", 9 * S)
        small = ImageFont.truetype("segoeui.ttf", 6 * S)
    except OSError:
        font = small = ImageFont.load_default()
    for rid, (a, b, c, e, _) in regions.items():
        X0, Y0 = px(a, e)
        X1, Y1 = px(b + 1, c - 1)
        d.rectangle([X0, Y0, X1, Y1], outline=(120, 118, 112), width=1)
        d.text((X0 + 3 * S, Y0 + 2 * S), TITLES.get(rid, rid), fill=(43, 43, 48), font=font)
    for o in objs:
        x, _, z = o["cell"]
        X, Y = px(x, z)
        k = o["kind"]
        r = 2 * S
        if k == "CrateStack":
            d.rectangle([X, Y, X + S * 2, Y + S * 2], fill=COLORS["blue"])
        elif k == "Barrier":
            d.rectangle([X, Y, X + S, Y + S], fill=COLORS.get(o.get("color"), (0, 0, 0)))
        elif k == "ShortcutDoor":
            d.rectangle([X, Y, X + S, Y + S], fill=(138, 109, 59))
        elif k == "KeyDoor":
            d.rectangle([X, Y, X + S, Y + S], fill=(20, 20, 20))
        elif k == "DrawBridge":
            d.ellipse([X - r * 2, Y - r * 2, X + r * 2, Y + r * 2], outline=COLORS["red"], width=S)
        elif k == "Bonfire":
            c = (194, 87, 26) if not o.get("beforeBoss") else (240, 160, 90)
            d.polygon([(X, Y - r * 2), (X - r * 1.5, Y + r), (X + r * 1.5, Y + r)], fill=c)
        elif k == "WeaponPedestal" or (k == "Hint" and o.get("item") in cw.PLACEHOLDER):
            d.ellipse([X - r * 1.6, Y - r * 1.6, X + r * 1.6, Y + r * 1.6], fill=(255, 255, 255), outline=(43, 43, 48), width=S)
            name = o.get("item") if k == "WeaponPedestal" else cw.PLACEHOLDER[o["item"]]
            d.text((X + r * 2, Y - r * 2), name, fill=(43, 43, 48), font=small)
        elif k == "EnemySpawn":
            d.ellipse([X - r, Y - r, X + r, Y + r], fill=(40, 40, 40))
            d.text((X + r * 2, Y - r * 2), "ключ", fill=(43, 43, 48), font=small)
        elif k == "Hint" and o.get("item") in ("gbBoss", "gbElite"):
            d.text((X - r * 3, Y - r * 2), "босс" if o["item"] == "gbBoss" else "элита", fill=(150, 30, 30), font=small)
    for c in climbs:
        for (x, _, z) in c["cells"]:
            X, Y = px(x, z)
            d.rectangle([X, Y, X + S, Y + S], fill=COLORS["yellow"])
    for p in pts:
        if p.get("targetPoint"):
            q = next((t for t in pts if t["id"] == p["targetPoint"]), None)
            if q:
                col = (47, 166, 90) if p["action"] == "GrappleAnchor" else (90, 90, 160)
                d.line([px(p["cell"][0], p["cell"][2]), px(q["cell"][0], q["cell"][2])], fill=col, width=S)
    img.save(OUT)
    print(OUT, img.size)


if __name__ == "__main__":
    main()
