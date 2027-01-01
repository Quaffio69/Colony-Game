# Look and rendering

The Dwarf Render kit integration (pixel art, glyph ids, ASCII zoom), the graphics window, the camera, water rendering and waterfalls. Read before touching anything visual.

## The two sides' looks (see `bible.md`)

Everything a colony owns is drawn in its race's style (`Faction.Race`, 0 dwarves, 1 aliens); the world is shared.
- **Colonists (`ColonistView`):** drawn as their portraits (people.md, Faces), simply: per race an instanced tinted body
  in the person's clothes colour (the one its portrait wears: dwarves a tunic over a squat body in one of three builds, `DwarfBody`, drawn by build and stage of dress; aliens an egg-shaped
  flight-suit chest over rounded hips, shoulder pads; kaijin a long robe and high collar), a fixed-material part with a
  skin channel (dwarves: a big bare cartoon head, `DwarfHeadK` over its modelled size, with ears, a big nose and big eyes
  (white, pupil), drawn on its own; its belt and rune brooch come with its clothes; aliens: belt and belt light, slender neck, domed cranium and
  small chin; kaijin: lacquered sash, neck, the broad flat axolotl head and its smile), and the face's features, each a
  layer put in its own colour from the face (`Looks`, made once per genes, look and age): dwarves' hair by the
  portrait's style (crop, long, crest, topknot, side braids, buns, crown braid, mane; bald none), beard by style scaled
  by its length and width genes, moustache (drooping or waxed out) and a fur collar; aliens' eyes by shape (almond,
  wraparound, round, narrow, small, three) in their eye colour with a glint, antennae (skin stalks, tips glowing in the
  glow colour), crest ridge or bumps, crest stone, filaments or frill, ear fins; kaijin gills by shape and length in
  their colour, eyes (beady, sleepy, big) in their colour, a pearl or a row of studs/beads in their metal. A lost arm
  or leg is not drawn. An empty layer is hidden, so the many style layers cost no draws (300 colonists at 1440p: 698
  draws at 6 tiles, was 731). Arms and legs are their own layers (two puts a person, pivoting at `Shoulder`/`Hip`):
  dwarves' and kaijin's sleeves (tinted) with hands in the skin, boots or webbed feet; aliens' under-suit arms and legs.
  Feet at the origin, about `BodyHeight` tall, facing +x. `--figures-demo[=N]` lines N bare colonists up facing the
  camera (`--race=N`; `--inspect` beside the first's portrait; prints each face in words).
- **Colonist part sprites (`PartSprites`):** each rigid part (body with its fixed part, beard or hair by style, gills, arm, boot or leg, load,
  and every piece of gear) is drawn as an octahedral impostor: a 12x12 atlas of views over the whole sphere round the
  part's +Y, baked lazily (the first time a part is drawn, one part a frame, in three own-world orthographic renders:
  colour with tinted and skin surfaces white, view normal plus tint/skin/glow mask, depth; a skin surface is a
  `PartSprites.Skin` material, drawn in the instance's custom-data colour, so one bake serves every face) and cached in
  `user://cache/part_<name>_<hash>.png` (+ `_d.png`; the hash covers the meshes, their looks, the shader and layout;
  stale bakes of a name are deleted). Cells are 16-160 px by the part's size (`Density` 72 px a unit, matching the art
  pixels at about 7.5x). At runtime each part is a quad at the part's transform: the cell nearest the camera's
  direction in the part's frame, faced to the camera and rolled so the part's up stays up, writing per-pixel depth (parts
  cross each other and the world correctly) and the baked normal (toon light as the model). So the animation is the
  models' (the same transforms per part), every pose and turn is drawn, and a colonist costs ~8 quads instead of
  ~6.5k triangles. Until a bake is ready (and with `--part-models`, and headless) the models draw. At 1440p with 300
  colonists: 2.0M → 0.12M prims, world GPU 1.50 → 1.27 ms (6 tiles), 2.60 → 2.34 ms (40 tiles); the atlases add about
  70 MB VRAM.
- **Gear (`GearLooks`):** what a colonist wears and holds shows: `GearLooks.Model(item)` gives each weapon, shield and
  suit of armour its model (own models for sword, spear, war axe, bow, the two shields, padded jerkin, plate and power
  armour; any other gear a plain shape per slot tinted by its item), and the view keeps a layer (and a sprite) per item
  type, made the first time someone wears it: the weapon in the right hand, the shield on the left forearm, armour over
  the body. A new look is a `case` in `GearLooks.Build` (frames: weapons with the grip at the origin along +Y; shields
  a disc round +Y facing −Y; armour centred on the body). Relics draw as their base item for now. `--gear-demo` lines
  up every kit (`--gear-live` lets them walk about).
- **Colonist motion:** each person keeps a `Pose`: the step it was on at the last two ticks, drawn between them by the
  share of the tick elapsed (a tick behind the sim, so smooth at any frame rate; paused, it stands). It turns
  (smoothly) to face its step, else its work, else its foe; idles look about. A climb or drop of a level with no stair at
  either end is a hop (`Curve`: crouch, spring past the edge, land with a squash; down: walk to the edge, hop off); onto
  or off a stair it walks up the steps; machines roll. Walking bobs, leans, swings arms against legs (dwarves waddle);
  carrying holds the load out in front; work swings the right arm (weapon in the right hand, shield on the left
  forearm); asleep it lies on its back, struck down on its side. `FeetOf` gives the selection ring and follow camera
  the drawn place. Folk (`FolkView`) turn smoothly toward their way (`Face`) and hop a level too; crews face their machine. Machines are built per race: the aliens' rigs recolour as they are built (`AlienTone`: warm metals and
  wood to hull white and cool greys, dark stays dark; `AlienGlow`: fire to signal cyan); a colony switching side
  rebuilds its machine rigs.
