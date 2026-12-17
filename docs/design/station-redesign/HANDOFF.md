# Station redesign: handoff for the Godot implementation

This folder holds the finished redesign of every production and monument station in the colony game: 43 stations (46 entries, because 3 models are shared), 3 races and 5 sizes each, 690 builds in all. You don't need to port the generator. Every build is already exported as **engine-neutral data**: a tree of nodes, each with a primitive mesh, a transform, a material slot, and flags for the animation layers. Your job is to write a small builder that turns that data into Godot scenes, then plug it into the game's existing station model code.

Open `reference/viewer.html` in a browser at any point to see the target. It renders the same data the JSON was exported from: pick a workshop, station, race and size; toggle **Being worked** and **Ghost**; read the notes and the model cost.

---

## 1. Package contents

```
station-redesign/
  HANDOFF.md                  this file
  models/<key>.json           one file per station: builds[race][size] = node tree   (46 files)
  data/palettes.json          material slots per race + shared slots + environment colours + shape language
  data/stations.json          per station: id, workshop, recipe, description, race names, size names, look notes
  data/model_costs.json       per build: parts, draw calls after merging, triangles, sprites, max height
  textures/materials/*.png    greyscale detail textures (multiply with slot colour); art/spines/scrolls/data are coloured
  textures/sprites/*.png      every billboard: fx (glow, flame, smoke, spark, dust, bubble, runes, holo panels)
                              and painted props (bottles, tools, lanterns, kelp, coral, clouds, books, weapons...)
  textures/sprite_index.json  sprite key -> PNG file name
  reference/viewer.html       the live 3D reference (three.js); works offline except for loading three.js from cdnjs
  reference/station_models.js the generator source, for exact details or for changing a design and re-exporting
```

Station keys and the game ids are in `data/stations.json`. For example, `saw` → `carpentry.saw_bench`. Shared models: `attune2` (academy) uses the `attune` model, `copydesk` (library) uses `desk`, and `easel2` (gallery) uses `easel`. Each has its own file anyway, with its own id.

## 2. Rules this redesign keeps (from the original brief)

- 1 tile = 1 unit; 1 storey = 1 unit tall. Footprints per size, W × D: 1: 2×1, 2: 2×2, 3: 3×2, 4: 4×2, 5: 4×3 (also in each model file under `footprints`).
- **One machine per placement.** Sizes 1–2 are hand-worked benches. From size 3 each station is a single machine on a raised base that gets longer, more complex and more mechanical. Nothing is repeated in units.
- Heights: every build stays under 1 storey except the bookshelf, which is exactly 1.0, as the brief requires. About 15 builds reach 0.96–0.99, so a 0.95 squash under a ceiling barely changes them. See `max_height` in `data/model_costs.json`.
- Three animation layers, as in the game today: **static**, **spinners** (turn on an axis while worked) and **active** (visible only while worked).
- Rotation by 90° swaps width and depth. Rotate the station root about Y; the model is centred, so nothing else changes.
- Ghost (unbuilt) is a single translucent override material. Hide active parts, sprites, emitters and lights, and stop the spinners.

## 3. Coordinate conventions (read this first)

- Y is up and units are tiles. This matches Godot's right-handed, Y-up system, so positions and quaternions copy straight across.
- The station root sits at the **centre of the footprint, on the floor** (y = 0). The footprint spans x ∈ [−W/2, W/2], z ∈ [−D/2, D/2].
- The **front of every station faces +Z**: fire mouths, the worker side, and the row of input/output goods along the front edge. Back is −Z.
- **Layout of every build:** the root's **first child is the machine group**, already centred in the footprint (it only sits off-centre when the machine is as wide or deep as the footprint). Every **following child is one loose extra**: a crate, sack pile, plank stack, basket, rack, pot cluster, or a dressing prop such as kelp, glowcaps or clouds. These are scattered organically around the machine: turned askew, sometimes stacked on a crate, plank stack or stone stack, often touching the machine, never on a grid. The placement is seeded per station, race and size, so it is identical every time. Keep the extras as part of the station (they are decoration, not the game's input/output crates). If you ever want them toggleable, they are exactly `root.children[1..]`.
- `pos` = local position, `rot` = local quaternion `[x, y, z, w]`, `scale` = local scale. Each is omitted when it is the identity. Apply them in Godot as `Transform3D(Basis(Quaternion(x,y,z,w)).scaled(scale), pos)`. Equivalently, set the node's `quaternion`, `scale` and `position`.

## 4. Model file schema

