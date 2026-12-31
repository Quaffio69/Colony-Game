# Civilizations: computer-run peoples of many sites

Computer-run civilizations (`Colony.Core.Civs`): who they are, how they choose where to live, how their sites grow, how
they are paced and configured, how they are saved, and how the system opens up for more races and lore. The canon (what
they mean for the game) is in `bible.md`; this file covers the systems.

## Where the design comes from

Other games that fill a world with self-building neighbours share a few ideas. We take these:

- **Dwarf Fortress** (entities and sites): a civilization is an *entity* of one race holding many *sites*. Raws give
  each race its biomes, values and ethics, and world generation runs a history in which civilizations found sites,
  grow and spread, so the world you land in already has a past. Taken: civilization → sites, data per race (habitat,
  values, attitudes), a history run at world generation. Not taken (yet): wars, migrations, historical figures.
- **Civilization (AI city siting)**: the AI scores candidate spots (yields, fresh water, coast, spacing) and weights the
  scores by each leader's *flavours*. Taken: placement is a score over the land, weighted per people and rolled per
  civilization (temper), with spacing rules between sites and from rivals.
- **RimWorld / Stellaris / Crusader Kings** (factions and opinion): relations are a number built from parts (a race's
  feeling, a temper, what has happened) with stances read off thresholds. Taken: `Opinion` = attitude to the other's
  race + warmth + grudge, read as Hostile / Wary / Neutral / Friendly.
- **Procedural towns** (Watabou's city generator, Banished and Songs of Syx-style organic growth, road-first growth
  in L-system city generators): towns read as real when they grow by *rules applied to the land*: streets first,
  following contours, plots claimed along them, the core denser than the edge. Not by stamping a blueprint. Taken:
  a site is built step by step from what it lacks, each building placed along its roads where the land allows; roads
  bend round hills and water; character values (density, straightness, spread) are rolled per site.

The upshot is **rules, not blueprints**: no site is a copy of another, because each one is the result of its people's
leanings, its own rolls and the ground under it.

## The layers

1. **Peoples (data, `data/peoples.json`, `Civs.Peoples`/`PeopleDef`):** a `civilization` people per race and optionally a
   `wild` one (`kind`; see Champions and wild folk below); a civilization entry per race is required (the loader throws if a race
   in the tech tree has none). Habitat (biome weights, height, flat ground, water, `aquatic`), culture weights (which
   monument kinds it raises), perk weights (what its monuments buy), building style (`storeys` its cultural sites stand,
   `delve`: halls dug under each, `plaza` chance,
   `density`/`straightness`/`spread` ranges), materials (floors, roads, walls by name), `attitudes` toward every race
   (-100..100), temper ranges (`expansion`, `pride`, `openness`) and names (civilization patterns, syllables, site
   patterns), and its ways round its halls (`ways`: `farming`, how much of its land it farms; `crops` by weight;
   `trades`, the workshops it follows by weight). `behaviour` names the rule set in code.
2. **Rules (code, `Civs.CivRules`):** every decision is a virtual method: `Habitat` (scoring a spot), `PlaceCapital`,
   `PlaceDaughter`, `Found`, `ChooseCulture`, `Grow` (a site's day), `NextStep` (what to build), `TryHall`,
   `TryCulture`, `TryField`, `TryWorkshop`, `TryYard`, `GoodsOf`, `Restock`, `GrowMonument`, `AddStation`, `RankReady`,
   `BuyPerks`, `TryGreatWork`, `ExtendRoads`, `WallMonument`.
   `CivRules.For(people)` picks the set by `behaviour` ("settlers" today). A race with novel behaviour subclasses
   `CivRules`, overrides what differs and registers itself in `CivRules.ByName`; its data still says what it likes.
3. **Civilizations and sites (state, `Civilization`, `CivSite`, `Civilizations`):** a civilization is a people with a
   rolled temper, its own `Faction` (`Faction.Civ`, `IsCiv`), its sites and its grudges. A site is a centre, a heart
   monument, halls, later cultural sites, its works (fields, workshops, yards: `CivWork`) and the goods its yards show
   (`CivGoods`), roads and plots, banked labour and industry, and its rolled character
   (density, straightness, spread, a plaza or not, its floor, road and wall materials; `Walled` is always true since
   snapshot 31).
4. **The world (the same systems players use):** a site's buildings are real rooms owned by the civilization's faction:
   its monuments are cultural sites (`Industry.Culture`) with built stations, ranks, stores, perks, spheres and culture
   borders; its halls are folk halls drawn as hamlets of its race's houses (`HallLayout`, `HomeView`); its roads,
   plazas and monument floors are laid floors; its walls are thin walls with doors; its fields are farm plots of its
   faction (the alien fields grow the aliens' own crops); its workshops are rooms with built stations. Every view
   already shows these by their owner's race. Only three things are drawn for them: the goods in their yards (piles, not
   items), their folk walking their roads, and their names from afar (see Lived in, below).

## Factions nobody plays

A civilization's faction owns rooms like a colony, so ownership checks, spheres and borders work unchanged, but:

- Its only colonists are its **champions** (layer 3, below). Its folk are **managed** (`Folk.Managed`, `IManagedFolk`): each need of a hall is met as its
  site's industry supplies it (commoners' always; artisans', burghers', luminaries' from `Balance.CivTierIndustry`
  up), newcomers move straight into halls with room (`Civilization.Newcomers`), and nobody walks: no route map, no
  gathering, porters, recruits or pilgrims. Tiers, monuments, spheres, defection and borders run as for any colony;
  its day is run by the civilization (`Folk.ManagedDay`), not by `Folk.Tick`. Its folk don't emigrate (they would have
  to walk); folk who defect or migrate to it are housed at once.
