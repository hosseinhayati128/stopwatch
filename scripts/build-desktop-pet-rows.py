"""Regenerate the lossless row images after authoring desktop-pet sprites."""
import hashlib
import io
import json
from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parents[1]
FOLDER = ROOT / "design" / "desktop-pet" / "luffy"
MANIFEST = json.loads((FOLDER / "pet.json").read_text(encoding="utf-8-sig"))
SOURCE = FOLDER / MANIFEST["sprite_sheet"]
PAGES = SOURCE.with_suffix(".rows")
STAMP = SOURCE.with_suffix(".rows.sha256")
PADDING = 8


def build():
    source_bytes = SOURCE.read_bytes()
    with Image.open(io.BytesIO(source_bytes)) as sheet:
        sheet.load()
        width, height = sheet.size
        cell_width, row_height = MANIFEST["frame_size"]
        cells = [
            frame
            for clip in MANIFEST["animations"].values()
            for frame in clip["frames"]
        ] + MANIFEST.get("look_directions", [])
        for frame in cells:
            x, y = frame["x"], frame["y"]
            if not (x >= 0 and y >= 0 and x + cell_width <= width
                    and y + row_height <= height and y % row_height == 0):
                raise ValueError(f"Unaligned atlas frame at {x},{y}")
        PAGES.mkdir(exist_ok=True)
        STAMP.unlink(missing_ok=True)
        for row, y in enumerate(range(0, height, row_height)):
            # Retain neighboring pixels for filtering at a page boundary.
            top = max(0, y - PADDING)
            bottom = min(height, y + row_height + PADDING)
            strip = sheet.crop((0, top, width, bottom))
            strip.save(PAGES / f"row-{row}.png", format="PNG", optimize=True)
        (PAGES / "layout.json").write_text(json.dumps({
            "Width": width, "Height": height,
            "RowHeight": row_height, "Padding": PADDING,
        }) + "\n", encoding="ascii")
        STAMP.write_text(
            hashlib.sha256(source_bytes).hexdigest().upper() + "\n",
            encoding="ascii",
        )


if __name__ == "__main__":
    build()
