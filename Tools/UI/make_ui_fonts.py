"""Шрифты интерфейса для TextMeshPro (fontTools).

Источники в Tools/UI/Fonts (все под SIL OFL 1.1, Google Fonts):
  Rubik[wght].ttf               https://github.com/google/fonts/tree/main/ofl/rubik
  NotoSansMath-Regular.ttf      https://github.com/google/fonts/tree/main/ofl/notosansmath
  NotoSansSymbols2-Regular.ttf  https://github.com/google/fonts/tree/main/ofl/notosanssymbols2

Пишет в Assets/Game/Art/Fonts:
  Rubik-Regular.ttf  — статичный срез вариативного Rubik (wght 400), весь набор символов: из него
                       строится основной статичный SDF-атлас (набор — Charset.txt) и динамический фолбэк.
  UiSymbols.ttf      — только значки кнопок геймпада и стрелки (□ △ ○ ▶ ← ↑ → ↓ …), которых нет в Rubik (Noto Sans Math).
  UiSymbols2.ttf     — крестик ✕ ✖ (Noto Sans Symbols 2).
  Charset.txt        — символы статичного атласа Rubik (латиница, кириллица, цифры, пунктуация).

Атласы собирает Unity: ColorsAction → UI → Rebuild Fonts (Editor/FontAssetBuilder.cs).
Запуск: python Tools/UI/make_ui_fonts.py
"""
import os
import sys

from fontTools.ttLib import TTFont
from fontTools.varLib import instancer
from fontTools import subset

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SRC = os.path.join(ROOT, "Tools", "UI", "Fonts")
OUT = os.path.join(ROOT, "Assets", "Game", "Art", "Fonts")

# Знаки, которых нет в Rubik, — в фолбэк UiSymbols.
SYMBOLS_MATH = "□■△▲○●◇◆▷▶◁◀←↑→↓↔↕"
SYMBOLS_2 = "✕✖"

ASCII = "".join(chr(c) for c in range(32, 127))
CYRILLIC = "".join(chr(c) for c in range(0x410, 0x450)) + "Ёё"
EXTRA = "«»‹›—–−…·•×°±№‘’“”„ "


def subset_font(src, dst, text):
    # Без таблиц раскладки: значкам они не нужны, а разные MATH/GSUB не дают слить шрифты.
    options = subset.Options()
    options.layout_features = []
    options.drop_tables += ["MATH", "GSUB", "GPOS", "GDEF", "BASE", "JSTF"]
    options.name_IDs = ["*"]
    options.notdef_outline = True
    options.glyph_names = False
    font = TTFont(src)
    sub = subset.Subsetter(options)
    sub.populate(text=text)
    sub.subset(font)
    font.save(dst)


def main():
    os.makedirs(OUT, exist_ok=True)

    rubik = TTFont(os.path.join(SRC, "Rubik[wght].ttf"))
    regular = instancer.instantiateVariableFont(rubik, {"wght": 400}, updateFontNames=True)
    regular_path = os.path.join(OUT, "Rubik-Regular.ttf")
    regular.save(regular_path)

    cmap = TTFont(regular_path).getBestCmap()
    charset = "".join(c for c in dict.fromkeys(ASCII + CYRILLIC + EXTRA) if ord(c) in cmap)
    missing = "".join(c for c in ASCII + CYRILLIC + EXTRA if ord(c) not in cmap)
    with open(os.path.join(OUT, "Charset.txt"), "w", encoding="utf-8", newline="\n") as f:
        f.write(charset)

    # Два маленьких шрифта вместо одного: fontTools.merge не сливает Noto Math и Symbols 2 (разные таблицы).
    subset_font(os.path.join(SRC, "NotoSansMath-Regular.ttf"), os.path.join(OUT, "UiSymbols.ttf"), SYMBOLS_MATH)
    subset_font(os.path.join(SRC, "NotoSansSymbols2-Regular.ttf"), os.path.join(OUT, "UiSymbols2.ttf"), SYMBOLS_2)
    sym = set(TTFont(os.path.join(OUT, "UiSymbols.ttf")).getBestCmap()) | set(TTFont(os.path.join(OUT, "UiSymbols2.ttf")).getBestCmap())
    lost = "".join(c for c in SYMBOLS_MATH + SYMBOLS_2 if ord(c) not in sym)
    print("Rubik-Regular.ttf:", os.path.getsize(regular_path), "bytes;", len(charset), "chars in charset; not in Rubik:", repr(missing))
    print("UiSymbols(2).ttf missing:", repr(lost))
    return 0


if __name__ == "__main__":
    sys.exit(main())
