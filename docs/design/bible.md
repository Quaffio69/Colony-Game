# Game bible: what Colony is, and who lives in it

The vision and the canon every other design doc serves. When a feature, a name or a look is in doubt, this decides it.
Systems detail lives in the other files; this one says *what* and *why*.

## The game in one breath

A 3D grid colony builder in the spirit of Dwarf Fortress. You lead a small band of **colonists** into the mountains,
hollow out the rock and raise ever-larger, more productive factories (food, clothing, metals, arms, crafts, then long
chains of advanced goods), and a swelling population of **folk** grows up around them. The goal is open-ended growth:
more people, better educated, more sophisticated, over time. Multiplayer: each player is a colony in one shared world
(trade, cooperate, compete).

Tagline: **runes or rivets · dig deep · build big**.

## Two sides, one game

There are two versions of the game, chosen per colony. They are **reskins of one simulation**: every rule, recipe,
number and id is the same; names, models, colours, taglines and colonist names differ.

| | **Dwarves** (race 0) | **Robots** (race 1) |
|---|---|---|
| Who | Magic-working dwarves: mage-smiths who bind runes into steel | A stranded crew of space robots, building out from their lander |
| Their folk | **Homunculi**: little vat-quickened people, pot-bellied, big clay heads, ember eyes | **Pips**: small bright aliens, bean-shaped, one big eye, an antenna whose bulb glows |
| Side tagline | rune and hammer | rivet and star |
| Look | Wood, stone, brass, firelight; robes and pointed hats in each dwarf's colour, beards, a glowing rune on the hat band | Hull-white composite, graphite, safety orange and teal fittings, plasma-blue fire, signal-cyan glows; boxy chassis in each robot's colour, visor, antenna |
| UI theme | Hearth (warm amber) | Orbit (hull white and signal cyan) |
| Colonist names | Dwarvish: Thrain, Bofrik, Grimrun | Call-sign and serial: Vex-41, Kobalt-07 |
| Education | Novice, Adept, Runecaster, Archmage | Basic, Calibrated, Networked, Sapient |
| Folk tiers | Clayborn, Quickened, Gilded, Luminous | Hatchlings, Foragers, Elders, Radiants |
| Folk home / market / monument | Warren / Market / Monument | Hive / Exchange / Beacon |
| Magic and wonders | Glimmer dust, quicksilver, runestones, grimoires, the Philosopher's Stone | Nanite dust, ferrofluid, circuit slabs, firmware codices, the Singularity Core |
| Great machines | Steam engine, excavator, power wagon | Engine block, mining crawler, cargo hauler |
| Banner | `#e0a040` | `#4fc8e8` |

We keep calling them **colonists** and **folk** in rules, code and docs: those are the roles; Dwarves/Robots and
Homunculi/Pips are what each side sees.

**Universal vs thematic.** Only the thematic goods get race names: the arcane (alchemy, attunement, aether), the
wonders, the learning (books, treatises, grimoires, education levels), the great machines, and a few home fixtures
(beds are charging cradles to robots). The universal ones keep one name for everyone: logs, planks, stone, charcoal,
ores and metals, glass, bread, cloth, weapons and so on. When adding content: give it a shared name; if it is magic,
learning, a wonder or otherwise flavour-bound, give each race its own name in the tech tree's `races` section.

**Why two sides.** Choosing a side is the first decision in multiplayer and gives each player an identity in the shared
world, while equal rules keep it fair: a dwarf hold and a robot landing can trade, help or out-build each other on the
same terms.

### How the reskin works (the contract)

- `data/tech-tree.json` `races`: per race, names for items, workshops and civic rooms (with blurbs), stations, folk
  tiers, folk needs and education levels, plus the side's name, colonist/folk words, tagline, about, colour and name
  style. Anything left out keeps the shared name. Every key must exist (the loader throws otherwise).
- `Faction.Race` (snapshot 22, in `StateHash`): which side a colony is. Set by the `ChooseRace` command (the game sends
  it when a player starts or joins a colony as the side picked in the menu, or switches side from the main menu); it
  renames the colony's colonists in the race's style and its machines ("Excavator 2" becomes "Mining Crawler 2").
- `Catalog.Skin`: the display race (the local player's colony; -1, the default, shows shared names, which headless tools,
  tests and playtests use). Item, workshop, station, folk tier/need and education `Name`s read it. **The simulation never
  decides anything by a name and never hashes one** (ids do that), so two players on different sides stay in lockstep.
  Names stored in the sim (colonists, machines) are made in the owning colony's words, never the viewer's.
- The game draws by the *owner's* race: colonists (`ColonistView`), folk (`FolkView`: one mesh, the shape picked per
  figure in the shader), station models (`RoomView` palettes), home and hall furniture (`HomeView`) and machines. The
  world itself (terrain, water, plants) is shared and looks the same to everyone.
- The launcher shows both: a dwarven hold and a robot landing on its map, and the shared tagline.

## Two tiers of citizens

The heart of the design. We push this further over time.

- **Colonists are champions.** Tough, smart, hard to find and expensive to lose. A few dozen at most early on, each one
  simulated, named and cared for: they are the colony's skilled hands, its soldiers, its teachers and its leaders.
  They solve production problems by hand; once a problem is solved, they hand it on and move to the next one.
  Recruiting one is an event (founders, settlers, the folk's best sent up from the halls, a wandering master), and
  losing one should hurt.
- **Folk are expendable but useful.** Homunculi and pips by the hundred and thousand, simulated as counts and a flow
  field, not agents: they live in halls, rise through tiers when well supplied, haul as porters, crew chartered
  workshops (guilds), make pilgrimages and migrate to the better-kept colony. Losing some is a cost, not a tragedy.
  They are why the automation chains exist: to keep them supplied.
- **Automatons are gone.** Built workers duplicated what folk do better; cutting them keeps the two tiers clean.
  (Porters and machines are the only colonists with no needs, `Colonist.NoNeeds`.)

Where it is heading (not built yet; see `roadmap.md`): colonists become sturdier and more capable than folk in every way
(health, work speed, combat, leadership bonuses for the folk they oversee) and rarer to come by; folk take over more and
more of the ordinary labour (digging, building, farming crews), so the colonists' time goes to what only they can do.

## Threats

Today: **giant ants** (nests, raids, swarm pathing; `combat.md`). Direction: replace the ants with **rival colonies that
build themselves**: AI colonies of either side that grow, dig, trade and raid on the same rules as players, so the world
fills with neighbours, not monsters.

## Tone and art direction

- The world is a pixel-art diorama (Dwarf Render kit, ASCII far view; `rendering.md`), shared by both sides.
- Dwarves: dwarfpunk with real magic. Warm light, brass and stone, runes that glow, alchemy beside steam.
- Robots: grounded sci-fi. Clean hull panels, graphite frames, cyan signal lights, plasma instead of fire, a crashed
  survey crew making a home on a wild world.
- Homunculi read as made, earthy and a little uncanny; pips as alive, bright and eager. Both are small (half a colonist)
  so a crowd reads as a crowd and a colonist stands out in it.
- Words: plain and short in the UI; the flavour lives in names, not in long explanations.

## Open questions

- Robots eat the same food as everyone (bread, berries) and sleep in "charging cradles": should food and rest get
  robot names in the HUD (fuel, charge) too?
- Plants and crops (glowcap farms) keep one name; should robot colonies see lumen moss beds?
- Weapons and armour are universal today (spears, bows); a robot arsenal would be a pure rename.
- Should a colony be able to switch side mid-game (it can, from the main menu), or only at founding?
