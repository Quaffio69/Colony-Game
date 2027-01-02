# World: movement, terrain, water, building

Movement rules, stairs, designations, the water simulation and terrain hydrology, thin walls, floors and roofs, waterworks and cave-ins.

- **Movement:** agents are 1 tile tall and occupy an open cell; standable = solid floor below, or the cell is
  itself a stair or a deck (a built upper floor, see Upper storeys). Walk 8-way (no corner cutting); climb/drop exactly one level onto an orthogonal neighbour
  through plain air above the lower end (raw climbs slow, cheap if either end is a stair cell). Legality
  must stay symmetric (connectivity needs an undirected graph); costs may differ (up vs down).
  Water slows and can drown: wading, swimming and sinking by skill and race (`people.md`, Swimming); paths are
  weighted by it (an optional `weight` on `Pathfinder` searches, only when the area holds water or the race is slow on
  land), so legality stays the same for everyone.
- **Stairs (DF-style):** `UpStair`, `DownStair`, `UpDownStair` are carved, non-solid, structural cells.
  Vertical move from a cell that goes up into the cell directly above that goes down. Designating a stair
  onto an existing stair adds directions (up onto down = up/down). `TileInfo`: `IsSolid` blocks movement,
  `IsStructural` carries cave-in load, `IsStair`/`GoesUp`/`GoesDown`. `Chunk.SolidCount` counts solid only;
  `NonAirCount` is for emptiness checks.
  **A lone stair faces the block it touches** (`SectionMesher.StairFacing(tiles, x, y, z)`, the built flight in `CoverView` too): a
  stair with no shaft above it turns its steps to rise toward a solid neighbour with open air over it (the bank or wall it
  climbs onto), else any solid neighbour, else a footing a level up; a shaft keeps the spiral by level. A playtest's single
  stairs seemed to climb into open air.
- **Designations (DF-style UI):** click to anchor a corner, click again to apply; Z/X (or Shift/Ctrl taps) while
  selecting move the free corner between levels and the view follows. Tools (their ribbon hotkeys, or Tab/Shift+Tab):
  Dig, Stairs (auto: down on top, up/down between, up at bottom; a cell already open, such as the floor of the hall a shaft comes down to, gets a built stair from planks instead, so the shaft joins it), Up, Down, Up/Down, ..., Cancel (the removal box as a
  tool: designations, zone cells and every plan in the box: walls, floors, racks, unbuilt room parts), Demolish (command
  `Demolish`: takes down at once everything built in the box, leaving its materials: thin walls/doors/windows on any edge
  touching it, so a box over a home's floor clears its walls all round; floors, roofs, racks, waterworks, room parts).
  Ctrl+click starts a removal box; a right click aborts the box, then puts the tool down. Hovering a blueprint says
  what it waits for (materials and where they come from, or a builder). Founders bring `StartingLogs` (20): enough for
  a size-1 saw horse and joinery bench (2 logs each) and a scaffold. A colony has at most `Balance.MaxOrders` (100k)
  orders (farm sowing aside; counted per colony in `Designations.OrdersOf`): a box fills top level first and stops there,
  saying so (a whole-map box made 10M orders and hung the game and joiners). Boxes clip to the world.
  A dig or channel box leaves stair orders in it as they are (`Designations.KeptStairs`, said in the reply): they dig
  those cells too, and a playtest's dig box turned a shaft's bottom stair into a plain dig, a dead end. The reply
  also warns when ordered cells lie beside or under water (`DesignateBox.BesideWater`): dug out, they flood. The cancel
  box (`CancelOrders`) cancels orders and unbuilt plans only; stockpiles and farms come off with `RemoveZones` (their
  own tool's Ctrl-drag), since a cancel box meant for gather orders once deleted a colony's farms.
  Exception: plant orders (Chop, Gather; `Designations.IsPlantOrder`) are 2D areas draped on the surface
  (`DesignatePlantArea`, any level, ignores the view level), on the layer of the world the drag began on: the land's
  surface, a sky island or a cavern (`VoxelWorld.LayerOf`: on an island, under open sky, or with rock overhead; the
  command carries the open cell in front of the face clicked, `DesignatePlants.At`), so a box over the land never takes
  the trees of an island above or a cavern below; their marks are drawn whatever level is viewed. Dig/stairs/stockpiles/rooms stay level-based boxes.

- **Dig order and priority:** colonists take the reachable order with the most urgent priority (`Designations.PriorityOf`, 1
  first ... 5 last, default 3; stored only when not 3, in snapshots from version 7 and in `StateHash`; command
  `SetOrderPriority` over a box, sent by the dig tools after each box), then dig and carve orders on the highest level (a
  box is dug top down, never undercut; plant orders ignore level), then the nearest (`JobBoard.Candidates` packs
  priority, level, distance into one key; levels up to 1023). Cancelling or finishing an order forgets its priority.
- **Geology and depth (`Procedural.Geology`, on `VoxelWorld.Geology`):** natural rock is `TileType.Stone` in the world;
  its kind (`Rock`: sandstone and limestone in tilted 6-level bands at the top, slate, granite, basalt, bedrock) is a
  function of position from the seed: layer tops on an 8-tile grid, interpolated in integers (deterministic, no memory:
  deep chunks stay uniform). Meshes, far blocks and the cap draw rock by its kind (`Geology.Look`: rock-look palette
  entries `TileType.Sandstone`..`Bedrock`, never stored); `VoxelWorld.TileName` names it. **Level zero**
  (`VoxelWorld.ZeroLevel`) is the lowest ground on the map; the UI shows levels from it, negative below. **Bedrock:**
  every column's floor is bedrock up to `BedrockTop(x, y)` (2 to ~2 + 3.5% of the height, varying smoothly: a random
  bottom within a range; small test worlds below 96 levels keep only z = 0), which cannot be designated
  (`VoxelWorld.IsBedrock`) and holds no ore. **Harder deeper:** dig time by rock (`Balance.DigSandstone` 70 ...
  `DigBasalt` 150, gems `DigGem` 200) and, below level zero, `DigDepthHardening` (0.5%) longer per level
  (`Designations.WorkTicks(kind, tile, rock, belowZero)`). Hand-built worlds (no geology) are all slate, no bedrock.
- **Fog of war (stateless):** solid ground with no open cell on any of its six sides is unexplored
  (`VoxelWorld.IsHidden`; the map's sides and bottom count as closed). Mesh faces only exist next to open cells, so
  only the cut surface needs it: `Meshing.CutCap` reads the levels below, at and above the cut with a ring and writes
  `TileInfo.Hidden` (palette entry 62, near-black, no glyphs) for unexplored texels; the cap re-patches when chunks on
  those three levels change. Hover and Inspect call it "Unexplored rock". Orders may still be placed on it.
- **Exploration (the fog of war over the land, `Exploration`, `FogOfWar`):** the world is still generated whole (the
  mountains, hills and rivers need it); what a colony's player is *shown* follows what it has seen. `Exploration` keeps,
  per colony (civilizations keep none), one bit per cell of 16x16 columns (a chunk column; 590k cells, 72 KB a colony,
  on a 12288 map). Every `Interval` (10) ticks it sees round each colonist (`ColonistReach` 48 tiles; captives don't
  look), every 100 round its halls (`HallReach` 32 past their box) and folk on the move (`FolkReach` 24); a colony first
  seen (founded, or an old save loaded: `BeginAll`, also called once generated and once loaded so the first frame has its
  fog) sees `LandingReach` (96) round its landing. Only sets bits, so the order of looks doesn't matter. Saved (snapshot
  52); not hashed (the rules never read it). `Explored(faction, cx, cy)` and `Began(faction)` are for views.
  **Drawing (views only, like the veil):** `VoxelWorld.Fog` is the viewing colony's `FogOfWar` (`FogShown`: none while
  dev mode's Reveal everything is on). `MaskUnseen` with veil (so `TileBox.CaptureDrawn`, the cut surface) turns a
  fogged column into a board of `TileInfo.Fog` (palette entry 60) up to `BoardTop` and air above, and clears its edges
  and roofs; `FarMesher` samples the board's top for fogged columns (no water, woods or islands there). The board's top
  per cell is the highest of 3x3 read columns' ground (the land under islands, the sea's surface where it is higher),
  raised over land to the next `Contour` (4 levels) above the sea, so its steps read as a map's contour lines,
  read once in parallel when the fog is made (~0.1 s at 4096). `LooksUnseen` covers the board, so picks stop on it and
  water under it stays dry; picks pass anything above it. The sim's reads (`CaptureSeen`, connectivity, paths) never see
  the fog. A section holding part of the board is meshed even with nothing solid in it (a lake over a low bed) or buried
  (under a mountain the board cuts off): `WorldView.FogBoardIn`. `Veil.Hides` includes fogged columns, so the views that
  skip unvisited islands skip what stands in the fog
  (plants, buildings and their rooms, stations, walls, doors, stairs, floors and roofs, farm and stockpile plates, piles,
  folk, other colonies' champions, animals, goods, names, map markers); hover says "Unexplored land"
  and nothing more. `Paint` codes 8x8 blocks for the shaders: explored, a hint (`Hint` + the tile the ground shows: the
  commonest top of four columns, standing water, or woods where 3 trees stand in the block) within `Band` (2) cells of
  explored land, half the blocks one cell further (a ragged edge), else unknown. A hint's ground is read once, when its
  block first comes into the band, and kept: what the map shows of the fog is a sight from the edge, never updated as the
  land past it changes (a site growing, a wood felled; read again only when the fog is made anew: another colony's
  view, a load); only exploring it shows it as it is. The land's shape is not hidden (the loading screen charted it
  already): `FogOfWar.Chart` reads the generated terrain once into a chart under the whole fog, sea and fresh water (river
  and lake beds) per texel of 4 columns (more on big maps, at most `ChartMax` 2048 a side), so coasts, the sea, rivers
  and lakes show everywhere; never biomes, woods, sites or animals. Orders may still be placed on the board.
