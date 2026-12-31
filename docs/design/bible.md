# Game bible: what Colony is, and who lives in it

The vision and the canon every other design doc serves. When a feature, a name or a look is in doubt, this decides it.
Systems detail lives in the other files; this one says *what* and *why*.

## The game in one breath

A 3D grid colony builder in the spirit of Dwarf Fortress. You lead a small band of **colonists** into the mountains,
hollow out the rock and raise ever-larger, more productive factories (food, clothing, metals, arms, crafts, then long
chains of advanced goods), and a swelling population of **folk** grows up around them. The goal is open-ended growth:
more people, better educated, more sophisticated, over time. Multiplayer: each player is a colony in one shared world
(trade, cooperate, compete).

The title screen and launcher say **dig deep · build big · grow a people** (the original line). The sides have no taglines of
their own.

## Two sides, one game

There are two versions of the game, chosen per colony. They are **reskins of one simulation**: every rule, recipe,
number and id is the same; names, models, colours and colonist names differ.

| | **Dwarves** (race 0) | **Aliens** (race 1) |
|---|---|---|
| Who | Magic-working dwarves: mage-smiths who bind runes into steel | A stranded alien crew from the stars, building out from their wrecked ship and farming crops from its seed vaults |
| Their folk | **Homunculi**: little vat-quickened people, pot-bellied, big clay heads, ember eyes | **Pips**: small bright natives of the world, bean-shaped, one big eye, an antenna whose bulb glows |
| Look | Wood, stone, brass, firelight; squat bodies (stout, round or barrel) in tunics of each dwarf's colour over trousers, belt and boots (or less, as their clothes wear thin), beards, a glowing rune brooch at the collar; nobles in capes | Hull-white composite, graphite, safety orange and teal fittings, plasma-blue fire, signal-cyan glows; a flight suit in each alien's colour, a great lavender head with two big dark eyes and a glowing crest stone |
| UI theme | Hearth (warm amber) | Orbit (hull white and signal cyan) |
| Colonist names | Dwarvish: Thrain, Bofrik, Grimrun | Alien: Zhal'kiri, Quorvex, Qethuun |
| Education | Novice, Adept, Runecaster, Archmage | Cadet, Specialist, Savant, Overmind |
| Folk tiers | Clayborn, Quickened, Gilded, Luminous | Hatchlings, Foragers, Elders, Radiants |
| Folk home / market | Warren / Market | Hive / Exchange |
| A cultural site (every one is one) | Monument | Beacon |
| Cultural sites | Lorehold, Rune Temple, Mead Hall, Glowcap Grotto, Hall of Wonders (gallery), Guildhall, Hall of Arms | Data Vault, Resonance Spire, Commons Dome, Biodome, Star Gallery, Trade Nexus, War Dome |
| Monuments' goods | Lore-tomes, offerings, feasts, blooms, masterworks, commissions, glory | Data Cores, Harmonics, Revels, Specimens, Exhibits, Contracts, Honours |
| Crops | Wheat, herbs, glowcaps, flax, berry bushes; grain, flour, bread, berries, berry wine | Quillgrass, spiceleaf, lumen moss, silkreed, sugarpod vines; quillseed, quill meal, seedcake, sugarpods, pod nectar |
| Magic and wonders | Glimmer dust, quicksilver, runestones, grimoires, the Philosopher's Stone | Nanite dust, ferrofluid, circuit slabs, star codices, the Singularity Core |
| Great machines | Steam engine, excavator, power wagon | Engine block, mining crawler, cargo hauler |
| Beds | Straw pallet, wooden bed, canopy bed | Moss mat, sleep pod, dream pod |
| Folk houses (halls) | Cottages: stone below, jettied timber and plaster above, thatch, red tile or slate roofs, chimneys, round doors | Stacked pods: pastel shells, orange trim, glowing portholes, domes and antennae |
| Their civilizations build (`build.style`) | **Halls**: storeyed halls, cathedrals, keeps, dug down into the rock beneath; sites joined by tunnels | **The sky** (the aliens are the sky people, the user's call): round halls and workshops hung in the air on platforms with a lift down, up on **sky islands** of cloud over the land (vines hang down to it), round great buildings, streets in rings round the heart like crop circles |
| Banner | `#e0a040` | `#4fc8e8` |

We keep calling them **colonists** and **folk** in rules, code and docs: those are the roles; Dwarves/Aliens and
Homunculi/Pips are what each side sees.

**Universal vs thematic.** Only the thematic goods get race names: the arcane (alchemy, attunement, aether), the
wonders, the learning (books, treatises, grimoires, education levels), the great machines, the beds, and **the crops**
(the aliens grow their own analogues of ours: same plots, same yields, their own names and models). The universal ones
keep one name for everyone: logs, planks, stone, charcoal, ores and metals, glass, cloth, fiber, weapons and armour and
so on. Wild plants and trees are the world's, shared by both. When adding content: give it a shared name; if it is magic,
learning, a wonder, a crop or otherwise flavour-bound, give each race its own name in the tech tree's `races` section.

Aliens are living people: they eat and sleep like dwarves, so food and rest need no words of their own.

**Why two sides.** Choosing a side is the first decision in multiplayer and gives each player an identity in the shared
world, while equal rules keep it fair: a dwarf hold and an alien landing can trade, help or out-build each other on the
same terms.

**A side is for life.** A colony chooses its side once, when it is founded (or when a player first takes a free colony),
and keeps it: no switching mid-game. Dev mode is the exception, for looking at both.

## A third people: the Kaijin (race 2, under the sea)

The first people beyond the two sides, and since December 2026 **a side to play** too. Their civilizations live on the
sea floor: halls, shrines, streets and fields all under the water (the `tide` rule set, `underwater` in
`peoples.json`). Views draw any number of races: a race names the look it is drawn with (`look` in the tech tree's
`races`, `RaceLooks` in the game; a new race can borrow another's until it has its own).

- **Who.** An old sea-people, half axolotl and half court: sort of Japanese, sort of Atlantean, sort of ancient. Their
  champions, the **Kaijin**, are robed axolotl-folk: broad flat heads, soft skin in the colours of the real morphs (pale
  pink, wild olive, golden, inky black, mint...), small dark eyes set wide, a wide smile and three frilled gills a side in
  a colour of their own (crimson, pink, magenta, coral...), a red sash on the robe, a pearl or a jade circlet for the
  grand. Their folk, the **kani** (December 2026: they were kappa), are little crabs, shell and claws in their tier's
  colour, eyes on stalks, and a pearl glowing on the back.
- **Words.** Education Diver, Tide-reader, Coral Sage, Deep Oracle; folk tiers Fry, Shoalkin, Pearled, Moonlit; their
  cultural site is a **Shrine** (Hall of Pearls, Scroll Grotto, Tide Shrine, Bathhouse, Coral Garden, Guild Pagoda,
  Trident Hall); crops paddy rice, plum trees, lantern kelp; goods rice cakes, plum wine, scrolls, sutras, the Heart of
  the Deep, a Tide Engine, a Burrowing Crab, a Turtle Barge. Names like Umitaro, Reinosuke, Shiomaru. Banner `#e0503c`.
- **Look.** Vermilion lacquer and ebony, verdigris bronze, jade, pale sea-stone, rice paper, pearl, and the cold
  blue-green glow of deep-sea lanterns in place of fire. Their houses are little pagodas: a stone plinth, paper walls
  between red posts, a wide flared roof per storey (reed thatch, green glaze, then dark tile, a gilt finial and a pearl
  for the Moonlit).
- **Where.** Under the sea: their civilizations ("The Tide Court of...", "The Shogunate of...") found on a level sea or
  lake bed 3-16 levels down and build their whole sites there ("Okejima Deeps", "...Reef"), farming kombu forests, pearl
  beds and carp weirs; the wild kani keep to pond hamlets on the shore ("Snipko Pond"), built over the shallows on stilts.
  Their trades are real industry: kelp and fish feed anyone, pearls string into Pearl Rosaries.
- **How they differ.** In body only (below): they breathe water and swim like fish, and walk slowly on land.
- **How they build.** Stepped pagodas (square tiers, accent corner posts, a spire over a shrine), torii gates over their
  streets; in their halls they walk the floor, out in open water they swim low with a fish's kick.

### Bodies: the one place races differ in rules

The reskin contract says rules never differ by race. The exception is the **body** (`races[].body` in the tech tree,
`RaceBody`): how well a race can swim when born and at best, how long it holds its breath, whether it has gills, and
how fast it walks and swims. Kept to bodies, it stays a matter of nature, not of rules or recipes:

| | Dwarves | Aliens | Kaijin |
|---|---|---|---|
| Swimming at birth (0-100) | 0-8: they bob a moment and sink | 25-45: average | 75-90: like a fish |
| Best they can learn | 25 | 70 | 100 |
| Breath | short | average | gills (never drowns) |
| On land / in water | normal / normal | normal / normal | slow (×1.45 a step) / fast |

Anyone gets better by swimming (`people.md`, Swimming); a race's cap is as far as it can go.

### How the reskin works (the contract)

- `data/tech-tree.json` `races`: per race, names for items, workshops and civic rooms (with blurbs), stations, crops
  (`plants`, by `PlantKind`), folk tiers, folk needs and education levels, plus the side's name, colonist/folk words,
  about, colour and name style. Anything left out keeps the shared name. Every key must exist (the loader throws
  otherwise).
- `Faction.Race` and `Faction.RaceChosen` (snapshot 22: one byte, the high bit for chosen; in `StateHash`): which side a
  colony is and whether it has chosen. Set by the `ChooseRace` command, which the game sends when a player starts or
  joins a colony as the side picked in the menu. Once chosen it is refused unless dev mode is on (the main menu offers
  the side switch only then, or to a colony from an old save that never chose). It renames the colony's colonists in the
  race's style and its machines ("Excavator 2" becomes "Mining Crawler 2").
- `Catalog.Skin`: the display race (the local player's colony; -1, the default, shows shared names, which headless tools,
  tests and playtests use). Item, workshop, station, plant, folk tier/need and education `Name`s read it. **The
  simulation never decides anything by a name and never hashes one** (ids do that), so two players on different sides
  stay in lockstep. Names stored in the sim (colonists, machines) are made in the owning colony's words, never the
  viewer's.
- The game draws by the *owner's* race: colonists (`ColonistView`), folk (`FolkView`: one mesh, the shape picked per
  figure in the shader), station models (`RoomView`: the station redesign, a model per race and size; lanterns and crates by race, tool racks by race and workshop), what they build with
  (`EdgeView`, `CoverView`: walls, doors, windows, floors, stairs and roofs keep their material's look and wear the
  builder's trims: dwarven rune-lit stone footings and pillars, alien hull-white rails and glowing seams, kaijin
  red posts, black beams and upturned eaves; walls keep no owner, so the race is the site's or the nearest colony's), home furniture and the halls' houses (`HomeView`), machines, and crops
  on a colony's farm plots (`FloraView`). The world itself (terrain, water, wild plants and trees) is shared and looks
  the same to everyone.
- The launcher shows both: a dwarven hold and an alien landing with its violet fields on its map.

## Two tiers of citizens

The heart of the design. We push this further over time.

- **Colonists are champions.** Tough, smart, hard to find and expensive to lose. A few dozen at most early on, each one
  simulated, named and cared for: they are the colony's skilled hands, its soldiers, its teachers and its leaders.
  They solve production problems by hand; once a problem is solved, they hand it on and move to the next one.
  Recruiting one is an event (founders, settlers, the folk's best sent up from the halls, a wandering master), and
  losing one should hurt. Each has a face of its own (`people.md`, Faces): skin, hair, eyes, a dwarf's beard, an
  alien's antennae, a kaijin's gills, drawn as ASCII in Inspect and in its big strokes on the figure, passed down to
  its children.
- **Folk are expendable but useful.** Homunculi, pips and kani by the hundred and thousand, simulated as counts and a flow
  field, not agents: they live in halls, rise through tiers when well supplied, haul as porters, crew chartered
  workshops (guilds), make pilgrimages and migrate to the better-kept colony. Losing some is a cost, not a tragedy.
  They are why the automation chains exist: to keep them supplied.
- **Automatons are gone.** Built workers duplicated what folk do better; cutting them keeps the two tiers clean.
  (Porters and machines are the only colonists with no needs, `Colonist.NoNeeds`.)

Where it is heading (not built yet; see `roadmap.md`): colonists become sturdier and more capable than folk in every way
(health, work speed, combat, leadership bonuses for the folk they oversee) and rarer to come by; folk take over more and
more of the ordinary labour (digging, building, farming crews), so the colonists' time goes to what only they can do.

## Threats

Today: **wild beasts** (`wildlife.md`): predators that turn on a lone colonist when starving, and ravagers (dire wolves,
bloodtusks, a basilisk...) that roam far off until a colony's scent draws them (from about its second week; only as many as it can stand, and they go once glutted or bloodied); and the **culture of the civilizations** (below), which
presses on a colony's borders and draws away the folk of its badly kept halls. Direction: the
civilizations as the world's real neighbours: peoples who grow, trade, quarrel and in time raid on the same rules as
players, so the world fills with neighbours, not monsters.

## Civilizations: the world's other peoples

Systems in `civilizations.md`. The canon:

- **A civilization is a people, not a player.** Like Dwarf Fortress's civilizations, each is one race holding many
  **sites** (holds, landings, towns), founded and grown by the computer. Players are colonies; civilizations are the
  peoples around them. A world is made with some already grown (a history of days run before anyone lands).
- **Civilizations are led by champions; wild folk lead themselves.** A civilization is a race's colonists with their
  folk, as yours is: each site has a few **champions** (real colonists of its race, one a site and more as it rises),
  who guard it, walk its streets and will lead its caravans and its wars. Beside them live the **wild folk**: stray
  homunculi (vat-born, their makers dead or gone) in burrows and nests, and wild pips (the natives as they live with
  nobody to rally them) in hives. They are folk alone: no champions, lone sites that never found others, rough
  thatched buildings, no higher than rank II, plainer names ("Grubnip Burrow", "The Bipzz Colony"). So colonists stay
  rare in the world, and the folk-only peoples are clearly the lesser.
- **Every site is built round a monument.** A site's heart is a cultural site of the same kind players raise (a mead
  hall, a library, a temple...), with stations, a store, perks, ranks and a sphere; its halls fill the sphere as hamlets
  of its race's houses; later monuments of other kinds join it. Round them its people live by their ways: fields on the
  edge of town (aliens grow their own crops), workshops of the trades they follow (dwarves the forge, smelter and
  mason's yard; aliens the artificer's, the glassworks and the alchemist's), store yards of what they make, and their
  folk walking the streets between. Its culture is real: its borders push on yours, and yours on its, and the line is
  drawn on the map. Its workshops are roofed, and every cultural site stands walled, two storeys or three, roofed over
  the top; dwarves, a people of the deep, also dig halls under theirs, so a hold shows above ground and goes on below
  (aliens build only up). Point at one to see inside. Its roads run only
  between its buildings: a site is a compact cluster, never streets out into empty land.
- **You can trade with any site that doesn't hate you.** Each sells what it makes: a wild burrow its grain, clay and
  pots, a great hold its steel and lanterns, so what a site offers tells you how far it has come. It names its price
  (dearer for rare and fine goods, dearer still if it is wary of you), answers at once, and sends a caravan to your
  depot. Trade warms a people to you; a gift more.
- **Rules, not blueprints.** No site is a copy of another. Each grows step by step from what it lacks (housing, floor
  for its next rank, a second culture), each building placed along its own roads where the land allows, its roads
  bending round hills and water. Each civilization rolls its own temper within its people's leanings, and each site its
  own character (how densely it packs, how straight its roads run, how far it spreads, whether it walls its monument).
- **Peoples, not just two sides.** The two sides are the first two peoples. A people is data (`data/peoples.json`:
  where it likes to live, what it values, how it builds, how it feels about each race, its temper and names) plus a
  rule set in code (`behaviour`). A new race brings a skin (`races` in the tech tree) and a people; if it behaves in a
  way no rule set covers (the **Kaijin** under the sea: `tide`, which only picks where to found and lets `underwater`
  count every wet cell as ground; a hive that tunnels rather than builds), it brings its own rules, overriding only what differs.
- **Peoples have feelings about each other** (the lore hook). Each people has an attitude toward every race, from
  hatred to love (dwarves like dwarves and are cool toward aliens; aliens like their own kind and are slightly wary of
  dwarves). A civilization's opinion of a neighbour is that attitude, its own temper, and what has passed between them
  (friction where cultures meet, slowly forgiven) and what you have done by it (gifts, trade, pacts kept or broken,
  insults, tribute paid or refused, slowly fading). It decides where it settles (far from those it dislikes), what it
  charges, and
  whether it makes pacts; it will decide war.
- **Diplomacy is pacts and envoys.** A people agrees a trade pact (better prices) when it is friendly and a border pact
  (neither culture presses on the other's) unless it is wary; pacts lapse when it turns wary. Peoples make pacts with
  each other the same way. A civilization sends envoys (one of its champions) to offer pacts, to bring gifts to friends,
  and to demand tribute of those it resents; you answer before the envoy leaves. Wild folk send nobody.
- **Where they live is who they are.** Dwarves seek the heights, alpine rock, taiga and volcanic slopes; aliens the
  flats, grassland, savanna, jungle and shores. Lore can sharpen this per people (a sacred mountain, a hated swamp).
- **Configurable:** how many peoples share a world, how hard they push (Peaceful: they claim no land; Hard: fast and
  many-sited) and how long they had before you landed are chosen in the New colony menu.

## Tone and art direction

- The world is a pixel-art diorama (Dwarf Render kit, ASCII far view; `rendering.md`), shared by both sides.
- Dwarves: dwarfpunk with real magic. Warm light, brass and stone, runes that glow, alchemy beside steam.
- Aliens: grounded sci-fi. Clean hull panels, graphite frames, cyan signal lights, plasma instead of fire, a crashed
  crew from another star making a home on a wild world; their fields are strange (violet quillgrass, ember-red
  spiceleaf, glowing lumen moss and amber sugarpods) beside the world's own green.
- Homunculi read as made, earthy and a little uncanny; pips as alive, bright and eager. Both are small (half a colonist)
  so a crowd reads as a crowd and a colonist stands out in it.
- Words: plain and short in the UI; the flavour lives in names, not in long explanations or slogans.

### Voice

Two registers. **Mechanics** (tooltips, menus, letters' advice, tool names, window headings) are plain, short and the
same for everyone: say what a thing does in as few words as it takes, and never rename a designation or heading for
flavour. **Flavour** (notices, colonists' talk, customs, chronicle) is spoken by the owning colony's race, and is a skin
like a name:

| Race | Voice | Sounds like |
|---|---|---|
| Dwarves | the Ledger: a tired guild clerk keeping the hold's book. Clipped, dry, a little blaming | *Torvi has quit the hold. Cause: empty pantry.* |
| Aliens | the mission log: a stranded crew still filing reports; procedures politely failing | *CREW UPDATE: Vael departed, hungry. Unscheduled.* |
| Kaijin | the tide: slow, unbothered, a shrug at time | *Hm. Oru was hungry. Now Oru is gone.* |

News told to the whole world (a town founded far off, a war between peoples) uses a neutral traveller's-word voice.
The notices live in `data/voice.json` (`Lore.Voice`): per key, its placeholders and a few ways of saying it per race,
picked by a hashed roll so every machine shows the same line; frequent news (folk arriving, low food, pilgrims) gets
the most variants. Customs have an `<race>_about` line each, talk pools take per-race lines (`data/talk.json`).
Rules of thumb for new lines: no colon after a clause, no balanced proverbs, one concrete detail beats a general
claim, characters may be petty or wrong, and a line keeps any word the game keys a letter on ("scent").

## Decided (December 2026)

- The second side is **aliens**, not robots: living people who eat and sleep, so food and rest keep their words.
- Aliens farm **their own crops** (analogues of ours, same rules); wild plants stay shared.
- **No taglines** for the sides, and the "runes or rivets" line is gone; the title keeps its original "dig deep · build big · grow a people".
- A colony **keeps its side**: chosen at founding, switched only in dev mode.
- **Monuments** are the pivot of a grown colony: every cultural site (library, temple, mead hall, garden, gallery,
  guildhall, war hall) is a monument of rank I from the day it is zoned, and a workshop of its own buildings (shelves
  and desks, an altar, a long table and hearth...) that turn delivered goods into its own good (tomes, offerings,
  feasts...) for its store. Its sphere (none until a building stands; wider each rank, double by V) gives the rooms in
  it the perks its store buys, each named plainly ("Work speed +15%"), each kind its own; what it has made counts toward
  the next rank. Folk of its halls gather at it, flock to its festivals; a colonist can keep it. No spire or centrepiece:
  its buildings are what show what it is. Its store holds only so much (more each rank). Without one a colony's halls
  stop at Artisans; the first is the colony's heart; guilds sit in their spheres; each kind has one great work in the
  world; spheres press on each other as culture borders. Picked from a menu of ideas (`roadmap.md`, Monuments): phases 1-3 are
  built; dedications and monument-as-market were cut.

- **Halls are hamlets** (December 2026): folk live in little houses of their own race's style, not beds and tables;
  a hall fills in with houses and they grow stories as more folk move in. Porters show folk-sized and go back in when
  there is nothing to carry.

- **Civilizations** (December 2026): computer-run peoples of many sites, each grown round a monument by its people's
  rules (no blueprints), extensible to more races (data plus an optional rule set: an aquatic people one day), with
  attitudes between races as the lore hook; unhurried, configurable in the menu (number, pressure, history), and the
  world made with some already grown.
- **Champions and wild folk** (December 2026): civilizations have colonists (champions) like the players; folk-only
  peoples are the wild homunculi and pips of lone, primitive sites. Trade is with sites, at once, by caravan.
- **Diplomacy** (December 2026): regard (deeds), trade and border pacts, envoys offering pacts, gifts or demanding
  tribute; every cultural site roofed; a site's roads paved only between its buildings.
- **The Kaijin** (December 2026): the third people is aquatic (Japanese, fish, Atlantean, ancient), a people of the
  world, then (the same month) a third side whose civilizations live on the sea floor, farming kelp, pearls and fish.
  Races differ in **bodies** (swimming, breath, gills, pace on land), never in rules or recipes; dwarves sink.
- **Architecture by people** (December 2026): each civilization builds in its people's style (`build.style`): the
  dwarves' halls dug into the rock, the aliens (now the **sky people**) on hovering platforms round crop-circle streets,
  the kaijin in stepped pagodas behind torii gates.
- **Faces** (December 2026, the user's direction): the Kaijin are axolotl-folk and their folk crabs (the **kani**, once
  kappa); every colonist has a unique face from genes it is born with or inherits: dwarf men's beards, skins and eyes
  of every colour, green, grey and pink aliens, a kaijin's gills; Inspect paints it as coloured ASCII with the face handoff's shaders (no equipment
  on a face: braid cuffs and eye patches yes, helmets no), folk and animals too; the figures show the big things.
- **Layers of the world** (December 2026, the user's direction): the world is stacked in layers, each set apart by an
  obstacle and home to its own peoples (and, later, its own beasts). The first above the land is **the sky**: islands of
  cloud that come and go like real clouds (clear sky here, great banks there), some joined by narrow isthmuses, with ore
  and woods on them and a few vines hanging to the land; from below an island is just a cloud (whatever lives on it
  unseen) until someone climbs up, and weather clouds drift among them, so only stillness gives an island away; the
  sky people live up there, everyone else below. Next down: the tower-deep, then the abyss (`roadmap.md`).
- **The old keeps of the air** (December 2026, the user's call: "castles in sky islands, abandoned rare features in a
  state of disrepair, with some low level relics inside sometimes"): the sky had lords before the sky people. A
  vanished people of stone-builders, the **lords of the air**, raised square keeps on the clouds (a curtain wall with a
  tower at each corner round a two-storey keep) and are gone, before any history the peoples keep; no people descends
  from them and none claims their works. Their keeps stand on a few islands (about one in ten), crumbling: walls
  breached, towers fallen to stumps, floors holed, roofs mostly gone, courtyards run wild with shrubs and trees. The
  sky people build round platforms and never in stone; they shun the keeps and never settle by one. Now and then a few
  low relics (storied, rarely fabled) still lie inside, made by the keep's lords and coveted by nobody, for whoever
  climbs up. A keep's name is in its builders' tongue (Aelmere, Corwick: the same for everyone); what a race calls one
  is a skin: the dwarves a **sky keep**, the aliens a **precursor citadel** (older than their ship's fall), the kaijin a
  **cloud castle**. Hidden with its island until a colonist sets foot there.

- **Culture** (December 2026, `culture.md`): colonies get character from what they have done and chosen, never from race:
  a chronicle of their history (built), epithets for great skill and deeds and heraldry (built), customs (Ways), a council of
  champions, a pantheon shared by every race under its own names (each colonist with a faith of their own; temples
  dedicated to a god pull believers by grandeur), an inn of visitors and performers, instruments per race, ambitions.
- **Skills and knowledge** (December 2026, the user's direction): colonists will gain skills and knowledge as in Dwarf
  Fortress: many skills (smithing, masonry, brewing, healing, singing, fighting with each weapon...) that rise with
  practice and rust without it, from novice to legendary, deciding speed and quality; and knowledge of the world (beasts,
  places, peoples, works read) that books teach and visitors pass on. Education levels stay as the broad schooling; skills
  are what one champion does better than another. The champions' worth (rare, costly to lose) rests on them.
  Research is organic, not a tech tree: what a colony knows is written in works on its library's shelves and read by its
  people (the academy becomes reading time there; `culture.md`, The library).

## Open questions

- The order of the peoples after the Kaijin (`roadmap.md`: the tower-builders of the deep, the abyss); flight for the sky
  people (the beasts of each layer have come: `wildlife.md`; flight for animals too).
- Whether a civilization can ever be joined or inherited by a player (today: never).

- Weapons and armour are universal today (spears, bows); an alien arsenal would be a pure rename.
