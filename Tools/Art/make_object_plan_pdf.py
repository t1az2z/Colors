"""
Два документа из одного списка объектов:
  Docs/ObjectPlan_ChatGPT.pdf  — бриф и листы для ChatGPT, только по-английски;
  Docs/ObjectPlacement.html    — страница для пользователя по-русски: густота деревьев картинками, расстановка, частицы.
Картинки густоты — Tools/Blender/preview_tree_density.py.
Списки, вырезки и палитры — в Docs/ObjectPlan/plan.txt, листы природного кита — Tools/Blender/preview_nature_kit.py.

Запуск:  python Tools/Art/make_object_plan_pdf.py   (нужен Edge или Chrome — печатает HTML в PDF)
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
OUT = os.path.join(DOCS, "ObjectPlan_ChatGPT.pdf")
BROWSERS = (r"C:\Program Files\Google\Chrome\Application\chrome.exe",
            r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe")
ORDER = ["hub", "cemetery", "shared", "fx", "tutor", "river", "oldcastle", "colliseum", "church", "belltower", "newcastle", "sorting"]
CSS = """
@page{size:A4 landscape;margin:0}
*{box-sizing:border-box}
body{margin:0;font:14px/1.4 'Segoe UI',Arial,sans-serif;color:#1c1a28}
section{width:297mm;height:209mm;padding:9mm 12mm;page-break-after:always;overflow:hidden;position:relative}
section:last-child{page-break-after:auto}
h1{font-size:25px;line-height:1.2;margin:0 0 2px}h1 code{font:inherit;color:#6B4FB5}
h3{font-size:16px;margin:10px 0 4px}
.sub{color:#5b5870;margin:0 0 9px}
p{margin:0 0 6px}ul,ol{margin:0 0 8px;padding-left:19px}li{margin-bottom:3px}
figure{margin:0 0 8px}img{display:block;width:100%;border-radius:4px;object-fit:cover}
figcaption{margin-top:3px;font-size:12.5px;color:#444}
.sheet{display:grid;grid-template-columns:100mm 1fr;gap:9mm}
.loc{display:grid;grid-template-columns:1fr 1fr;gap:9mm}
.big{display:grid;grid-template-columns:205mm 1fr;gap:8mm}.big img{object-fit:contain;object-position:left top}
.three{display:grid;grid-template-columns:repeat(3,1fr);gap:6mm}.two{display:grid;grid-template-columns:1fr 1fr;gap:7mm}.fit img{object-fit:contain;object-position:left}
table{border-collapse:collapse;width:100%}td,th{text-align:left;vertical-align:top;padding:5px 8px 5px 0;border-bottom:1px solid #d9d6e2}
th{font-size:12.5px;color:#5b5870}td.n{width:20px;font-weight:700}td.s{width:40mm;white-space:normal;font-weight:600}
td small{display:block;color:#5b5870;font-size:12.5px}
.sw{display:flex;flex-wrap:wrap;gap:5px 14px;margin:7px 0}
.sw span{display:flex;align-items:center;gap:5px;font-size:12.5px;font-weight:600}
.sw i{width:26px;height:17px;border-radius:3px;border:1px solid #0003}
.note{background:#F1ECFB;border-radius:4px;padding:6px 9px;margin:8px 0}
.always{font-size:12.5px;color:#444;margin-top:8px}
dl{margin:0}dt{font-weight:700;margin-top:7px}dd{margin:0}
.idx{columns:3;column-gap:8mm;font-size:13px}.idx div{break-inside:avoid;margin-bottom:9px}.idx b{display:block}
"""


def uri(img, width, quality=84):
    img = img.convert("RGB")
    if img.width > width:
        img = img.resize((width, round(img.height * width / img.width)), Image.LANCZOS)
    buf = io.BytesIO()
    img.save(buf, "JPEG", quality=quality, optimize=True)
    return "data:image/jpeg;base64," + base64.b64encode(buf.getvalue()).decode()


def picture(ref):
    """concept:имя:x:y:w | img:путь[:x:y:w] → (картинка, подпись)"""
    kind, name, *box = ref.strip().split(":")
    path = os.path.join(DOCS, "LocationVisuals", name + ".jpg") if kind == "concept" else os.path.join(ROOT, name)
    img = Image.open(path)
    if box:
        x, y, w = (float(v) / 100 for v in box)
        cw = img.width * w
        ch = min(cw / 1.5, img.height)
        left, top = min(img.width * x, img.width - cw), min(img.height * y, img.height - ch)
        img = img.crop((int(left), int(top), int(left + cw), int(top + ch)))
        if img.width < 700:
            img = img.resize((700, round(700 * img.height / img.width)), Image.LANCZOS)
    if kind == "concept":
        return img, "Concept: what the objects are, their colours and mood"
    if "leaves_" in name:
        return img, "Trees we already have, in the leaf colours of this location: foliage style and scale, cube = 1 m"
    if "kit_" in name:
        return img, "Models we already have: style and scale, cube = 1 m"
    if "Concepts" in name:
        return img, "Earlier sheet: exactly the layout and finish we need"
    if "Previews" in name:
        return img, "Our finished 3D model: level of detail to aim at"
    return img, "Current look in the game"


def fig(ref, width=760, height=None, caption=None):
    img, cap = picture(ref)
    style = f' style="height:{height}mm"' if height else ""
    return f'<figure><img src="{uri(img, width)}"{style}><figcaption>{html.escape(caption or cap)}</figcaption></figure>'


def chips(text):
    return '<div class="sw">' + "".join(f'<span><i style="background:{c}"></i>{html.escape(t.strip())} {c}</span>'
                                        for c, t in re.findall(r"(#[0-9A-F]{6}) ([^,]+)", text)) + "</div>"


def parse():
    locs, cur, sheet = {}, None, None
    for n, line in enumerate(open(os.path.join(DOCS, "ObjectPlan", "plan.txt"), encoding="utf-8"), 1):
        line = line.strip()
        if not line or (line.startswith("#")):
            continue
        if line.startswith("@loc"):
            key, concept, en, ru = (p.strip() for p in line[4:].split("|"))
            cur, sheet = dict(key=key, concept=concept, en=en, ru=ru, sheets=[]), None
            locs[key] = cur
        elif line.startswith("@sheet"):
            code, file, en, ru, pics = (p.strip() for p in line[6:].split("|"))
            sheet = dict(code=code, file=file, en=en, ru=ru, pics=pics.split(","), items=[], note="")
            cur["sheets"].append(sheet)
        elif line.startswith("- "):
            item = [p.strip() for p in line[2:].split("|")]
            if len(item) != 3 or sheet is None:
                sys.exit(f"plan.txt:{n}: нужно «- RU | EN | размер»")
            sheet["items"].append(item)
        else:
            k, v = line.split(":", 1)
            (sheet if k == "note" else cur)[k] = v.strip()
    if set(locs) != set(ORDER):
        sys.exit(f"Локации в plan.txt и ORDER расходятся: {set(locs) ^ set(ORDER)}")
    return [locs[k] for k in ORDER]


def size(text):
    if text.startswith("sprite"):
        return text
    crown = re.match(r"([\d.]+) crown, height ([\d.]+)$", text)
    if crown:
        return f"crown {crown[1]} m wide, {crown[2]} m tall"
    text, each = re.sub(r" each$", "", text), text.endswith(" each")
    return re.sub(r"(?<=[\d.])x(?=[\d.])", " × ", text) + " m" + (", each" if each else "")


def intro(locs):
    total = sum(len(l["sheets"]) for l in locs)
    objects = sum(len(s["items"]) for l in locs for s in l["sheets"])
    first = locs[0]["sheets"][0]["code"]
    brief = f"""<section><h1>ChromaQube: object reference sheets</h1>
<p class="sub">{total} sheets, {objects} objects. This file is the whole brief.</p>
<p>You are drawing reference sheets for 3D models. The game is an isometric action RPG set in a world of 1 × 1 × 1 metre blocks. The hero is a plain grey 1 m cube.
A 3D artist will rebuild every object from your sheet in Blender, so shapes must be clear and complete. These are object sheets, not scenes.</p>
<p><b>Before drawing, render the pages of this file to images and look at the pictures, not only at the text.</b> If you cannot see them, say so and ask me for screenshots of the pages.</p>
<div class="two"><div><h3>Every sheet</h3><ul>
<li>One landscape image, 1536 × 1024.</li>
<li>Plain very light warm grey background (#ECE9EA), a soft contact shadow under each object, no scenery. Sheets P1 to P3 name their own background and have no scale cube.</li>
<li>Draw exactly the objects from the list, in the same order, left to right, then top to bottom. Leave wide gaps, nothing overlaps or is cut off.</li>
<li>Same view for all: isometric from above, about 35° down, object turned 45°, almost no perspective.</li>
<li>Soft warm light from the upper left, the same on every sheet, even for night locations. Night colour comes from the game.</li>
<li>Put one plain light grey cube with soft corners in the lower left corner as the 1 m scale. Object sizes in the list are width × depth × height in metres.</li>
<li>No text, letters, numbers, labels or frames, no arrows between or around the objects.</li></ul></div>
<div><h3>Style</h3><ul>
<li>Stylised low-poly, chunky and slightly toy-like. Big readable shapes, soft bevels, a few large chips and cracks, light worn edges, hand-painted surface.</li>
<li>Nothing thinner than about 10 cm: thin parts disappear at the game camera distance.</li>
<li>Architecture follows the block grid and is made of large bevelled stone blocks. Trees, plants and rocks are never made of cubes.</li>
<li>Tree crowns are a few big rounded clumps covered with large separate leaves, as in the trees on page 4. No realistic twigs or thousands of tiny leaves.</li>
<li>The emblem of this world is a nested square turned into a diamond. Use it instead of crosses, skulls, letters or faces. There are no humans or animals here except the small creatures on sheet P1.</li>
<li>Colours come from the palette of the location. Do not draw the grey, colourless version: the game makes it.</li></ul></div></div>
<h3>Rounds</h3><p>Draw exactly ONE sheet per reply, starting with {first}. Under the image write only its file name. "next" means the next sheet in this file, "redo" with a comment means remake the current one,
a code such as C3 means jump to that sheet. A page without a table introduces a location: use it for mood and colours. Before you show an image, compare it with the list: number of objects, order, sizes next to the cube, no text.</p></section>"""
    style = f"""<section><h1>Style reference: the game itself</h1><p class="sub">Real screenshots. Your objects will stand in this world.</p>
<div class="three">{fig("img:Docs/ConceptRefs/18_revealed_castle_ruins.jpg", 800, 54, "Stone, grass and masonry after colour returns")}
{fig("img:Docs/ConceptRefs/15_revealed_drawbridge_lowered_b.jpg", 800, 54, "Drawbridge: dark wood plus one pure gameplay colour")}
{fig("img:Docs/ConceptRefs/08_border_revealed_vs_closed.jpg", 800, 54, "Border of the coloured and the colourless world. Draw only coloured objects")}
{fig("img:Docs/LocationVisuals/shots/hub.jpg", 800, 54, "Hub: warm low sun, pink paving, golden grass")}
{fig("img:Docs/LocationVisuals/shots/cemetery.jpg", 800, 54, "Cemetery: moonlight, mist, dark slate")}
{fig("img:Docs/ConceptRefs/10_revealed_bonfire_close.jpg", 800, 54, "Normal camera distance: this is how large small props appear")}</div></section>"""
    fmt = f"""<section><h1>From your sheet to our model</h1><p class="sub">An earlier sheet and the 3D models made from it. Draw new sheets in the same way.</p>
<div class="two fit">{fig("img:Art/Concepts/Castle/Props.png", 1100, 88, "Earlier sheet: layout, gaps, view and finish to repeat. New stone is a more neutral grey")}
{fig("img:Art/Concepts/Castle/Arches.png", 1100, 88, "Earlier sheet: larger objects")}
{fig("img:Art/Blender/Previews/CastleArches.png", 1100, 62, "Models built from it. They already exist, do not draw them again")}
{fig("img:Art/Blender/Previews/CastleProps.png", 1100, 62, "Finished barrel and crate: level of detail to aim at")}</div></section>"""
    kit = f"""<section><h1>Trees and plants we already have</h1><p class="sub">The kit used in the game now. New species must look like part of the same family but have clearly different silhouettes. The grey cube is 1 m.</p>
{fig("img:Docs/ObjectPlan/kit_trees.jpg", 1700, 66, "Twenty trees: common, pine, twisted, dead")}
{fig("img:Docs/ObjectPlan/kit_small.jpg", 1700, 50, "Shrubs, fern, flowers, mushrooms, rocks")}
{fig("img:Docs/ObjectPlan/kit_leaves.jpg", 1700, 30, "Leaf colours by location: Hub, Tutor, River, Old Castle, New Castle, Cemetery, Colliseum, Church, Bell Tower")}</section>"""
    index = "".join(f'<div><b>{l["en"]}</b>' + "<br>".join(f'{s["code"]}. {s["en"]} ({len(s["items"])})' for s in l["sheets"]) + "</div>" for l in locs)
    index = f'<section><h1>All sheets in order</h1><p class="sub">The number in brackets is the number of objects on the sheet.</p><div class="idx">{index}</div></section>'
    return brief + style + fmt + kit + index


def location(l):
    if not l["concept"]:
        return ""
    sheets = "".join(f'<li><b>{s["code"]}.</b> {html.escape(s["en"])}</li>' for s in l["sheets"])
    return f"""<section><h1>{l["en"]}</h1><p class="sub">Mood and colours of the location. Its sheets follow on the next pages.</p>
<div class="big">{fig("concept:" + l["concept"], 1500, 142, "Concept: overall mood. Draw only the objects from the sheets, not this scene")}<div><p>{html.escape(l["about"])}</p>{chips(l["pal"])}<h3>Sheets</h3><ul>{sheets}</ul></div></div></section>"""


def sheet_page(l, s):
    h = 74 if len(s["pics"]) <= 2 else 48
    pics = "".join(fig(p, 900, None if "leaves_" in p else h) for p in s["pics"])
    rows = "".join(f'<tr><td class="n">{i}</td><td>{html.escape(en)}</td><td class="s">{html.escape(size(sz))}</td></tr>'
                   for i, (ru, en, sz) in enumerate(s["items"], 1))
    note = f'<p class="note"><b>Note.</b> {html.escape(s["note"])}</p>' if s["note"] else ""
    fx = l["key"] == "fx"
    always = ("1536 × 1024, sprites in separate cells, large and sharp, no text." if fx else
              "1536 × 1024, plain light grey background, all objects complete and apart, isometric view, warm light from the upper left, 1 m grey cube in the lower left corner, no text.")
    return f"""<section><h1><code>{s["code"]}</code> {s["en"]}</h1><p class="sub">{l["en"]} · file <b>{s["file"]}.png</b> · {len(s["items"])} {"sprite" if l["key"] == "fx" else "object"}{"s" if len(s["items"]) > 1 else ""}</p>
<div class="sheet"><div>{pics}</div><div><table><tr><th></th><th>Draw, in this order</th><th>{"Type" if fx else "Width × depth × height"}</th></tr>{rows}</table>
{note}{chips(l["pal"])}<p class="always"><b>Always:</b> {always}</p></div></div></section>"""


PAGE = """<!DOCTYPE html><html lang="ru"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>Деревья и расстановка</title>
<meta name="claude:search" content="Страница выбора густоты деревьев для локаций изометрической игры: по три картинки одного места на локацию, от редкого к густому. Ниже каждой локации правила расстановки предметов, частицы и список новых объектов.">
<style>
:root{color-scheme:light dark;--bg:light-dark(#fff,#17151f);--ink:light-dark(#1c1a28,#eeebf5);--dim:light-dark(#5b5870,#aaa5bd);--line:light-dark(#d9d6e2,#3a3648);--hot:light-dark(#b8480c,#ff9d5c)}
:root[data-theme=light]{color-scheme:light}:root[data-theme=dark]{color-scheme:dark}
*{box-sizing:border-box;min-width:0}
body{margin:0;background:var(--bg);color:var(--ink);font:16px/1.5 'Golos Text','Segoe UI',system-ui,sans-serif}
main{max-width:1500px;margin:auto;padding:28px max(16px,3vw) 60px}
h1{font-size:clamp(30px,4vw,44px);line-height:1.1;margin:0 0 12px}h2{font-size:28px;line-height:1.15;margin:0 0 12px}
header p,section p{max-width:72ch;margin:0 0 10px}section{border-top:1px solid var(--line);padding:30px 0 22px}
.shots{display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:10px;margin-bottom:16px}
figure{margin:0}img{display:block;width:100%;height:auto;border-radius:4px}
figcaption{margin-top:6px}figcaption b{font-size:20px;margin-right:6px}.rec{color:var(--hot);font-weight:600}
.facts{display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:22px}h3{font-size:16px;margin:0 0 3px}
summary{cursor:pointer;min-height:44px;display:flex;align-items:center;color:var(--dim);font-weight:600}li{margin-bottom:5px}
@media(max-width:760px){.shots,.facts{grid-template-columns:minmax(0,1fr)}}
</style></head><body><main><header><h1>Насколько густо сажать деревья</h1>
<p>На каждую локацию три картинки одного и того же места у первого костра. Сравните их и напишите в тред букву для каждой локации, например «Река Б, Хаб В». Можно ответить и одной буквой на весь мир.</p>
<p>Земля и деревья варианта А взяты из карт уровней. Деревья в Б и В посажены скриптом для примера, точные места подберём позже. Белый куб рядом с жёлтым костром размером с героя. Это упрощённая модель: травы, кустов, построек и игрового света на ней нет.</p></header>
"""
VARIANTS = (("a", "А", "как сейчас"), ("b", "Б", "гуще"), ("c", "В", "густо"))


def placement(locs):
    """Страница для пользователя: ничего из неё в PDF для ChatGPT не попадает."""
    out = PAGE
    for l in locs:
        shots = ""
        if os.path.exists(os.path.join(DOCS, "TreeDensity", l["key"] + "_a.jpg")):
            for v, letter, name in VARIANTS:
                rec = ' <span class="rec">мой выбор</span>' if v == "b" else ""
                src = uri(Image.open(os.path.join(DOCS, "TreeDensity", f'{l["key"]}_{v}.jpg')), 1280, 80)
                shots += f'<figure><img src="{src}" alt="{l["ru"]}: {name}"><figcaption><b>{letter}</b>{name}{rec}</figcaption></figure>'
            shots = f'<div class="shots">{shots}</div>'
        facts = "".join(f"<div><h3>{t}</h3><p>{html.escape(l[k])}</p></div>" for t, k in (("Деревья", "trees"), ("Предметы", "place"), ("Частицы в воздухе", "fx")) if l[k] != "—")
        items = "".join(f'<li><b>{html.escape(s["ru"])}:</b> {html.escape(", ".join(i[0] for i in s["items"]))}</li>' for s in l["sheets"])
        out += f'<section><h2>{html.escape(l["ru"])}</h2>{shots}<div class="facts">{facts}</div><details><summary>Какие новые объекты появятся</summary><ul>{items}</ul></details></section>'
    with open(os.path.join(DOCS, "ObjectPlacement.html"), "w", encoding="utf-8", newline="\n") as f:
        f.write(out + "</main></body></html>")


def main():
    locs = parse()
    placement(sorted(locs, key=lambda l: l["key"] in ("shared", "fx", "sorting")))
    pages = intro(locs) + "".join(location(l) + "".join(sheet_page(l, s) for s in l["sheets"]) for l in locs)
    if re.search("[а-яё]", re.sub(r"base64,[^\"]+", "", pages), re.I):
        sys.exit("В PDF для ChatGPT попал русский текст")
    browser = next((b for b in BROWSERS if os.path.exists(b)), None) or sys.exit("Не найден Edge или Chrome")
    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as tmp:
        src = os.path.join(tmp, "p.html")
        with open(src, "w", encoding="utf-8") as f:
            f.write(f"<!DOCTYPE html><html lang=en><meta charset=utf-8><title>ChromaQube object sheets</title><style>{CSS}</style><body>{pages}</body></html>")
        done = subprocess.run([browser, "--headless", "--disable-gpu", f"--user-data-dir={os.path.join(tmp, 'profile')}",
                               "--no-pdf-header-footer", f"--print-to-pdf={OUT}", "file:///" + src.replace("\\", "/")], timeout=100, capture_output=True)
        if done.returncode or not os.path.exists(OUT):
            sys.exit(f"PDF не создан (код {done.returncode}): {done.stderr.decode(errors='replace')[-800:]}")
    raw = open(OUT, "rb").read()
    print(OUT, f"{len(raw) / 1e6:.1f} MB, pages {len(re.findall(rb'/Type ?/Page[^s]', raw))}")


if __name__ == "__main__":
    main()