- **Nobody plays it:** commands issued as a civilization are refused (`CommandQueue.Run`), `ClaimColony` refuses one,
  `LockstepHost.Seat` and `Free` skip them, F4 skips them (`ColonySim.NextColony`), and the UI counts only
  `ColonySim.Colonies` / `ColonyCount` (multiplayer page, hosting, trade partners, HUD, dev mode: single player means
  one *playable* colony).
- **Its news is nobody's:** `ColonySim.Announce` drops events for a civilization's faction. Players hear of a new
  site founded in play ("Word comes that ...").

## Founding

- **Capitals** (`Civilizations.Create`, at world generation after the players land): civilizations
  take races in turn from a rolled first race, so every race shows up. Each scores spots on a coarse grid
  (`max(6, size/96)` tiles): `Habitat` (biome weight + height + flatness + water nearness + a roll; NaN off the map's
  rim, under water, or where the 13x13 heart can't stand level), skipping spots too near a player's landing
  (`CivColonyGap`), any site (`CivSiteGap`) or a rival's site (`CivRivalGap`, wider the more it dislikes them, narrower
  the more open it is), or whose reserve (`CivCoreRadius` round the centre) is not free. Gaps scale down on maps under
  1024 (to 40%: `CivRules.GapScale`). A civilization with nowhere to go is not made.
