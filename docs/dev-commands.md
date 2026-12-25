# Developer commands and flags

Every build, run, bench, demo and debug flag.

- Build all: `dotnet build ColonyGame.sln`
- Test: `dotnet test ColonyGame.sln`
- In-game cheats (developer builds only, i.e. run from the editor or a debug export): Ctrl+Enter finishes every order at
  once (`DebugCompleteAll`); F1 opens Tests & demos. Released builds have neither.
- Headless smoke run: `<godot_console.exe> --headless --path game --quit-after 60`
- Station models: `<godot_console.exe> --headless --path game -- --stations-check` builds every station (by race and
  size 1-5), lantern, input/output crate and tool rack (by race and workshop) from `data/stations`, checks each keeps to
  its footprint and under a storey, prints the build time and draw calls a copy, and quits (exit 1 on a problem).
- Wildlife bench: `dotnet run -c Release --project tools/Colony.Bench -- wildlife [size=512] [days=12] [seed=7] [trace file]` (each day: animals by kind and by what they do, the roaming groups (out, ravagers, drawn, head) and the colony's scent, kills, colonists down; event totals; tick cost; the file gets every arrival, flight, hunt, fight, blow and kill; `WILD_DEBUG=1` prints each ravager pack every 400 ticks). `--demo=animals[:live]` lines every animal up by the colony (the water's animals in a pool beyond the field; `--animal-look=ID` frames one, with `--inspect` selects it in Inspect; `--animals-zoom/-pitch/-yaw`). `--portraits[=FROM-TO|ID,ID]`: a gallery of the animals' Inspect portraits (all, a range of kind indices, or ids). `--export-animals[=id,id] [--to=DIR]`: writes the animals' built models as .glb (default `user://animals_export`; no world), references for replacement models (`data/animals/models/README.md`).
- Visual check / render benchmark: `<godot_console.exe> --path game -- --screenshot=out.png` (or `--bench`)
  plus optional `--size=WxDxH --seed=N --level=N --zoom=DIST --dig-demo[=huge] --stairs-demo --ticks=N`, and
  (`--dig-demo=huge`: 240x240 round the colony at every level below it, stopped by the order limit)
  `--look=X,Y` (camera on a column), `--look=sea[=DEPTH]` (the nearest water at least DEPTH deep, default 16, with the view cut 4 under its surface unless `--level`: the water seen through the slice; `--sea-items` drops a line of piles across the sea floor round it), `--water-demo` (terrace spring, waterfall wheel, pond, pump, irrigated field), `--falls-demo` (a spring on a block of rock: falls off its edges), `--mist-demo` (a tall mesa and a step with four springs: many big falls, played on 2 min until their mist has banked up), `--showroom[=WORKSHOP_ID]` (every workshop with every station in sizes 1-5, stocked raw goods, farms; with `--inspect` the focused workshop is selected in Inspect, `--inspect-scroll=PX` scrolls it down that far, `--inspect-max` maximises it; `--showroom=farms --inspect[=grove|flax]` selects the grain field, tree farm or flax field;
  the id focuses one; `--demo-zoom=DIST`, `--demo-yaw=DEG` (stations face +Z: about 20 sees their fronts) and `--showroom-at=X,Y` (the focus moved that many tiles) frame it) with `--build-menu=WORKSHOP_ID` to open the build menu (a monument kind's id, e.g. `library`, opens Orders > Zones on its group), `--storage-demo[=racks]` (a racked stockpile and a ceiling dug from a scaffold; =racks frames the racks; `--demo-zoom=DIST` frames this and the other demos that focus a spot closer or further, e.g. 5 to see item sprites turn detailed), `--house-demo[=STOREYS]` (a house built by colonists on levelled ground, a second left planned; prints what each level of it holds; `--house-zoom=N` frames it closer or further; `=materials`: a finished row of five, one per wall material with its matching floor and roof and windows, in the colony's race look (with `--race=N`); `--house-focus=N` centres the Nth, `--house-yaw`/`--house-pitch` turn the camera, 200 sees the doors; `=storeys`: storeys added on finished buildings, a jetty over two sides, a smaller storey with the roof round it as a lean-to, a third storey jutting two cells, dormers on all; `--house-focus=0..2` centres one), `--clean-shot` with `--screenshot` (hides every window for the shot, without closing them), `--people-demo` (a yard split by a one-level stone ledge, stone to haul across it to a stockpile, a block to dig: colonists climb, drop, carry and dig; `--people-zoom=N`, `--people-ticks=N`; add `--classic-render --mouse=800,450` to see the models plainly with a still camera), `--shot-every=N` with `--screenshot=PATH` (also saves PATH_01.png, _02... every N measured frames: motion frame by frame), `--machines-demo` (an excavator and a power wagon at work beside the colony: a dig box, rubble, a stockpile, charcoal; `--machines-ticks=N` how long first, `--machines-zoom=N` how close), `--conveyor-demo` (dev mode on; a levelled yard by the colony with a ridge and a trench: a belt from a carpentry's output crate over both to a stockpile, a splitter branch to a joinery bench's input crate, a hopper with stone round it; prints each belt's state and why it waits; and a belt turning as it climbs a stepped hill; `--conveyor-ticks=N` how long first, `--conveyor-zoom=N` how close, `--conveyor-yaw=N` the camera's turn, `--conveyor-focus=climb` framed on the turning ramp), `--selftest-shot=PATH` with `--ui-selftest` (saves the screen mid conveyor placement, bubbles and all), `--mine-demo[=N|deep|cavern|lake]` (a stair shaft beside the colony down to N levels below zero, default 20, or just over the bedrock, and a gallery there, or into the nearest cavern, or to just over the nearest cavern lake; views it: rock layers, ore and gems in the walls, fog of war; prints the rock down the shaft; `--zoom` frames it),
  `--folk-demo[=wide]` (a hall for 420 folk across a levelled field
  from the landing, its market crates stocked, behind a thin wall with a one-wide gap (=wide: five), and 160 folk on the road:
  they queue at the gap and fill the hall; `--folk-zoom=N` frames it). `--guild-demo` (a chartered carpentry of three saw
  tables beside a hall; 80 folk walk in, then crews work the benches; `--folk-zoom=N` under 20 frames the workshop,
  `--folk-pitch=DEG` tilts it, default -58). `--folk-models` draws the folk as their 3D models instead of the baked
  sprites (compare the two; delete `user://cache/folk_sprites_*` to force a re-bake).
  `--gear-demo` (six colonists in a row, one per kit: every weapon, shield and suit of armour, and one bare; drafted and
  paused so they hold still; `--gear-zoom=N` default 7, `--gear-pitch=DEG` -30, `--gear-yaw=DEG` 180; `--gear-live`
  leaves them undrafted with the clock running, to watch them walk). `--part-models` draws colonists and their gear as
  3D models instead of baked part sprites (delete `user://cache/part_*` to force a re-bake).
  `--city-demo[=big]` (two halls with no crates fed by a market between them, a monument showing an orrery, paintings
  and sculptures; 420 folk (big: 5000, halls of 4000) and 80 pilgrims on the road; `--city-demo-ticks=N` runs it on
  first (default 900; a day is 4800, so 2600 is midday), `--city-look=hall|market|monument` a close-up, the view
  sliced to the pad). `--demo=war[:open|:siege|:peoples]` (`peoples`, with `--civs=2`: the first two peoples go to war and a band of one sets out against the other's nearest site at once; plays until it is there and `--war-ticks` more, default 600, framing that site) (needs `--civs=1` or more; `siege`: the colony declares war and six colonists (`--war-squad=N`) in plate with war axes, two loaves in their packs, stand on a street of that people's most peopled site, sent into its heart, so its levy turns out; plays `--war-ticks` (default 600) and frames the heart; `--war-squad=16 --war-ticks=5600` holds it long enough to take the site (`--war-raze`: razes it to ruins instead). Otherwise the first people with champions goes to war with the colony and sends a war band at once; it plays on until the band is on the map and `--war-ticks=N` more, default 300; unless `open`, two colonists are armed and drafted at home; a stockpile of planks beside them to loot and a prison for the raiders struck down and bound (it prints the captives taken, in the prison, and carried off); framed on the fight; `--war-window` opens the Peoples window). `--demo=monuments` (staged in dev mode, which it then turns off, so perks cost from the capped stores and ranks ask for everything: all seven monuments round two halls of 900 folk, each with its two stations and crates of what they take, ranks raised and perks bought (the library at III, named, with a keeper; the guildhall at V; a festival at the mead hall), colonists at work and folk gathering; the library selected so its sphere shows; `--monument-look=KIND` (temple, meadhall, garden, monument, guildhall, warhall) selects and centres another (`hall`: the first hall's hamlet of houses), `--monument-warm=TICKS` (default 1500) how long it plays first, `--monument-pitch=N` tilts the camera (default -62), `--folk-zoom=N` frames it). `--race=N` makes the first colony a side (0 dwarves, 1 aliens) before any demo runs: names, colonists,
  folk, stations, furniture, machines and farm crops in that side's style (`--showroom=farms` frames every crop). `--folk-timing` prints FolkView's cost a frame and the frame time every 240 frames. `--colonists=N` starts a new world with N founders (crowd benches; with `--bench-zooms` each zoom prints the sim's ms a frame).
  Waits until the world is fully meshed, measures 120 frames, prints `[bench]` lines (startup phases,
  frame ms, draw calls, memory), saves the PNG and quits.
- Sim benchmark: `dotnet run -c Release --project tools/Colony.Bench -- [size] [colonists] [ticks]` (prints path and work searches; scales to 10k colonists)
  (or `-- water [size] [steps]` for the water simulation alone, whole map; `-- colony [size] [days]` for population,
  food and settlers over game days with no player; `-- tree [item ...]` rolls the production tree down to raw goods: per
  late product, the raw materials one unit takes, its total work ticks and the highest education on the way;
  `-- gen [size] [seed] [ticks]` world generation as the game makes it (civilizations too): each stage's time, the most
  memory each loading step held, the state hash (an optimization must leave it unchanged) and peak memory; with ticks, it
  then plays that many and prints the hash again, beside a copy saved and loaded halfway (they must agree);
  `-- genprint [size] [seed] [ticks]` the menu's path (settling in the foreground, far land let go of, heap compacted):
  each loading step's peak process and heap memory, then a fingerprint of the made world (terrain, every chunk's bytes,
  connectivity, state hash, snapshot) and, with ticks, the same after playing and after a save loaded halfway; diff
  the PRINT and PLAY lines before and after a generation optimization (ticks -1: measure only, for maps too big to hash;
  the MEMORY line gives the peak working set and committed memory); `COLONY_PROBE=0,10,100` prints at those settling
  steps the live heap, the water's memory by block state and its pipes, `COLONY_WALK=1` with it (or `COLONY_WALKEND=1`
  after the world is made and after far land is let go of) walks the heap by owner and type (`HeapWalk`);
  `-- profile [size] [days] [colonists]` per-phase tick times per game day with async water; `-- farsample [size]` cold
  and warm far-view sampling per far level (0-4), walking the plants and with `TreeCounts`, then warm without the islands,
  the water or the flora)
  (prints per-phase totals, slow-tick breakdowns and GC counts; the render bench prints a startup breakdown); `-- mem [size]`
  generates a world and prints managed memory by system (chunk tiles, connectivity labels and links, water arrays, flora), after 40 steps and evicting all the land nobody is near (as play does over time),
  then the 25 biggest holders: arrays reachable from the sim, totalled by the field that holds them.
- Civilizations: `dotnet run -c Release --project tools/Colony.Bench -- civs [size=1024] [days=150] [count=3] [difficulty=normal] [wild=4]`:
  a world with that many civilizations and no head start, then their days run straight; every 10 days each one's sites,
  ranks and folk, then each site's halls, fields, workshops and yards, its heart (cells, stations, good made, store, a
  step it is stuck on) and the cost of a day.
  In the game: `--civs=N` (0-8), `--civ-wild=N` (lone wild sites, 0-12), `--civ-difficulty=peaceful|easy|normal|hard`, `--civ-history=none|young|established|ancient`
  (dev runs otherwise have none; the startup log lists every site and where it is, for `--look=X,Y`, and its works:
  `F` field, `W` workshop, `Y` yard at their middles). `--land-timing` prints how long the border took to measure;
  `--folk-timing` also counts the walkers on the civilizations' roads.
