"""Значки строк подсказок `{icon:id}` для ресурсов: Resources/UI/PromptIcons/<id>.png.

xp — горсть кубиков с плашки опыта (Art/UI/Atlas/Cubes.png), metal / gears / poison_vial — иконки ресурсов (Art/UI/Icons),
id совпадает с id предмета в Items.json. Картинки обрезаются по альфе и уменьшаются до 128 px по большей стороне.
Запуск из корня репозитория: python Tools/UI/make_prompt_icons.py
"""
from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "Assets/Game/Resources/UI/PromptIcons"
SOURCES = {
    "xp": "Assets/Game/Art/UI/Atlas/Cubes.png",
    "metal": "Assets/Game/Art/UI/Icons/Metal.png",
    "gears": "Assets/Game/Art/UI/Icons/Gears.png",
    "poison_vial": "Assets/Game/Art/UI/Icons/Poison_vial.png",
}
SIZE = 128


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    for name, src in SOURCES.items():
        im = Image.open(ROOT / src).convert("RGBA")
        im = im.crop(im.getchannel("A").getbbox())
        scale = SIZE / max(im.size)
        im = im.resize((max(1, round(im.width * scale)), max(1, round(im.height * scale))), Image.LANCZOS)
        im.save(OUT / f"{name}.png")
        print(name, im.size)


if __name__ == "__main__":
    main()
