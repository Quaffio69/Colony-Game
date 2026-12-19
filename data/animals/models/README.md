# Animal models

Drop a `<id>.glb` here (the id from `data/animals.json`, e.g. `rhinoceros.glb`) and the game draws that animal from it
instead of its built placeholder: the sprites and the Inspect portrait are baked from it (docs/design/wildlife.md,
Models from files).

- Front facing +Z (glTF's forward), Y up. Any position or scale: each file is stood on the ground, centred and scaled to
  the size of the animal's placeholder. If one comes out turned or too big or small, set `"modelTurn"` (degrees) or
  `"modelScale"` in its `look` in `data/animals.json`.
- A static pose (bones are ignored): standing, legs straight; fliers gliding with wings out.
- Colours from a texture, vertex colours or plain materials; emissive parts glow.
- About 2,000 to 10,000 triangles and a texture of 1024 or less: every file ships with the game.

`--export-animals[=id,id] [--to=DIR]` writes the placeholders out as .glb, a reference for facing and size.
Players can override any animal with their own file in `%APPDATA%\Godot\app_userdata\Colony Game\animals\`.
