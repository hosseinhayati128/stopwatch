# Luffy’s sprite atlas

The desktop runtime keeps a small cache of decoded rows. The original sprites.png and pet.json are the source assets. Each generated PNG includes the same original pixels and a small border from the neighboring rows so scaling can sample across boundaries.

After changing the atlas, run `python scripts/build-desktop-pet-rows.py` from the repository root with Pillow installed. Include the generated `sprites.rows` directory and its source stamp with the updated artwork. The project embeds the rows when the stamp matches sprites.png. A build with newer artwork and older rows loads the source sheet through the existing bitmap path.

The manifest uses the original atlas coordinates. Animation timing, gaze selection, and movement anchors are shared by both loading paths.