```jsonc
{
  "key": "kiln", "id": "kiln.kiln", "workshop": "kiln", "workshop_name": "Kilnworks",
  "footprints": {"1": [2,1], "2": [2,2], "3": [3,2], "4": [4,2], "5": [4,3]},
  "builds": { "dwarves": { "1": <node>, ..., "5": <node> }, "aliens": {...}, "kaijin": {...} }
}
```

A `<node>` is a transform plus **at most one** payload, plus optional children:

| field | meaning |
|---|---|
| `pos`, `rot`, `scale` | local transform (see §3) |
| `children` | array of child nodes |
| `spin` | `{axis: "x"|"y"|"z", speed}`: rotate this node about its **local** axis at `speed` rad/s while worked (negative = reverse) |
| `active` | `true`: this node and its subtree are visible only while worked |
| `mesh` + `mat` | a primitive (below) and its material slot name; `mat` can be an array (one per surface, see `log` in §5) |
| `sprite` | a camera-facing billboard (§6) |
| `emitter` | a particle emitter (§7); it has no children in the data |
| `light` | `{color, energy, range}`: a point light, on only while worked |

Nodes with no payload are plain groups (Node3D).

### Mesh descriptors

These follow three.js conventions exactly. Matching them matters, because partial shapes depend on where the angles start.

| type | fields | how it is built (local space) |
|---|---|---|
| `box` | `size:[w,h,d]` | centred on the origin. Godot `BoxMesh(size)` matches. |
| `cyl` | `rt, rb, h, seg, open, ts, tl` | axis = Y, centred (y from −h/2 to h/2). Top radius `rt`, bottom radius `rb` (`rt` = 0 makes a cone). Angle θ runs from `ts` to `ts+tl`, with vertex `x = r·sin θ`, `z = r·cos θ` (θ = 0 points to +Z). Caps unless `open`. `seg` sides. `tl < 2π` is used for half-cylinder vaults (kaijin kiln). |
| `sphere` | `r, ws, hs, ts, tl` | centred. Polar θ from `ts` to `ts+tl`, measured **from +Y** (θ = 0 is the top pole; `ts=0, tl=π/2` is the upper hemisphere; `ts=π/2, tl=π/2` is a bowl). Azimuth φ runs 0..2π: `x = −r·cos φ·sin θ`, `y = r·cos θ`, `z = r·sin φ·sin θ`. Often non-uniformly scaled through `scale` (domes, mounds). |
| `torus` | `R, r, rs, ts, arc` | **lies in the XY plane (axis = Z)**. Godot's TorusMesh lies in XZ, so build your own. Ring angle u from 0 to `arc`, starting at +X and turning toward +Y: centre `(R cos u, R sin u, 0)`; tube angle v 0..2π: `x=(R+r cos v)cos u, y=(R+r cos v) sin u, z=r sin v`. `rs` = tube segments, `ts` = ring segments. Partial arcs (`arc = π`) are the arches and hoods. |
| `lathe` | `pts:[[radius,y],...], seg` | revolve the profile around Y: `x = px·sin φ`, `z = px·cos φ`, φ 0..2π. Profiles are open (bowls, vases, still pots): render both sides, or generate normals and cull nothing. |
| `tube` | `path:[[x,y,z],...], r, rs` | a circle of radius `r` swept along the polyline `path`, which is already sampled. Use parallel-transport frames. Open ends. |
| `slab` | `outline:[[x,z],...], hole, h, bevel` | an **extruded floor shape**: the race shape language (octagon, pentagon, stadium, ellipse, trapezoid, rounded rect). `outline` is the polygon in the XZ plane (the last point repeats the first). It is extruded from y = 0 to y = h. If `bevel` > 0, the true outer edge is the outline offset outward by `bevel` between y = bevel and y = h − bevel, chamfering to the outline at the top and bottom faces. A plain prism of the offset outline is an acceptable simplification. `hole` (or null) is an inner polygon with the **same vertex count and order** as `outline`, so the cap with a hole is a simple quad strip between them, and the hole walls face inward. All slabs are convex, so a fan or `Geometry2D.triangulate_polygon` works for solid caps. |
| `dodeca` | `r` | dodecahedron, centred (coal, ore and rubble lumps). A 6×3 low-poly sphere is a fine stand-in. |
| `octa` | `r` | octahedron, centred (relics, crystals). Often scaled in Y. |
| `plane` | `w, h` | a quad in the **XY plane facing +Z**, centred (falling water). Godot `QuadMesh(size)` matches. Godot's PlaneMesh does not. |

