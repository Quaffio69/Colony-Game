# Performance architecture

How the game stays fast on big maps (2048x2048x384 default, 4096 measured): the camera window, meshing, reachability, jobs, pathfinding, change tracking, the far view, water stepping. Read before touching rendering throughput, pathfinding, connectivity or the water step.

## Performance architecture

- **The views follow the camera; their cost depends on the view, not the map.** Main projects the four screen corners
  onto the ground each frame (`MainRender.UpdateWorldWindow`) and calls `WorldView.SetView` (centre, near radius, reach,
  eye, tiles per art pixel). Terrain sections exist only on the 256² **near blocks** the near window touches (capped at
  `MaxNearRadius` 1024 tiles; kept `RetainMargin` further for panning back, freed beyond; blocks outside the window
  aren't meshed, and requeue their sections on return). A near block draws its sections once every one is meshed and its
  level-0 far block exists, so panning shows coarse ground first, never holes. Water sections (WaterView) exist only on
  shown near blocks; which water blocks there are wet is cached until `Water.WetSetVersion` or `WorldView.ShownVersion`
  changes; the water cut cap patches those blocks only. Flora regions exist only within `WorldView.FloraReach` (where
  far blocks stay level 0: under 3 tiles an art pixel; capped at 4096), nearest first. The 40 ms "loading" meshing
  budget applies only until the first view is complete; later big zooms mesh at 6 ms a frame behind the far blocks.
  At 4096, 1440p: close 2.1 ms, 60 tiles 4.6 ms, whole map 2.3 ms (were 11 ms with 26 ms p95, 12 ms, 21 ms); 6k sections
  instead of 393k; 0.5 GB VRAM instead of 2.4 GB; water meshing 0.25 ms a frame instead of 5.7.
- **Rendering:** 32x32x16 sections, greedy-meshed (`Meshing.SectionMesher`) on the thread pool from
  main-thread `TileBox` snapshots; uploads are budgeted per frame. The view-level slice is a shader
  discard plus a texture-driven cap quad, so changing level never re-meshes. The cap texture (`Meshing.CutCap`, one byte
  per column: what the cut shows, or fog) is refilled on each level change across threads, in Core (optimized): 6 ms on a 2048 map, where the game-assembly loop took 110 ms a level (`--level-sweep`).
  The cap lives in tiles (`game/scripts/CapTiles.cs`: 512² tiles, more per side on maps past 8192, in a Texture2DArray),
  and a level change fills by 64² blocks: those round the camera at once, then those in sight (within the far reach or
  the view's footprint) 3 ms a frame, nearest first (`ContinueCap`); blocks out of sight wait until they come into view.
  Its reads peek at evicted chunks (`VoxelWorld.CopyBox` with a peek cache: generated, read, dropped) instead of bringing
  them back: filling a whole 12288 map at every level change regenerated every evicted chunk on three levels, seconds of
  frames and gigabytes kept. An upload sends only the tiles that changed. Uploading the whole map-sized texture made a level change 70 ms on 8192; now 2.5 ms
  (2048: 2.2). 4x MSAA.
- **Big maps (8192, measured 2026-12-18 at 1440p, `--pan-sweep`):** iso rendering itself is cheap at every zoom (1-4 ms;
  perspective close-up ~8 ms), so hiding ground under fog would have saved little. The spikes came from CPU work that
  grew with the map:
  - *Water textures:* the water cap and clear-water maps were map-sized (64 MB + 256 MB on 8192) and re-uploaded whole
    on every change. They are now 256² tiles in Texture2DArrays (`WaterTiles`, with a one-texel-per-tile page map read by
    `water_cap` and `post_color`), and only blocks with water get a tile. Close zoom at 1x: 7.1 ms avg, 33 ms p95, 85 ms worst
    became 3.5 / 3.7 / 4.0.
  - *Water pressure:* `Pressurize` walked every flooded region on the map each step (10 ms); now only regions on or beside
    a live block (0.35 ms). The awake lists are split and sorted only when out of order. Tick on 8192: 3.5 ms became 0.8 ms.
  - *Sim pacing:* the game runs ticks for at most 6 ms of a frame (`SimFrameMs`) and drops the rest of the backlog, so
    10x never piles up (was 130 ms frames on 8192, now 3.7 ms). Reforestation spreads each round's draws over its 480 ticks.
  - *Far sampling:* sky islands tripled the level-0 sample cost. `FarMesher.ColumnTopBelow` skips open uniform chunks whole,
    `SkyIslands.Column` exits early away from any island, `SkyIslands.Precompute` fills the island cache on a background
    thread after load (sampling now runs on workers: see below).
  - *Material sweep:* `GameLooks` restyles new nodes once a second; cover and weather now join `SweepSkip` (they set their
    own materials), so the sweep went from 10-20 ms to under 5.
  `--sim-profile` (per-phase tick times in the zoom sweep) and `Colony.Bench -- profile` find sim costs; `--stutter-log=MS`
  prints the world view, water and GPU share of each slow frame.
- **Zoomed all the way out, and zooming (8192, 2026-12-18, `--pan-sweep=max`, `--zoom-ramp`):**
  - *Far blocks are sampled and meshed on workers.* A coarse block spans up to 4096² tiles; sampling it on the main thread
    (the 0.5 s refresh) hitched 20-34 ms twice a second while panning out (worst 77 ms; now 5.8). `SampleFar` hands the
    sample, the quads and the `ArrayMesh` itself to a worker (Godot builds resources off the main thread; the renderer
    is thread-safe) and the main thread only hangs the mesh. The sample only reads the world: an edit meanwhile marks the
    block dirty (`OnChunkChanged`), so a torn read is redrawn, and a read that trips over a change throws and is sampled
    again. At most 3 blocks are out at once (8 while loading). Section meshes are also made on the workers: packing and
    compressing vertices on the main thread was 10-28 ms a frame while zooming.
  - *The sample itself:* coarse cells read their rows in parallel (`FarMesher.SampleSparse`), woodland comes from
    `Nature.TreeCounts` (ground trees per 4² and 32² columns, cached per flora region and recounted when its version
    moves, instead of walking a block's millions of plants), and column walks start at `VoxelWorld.ChunkColumnTop` (the
    highest chunk that may hold anything but air, an upper bound raised by `Set`) instead of falling through the sky. A
    level-4 block: 62 ms to 8 ms. Coarse blocks refresh seldom (8 s at level 2, doubling a level); edits still dirty them.
  - A 6 s zoom from close to the whole map and back: p95 16 ms to 4 ms, worst 100 ms to 30-60 ms (10 s: p99 8 ms).
  - *Stairs and vines:* `CoverView` rescanned all 6.3 million chunks for stairs every 0.5 s while anything was dug or
    built; it now follows `ChunkChanged` (one full scan per world).
  - *Reach below the pivot:* far blocks are picked within a circle round the pivot, measured where the screen's corners
    meet a plane at the pivot's height. With the pivot on a sky island or a hilltop at a low pitch, the land seen past it
    lies far below that plane, 1000+ tiles beyond the circle, and showed as empty sky in big squares. `UpdateWorldWindow`
    also passes the screen's footprint down to the sea (or the cut, if lower) as a convex polygon, and `SelectFar` takes
    the blocks in it too: a strip along the view (a handful of blocks), not a wider circle.
- **Memory (8192):** the process held 13.6 GB. Generating a world leaves gigabytes of scratch in the oldest generation,
  and the game allocates too little afterwards for the collector to run a full collection, so it was never handed back:
  `CompactHeap` (MainWorldGen) runs one full compacting collection where a new or loaded world is finished, behind the
  loading screen (1.7 s on 8192; 8.1 GB after, 4096: 4.4 to 3.0 GB). `WatchHeap` starts a background full collection
  when the heap grows 2 GB past its last level (far meshes leave megabytes of large-object garbage each). Live data on
  8192 is 6.3 GB: chunk tiles 1 GB, water 1.65 GB, connectivity 0.9 GB, terrain maps ~0.6 GB (kept: reforestation and
  the civilizations read them), sky caches 0.4 GB, flora 0.37 GB. Water no longer keeps a map-sized copy of the natural
  water level (read from the terrain, 256 MB) and makes `Confined`/`Press` only for blocks a flooded region reaches
  (255 MB). `-- mem` lists the biggest arrays reachable from the sim by field. The HUD's RAM is the process working set.
- **Reachability:** `Navigation.Connectivity` labels per-chunk regions, links them, and union-finds
  components; only changed chunks relabel. "Is this job reachable?" is a component compare.
- **Jobs:** `Orders.JobBoard` caches each designation's work spots and their components; colonists only
  path to jobs in their own component, nearest first.
- **Pathfinding:** hierarchical: BFS over the region graph gives a chain of regions, then A* restricted to it
  (widened by one ring; on a snapshot of its bounding box only for long corridors). Long trips go in legs
  (`Colonist.LegRegions` regions each, next leg planned on arrival), so no single search is huge and a
  cross-map trip never stalls a frame. Colonists share a per-tick node budget (`PathNodeBudgetPerTick`).
- **Deep worlds are cheap:** a `Chunk` whose tiles are all one type stores no array (`IsUniform`), so deep
  rock and sky cost almost nothing; the generator writes them uniform directly. Render sections buried in
  solid rock are skipped without snapshots. `Connectivity` iterates only chunks that have regions.
- **Change tracking, not scans:** `VoxelWorld.ChunkChanged` fires for every chunk whose version changes.
  `Connectivity` relabels exactly those chunks, `JobBoard` re-checks work spots only near them (other jobs
  just refresh component ids), and `WorldView` keeps a dirty-section queue and patches only changed cap
  chunks. Nothing scans all chunks/sections per tick or frame. Components are a BFS over the CSR region
  graph (~2 ms at 2048, 156k region edges).
- `Colony.Core` compiles with `<Optimize>true</Optimize>` even in Debug: the Godot editor runs Debug, and
  unoptimized meshing made startup ~3x slower. Keep it that way.
- Default map 2048x2048x384 (tectonic generator, `-- map`: landform 0.5 s, fine height 0.3 s, rivers 0.4 s, lakes 0.8 s, ground 0.6 s; 4096 ~7 s, 8192 ~35 s of terrain, the fine hydrology most of it; generator 15's noisy flood of flats and meander pass add ~0.2 s at 2048, ~1 s at 4096): gen ~4 s (terrain 2.6 s, connectivity 0.8 s; water settles in the background ~5 s). First generator, 4096: gen
  ~11 s (terrain 6.3 s, connectivity 2.1 s, water settling 18 s in the background); 8192: terrain 31 s, connectivity
  8.8 s, settling 75 s. Generation (whole-map hydrology and settling) is now what limits map size. Measured 2026-12-19
  (`-- gen`, civilizations on): 2048 10 s (water 4.3 s of it), 4096 29 s (water 16.8 s), 8192 100 s (water 60 s, 11.8 GB
  peak), 12288 250 s (water 155 s, 22.5 GB peak); trees are 0.1 to 10 s of it. The game on 12288 (Immense, the largest
  New colony offers): 96 fps at the colony, 12.4 GB after the loading screen compacts the heap (18 GB before); 5.1 GB
  since far land and water are let go of first (2026-12-24, 316 s to make from the menu, ~15 GB at the peak). Use
  `--size=1024x1024x384` for faster iteration. **Core memory** (`-- mem SIZE`, after 40 steps): 4096 1.37 GB (was 3.67:
  tiles 1.1 GB -> 232 MB, connectivity 1.1 GB -> 0.2 GB, water 920 -> 412 MB); 8192 was 15 GB before these. 2026-12-19
  (by `-- mem`, 1630 -> 1265 MB at 4096; generation's peak by `-- gen`, 2880 -> 2150 MB; state hashes unchanged, played
  and reloaded too): water pipes keep no sills where no pipe is walled and their back index rides in the link (the peak
  is the whole map's water settling with pipes everywhere); still, out-of-play blocks drop their flows and shown
  volumes when Prepare can make them again exactly; spans' `Start` a ushort; sky island columns in 16x16 pages only
  where islands are (96 MB of map-sized arrays at 4096); terrain `Surface` a short, `Marsh` a bit, `FlowDirection`
  dropped once the sim is made; connectivity keeps each (region, cell) move out of a chunk once (links 134 -> 56 MB);
  chunks keep walls, coverings and unseen cells in a side object made with the first (28 bytes of every chunk). The fog
  of war (rendering.md) saves drawing only (at 4096 by the landing, `--bench`: process 2860 -> 2719 MB, video 684 -> 638
  MB, close-in triangles 1.6M -> 0.73M); the sim keeps the whole world, so its memory is as before:
  - **Tiles** (`Chunk`): uniform chunks store nothing; others pack 1, 2 or 4 bits a tile against a palette of up to
    2/4/16 kinds (most chunks hold 4 or fewer: air, grass, soil, a rock), widening on a write that needs room (bytes past
    16 kinds); `Compact` narrows; readers copy runs (`CopyRun`); snapshots keep a byte a tile (old saves load).
  - **Connectivity** (`ChunkNav`) exists only for chunks with walkable regions; labels are a bit a cell for one region
    (512 bytes), a byte up to 255 regions, 16 bits beyond; cell links are packed longs (region << 48 | cell key).
  - **Water** blocks out of play drop their pipes and pack (see world.md).
  - **Land nobody is near isn't kept** (2026-12-23, `-- mem 4096`: 1265 -> 536 MB managed; tiles 272 MB -> 0,
    connectivity labels and links 127 -> 32 MB, water 321 -> 74 MB). Every `ColonySim.EvictInterval` (32) ticks
    `EvictFar` takes a slice of the map (1/32 of the chunk columns; a full pass every 1024 ticks) and, outside the columns
    kept (within `EvictKeepColonist` (4) chunks of a colonist, `EvictKeepSite` (6) of a civilization site's heart: they
    live and build there, so their ground stays as it is and they simulate normally), **evicts** every chunk not
    changed since generation (`VoxelWorld.Evict`: not in the snapshot's modified set): its tiles go, its counts, walls,
    coverings and unseen cells stay. A read of an evicted chunk (`Chunk.At`, `CopyRun`: any thread, views included)
    **regenerates** it (`VoxelWorld.Restore`, `WorldGenerator.RegenerateChunk`: the per-column passes run for that one
    chunk, ~80 µs; the global passes only write chunk extras, which stay), under the chunk's lock so it happens once;
    the new store is swapped in as one reference, so readers holding the old one are safe. Chunks brought back stay for
    64 evict calls (views and paths read them again). Generation goes through `IGenWorld` so a column or a single chunk
    can be made on its own. The sky islands' column pages of the slice are dropped too (`SkyIslands.DropPage`, made again
    on demand); a chunk made again reads its column's page (`SkyIslands.Fill`, which keeps the rim's cloud bits there too)
    instead of working out the column's islands for each of its dozen chunks. A save reads every packed water block's spans
    from the world, so from evicted chunks made again: `Water.SnapSave` reads them in parallel batches of 256 ahead of
    writing. Both together: an autosave on a 2048 map with far water packed went from 3.3 s to 1.7 s (Release; the water
    section 5.8 s to 1.0 s with the JIT at minimum optimization, as under the debugger, where it had frozen the game for
    minutes); `-- snapshot` measures it. Settling labelled connectivity from scratch (~1 s, its evicted chunks made again);
    it now only brings it up to date (exactly the same labelling: a loaded snapshot still labels from scratch), so the save
    takes ~0.85 s, and the game writes it on a worker behind a progress box (see multiplayer.md, Saves). Then the save's
    form: water saved as its packs (no spans read back from evicted chunks; 88 MB to 11 MB before compression at 2048),
    plants in bulk, and the body compressed in parallel pieces: 2048 ~0.09 s, 8192 12.4 s to ~0.5 s (16384 ~2 s, untried
    here: it needs the memory of a colossal world twice over). **Connectivity** in the slice packs (`Connectivity.PackFar`, `ChunkNav.Pack`: labels and cell links
    Brotli-compressed, unpacked on first use). None of this changes the sim (`ChunkEvictionTests`: every chunk of
    generators 6 to 14 regenerates identical; a colony that evicts every 4 ticks plays with the same `StateHash`, saves
    the same bytes and answers the same components and regions as one that never does; the test run checks every
    eviction against the generator), so the policy needn't be deterministic and saves don't change. `--no-evict` (game)
    turns it off to compare. A new or loaded world lets go of it all at once behind the loading screen
    (`ColonySim.LetGoOfFar`: far water packs, every far chunk evicts, before the heap is compacted) instead of over its
    first 1024 ticks with the heap still holding it: a 12288 world made from the menu opens at 5.1 GB (4.6 GB live)
    where it held 13.4 GB (2.7M chunks evicted in 11.8 s); 4096 at 0.86 GB managed instead of 1.44. The fog of war's
    board reads the generated ground (`Terrain.Surface`) instead of every column's tiles, which brought back every
    evicted chunk as the world opened (159k at 4096); 11k come back as a 12288 world is first drawn. `--gen-world=SIZE`
    checks the menu path.
  - **Streamed generation** (2026-12-24; `-- genprint`, seed 12345, before -> after: 2048 11.4 -> 11.3 s, peak 717 ->
    594 MB; 4096 34.8 -> 32.9 s, 2181 -> 1835 MB; 8192 118 -> 104 s, 7771 -> 5832 MB; 12288 287 -> 242 s, 18.1 ->
    16.2 GB; every chunk's bytes, connectivity, state hash and snapshot identical, after play too). A new world
    (`ColonySim.Generate(streamed: true)`; loading a save still makes it whole) fills its chunk columns in bands of 8
    chunk rows (one flora region row). As a band is done its trees grow (`FloraGenerator.Rows`), the water spans of its
    blocks that rivers, lakes, cavern lakes or their neighbours will pour into are read ahead (`Water.SpansAhead`, by
    `BlocksPoured`) and connectivity labels the rows whose 2-cell pad is complete (`Connectivity.Prelabels`); then rows
    nobody will read again are evicted (`VoxelWorld.EvictGenerated`). The world is born evicted, so the opening no
    longer builds 1.2M far chunks at 8192 just to let them go. Spans and labels made ahead are dropped where
    `ChunkChanged`/`ChunkRevealed` touches them before they are adopted (`StreamedGenerationTests`). Founding the
    civilizations reads the ground of every candidate spot in one parallel pass first (`CivRules.WarmSpots`: 84k chunks
    serially otherwise). The water keeps membership arrays for its wet and full block lists (was `List.Contains`),
    reuses the pressure pass's buffers and, while settling, keeps its pipes between steps (`HoldPipes`, dropped by
    `ReleaseHeld` afterwards). The heap is compacted before the water fills and after it settles. Pouring went 14 s ->
    0.4 s, connectivity 8.9 -> 2.7 s at 8192. The peak is now the settling itself (8192: ~4 GB allocated over 400 steps,
    most of it the prepare phase's per-step flow arrays). Terrain got slower to pay for the bands (8192 29 -> 39 s:
    trees, spans and labels now run inside it). `DOTNET_GCConserveMemory` (worse) and non-concurrent GC (no change)
    didn't help. Freeing the terrain's map-sized scratch arrays early wouldn't lower the peak: that phase holds less than
    the settling.
  - **Less held while making a world** (2026-12-25; peak working set, seed 12345, streamed generation above -> now:
    2048 594 -> 357 MB; 4096 1835 -> 1065 MB; 8192 5832 -> 3670 MB (104 -> 113 s); 12288 (`-- gen`) 15.9 -> 8.6 GB, 256 ->
    257 s; 16384 now makes in 485 s at 15.4 GB (the game from the menu: 7.8 min, 18.9 GB at the peak, opens at 9 GB; its peaks from the menu, views and the menu's own world included: 2048 2.0 GB, 4096 3.0, 8192 6.6, 12288 12.0 GB, was ~15);
    every chunk's bytes, connectivity, state hash and snapshot identical at 2048 (two seeds, 600 ticks played and
    reloaded) and 8192 (200 ticks), and the state hash at 12288). The settling held most of it, in arrays a span that
    stood still: water pipes now keep one link and outflow a side per span (`Link`/`Out`), and a second
    (`Link2`/`Out2`) only in blocks where a span meets two on one side; a block's outflows are made at its first flow
    that isn't zero (`OutZero` until then: 81% of the spans with outflows were in blocks with none moving), its flows
    and drawn volumes only once they differ from none and from the volumes (`Apply`); a step on the game's own thread
    writes the next volumes in place (no `NewVol`). Saves and packs still read and write the eight-slot layout. A
    background collection runs every 10 settling steps (what blocks leaving play let go of piled up in the oldest
    generation). Connectivity resolves and packs its labels band by band as the world is made (`Prelabels`), so a new
    world opens with them packed: the game used to pack them during play, a ~90 ms tick every 32 (gone from
    `--pan-sweep`'s worst frames: 98 -> 5 ms at 8192). A world with civilizations lets go of far land before mapping
    paths (12288: 10 s -> 0.2 s). The terrain's map-sized maps (`Surface`, `Water`, `Kind`, `WaterDistance`) are
    `MapArray`s: from 64 MB (`MapArrays.DiskFrom`) a memory-mapped temporary file (deleted on close, even if the game
    crashes), read through a pointer, whose pages the OS keeps or drops as memory allows instead of the process
    committing them (12288: ~750 MB on disk). In play, an 8192 world holds 3.4 GB instead of 3.9 (managed 1.7 GB instead
    of 2.5) and its frames, screenshots and pan sweeps match (water's 30-70 ms frames when panning fast onto new land
    were there before). Not done: tiling the settling (changes the water), building far chunks on demand (views keep
    chunk objects), a disk store for packed water and labels (views read packs while the game steps).
  - **Flora** (2026-12-23, 94 -> 13 MB at 4096, 1.73M plants; 433 MB managed in all): a region keeps its plants as one
    sorted array of packed longs (8 bytes: cell within the region, kind, growth, variant), found by binary search, no
    index (the dictionary of every plant cost 32 bytes each, the plants 16 more); same sim speed. Kept, not evicted:
    glowcaps depend on cells being unseen, which reveals change without a hook, and plants grow.
  **Sim cost:** sim bench (20 colonists, digging, felling, hauling; water stepped synchronously every 4 ticks): 0.62
  ms/tick avg at 4096 (was 10.6: nearly all of it the water step, 40 ms a step on every river; now only water within
  `WaterInterestRadius` of a colonist steps, see world.md), with the same path searches.
- **Far blocks (`WorldView`, `Meshing.FarMesher`)** draw everything outside the shown near blocks: a quadtree of
  `FarLevels` (5) levels, level L with cells of 2 << L tiles and blocks of 256 << L columns (128² cells each), picked
  every quarter second (or on a move or zoom) within the view's reach: split to level 0 wherever the near window reaches (none
  in the far view: splitting on distance 0 kept a square of level-0 blocks round the centre, without woodland or trees),
  else to the level where an art pixel covers 1.5·2^L..3·2^L tiles (iso: one level for the view; perspective: by distance
  from the camera). Blocks no longer wanted stay until what replaces them is built; a wanted block hides while an older
  coarser one still covers it. Meshes vertex-compressed (`FlagCompressAttributes` with tangents). A cell is the highest
  top, or standing water (`FarMesher.Water` = tile code 31, water's colour and symbols in `GameLooks.TileTables`) when a
  third of its columns are wet; coarse cells (over 2 tiles) read a 2x2 grid of columns (`SampleSparse`), so a block costs
  the same at every level, take the kind most of the four show (the highest of them set the height; a lone hilltop or sand
  bar painted whole cells), and count as woodland (`FarMesher.Forest` = code 29, canopy colour, oak symbols, no block
  texture: the atlas has no row for it, which drew it orange) where trees
  stand on 6% of their columns (flora's region lists; a dense wood is ~9%): far out the trees aren't drawn (586k tree markers were
  29M of 30M triangles at 4096). Greedy tops hang outward `FarMesher.Skirt`s where a level top of another rectangle meets
  them (T-junction cracks showed the sky); every block border hangs a side `2 x cell` deep (blocks of other levels meet
  there). Sampling reads the live world/water on the main thread (~2 ms a block at any level), meshing on workers; changed
  blocks rebuild at most every 2 s (a hidden level-0 block under shown sections waits), one block refreshes every 0.5 s
  (water). **Far view (`WorldView.FarView`):** once an art pixel covers 1.5+ tiles (off below 1.2; styled render only) the
  near window closes (no sections drawn or meshed) and the blocks draw the whole view; the switch waits until every block
  in view is built (selection keys on the request, not the switch, or the two sets would alternate). Each block keeps its
  highest sampled top (`TopAround`): the iso camera stands back only far enough to clear the local terrain (the world top
  put it, and its shadow cascades, hundreds of tiles into empty air). The bench waits for the blocks in view.
  **Far shadows** (`WorldView.FarShadows`, iso, from 0.5 tiles an art pixel): each block has a shadows-only copy
  (`FarShadow_*`, same mesh) that casts the terrain's shadows while sections stop casting: every cascade draws its casters
  again, and at 1440p, 1 tile a pixel, sections in four cascades were ~5k of 8.3k draws (CPU-bound, 9.9 ms -> 4.9 ms).
  Shadow edges follow the 2-tile heightfield (a pixel or two at these zooms; screenshots compare nearly identical). Dirty
  blocks rebuild every 2 s while it is on. Tried and dropped: not casting from sections roofed by solid chunks (none were:
  the 11.7k drawn sections are all surface).
- **Water** (`Fluids.Water`): per 16x16-column block (a chunk column) of spans; only awake blocks step (a block
  sleeps once its water is still; flowing rivers never are). Two passes per step (outflows, then volumes), each
  writing only its own block, so blocks run in parallel deterministically; pipes are precomputed per span
  (`BuildLinks`), rebuilt when a block or its neighbours change shape. Steps every `WaterInterval` (4) ticks. Cost
  ~1 ms/step at 1024, ~10 ms/step at 2048, ~40 ms at 4096 with every block live (`-- water`: no colonists; `Apply` is the
  bulk); in play only water near colonists steps (`SetInterest`). **Off the main thread:** the step
  begins at the end of a tick and joins at the start of the next (`ColonySim.AsyncWater`, set by the game; tests and
  tools step synchronously): readers meanwhile see the pre-step water, writers (`Add`, `Move`, springs, `ChunkChanged`)
  `Join` first, and the result is bit-identical to a sync step (tested). Rebuild, `Pressurize` and prep stay sync.
  Bench: `-- water [size] [steps]` (phase timings incl. rebuild and pressure), `-- upipe [size] [steps]` (a U-pipe
  dug under a real lake a cell at a time),
  `-- flood [size] [ticks]` (water on land and the water books; run 100k ticks at 1024: ~17 flooded columns,
  steady; the 512 test world never overfills a lake, so only this long run catches slow accumulation),
  `-- terrain` (hydrology checks), `-- far`.
- **Crowds (thousands of colonists, measured 2026-12-01, 1024 map, 1440p):** the sim bench with N colonists
  (`-- 1024 N 3000`) and the render sweep with `--colonists=N` (`--bench --no-vsync --bench-zooms=30,90`).
  - *Sim:* idle colonists re-searching for work on every item/zone/designation change was the wall (each search scans
    piles, crates and jobs: `Hauling.Plans`, `JobBoard.Candidates`), then `Water.SetInterest` stamping a 49x49-block
    square per colonist. Now a colonist who just finished a task searches at once, but re-checks after a change take turns,
    ~`ColonySim.IdleSearchesPerTick` (32) a tick, by `(Tick + Id) % SearchStride`; interest is a separable dilation over
    the points' bounding box. Avg tick at 2500: 4.8 -> 1.5 ms; 5000: 1.9 ms; 10000: 2.8 ms (same work done, same path
    searches; colonies under 32 idle behave exactly as before). What is left at 2500: pathing ~30% (held by the node
    budget), water compute ~25% (off the main thread in the game), hauling ~17%, job candidates ~9%.
  - *Render:* people were a node tree each (capsule with its own mesh and material, gear, `Label3D`, marker): 2000
    colonists were 10-14k draws and 27-31 ms a frame. `ColonistView` now draws people as one MultiMesh per part (bodies,
    loads, armour, weapons, shields, rings, health bars, drafted markers, scaffolds), buffers written each frame; name
    tags (48) and ASCII markers (64) are pools given to the people nearest the camera; machines keep node rigs. 2000: 6.0
    ms, ~1.3k draws (draws no longer grow with the colony); 5000: 8.2 ms (GPU 6.2 ms: capsules and their shadows).
  - *Folk* are counts in the sim (5000 in the `-- folk` bench: 0.45 ms a tick avg) and one MultiMesh in the view.
- Known next optimizations: component rebuild is still O(regions + edges) per change (incremental or
  off-thread with deterministic apply tick); each work search still scans all piles and stockpile cells (a per-tick
  shared `StoreView`/demand list, then a spatial index by item type); the path node budget (6000 a tick = 120k nodes/s
  at 1x) caps how many trips a big busy colony can start (shared flow fields to common goals, like folk, or a budget
  that grows with headcount up to a node cap); A* costs ~1-2 us/node; sim runs on the main thread.

- **Folk** (`Agents.Folk`, details in people.md): folk are counts, not agents. The flow field steps only tiles holding
  walkers (a sorted active list) twice a second. Its route map is an ellipse round the way from the road to the halls,
  drawn up a little each tick (`Balance.FolkPlanBudget`) with double-buffered arrays, never all at once, and dropped
  when nobody walks. The halls themselves cost a daily pass. `-- folk` bench.