- **Caverns (`Geology.CavernSpan`, `WorldGenerator.CarveCaverns`):** up to three cavern layers below level zero (7%, 19%,
  30% of the height down; deep worlds only), each a band of exactly one chunk layer (`CavernLayers` holds its bottom), so
  a cavern varies one layer of chunks where it opens (on a 2048 map ~6k chunks, +34 MB world, +89 MB whole sim). Per
  column: big blobs (2D noise over `CavernThreshold`, roughly a sixth of the map a layer), a floor rolling 0-6 levels
  over the band's bottom, a roof 2-9 levels up (lower to the edges), pillars; never within `CavernRoof` (10) of the
  surface, never in the bedrock. Wild ripe glowcaps grow on cavern floors in patches (`FloraGenerator.CaveGlowcaps`).
  **Worth finding (generator 7, `CavernFeatures`):** ore lodes (`PlaceLodes`: at most one a `LodeCell` (14) square and
  layer, `LodeChance` 45%, on open cavern) are lumpy ellipsoids centred on the cavern's ground, so they break out in its
  floor and lower walls; mineral picked as if a tenth of the height deeper (richer than the rock round it): on the test
  world ~20x the ore on cavern faces of generator 6 (706 tiles to 35). **Lakes** (`FindLakes`, after the columns are filled; stored on
  `Geology.CavernLakes`): one try per `LakeCell` (64) square and layer (`LakeChance` 35%) from the first of 12 points on
  open cavern, walking downhill to the hollow's bottom, then flooding it 2-4 levels deep (every joined column whose floor
  lies below the level): a level that floods over `MaxLakeColumns` (2000), touches the map's border (it drains), starts
  under a roof or is more than a quarter roofed over tries a level lower; under `MinLakeColumns` (12) is dropped. The
  rim is at or above the water everywhere, so lakes start at rest (`Water.FillFromTerrain` pours them; no seepage: far
  below the natural level). Unseen lake water draws dry (`Water.Span`, the hover) until the cavern is breached
  (`ChunkRevealed` bumps the water blocks); a tunnel under or beside one floods. No glowcaps on lake floors.
  `--mine-demo=lake` stops a shaft over the nearest one.
  **Unseen until breached:** carved cells start unseen (`Chunk.Unseen`, a bit a cell, null in chunks without; in
  snapshots from version 8, the chunk marked modified when revealed; `VoxelWorld.UnseenCells` in `StateHash`). Any
  `VoxelWorld.Set` that opens a cell beside an unseen one reveals the whole connected unseen space (`Reveal`: a flood
  fill; raises `ChunkRevealed` for the chunks round it, bumps their versions); rock set into an unseen cell fills it.
  Unseen air is rock to everything the player sees or orders: meshing (`TileBox.CaptureSeen`, `IsBuried` counts it),
  the cap (`MaskUnseen`), picking (`VoxelRaycast`), flora (`FloraView` skips its plants, rebuilds on reveal), plant
  orders (`DesignatePlantArea` skips it), and connectivity (not standable until found: labelling every cavern chunk
  cost ~100 MB). `--mine-demo=cavern` sinks a shaft into the nearest cavern.
- **Water (`Fluids.Water`): shallow-water flow over column spans** (city-builder style, generalised to caves). A
  column is a list of spans: vertical runs of open cells resting on solid ground (the sky above the surface, a
  tunnel). A span holds a continuous depth of water (fixed point, `U` = 1/65536 level per unit), so surfaces are
  smooth heights. Water moves between overlapping spans of neighbouring columns through pipes driven by the
  difference in surface height clipped to the shared window (water pours over a lip into a lower neighbour:
  falls, pits, flooding a tunnel under an overhang); each pipe keeps 31/32 of last step's flow (momentum) plus
  1/5 of the head difference times the depth at the window (up to a level), scaled down if a span would give more
  than it holds. Accel must stay above 4 (sides) or alternate columns ping-pong. **Pressure** (`Pressurize`): each
  step, connected spans full to their ceilings form a flooded region acting as one pipe between its open ends (free
  spans linked to it). Its pressure = the ends' heads averaged by opening size; ends above it give, ends below take
  (half the difference a step, at most a level per opening), equal amounts, so the region stays exactly full and
  hides no water; inside it pipes carry nothing (`Confined`). Pressure is even along a still tunnel; a shaft at the
  far end fills to the lake's level, or gushes out if it opens below it (artesian). If the ends stand below the
  region's roof it isn't pressed and drains normally. (The first try, pressure as stiff squeezed-in water, hid
  water and lost head along tunnels: a 30-tile tunnel showed 37 levels at one end, 12 at the other.)
  `Water.Pressure` reports it (and the hover text). No siphons (no suction).
  Spans are rebuilt from the world on `ChunkChanged`, laying old water back in cell by cell (water
  in now-solid cells goes to the space above). Map borders drain. Springs add up to a rate until their span's
  surface reaches their limit. Public amounts are thousandths of a cell (`Full`); `MassAt` = how full a cell is.
  **Seepage:** water above its column's natural level (generated: just under a lake's shore / a river's bank, or the
  ground on land) loses `Seepage` a step (~a level per 6 game minutes). Without it, lakes whose inflow beats their
  outlet rose forever and flooded the land over hours (the books balanced; it was real accumulation). Dug-out water
  below the old ground is never touched; a fed reservoir still fills. `Total + Drained + Evaporated - Sourced` is
  constant (exact conservation).
  **Only water near people steps** (`Water.SetInterest`, from `ColonySim` before each step: every colonist's position,
  `WaterInterestRadius` 384 tiles, a square of blocks). The rest freezes: it keeps its volumes, flows and outflows, its
  springs wait, and it doesn't step (rivers never sleep: on a 4096 map they were 12.5k of 27k blocks, 40 ms a step).
  Where live water meets a frozen block, the frozen block's last outflows keep feeding it and what flows into it leaves,
  so a steady river runs on through the live stretch; that flux counts as sourced and drained (the books still balance).
  Comes from sim state, so peers agree and nothing new is saved; no colonists (tools, tests, the loading settle): all steps.
  The frozen awake blocks (97k of 98k at 12288) are kept apart between steps (`SplitFrozen`): split off again only when
  the live set changes (`_liveVersion`: the marked blocks differ), and only those beside live water (`_frozenEdge`) are
  walked for live neighbours: at 12288 (20 colonists, after the first day) the water step went 1.04 -> 0.07 ms a tick
  and the whole tick 2.08 -> 1.03, the same state hash (`-- profile` prints the step's parts).
  Pressure (`Pressurize`) is likewise worked out only for flooded regions with a block that is live or beside a live
  block; a far-off drowned tunnel keeps its water and is pressed again once someone comes near.
  Blocks neither awake nor beside an awake block drop their pipes and next volumes (`ReleasePipes`; rebuilt when next
  prepared, identical). **Blocks nobody is near pack** (`Water.Pack`, `PackFar`: a slice of the map a step, all of it the
  first step with interest or after a load): a block not live and beside nothing live keeps, varint-coded in one byte
  array, only the spans holding something (water, outflows, flows, what views drew, pressure), with a bit a column saying
  which columns have any; its layout is the world's and is read again on unpacking. Lossless (`WaterPackingTests`: a world
  that packs steps, reads and saves byte for byte like one that never does), so when a block packs changes nothing and
  saves don't know about it (a packed block saves as it unpacks; still flows and drawn volumes equal to the volumes save
  as none either way). The ground under a packed block never changes while it is packed: `VoxelWorld.ColumnChanging`
  (raised before a cell changes) unpacks it first. Queries (`Locate`, `PackedColumn` for drawing) read a packed block
  without unpacking it, so views never touch the sim; stepping, pressing, adding water and building pipes unpack
  (`Open`, `OpenAround` before pipes, serially). Water on a 4096 map: 321 MB to 74 MB (frozen rivers 195 MB, still lakes
  62 MB, dry blocks 45 MB packed into 46 MB). The first step after generation meets every wet block and its dry neighbours: their spans are read
  and their pipes built in parallel (`CreateFresh`, `BuildUnlinked`; each block writes only its own, installed in the
  serial order, so the result is bit for bit the same). A pipe names its far span within its own block or the next one
  on its side (`OtherBlock`), not by block index, so the map's size doesn't bound it (packing the block index capped
  maps at 8192).
  Generated rivers start `RiverFill` of their channel, lakes at their sill; springs at every `RiverSources` point
  (rate by catchment gain, never filling past 0.9 of the channel); `ColonySim.WaterSettleSteps` (400) run in the
  generation, alongside the trees (a fraction of a second: on big maps the settling is nearly all of the wait, so the
  loading screen names it, "Settling the water", before the civilizations rise; `settleWaterInBackground` instead runs
  them while the first frames draw, for dev runs and tools: `WaterReady` gates ticks and edits). Wheels read `ThroughFlow`.