**Winding:** three.js front faces are counter-clockwise. **Godot's are clockwise.** Reverse the triangle order when you port the generators, then test: for every generated triangle `(a,b,c)`, `cross(b−a, c−a)` must point **opposite** the outward normal in Godot. Writing this as an automated self-test in the builder takes 10 lines and saves an afternoon.

## 5. Materials (`data/palettes.json`)

A mesh's `mat` is a **slot name**. Look it up in `races[<race>].slots` first, then in `shared_slots` (goods such as planks, bricks, logs and food look the same for every race). Slot fields:

| field | Godot StandardMaterial3D |
|---|---|
| `c` | `albedo_color` (sRGB hex) |
| `t` | `albedo_texture = textures/materials/<t>.png`. It is greyscale and multiplies `c`, except `art`, `spines`, `scrolls` and `data`, which are coloured and use a white `c`. Use **`uv1_triplanar = true`** with `uv1_scale = Vector3.ONE * den`, so you never need UVs from the data. |
| `den` | texture repeats per unit (default 1.3) |
| `r`, `m` | `roughness`, `metallic` |
| `e` | emissive: `emission_enabled`, `emission = c`, `emission_energy_multiplier = e`. Glowing slots: fire, ember, aether, rune, molten, liquid (some races), crystalm. |
| `o` | transparent: `transparency = ALPHA`, `albedo_color.a = o`, and no depth write for glass. |

Special cases:
- `mat: ["bark","endgrain","endgrain"]` is a **log**: a cylinder with three surfaces in the order side, top cap, bottom cap. `endgrain` uses the `rings` texture, mapped radially across the cap.
- `fx_water` is falling water: unshaded, transparent (alpha ~0.8), `textures/materials/water.png` with its V offset scrolling ~1.6/s, double-sided. It only appears on `active` nodes.
- Ghost: one shared override, e.g. albedo `#a8d6ff`, alpha 0.25, emission `#3a6fa0` × 0.35, no shadow casting.

`races[<race>].environment` gives the background, sky, ground and sun colours plus the floor texture the viewer uses. That's optional, but handy for previewing.

## 6. Sprites (billboards)

`sprite = {tex, w, h, anchor:[ax,ay], blend:"add"|"mix", cutout, opacity, flicker}`

- `tex` is a key; the file is `textures/sprites/<file>` (see `sprite_index.json`; the rule is: drop `#`, then replace anything outside `[A-Za-z0-9_-]` with `_`, after `°`→`deg` and `%`→`pct`). Colour is already baked into each PNG.
- Size in world units: `w × h`. `anchor` is the point of the image placed at the node position: `[0.5,0.5]` = centred (fx), `[0.5,0]` = standing on the spot (props), `[0.5,1]` = hanging from the spot (lanterns, herbs, tools).
- Suggested Godot setup: a `MeshInstance3D` with a `QuadMesh` (size w,h; `center_offset.y = (0.5 − ay)·h`) and a StandardMaterial3D that is **unshaded**, uses `billboard_mode = BILLBOARD_FIXED_Y` for cutout props (they stay upright) and `BILLBOARD_ENABLED` for fx, `billboard_keep_scale = true`, and has the texture.
  - `cutout: true` → `transparency = ALPHA_SCISSOR`, threshold 0.3 (props: bottles, tools, lanterns, kelp...).
  - `blend: "add"` → `blend_mode = ADD`, alpha transparency, no depth write (glows, flames, runes, sparks).
  - otherwise normal alpha blend (smoke, holograms, paper streamers, clouds).
- `flicker` > 0: every frame set `scale.y = 1 + f·(0.12·sin(13t+seed) + 0.08·sin(29t+2·seed))`, `scale.x = 1.5 − 0.5·scale.y`, and alpha = `opacity·(0.85 + 0.15·sin(17t+seed))`. Use any per-sprite seed.
- Sprites are where the cost is: up to 81 per station. Put them all on **one atlas** and batch them (MultiMesh per atlas, or a single billboard shader) once the look is approved.

## 7. Emitters

`emitter = {tex, count, life, vel:[x,y,z], spread, drift, gravity, size:[start,end], opacity, blend}`. Every emitter is active-only (emit while worked).

The viewer's model is: each of `count` particles has an evenly staggered phase; at age `a` (0..life) its position is a random offset in a box of `spread` (half that in Y), plus `vel·a`, plus a random sideways drift of up to `drift·a`, minus `½·gravity·a²` in Y. Its size lerps from `size[0]` to `size[1]`, and its alpha is `opacity·sin(π·a/life)`.