- **Layers** (the sky islands, generator 11: `world.md`): the sky people (`CivStyle.Sky`) found only up on the islands
  (`CivRules.InSky`: every column sampled round the heart an island's top; biome counts as grassland, water as none),
  and only they settle there: everyone else builds on the land under them. `CivRules.Surface` reads the layer of the
  civilization whose turn runs (`InLayer`, a thread-static scope set round each civilization's founding, growth, links
  and rounds): the very top (`SurfaceLevel`) for the sky people, the land's (`GroundLevel`) for the rest, so a ground
  people's plots, roads and fields under an island are laid on the land, and a sky people's streets stop at its island's
  edge (the drop to the land is a cliff). They shun the ruined keeps of the lords of the air (`world.md`): no site within
  `CivCoreRadius` + 12 of one, no plot or road over one (`CivRules.ShunnedKeep`). Ruins and raids read the layer of their site (`LayerTop`). The other layers on
  the roadmap (tower-deep, abyssal) are to work the same way.
- **Peoples:** dwarves and aliens (civilizations and wild), the **Kaijin** (race 2: `bible.md`; their
  civilizations live under the sea, below), and the wild kani (crab-folk). When a people can't place its wild sites (no shore on the map) its share carries
  forward to the next.
- **Daughters** (`Civilizations.Expand`, once a day): while it has fewer than `CivMaxSites`, when `CivFoundDays` (scaled
  by expansion) have passed since it last tried, its folk number `CivFolkPerSite` per site it holds and one of its
  sites is rank `CivFoundRank`: the same scoring, within `CivDaughterRange` of one of its sites (nearer scores better),
  clear of the players' rooms and of any other people's culture. A people's sites stand close (`CivSiteGap` 45,
  `CivDaughterRange` 120; the user's call, December 2026: "sites fairly close together"), joined by tunnels or highways
  (Links, below).
- **A site's founding** (`CivRules.Found`): its character rolled round its civilization's; its reserve claimed; its
  heart monument (the kind its people value, nudged by the land: a garden near water, a war hall facing a hostile
  neighbour) marked out 5x5 (its plan at size 1: Architecture, below) facing its first street, paved, given a station,
  walled and raised in storeys; its streets are planned first (a straight-laid site lays four avenues, one each way, so
  it stands at a cross of streets round its plaza; others one to three); a plaza
  (if it lays one); its first hall along a street (`TryHall`: where its rolled hall fits nowhere, a small 5x4 one: a
  daughter site on rough ground never got a hall, stood empty and was abandoned two weeks later, a playtest). Its name is
  one no site or ruin in the world bears yet (`Civilizations.NewSiteName`; the name pools are small).

## Growth (a site's day, `CivRules.Grow`)

- **Banked:** labour (`CivLabour` a day, more per `CivLabourFolk` housed; capped at 14) and industry (`CivIndustry`, more
  per `CivIndustryFolk`).
- **Monuments:** each makes `CivMade` per station (scaled by pride) into its store (a full store loses the rest; all of
  it counts toward the next rank); rises when everything `Folk.NextRank` asks is met, its keystone stood in for by
  industry (`CivKeystoneIndustry`, double at V); buys perks its people favour, cheapest levels first; at V, with
  `CivGreatIndustry` and a full store, becomes its kind's great work if nobody has it.
- **Building** (`NextStep`, up to three steps a day while labour lasts): a hall when its halls are 72% full (or it has
  none); a monument grown to its kind's plan for the next rank (Architecture) once floor is all that holds it back and it
  has made 60% of the next rank's good; a station while it has fewer than its rank + 1 (and room inside its edge); a
  second, third or fourth cultural site from rank II (prouder peoples sooner); walls round any monument not whole;
  storeys (and halls) for any monument short of them; a field
  while it has fewer than its halls x `farming` x 1.5 (one at least); a workshop while it has fewer than its heart's rank;
  a store yard while it has fewer than one per two workshops and one per four fields; else a hall ahead of need past
  half full. Fields, workshops and yards cost `CivFieldCost`, `CivWorkshopCost`, `CivYardCost` (cheap: they barely
  slow the monuments). A step with nowhere to go becomes a new street instead, and the site leaves that
  step for `CivRules.StuckDays`.
- **Plots** (`CivRules.Plot`): beside a road cell (every fifth, from a rolled start), on either side, a box sized by
  density; level within a step, dry, free (a tile clear of any other plot or room), no rival culture over it, within
  reach of the heart (its sphere's reach scaled by spread). The nearest to the heart wins (a fresh street, not yet paved,
  counts 6 tiles further), the more so the less it spreads, loosened by spread and a roll; one built up against its
  neighbours (plots two tiles out round it, an alley between) scores better, so buildings gather into blocks. Fields go
  just past the edge of its buildings (not of its fields: each field drove the next further out). Taking it paves the way from its street back to the paved
  roads (`PaveTo`).
- **Roads** (`LayRoad`, `ExtendRoads`, `PaveTo`): streets are *planned* (`CivSite.RoadCells`, each cell knowing the one
  it was laid on from), a step at a time, ahead or 45° either way, the cheapest by climb (never more
  than a level), turning (dearer the straighter the site) and a roll; diagonal steps take a corner too; 6 to 17 cells
  long. Nothing is paved as it is planned: plots are taken along the plan, and each new building paves the way from its
  street cell back along the plan to the paved roads (or straight into the heart), so pavement runs only between
  buildings and the site reads compact (`CivSite.Roads` is the paved cells). New streets run
  on from a road's end or branch off its side (more branching the less straight the site).


## Lived in (layer 2)

A site is more than a monument and its halls: its people work the land round them, by their ways (`ways` in
`peoples.json`), and the rules place it all along the roads like everything else.

- **Fields** (`TryField`): a plot on the *edge* of the site (`Plot` with `outskirts`: just beyond its furthest building, so
  the track out is short) on good soil (`fertile`: 70% of it fertile), wider the looser the site, of one crop its people sow
  (weighted, rolled). They are real farm plots of the civilization's faction (`Farms.AddFloorBox`), sown at once at one
  rolled stage of growth so a world opens on fields long worked. `Farms.Tended` says a faction tends its own: its plots
  are sown the moment they are bare and reaped a patch at a time once ripe (`Farms.ReapChance` a round), with no
  orders; a player's colonists never see a job there. Aliens' fields grow their own crops (the farm view draws a plot
  by its owner's race).
- **Workshops** (`TryWorkshop`): a room of one of its trades (weighted, rolled, one of each before a second), on a plot
  along the roads, floored in the site's floor, with a built station (a second from rank III), walled with a door
  onto its street (`BuildWorkshop`): 40% L-shaped (a back corner left out, paved as a yard), walls and roof in the
  site's own materials or (40%) another of its people's, and in a dense site sometimes a second storey over it in the
  site's upper material. Nobody works them yet (no orders, no crews): they show what the people do.
- **Store yards** (`TryYard`): a small plot paved in the road material, its cells stocked with piles of what the site
  makes (`GoodsOf`: the goods its workshops' recipes make and use, up to its heart's rank and one, and its fields'
  harvests; logs and stone before it makes anything), a good to a row, a fifth of the cells bare. Each day one pile in
  each yard is taken, brought or topped up (`Restock`). These are `CivGoods`, drawn by the item view as piles but never
  items: no hauler can take them, no count includes them (trade and raids come later).
- **Folk on the roads** (view only, `FolkView` travellers): one of each site's folk in 20 (3 to 30) walk from a hall out
  to its monuments, workshops, fields and yards and back, lingering at the far end (longest in the fields), mostly
  home by night. Routes are found over the ground once per change to the site, two a frame.
- **Borders** (`LandView`): every colony's and civilization's culture edge drawn as a band in its colour just inside
  the line, so neighbours' borders run side by side. Measured on a 2-tile grid at the ground's height round each
  cultural site, with the sim's own pressure (`Folk.PressureOf`), a share a frame (about a millisecond) whenever a
  site rises, grows or reaches further.
- **Names** (`LandView`): each site's name over its heart from afar (camera distance `LandView.TagsFrom` or more); a
  capital adds its civilization's name.

## Champions and wild folk (layer 3)

- **Champions** (`CivRules.Champions`, `Round`): a civilization's sites are led by colonists of its race and faction
  (`PeopleDef.Champions` a site, one more every two ranks, one more at the capital; one comes a day, at the heart,
  while it has fewer), as learned as the heart's rank, with no needs (`NoNeeds`: their people keep them; their
  faction has no housing, settlers or families: `ColonySim` skips `Housing`/`Society` for civilizations) and drafted,
  so they fight what comes near (and are armed by their site's rank: `combat.md`). Every `Balance.CivChampionRound` ticks (each on its own beat) a champion takes up its next task
  (**Champions at work**, `Round`), by the hour: at night it rests at the heart; in the evening it goes to a culture
  room or market; by day it works a station in one of the site's workshops (stands by a machine, `OrderDuty`: shown
  working until the round ends), tends a field, hunts the nearest prey on land within `Balance.CivHuntReach` of the
  site (`OrderHunt`), or else patrols a paved street. Kept by id on the site
  (`CivSite.Champions`); the fallen are struck off and replaced. They will lead caravans and war bands later.
- **Wild folk** (`kind: "wild"`, behaviour `wild`, `WildRules`): a race's folk alone. Stray homunculi (burrows, nests,
  warrens) and wild pips (hives, colonies): no champions, `maxRank` 2, rough trades (kiln, carpentry, kitchen,
  textiles), log walls and thatch, plank paths, no plazas, half the newcomers (`CivWildGrowth`). `CivSettings.Wild`
  lone sites are shared out among the races' wild peoples, each wild people one faction whose sites are all founded at
  generation and never found more (`FoundsSites` false). Otherwise the settlers' rules: the first people with rules
  of its own.