- Folk: `dotnet run -c Release --project tools/Colony.Bench -- folk [size] [distance] [folk]`: a hall that far from the landing, a
  wave of folk, a tile dug beside the way every 5 s (the route map is drawn up again); prints average and worst tick, the
  worst by kind (plan, swap, gen-2 GC, other), the route map size and where any folk still on the move stand.
- **World generation:** `dotnet run -c Release --project tools/Colony.Bench -- map [size] [seed] [dir] [oceans] [relief]
  [climate] [rainfall] [rivers] [x y ...]` (names as in `WorldShape`: e.g. `islands alpine warm dry many`) makes a world
  and writes `world.png` (biomes, water, hill shading, 1024 px), `landform0..2.png` (plates, rain, erosion: the loading
  screen's maps), `rain.png`, `temperature.png` into dir; prints each step's time, biome shares, land steps (walls),
  river tiles on the map edges and the hydrology timings; trailing x y pairs print that column's biome, climate,
  ruggedness and uplift; `CROP=x,y,size` also writes a tile-per-pixel `crop.png`, `LEVELS=x,y,r[,step]` prints the water and ground levels round a
  column (`~` lake, `=` river); it also prints drowned-valley tiles flooded, banks dug 10+ and levees raised 3+ (with where),
  and straight river runs (24+ tiles one wide along an axis: their share of river tiles and the longest; `RUNS=1` lists
  those of 60+); `GEN=N` makes the world with generator N (compare old and new). `-- terrain [size] [x y [step]]` checks
  the hydrology (spills, sealed systems, traps, land steps) of the default (tectonic) world and maps levels round x, y.
  `-- rivers [size]` prints how many river tiles run each width across, in the terrain and wet once the water settles.
  `-- regen [size]` times regenerating chunks on their own (what reading an evicted chunk costs).
  Game: `--oceans=none|coasts|seas|islands`, `--relief=gentle|rolling|mountainous|alpine`,
  `--climate=frozen|cold|temperate|warm|tropical`, `--rainfall=arid|dry|normal|wet`, `--rivers=few|normal|many`,
  `--classic-terrain` (the first generator) shape the first world; `--gen-shot=PATH[,SIZE[,SHARE]]` makes a new world from
  the menu (default 1024) and saves the loading screen once SHARE (0.5) is done, then quits. `--gen-world=SIZE` makes a new
  world the way New colony does (in the background, then the scene reloads onto it) and quits once the loading screen
  lifts; every 10 s meanwhile it prints what the screen still waits for and the memory held (with `--stutter-log`, the
  slow frames).
- VS Code: F5 "Play Game" or "Open Godot Editor" (see `.vscode/launch.json`).
- **Render perf flags:** `--level-sweep[=N]` (with `--bench`: steps the view down N levels, default 40, one every other frame; per change the frame time and the world view's share; `--no-vsync` for real times), `--bench-zooms=4,60,450,...` (after the world is built, per rig distance: avg/p95/max ms, draws, primitives,
  art size, tiles per pixel, far view, shadows; the tool for frame-rate work), `--ortho`, `--persp`, `--default-look`, `--pixel=N`,
  `--pan-sweep=Z,...` (with `--bench`: pans 5 s at each zoom, `max` = all the way out, circling the map's middle so it
  never runs off the map; `--pan-speed=N` faster; avg/p95/max, % of frames over 8.3 ms, the world view's
  snapshot/upload/far-sampling ms a frame, then a `[mem]` line), `--zoom-ramp=SECONDS` (zooms smoothly from close to all
  the way out and back, SECONDS each way: avg/p95/p99/max and every frame over 8.3 ms; every far level comes and goes), `--sim-profile` (per-phase tick times after each zoom),
  `--no-shadows`, `--shadow-cascades` (overrides on the loaded look, never saved), `--stutter-log[=MS]` (frames over MS,
  default 50: what the world view, water and GPU took, each view's _Process (`FrameTimes`) and the world view's parts), `--orbit-check`,
  `--pitch=DEG` (bench camera pitch, e.g. -20 for low views), `--no-flora` (hide plants: what they cost), `--no-evict` (land nobody is near keeps its tiles: compare with eviction; `--pan-sweep` prints chunks evicted and regenerated), `--opaque-water` (styled water drawn opaque, as before clear water), `--no-water-shadows` (clear water without its shadow pass: what it costs), `--tree-lod=0`
  (no coarse tree LOD), `--no-shadow-proxies` (trees cast their own shadows when zoomed out), `--no-vsync` (real frame
  times in the zoom sweep, which also prints world GPU and render CPU ms), `--bench-breakdown` (after each zoom, the frame
  without each view in turn), `--tree-count` (full trees in range per zoom), `--flora-hide=Plant,Tree,Marker,Shadow`, `--far-trees` (every tree drawn as its far-LOD silhouette, to see them up close),
  `--no-coarsest`, `--no-core-split`, `--no-far-shadows`, `--ids-viewport` / `--ids-check` / `--ids-sun` / `--no-ids` (the
  old ids pass, a diff of both, the old pass with the sun, none), `--shadow-filter=0..5`. Godot's `--resolution WxH` and
  `--gpu-profile` go before `--`; bench at the player's screen size (2560x1440 here), the art target scales with it. Findings: iso
  shadows must stay 4 cascades (1, or 2 split at the pivot, lost most shadows); `ShadowsUpTo` (1.5 tiles/px) turns sun shadows
  off further out; shadows are the remaining cost in iso at pixel size 1, 0.5-1 tiles/px (~11-15 ms at 1600x900).
- **UI dev flags:** `--title[=SEED]` opens on the title screen (as a player's launch does), its world from SEED; `--menu-page=new` (or load, save, multiplayer, settings) opens the main menu (with `--title`, the title) on that page (`--menu-size=colossal` picks a map size, `--pretend-ram=GB` shows the memory warnings a smaller machine would get, `--fail-gen` makes New colony fail as if out of memory: with `--gen-world` it quits, unless `--screenshot`); `--open=colonists,stocks,...` opens windows (ids: colonists stocks build chronicle civs housing work inspect stockpile
  tests appearance help graphics dev), `--float=ID,...` opens bar windows popped out (then `--open` fills the slot beside them), `--orders` opens the Orders window, `--letters[=open]` posts one letter of each kind to the alert column (`=open`: the newest opened in the Letter window), `--tree[=ITEM]` opens the production tree (on that good; `--tree-hover=ITEM` puts the mouse on a good in it, threads and all), `--close-windows` closes every window the saved layout opened (a clear view of the world), `--art-gallery[=simple][:id,id]` lays out every good's ASCII art animated (`simple`: the simple sprites items on the ground use; ids pick a few), `--tool=MODE` puts a tool in hand (Dig, Edge, Stockpile, ...), `--mouse=X,Y` parks the mouse (the hover card, the building reveal; `--mouse-late` parks it at the first measured frame instead, so `--shot-every` catches the reveal opening; `--reveal-step=N` then steps the open building N storeys, negative down), `--look=site[N]` frames the Nth civilization site's heart (`--zoom`, `--pitch`), `--look=roamer[N]` the Nth nearest roaming group of animals not out (not small kinds; the figures drawn for it; `--zoom`, `--pitch`), `--look=vine[N]` the Nth sky vine part way up (`--zoom`, `--pitch`; cut the view under the islands with `--level` to see it hang), `--look=island[N]` on the island the Nth vine hangs from (with `--level` over the islands; prints where the camera pivot settles: on the island), `--look=keep[N]` the Nth ruined sky keep (finds its island; prints its size, gate and relics; `--zoom`, `--pitch`, `--level` over the islands), `--talk-shot` plays on until a colonist starts a line of a chat and frames the speaker (`--zoom`; prints the last lines with their tones: the talk icons), `--sky-found` finds every sky island at once (drawn as they are, not as plain cloud), `--reveal-all` turns on dev mode's Reveal everything (caverns, buried rock, unvisited islands and land under the fog of war drawn as they are, nothing found), `--no-fog` draws the world without the fog of war over unexplored land (`--look=...` implies it unless `--fog`), `--sun=DEG` holds the sun at an angle (0 sunrise, 90 noon, 180 sunset, 270 midnight; the day/night cycle off: night and dusk looks, the fog's map by moonlight), `--look=room:KIND[:N]` the Nth civilization monument of a kind (garden, library, temple...), `--relics` lays one relic of each rarity by the first colonist and hands the two rarest to the first two (framed close; `--zoom`), `--tip=TEXT` shows a tooltip (`
` breaks), `--main-menu` starts on the menu, `--dev` starts with dev mode on (orders done at once), `--work-menu`/`--test-menu` (old names), `--ui-selftest` drives
  the window manager with real input events (hotkeys, Esc order, the bar and its slot, ribbons, pop-out, dock back, tear-off, drag, resize, maximise, menu, theme switch),
  prints PASS/FAIL and quits (exit code 1 on failure). The bench prints the worst update time per open window.