In Godot, `CPUParticles3D` maps well: amount = count, lifetime = life, `emission_shape = BOX` with extents (spread/2, spread/4, spread/2), direction = normalize(vel), initial velocity = |vel|, `spread` angle ≈ atan(drift/|vel|), gravity (0, −gravity, 0), a scale curve from 1 to size[1]/size[0] with scale_amount = size[0], and a colour ramp with alpha 0 → opacity → 0. Draw a quad with a particle-billboard material using `tex`, with ADD or MIX blend.

## 8. Building in Godot: suggested steps

1. **Copy** this folder to `res://station_redesign/`. Load `palettes.json` once; build and cache one material per (race, slot), plus the ghost material.
2. **StationBuilder** (`RefCounted`): `build(key: String, race: String, size: int) -> Node3D`. Walk the node tree recursively, creating `Node3D` / `MeshInstance3D` / sprite quads / `CPUParticles3D` / `OmniLight3D`. Generate meshes with `SurfaceTool` for cyl, sphere, torus, lathe, tube, slab and octa; use `BoxMesh` and `QuadMesh` where they match; and **cache each generated mesh by its JSON descriptor string**, because many repeat. Record three lists on the root: spinners `(node, axis, speed)`, active nodes, and flicker sprites.
3. **Merge static parts** at build time. Every `MeshInstance3D` that isn't under a `spin` or `active` node goes into one `ArrayMesh` surface per material, via `SurfaceTool.append_from(mesh, surface, transform_relative_to_root)`. Keep spinner and active subtrees as separate nodes. Done this way, `data/model_costs.json` → `draw_calls_after_merge` is what you should see: median 10, max 62 per station (from a median of 32 raw parts, max 135).
4. **StationModel** runtime script on the root: a `worked: bool` that shows or hides the active nodes, starts or stops emitters and turns lights on or off; `_process` turns the spinners (`rotate_object_local(axis, speed·delta)`) and animates flicker and water scrolling only while worked; `ghost: bool` applies the override and hides the active parts, sprites, emitters and lights.
5. **Cache built stations** per (key, race, size) as a `PackedScene` (or an in-memory prototype you duplicate), so placing a station is just instancing.
6. **Hook into the game**: where the game currently builds a station's primitive model from its id and size, call the builder with the colony's race. Keep the old model path behind a flag until each workshop has been checked against the viewer. Apply the existing headroom rule (squash Y to 0.95 under a ceiling) and rotation to the station root.
7. **Verify** each station against `reference/viewer.html` with the same race, size and Being worked setting: silhouette, colours, what spins, what lights up. Also check height ≤ the `max_height` in `model_costs.json`, and that nothing leaves the footprint. A quick headless test that builds all 690 and checks node counts and bounds is worth having.

## 9. Shape language per race (the design rule that ties it together)

| race | shapes | materials | dressing (sprites) |
|---|---|---|---|
| Dwarves | octagons, chamfered corners, **stepped stone plinths** with a rune band that lights while worked | warm wood, stone, brick, brass, iron; violet runes, orange fire | glowcaps, crystals, iron lanterns, hanging tools, rune plaques |
| Aliens | **circles, ellipses, stadium shapes**, soft rounded edges, **hover pads** with a glowing rim | hull-white panels, graphite, safety orange, teal; plasma blue, nanite green, holo cyan | clouds, beacon lamps, hazard signs, data pads, holo panels |
| Kaijin | **pentagons and trapezoids**, a black-lacquer lip on every tier, red posts, torii frames, pagoda roofs | red and black lacquer, bronze, coral brick, pearl, shell | kelp, coral, shells, paper lanterns, paper streamers, talismans, bubbles in place of smoke |

New races later: add a palette, plus versions of the shared parts (bench, raised base, furnace, vessel, frame, wheel, lamp post, ground dressing). Those helpers are the `bench`, `base`, `furnace`, `vessel`, `frame`, `wheelR`, `lampPost` and `dress` functions in `reference/station_models.js`. Re-export by running the viewer's builders, as the export script did.

## 10. Known limits

- Sprites always face the camera, so tall upright props lean with a steep camera. `BILLBOARD_FIXED_Y` fixes this for the cutout props.
- About 15 builds sit at 0.96–0.99 tall (roof tips, kasagi beams, a few frames). They are still under one storey.
- The design text in `data/stations.json` is short for some stations. The models carry the detail.
- About 1% of loose extras (18 of 2,041) found no room on the smallest footprints and were left out of those builds. The machine always takes priority.
- Change log for this export: the machine in every build is now centred, and its goods and dressing are scattered organically around it instead of in an even row along the front (see §3). The kaijin observatory ("Moon tower") no longer has a roof over the telescope. It now stands on an open deck with a torii gate and a round moon gate behind it, so nothing blocks the sky.