- **Roofs:** each site rolls a roof material from its people's `roofs`. Workshops are always walled and roofed. In the  game a building opens while you point at (or select) one of its rooms (the building reveal, `BuildingReveal`: the
  roof and any storeys over that room lift away), so you see the stations inside and the room's highlight.
- **Storeys and delvings (`CivRules.WallMonument`, `RaiseStoreys`, `Storeyed`/`Shortfall`):** every cultural site
  (gardens too) is walled round its ground floor, a door in the middle of its front (one opposite on a big one), and its
  body stands `StoreysWanted` levels: two, three from rank III, up to its people's `storeys` (dwarves 2, aliens 3, wild
  folk 2); its plan lifts towers over that and lowers aisles under it (Architecture, below). `RaiseStoreys` first takes
  down everything over its floor (so a grown or replanned one comes out clean), then decks each column up to its top
  (`Profile`: the body's storeys over its highest floor cell, one roofline where the ground steps, plus the column's
  lift; a court only its floor), walls each level where the next column stands lower or open, and roofs every column at
  its own top. A rank risen raises its storeys at once. A delving people (`delve`: dwarves 2, wild homunculi 1, aliens
  0) also digs `DelveWanted` halls under it (one, two from rank III), the size of its floor, two levels apart (a level of
  rock between), floored, in sound rock only (no water, bedrock or open ground below a cell; such a column is left
  out). One stair joins them all, in the tallest edge column (a tower, so its towers can be climbed), farthest from the
  door (an old stair is kept where its column still rises; stations keep off it); it goes as deep as its own column's
  rock allows. The halls are not part of the room: ranks and floor counts stay the ground floor's. A monument that
  grows takes its storeys and walls down before its new plan is painted, its old floor outside the new plan taken up
  and paved, then raises them again; its halls stay and are widened. A storeys step raises any monument short of its
  storeys or halls (sites from before snapshot 31 too). `MarkMonument` reads the ground level past a stair shaft (else
  the halls would be painted in as floor).