- **Folk (`FolkView`):** one mesh holds a homunculus (tier-coloured pot belly, clay head, ember eyes) and a pip
  (tier-coloured bean body, one big eye, feet, an antenna whose bulb glows in the tier colour). Each surface's shader
  material says its shape and colouring (tier colour, fixed tint, glowing tint, glowing tier colour); the figure's race
  rides in `INSTANCE_CUSTOM.w` and the other shape's vertices collapse to nothing, so a mixed crowd is still one draw.
  **Drawn as billboarded sprites (`FolkSprites`)**, baked from that mesh the first time the game runs and cached in
  `user://cache/folk_sprites_<hash>.png` (+ `_n.png`; the hash covers the mesh, its looks, the bake shader and the layout,
  so changing the model re-bakes and old bakes are deleted; nothing goes in the repo). Two 1024x640 atlases of 64 px
  cells: a column per 16th of a turn (the camera's bearing round the figure less its facing), a row per race and view
  height (12°, 30°, 48°, 66°, 84°; the nearest is drawn). Colour: albedo with the tier-coloured parts white, alpha the
  coverage; data: the view-space normal (RG) and a mask (B: tier-coloured, glowing). Both come from one orthographic
  render in an own-world SubViewport: for an ortho view, turning and tilting the model is the same as moving the camera,
  so each cell is the model posed and the camera's space is that cell's view space (the baked normal lights the sprite
  as the model would be lit, toon bands included; glyph group `Creature`). At runtime one 6-vertex quad per figure faces
  the camera; each vertex slides along the line of sight (same place on screen) to where the upright figure would be,
  the part over the feet standing straight up, the part under them lying on the ground in front, so it neither sinks
  into floors nor leans into the wall behind, and walls in front hide it by plain depth. The instance transform is the feet
  alone (MODEL_MATRIX includes it), and the feet are found back from each vertex by its UV; size rides in `COLOR.a`,
  facing in the fraction of `INSTANCE_CUSTOM.w`. In an orthographic view the way to the camera is
  `INV_VIEW_MATRIX[2]` (not `-CAMERA_DIRECTION_WORLD`, which points the other way and turned the quads edge-on). The bob
  and sway are the models'. Turning steps by 16ths. The view builds a new MultiMesh for the sprites. `--folk-models` keeps
  the models (the sprites draw from about the third frame; the models stand in till then and in headless runs). At 1440p
  with 800 figures on screen: 2.3M → 0.5M prims, world GPU 2.9 → 2.6 ms at 25 tiles (CPU unchanged, the buffer is the
  same 20 floats).
- **Stations (`RoomView`, `scripts/Stations/`):** the station redesign (`docs/design/station-redesign/HANDOFF.md`, its
  three.js viewer and generator in `reference/`): every production and monument station has its own model per race
  (dwarves, aliens, kaijin) and size, 690 builds, shipped as engine-neutral node trees in `data/stations/models/*.json`
  with the race palettes (`palettes.json`), greyscale detail textures and painted sprites, all embedded in the game
  assembly (`ColonyGame.csproj`, so Godot imports none of it and export can't miss it). `StationData` parses them;
  `StationBuilder` turns a tree into a `Proto` shared by every placed copy. To keep draw calls down, a slot's colour,
  detail-texture layer, repeats, roughness, metal and glow ride on the vertices (`COLOR`, `CUSTOM0/1`), so one shader
  (`station.gdshader`, triplanar detail from a `Texture2DArray`) draws all of a station's opaque parts in one call and
  `station_clear` its glass and liquids in another; parts that spin while worked keep a mesh of their own, and what
  shows only while worked (fire, runes, water) is merged per spinner into one more. Props and fx are billboards
  expanded in `station_sprite_*` (cut-out props stand upright, fx face the camera, particles animate from `TIME`; one
  atlas built at load), lights are point lights on only while worked. Median ~6 draw calls a station. The `_dr` variants
  (Dwarf Render look) are toon-lit and put the prop glyph group in roughness; `StationBuilder.Refresh` picks the
  variant per scene. Fronts face +Z (the worker side, toward the default camera). Lanterns, input and output crates
  (by race) and tool racks (by race *and* the room's workshop: saws in a carpentry, tongs in a forge, arms in a war
  hall) are authored in the same terms in code (`StationKit`, a port of the generator's kit; `AuxModels`). A station
  with no model of its own draws as the race's bench. `--stations-check` builds every model and checks footprints
  and heights. A station under a ceiling (a roof, an upper floor or rock over any of its cells: `RoomView.Ceiled`)
  whose model stands taller than `Headroom` (0.95) is squashed to fit; the view redraws when roofs and floors change
  (at most once a second). Bookshelves are a level tall.
- **What colonies build with (`EdgeView`, `CoverView`, `Stations/BuildingModels.cs`):** walls, doors, windows, wall
  posts, floors, stairs and roof trims are station-kit node trees built into the station materials (each view its own
  `StationBuilder.Set`, sliced at its own height; MultiMesh per piece, material and look). The material shows as itself
  for everyone (logs, rubble, planks, cut stone, brick; plank, flagstone and tiled floors: the `b_` slots); the race that
  built it (`BuilderLook`: the civilization's site the column is in, else the nearest colony's landing) dresses it in
  its palette and shape language. Dwarves: stepped stone footings with a lit rune band, chamfered copings on dentils,
  octagonal corner pillars with glowing rune reliefs, iron-strapped doors, leaded diamond panes, octagon-and-dot
  flagstones, brass-studded boards and stair nosings, rune-stone finials. Aliens: graphite skirting with a glowing rim,
  a teal band, round hull-white rails with orange collars, pylons with a lit ring and a beacon, hatch doors with orange
  chevrons, slit windows with lit sills, rounded pavers and tiles, teal floor inlays, glowing stair nosings, antenna
  finials. Kaijin: stone footings with a black-lacquer lip, black tie beams, little tiled copings, red-banded posts with
  bronze caps, torii-framed paper doors, red kumiko lattice windows under hoods, river-stone floors, scale tiles,
  black-edged boards, upturned eave horns, pearl finials. A post where a wall runs straight on is a plainer joint; the
  full pillar stands at corners and ends. Roofs keep their height field and colour, laid in the race's way
  (`roof_pattern.gdshaderinc` `style`: dwarves banded every fourth course, aliens smooth panels with lit seams, kaijin
  straight columns of round tiles), with eave boards, corner ornaments and finials at the ends of each ridge instanced
  round them (`CoverView.RoofTrims`). `--house-demo=materials` shows them all; `--stations-check` builds every piece.
  **Added storeys (world.md):** a roof beside an upper storey (`CoverView.Abuts`: the unroofed cell beside it has a deck
  or stair over it) leans against that storey's wall instead of sloping down to it: that side is no edge for the
  roof's distance flood, its vertices there rise no higher than `LeanToTop` (1.25 x the pitch), and it gets no eave
  board, corner ornament or finial. **Dormers** (`DrawDormers`): a timber-framed box with a glazed, mullioned window
  under a gabled cap of the roof's colour, set into the slope on the cell's outer half, facing the side whose neighbour
  is least far in from the roof's edge (none on a ridge cell); sliced with the roof. **Jetties** (`DrawJetties`, for
  decks `DeckSupport.JutsOut` names): two joists under each jutting cell running out, ends showing; a bressummer along
  the jetty's outer edge; and over the wall below, a corbel and a brace up under each joist. Redrawn with the covers,
  and when dormers or walls change. `--house-demo=storeys` shows all three.
- **Furniture (`HomeView`):** primitive shapes with a palette per race: wood, stone, brass and firelight; or hull-white
  composite, graphite, safety-orange and teal fittings. Both views redraw when a colony changes side.
- **Items on the ground (`ItemSprites`, fed by `ItemView`):** no 3D pile models any more (kept in
  `recycle/ItemPileModels.cs.txt`, with the old card art `recycle/ItemArt.cs.txt`): each pile is its good's simple ASCII
  sprite (ui.md, item art) standing upright on its tile, one for a quarter-full pile up to four for a full one (smaller,
  spread over the tile, jittered by cell; 0.62 tile for one down to 0.42 for four, so a pile keeps inside its tile), one per filled shelf on a rack; store-yard goods the same. Drawn crisp in 2D
  over the 3D picture (CanvasLayer -99) from two mipmapped atlases (`UI.ItemAtlas`: every good's still detailed icon at
  192 px and simple sprite at 96 px, rendered once in SubViewports on first use) in one MultiMesh, sorted far to near,
  centred between the foot and its top as the camera sees them (so in the map view they sit on the tile). The shader
  blends simple into detailed by the renderer's ASCII amount when zoomed in (the same rate the world turns to glyphs),
  gives shrunk strokes back their weight (alpha by texels per pixel), lays a body under the glyphs (the art blurred from
  a coarser mip, darkened and tinted: the gaps between characters filled, so the ground doesn't show through), rims it
  with a dark pixel so it reads on any
  ground, and depth-tests each pixel against the ids image (linear depth per art texel; the present pass's
  screen-to-texel mapping, `DwarfRenderer.SubTexel`): walls, roofs, rack tops and hills in front hide them.
  `DwarfRenderer.KeepIds` keeps the ids pass running with no ASCII showing while there are items. Hidden above the view
  level, in the all-symbols far view and under 3 px. The classic renderer has no ids image: sprites draw unoccluded.
- **Crops (`FloraView`):** a crop on an alien colony's farm plot is drawn as the aliens' own (`AlienCrops`, a second
  set of meshes; wild plants stay shared): quillgrass for wheat (curling stalks with bead tips, tinted teal ripening to
  violet), spiceleaf for herbs (ember-red leaf rosettes round a gold bud), lumen moss for glowcaps (glowing violet beads
  on a dark mound), silkreed for flax (twisting pale stalks, white tufts), sugarpod vines for berry bushes (a squat
  bulb, arching tendrils, glowing amber pods). Regions rebuild when a colony changes side.
- **UI:** the Hearth theme suits the dwarves, the Orbit theme (hull white, signal cyan) the aliens; switching side in
  the main menu (dev mode) switches to it. `--race=N` starts the first colony as a side (screenshots).

## Look (Dwarf Render kit, `game/addons/dwarf_render`)

- **What:** a port of the user's Three.js diorama (`reference/voxel-diorama.html` is the answer key): the 3D world is drawn
  into a low-res SubViewport sharing our World3D (art; the glyph ids come from the same render, see **Ids** below), post-processed (outlines, grade, palette LUT (each colour palette gets three purples on top, `PaletteLut.Royal`, so nobles' and councillors' robes read as purple; none of its own anchors is near), ordered
  dither, foliage-aware silhouettes) and presented full-screen on CanvasLayer -100 under the UI; the main viewport's 3D is
  off. Zoomed right in, art pixels dissolve into glyphs; far out (all symbols past ~450 tiles) the view becomes DF-style
  object symbols with colonists always ☺ (`AsciiMarker`). F10 tunes everything (presets, Save to
  `user://dwarf_render_settings.tres`). Appearance F2 "Pixel-art renderer" (`GlyphOptions.PixelArt`) switches to the classic
  look by rebuilding the scene on the same world (`Main.ReloadView`); `--classic-render` forces classic. Needs Forward+ and
  `screen_space_roughness_limiter` off (project.godot): every kit material writes its **glyph group** id into ROUGHNESS.
- **Integration (`MainRender.cs`, `GameLooks.cs`):** kept our greedy `SectionMesher` and slicing (the kit's own mesher,
  rounding, AO and sky light are unused): `WorldView` adds UV.x = tile type; `terrain_dr`/`cap_dr` (`tiles_dr.gdshaderinc`)
  do the kit's toon bands, block-texture atlas (kit block ids = `TileType` values, `GameLooks.RegisterBlocks`) and glyph id.
  `GameLooks.Shader(path)` picks a `*_dr.gdshader` variant when styled (terrain, cap, water and water cap: opaque, as
  the post pass only sees opaque surfaces; flora, roofs); `GameLooks.Styled(m)` / `DwarfMaterials.RegisterTerrain` feed
  them the atlas and lighting values. Trees and bushes are the kit's `TreeBuilder` meshes (canopy + bark in one mesh for
  our MultiMeshes; the kit's foliage/object shaders gained a `cut_height` slice). Every other view keeps making plain
  `StandardMaterial3D`s: `GameLooks.Watch` converts opaque lit ones to `DwarfMaterials.CreateObject` with a glyph group by
  owning view (colonists Dwarf, ItemView Item, HomeView furniture, Edge/Cover construction...) as
  nodes are added plus a 1 s sweep (skipping subtrees in group `GameLooks.SweepSkip`: terrain near/far roots, water surfaces, flora; walking them was a ~90 ms hitch every second at 2048; `--stutter-log` prints frames over 50 ms with sim, sweep and GC); transparent/unshaded overlays are left alone and draw after the post quad
  (`RenderPriorityMin`), so cursors, designations, ghosts and health bars stay visible, depth-tested. Label3Ds are taken out
  of the 3D render and drawn crisp in 2D by `ScreenTags` (layer 1); colonists talking are drawn the same way, as small
  icons over both heads (`UI.TalkIcons`, from the tones in `Talk.Log` and `ColonistView.HeadOf`; the nearest 40, under
  the windows), and the hovered hall's "x/x folk" pill (`UI.HallTag`). The rig's pivot rides the visible ground (`Main.VisibleGround`): a sky island drawn over the column carries
  it (else orbiting swung round the land far below), and over the channels between islands it keeps its height while up
  there (`NearIsland`). The renderer zooms about the rig pivot
  (`FocusOverride`). **Stable pixels:** the render scale (world units per art pixel) moves in steps of `ZoomStep` (1.4x zoom; steps only make pixels bigger than asked, never smaller, and the target shrinks when oversized: pixel size 1 once rendered 4x the screen;
  a step holds until passed or 1.15 steps away); in iso only (perspective zoom really moves the camera), between steps the present pass scales the finished picture and the art target is sized for the
  step's smallest pixels, so zooming neither resamples nor resizes every frame. The snap grid is anchored at a world point
  (re-anchored at the pivot on a turn or scale change, keeping its whole-texel count, so dither doesn't jump). The ids pass
  writes a hash of the world tile under each pixel (B channel); symbol variants, the dissolve order and water ripples use
  it, so a tile keeps its symbol through turns and zooms (a 0.25° turn used to change ~80% of pixels near the pivot, now
  ~22%). `OrbitStep` (default smooth) snaps the rig's shown yaw/pitch, camera included, so picking matches. Past the map view's start the turn snaps to quarter turns and the camera glides to each (`UpdateShownYaw`; blending towards the nearest quarter jolted up to 45° at 45° boundaries; `--orbit-check` measures the worst frame). **Map view:** past `TopDownZoom` (0.15; eased in from twice that distance) the rig looks straight down with its turn eased to the nearest 90° (quarter turns only; the camera is aimed by rotation, LookAt fails straight down), so far out the pixel grid lines up with the tiles. **Zoomed in:**
  pixels grow from `PixelGrowStart` by `PixelGrowth` of the zoom up to `MaxPixelSize`, separately from the glyph fade
  (`ZoomInStart`/`ZoomInLength`); the rig zooms in to 1.25 tiles (`CameraRig.MinDistance`, was 4). The game's defaults
  (`MainRender.GameDefaults`) let pixels grow at half the zoom's pace (`PixelGrowth` 0.5) and start the glyphs at 12x
  (`ZoomInStart`, over `ZoomInLength` 3x): close up (to about 7.5x, 6 tiles) the pixel art stays crisp and small, the
  glyphs fade in from 12x and cover everything by 36x (1.25 tiles). A saved look keeps its own values. `--yaw=` sets the bench view's
  turn (compare frames). The sun faces
  away from the default view (yaw 215) so we see lit faces (toon shade bands are dark). Render layers 19-20 are the kit's.
- **Graphics window (F10, `UI.GraphicsWindow`):** every `DwarfRenderSettings` [Export] by group, built by reflection in
  Glyph controls (`GlyphSlider`, `GlyphCycler`, switches, colour pickers) with the diorama's labels/formats; presets,
  Save (`Main.SaveLook` -> `user://dwarf_render_settings.tres`, loaded with every world), Revert, Defaults
  (`Main.GameDefaults`: the diorama's values, zoom 1x = 45 tiles); a live readout (zoom, ASCII %, art size, pixel size, fps). The kit's
  own F10 panel is off (`CreateTuningPanel = false`). Settings the port added from the diorama: sun angle / warmth /
  ambient / shadows / day-night (`DwarfRenderer.UpdateLighting`, the diorama's updateSun; `TimeOfDay` from the game clock),
  orthographic (iso) camera (`CameraRig.Orthographic`: same framing from far back: `OrthoBack` = half-height · cot pitch + (ceiling - pivot) / sin pitch, so terrain up to the world top or the view cut never crosses the near plane; Far follows), shadow map size, profiler
  (`UI.ProfilerPanel`: fps, worst frame, sim, world GPU, draws, prims, memory, zoom/ASCII; `--profiler`). Zoom is
  `ReferenceDistance / rig distance` (`ZoomOverride`); the rig eases zoom so ASCII transitions glide.
- **Glyph ids:** Godot 4.7 stores roughness as is (or 1 - r for dynamic objects): ids decode as `round(a * 127)`, groups
  0..63 only (`GlyphAtlas.MaxGroup`). The kit first assumed the older 7-bit packing and read every id doubled (grass drew
  farm symbols). `--id-probe` on the kit demo prints the decoded ids. **Ids (`IdsEffect`):** a compositor effect on the
  art camera (after the opaque pass) reads the art render's own depth and normal-roughness buffers with a compute shader and
  writes the ids image (id, linear depth, tile hash) the present shader reads. It replaced a second SubViewport that
  rendered the whole scene again whenever any ASCII showed (every draw call twice: the prim jump at the ASCII onset), and
  that pass also redrew the sun's four shadow cascades. Raw buffer roughness is r·127/255 (1 - that for dynamic objects),
  so ids are `round(w·255)`; view positions come from the camera's near/far/size (Godot's projection with reversed,
  [0, 1] depth). `--ids-check` renders both and diffs them (ids and sky identical, depth within 0.1%, tile hash differs only
  on tile edges); `--ids-viewport` uses the old pass; the sun sits on layer 18, hidden from it (`IdsSkipSun`). **Symbols (`GameLooks.RegisterSymbols`):** DF
  world-map style: grassland ", broadleaf ♣, conifers ♠ ↑, mountains ▲ (surface stone), cut rock ▓ (the cap uses
  `dr_cap_group`), water ≈ ~, sand ░, stairs < > X, beds/tables Θ Π ╥, walls #; the
  UI's bitmap glyphs are imported into the kit font. No dither on the sky (a dot grid in the far view).
- **Cost:** kit trees are ~1k triangles (no leaf cards unless that technique is on at load); full detail only below 0.34 tiles per art pixel (off above 0.42; `MainRender`: in iso the range offset otherwise made all 130k trees full detail and shadowed, 570M triangles) and within 200 (measured from the pivot: `FloraView.RangeOffset` adds the iso camera's extra distance)
  tiles, and `FloraView.Detail` drops to the distant markers once the far view is mostly symbols. **Tree LOD:** each kit
  tree mesh carries a coarse level (`TreeBuilder.Build(lodEdge:)`: 20-face blobs, 4-sided cones and trunk, no branches or
  leaf cards; one vertex buffer, two index lists) that Godot picks per MultiMesh, in view and shadows. It ends up drawn at
  every zoom and looks the same even right in (dithered shell, spherical normals): iso 7 tiles 23.8M -> 0.58M prims.
  `--tree-lod=0` turns it off. **Distant markers** are one silhouette per tree kind (`FloraView.FarTrees`: 30-70
  triangles of uncapped cones and low-ring blobs at the kit tree's size and shape: oak's broad crown, birch's oval on a
  white stem, stacked cones, the willow's curtain, palm fronds, acacia umbrella...; dimmed in the styled look to meet the
  shaded kit trees; +4% prims over the old one-for-all spindle at 110 tiles; `--far-trees` shows them up close). Tree
  shadows: full trees below 0.2 t/px, then the opaque markers' over the
  same range (`FloraView.ShadowProxies`, a shadows-only marker MultiMesh per region and kind: each cascade redraws every caster, and
  the foliage's dithered cut-outs are dear per pixel there), none with the markers (`TreeShadows`). Before this, trees were
  ~90% of the prims at every zoom. **Coarsest trees** (`FloraView.Coarsest`, from 0.1 t/px: a tile 10 art pixels or
  fewer): `TreeBuilder` level 2 (8-face blobs scaled 1.25 to keep the canopy's volume, 3-sided cones and trunk) swapped into
  the tree MultiMeshes by zoom, since in iso Godot's own LOD picks the coarsest level it has at any zoom. Godot's primitive
  counter undercounts MultiMeshes: at 1440p, pitch -20, 90 tiles there were 25k full trees in range (`--tree-count`).
  **Opaque core:** the canopy's inner core is its own surface (`foliage_core.gdshader`, `DwarfMaterials.FoliageCore`: back
  faces culled, no discard, the cut flattens it onto the cut plane in the vertex shader) so it takes early depth tests;
  the shell keeps the dithered discard (`foliage.gdshaderinc` holds both). Measured and dropped: hard shadow filtering,
  unshaded foliage, near-to-far instance order (none changed the GPU time). At 1440p (2560x1440, RTX 3070, vsync off)
  every zoom at pitch -20 and -35 now runs at most 5.7 ms (90-105 tiles at -20); before this pass, 60-90 tiles took
  8-11 ms (trees) and 150 tiles 9.6 ms (8.3k draws, see **far shadows** in performance.md). Perspective still peaks at
  ~8 ms at 90 tiles. Measure at the player's resolution: `--resolution 2560x1440` before `--`.
- Not ported yet: per-vertex AO / cave sky light and edge rounding (would need mesher changes), tree variants per species.


- **Camera:** the rig's pivot follows the visible ground (highest solid tile at or below the view level), so
  zoom stays relative to what's on screen when levels are peeled away. It zooms out to the whole map on any size
  (`CameraRig.WorldSpan`, set from the world's longest side: `MaxDistance` = max(900, 0.72 x span + 64), where the
  view's height covers the map), and the camera's far plane reaches the whole map from any zoom (`Reach`).
- **The sky (sky islands, `world.md`):** a world with them opens with the view cut `WorldView.SkyCut` (36) levels under
  the islands' mean top (just under their undersides): a colony lands on the land beneath; raise the level to look up
  there. Cloud is near white (its rim and isthmuses cloud to the top, so the islands read as cloud from above), glyphs
  `~ o O`. The island plants of each flora region are a node of their own, hidden (shadows too) while the view is cut
  below them (`FloraView.SkyShown`): the shader cut alone left every island tree drawn over the land, twice the frame
  time. **Unvisited islands** are drawn as plain cloud (`Veil`): sections mesh from `TileBox.CaptureDrawn` (the island
  as cloud, what stands on it as air), the cut surface and the far view likewise (`FarMesher.UnderIsland`: cloud at the
  island's own top; trees over an island never count as the land's woods), and the views skip what stands on one:
  plants, civilization buildings and hamlets (`HomeView`), floors and roofs, folk, champions, goods, relic glows, map
  markers, site names and borders; picks pass through to the cloud and the hover card says "Cloud". When one is found
  (`VoxelWorld.IslandFound`) the world view forces its sections to remesh (nothing in their chunks changed), with the far
  blocks and the cut surface over it, and the flora regions over it rebuild; the rest follow `Veil.Revision`. Dev mode's
  Reveal everything (`VoxelWorld.ShowAll`, see ui.md) lifts the veil and the caverns' fog for drawing only, the same way.
- **The fog of war (`world.md`, `WorldViewFog.cs`):** unexplored land is an old map: a board of `TileInfo.Fog` drawn as
  yellowed parchment with giant symbols in faded ink, as if the furthest zoom's ASCII had been inked where it stood: one per
  `FogGlyph` tiles (what an art pixel covers at `CameraRig.MaxDistance`, a power of two from 8: 8 at 2048, 32 at 12288).
  `terrain_dr`/`cap_dr` call `dr_fog` (tiles_dr.gdshaderinc) for tile 60: the symbol's block code from `fog_tex` (R8,
  one texel per 8x8 columns, `FogOfWar.Paint`), its glyph from the kit's atlas (`fog_glyphs`, object rows, a variant per
  symbol, `textureGrad` so far symbols blend instead of shimmering). A hint draws its ground's symbol in an
  ink tinted by that ground's palette colour (grass `"`, sea `≈`, woods `♣`, mountain `▲`); unknown land draws the fog group (45,
  `~ . ░ :`) fainter, in plain brown ink. The paper is still (no drift: a map), blotched and stained by world-space noise,
  browned near explored land; the board's sides are plain and shaded, its steps over land come every `FogOfWar.Contour`
  (4) levels so their outlines read as contour lines. Under all of it lies the land's shape as the loading screen
  charted it (`fog_chart`, RG8 with mipmaps: sea, fresh water; `FogOfWar.Chart`, made once by `WorldView.ChartTexture`):
  the sea a blue wash (a tint over the yellow paper turns olive) with ripple lines off the coast (isolines of the chart at
  coarser mips), the coast a firm ink line, rivers and lakes in watery ink; the plain pattern stays off the water. Lines
  are at least a pixel and about a tile wide; their screen gradient comes from samples a pixel away (`fog_chart_at`),
  since `dr_fog` runs in per-tile branches where `fwidth` is not to be trusted. It takes the hour's light from the renderer's sun
  (`DwarfRenderer.Daylight`/`Dusk`, pushed by `WorldView.FogLight` as `fog_day`/`fog_dusk`): warm by day, amber at dusk,
  blue-grey and dim by moonlight (mostly emission, so it is coloured, not just darkened). It writes the
  same glyph group to ROUGHNESS, so the screen ASCII at the furthest zoom shows the same symbols. Cells newly explored
  remesh their chunk columns and the ring round them; the texture repaints at most 4 times a second (`Veil.Revision`
  moves with it). Classic render: the board is plain parchment. `--no-fog` draws without it; the title world and test
  worlds have none. It saves some drawing (at 4096 by the landing: 140 MB of process memory, 46 MB of video memory,
  half the triangles close in), not the sim's memory: the world is all still there.
  **Weather** (`WeatherView`): clouds built exactly as an unvisited island is drawn (cloud tiles through
  `FarMesher.Build` at one tile a cell, the terrain material, puffs and a lumpy underside), so only movement tells them
  apart. Each lives 4000-9000 ticks: it gathers through four sizes of the same shape, drifts on the prevailing wind
  (`Landform.WindX/Y`, a tile a second at most), thins away and forms again somewhere else, placed so its whole drift
  stays over the map; they keep the game's time (still while paused), cast no shadow, and the terrain material's cut
  hides them with the islands. **Vines** (`CoverView.VineMesh`) are one mesh per chunk they hang through, each column of
  vine cells drawn as one plant: a single wandering strand or two or three twisting loosely round each other, meandering
  in long curves, leafy all the way up, the curves following the level so a vine runs on unbroken from chunk to chunk;
  hidden over the view level. The section mesher draws no steps in a vine cell (it is climbed like a stair, never drawn
  as one). Stair cells per chunk are rescanned only when that chunk changes. **The far view** samples the islands as a
  layer of their own
  (`FarMesher.Sample`'s sky arrays: a column under an island gives its top to the sky layer and the land beneath it to
  the ground layer), built with sides of cloud down to each cell's underside (`Build`'s `floors`), so islands float over
  the land seen through the gaps instead of standing on pillars a hundred levels tall.
- **Building reveal (`BuildingReveal`, `shaders/reveal.gdshaderinc`):** pointing at a building (else selecting a room)
  opens it: everything over the storey the cursor is on rises apart (0.6 of a level per storey up, an exploded view)
  and dissolves in a 4x4 ordered dither over 0.28 s, and settles back the same way. The storey is a room's cells on
  the cursor's level with what walls shut in with them there, or (unzoned) the cells walls shut in
  (`Colony.Core.World.Enclosure.Fill`, up to 600). A room may span levels (a civilization's building with its upper
  floors and the hall dug under it), and on sloping ground one level is the high side's ground floor and the low
  side's upper floor, so a storey is a level: pointing at the low side's wall opens the low floor, wherever the ground
  rises round it (a room selected opens at its lowest level). The box spans its footprint and every storey
  stacked on it, from the top of the storey up. The box and progress are global shader parameters (`reveal_lo_a`,
  `reveal_hi_a`, `reveal_a` and a `_b` slot for the building left settling back; declared in `project.godot`
  `[shader_globals]`), read by the flora, roof and kit toon-object shaders (both looks). Things are tested by their
  anchor, never per fragment, so a wall or table goes whole: instances and nodes by their origin (on their storey's
  floor), roofs by the cell they cover (`CoverView` puts its level in UV.x and its centre in UV2). The slots' amounts
  add up, so moving between storeys of one building keeps the roof away. Not lifted: terrain (a mountain stays put),
  and in the classic look the plain StandardMaterial models (colonists). The hover ray passes through lifted cells
  (`VoxelRaycast.Cast(passes:)`, `BuildingReveal.Hides`), so pointing reaches only the storey it first enters (the top
  one from above): **Alt+wheel** steps the open building a storey down or up (`BuildingReveal.Step`: the same room on
  the next level, the ground floor and the halls dug under it, and everything walls shut in straight over or under, all of it one storey (a cloister's corner towers or a gatehouse and great hall open together); tower
  rooms over the roof too), and a storey stepped to stays open while the cursor is over that building (`_pin`, the
  footprint of its lowest storey). The hover card hints "Alt+wheel: storey N/M"; `--reveal-step=N` steps on opening (dev).
  A folk hall opens only where a floor stands straight over another (`BuildingReveal.Opens`): halls are little houses side by
  side, so one spread over terraces is one storey (its lowest terrace no longer lifts the others off).
- **Personal space (`Crowd`):** the sim lets several share a cell, but nobody is drawn standing or walking through
  another: `ColonistView` and `AnimalView` add where each figure stands every frame and step it aside (eased, at most
  `Crowd.MaxStep`) from those too near last frame, two on one spot parting opposite ways; the step never goes into a wall
  or off open ground (`Crowd.Keep`), so in a corridor one cell wide they squeeze past. Fliers, the stranded, sleepers
  and the downed keep their place. View only: no effect on the sim or lockstep.
- **Map markers (`MapMarkers`, a canvas layer over the 3D image, under name tags and the UI):** colonists and
  monuments always keep a tile on screen. Once a tile is under 14 pixels (`ColonistBelow`) a colonist is drawn as a
  glyph cell, ☺ in its colony's colour; once a monument's whole square is under 28 (`MonumentBelow`), its kind's glyph
  in its room colour (centres cached by `Rooms.Version`). Drawn through `GlyphDraw.Glyph` on a dark cell, whatever hides
  them (the view cut, roofs, the far view's symbols); porters and the dead are left out.

- **Water rendering:** sections of 2x2 water blocks (32x32 columns, all levels). Each wet span gets a surface at
  its height (at least `MinDrawnDepth`, 0.04 levels, above its floor: the thinnest film the sim counts as wet still
  shows) with corners averaged with neighbouring columns within half a level (smooth sloping rivers), and
  side faces where the water beside is lower (falls; foamy). A block's version only bumps when a span's water
  moves a sixteenth of a level from what was last drawn (hysteresis). Meshing runs on worker threads from main-thread
  span snapshots (`Capture`: a section plus a border column; every open cell is in some span, so solidity comes from
  spans); unbuilt sections first, then changed ones nearest the camera (changes beyond 256 tiles wait 3 s); uploads
  within 1.5 ms/frame (2048: ~1 ms/frame for water, was 4). UV carries the flow (`Water.FlowAt`, exaggerated for the eye) so ripples
  stream along it. No draw distance. (Remote Desktop caps rendering at ~30 fps: frame times of ~31 ms there
  are not the game.) The slice hides water above the cut, so a **water cap** (`water_cap.gdshader`, like the
  terrain cap) draws the cross-section at the cut from an R8 map (water above the cut per column, 1/16 levels):
  rebuilt over wet blocks on a level change, patched per changed block, uploaded at most 5x a second. That map and the
  clear-water map below are kept as 256² tiles in Texture2DArrays (`WaterTiles`): only blocks with water get a tile,
  and a one-texel-per-tile page map (`pages` / `water_pages`) says which layer holds a column (0: no water). The
  terrain cut cap is tiled the same way (`CapTiles`, 512² tiles).
  **Clear water** (styled look; `--opaque-water` turns it off): the post pass only sees opaque surfaces, so the water
  surface and cap are discarded (foam and falls stay) and `post_color.gdshader` draws the surface over what lies under
  water: the far blocks' water colour (`DwarfRenderer.WaterAlbedo` = `TileColor(FarMesher.Water)`, lit each frame as
  `dr_toon` lights a flat top: banded sun plus ambient, `water_lit`), so near and far water are one blue at every hour.
  What lies beneath shows through as brightness only (a lighter blue over sand, darker over rock, its colour a little in
  the shallows, only silhouettes past half of `water_see`): a grey mix of floor and water read as fog, not a surface.
  Ripples and pale glints sit where the view ray crosses the surface (they slide over the floor as the camera moves),
  and a pale rim marks the waterline. Outlines under water fade toward the water's colour. `WaterView` keeps a second
  map (RGH, half floats, tiled like the cap's) beside it: per column, the top of its water (at most the cut) and the bottom of
  the stack of flooded spaces under it (a drowned hall under the sea is tinted; a dry tunnel under a lake is not; a dry
  space above, such as the sky over the sea under a sky island, a bridge or a roof, keeps the water under it); the post
  pass rebuilds each pixel's world position from depth and reads its column (a wall face belongs to the column it faces).
  The map keeps the real top (above the cut too); the post pass clamps it to `water_cut` (the cut's world height).
  Seen from above, ripples refract what lies beneath (up to ~1.5 art pixels, more through deeper water; a bent sample in
  front of the water, such as the bank, is not taken). **Seen through the slice** (the column's top reaches the cut) the
  viewer is in the water, not over it: no surface and no cloud. Things near the cut keep their own colours, and deeper
  they are ordered-dithered (world-locked) into blue shades of themselves (brightness kept, so shapes read; about a
  third of the pixels at `water_clear`, 10 levels), then the deepest blue, then dark past ~3x. Dithered, never
  blended: a grey mix of floor and water snaps to the palette's near-black. The deeper the cut lies under the real
  surface, the dimmer (to 0.7 at 48 levels); caustics play on floors within ~14 levels of the real surface, and sparse
  bubbles rise (4 slabs of 2.2 levels under the cut, a hashed grid of cells each, found where the view ray passes them;
  no particles, no CPU). Builders under the sea (Kaijin) see their work. `--look=sea[=DEPTH]` frames it.
  Item sprites (`ItemSprites`) draw over the finished image, so the post pass never tints them: each visible sprite
  reads its depth under water on the CPU (the same stack-of-flooded-spaces rule as the column map, a few span reads)
  into its custom data, and the sprite shader tints it the same way (surface from above, or through the slice), smoothly.
  **Shadows on the surface** (`water_shadow_dr.gdshader`, the water material's next pass; `--no-water-shadows` drops
  it): the surface isn't in the opaque image, so it caught no shadow. The pass draws the near sections' top faces again,
  transparent, after the post quad (render priority 0 over its minimum), lit only to read the sun's `ATTENUATION`: in
  shadow it covers a world-locked Bayer dither (about half the pixels in full shadow, fewer in the penumbra) with the
  water as lit by the ambient alone (`water_shade`, as the toon shades a face in shadow), palette-snapped in the shader
  since it draws after the post pass; nothing in sunlight, at night or above the cut. `DwarfRenderer.WaterShadow` keeps
  its colour, palette and dither offset in step. Sections cast no shadows, so the pass can't shade the floor beneath.
  Cost at 1440p over open sea: within noise (one more draw per near section, a few lights per water pixel at art size).
  **The edge of the world**: a column whose neighbour is off the map gets a side face from its floor to its surface (the
  water's cross-section, beside the ground's cut face there; vertex colour green flags it, UV.x carries the surface
  height). `water_dr` draws it in the water's lit colour (`water_lit`, from `DwarfRenderer.WaterBody`), not by the
  face's own light (facing away from the sun it went ambient-dark and snapped to near-black): a pale wavering
  waterline, then darker with depth on the palette's blues, dark past ~40 levels.
  The far view (ASCII) draws its water as before.
  **Waterfalls** (`FallView`, `waterfall(_dr).gdshader`): the sim moves water over a drop straight between columns, so the
  air between lip and landing held nothing to draw. `Water.Falls(box)` (read-only) lists pipes on awake blocks sending at
  least `SleepFlow` to a span whose surface (or floor) is 0.75+ levels lower; FallView reads it round the camera 4x a
  second (range 1.6x rig distance, 40-180 tiles, max 1500) and draws a full-cell curtain from the lip down (streaks
  running down, lacy for trickles), a splash puff and spray droplets, all animated in the shader; falls of 1.5+ levels
  also give off mist (`mist(_dr).gdshader`: 4 camera-facing puffs a fall on staggered loops, rising, swelling and
  drifting out and downwind, their density Bayer-dithered so it stays opaque pixel-art haze). `--falls-demo`.
  **Mist banks** (`MistView`, `mist_cloud(_dr).gdshader`) are drawn from the sim's mist field (`Fluids.Mist`, see
  world.md), so they build up, drift and thin with it: round the camera (range 2x rig distance, 48-256 tiles) 4x a
  second, each misty 4x4 cell gets up to 3 camera-facing puffs (more as it thickens, each fading in over its own
  density range, stacked higher), eased toward the field (no popping). Puffs loop in the shader (16-24 s: fade in, swell,
  rise, drift on the `wind` uniform, which the CPU eases when the sim's wind veers); each shifts the Bayer pattern by
  its seed so overlaps fill different pixels (thick mist accumulates), with opacity capped (0.46 a puff) so the
  thickest banks stay see-through; puffs near the camera thin away; faded-out puffs collapse to no fragments. Above
  the cut and unseen cavern cells are skipped. One MultiMesh, one bulk buffer upload a refresh, nothing while there
  is no mist (bench: within noise at every zoom at 1440p). Mist writes glyph group `GlyphAtlas.Mist` (11), which
  the post pass leaves un-inked (no outlines or edge darkening on dithered haze), and a little emission (pale in
  shade). `--mist-demo`.
