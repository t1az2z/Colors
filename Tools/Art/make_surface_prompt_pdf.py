"""
Docs/SurfacePrompts_ChatGPT.pdf — промпт для ChatGPT одним файлом: правила и по странице на текстуру
(фрагмент концепта, текущая текстура-плейсхолдер, палитра, описание). Тексты берутся из Docs/SurfacePrompts_ChatGPT.md.

Запуск:  python Tools/Art/make_surface_prompt_pdf.py   (нужен Edge или Chrome — печатает HTML в PDF)
"""
import base64
import html
import io
import os
import re
import subprocess
import sys
import tempfile

from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
DOCS = os.path.join(ROOT, "Docs")
OUT = os.path.join(DOCS, "SurfacePrompts_ChatGPT.pdf")
BROWSERS = (r"C:\Program Files\Google\Chrome\Application\chrome.exe",
            r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe")

# текстура → (концепт, левый верхний угол фрагмента и ширина в % кадра, локация, что смотреть)
CROPS = {
    "hub_slab": ("02_Hub_White_Tower", 58, 60, 26, "Hub, White Tower", "the pink floor of the plateau"),
    "hub_cobble": ("02_Hub_White_Tower", 26, 62, 26, "Hub, White Tower", "the colour of the pink paving; the shape is rounded cobbles, not squares"),
    "hub_limestone": ("02_Hub_White_Tower", 33, 16, 26, "Hub, White Tower", "the cream stone blocks of the tower wall"),
    "hub_grass": ("02_Hub_White_Tower", 70, 40, 20, "Hub, White Tower", "the golden turf under the tree"),
    "cem_slate": ("05_Cemetery", 34, 52, 24, "Cemetery", "the dark slabs around the bonfire"),
    "cem_cobble": ("05_Cemetery", 9, 74, 22, "Cemetery", "the dark paving behind the gate"),
    "cem_brick": ("05_Cemetery", 28, 70, 24, "Cemetery", "the stone blocks of the terrace walls"),
    "cem_dirt": ("05_Cemetery", 20, 46, 20, "Cemetery", "the dark ground around the roots of the dead tree"),
    "cem_grass": ("05_Cemetery", 36, 64, 24, "Cemetery", "the withered grass between the graves"),
    "river_slate": ("03_River", 28, 70, 24, "River", "the grey-green stone of the banks with moss"),
    "river_path": ("03_River", 42, 48, 20, "River", "the warm path near the bonfire"),
    "oldcastle_sandstone": ("04_Old_Castle", 38, 66, 26, "Old Castle", "the sunlit sandstone floor of the yard"),
    "colliseum_limestone": ("06_Colliseum", 56, 10, 26, "Colliseum", "the pale stone of the stands"),
    "colliseum_sand": ("06_Colliseum", 30, 28, 26, "Colliseum", "the colour of the arena floor; the surface is sand, not tiles"),
    "red_brick": ("08_Bell_Tower", 44, 36, 22, "Church and Bell Tower", "the red bricks of the tower"),
    "newcastle_marble": ("09_New_Castle", 28, 76, 24, "New Castle", "the black floor with gold lines around the bonfire"),
    "tutor_terracotta": ("01_Tutor", 34, 68, 26, "Tutor", "the warm terracotta floor; the pattern is herringbone"),
}

CSS = """
@page{size:A4 landscape;margin:0}
*{box-sizing:border-box}
body{margin:0;font:15px/1.45 'Segoe UI',Arial,sans-serif;color:#1c1a28}
section{width:297mm;height:209mm;padding:11mm 13mm;page-break-after:always;overflow:hidden}
section:last-child{page-break-after:auto}
h1{font-size:27px;margin:0 0 4px}h1 code{font:inherit}
.sub{color:#5b5870;margin:0 0 12px}
.imgs{display:grid;grid-template-columns:3fr 2fr;gap:9mm}
figure{margin:0}img{display:block;height:104mm;width:100%;object-fit:cover;border-radius:4px}
figcaption{margin-top:5px;font-size:14px}
.sw{display:flex;gap:18px;margin:12px 0 8px}
.sw span{display:flex;align-items:center;gap:7px;font-weight:600}
.sw i{width:46px;height:26px;border-radius:4px;border:1px solid #0003}
p{margin:0 0 7px}ul,ol{margin:0 0 12px;padding-left:20px}li{margin-bottom:4px}
h3{font-size:18px;margin:12px 0 6px}
ol.list{columns:4;font-size:14px;margin:0}
"""


def data_uri(img, quality=90):
    buf = io.BytesIO()
    img.convert("RGB").save(buf, "JPEG", quality=quality)
    return "data:image/jpeg;base64," + base64.b64encode(buf.getvalue()).decode()


def crop(name, x, y, w):
    img = Image.open(os.path.join(DOCS, "LocationVisuals", name + ".jpg"))
    cw = img.width * w / 100
    ch = cw * 104 / 157
    left, top = img.width * x / 100, min(img.height * y / 100, img.height - ch)
    return img.crop((int(left), int(top), int(left + cw), int(top + ch))).resize((1100, round(1100 * ch / cw)), Image.LANCZOS)


def placeholder(key):
    for folder in ("Textures", "Surfaces"):   # настоящая текстура важнее заглушки
        path = os.path.join(ROOT, "Assets", "Game", "Art", folder, key + ".png")
        if os.path.exists(path):
            return Image.open(path).convert("RGB").resize((640, 640), Image.LANCZOS)
    raise FileNotFoundError(key)


def main():
    text = open(os.path.join(DOCS, "SurfacePrompts_ChatGPT.md"), encoding="utf-8").read()
    items = re.findall(r"^(\d+)\. (\w+)\.png: (.+?)\. Palette: (.+)\.$", text, re.M)
    missing = {i[1] for i in items} ^ set(CROPS)
    if missing or not items:
        sys.exit(f"Список в .md и CROPS расходятся: {missing}")
    rules = re.search(r"Rules for EVERY texture:\n((?:- .+\n)+)", text).group(1)
    rules = "".join(f"<li>{html.escape(r[2:])}</li>" for r in rules.strip().split("\n"))
    names = "".join(f"<li>{key}.png</li>" for _, key, _, _ in items)
    pages = [f"""<section><h1>ChromaQube: {len(items)} seamless ground textures</h1>
<p>You are making ground textures for a stylized isometric action RPG where the world is built from 1x1 metre cubes. This file is the whole brief.
Each following page describes one texture and has two pictures: <b>left</b>, a fragment of the location concept art; <b>right</b>, the rough placeholder now used in the game.</p>
<p><b>Before drawing, render the pages of this file to images and look at the pictures, not only at the text.</b> If you cannot see them, say so and ask me for a screenshot of the page.</p>
<p>From the concept take the colours, material and painting style, not its perspective, light, shadows or objects. From the placeholder take the layout and the scale of the shapes, but make the surface richer and hand-painted.</p>
<h3>Rules for every texture</h3><ul>{rules}</ul>
<h3>Rounds</h3><p>Generate exactly ONE texture per reply, starting with number 1. Under the image write only its file name. "next" means the next page, "redo" with a comment means remake the current one, a number means jump to that page. After each image check that opposite edges match, and fix it if they do not.</p>
<ol class="list">{names}</ol></section>"""]
    for num, key, what, palette in items:
        concept, x, y, w, place, look = CROPS[key]
        chips = "".join(f'<span><i style="background:{c}"></i>{label.strip()} {c}</span>'
                        for label, c in re.findall(r"([a-z ]*)(#[0-9A-F]{6})", palette))
        pages.append(f"""<section><h1>{num}. <code>{key}.png</code></h1><p class="sub">Location: {place}</p>
<div class="imgs"><figure><img src="{data_uri(crop(concept, x, y, w))}"><figcaption><b>Concept.</b> Look at {html.escape(look)}.</figcaption></figure>
<figure><img src="{data_uri(placeholder(key))}" style="object-fit:contain;object-position:left;width:104mm"><figcaption><b>Placeholder.</b> One full tile: layout and scale.</figcaption></figure></div>
<div class="sw">{chips}</div>
<p><b>Draw:</b> {html.escape(what)}.</p>
<p><b>Always:</b> square 1024x1024 opaque PNG, seamless on all four sides, seen straight from the front with no perspective, even neutral light without shadows or highlights, stylized hand-painted look, joints and cracks darker than the material, no text or objects.</p></section>""")
    browser = next((b for b in BROWSERS if os.path.exists(b)), None) or sys.exit("Не найден Edge или Chrome")
    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as tmp:
        src = os.path.join(tmp, "p.html")
        with open(src, "w", encoding="utf-8") as f:
            f.write(f"<!DOCTYPE html><html lang=en><meta charset=utf-8><title>ChromaQube ground textures</title><style>{CSS}</style><body>{''.join(pages)}</body></html>")
        done = subprocess.run([browser, "--headless", "--disable-gpu", f"--user-data-dir={os.path.join(tmp, 'profile')}",
                        "--no-pdf-header-footer", f"--print-to-pdf={OUT}", "file:///" + src.replace("\\", "/")], timeout=60, capture_output=True)
        if not os.path.exists(OUT):
            sys.exit(f"PDF не создан (код {done.returncode}): {done.stderr.decode(errors='replace')[-800:]}")
    raw = open(OUT, "rb").read()
    print(OUT, f"{len(raw) / 1e6:.1f} МБ, страниц {len(re.findall(rb'/Type ?/Page[^s]', raw))}")


if __name__ == "__main__":
    main()