- **Relics** (`Relics.CivDay`, `relics.md`): a monument of rank II+ with its store full enough has a small daily
  chance (`RelicCivChance`) that its best-educated champion makes a relic; it goes to the site's treasury and its
  champions take it up. History at world generation runs it, so old worlds start with relics abroad. A people covets
  its own relics held by others (its grudge deepens by the relic's tier every `RelicCovetDays`) and warms to their
  return; a ruined or taken site strews its treasury, a victor's peace surrenders the loser's relics.

## Architecture (`BuildingPlan`, `CivRulesBuildings`)

**Styles** (`build.style` in peoples.json, `CivStyle`, `CivRulesStyles.cs`; the user's call, December 2026: "each
civilization should really have entirely unique architecture that coincides with their societies"). A civilization
keeps the style it was founded with (snapshot 46; one from before styles builds in halls, so its buildings stand as
planned).
- **Halls** (the dwarves; the default): everything below, storeyed great buildings by kind, halls and monuments dug down
  into the rock (`delve`), sites joined by tunnels.
- **Sky** (the aliens, the sky people): every great building a **disc** (`PlanForm.Disc`: a drum at the middle, a spire
  over a temple or monument, a lower rim from rank III, an open ring round a garden's or guildhall's drum). Halls and
  workshops on round plots (odd across) hung in the air as **platforms** (`Platform`: a deck `PlatformLift` (3, now and
  then 4) levels over the ground (on their sky island, ~100 levels over the land, where the world has them), only where the air over every column is clear, else on the ground), each with a
  **lift** (a stair from the ground at its rim nearest the street up to its floor). Workshops roofed as **saucers**
  (walled round the rim, the middle a storey higher). Streets laid as **rings** round the heart (`RingRadius(k)`:
  `CivCoreRadius` + 4 + 7k) joined by **spokes** (`ExtendRings`: a spoke out to the first ring and round it both ways,
  then on round a ring or a spoke out to the next), each ring walked cell by cell round `RingCells` (whole numbers only).
  The plaza is always paved as a **crop circle**: rings round the heart, the ground left between, four ways in.
- **Reef** (the kaijin): every great building but a garden a **pagoda** (`PlanForm.Pagoda`: square tiers, every second
  ring in a storey higher, a lower veranda from rank III, accent posts at its corners, a spire over a temple or
  monument); a garden a cloister round its court. **Torii** (`Torii`) over its streets as they are paved, where a street
  leaves the heart and now and then along a straight run: two posts walled round in the accent, three levels high, a
  lintel roofed across both and the street (claimed as plots of one column).

The user's call, December 2026: sites "on par with minecraft" should go further, "more varied structures, not just box
buildings of the same material ... cathedrals, courtyards, symmetry, urban sprawl ... of varying sizes and complexity".

- **Plans** (`BuildingPlan.For(kind, size, facing, limit, tall, variant)`, pure): a cultural site's footprint as columns
  round a centre, each with a lift (storeys more or fewer than its body), open (a court) and accent (a tower). Built by
  rules from its kind and size (the rank it is grown for, 1-5), mirror-symmetric across its long axis, turned to face
  its street. At size 1 every kind is a 5x5 block; from size 2 its kind's form, grown (wider, then longer) until it
  covers the floor that rank asks (`Need`: `MonumentCells`), within its footing (the heart: 7 each way in its reserve;
  any other: its plot, 13, 11 or 9 across, whichever the land gives); a plain block where the form won't fit.
  - **Temple: a cathedral.** A nave toward the door, a transept across it toward the back, an apse behind, lower aisles
    down the nave's sides; twin towers on the front corners (or one over the door), a spire over the crossing from size 4.
  - **Garden, guildhall: a cloister.** Ranges round an open court, a gatehouse over the way in; corner pavilions (most
    gardens) or a taller great hall at the back.
  - **Mead hall: a long hall.** Twice as long as wide, lower aisles, a one-storey porch; towers at its back corners.
  - **War hall: a keep.** Towers standing out past its four corners, a gate tower, an open bailey from size 4.
  - **Gallery: a rotunda.** An octagon, its ambulatory a storey lower than its drum, a spire at the middle.
  - **Library: an H.** Two wings and a centre range; pavilions at the wings' ends, a lantern over the centre.
- **Facing and fit:** the heart faces the site's first street (its streets are planned before it); any other faces the
  heart. `PlanOf` reads a standing monument's plan back (its rank's size or the next, whichever its floor matches), so
  nothing about it is saved. A tall people (three storeys) lifts its towers a storey more; a roll per site and kind
  picks a form's way (one tower or two, pavilions or none).
- **Materials** (`CivSite.Upper`, `Accent`, `AccentRoof`, rolled at founding): the ground floor in the site's wall
  material (towers in the accent), the storeys over it in its upper material (often another: stone below, timber or
  brick above), towers in the accent (another wall than the site's where its people have one) under the accent roof.
  Windows every third cell of a straight ground-floor wall and every other cell above, mirrored about the middle.
- **Shore peoples and the shallows** (`PeopleDef.Shallows`, `build.shallows` in `peoples.json`, 0-3 levels): a people
  with it builds over water up to that deep (`CivRules.Buildable`: dry, or that shallow and open to the air); the
  others keep to dry ground as before (`WetFor`). Fields and the monument's plot stay on dry ground; any other plot
  may reach out over the water, but only from flat dry ground with the bed at the shore's level or one under
  (`Fits`), and its floor is laid at the dry ground's level, wet columns decked over on **stilts** (`StiltDecks`,
  `TileType.Deck` a level down). `MarkMonument` ignores wet columns when it picks the floor level (a pond in the
  footprint once dragged a whole temple's floor down). Roads and plazas pave over the shallows too. The wild
  **kani** (0.6) have it; their ponds score shores, beaches and swamps (`water` 4).
- **Under the sea** (`build.underwater`, the `tide` rule set, `CivRulesTide.cs`): the **Kaijin** civilizations found on a
  level sea or lake bed (no rivers) under `TideMinDepth`-`TideMaxDepth` (2.5-16) levels of water, scored by depth near the
  middle of that, else on the best shore. For an underwater people every wet cell counts as ground (`CivRules.DryFor`):
  habitat, plots, monument floors, roads, highways; their fields go only under water (any solid bed is rich), others'
  only on dry land. An underwater people may sow only water crops (kelp, oysters, shoal), a land people only land ones
  (the loader throws). Their champions breathe water; captives they hold are kept in an air pocket (never drown).
  Their sites show through clear water (`rendering.md`). Fixed with them: a dwarven undercroft never breaks into a
  tunnel's roof, and a tunnel no longer treats a surface street as dug before.
- **Halls of a delving people** (`DigUndercroft`): smaller on the street (three quarters each way), with an undercroft
  dug a level of rock beneath (sound rock only), joined by a stair from the edge cell nearest the middle and painted
  into the same hall (its folk live half underground). Capacity counts both levels.
- **Courts** are part of the room (stations may stand in them), paved in the road material, never decked or roofed.
- **Furnishing** (`CivFurnishing.Arrange`, pure, drawn by `HomeView` with the homes' fixture models): a picture of the
  room, like a hall's hamlet, so nothing is saved or simulated and it grows with the building. Every storey is
  furnished: the room's own floor, and the decks raised on it and halls dug under it (open floor in its footprint, up
  to 13 levels over or under, that no other room holds), level by level, each laid out in its own frame (long axis,
  the far end from the way in). By kind: a temple's pews in rows either side of a carpeted aisle, facing a statue at
  the far end; a mead hall's long tables with benches; a library's shelves round the walls and reading tables; a
  guildhall's tables and chests; a war hall's chests, corner statues and a table; a gallery's ring of statues round a
  carpet; a garden's corner statues (lamps from rank IV); a workshop's chests and shelves; an upper storey's shelves and
  tables. Lamps on every fourth wall face, hangings between in the grand halls. Doorways (and the cell in from them),
  stairs and stations with the cells beside them are kept clear; a sparse level gets more, smaller (benches, tables).
  Fittings rise in tier with the rank (rough, plain, fine).

## Links (`CivRules.Link`, `CivRulesLinks`)

Each site but a people's first is joined, once, to the nearest of its people's older sites (`CivSite.LinkedTo`, the way's
cells in `Link`), tried once a day after founding and again every `LinkRetryDays` (10) if no way was found. Wild folk
keep to their lone sites.

- **Tunnels** (a delving people): from the lowest hall under one heart to the lowest under the other, at the deeper of
  the two levels (three lower at a time, up to three times, where the rock between won't take it), every cell sound rock
  with rock over and under it and no water beside it, so a tunnel never opens to the sky, a cave or a lake; a stair shaft
  at either end down from its hall. Floored in the road paving. Not claimed (it is under everything).
- **Highways** (others): from the site's paved street nearest the other to the other's nearest, over the land (a
  level at most a step), round water, rooms, zones and plots, on paving already laid where it can; paved, woods cleared,
  its cells claimed like streets (rebuilt from `Link` on load) so nobody of theirs builds over it.
- The search (`Route`) is a 4-way search within a box round both ends, looking through `LinkNodes` (60 000) columns at
  most, ties broken by index (deterministic).
- The Peoples window's Look tip names a site's tunnel or highway. For adventure mode later: tunnels and towers can be
  walked and climbed.

## Trade (layer 3, `CivTrade`, `Caravans`)

- **Worth:** a good is worth `TradeValueBase` x `TradeValueTier` per tier x its rarity (`worth` in the tech tree:
  gems 5-12, gold ore 6, aetherite 8, sand and stone 0.5), but a made good no less than `TradeCraftMarkup` (1.3) x its
  inputs' worth a unit made (`CivTrade.Value`, worked out once; a cut diamond had sold for a fifth of a rough one, and
  regalia for less than its gems), more for renowned and fixture goods. Prices are in marks.
- **Wares:** a site sells its goods (`GoodsOf`: what its workshops make and use up to its heart's rank and one, what
  its fields bear, what its monuments' stations use, and logs, stone and fibre when that is under four: a rank III hold
  with a field and no workshop sold only grain, a playtest), from a stock (`CivSite.Stock`) that refills a fifth of the way a day toward a cap that grows with
  its folk and shrinks with tier and rarity (`TradeStockBase`). So a rank I burrow sells grain and pots, a rank IV hold
  steel and lanterns.
- **Prices:** it asks worth x `TradeMarkup`; it pays worth x how much it wants the good (half for what it makes, 1.3x
  food, 1.15x what it can use but doesn't make, up to two tiers past its rank; 0.6x beyond). Its stance moves both
  (friendly asks 0.9x and pays 1.1x; wary asks 1.25x and pays 0.85x); a hostile people won't trade (`Refuses`).
- **Answer** (`Answer`, at once, no rolls): asks beyond its stock are cut to its stock; if what it gets is worth what it
  gives (at its prices) it accepts; if not it counters, cutting its own dearest goods first until it no longer loses;
  if that leaves it giving nothing it was asked for, it declines. The player may accept the counter, counter again (it
  answers again) or decline. Before a deal is made or agreed (`Unready`): you must hold what you offer, and have a
  depot if you get anything.
- **Caravans** (`Caravans`): an agreed deal sends a caravan from the site's heart to your depot (the straight distance
  x `CaravanTicksPerTile`, at least `CaravanMinTicks`). There it takes your side from your stores (any goods you may
  send, `Trades.Sendable`, cell by cell in order), then unloads its side at the depot and the deal is done. Short of
  goods it waits up to `CaravanWait`, rechecking every 100 ticks, then leaves with what it got and unloads the share of
  its goods that pays for. Your traders carry nothing for a site deal (`Trades.Owed` skips them). A deal done raises the
  site's industry (`TradeIndustryPer`) and warms its people to you (regard: see Diplomacy). The game
  draws a caravan as a file of the site's folk along the straight way, as far along as the sim says.
- **Commands:** `OfferToSite(site, terms)`; counters, acceptance and refusal use the colony trade commands
  (`CounterTrade`, `AcceptTrade`, `RejectTrade`) on the deal, which carries `TradeDeal.Site`.
- **UI:** the Trade window (F6) lists other colonies, each civilization's sites and the wild sites (rank, stance) to
  trade with; a site's wares show finest first with its asking price, your stores with what it pays, and a line saying
  whether it would agree. The Peoples window has a Trade button per site.

## Diplomacy (layer 4, `Diplomacy`)

- **Regard** (`Civilization.Regard`, per faction, −60..60): what that faction has done by the people, part of its
  opinion. A trade warms it (`TradeWarmth`, up to `TradeWarmthMax`); a gift (an offer to a site asking nothing back,
  the Trade window's Give as gift) by its worth (a point per `DiploGiftPer` marks, at most `DiploGiftMax`); making a
  pact `DiploPactMade`; ending one −`DiploBreak`; an insult −`DiploInsult`; a refused pact −`DiploRefusePact`; a tribute
  paid `DiploPaidTribute` (and the grudge halved), refused −`DiploRefuseTribute`. It fades a point every
  `DiploRegardFade` days toward its rest: 0, or `DiploPactRegard` under a trade pact.
- **Pacts** (`CivPact`, per faction): a **trade pact** (its sites ask `DiploPactAsk` and pay `DiploPactBid` of their
  prices; regard rests higher) and a **border pact** (each side's culture leaves the other's be: no grudge where they
  meet, no folk defecting across). A colony proposes from the Peoples window (`Parley`): agreed at once if the people
  is friendly (trade) or not wary (borders). Either side's pacts lapse when the people turns wary. Peoples make them
  among themselves when both are willing (both friendly: trade; neither wary and sites within `DiploNear`: borders),
  announced to the colonies. `Diplomacy.Has(a, b, pact)` asks either way round.
- **Envoys** (`Envoy`): a civilization (never wild folk: nobody to send) may send one to a colony once
  `DiploEnvoyDays` have passed since its last (a `DiploEnvoyChance` roll a day), from its site nearest the colony,
  walking there like a caravan: to offer a trade pact (friendly, none yet), a border pact (not wary, none yet, a site
  within `DiploNear` or a grudge), to demand a tribute (wary or hostile, or a grudge of 15: the one or two goods you
  have most worth of to it, about `DiploTribute` marks, never more than half of any), or to bring a gift (friendly,
  under a trade pact: its finest ware in stock, about `DiploGift` marks, left at your depot or landing). It waits
  `DiploEnvoyWait` for your answer (`AnswerEnvoy`; paying needs the goods in your stores, taken as a caravan takes
  them); unanswered it leaves, taken as a refusal.
- **Envoys in person** (snapshot 76): an envoy is one of its people, named in its race's words when it sets out
  (`Envoy.Name`, as learned as its site's heart's rank). Off the map, on the road, the game draws it as one
  champion-sized figure walking from its site. When it comes it steps onto the map as a colonist of its civilization's
  faction (`Envoy.Person`; armed like a champion of its site, on its guard), `EnvoyStandoff` tiles out from the colony
  on the side its site lies (`Envoy.Entry`, found as a war band's way in is: `Wars.EntryToward`), and walks to the
  colony's heart (`Envoy.To`: the heart monument's floor; a gift-bearer the depot, else a spot by the landing, never the
  landing column's foot). While it waits it strolls about the heart (another spot every `EnvoyWanderTicks`, within
  `EnvoyWanderReach`); a gift-bearer leaves its goods once it reaches the depot. Answered or tired of waiting, it walks
  back out to where it came in (`EnvoyLeaveTicks` at most, then its people fetch it) and leaves the map
  (`ColonySim.Withdraw`) for the road home. At war it leaves at once. Killed or taken captive here, its business ends
  and its people take it ill (`DiploEnvoyLost`). `Diplomacy.EnvoyOf(colonist)` finds the envoy a colonist is. Its news
  is about it (`SimEvent.Subject`: a click on the letter goes to it and opens Inspect) and names its people
  (`SimEvent.Party`); Inspect on it shows whose envoy it is, what it comes for and how long it stays, with Answer
  (Peoples) and **Show civilization** (the camera to its people's capital's heart monument, at that monument's level).
  An envoy from an older save goes on unseen as before.
- **Commands:** `Parley(civ, act)` (propose or end a trade or border pact, insult, declare war, offer peace), `AnswerEnvoy(envoy, accept)`.

## War (layer 5, `Wars`)

A hostile people may declare war on a colony, and a colony on a people; at war their champions and its drafted colonists
fight on sight, trade, pacts and envoys stop, and the people sends war bands of its champions (armed by their site's
rank) that come onto the map, fight the colony's fighters, loot its stores and go home; peace when the people is worn
down. The rules are in `combat.md` (Fighting; War with the peoples).

Layer 2 (`combat.md`: Levies; Sieges): war bands take folk of their site's halls along as levies, and those of a site
of heart rank II+ come as a host that makes for the colony's heart and sacks it if it holds it unopposed. A site whose
heart foes come near calls its levy and sends its champions out; foes holding its heart with no defender near sack it
(half its stock strewn there for the taking, folk flee, its people wearier of the war). The Peoples window shows each
site's levy, siege and sack, and the war's levies fallen and sacks; saved since snapshot 33.

Layer 3 (`combat.md`: Sites lost and taken): held on past the sack (half a day in all), a heart changes hands. A colony that
takes a people's site gets all its rooms (monuments, halls, workshops) and fields, with the folk who stay (30% flee); its
champions and levies withdraw to the people's nearest site, and the rest of its stock lies strewn in the heart. A
people left with no site it founded is no more (`Civilization.Gone`): its wars end. A host that takes a colony's heart
holds it as an outpost (`CivSite.TakenFrom`): it never grows and is given back at peace, or retaken by holding it. Saved
since snapshot 34.

Ruins (`combat.md`: Ruins): a colony at war may raze the sites it holds rather than take them, and a site left with no
folk for 15 days is abandoned (never its people's last). A ruin's rooms are gone, most of its roofs and half its walls
fallen in, its goods left lying; `Civilizations.Ruins` remembers it (listed in the Peoples window, named on the map).
Saved since snapshot 35.

Wars between peoples (`combat.md`: Wars between peoples): a people hostile to another may go to war with it; their war
bands march on each other's nearest sites, and a heart held half a day changes hands (the site joins the victor and grows
by its rules from then on) or, for a victor with no room for more sites, is razed. A people's last site only yields
(only a colony ends a people). Peace when one side is worn down. Saved since snapshot 36.

## Pacing and difficulty

Measured with the bench (`-- civs 2048 150 4 normal`): at Normal a capital houses ~200 folk by day 20, is rank II by
day 30-40, III by day 60, IV by day 110-120, V past 150; a civilization founds a site about once a month once its capital
is rank II, up to five (the measure since the closer, more numerous sites of December 2026: `-- civs 1024 150 3 normal`;
also two wild peoples). A civilization day costs ~21 ms on average (worst ~60 ms) on that map, once a game day.

| | Peaceful | Easy | Normal | Hard |
|---|---|---|---|---|
| Labour, industry, good made, newcomers | slowest | slow | steady | fast |
| Most sites | 3 | 4 | 5 | 7 |
| Days between foundings (before temper) | 50 | 40 | 32 | 22 |
| Culture presses on others (borders, defection) | no | yes | yes | yes |

History (`CivSettings.History`): None (they land when you do), Young (20 days), Established/"Settled" (60), Ancient
(150), run at world generation (`Civilizations.RunHistory`: the same days as in play, quiet).

## Opinions

`Civilization.Opinion(sim, faction)` = its people's attitude to that faction's race *as it is now* (a player picks a side
after landing) + its warmth (temper and a roll) + its regard for that faction (what it has done by them: see Diplomacy)
+ its grudge against that faction (−2 a day while that faction's culture
holds one of its hearts, unless they have a border pact, down to −60; forgiven a point every five days)
+ its ways against that colony's (+4 for each custom they share, −4 for each they hold opposed: a civilization keeps one
way of a custom or neither, rolled from its seed against its people's `customs` leanings; `culture.md`, Ways) + the colony's Envoy (+5 while the seat is held, +10 once its holder's petition is granted; `culture.md`, The Council)
+ a shared god (+10 when the colony's favoured god is the one the people holds first; for 20 days after the colony gives
folk to a god, +8 from a people holding that god first and −8 from the rest; `culture.md`, Faith). Stances:
Hostile ≤ −40, Wary < −10, Friendly
≥ 25, else Neutral. Used today in placement (keeping away from disliked peoples, a war hall facing hostile ones) and
shown in the Peoples window (the tip breaks it down); trade prices, diplomacy and war read it (a hostile people may
declare war; peace hangs on opinion and weariness: `combat.md`).

## Configuration

- **Menu:** New colony → Neighbours: Peoples (civilizations: None, 1, 2, 3, 4, 6), Wild folk (lone sites: None, 2, 4,
  6, 8), Pressure (Peaceful, Easy, Normal, Hard), History (None, Young, Settled, Ancient). `Main.CivOptions`, kept for
  the session; Host a new world uses them too. Default: two civilizations, four wild sites, Normal, Settled.
- **Recipe:** `GameSettings.Civs` (`CivSettings`: count, difficulty, history, wild), written after the world shape: save
  version 4, snapshot 27, protocol 40. Older records read as no civilizations. The wild count rides behind the count
  byte's top bit, so records from before wild folk still read (as none).
- **Dev flags:** `--civs=N`, `--civ-wild=N`, `--civ-difficulty=...`, `--civ-history=...` (dev runs otherwise have none); the startup log
  lists each civilization's sites and where they are (for `--look=X,Y`).

## Saves, hash, determinism

`Civilizations.SnapSave`/`SnapLoad` (section "civs", after conveyors): settings, the day, every civilization (temper,
grudges, founding clock) and site (character, labour, industry, stuck step, room ids, roads, plots, works and yard goods,
since snapshot 28; champions, roof, stock and caravans since 29; regard, pacts, envoy days, envoys, and the road plan's
links and paved cells since 30: older roads load as all paved; wars, truces and war bands since 32; upper, accent and accent-roof materials and links since 40, older sites built in their wall and roof throughout; each civilization's people by a stable key, race × 2 + wild, since 45: older saves held an index into the list, remapped by `Peoples.ByOldIndex`, so adding a people never shuffles the saved ones; each envoy's name, learning, colonist and way in since 76; a champion's duty post (`ColonistCombat.Duty`) since 80); on load each
civilization's faction is relinked (`Faction.Civ`, `Folk.Managed`) and the claimed columns rebuilt. `StateHash` takes
`Civilizations.HashParts`. Every roll is a hash of the civilization's seed, the site and its step count; nothing
enumerates a hashed container (claimed columns are only tested). Lockstep: civilization days run inside `ColonySim.Step`
on every peer alike.

## UI

- **Peoples window** (Stats, `CivsWindow`): each civilization (race colour, name, stance with the opinion in its tip,
  folk, sites, temper in words) and its sites (name, heart's kind in its own race's words and rank, folk, halls, a
  Look button that frames it at its own level; the tip says how far and which way from your landing). Diplomacy: envoys waiting on you
  at the top (Agree or Pay, Refuse, hours left, Find to go to one in person; a gift-bearer only Find; those on the way), war bands against you above them (on the way,
  raiding, falling back; Look); per people its pacts with you and with other peoples, and buttons to propose or end a
  trade or border pact, to insult and to declare war; at war, a line with the war's tally and Offer peace instead.
  Captives (`combat.md`): yours of each people by fate, and your colonists the peoples hold, with a Ransom button.
- A civilization's rooms show in hover and Inspect as "Belongs to ..." like any other colony's.

## Next (see `roadmap.md`)

Caravans between their own sites, alliances in war, workshops that really work (crews, goods
that feed trade), migrations between peoples, resettling ruins, histories and figures (a chronicle of each civilization),
named rivers and regions, the peoples after the Kaijin (`roadmap.md`, Peoples).