- **In-game test menu (F1, the Tests & demos window):** every xUnit test, run inside the game (`TestRunner`: the test DLL from
  `tests/Colony.Core.Tests/bin/Debug` loaded from bytes into its own load context sharing the game's Colony.Core;
  "Reload tests" picks up a rebuild). "Run" opens the first `ColonySim` the test built, at its end; "Watch" stops it
  at its first step (`DevHooks`, per-thread hooks in Core) and opens that world paused. The colony waits in a static
  while you look ("Back to the colony"); worlds swap by scene reload, so views must unsubscribe from the sim on
  `_ExitTree`. Also launches the dev demos into the colony (so does Dev mode F7: both list `Main.Demos`, every demo below; `--demo=ID[,ID...]` runs them the same way from the command line, ids like `people`, `mine:deep`, `city:big`; ids found only there: `sky` (the vine nearest the colony, framed under its island), `gear:live`, `house:3`, `house:materials`, `dig:huge`, `mine:lake`, `relics`, `copy`: a planned two-storey carpentry with a joinery bench copied, one copy laid down turned beside it and another in hand on the copy tool, framed so its ghost sits under `--mouse=800,450`; `--copy-blocked` puts a boulder under the ghost so it shows red). CLI: `--test=NAME [--test-watch] [--test-menu]`.
  Tests that should be watchable just build a `ColonySim` (hand-built worlds are drawn like any other).