- **World generation (`Procedural.WorldShape`, `Landform`, `Biomes`):** a world's recipe is its seed, size and
  `WorldShape`: the generator (1: the first, noise plus drainage, kept bit for bit so saves made before it rebuild the same
  ground: `GeneratorVersionTests` fingerprints it; 2: the first tectonic one, kept the same way; 3: its successor, kept too; 4: tectonic with water from the fine heights, kept; 5: the same with river banks; 6: every biome its own trees; 7: cavern lodes and lakes; 8: peaks sized by the
  Peaks setting and sealed ponds silted up; 9: shaped at the scale it is walked; 10: life on the beds; 11: sky islands;
  12: clay and sand banks; 13: ruined sky keeps; 14: rivers widening with their flow from the first confluence; 15: rivers
  that wander and coasts frayed at every scale, the default)
  and the New colony menu's World options (climate Frozen..Tropical, rain Arid..Wet, seas None/Coasts/Seas/Islands, peaks
  Gentle..Alpine, rivers Few..Many). **Seas checked (`SeaFit`):** a map holds only a handful of plates, each continental
  or oceanic by a roll, so one seed's Seas came out 3% sea and another's 68%. New colony builds the landform first (~0.3 s
  on the coarse grid) and measures its sea (`Landform.SeaShare`); outside the option's band (Coasts 5-30%, Seas 25-55%,
  Islands 60-90%, measured with the bench's `seas` mode; none for None or the first generator) the seed is turned down
  and the next tried (`SeaFit.SeedAfter`, up to 16, then the nearest miss). The seed kept is the world's (settings, saves,
  other players), so nothing rebuilt ever re-checks; its landform goes on into the terrain (`Terrain.Generate(landform:)`).
  **Embark:** New colony makes the terrain, stops for the embark map (ui.md), then makes the rest from that terrain
  (`GameSettings.Create(terrain:)`, `WorldGenerator.GenerateWithTerrain(made:)`). The spot chosen is
  `GameSettings.Embark` / `WorldGenSettings.Embark` (saved: save 5, snapshot 88, protocol 119) and only moves
  `Terrain.SpawnX/Y` (`Terrain.Land`; the generator's pick stays as `SuggestedLanding`): the land is the same, the
  colonies, civilizations and everything placed round the landing follow it. **Stopping:** `WorldGenProgress.Cancel`
  makes its next `Step`/`Within`/`Show` throw `OperationCanceledException` (the water's settling task checks it too).
  **Tiles are a function of (seed, terrain, chunk):** the 2D terrain is global, but
  every pass that writes tiles (fill, ore, caverns, lodes, sky islands) runs per chunk column through `IGenWorld`, and
  `WorldGenerator.RegenerateChunk` makes any one chunk again exactly (chunks nobody is near are evicted and made again
  when read: performance.md; a new world is made in bands of chunk rows that are let go of as soon as their trees,
  water spans and connectivity labels are read, so it is born evicted: same world, `StreamedGenerationTests`). A new pass must keep that: it may read only the terrain and its own chunk, or write only
  chunk extras (walls, coverings, as the keeps do); `ChunkEvictionTests` checks every chunk of a world. **Clay and sand banks (generator 12, `Biomes.Banks`):** the beds of rivers and
  lakes are clay over sand or sand over clay (4 levels of loose ground), the bank a tile from the water is bare clay or
  sand over the other, and land within `Biomes.BankReach` (8, Manhattan) keeps its top over 2+ levels of clay or sand;
  a fine noise (11 tiles) picks which is on top, so both lie within a few tiles. Sea floors, beaches, snow, alpine and
  volcanic ground and cliffs keep theirs. A playtest found clay and sand too rare by the water to count on (`BankTests`;
  the balance bench lists the nearest of each to the landing). The tectonic generators (2 and 3) work the big shapes out on a coarse grid (`Landform`, `Cell` = max(4, size/256) tiles, ~256 nodes across):
  **plates** (jittered seeds `PlateSpacing` = size/2 apart, 320..1500 tiles, seams bent by a two-octave warp, four from generator 15; each
  continental or oceanic by the seas setting, drifting its own way; the plate under the map's middle is always land):
  crust sets the base level (continents above the sea, ocean plates below, blended softly across seams), and where two
  meet their motion decides the landform: colliding continents fold a range on the seam, ocean diving under continent a
  coastal range inland of a trench with volcanoes behind it, two ocean plates an island arc, plates parting a rift
  valley between raised shoulders (lakes), plates sliding past a fault trough. Every effect is a smooth function of the
  distance to the seam, equal from both sides, so seams have no steps; ranges rise and fall along their length (passes,
  massifs) and carry ridged crests; rare hotspot volcanoes stand inside plates (cones with craters, irregular flanks).
  **Peaks (generator 8):** the Peaks setting sets how high a range may rise over the land (`Landform.PeakRise`: Gentle
  8%, Rolling 16%, Mountainous 28%, Alpine 42% of the world's height); ranges are sized from it (`hm` = rise / 2.2, a
  range at full strength coming to ~2.4 hm with its ridges) and the rise of seams, ridges and cones together is eased
  into it (`SoftPeak`: unchanged to 60%, then a tanh knee). Before, `hm` was half the height times the setting, so every
  setting but Gentle overshot the room between sea and sky two- or threefold and clipped flat at 0.94 of the height: all
  four looked alike. On a 512 x 256 map the highest land now stands ~36 / 50 / 75 / 105 levels over the sea
  (`ReliefTests`). A lake no water joins to the map's edge (a pond whose outlet never made a river) silts
  up into a flat at its brim (`FillSealedPonds`).
  **Generator 15 (natural shapes, `Landform.Frayed`, `Terrain.Meander`):** coasts ran ruler-straight for hundreds of
  tiles and rivers in straight lines and combs. *Coasts* sit on plate seams, straight bisectors between two seeds (on a
  jittered grid often north-south or east-west), and the two-octave warp moved them ~0.08 of a plate: gen 15 bends plate
  space twice more (half a plate by 0.4 of one, a fifth by 0.19; finer or stronger octaves fold space and squeeze coasts
  into cliffs), frays the land near the sea's level at a fifth of a plate (bays, headlands, isles: `shore` fades it out
  inland and offshore) and adds coastal detail at 46 and 9 tiles to the fine heights near the sea. Seam effects now come
  from every seam among the three nearest plates, each seen from its nearer plate and faded by how far that plate is from
  being the nearest: counting only the nearest plate's two seams made the land jump tens of levels wherever the nearest
  plate changed, and the warp set those jumps on the shore. *Rivers:* the flood drained each level's flats in FIFO order,
  a Manhattan diamond with one way out on the outlet's axes, and each tile took the first neighbour it reached (axis-
  straight runs over gentle land). Gen 15 drains a flat by a priority queue over a noisy step field (`FlatStep`), then
  `Meander` re-chooses each tile's receiver among its neighbours nearer the outlet (in flood order, so no loops),
  weighted by drop, a slowly turning direction field (`MeanderScale` 34 tiles) and a little jitter, picked in proportion
  rather than by the best. Breach cuts pay for rough ground (`Rough`), so they bend instead of running straight V-trenches
  that filled as triangle lakes; their walls widen at an uneven slope; shallow hollows are filled, not breached (their
  cuts were one-wide dry ditches). On 4096 maps the share of river tiles in straight one-wide runs of 24+ fell from 4-5%
  (longest ~250) to ~1% (longest ~70) (`NaturalShapeTests`; the map bench prints it); land stays walkable (highest step
  2, sometimes 3 on a steep mountain shore, as before). The flood costs ~1 s more on a 4096 map.
  **Generator 16 (flat fields, `Landform.Fields`, `FieldAt`):** a playtest found nowhere flat to build. Patches of broad noise
  (about half the land, a few hundred tiles across) in gentle ground (not rugged, above the shore, below the snowy heights)
  lose their small swells and lay the landform's rise in broad treads `tread` (5) levels apart with short ramps between,
  faded in over a wide margin. Land in flat 9x9 squares: seed 1 8% to 18%, seed 7 15% to 19%. The treads could leave a
  river bank a level low, so land beside water is raised to it at the end (`SealShores`). Ore veins are fatter and longer
  (non-gem deposits 1.5x the size, stretched 1-2x along x or y; `MaxDepositRadius` 17.6).
  **Broad land (generator 9, `Landform.Broad`):** every vertical term was a fraction of the world's height, not of how
  far apart things are, so even Gentle climbed a level every six tiles (a 384-level world's continental swell alone rose
  and fell 70 levels). Now: peaks a step lower (`PeakRise` 6 / 12 / 20 / 32%); ranges wider (`_belt` 0.24 of the plate
  spacing, was 0.17), softer ridged crests (0.45 of the uplift, scale 240); the continental swell (0.8 plate spacings,
  0.10 h) and hills (420 tiles, 0.07 h) scaled by `LandRelief` (0.3 / 0.55 / 0.8 / 1 by the setting), as are rifts,
  trenches, ocean ridges and fault troughs (faults also wider); coasts blend over twice the distance; erosion slumps past
  0.55 levels a tile (was 1.25); cones as tall as the setting lets ranges be; fine detail at 110 and 34 tiles (was 56 and
  13) and lower; cut outlets widen into valleys (`BroadBreachSlope` 0.6, gorges were 1.5). Mean grade on a 1024 map:
  Gentle 0.08 levels a tile (generator 8: 0.155), Mountainous 0.19 (0.26), steep ground (node grade 0.7+) 5% (17%).
  Biomes vary by region: climate noise at 200-240 tiles (was 70-90), ground patches 40, acidity 140; alpine rock and
  volcanic slopes, swamps and beaches go by the land's grade (`Landform.Grade`, smoothed), not each tile's step; beaches
  only on sea coasts (every river bank was one); the banks' extra rain only in dry land (oases; it drew forest ribbons
  along every stream). A 1024 map has ~500 biome patches (was ~1,800-2,600, half of them a tile or two) (`LandShapeTests`).
  **Underwater flora (generator 10, `FloraGenerator.Underwater`):** kelp in patches on beds 2-8 levels down, oyster beds
  on sand and gravel, fish shoals in seas, lakes and rivers (wild plants of the water: `PlantInfo.IsAquatic`).
  **The sky (generator 11, `Procedural.SkyIslands`, on `VoxelWorld.Sky`):** islands of cloud float over the map, the
  first of the world's layers above the land (the sky people's home; `civilizations.md`). Only on worlds
  `MinHeight` (192) tall and `MinWidth` (256) wide; their tops float at 0.76 of the height (292 on a 384 world, ~100
  levels over the land). Like real clouds they come and go: a broad **cloudiness** over a grid fitted to the map
  (`Spacing` ~ a tenth of it, 96-192 tiles; noise a couple of cells across, roughened cell by cell) leaves cells under
  0.38 clear sky, puts small islands (still bigger than a site) where it is thin and big, deep ones where it is thick
  (radius 0.38-0.82 of a cell, hanging up to ~40 levels); neighbours both over 0.68 **merge** (no channel, and a broad
  bank of grass between their centres, so a merged mass is one walkable piece), so dense skies heap into great banks.
  Cover runs from ~13% to ~60% by world (tested over seeds). Each island is an oval stretched up to half again along an
  axis of its own, its coast frayed by noise; unmerged neighbours are split by channels at least `Channel` (8) wide
  along a warped split and joined now and then by **isthmuses**, narrow cloud bridges on gentle arcs (more often where
  the sky is thick; no guarantee every island is reachable). Islands that can be walked between (merged or bridged)
  make a **clump** (`ClumpOf`). An island is grass over two levels of soil over cloud, domed two levels to the middle,
  hanging in a lumpy cone; its rim (2-6 tiles) is cloud to the top, puffed up a level here and there. Lumps of ore sit a
  few levels under the grass (copper, tin, iron; now and then quartz, silver, gold), woods of oak, birch and pine with
  berries and flowers between (`FloraGenerator.SkyWoods`): a start for whoever climbs up. Where the land rises within
  `Clearance` (12) levels of an underside the island is pierced (the peak stands up through it). **Vines**
  (`TileType.Vine`, `SkyIslands.Vines`): just a few to each clump (two for a lone island, up to four for a big clump,
  spread over its islands and at least 40 tiles apart), from the rim down to dry land at least 8 levels below: a vine is
  climbed like an up/down stair (`IsStair`, `GoesUp`, `GoesDown`), is its own footing, carries no load and leaves
  nothing. **Cloud** (`TileType.Cloud`) is solid, dug like loose earth, leaves nothing, and holds itself up: the cave-in
  search stops at it (`CaveIns`), so digging never drops an island. The sky is a pure function of the recipe (rebuilt
  with the world, never saved); each column's island top, bottom and id are cached (`TopAt`, `BottomAt`, `IslandAt`).
  **Unvisited islands** look like plain cloud, as unexplored rock looks like rock: the only sky state that changes is
  which islands are `Found` (snapshot 47). Every `ColonySim.SkyLookInterval` (20) ticks a colony's colonist (not a
  captive, not a civilization's champion) standing on an unvisited island, or inside its cloud, finds it for everyone
  (`VoxelWorld.FindIsland`, an event in the log, `IslandFound` for the views). Until then views draw it masked
  (`TileBox.CaptureDrawn`, `MaskUnseen(..., veil: true)`: its tiles read as cloud and whatever stands up to `VeilHeight`
  (40) levels over it as air; edges and roofs cleared) and skip what stands on it (see `rendering.md`); the sim and its
  pathing see it as it is.
  **Ruined keeps (generator 13, `Procedural.SkyKeep`, `SkyIslands.Keeps`; the bible's "old keeps of the air"):** an
  island whose clump has a vine down is rolled against `SkyIslands.KeepShare` (0.1; with the spots that fit, about
  8% of islands bear one over seeds, most worlds one or more); a spot near its middle is sought (up to 8 tries) where the keep, its apron and a margin round it
  lie wholly on that island's grass (no rim, not pierced, the ground within 3 levels), 16 tiles clear of another keep.
  A keep is a curtain wall 19-23 across by 21-25 deep (`W`, `D`; its gate faces one of four ways, `Side`) of built
  stone (`TileType.Wall`, 4 high with merlons), a 5x5 tower at each corner (8 high, arrow slits, a holed upper floor of
  decks; a door to the courtyard), gate piers, and a 9x9 two-storey keep at the back (flagstone floor, a door facing the
  gate, a stair in its back corner up to its upper floor at 5 levels, windows, merlons). In ruin, each rolled per cell
  by `Noise` from the seed: the curtain breached to its footing where a broad decay runs deep and broken down a level
  here and there; one tower or more fallen to stumps; a corner of the keep caved in now and then (never the stair's);
  its upper floor holed (never round the stair's head); blocks of fallen masonry in the courtyard (never on the path or
  by a door: one level high, climbed over). Its ground is levelled (`SkyIslands.Column` gives every column of it the
  keep's floor, easing back into the island's own over a ragged 7 tiles so no square of steps shows through the veil).
  The tiles are written with the island (`SkyIslands.Fill`); floors and roofs after every column
  (`SkyIslands.LayKeepCovers`: flagstones on the keep's floor and the gate path, many cracked away; planks on decks; a
  few patches of slate roof). The flora adds overgrowth (`FloraGenerator.SkyWoods`: a fifth of its grass shrubs,
  ferns, flowers and berry bushes, a tree here and there). Like the sky, a pure function of the recipe: never saved.
  Its island veils it like anything else on it (the map names it, grey, once seen: `LandView`; `Veil.Hides` keeps its
  relics, floors and name out of views and the Relics window until then); finding the island says what stands on it.
  The relics in it: `relics.md` (Left in the old keeps). A sky people never settles within `CivCoreRadius` + 12 of one
  nor lays a plot or road over one (`CivRules.ShunnedKeep`, read by `Civilizations.Claimed` in a sky people's turn).
  Dev: `--look=keep[N]` frames the Nth (its island found; prints its relics), with `--level` over the islands.
  `VoxelWorld.GroundLevel` is the land's top under an island (`SurfaceLevel` is the very top: an island's);
  `LayerTop(x, y, z)` the top of the layer a cell is in (regrowth and saplings see the sky under an island a hundred
  levels up). Colonies land on the land (`FindSpawnPoints` uses `GroundLevel`). World generation shows "Shaping
  clouds" while the sky is laid out.
  **Climate:** sea-level temperature by latitude (north, the top, colder; the climate sets the middle, the map's size the
  spread) less `Lapse` (40 °C a world height) climbed; a prevailing wind (seeded) carries moisture across the grid in
  wind order: it saturates over the sea, rains out climbing slopes and arrives dry behind them (rain shadows: deserts),
  recovering towards the region's humidity over a few hundred tiles. **Erosion:** 40 rounds of rain-weighted stream
  power (implicit, receivers from a priority flood to the sea and the edge; basins keep their hollow), slumping past the
  angle of repose and soil creep. The fine height (`FineHeight`) is the eroded grid interpolated (Catmull-Rom) plus detail
  as rugged as the ground, dunes across the wind in sandy deserts, stepped mesas in broken arid ground. **The sea**
  (`Terrain.SeaLevel` = 0.45 x height; 0 without seas): columns below it joined to the map edge are lake water at sea
  level (`Terrain.IsSea`), the floor a shelf within `Terrain.SeaDepth` (8.5% of the height); rivers end in it; in the water
  sim a map-edge sea column holds the sea's level (takes what is above, gives back what is below, booked as drained and
  sourced) instead of draining. **Biomes** (`Biomes.At`, per column, never stored): from temperature (with a little
  noise), rain (plus the damp within 10 tiles of rivers and lakes: green banks, oases), slope, volcanoes, ruggedness and
  lowness: snow (under -3 °C), alpine rock, volcanic slopes, beach, tundra, swamp, taiga, steppe, desert, badlands,
  savanna, jungle, forest, grassland. Each lays its ground (`Biomes.Ground`: top tile, loose depth, fill; cliffs of 3+ are
  bare rock): new tiles `Snow`, `DryGrass` (grows plants, regrows dry), `Mud`, `Gravel` (dug like sand, leaves stone at
  half the rate); flora by biome (`FloraGenerator.GenerateBiomeRegion`: density, conifers by cold, species by soil
  acidity, `Biomes.Acidity` from the rock beneath and the rain). **Rock** follows the plates (`Geology.Province`): the
  basement is folded up under mountains and laid bare where erosion cut deep, basalt rises round volcanoes, sediment is
  sandstone in arid lands and limestone in low marine ones. The colony lands by `Terrain.ChooseHome` (livable biome,
  flat, dry, near the middle, looking further out when the middle is sea or ice). Hover shows a surface tile's biome,
  temperature and rain. Progress (`WorldGenProgress`: step titles like "Eroding valleys", "Baking deserts", "Growing
  41,200 trees", a line about each, the share done, finished steps with times, a map of the world so far) feeds the
  loading screen (ui.md). Bench: `-- map` writes the maps as PNGs (dev-commands.md).
- **Terrain hydrology** (`Terrain.Generate`, fine grid, whole levels; `-- terrain` bench checks it): rivers are
  1-2 deep with a level of bank above their water (room for their flow; flush banks flooded): each river tile's
  level is the lowest land within 2 tiles minus one, min-smoothed over the river within 2 tiles.
  `SetWaterLevels` priority-floods from the map edge (lowest first): levels never rise downstream (the river
  below is lowered, unless it runs into a higher lake: then the valley here is below that lake and joins it);
  lakes keep the level their basin fills to and spill into a lower outflow at the outlet; a river below the lake
  it enters becomes lake (backwater); side-by-side river tiles share the lower level (not if that would sink a
  river under the lake it feeds); where a river passes a lake lower down, that lake edge becomes shore unless it
  would cut water off from the edge. `MarkSpringPools` gives each stream head a pool; `BuildLakeSills` raises the
  bed at each lake outlet to a level below the lake (the lake drains only to its sill). `ShapeBanks` grades land
  within `BankReach` tiles to rise a level per tile from the bank. River/lake neighbours don't count as cliffs
  for surface materials (sand banks, not stone). The bench must show 0 water beside lower land, 0 systems not
  reaching the edge, 0 water tiles with no downhill way out, and only lake-outlet side steps.
  **The tectonic generators differ** (walls by the water were the first generator's flaw: rivers set 20-35 levels below their valley
  with 5 tiles of graded bank left a wall where grading stopped; pulling land towards the strongest nearby river's level
  creased it where two rivers' reaches met): rain-weighted drainage (`Terrain.RiverAt` = 300 x the rivers setting); the
  sea is an outlet in the coarse flood (`CoarseSea`; no basin, no river carved in it); no valley pull (erosion made the
  valleys); a sealed water system's outlet follows the cheapest way over the fine ground (`LowestOutlet`: a tile plus 6 a
  level climbed, best-first towards the edge; the new channel counts as draining, or the scan took it for a new sealed
  system and ran a river down the whole map edge). Generator 2 graded banks without limit of distance (`GradeValleySides`:
  a level a tile for 5 tiles, then two) and built **levees** (`BuildLevees`: land beside water at its level, falling away
  the same way where the ground is lower). Those were absolute ramps: every slope steeper than 2 a tile near a river was
  planed into a straight-edged cone, and a levee from a high river ran on downhill (once to a 60-level cliff over the
  sea). **Generator 3** (`ShapeTectonicBanks`) changes the natural ground instead of replacing it: a river's bank is dug
  to a level above its water and the dig fades a level a tile for 5 tiles, then two (never below the river's bank); then
  land beside any water is raised to its level and the raise fades the same way (never above that water), so slopes and
  contours stay the land's own. It also floods **drowned valleys** (`FloodDrownedValleys`): a lake fed by a river whose
  valley lies below its surface took that river in as backwater, but lakes only spread `LakeShoreReach` (48) tiles over
  land, so the rest of the valley stayed dry below the lake behind a straight-edged dyke. Now each lake floods all the
  land below its surface joined to it (4-way), with the rivers there that run into it, unless that land touches the map
  edge, lower water or a river draining elsewhere (then it would spill: left as it was). The map bench reports tiles
  flooded, banks dug 10+ and levees raised 3+. The bench reports land steps: 2048, 4096 and 8192 maps have none of 10+
  levels (the first generator: 540 at 2048, up to 33 high).
  **Generator 4** (`Terrain.Hydrology.cs`, `GenerateFromFineHydrology`) drops all of that: gens 2 and 3 worked
  drainage out on a coarse grid and painted lake levels and river lines onto the fine ground, then patched the mismatches
  (digs, levees, lakes spread a fixed reach), and the patches were the dams and dykes round valleys. Gen 4 derives the
  water from the final fine heightmap, as hydrology practice does (Barnes et al. 2014 Priority-Flood; Lindsay 2016 hybrid
  breach/fill; Génevaux et al. 2013 terrain from hydrology): heights in sixteenths of a level; one **Priority-Flood**
  from the map edge (bucket queue, FIFO in a bucket so flats drain to their outlet; the sea's level the floor at the edge)
  gives each tile its spill level, the neighbour it drains to and an order from the outlets up. **Breach**: each
  depression big and deep enough for a lake (`LakeMinArea` 64 tiles, `LakeMinLevels` 2) has its outlet cut by
  `BreachFraction` of its depth (at most `BreachDepth` of the world height), a shallow hollow (`ShallowHollow` 3 levels)
  all the way, along the least-cost way out over the ground (a tile plus 8 a level above the cut; the flood's own path if
  the search outruns `BreachBudget`), sloping down a sixteenth a tile; cuts widen at most `BreachSlope` (1.5) levels a
  tile, lowering only; then the flood runs again. **Depressions** left: edge-joined at sea level, sea; lake-sized and not
  in a desert (`LakeMinRain`), a lake at its spill (its rim is ground at or above it by construction); else filled flat
  to the spill. **Rivers**: rain-weighted flow accumulation down the order (lake tiles add a river's worth over
  `LakeMinArea`, so every lake has an outflow); a river where it passes `RiverAt` x 16 tiles; a river tile's water stands
  a level below the spill of the tile it drains to (generator 5; 4 stood level with it, flush with its banks, and rivers
  spilled over every flat beside them: 3,208 flooded land tiles on a 2048 map after 3,000 ticks, 128 with the bank), so it
  never rises downstream and the land beside it stands a level above it; wider (radius
  up to 3; **generator 14**: `Terrain.RiverWidth`, about the square root of twice the flow, so two streams joined run 2
  wide, five 3, eight 4, up to `MaxRiverWidth` 15, even widths centred on the channel tile's corner; gen 5..13 stepped 1, 3,
  5, 7 at 3, 12 and 50 rivers' worth, so streams stayed a tile wide through their first confluences; `-- rivers [size]`
  prints the widths) and deeper (2) with flow where the land round the widened tile holds that level; side by side a higher river
  tile drains into the lower or takes its level (water only goes down). Springs at every head and every river's worth of
  lateral inflow downstream. No bank shaping. 8192 builds its terrain in ~13 s (gen 3: ~40 s). **Generator 5** also: a
  river never stands below the water it runs into (a mouth meets its lake or the sea at its level, and the reach above it
  too while the land is that flat); widenings grow nearest first and only onto tiles joined to the river (none
  stranded); springs read the flow network itself, lakes and sea passed through (gen 4 counted widenings and every lake
  tile as a share of a river, and a coastal river re-emerging from a sea-level flat as a new head: 114,715 rivers' worth
  of springs on a 2048 map against 423 for gen 3; gen 5 gives 467); a lake with less than a river's worth reaching its
  outlet gets the shortfall for its channel only, not as spring water. **Marsh** (`Terrain.Marsh`, `MarkMarshes`):
  land at a river's or lake's level within `MarshReach` (10) tiles, or dead flat a level above it within
  `FloodplainReach` (4): where slow rivers spill a little when they run high. `Biomes.At` makes it swamp (mud, willows,
  reeds) unless frozen: 90% of the land that floods after 3,000 ticks; 1-9% of the land by climate.

- **Thin walls (`World.EdgeInfo`, `WallMaterials`):** walls, doors and windows stand on cell edges, one level tall,
  so rooms keep their floor. Each cell owns its east (+x) and north (+y) edge: a `ushort` per cell in `Chunk.Edges`
  (allocated on first use; low byte east, high byte north), each byte kind (2 bits: wall, door, window) + material
  (6 bits: log, rubble, plank, stone block, brick: item cost, look, quality 0-2). `VoxelWorld.SetEdge` notifies both
  cells' chunks like a tile change (so connectivity, rooms, water and views follow); `EdgeRevision` for views;
  `ITileReader.EdgesAt` (and `TileBox` copies edges) so movement reads them on the world or a snapshot.
  **Gates:** doors laid side by side along a wall (drag the door tool) draw as one wide gate (`EdgeView` reads which ends of
  a door meet another door; `BuildingModels.Edge(..., joins)` drops the shared jambs and corner posts and runs the lintel
  through); each cell of it is still a door for movement and water.
  **Movement:** walls/windows block a move across them (doors don't); a diagonal is blocked by any of the four edges
  round its corner; a climb or drop crosses the edge at the upper of its two levels (a one-level wall can't be
  stepped over); symmetric (tested on random terrain). Rooms and homes split along walls. **Water:** each pipe has
  a `Sill`: the top of the watertight edge run from the bottom of the shared window (`Water.SillOf`), so a wall line
  is a dam that spills over its crest; a door is no dam. **Building:** `Constructions.PlaceEdge`/`PlaceOutline`
  (walls round a box)/`CancelEdge`/`Demolish` (instant, refunds); edge blueprints are delivered to whichever adjacent
  cell has floor (`Blueprint.Cell` = site, `EdgeCell`/`Side` = the edge) and built by builders like other structures;
  a door or window may be cut into a built wall (the wall's material comes back). Costs: wall 1 of its material,
  door 2 planks (bigger and stronger doors: Doors and gates below), window 1 glass. **Tool:** one wall tool (Build, Structures: a wall per material, doors & windows): click the edge for one piece,
  drag along it for a line, drag away from it to wall round a box; Ctrl removes (see ui.md). **Look:** `EdgeView` (stacked logs, rubble, plank panels,
  coursed blocks, brick; coping, corner posts, door leaves, glazed windows; blueprint ghosts). **Homes:** the shell
  (`HomeLayout.Survey`: outline closed by walls/doors/windows/rock, their tier vs expectation, windows) is a fifth of
  `Housing.Score`; wall materials count for liked materials. The old full-cell `TileType.Wall` (Tab order) stays
  for dams and embankments.
- **Floors and roofs (`World.CoverInfo`, `FloorMaterials`, `RoofMaterials`):** a byte per cell (`Chunk.Covers`): floor
  (plank, flagstone, tiles) low nibble, roof (thatch, shingle, slate, clay tile) high nibble; a roof stops climbs and drops
  through the air above its cell (`Movement.IsClimb`, `ITileReader.Roofed`; a roof change notifies the chunk like a tile), otherwise no effect on movement or
  water. A cell filled solid loses both; a floor whose ground is dug away goes. `Constructions.PlaceCover`/
  `PlaceCoverBox`/`ClearCoverBox` (refunds); built by builders from 1 item a cell. Tools: Floors and Roofs rows in
  the build menu (box), and Line (click an edge, drag along it: walls, doors or windows). `CoverView`: patterned floor
  plates; roofs a height field per level (vertex height = pitch x distance in from the roof's edge: hip roofs and
  ridges for any outline), drawn above their cell with `roof.gdshader` (sliced exactly at the cut, courses and
  staggered joints from world position) so a home's own level shows its interior; floor plates and stair flights are
  sliced like everything standing on the cut (people, stations, walls and room markouts show cells up to the view level + 1, and so do floors and stairs: the floor under what is shown shows with it, the next storey's floor is cut away; they were cut a level lower, which showed people and markouts of a storey without its floor). Name tags of people under a drawn floor are hidden. Furniture stays under one level.
  Home shell = walls .45 + floor .25 + roof .2 + windows .1 (`HomeShell.Score`); bare rock underfoot or overhead is
  humble, bare earth and open sky nothing.
- **Upper storeys (`TileType.Deck`, `StructureKind.Deck` / `Stair`):** a deck is an open cell with a built floor of its
  own (DF's constructed floor): standable whatever is below (`TileInfo.IsFooting`, like a stair), not solid, carries no
  rock (`IsStructural` false), not diggable (Demolish takes it down, leaving its boards below); its look is its floor cover
  (kept when the ground under it goes; taken with the deck). You can climb onto a deck's edge from the ground beside it
  unless an upper wall stands there. Decks cost `DeckCost` (2) of their floor material; built stairs `StairPlanks` (3).
  **Built from below:** `Blueprint.Target` is the cell built, `Cell` the site where materials go and the builder works
  (equal for every other kind): a deck is sited on the cell below it, a stair above the ground on the stair below it;
  builders stand round the target (`ReachableAround(Target)`, never in it). Upper walls, roofs and decks above may be planned
  on a cell whose deck or stair is only planned (`Constructions.WillStand`): their materials wait, since haulers only
  deliver to cells they can reach. `Blueprint.Target` is in snapshots from version 6 and in `StateHash`. **Houses
  (`Orders.Houses`, command `PlaceHouse`; the Auto-Structure tool, ui.md):** a box between ground tiles plus a storey count (1-6, sides up to 40)
  and windows a wall (0-`MaxWindows` 3: spaced evenly along each wall of each storey, kept off the corner cells of a wall of three
  or more and off the door's edge, fewer on a short wall; `Plan.Windows`; 1 glass each, cut before the walls):
  `Survey` lists every cell in the way (rock or earth, uneven ground, existing stairs or decks, a tree, a station, a
  structure or plan, no ground) and nothing is placed while anything is; `Place` plans, bottom up, per storey the stair
  (up / up-down / down, in the corner away from the door), the floor (laid on the ground floor, decks above), the door
  (middle of the first side with ground outside, skipped if the outline already has one; placed, with the windows, before the
  walls so they leave its edge) and the walls (`PlaceOutline`, existing walls kept); then the roof over the top storey wherever no rock
  is overhead. Homes count a deck overhead as a roof of its floor's tier. Water still passes through decks.
  **Adding a storey (`Houses.SurveyStorey`/`PlaceStorey`, command `AddStorey`; the Add Storey tool, ui.md):** a box over a
  building; the new floor stands one level over the highest roof (built or planned) in the box's columns
  (`Houses.StoreyLevel`). It may be bigger or smaller than the storey below, as long as every deck is held (below).
  The way up: a stair on the storey below inside the box is carried on up (a top-of-flight `DownStair` rebuilt as
  `UpDownStair`: `CanPlaceStair` lets a built stair be rebuilt to lead more ways, and a planned one is replanned), else
  a new flight from a ground-floor corner under the roof (most walls round it, clear of parts and plans); its top
  `DownStair` on the new storey. Decks are planned over the storey below first, then out along the jetties; a deck
  with no floor under it (out over a drop) is built from the deck beside it (`Constructions.DeckSite`: below, else
  +x, -x, +y, -y). Walls round it with windows (`WindowEdges`), a roof over it, dormers along its sides (`DormerCells`,
  0-`MaxDormers` 3 a side, off the hips). **The roof moves up:** a planned roof under the new floor is dropped at once;
  a built one comes off as each deck or stair goes in over it (`ColonySim.RaiseRoof`, its materials left at the site),
  so a smaller storey keeps the old roof round it (drawn as a lean-to, rendering.md). Stairs put in over a laid floor
  take its place (the floor comes back). Survey conflicts: anything in the way at the new level (as for houses),
  ground under a cell, no headroom, no way up, a cell nothing can be built from, a deck not held, or no roof under any
  of it ("no building under it").
- **Building out over air** (`Constructions.PlaceCoverBox`, `DeckSite`, `BlockSite`): a floor box that reaches over a drop
  lays decks where there is no ground (in passes outward from the edge, each built from a standable cell beside it, an
  air neighbour at the same level included), and stone blocks reach out from rock or a planned block beside them (built
  from a standable neighbour, else from the top of the block that holds them; the tool keeps a side-face click over a drop
  at that level). The lip of a drop bears a floor (`DeckSupport.Bears`: rock beside the cell under it). A playtest could
  not build out over air at all.
- **What holds upper floors up (`Orders.DeckSupport`):** a storey's floor is its decks and stairs plus the cells over a
  roof one level down (the attic's ceiling joists), built or planned. A floor cell **bears** when the cell under it is
  rock or stairs, has a wall/door/window on an edge or meeting a corner (`EdgeAround`: the cell past a building's
  corner rests on the corner post), or rock is beside it. A deck is **held** when it bears, when its row or column of
  floor reaches a bearing cell on both sides within `MaxRun` (48) (a span), or a bearing floor cell lies within
  `MaxOverhang` (1) of it each way (a jetty on beams, its corner on a dragon beam): so an upper storey juts out up to
  two cells past the walls below. Planned walls, stairs, decks and roofs count, so a building going up never falls
  half-built. **Giving way (`AfterRemoval`):** after a dig (`ColonySim.CheckSupport`) or a `Demolish` that took
  anything, the built decks along the rows and columns through the change (its level and the one above, `MaxRun` + 1
  each way; a box checks the band round it) are checked; a deck no longer held falls (its boards and roof dropped on
  the floor below, its dormer gone, the walls on its edges with nothing left beside them down too) and the ones around
  and above it are checked in turn (at most 4096 a time); one notice says how much gave way. Decks placed one at a
  time with the deck tools aren't checked when placed. `DeckSupport.JutsOut` tells the view which decks jut out past
  the storey below (the cell under one comes out from under the building some way without crossing a wall).
- **Dormers (`Constructions.Dormers`, command `SetDormers`; the Dormers tool):** a set of roofed cells with a dormer, for
  looks only (free, no builder): needs a roof built or planned; goes when the roof does (`RoofGone`: `ClearCoverBox`,
  `CancelBox`, a raised roof, a deck giving way). Saved in snapshots (v57) and in `StateHash`.
  `Chunk.StairCount` lets `VoxelWorld.AllStairs` skip chunks without stairs (`CoverView` draws a flight of steps in each
  stair that leads up).
- **Waterworks:** `Orders.Constructions` holds single-cell blueprints (walls from 1 stone; water wheels and
  pumps from planks) built like room parts (haulers deliver, Designations-labor builders build;
  `ColonySim.CompleteConstruction`). Walls stack on wall blueprints, so dams rise level by level; a wall is
  `TileType.Wall` (digs back out as stone). `Fluids.Waterworks`: a wheel's power = water flowing through its
  cell per step / `FlowPerPower` (hang it in a waterfall: wheels may mount on a wall); pumps lift water
  straight up in stacks (`PlacePump`, `Constructions.PlacePump`, `Pump.Stack`): the bottom body stands on the bank a level
  above the water and dips an intake elbow into the cell ahead and a level down (`Pump.Intake`; `CanPlacePump` wants it
  open), a body stands on it for each further level (up to `PumpStackMax`, 16; built from the bottom's cell like a pipe
  riser), and an outlet elbow behind the top body pours out there (`Pump.Outlet`) or into a pipe beside any body. The
  bottom body is the stack's head (`Waterworks.HeadOf`, `Heads`, `Bodies` counted when anything changes): it draws a
  pump's power a body and moves the water; consoles, Inspect and `SetPump` work the head. The pump tool places one by
  pressing on the bank, raising the view a level (Z/X) for each level to lift while held, and letting go; the stack's ghost
  rises with it (`DesignationTool.PumpPreview` → `WaterView.ShowPumpPreview`). Pumps of old saves (not stacks) still lift
  from their own cell to the cell ahead and a level up (snapshot 91 keeps which is which). While placing one, its model stands at the cursor as a green (or red)
  ghost turned the way the click will build it (R turns it; a wheel hung on a wall takes the wall's line:
  `DesignationTool.StructurePreview` → `WaterView.ShowPreview`); power is one pool per colony (its wheels, pumps and conveyor belts; all run at the
  share the wheels cover). Farm plots within 2 tiles of water grow 1.5x as fast (`Farms.Irrigated`).
  **Boilers** (`Fluids.Boiler`): a coal boiler (`StructureKind.Boiler`, 10 bricks) makes `BoilerPower` (25) while it burns,
  and fires only while its colony's wheels and magma boilers fall short of the demand, one firing a water step, so a banked
  fire keeps; a charcoal is `BoilerStepsPerCharcoal` (120) firings, the firebox holds `BoilerFuelMax` (10). Haulers keep it
  fed once it is half empty (`Colonist.TryFuelBoiler`: the nearest charcoal, promised on its way, `Boiler.Incoming`; hauling
  trains nothing). A magma boiler (8 iron ingots) gives a steady `MagmaBoilerPower` (30) with no fuel, but only within
  `MagmaReach` (12) levels of the bedrock (`Waterworks.DeepHeat`). **Pipes** (`StructureKind.Pipe`, a plank a length;
  `Waterworks.AddPipe`): a pump with a pipe of its colony beside a body or at its outlet sends its water along the run
  instead of out of its outlet, out of the run's far end (`PipeEnd`: the cell most lengths away along it, cached by version),
  poured into the open cell below the end (`Waterworks.Pour`; over rock, at the end itself) so it fills the level below.
  **Chained pumps:** a stack that draws from a pipe of its colony (`Waterworks.FeedOf`, `Fed`) lifts what the pipe brings,
  not the water below. Where it draws from is one rule (`Waterworks.FeedCell`) shared by placing, lifting and drawing, so
  what connects never depends on the order things were built in: a pipe in its intake cell (ahead and a level down); else a
  pipe under it (a stack may stand on a pipe's end, `CanPlace`); else, where the intake cell is solid, a pipe straight ahead
  on its own level (a run laid up to its front). `CanPlacePump` counts planned pipe too, so the pipe can be dragged first
  and the pump set on it before either is built. The feeds are looked at again when the ground changes (`FeedsMoved`, by
  the world's revision): an intake dug open turns to the water there. Demolishing any body of a stack takes the whole stack
  down (every body's planks left, bodies still planned over it called off), so no half stack is left standing on air
  (protocol 132). A run that reaches it feeds it: a run that reaches it feeds it (`Feeds`, the nearest such intake along the run), and the water goes on
  up it and out of its outlet or its own pipe, pump after pump (`Lift`: the slowest link sets the rate, a stopped pump stops
  it; each pump in the chain draws its power and counts the water as `Pumped`), so pumps set on pipe ends carry water as high
  as they are stacked. Drawn joined: an outlet over a pipe runs on and drops into its joint, an intake over a pipe's end drops
  into it (no strainer), one standing on a pipe drops through its foot into it, one fed by a pipe ahead runs out level into
  its joint (the pipe draws no stub of its own there; `--works-feed --works-look=feed`), a pipe beside a casing reaches right to it with a brass collar (`--demo=works --works-chain
  --works-look=chain`); a pipe off the ground stands on
  a pipe below (a riser up a shaft, built from the column's foot). **Runs:** the tool lays pipe by dragging: pressed where the
  run starts, the run to the cursor shown while held (along x, then y, then up or down; a ghost length a cell, red where it
  can't go), laid in one command on letting go (`PlacePipeRun`, `Constructions.PlacePipeRun`; protocol 130). A stretch of
  the run over open air up to `Balance.PipeSpanMax` (5) long, held at both ends by lengths that stand (or pipe beyond the
  run's end), spans the gap, built out from the nearer held end; a wider gap is left unpiped and the tool says why. The run's own end may jut out
  over open air up to `Balance.PipeOverhangMax` (2) past its last held length, built from that length: a spout over a pit
  or a cistern (protocol 131). Dragged out over lower ground, the run stays on the level it was started on (the cursor read
  on that level's plane, not the floor it hits), so it reaches out over a pit instead of diving to its bottom. **Pouring:**
  water leaves a pipe's end into the open cell under it and fills that level, and any below it, to just short of its top
  (`Waterworks.PourGap`, still 7/7): a pipe on level 70 over a pit fills level 69 to 7/7 and never wets level 70 (filled
  to the brim, a level spilled a film onto the floor above). Boilers and pipes are saved and hashed (snapshot 82).
- **Drawbridges (`Orders.Drawbridges`, `StructureKind.Drawbridge`, commands `PlaceDrawbridge`, `SetDrawbridge`):** placed on a bank facing a
  gap (R turns it), up to `DrawbridgeMaxWidth` (20) lanes wide side by side, each lane spanning the open cells ahead to
  its own far bank, up to `DrawbridgeMaxSpan` (20) (`Drawbridges.Survey`, `SpanAt`). One entity, one blueprint per lane
  at its hinge (`Blueprint.Material` = `LaneCode`: span, stuff, bands; code 0 = an old 16-plank bridge). The build menu
  (Structures, Drawbridge) sets the width and the stuff: wood, banded wood (planks, then iron bands), stone or iron
  (`DoorMaterials`); each lane costs `DoorCellCost` per span cell. Lowered, the built lanes are decks at the walkers'
  level (planks, flagstones for stone and iron); raised (Inspect a cell of it: Raise or Lower), the decks go (what lay on
  them falls) and the leaf stands up at the hinge (`WaterView.DrawbridgeNode`, drawn per stuff). Raising waits until no
  colonist or animal stands on the span. It holds out `DoorCellHp[stuff]` × √cells; raiders batter a raised one (see
  combat.md) and, broken, it crashes down lowered and can't be raised again. Demolish takes it down, its stuff left at
  the hinge. Saved with its lanes and state (snapshot 84). **Rectangular, like a dwarf's:** every lane must reach the same
  length (`Survey` refuses a ragged far bank: straighten it or build narrower). **Sliding** (`Drawbridge.Retracts`, the
  build menu's "Works by" option, `PlaceDrawbridge(..., Retracts)`): it withdraws into its bank instead of standing up;
  drawn back it shows only its deck's end on rails and two gears, and leaves no leaf to batter (`Gates.BarrierFor` skips
  it: raiders must find another way). Snapshot 85.
- **Doors and gates (`Orders.Gates`, commands `PlaceGate`, `SetGate`):** the door tool's build-menu options set a width and
  height (1-20 each, `GateMaxSide`) and a stuff (wood, banded wood, stone, iron). A 1x1 wooden door is the plain edge
  door; anything else is one `Gate` entity over W×H edge cells (edge bits `DoorGate` + stuff, `DoorBands`, `DoorShut`).
  Each edge cell is its own blueprint, its materials (`DoorCellCost` per cell, `DoorBandIron` more for banded) piled at
  its column's foot; a row waits until the edge below it is built (`Constructions.Waits`), so it rises from the bottom.
  Banded wood is built twice: planks, then iron bands. Open, it's a door for movement; shut (Inspect: Shut/Open,
  swinging waits for no one in the way) it blocks like a wall. Never a dam. Health `DoorCellHp[stuff]` (300/700/1200/2000)
  × √cells × the built share; raiders batter it (`Gates.Strike`), broken it falls leaving a quarter of its stuff.
  Cancelling or demolishing any edge of it takes the whole gate. Drawn by `WaterView.GateNode` (jambs, lintel, leaves
  per row swinging toward the builders' side, bands and rivets); saved in the `gates` section (snapshot 84).
  **Barred doors** (`BarDoor`; Inspect a plain door: Bar/Unbar): a plain 1x1 door barred (`Gates.Bar`, edge bit
  `DoorShut`) blocks like a wall, your own people too; raiders shut out batter it (300 hit points, `Gates.Strike(Bar)`),
  broken it falls and leaves a plank. A bar on a door that is no longer there is pruned. Saved in `gates` (85).
- **Consoles (`Orders.Machinery`, `StructureKind.Console`, command `WorkConsole`;
  `ColonistTask.Operate`):** a bank of levers and cranks of `ConsoleGears` (4) wooden gears in one cell. **No linking:** as
  soon as it stands it works every machine of its colony within `ConsoleReach` (48) cells across and `ConsoleReachUp` (12)
  levels: gates bigger than one cell, drawbridges, pumps and net traps (`Machinery.Within`, named as `MachineLink`s;
  `Machinery.Worked`). Plain doors and doors of one cell are barred or shut by hand from their own Inspect (`BarDoor`,
  `SetGate`); `WorkConsole` refuses them. Click it (any machine: console, trap, pump, door, gate, drawbridge is
  picked as `PickMachine`) and Inspect lists them with their state and a switch each, the name the player gave
  it and a **Show** button (the camera goes to it and `SelectionView.Flash` lights a pulsing box round its cells for four
  seconds, the selection kept). **Names (`LabelMachine`, `Machinery.LabelOf`, at most 32 characters):** a gate, drawbridge,
  pump or trap is named from a field in its own Inspect, keyed by id (by cell for a pump); names of machines gone are dropped
  at the next naming (snapshot 90); a trap's own Inspect asks the
  nearest console in reach (`ConsoleFor`). A switch asked of it (shut/open,
  bar/unbar, raise/lower, start/stop, let out) waits in `Pending` until a colonist on Construction work walks over
  (`TryOperate`, at its Construction priority) and works it for `ConsoleWorkTicks`; then every switch asked is thrown at
  once. Working it trains Engineering (`XpOperate`). Pumps can also be stopped from their own Inspect (`SetPump`,
  `Pump.Off`: no demand, no water moved). Taken down, its gears are left (and its operator goes home). Saved in the `machinery` section (snapshot 85; 86 dropped the link lists; 87 the operator).
  **Operators (`SetOperator`, `Colonist.OperatorOf`):** Inspect's **Post an operator** sends a folk of the colony's nearest
  hall with folk in it (`Machinery.Post`); like a levy it is still counted in its hall, has no needs and a levy's frail pool
  of health, and stands at the levers under arms and at ease (drafted, never moved with the squad, `OrderDuty` at the
  console). Every `OperatorRoundTicks` (20) at its post it throws whatever is asked at once (no colonist walks over; `TryOperate`
  leaves a manned console alone); while foes of a people at war or beasts of prey, ravagers or any beast on the attack (not
  kept or caged) are within `OperatorWatch` (20) cells it shuts the gates and raises the drawbridges in reach (`AutoShut`,
  never plain doors: barring them would shut its own people out) and opens them again after `OperatorCalmTicks` (900) of
  quiet; and about one day in fourteen (`OperatorBlunder` 0.07, a hash of the day and ids) it pulls the wrong lever: a random
  machine in reach flips (a gate, a drawbridge, a pump, or the beast in a trap let out), told as news. It stays until sent home
  (**Send home**: back into its hall's count) or until it dies or is taken: its hall loses a folk and the console has no
  operator until the player posts another by hand (`OperatorLost`, told as news). The draft command leaves operators out.
- **Dowsing (`Orders.Dowsings`, commands `Dowse`, `ReadDowse`, `CancelDowse`; `ToolMode.Dowse`, Shift+N or Orders > Digging; `DowseWindow`,
  `HazeView`):** the rods tool (dwarves' dowsing rods, aliens' sounding fork, kaijin's tide rods) clicks a floor someone can
  stand on with rock over it (`LayerOf` deep: never under the open sky); one dowsing at a time per colony. A colonist on
  Mining work walks there (`ColonistTask.Dowse`, tried first at its mining priority) and holds out the rods: the pull is
  felt then (`Dowsings.Pull`: every lode cell within the radius summed as a direction, weighed by nearness, whole numbers)
  and the reading opens for the player. It has three parts, each scored: **the bearing** (the cave floor from above inside a compass
  ring, the dowser seen from high above: it turns with the mouse, the rods spread apart away from the pull and swing shut and cross
  facing it; a click marks it), **the depth** (a cut through the layers of rock, the dowser side on in its gallery: the
  mouse runs a listening line up and down a gauge from above to below, and the crystal plumb under the crossed rods swings
  wider, circles and glows as the line nears the pull's pitch) and **the hum** (a waveform lane: pulses of the pull, gold for
  ore and blue for hollows, ring along toward the rods' mark; a click as each reaches it catches it, words rise, a bead
  each marks caught and missed). Drawn as flat illustrations, antialiased shapes outlined in ink with the words in
  glyphs (they were glyph scenes and a pixelated 3D scene, too noisy to read), textured in the map's ASCII look: the rock
  carries a grain of characters (a height field lit from the top left, bright strokes on the slopes to the light, dark on
  those away, the flats bare), and the dowser is the colonist themself, not a stand-in: its own models (`ColonistView.Figure`:
  body, head and features, limbs, cape and armour in its colours and skin, arms out holding the rods) rendered off screen
  and drawn in characters as the portraits are (`FigureArt`, through `FacePainter.PaintSamples`; no cell filled, so it
  stands on the rock), from above in 24 turns as it faces, from the side in the gallery; the rods and plumb stay drawn
  shapes, held in its projected hands; `--dowse-freeze=SECONDS` holds a jumped
  part's clock still for screenshots. The score is 40% bearing, 30% depth, 30% hum
  (0..100), sent as `ReadDowse`. The reading (`Dowsings.Read`, `Survey`) reaches `DowseRadius` (48; was 16) plus a level of the
  dowser's Dowsing level, all round the spot, above and below; precision = 4/5 of the score + 2 a level + 4. The sphere is
  cut into blocks, 2 to 6 cells by precision inside a third of the radius, twice that to two thirds, four times beyond: a block with any lode cell
  (ore, minerals, gems) leaves a yellow haze, one with an eighth or more of cells open, under the surface, unseen and not ground the colony can walk to from the dowser (the shaft dug to get there never reads as a hollow), a
  blue one, each shaken off its block's middle by how hazy the reading is (a hash). Up to `DowseMaxHazes` (2400) a reading;
  a colony keeps its newest `DowseKept` (12) on its maps (Call it off / `CancelDowse` wipes one). `HazeView` draws them as a prospector's map on the cut: flat tiles the size of their block with a bright rim and hatched fill (gold lodes, blue hollows), brightest where the view cuts through a block, fading over `HazeView.BelowCut` (8) levels under it, none above the cut (slice down to follow them); before, they were
  soft additive clouds seen through the rock, which ran together into a fog; the spot a dowser is
  going to is ringed brass. Put down, the reading waits (picking the tool brings it back); after `DowseWaitTicks` (half a day)
  a rough reading is taken anyway (`DowseUnheededScore`, 20). A reading teaches Dowsing by its score
  (`Balance.XpDowse` x 0.3..1), nothing at a spot within half a reading's radius of one read before. Saved and hashed
  (snapshot 83); after a load the dowser has to walk there again.
  **The rods come a grade at a time** (the user's call: not there at the start; earned by the production tree and the
  nobility; `Dowsings.Grade`): **0**, no rods: the tool is locked (dimmed "locked" in Orders > Digging, a click says why;
  `Dowse` refuses with how to get them). **1**, the first **dowsing rods** made (`dowsing_rods`: Forge, anvil, unskilled, 2
  copper ingots and planks; aliens' sounding fork, kaijin's tide rods): caves only (the user's call: caves first, ore is little use early and a cave may hold some), `DowseReach[1]` (40; 16 at first, but caves are big and few: a playtest across three maps found one within 16 of a spot under 5% of the time, within 48 about a fifth, more the deeper) + a level, a reading with none saying to try deeper, the pull the bearing and depth answer summed over unseen cave cells; the hum
  rings only blue. **2**, the first **attuned rods** made (`attuned_rods`: alchemist's attunement circle, Scholar, a pair of
  rods, resonant crystal and silver; dwarves' runed rods, aliens' resonance fork, kaijin's singing tide rods): `DowseReach[2]`
  (44) and ore felt (the pull is the lodes'). **3**, while a noble of `DowseCharterTier` (2) or higher holds a title on top of attuned rods (the
  surveyors chartered; lapses with the title): the full `DowseRadius` (48) and `DowseCharterSharp` (+10) precision. Grades 1
  and 2 are the best rods ever made by the colony (`Dowsings.Produced`, from a worker's batch or a guild's; a colony's own,
  announced), never lost; each dowsing keeps the grade it was read at (`Dowsing.Grade`). The tool's text says what the
  rods read now and what the next grade wants (`NextGrade`). Dev mode: `DevRods` (the Dev window's rods row) sets a grade as
  if made (3: chartered whatever the nobles). Saved (snapshot 94: older saves keep attuned rods, as they had them).
- **Waterfall mist (`Fluids.Mist`):** a coarse field (4x4-column cells: density 0..4000, `Full` = 1000, and the level
  it hangs at). Falls of 1.5+ levels (`Water.Falls`) feed the cell they land in: sqrt(strength) x drop (up to 12) x
  `Balance.MistPerFallLevel` a second, so a trickle hazes its foot and a river over a cliff raises banks. Each water
  step re-reads one of 40 bands of block rows (a fall's feed is re-measured every 8 s and stands meanwhile; ~0.13 ms
  a step on a 2048 map with 2800 awake water blocks); every 5 steps (1 s) the field spreads: feed added, `MistDecay`
  per mille lost, `MistSpread` per mille passed to the 4 neighbours weighted by `Mist.Wind` (a hash of the time, a new
  heading every 150 s), settling at their ground (up a step, down a ledge, never into rock). Only cells holding mist
  are touched (a sorted list: canonical order, deterministic). Densities add up, so many big falls make wide, thick
  banks; stopped falls thin away within a minute. Colonists in mist (`Mist.At` >= `Felt`) count its seconds toward
  the day's mood (people.md). Saved in snapshots (v11) and in `StateHash`. Drawn by `MistView` (rendering.md); a
  future beauty system can read the same field.

- **Cave-ins (DF-style):** a solid tile is supported if face-adjacent solid tiles connect it to z=0. After a
  dig (`ColonySim.CompleteDesignation` -> `World.CaveIns`), each unsupported neighbouring mass falls as one
  rigid piece until it lands; designations on it are cancelled; colonists ride it down or pop out on top.
  Masses over `CaveIns.MaxMassTiles` count as self-supporting. Any code removing solid tiles should go
  through `CompleteDesignation` or call `ColonySim.CheckSupport`. Whoever the falling rock passes through is crushed
  (`ColonySim.Crush`: colonists through their bodies, beasts by their health; `injuries.md`, Cave-ins and falls), and
  those riding the mass down take a fall.
