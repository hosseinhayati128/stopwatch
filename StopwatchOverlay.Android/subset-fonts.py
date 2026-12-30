"""Regenerate the bundled Nika fonts from the desktop sources (fonttools 4.69.1)."""
from pathlib import Path
from fontTools import subset
from fontTools.ttLib import TTFont

here = Path(__file__).resolve().parent
source = here.parent / "StopwatchOverlay.Desktop/Assets/Fonts"
target = here / "assets"
target.mkdir(exist_ok=True)


def export(path, name, characters):
    font = TTFont(source / path)
    options = subset.Options()
    options.hinting = False
    options.layout_features = ["kern"]
    options.name_IDs = [0, 1, 2, 4, 5, 6, 13, 14]
    cutter = subset.Subsetter(options)
    cutter.populate(text=characters)
    cutter.subset(font)
    # Subsets have their own family names, including for reserved OFL names.
    family = "Pocket " + name.title()
    for entry in font["name"].names:
        value = {1: family, 2: "Regular", 4: family, 6: family.replace(" ", "")}.get(entry.nameID)
        if value:
            entry.string = value.encode(entry.getEncoding())
    assert set(map(ord, characters)) <= set(font.getBestCmap())
    font.save(target / (name + ".ttf"))


export("Nika/PlayfairDisplay-ExtraBold.ttf", "display", "Todos +Add todoNo tasks for Today.yet")
export("Nika/Inter-ExtraBold.ttf", "strong", "".join(map(chr, range(32, 127))) + "…")
export("Acanthus/Inter-Regular.ttf", "body", "".join(map(chr, range(32, 127))) + "…")
