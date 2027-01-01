# Economy: balance, industry, items, farming

Pacing knobs (Balance.cs), the industry direction, flora, items and hauling, racks and scaffolds, the production tree, the factory builder, raw resources, farms and gathering.

- **Balance (`Colony.Core.Balance`):** the pacing knobs live in one file (time, population, farming, work ticks,
  recipe labour, civilizations); system constants point there, so tune there and measure with `-- balance [size] [days]`
  (resources round the landing, ore within 64 columns/48 levels, labour, food per tile, then days with no
  player). Target pace (1x, day = 4 min): between an RTS and DF. Personal rhythms stay brisk (three meals, a fifth of
  the day asleep); colony growth is slow enough that each step is a decision: settlers in waves from day 3, a colony
  doubling in ~1 hour, wheat 4 days (bread: 1.5 tiles a colonist), glowcaps 5 days and 3 a plot (`GlowcapYield`: 3.8 tiles
  a colonist; a playtest's 227 plots solved food for good by day 10), berry bushes 3 days, digging stone 90
  ticks, recipe labour 80 + 35/tier (was 120 + 45: the first benches were a chore), part building 40 + 3 a unit, structures at
  1x their base time (was 1.5x), education 2400/4800/7200 ticks a promotion. Founders bring 20 logs and 40 planks.
  Bread chain: grain*2 -> flour, flour*2 -> bread*2 (4 meals each; it took charcoal too, tying the first food to a kiln).
  Clothing: fiber*2 -> cloth at the loom, cloth*2 -> clothing (thread is for finer goods: jerkins, rugs, pearl strands).
  Basic goods take one or two machines; the long chains start a tier up. Wild small plants start
  mostly ripe (late summer) so foraging bridges the first harvest.

- **Industry over crafting (core direction):** gameplay starts dwarf-like (basic resource production) and
  grows into specialised industries, with the focus on the industrial side. No generic 3x3 crafting spots:
  production happens in player-built factories from a dedicated factory builder (in the spirit of Songs of
  Syx: rooms/buildings sized by the player, whose size and fittings set throughput and staffing). Scale is a
  core value. So every resource system (tree chopping, plant gathering, farming, mining, hauling) should be
  designed as an input to factories: bulk/area designations, throughput-oriented jobs, data that scales to
  thousands of workers and items, and no per-item micromanagement baked in.
- **Flora (`Nature.Flora`):** trees and surface plants are not voxels: a sparse per-cell registry (one plant
  per cell, standing on grass/soil) in 128-column regions with version counters (each a sorted array of 8-byte packed
  plants: a region lists its plants by level, row, column), drawn as instanced
  stand-ins. They don't block movement (deliberate for now). **Trees** (`PlantInfo.IsTree`): oak, birch, pine,
  spruce, willow, and (appended to `PlantKind`, as saves store the number) larch, kapok, palm, acacia, cypress, cactus;
  generator 6 gives each biome its own (`FloraGenerator.BiomeTree`: temperate oak and birch, conifers where cool; taiga
  spruce, pine, larch; jungle kapok and palm; savanna acacia, palms by water; swamp cypress and willow; warm beaches
  palm; desert and badlands cactus; willows on warm temperate rivers). Cacti root in sand and gravel, palms in sand
  (`PlantInfo.CanGrowAt`). Every tree has its own model in both looks (`FloraView.BuildMeshes`; the kit's
  `DwarfRender.TreeBuilder` species: willow curtains, spruce and larch spires, curved palm with drooping fronds, flat
  acacia umbrella on bare limbs, kapok giant on buttress roots, flared columnar cypress, ribbed saguaro); ASCII shares
  the four foliage glyphs (oak, pine, birch, bush). Logs scale with mature height (cactus 2.5, kapok 9). `Plant.Growth` (0-255) and
  `PlantInfo.MatureHeight` are meant to drive future yields. Ground changes go through
  `ColonySim.CompleteDesignation`/cave-ins, which remove or carry plants; code that edits tiles elsewhere
  should call `Flora.Validate`. **Grass regrowth (`Nature.Regrowth`):** soil a dig
  lays bare (the tile below a dug one, registered in `CompleteDesignation`) turns to grass after 2-4 days (`Balance.GrassRegrowDays`) (hashed per
  cell) if it is open to the sky (top of its column, no floor/roof over it, not flooded: then it waits), when a
  neighbouring top is grass (so patches fill in from their edges), or anyway after `Rounds` (3) checks. A watched list
  checked every 240 ticks; nothing scans the map. In snapshots (v3).
  **Forests grow back (`Nature.Reforestation`):** every 480 ticks (a round's draws spread over its ticks, so no tick pays for all of them) a few tree grid cells (3x3 tiles each) are drawn by
  hash and asked what world generation put there (`FloraGenerator.NaturalTree`, the same placement and rolls as the
  generator, which calls it too, so worlds are unchanged; a spot whose tree still stands is passed over by the terrain and
  the flora alone, `NaturalTreeSpot`, and the generator reads the ground's tile only after its rolls: draws land all over
  the map, and a tile read far from everyone brought back an evicted chunk, 7 ms a tick and memory kept on 12288); where that was a tree and the spot stands empty (it can root,
  open sky, dry, no floor or roof, no wall in the 3x3, nothing zoned, built, stored, ordered or placed there) a sapling of
  that kind sprouts and grows to full height over `Balance.TreeGrowDays` (10). The draw rate makes a cleared spot wait
  `Balance.TreeRegrowDays` (20) on average, so a felled wood fills back in over a season and land that never had trees
  never gets any. Only saplings are tracked. Needs the generated terrain (`Terrain.Settings`): hand-built worlds, and
  snapshots of them, regrow nothing. In snapshots (v44).
- **Items (`Items` namespace):** counted piles, not objects: at most one `ItemPile` (type, count) per
  walkable cell, resting on a floor. Drops settle downward and spill to nearby cells when a stack is full.
  `Reserved` (promised to a hauler picking up) and `Incoming` (space promised to a delivery) keep haulers
  from colliding; every reservation must be released on completion or `Colonist.Abandon`, and carried loads
  are dropped, never lost. Item kinds are data: `ItemType` is an index into `Industry.Catalog` (well-known
  ones as `ItemType.Log` etc.). Digging stone leaves stone 50% of the time, clay/sand/minerals always; felling
  leaves logs scaled by tree size (`ColonySim.MiningYield`/`LogYield`: `Balance.LogYieldScale` (5) x (1 + 0.4 a
  level grown), a mature oak ~15; five times what it was after a December 2026 playtest found wood far too scarce). Piles re-settle when their ground changes (digs,
  cave-ins). `Stockpiles` are zoned floor cells grouped into **stockpiles with settings** (`Items.Stockpile`, see below);
  `Hauling.Plans` pairs the nearest loose
  piles with the best stockpile cell that takes them (linear scans; spatial index is the scale-up path); a crate's delivery takes from the source that moves most per step walked (distance over the load it holds, so a full pile a little further beats a crumb next door). A load is `Balance.CarryKg` (30) over the item's `weight` in kg (default by category: 6 logs, 10 stone, 60 herbs); picking up, a
  hauler tops it up from loose piles of the same item within 2 tiles (`Colonist.TopUp`: gathering leaves many small piles;
  never past the destination stockpile's cap). Once the stockpiles hold `StoneStoreEnough` (400) stone, loose stone is
  left where it falls (still taken straight to builds and crates that want it, and out of a blueprint's way): carrying
  every dug stone up a deep shaft took over half a playtest's hauling. **Porters** (folk the halls send out, people.md)
  haul alongside the colonists.
  (no scan). **Storage racks** (`Stockpiles.Racks`, `StructureKind.Rack`): warehouse shelving built on a stockpile cell
  (command `PlaceRacks` over a box, R turns the fronts; Build, Zones, Storage; removed by `RemoveStructures`, with its
  zone, or walled over: planks refunded via `Stockpiles.RackLost`). It rises into the open cells above, up to 3 levels
  (`RackLevelsAt`, fixed when planned: the blueprint's `Material`), costs 3 planks a level and holds
  `Capacity(levels)` = 1 + 2 x levels stacks (`ItemPiles.LimitAt` = stack x `CapacityAt`). Racks don't block movement.
  A rack blueprint's cell takes no stored goods (haulers clear it, then bring its planks). `RackView` draws them
  (uprights, two shelves a level, braced back, front rail) with a ladder per run of tall racks sharing a front, rolling
  along the rail to the colonist nearest it; `ItemView` stands one item sprite per stack on the shelves.
  **Scaffolds** (`Agents/ColonistScaffold.cs`, item "scaffold", 2 logs at a joinery bench): work out of reach (a ceiling
  two levels over the floor) has `Job.HighSpots` (standable cells two below the reach with open air above:
  `HighComponents`). When the colony has a scaffold (`AnyScaffold`), `TryTakeJob` may pick such a job: the colonist
  claims it, fetches the nearest free scaffold (task `ScaffoldFetch`), carries it to a high spot, puts it up
  (`ErectTicks`), works from the cell above where it stands (`OnScaffold`, `ReachFrom`), takes it down (`StrikeTicks`)
  and leaves it as a pile (haulers return it). Abandoned at any point, the scaffold stays where it stood. Designations
  only (dig and stairs) for now. `ColonistView` raises the colonist on a pole-and-deck scaffold as it goes up.
- **Stockpile settings (`Items.Stockpile`, `Stockpiles.Zones`/`ZoneAt`, command `ConfigureStockpile`, window Stockpiles F8):**
  every zoned cell but a trade depot's belongs to one stockpile (id, colony, name "Stockpile N"). A box zoned at once is
  one stockpile: its first cell joins a stockpile of its colony it touches (8-way or a level up/down; lowest id) or starts
  a new one; a lone cell joins one it touches; one whose last cell goes is gone. Old saves group connected cells on load
  (`GroupOldCells`). Settings (`StockpileOption`): **name**; **priority** 1 (filled first) to 5, default 3: haulers take
  the best priority that takes an item, then the nearest cell (`OfferStores` keys on priority, then distance), and goods
  already stored move up to a stockpile of strictly better priority with room (`StoreView.BetterHome`; equal priorities
  never trade goods back and forth); **items it takes** by category and single item (`Accepts`; default everything):
  goods a stockpile no longer takes count as loose (`Hauling.RoleOf`) and are hauled out to one that does;
  **haul-from reach**, default `Stockpile.DefaultReach` (500) straight-line tiles, 0 = any distance: loose goods farther
  from a cell aren't brought to it (clearing a blueprint's footprint ignores reach); **workshop access** All / Only these
  (whitelist) / All but these (blacklist), by room id: which workshops' input crates and room blueprints may draw from it
  (`Lets`; walls and other structures always may); **keep at most N of each item** (`Cap`, 0 = no cap: counts what is
  stored and on its way; `StoreView` gathers counts once per search); **reserve**: colonists don't eat, burn, wear,
  furnish or fetch scaffolds from it (`Needs.Usable` is `Owned` minus reserves; machine stock limits still count it).
  The wagon's extra loads spill only into cells of the same stockpile, within its filter and cap. Snapshot 13,
  `StateHash` (settings and a `Fingerprint` of filter, list and name).
  Who hauls is set by work priorities (see Work priorities). `ItemPiles.UnitsOf(type)` is a running per-type tally
- **Production tree is data (`data/tech-tree.json`, embedded in Core, loaded by `Industry.Catalog`):** items
  (stack size, weight, model (once the 3D pile shape, now kept in `recycle/`; still read for paintings on walls), colour), 12 broad DF-style workshops (`RoomType`), their 32 stations
  (`PartType`s with role Machine; build material by size) and 90 recipes (multi-input `Ingredient`s, output
  count, labour ticks, education). Adding a product is one item + one recipe line; tiers are computed. Load
  errors throw naming the entry. Tests check the tree bootstraps from raw resources and batches fit crates.
  **Home fixtures** (category "home"): items with `fixture` (slot: bed, furniture, tableware, lighting, decor), `tier`
  (1 humble, 2 comfortable, 3 fine; `Catalog.Fixtures` per slot, validated 1..n, all makeable) and `wear` (days it
  lasts in a home: upkeep, longer for better tiers). Humble fixtures need no schooling. They are installed in homes
  (see Homes below), not used up.
  **Races** (the `races` section; `bible.md`): per side, names for items, workshops and civic rooms, stations, folk
  tiers and needs, and education levels (`*.Skins`, read through `Catalog.Skin`; `ItemDef.NameIn(race)` for names the
  sim stores). Only thematic goods are renamed (Philosopher's Stone / Singularity Core, Alchemist's Laboratory: the
  dwarves' Runewright's Sanctum, the aliens' Xenolab; the aliens' crops: quillgrass for wheat, seedcake for bread); universal ones keep the shared name. Ids and recipes never differ.
- **Factory builder (`Industry`):** a `Room` is a typed set of walkable floor cells that is always
  contiguous under the movement rules (so it may span levels joined by stairs/steps). `Rooms.Paint` takes
  every walkable cell in a click-click box (all its levels), merges into touching same-type rooms and splits
  disconnected pieces; `Erase`/lost floor (`ValidateCell`, wired into digs and cave-ins) re-split, and parts
  follow their piece or are removed if cut. Rooms and stockpiles never overlap. Parts (`PartInfo`) have
  footprints + rotation and a role: Machine (a station of the room's workshop; each placed machine is set to one
  of its station's recipes, or several: `Part.Orders`, each a `RecipeOrder` (recipe, priority 1-10, 5 at first, its own stock limit); `Part.Recipe` is the one it is on, picked afresh for each batch by `Rooms.Rotation` (smooth weighted round robin over the orders not stocked up, credits clamped to two rounds; the worker or guild starts the first that can start and reports it with `Rooms.Started`), so a 10 beside a 5 gets two batches in three and an order short of inputs waits without losing its turn. Commands: `SetMachineRecipe` (only this, by item id), `SetRecipeOrder` (add or drop; never the last), `SetRecipePriority`, `SetOrderLimit`, each `Alike` for every machine of the room making the same set (`Rooms.Alike`); F steps one machine to its next recipe alone. A machine's crates are asked for every order's inputs. **A scarce input goes to what is scarcest** (`Rooms.Yields`): a machine leaves its batch when another free machine of the room could start on the same input for a product the colony holds less of and the crates can't feed both (a textile hall spun all its fiber into thread, rope and rushlights while the loom idled and cloth ran short). It runs them in batches), Auxiliary
  (covers N machine tiles with a bonus; per family the best are assigned first, so efficiency scales with the
  room, not raw count, and lesser extras never hurt), Input crate (one input each: `Hauling.InputDemands` fills crates
  towards two batches of every input the machines need, or a hauler's full load if more (to the crate's stack), and calls only once it is a half load short, so crates are refilled by full trips; it keeps an empty crate per input that has none (only for inputs some reachable pile could supply now: crates kept for planks and cloth nobody had left a saw horse without the logs to make them; likewise only suppliable demands compete for the few a hauler weighs, so blueprints wanting what nobody has never crowd out ones that can be built), and a second crate of one input (or one holding what the room doesn't need) while another input has none is cleared for it (`Hauling.Surplus`: into the input's first crate, else the stores, else free floor nearby; a kitchen whose flour crate was refilled with grain baked nothing ever again while the colony starved, a playtest), and an output crate holding what none of its machines makes (set down there) is cleared the same way, so
  a recipe needs at least one crate per input; inputs no machine needs are hauled out; sources are loose piles, stockpiles or other factories' output crates; this is the factory
  link point: conveyor belts end at it, see Conveyors), Output crate (haulers empty it; one per product a room makes, since a crate holds one kind of item: `Rooms.Status` says when one is missing). Each order has a stock limit (`RecipeOrder.Limit`, command `SetOrderLimit`; `SetMachineLimit` sets the order it is on; Inspect: Keep in store ‹ ›, a row an order): no batch of it starts while the colony holds that many of the product (`Rooms.AtLimit(sim, machine, order)`; the machine is "stocked up" once every order is). **A limit is the colony's, not the machine's:** a playtest set one sawmill to stop at 50 planks and found 1500, made by the others. `SetLimit` now sets it on every order of the colony making the same good, and a machine without its own limit stops at the lowest the colony set for that good (`Rooms.LimitOf`, cached by version). Workers loop: reserve batch at
  every input (one pickup per crate) + space at output crate + claim machine (biggest free machine first),
  fetch each, work
  `WorkTicks / Efficiency`, store; a partial batch is allowed when the crate isn't being refilled, so
  remainders never strand. **Education** (`Colonist.Education`, levels from the catalog) gates recipes, not
  rooms. Academy recipes promote colonists one level (students = colonists one level below, reserved per
  class); founders are 1 Scholar + 2 Literates; the first Magister arrives (`ColonySim.CheckEvents`) once an
  Academy attunement circle is built. (Automatons, worker items that joined as untaught colonists, were cut: the
  folk are the expendable hands now; see `bible.md`.) Level names differ by race (`Catalog.EducationLevels`); recipes name
  the shared ones, and Academy items teach by id (`Catalog.EducationOf`). `ColonySim.Events` feeds the HUD. **Part sizes (1-5)** (same table for every station) are the core trade-off: bigger machines cost more per tile
  but need less labour per unit (batch x time); bigger tools cost exponentially more but give more bonus and
  coverage per tile. **Construction:** placed parts are blueprints (`Part.Built` false; they do nothing).
  Haulers deliver `PartInfo.Cost` onto the footprint as ordinary piles (`StorageRole.Construction`, one pile
  per cell, so costs never exceed tiles x stack limit; a hauler topping up its load brings a site no more than it still
  wants, and goods in a plan's way are set down off every plan's site, on this level or the ones by it, so spares never
  shuttle between two sites); a builder (Designations labor) reserves them, works
  `BuildTicks`, consumes them. Station costs come from the catalog by size (size 1 is always buildable
  before that station exists: logs or stone for the first ones); tools/lanterns/crates cost logs then planks. Cancelled blueprints leave their materials as loose piles. `Rooms.InstantBuild`
  is the sandbox/test switch. Internals are deliberately not an optimisation puzzle. Parts don't block movement.
  **Crates keep themselves (`Rooms.KeepCrates`, December 2026):** crates are free and stand the moment they are placed
  (`PartInfo.IsCrate`, cost 0). A workshop not set to hand crates (`Room.HandCrates`, command `SetCrates`; Inspect, Crates:
  Place by hand / Let it keep them) keeps the crates its machines want (`Rooms.CratesWanted`: an input crate for each input
  of every order, two where two batches overflow a stack, an output crate for each good; planned machines count, so the crates
  are there when they stand), placed on free floor (no part, belt, planned structure or stairs) nearest its machines, on the
  room's edge before its middle, bare floor before goods (`Part.Auto`), and takes its own crates away again once they are empty
  and nothing wants them. Runs only when `Rooms.Version` changed; candidates are sorted, so it is deterministic. Halls and
  markets (their crates are the player's stalls), homes, prisons and the civilizations' rooms are left alone. A missing crate was
  the commonest reason a playtest's workshop stood idle. A room keeping its crates and short of one says it has no free floor
  left (`Rooms.Status`). Snapshot 59, `StateHash`.
  **Roofs (`PartType.Indoors`, the tech tree's `"indoors": true`; `Rooms.Covered`/`Roofed`/`Rate`):** skilled and delicate
  stations (carving plinth, grinding wheel, loom, sewing table, fermenting vats, aether furnace, anvil, tinker's bench,
  assembly frame, all four alchemy stations, writing desk, easel, lectern, attunement circle) work at `Balance.OpenSkyRate`
  (60%) unless every cell of them is under cover: a roof on the cell, or a floor, roof or anything solid within
  `Rooms.RoofReach` (24) levels above (so rock overhead counts). Rough work (saws, stonecutting, charcoal, kilns, millstone,
  oven, bloomery, crucible, glass furnace, paper vat, colour mill, observatory) doesn't care. A machine's rate is its room's
  (`Room.WorkRate`: tools, lanterns, monuments) times that (`Rooms.Rate`), for colonists and guild crews alike.
  **Efficiency lines (`Rooms.RateLines`, `RateLine`):** each thing that speeds or slows a machine as a line with a name, its
  change, a tone (good, bad, note) and what it needs: tools and lanterns (the share of machine tiles they cover; a red "No
  tools" line saying what to place), the roof, monuments' work speed, schooling, a guild crew's pace and an unpaid charter.
  The workshop's Inspect shows them in its Efficiency section (ui.md). **Copies** (`Orders.Copies`, the copy tool; ui.md): a `BuildCopy` is plain data lifted off the map (walls, doors and windows by edge, floors, roofs, decks and built stairs, rooms by type id and cells, parts by id, origin, rotation and size with each machine's orders as item id, priority and limit), every position an offset from its corner on any number of levels, so new kinds of built thing add entries, not a format; `Copies.Lay` turns it (quarter turns; edges on doubled coordinates, parts flip `Rotated` on odd turns) and puts it at a corner, `Survey` lists what is in its way (all or nothing, like `Houses`; pieces already there are skipped), `Place` plans it through the same calls the build tools use (bottom up: stairs, floors and decks, doors and windows, walls; then roofs; then rooms via `Rooms.PaintCells` over the floor that stands now, stations as blueprints, orders via `SetRecipe`/`SetOrder`/`SetPriority`/`SetLimit`). Room cells on an upper floor not built yet wait (a room is floor). One command, `PlaceCopy(Copy, Origin, Turns)`; cultural sites and markets are never copied.
  Who builds and who runs machines is set by work priorities (see Work priorities). A workshop colonists have proven can be
  chartered as a guild: folk from the halls then run its goods machines (see Guilds in people.md). Culture goods and
  wonders carry renown (tech tree): shown in a gallery they draw pilgrims. The three **instruments** (horn at the tinker's bench, drum and harp at the joinery bench; named per race) are kept in a mead hall's crates and played there, never used up (culture.md, The Inn). An item's `worth` (tech tree, default 1) is its rarity in trade with the civilizations' sites (`civilizations.md`, Trade). Books, paper and ink, wine and bread, lamps,
  gold leaf, tools, iron and arms are what the monuments' own stations turn into their goods (`ItemKind.Culture`: tomes,
  offerings, feasts, blooms, masterworks, commissions, glory; made into a monument's store, never a pile, by several
  recipes each, so `RecipeFor` gives the first), and the wonders their keystones (the tech tree's `culture` section; see
  Cultural sites: monuments in people.md). **Tools** (the master's bench's and the carving block's input) are forged
  Unskilled from an iron ingot and a plank (December 2026; they had taken steel, so a Literate smith, a crucible and the
  whole schooling chain before the first commission: a playtest found them out of reach without several charters).

- **Raw resources:** clay and sand (the beds of rivers and lakes, the bank along them and under the ground within 8
  tiles of the water, generator 12: world.md; clay also in patches of the soil layer, sand on beaches; or sand 1 from
  2 stone at the masonry's stonecutter: a raw resource may also have a recipe, and dry sand was a few dozen tiles on a
  playtest map, capping glass, remedies and the tiers above Commoners)
  and 8 minerals (`TileInfo.IsMineral`; copper/tin high, iron middle, silver/gold/sulfur deep, aetherite
  deepest and glowing, quartz anywhere; `WorldGenerator.DepositMineral`), plus 5 gems (`TileInfo.IsGem`: garnet from
  the middle down, sapphire, ruby and emerald deep, diamond only near the bedrock; small pockets) that leave rough gems,
  cut at the glassworks' grinding wheel (emerald and diamond need Scholars), set into jewellery and regalia at the forge.
  **A lode pays** (a playtest dug its veins out for a few ore each): a metal-ore tile gives `OreYield` (4) ore, quartz, sulfur and
  aetherite `MineralYield` (2), gems one (`ColonySim.MiningCount`), and takes longer to work (`DigOre` 200, `DigAetherite`
  260, `DigGem` 300); generator 16 veins are half again as big and stretched (world.md). **Striking a lode** is told the
  first time a colony digs into or lays bare a mineral in a 32x32x16 block ("Struck iron ore! A lode lies here.", with
  where: `ColonySim.Strike`, the struck blocks saved: snapshot 82).
  Deposits grow bigger with depth and never sit in the bedrock. All natural rock yields "stone" whatever its kind, one
  dug tile in four (`Balance.StoneYield`, gravel half that; was one in two, which buried a playtest in stone)
  (`Procedural.Geology`, see world.md). Terrain colours and glow (alpha < 1) are in `WorldView.TileColor`; the palette
  holds 32 entries (1-28 tiles and rock looks, 30 unexplored, 31 far water; 29 free). Wild ferns/wildflowers give herbs.
- **Farms (`Nature.Farms`):** zoned plots grow one crop each (flax -> fiber; wheat -> grain, berry bushes -> berries
  (`BerryGrowTicks`; perennial: picked and cut back like a wild bush, never resown; `PlantInfo.IsFarmable`) and herbs on grass/soil, glowcaps
  on any floor under a roof). **Deep and drowned crops** (a playtest asked for grain and fiber below ground and under water):
  stonewheat -> grain and threadcaps -> fiber grow like glowcaps, on any floor under a roof (`PlantInfo.IsCave`); eelgrass ->
  grain and sea flax -> fiber are water crops; all four take half as long again as the fields' (`DeepGrainGrowTicks`,
  `DeepFiberGrowTicks`) and are named per race. **Drinks:** the kitchen's vats brew beer (3 grain and a plank: 2) and glowcap ale
  (3 glowcaps and a plank: 2), training brewing; folk count both toward their wine need.  on any floor under a roof). **Water crops** (`Farms.Suits`: only where the water stands at
  least half a level, sown and grown nowhere else): kelp beds -> kelp (food), oyster beds -> pearls (`PearlYield`; strung
  into pearl strands at a sewing table, a culture good) and fish weirs -> fish (food), on any bed. Game meat (raw food) comes from animals hunted (`wildlife.md`). Every `GrowInterval` ticks all plots grow at once (one flora rebuild per
  region); empty plots get a `Sow` order and grown crops a `Gather` order (Designations labor). Crops are
  harvested whole and resown. Plots, stockpiles and rooms never overlap. **Harvest limits** (`Farms.LimitOf/SetLimit`, command
  `SetHarvestLimit(crop, limit)`, a farm field's Inspect: "Harvest wheat until ‹ 24/200 grain ›"): one number a crop for the
  whole colony (fields grow huge, so not per plot); once the colony holds that many of the yield (`Farms.Enough`, via
  `Rooms.StockOf`) ripe crops stand (no Gather order, so no resowing), and untaken harvest orders are withdrawn each round
  and as soon as a harvest reaches the limit (`Farms.Harvested`); harvesting resumes when stock falls. Snapshot 43.
  **Folk fields** (command `FolkField(cell, on)`, a field's Inspect "Hand to the folk"): a field handed to the colony's
  folk is kept by farm hands from the halls, one per `Balance.FolkFarmPlots` (5) plots, after the guild crews: a kept
  plot is sown and reaped right there at the round (no orders, harvest limits still hold) and the crop is left on the
  plot for porters and haulers; plots short of hands get colonists' orders. The why and the rules: people.md (Folk fields).
  **Tree farms** (`PlantKind.Grove`, appended; the crop of a plot, never a plant itself; Build, Zones, Farms: Tree farm):
  logs with no chop orders to paint. A sapling (`Reforestation.SproutGrowth`) stands on every other cell of every other row
  (`Farms.IsGroveSpot`: x and y even; the cells between are rides, never sown), of the tree that grows there naturally
  (`FloraGenerator.GroveTree`: the biome's palette as generator 6 picks it, palms or cacti on sand, oak, birch and pine on a
  sky island, oak and birch without the terrain), grown over `Balance.TreeGrowDays` (10) like a wild one (irrigation speeds
  it), then felled by a **chop** order the farm places itself (`Farms.HarvestOrder`; woodcutters take it), leaving its logs
  (`LogYield`), and sown again. Any grown tree on the plot, wild ones too, is felled. The harvest limit counts logs; folk
  fields fell their trees in place (`ColonySim.Harvest`). A 10x10 farm is 25 trees: ~375 logs every ten days.
  **Changing a field's crop** (`Farms.SetCrop`, command `SetFarmCrop(Cell, Crop)`, the field's Inspect crop chips): every plot
  of the colony's field turns to the new crop; what stands is tended and harvested as it is first (a plot tends any farmable
  plant and fells any grown tree, whatever it grows now: `Farms.HarvestOrder(Plant)` picks chop or gather by the plant), then
  the new crop is sown. **Crop report** (`CropReport.Of`, read only, for Inspect): per crop its plots, spots (a tree farm's
  are every other cell), sown, ripe, barren (can't grow it now), irrigated, average growth, ticks to the next ripe
  (`Farms.TicksToRipe`), one harvest's yield and a day's (`Farms.CycleTicks`), and `Lines`: `RateLine`s like a workshop's
  (fertile ground / under a roof / under water, or the share barren; irrigated +50% or not; stocked up at the harvest limit).
- **Gathering:** berry bushes -> Berries, reeds/shrubs -> Fiber, herbs from ferns/flowers, only when ripe (`PlantInfo.RipeGrowth`); the
  plant is cut back to `GatheredGrowth`, not removed, so regrowth can drive future yields.

- **Heavy machinery (`Agents.MachineKind`, `Agents/ColonistMachine.cs`):** dwarven steam engines built at the artificer's
  assembly frame (Literate): a steam engine (4 iron ingots, 2 steel plate, 3 cogs), then the **excavator** (engine, a steel
  bucket forged from 3 steel, 4 steel plate) or the **power wagon** (engine, 4 planks, 2 iron ingots). Items of kind
  "machine" (`ItemKind.Machine`) roll out of the workshop as machines (`ColonySim.AddMachines`/`AddMachine`): entities
  with `Machine` set and `NoNeeds`, named in their colony's words ("Excavator 2", an alien colony's "Mining Crawler 2"), that **never work by themselves** (no priorities;
  `ColonySim.Machines` lists them, rebuilt when the roster changes). **Driven by colonists**, like a scaffold fetched for a
  high job: a colonist taking a dig/stair order (Mining) or a haul (Hauling) may first claim a free machine of its colony in
  its component (task `Board`, the job claimed or reserved meanwhile), walk to it, climb in (`MachineBoardTicks` 40) and
  drive it on to the job (`FinishBoarding`). Aboard (`Vehicle`; the machine's `Driver`), it steps at the machine's pace,
  the excavator digs `Balance.ExcavatorDigSpeed` (5x) as fast in any rock but crawls (`ExcavatorStepScale` 1.6), the wagon
  rolls faster (0.7) and carries `WagonLoads` (8) colonist loads; the machine follows its driver (`SyncVehicle`). A driver
  takes only the machine's trade (the excavator digging; the wagon hauling and shipping deals, in its priority order:
  whatever its other priorities, it got in for that work, and gets out when it runs out)
  and no scaffold jobs. It **parks** where it stands (`Park`) when nothing is worth driving to, or as soon as its task has
  nothing to do with the machine (a meal, bed, a fight, a draft, struck down), then leaves machines be for
  `MachineRestTicks` (300). **One machine to a tile:** colonists may share a tile, heavy machinery never does (parked or
  moving): a driver plans round the tiles other machines stand on or are stepping into (`PlanPath` with a machine,
  `OtherMachineCells`), checks the next tile before each step and waits up to `MachineWaitTicks` (20) for a machine in the
  way before giving the job up and planning again (`WaitForMachineAt`); machines rolled out together, or falling onto
  another, take the nearest free tile (`ColonySim.FreeMachineCell`). People on foot still pass through a machine's tile.
  **Is it worth fetching?** Judged on the run of work the machine would do before its driver gets
  out, not one job: the excavator against digging by hand, counting the open unclaimed dig/stair orders within
  `MachineClusterReach` (8) tiles and `ExcavatorClusterLevels` (2) levels of the job, capped at `ExcavatorSessionJobs` (40)
  (`ExcavatorDigCost` vs `HandDigCost`: walk to it, climb in, crawl it over, then each job dug fast with a crawl between);
  the wagon against carrying by hand, counting the haul's pile plus loose goods of its kind round it, capped at
  `WagonSessionLoads` (3) wagon loads, a whole wagon load only into a stockpile (`WagonHaulCost` vs `HandHaulCost`). Steps
  are measured in two passes: straight-line (|dx| + |dy| + 2|dz|) shortlists the cheapest machine that could pay at all (the
  most a full session could save is checked before the orders are counted), then only that one is measured by pathfinding
  (its trip to the work, the walk to it, and for the wagon the haul; the walk to the work by hand is the path the colonist
  planned anyway; `MeasureSteps`, `RouteSteps`, a long trip's first leg plus a straight line), at most three searches on
  the shared per-tick path budget (a decision waits a tick rather than spike a frame). A machine the measurement turns
  down is not measured again for that work for `MachineRestTicks` (`_machineNo`), so a machine behind a wall is judged by
  the way round it. So a single far tile is dug by hand and the excavator stays put, while a
  big excavation fetches it from across the map; and since a parked machine stands where its work was, it is beside the
  next dig there. The same test without the climb in (`ExcavatorStays`) decides whether a driver crawls on to the next dig
  or gets out, so the two never disagree; a wagon driver always drives on while there is hauling (it is faster than
  walking). The wagon: a haul to a stockpile reserves more of the source pile plus room in the stockpile cells round the
  destination (`WagonReach` 3, same level and colony), and at pickup gathers the same item from loose piles round it into
  more room (`ExtendLoad`, `PickUpSpill`, `DeliverSpill`; every reservation is released on abandon). Shipping a deal, a
  wagon load reserves room in the buyer's depot cells round the drop and goods from our store piles round the pickup
  (`ReserveTrade`, `_tradeGoods`, `_tradeRoom`); a trader on foot may fetch the wagon first if what is still owed of the
  line makes it pay (`TryFetchWagonForTrade`: nothing is reserved on the walk; aboard, it looks again). **Fuel:** charcoal. A
  firebox holds `FuelCharcoalLoad` (12) charcoal of `FuelPerCharcoal` (10) work; a dig costs 2, a wagon trip 3. Below a
  quarter the driver drives it to the nearest usable charcoal and stokes it (task `Stoke`, `TendVehicle`); empty with none
  to be had, it is parked and left a while, and an empty machine is only fetched while charcoal lies somewhere. Fuel only
  burns while needs run (sandboxes are free). Snapshot version 9 (kind, fuel), 12 (who drives which; a walk to a machine
  is let go on settle), `StateHash`. **Look (`ColonistView`):** the excavator on iron tracks, its house turning on a slew
  ring (cab, copper boiler, smokestack, glowing firebox, counterweight), a brass boom and stick with steam rams and a
  toothed bucket that scoops while it digs; the wagon a plank bed on four wheels with a boiler up front and its driver's
  load heaped in the bed; both stand 1.3x a person. The excavator's tracks (`BuildTracks`) drive forward or back along
  their line like a real one, turning only to move off it (at most a quarter turn, whichever end leads), while its house
  (`BuildHouse`: cab, boiler, boom, driver) slews on the ring to face the dig and keeps its facing while the tracks move;
  so digging a line towards itself it backs up a tile at a time without turning round. The wagon turns to face where it
  is driven. A driver vanishes into its
  machine: a small figure in its colour in the cab's roof hatch (on the wagon's footplate), its name on the machine's tag
  ("Excavator 1 · Edric"). Hover card: fuel and who drives it; machines are left out of the work grid. `--machines-demo`
  shows both at work.

- **Building model: components from workshops, machines built on site.** Anything that stays put is built where it
  stands from bulk materials plus *components* made in workshops (tiered: wooden gears at the joinery bench, no
  schooling; cogs, springs, clockwork later); anything that moves (vehicles, tools, gear, scaffolds) is made whole in a
  workshop and carried. Taking a built thing down gives back everything it cost (rearranging must be free, or players
  stop experimenting); only things destroyed (later: fire, cave-ins on them) should lose part. Blueprints still take one
  material a cell, so a machine's components go on a cell of their own (a conveyor's first tile); multi-material
  blueprints are the step that lets water wheels and pumps take gears too.
- **Conveyors (`Transport.Conveyors`, `Transport.ConveyorRouter`; commands `PlaceConveyor`, `RemoveConveyor`,
  `FilterConveyor`; Build, Structures, Conveyors):** a belt is drawn in one stroke between two things and its route is
  planned for you: an A* over open cells by the belt's own steps (flat, a ramp up or down a level that climbs in the
  lower column so it never cuts the hill, a lift straight up or down), so it follows the ground over hills, climbs
  cliffs and shafts, bridges trenches and rivers on trestles, goes round rock, trees, stockpiles, farms, parts and other
  belts (or over them) and slips through walls by a hatch; it prefers to stay low (`PerLevelUp` a tile per level of air
  under it), run straight (turns cost) and keep out of water, ends level with a crate or stockpile when it can, and is
  bounded (60k cells searched, `Balance.ConveyorMaxTiles` 1500 tiles); the tool runs the search 700 cells a frame
  (`ConveyorRouter.Search`), so a long or impossible route never stalls a frame (a route of a few hundred tiles across a
  512 map takes ~1-4k cells, a few ms). The command carries the route (letters a step,
  compared by value), the sim checks every tile again (`CanPlace`). The tools mark each end's 3x3, the crates and whole stockpiles it works with, and a bubble over it (`BeltBubbles`) naming them with the most plentiful items as chips and +N for the rest; belts are picked with the mouse only where the belt is (the bottom of its cell, or a lift's tower). **Ends:** a belt starts and ends exactly on the cells clicked (click a crate or stockpile itself and it goes on the nearest free cell beside it), and each end works with the 3x3 round it on its level (`Conveyors.Around`, `Reach`). Its start picks up from every output crate and stockpile cell there, in turn, and from its own hopper, which haulers fill: from the rest of the stockpile beside it (`Link`, the lowest id), or, with no stockpile or crate beside it, loose goods within `HopperReach` 16. Its end delivers into every input crate there (only what the workshop still needs towards two batches, as haulers would) and every stockpile there (stored in its cells up to `UnloadReach` 3 tiles from the end, part-filled stacks first, within its filter and cap; never the stockpile the goods came from, and from a stockpile only into one at least as good); an end with no crate or stockpile round it is a dump for a workshop's products (anything else would be hauled straight back). **Extending:** starting a belt on the last tile of a belt that ends on the ground lengthens that belt (`Extends`; planks only, no second drive; it stands still until the new tiles are built), so a dead end can always go on. **Splitters and merges:** the splitter tool starts a belt at a tile of another
  (a branch); any belt may end on another's tile (a merge; a merge that would loop back upstream is refused). Goods are
  addressed when loaded: the source offers its pile to the network's sinks (input crates first, then stockpiles, then
  the ground, in turn among equals: `Rotor`), the sink's room is reserved like a hauler's (`Incoming`), and every splitter
  sends a load down its branch if the branch leads to its address (`Terminals`), else on. A merge takes turns with the
  belt it joins. So belts are demand-driven: haulers see what is on its way and bring only the rest, leave an output
  crate a belt empties to the belt until it is three quarters full (`Drains`, `ConveyorCrateOverflow`), and never carry
  goods from a crate to an input crate a belt already serves (`Serves`). A filter per belt (Inspect: Carries ‹ ›) limits
  what it loads (at a source) and takes (at an end). **Running:** a tile holds one packet of up to
  `ConveyorPacketKg` (10 kg); every `ConveyorStepTicks` (10) ticks each packet moves a tile, belts processed downstream
  first so a full belt moves as one. Belts draw `ConveyorDrivePower` + `ConveyorPowerPerTile` a tile from their colony's
  power (water wheels: power is now one pool per colony, `Waterworks.SupplyOf`) and run at the share covered (none: they
  stand still, "no power"); sandboxes without needs and dev mode run free. A tile filled in (a wall, a cave-in, stairs
  carved) stops the belt until cleared (`Blocked`, noticed through `VoxelWorld.ChunkChanged`). Belts don't block movement
  or water; they take their cells from parts, racks, stockpiles, farms and structures. **Building:** a belt is planned as
  one blueprint a tile (`StructureKind.Conveyor`): a plank a tile, wooden gears for the first (the drive, or a branch's
  splitter); each tile's materials go to the first free floor straight below it (its own cell on the ground) and its
  builder works from there (a raised stretch goes up on trestles; blueprints sharing a site are summed for haulers).
  Cancel removes unfinished belts, Demolish (and Ctrl+click with the tool, or Take down in Inspect) any: built tiles
  leave their planks and gears under them, goods on the belt fall where they are, branches carry on from a hopper and
  feeders drop at their end. Snapshot 16 (15 had ends naming a crate or stockpile: converted on load; goods record whether they reserved room, `Packet.Reserved`), `StateHash` (belts and every packet), protocol 19. **Look (`ConveyorView`):**
  a timber frame with a dark belt and iron rollers laid tile by tile (`ConveyorView.Tile`: in at an edge, out at an edge; a ramp climbs across the lower tile of its pair at 45 degrees, edge to edge, so runs of ramps make one smooth slope; each tile is one of 20 swept shapes, `ShapeMesh`: an upright section of belt and rails swept along its path, straight, a quarter circle round a turn (climbing evenly round it when the turn is a ramp too) or half a tile at an end, so neighbours meet with the same section at every edge), a gearbox at each first tile, a plank bin round a hopper, slatted lift
  towers, trestle legs to the ground, planned tiles as plates, red when stopped; goods ride as crates in their item's
  colour, eased tile to tile. Hover card and Inspect say what it joins, what it is doing and why
  (`Conveyors.Explain`), what rides it and what it carries. `--conveyor-demo` shows a belt over a ridge and a trench,
  a splitter to a workshop and a hopper.
