# Status and roadmap

What is done and what is next, milestone by milestone.

- [x] M0: Project scaffold, seeded mountain world gen, instanced-cube renderer with z-level slicing,
      strategy camera.
- [x] M1: Chunked world storage (16³ `Chunk`s with version counters) + per-chunk face-culled meshing
      (`Colony.Core.Meshing.ChunkMesher`); only chunks whose version or view-slice key changed rebuild.
- [x] M2: Voxel raycast tile picking, drag-rectangle dig designations (`Orders.DigDesignations`);
      Enter debug-digs all designations until colonists exist.
- [x] M3: Colonists (`Agents.Colonist`), fixed 20 Hz ticks (`ColonySim.Step`), A*/Dijkstra pathfinding
      (`Navigation`), designation claiming, digging, and stairs (since reworked to DF-style up/down stairs).
- [x] M3.5: Scale-up to 2048x2048x128: greedy/threaded meshing, shader slicing, connectivity regions,
      job board, hierarchical pathfinding, stair step geometry, parallel multi-range world gen.
- [x] Cave-ins: support check after digs; unsupported masses fall rigidly.
- [x] Terrain v2 (`Procedural.Terrain`): deep worlds (384 levels, surface ~140-375), domain-warped
      continents + ridged ranges + gentle hills; coarse-grid hydrology (priority flood, iterative
      least-cost basin breaching, flow accumulation) carves meandering river channels, valleys/floodplains
      and lake basins. Channels and lakes are carved dry; `Terrain.Water`/`Kind` (kept on
      `ColonySim.Terrain`) record intended water depth per column for the water milestone. Ore is
      clustered deposits, richer with depth. Spawn prefers flat land near the centre with high ground and
      a river nearby.
- [ ] Ideas: cave-in damage/injury once health exists; material-strength spans
      (overhang limits per material) as a later twist on pure connectivity support.
- [x] Water: shallow-water flow over column spans (smooth surfaces, caves and tunnels too), parallel
      deterministic two-pass steps on awake blocks, generated rivers/lakes settled at load, springs by catchment,
      `WaterView` smooth sloping surfaces with flow-streamed ripples; walls (dams, canals), water wheels, pumps,
      colony power pool, irrigation; waterfalls (curtains, splash, spray) and waterfall mist (`Fluids.Mist`: a sim field
      that builds up under big falls, drifts on the wind and lifts the mood of colonists in it; `MistView` banks).
- [ ] Next for mist: a beauty system reading `Mist` (and other scenery) for rooms and homes; rainbows in sunlit mist.
- [ ] Next for water (wading, swimming and drowning are done: `people.md`): siphons, axles and separate power networks, powered workshops,
      floodgates/sluices, aquifers, freezing, wells, meandering river courses (they follow the 4-tile drainage).
- [x] Flora: ~130k trees (oak, birch, pine, spruce, willow) and ~100k surface plants (shrubs, berry bushes,
      ferns, wildflowers, reeds) on a 2048 map, placed by forest-patch noise, moisture (distance to water),
      altitude (broadleaf low, conifers high, treeline) and footing. `FloraView` draws per-region,
      per-kind MultiMeshes near the camera and one far-LOD marker MultiMesh per region; sliced by shader.
- [x] M4a: items as counted piles, mining/chop yields, `Chop` area designation, stockpile zones, hauling
      with reservations; HUD stock totals; `ItemView` draws piles/zones, colonists show carried loads.
      Dev flag `--haul-demo` (fells the woods around the colony and zones a stockpile).
- [x] M4b: factory builder v1: Sawmill room (logs -> planks), Sawbench machine, Tool rack/Lantern
      auxiliaries, input/output crates, demand-driven hauling between stockpiles and factories, builder UI
      (B cycles build tools, R rotates, ghost with reasons, room info panel on hover), `RoomView`.
      Dev flags `--factory-demo` (fell woods, log stockpile, equipped sawmill, plank stockpile) and
      `--parts-demo` (levelled showroom with every saw and tool size). Parts come in 5 sizes ([ ] in the builder).
- [x] Construction: blueprints, material delivery, builders (log-cost starter parts, plank-cost big ones).
- [x] Production tree: data-driven catalog, 12 workshops / 32 stations / 78 recipes with models for every
      station size, multi-input crates, recipe per machine, education and the Academy, build
      menu (B). Raw sources: clay, sand, 8 minerals by depth, wild herbs, grain/herb/glowcap farms.
- [x] Conveyors: one tool from anything to anything (output crates, stockpiles, hoppers on open ground; input crates,
      stockpiles, the ground, other belts), the route planned for you across hills, cliffs (lifts), trenches and rivers
      (trestles) and round whatever is in the way; splitters (a second tool) that send each load where it is wanted;
      merges; demand-driven loading with haulers taking the rest; power per colony from water wheels; built on site from
      planks and wooden gears (the first component tier, joinery bench). Second pass: each end works with the crates and
      stockpiles in the 3x3 round it (marked, with a bubble of what it picks up), dead ends extend, smooth 45° ramps that
      can turn as they climb, belts picked where they are. Next: multi-material blueprints (water wheels and
      pumps taking gears), faster bronze belts on cogs, axles and power networks, carts on rails.
- [x] Automation over micromanagement (December 2026): workshops keep their own crates (free, standing at once, one an
      input and product, beside the machines; a room can be set to hand crates); bread without charcoal, cloth from fiber
      at the loom, clothing from cloth; recipes, part and structure building faster; founders bring planks. Tree farms
      grow and fell their own trees (no chop orders). Skilled stations want a roof (60% under the open sky), and a
      workshop's Inspect lists what speeds or slows its machines, green and red, and where its supplies come from. Fields
      change crop in place (SetFarmCrop) and show growth, next harvest, a day's yield and their growing conditions.
- [ ] Next for industry: rooms themselves costing
      (walls/floors); standing orders ("keep 50 planks") instead of fixed recipes;
      wonders as aux parts (philosopher's stone, farseer orb, orrery); real ratios.
- [~] Flora: grass grows back over dug dirt (`Regrowth`). Next: wild growth and spreading/regrowth of plants (staggered, deterministic).
- [x] Geology: sandstone and limestone bands, slate, granite, basalt over an uneven bedrock floor (derived from the seed, no
      memory); harder to dig deeper; gems (garnet to diamond) deep down, bigger deposits deeper. `--mine-demo` shows it.
- [~] M5: Needs and homes. Done: hunger, eating, starving leaves; daily goods standard (clothing, tinctures); homes
      (sized rooms, housing policies, tiered fixtures with wear, salvage, auto layout), rest in beds, residents by
      education, mood -> work speed, gentle departures, settlers by food, mood and free beds; procedural home
      layouts; likes (food, material, art, work); thin walls, doors, windows, floors, roofs (materials, dams, shell
      quality, wall lines); families (weddings, births, children, homes per family). Next:
      schooling children, health beyond consumption, settler couples, old age.
- [x] UI: Glyph UI (theme, glass panels, window manager, HUD, dock, status pill), every menu migrated (Build, Housing,
      Work, Tests) plus Colonists, Stocks, Chronicle, Inspect, Appearance, Help windows and a main menu; work priorities.
- [x] Multiplayer foundation: player commands (queue, log, exact replay, binary codec), factions (ownership of orders,
      zones, rooms, blueprints, colonists; per-colony society and housing), multi-colony world generation, hot-seat.
- [x] Networking: host-relayed lockstep over TCP (join mid-game by snapshot, desync hashes, guests act only for their
      colony), Multiplayer page in the main menu, HUD status; verified across two processes (identical hashes).
- [x] Save/load: settings + command log saves, background load with progress, quicksave/quickload, daily autosave.
- [x] Snapshots: whole-state saves and joins (settle as a command, exact; ~2 s load at 2048).
- [x] Combat: health, struck down / rare death, four weapons and armour from the catalog, drafting and squad orders
      (G, Military window M), verified in tests and across two processes.
- [x] Look: the Dwarf Render kit (pixel art, outlines, palettes, dithered trees, ASCII zoom) on our terrain, water, flora
      and every view; fighters fan out (one striker per tile); windows grow to fit; instant HUD hover banners.
- [x] Wildlife (December 2026, `docs/design/wildlife.md`): 50 land animals from eight behaviours (skittish, grazer, gentle,
      livestock, defender, brute, predator, ravager) × three sizes, reskinned by data and drawn as baked sprites; herds,
      hunts, charges, starving predators, ravager raids from day 8, hunting for game meat (squad tool or Inspect). Then
      35 water animals (22 aquatic, 13 semiaquatic, a narwhal among them): stranded fish flop for the water and die on
      land, semiaquatic ones run for it; and a moving text-glyph portrait of every animal in Inspect. Then 44 of the
      other layers (16 of the deep caverns, 12 of the abyss, 16 birds and fliers of the sky islands) that come where people
      are in that layer and raid them there; fliers fly; any animal can be drawn from a .glb (`data/animals/models/`).
- [x] Generated .glb models for all 129 animals (`data/animals/models/`), portraits turned by dragging in Inspect.
- [x] Roaming and scent: the land's animals roam the whole map as groups (four moves a minute) that come out near
      people and fold back when they wander off, herds passing through, predators following them, ravagers keeping away
      until a colony's scent (people, time, blood) draws the nearest few, warned; raids sized to the colony, a pack goes
      once glutted or bloodied; groups drawn round the camera when zoomed in.
- [ ] Next for wildlife: husbandry (taming livestock, pens, breeding),
      hides and bones, the abyss as a layer of its own (magma) for its beasts.
- [ ] Next for combat (colonists now fight colonists at war: see Civilizations, War): war between colonies (colonists attacking colonists), more threats (hostile and
      provokable peoples), medicine/bandages and carrying the downed to bed, ranged arrows drawn in flight, armour tiers.
- [ ] Next for the demo: chat, NPC trading partners and caravans, colonist pages (job clothing, titles by
      proficiency once skills exist), (the title screen over a live world is done; title art could join it), NAT/relay for internet play without port forwarding.
- [x] Colonists alive between jobs: leisure (strolls, sky-watching, the waterside, monuments, home, sitting; children
      play) and talk (words in passing, chats on favourite things, news, the peoples' history, gossip, complaints, lore,
      jokes and quarrels; favourite things per colonist in `data/talk.json`; opinions of each other), talk icons over their heads (the words in Inspect).
- [ ] Next for talk: opinions with consequences (friends work and live together, rivals brawl), leisure buildings
      (the inn, game tables) they seek out. (Memories of what they lived through, relics and wars included, came with
      the chronicle.)
- [x] Culture, phase 1: the Chronicle (December 2026, `design/culture.md`): each colony's history written as it happens
      (founding, deaths, arrivals, sky islands and keeps, monument ranks III and V, great works, relics made, found and
      looted, wars and peace, sacks and falls, peoples destroyed, great beasts slain, captives, folk marks), weighted
      minor/notable/great, in eras the player names (`NameEra`); colonists recall what they lived through in talk; the
      Chronicle window's History page and a colonist's entries in Inspect.
- [x] The calendar (December 2026, `design/culture.md`): four 7-day seasons a year, named per race (dwarven gems,
      alien constellations, kaijin tides); dates read "7th of Ruby" on the clock and in the chronicle. Seasons that
      change crops and weather come later.
- [x] Works of the chronicle (December 2026, `design/culture.md`): each moment remembered by its witnesses; a moment is
      the colony's for good once written (else forgotten with its last witness); literate colonists at a library's
      copying desk write tomes from memory or by walking round interviewing those who were there; paintings (learned
      from a tome if need be) and songs at the gallery and mead hall; the library's ASCII bookcase in Inspect with each
      work's story on hover; a library's note draws visiting scholars who leave their people's history and reveal its
      place on the map; paintings add grandeur, songs cheer festivals and are hummed.
- [ ] The library as the root of learning (`design/culture.md`): poems, plays and treatises; knowledge learned by
      reading; the academy as reading time in the library; research grown from what a colony knows and holds, not a
      tech tree. Waits on skills and knowledge.
- [x] Epithets and heraldry (`design/culture.md`, section 2): twelve epithets earned by great deeds only (the Ironclad,
      the Thrice-Fallen, the Deathless, the Unbroken, the Slayer, Kinslayer, the Avenger, {Beast}-Bane, the Builder, the
      Hammerer, the Chronicler, the Golden Voice; words per race), one per colonist, written to the chronicle, shown in
      Inspect, the colonists list and gossip; a banner per colony and people (tinctures, fourteen divisions, eight
      charges per race), rolled at founding, designed in the Chronicle's Heraldry tab (`SetBanner`), shown in the hub
      and the Peoples window.
- [x] Ways (`design/culture.md`, section 3): six pairs of customs (the dead, strangers, the table, oaths, wealth,
      memory), each a nudge to the rules, a holiday and a Chronicle entry; taken up with voices earned by great and notable
      moments (`AdoptWay`), or drifted into by what a colony keeps doing; forsaking leaves the people sore; grief over
      deaths; the peoples keep ways rolled from their leanings and warm to shared ones; the Chronicle's Ways tab.
- [x] The council (`design/culture.md`, section 4): five seats (Steward, Warden, Loremaster, Envoy, Hearthkeeper; named
      per race) held by champions (`Appoint`), each a gift to the colony; one petition per councillor in their life
      (a workshop, tomes, a pact, a way...), granted when met for a lasting double gift and a Chronicle entry; heirs by
      length of service; the Council window (Manage) draws each seat as an ASCII throne with its holder's face.
- [x] Courts and nobility (`design/culture.md`, section 4): eight seats opening as the colony grows (founding, growing,
      great: Guildmaster, Marshal, Sovereign with a crown relic), none filled by itself, no succession; courts (Audience
      Hall, Bridge, Pearl Grotto) given to roles, furnished from their crates, their grandeur assessed part by part; a
      seat held fully only from its court; noble titles in five tiers per race, slots by champions and folk, the
      pyramid of promotion, each noble a small monument from a court grand enough; the Council window in four pages and
      the appoint pop-up (best suited first, title-holders last).
- [x] Callings (`design/people.md`): a champion's calling from the field of skills it has worked most (`data/callings.json`:
      miner, forester, farmer, builder, smith, artisan, cook, scholar, healer, soldier, performer, trader), capped at a
      share of the colony, its work tried first; colonists wear their calling's colour, nobles their tier's purple.
- [x] Champions at work (`design/civilizations.md`): the peoples' champions keep a day: stations in their workshops,
      fields, hunting nearby game, evenings at culture rooms and markets, nights at the heart, patrols between.
- [x] Clothes and dwarf bodies (`design/people.md`): no more robes: squat dwarves in three builds, clothes from bare to
      fully dressed in six stages that wear away slowly and are mended from the colony's clothes; nobles in capes with red trim.
- [x] Faith (`design/culture.md`, section 5): a pantheon of six to eight gods per world (forge, harvest, sea, war,
      lore, hearth, fortune, death), named per race for what they rule; each champion holds a god and a devotion, so a
      colony knows only the gods its people (and its pact partners) brought; temples dedicated to a known god
      (`Dedicate`) pull the champions living in their sphere to it and burn its preferred offerings; the favoured god
      warms peoples who hold it; hidden boons in a god's domain from wide worship and regular sacrifice, told only by
      omens; the Faith window (Manage) and a temple's god on Inspect. The god of death asks for folk given to it alive
      (`AnswerGod`), more each time: given, it is sated and the other faithful afraid; refused, angered.
- [x] The inn (`design/culture.md`, section 6; December 2026): the mead hall is the inn. Champions with a performer's
      gift sing, dance, recite, tell tales, joke or play there at leisure, the rest watch; tales and songs teach their
      listeners the moments told; three instruments named per race (horn, drum, harp) kept in its crates; revelry cheers
      its sphere. Closed until opened (`SetInnOpen`): then travellers from peoples at peace stay, eat its feasts, and,
      friendly and enjoying it, tell of places (revealed on the map), peoples and rumours; bards play, wanderers may stay.
      Inspect lists performers, instruments and travellers. Historians ask travellers of their people's past (towns'
      foundings and falls) and shelve it as foreign tomes.
- [x] Faces (`design/people.md`, Faces; December 2026): every colonist carries genes (64 bits, rolled per world when it
      joins, a child's taken trait by trait from its parents) that its race reads as a face: dwarves' skins, hair,
      eyes, noses and eleven beards (women braids and buns), aliens green, grey, pink, lavender and blue with domes,
      great eyes, antennae and crest stones, the Kaijin made axolotl-folk (skins of the real morphs, three gills a side
      in seven shapes and colours) with crab-folk, the **kani**, for their folk. Inspect draws the face in ASCII: a shaded glyph grid as the
      texture of skin and clothes, free-placed glyphs for eyes, mouths, hair strands that sway, braids, gills that wave
      and says it in words; the 3D figures show the big things (skin through a skin channel in the part sprites, beards
      and hair by style, gills).
- [ ] Culture, next (`design/culture.md`, in order): tomes carried and traded; epithets by
      mastery (with skills), banners on halls, squads and caravans; Masters rule for succession (with skills); councillors leading the folk crews of their field; ambitions; the
      inn's next steps (the peoples' bards, performers by skill, mercenaries and envoys at the inn); faith's next steps
      (talk and quarrels about it, sky omens, faith across borders, the peoples' temples);
      medicine with scars and prosthetics; naming.
- [ ] Skills and knowledge as in Dwarf Fortress (`design/bible.md`): many skills rising with practice (novice to
      legendary) deciding speed and quality; knowledge of beasts, places, peoples and works read.
- [x] Civilizations, layer 1 (`docs/design/civilizations.md`): computer-run peoples of many sites. Peoples as data per
      race (`data/peoples.json`: habitat, culture and perk weights, building style, materials, attitudes, temper, names)
      and rule sets in code (`CivRules`, virtual throughout, picked by `behaviour`); capitals sited by habitat away from
      players and disliked peoples; each site grows round a real monument (stations, ranks, perks, sphere, borders) with
      hamlet halls along roads that bend with the land, plots, walls, plazas, later cultures; daughters founded when a
      civilization has grown; managed folk (supplied by industry, no walking); opinions (attitude + temper + grudge);
      history at world generation; menu options (peoples, pressure, history); Peoples window; saves, hash, lockstep.
      Also fixed: floors and roofs laid in an otherwise untouched chunk were lost from snapshots.
- [ ] Civilizations, next layers (roughly in order):
  - [x] Their sites look lived in (December 2026): fields (real farm plots of theirs, sown and reaped without orders,
        on the edge of the site), workshops of their people's trades with built stations (walled where the site walls),
        store yards showing what they make (piles, not items), folk walking their roads between halls and work, every
        colony's culture border drawn on the map in its colour, site names from afar. Data: `ways` in `peoples.json`.
  - [x] Champions and wild folk (December 2026): civilizations are led by champions (real colonists of their race and
        faction, no needs, on guard, walking their sites' rounds; one a site and more by rank); wild folk (stray
        homunculi in burrows, wild pips in hives) live in lone sites with no champions, never found others, rise no
        higher than rank II and build rough thatched workshops. Workshops and walled monuments are roofed (gardens stay
        open); any roof lifts while you point at (or select) its room. Menu: Wild folk.
  - [x] Trade with their sites (December 2026): every site (civilization or wild) sells what it makes, finer the higher
        its rank, from a stock that refills with its folk; prices from tier and rarity (`worth` in the tech tree) and
        moved by its opinion of you; it answers an offer at once (accepts, counters with less, declines; a hostile
        people won't trade); its caravan walks to your depot, takes your side from your stores, unloads its own. Trade
        warms them to you.
  - [ ] Trade, more: caravans between their own sites, their caravans offering goods unasked, what each people wants
        most from data, champions leading caravans in person (and robbable on the road).
  - [x] Diplomacy (December 2026): regard (gifts by their worth, trade, pacts, insults, tribute paid or refused) moving
        opinion; trade pacts (better prices) and border pacts (no friction, no defection), proposed from the Peoples
        window and agreed by opinion, lapsing when a people turns wary; peoples make pacts with each other; envoys from
        the civilizations offering pacts, bringing gifts or demanding tribute, answered before they leave. With it: every
        cultural site of theirs roofed, and their roads planned ahead but paved only between buildings (compact sites).
  - [x] Their buildings stand tall (December 2026): every cultural site walled, two storeys (three from rank III, aliens)
        of decks with windowed walls under one roof; dwarven peoples also dig halls beneath (one, two from rank III),
        joined by a stair, so a hold shows above ground and goes on below. With it: zoom out to the whole map on any
        size, and colonists and monuments always keep a marker tile on screen however far out.
  - [x] War, layer 1 (December 2026): colonists fight colonists (drafted ones and champions on sight, the rest run);
        a hostile people declares war (or you do, from the Peoples window), trade and pacts stop; it sends war bands of
        its champions, armed by their site's rank, that march out, come onto the map, fight your fighters, loot your
        stores and go home; their fallen leave their arms; peace once they are worn down (losses, time). War halls'
        valour and ward work on every blow. Dev: `--demo=war`.
  - [x] War, layer 2 (December 2026): folk levies (a hall's folk under arms, frail and expendable: called hall by hall
        or all at once, they fetch the colony's arms and move with the squad; a dead levy is a folk lost); the peoples'
        war bands take levies along, and from heart rank II come as hosts that lay siege to the colony's heart and sack
        it if held unopposed; a site calls its levy when foes come near, and held with no defender near is sacked (half
        its goods strewn for the taking, folk flee, its people wearier); defenders in their own monument take less from
        each blow. Dev: `--demo=war:siege`.
  - [x] Melee and levies under orders (December 2026): fighters spread round a foe in close combat, a cell each (spears
        strike over the front rank, the rest wait a step behind), colonists, levies, champions and beasts alike; levies
        muster at ease at their halls and are drafted into the squad like colonists (Military window); levy parties sent
        out scouting map the unseen land and come home.
  - [x] War, layer 3 (December 2026): sites lost and taken. A heart held on past its sack (half a day) changes hands: a
        colony takes a people's whole site (monuments, halls, workshops, fields, the folk who stay); a host takes a
        colony's heart as an outpost, given back at peace or retaken by holding it; a people with no site left is no
        more. Only fighters at half health or better hold a line. Dev: `--demo=war:siege --war-squad=16 --war-ticks=5600`.
  - [x] Ruins (December 2026): a colony at war chooses to take or raze the sites it holds (Peoples window); a razed site,
        or one left with no folk for 15 days (never a people's last), falls to ruin: rooms gone, half its walls and most
        of its roofs fallen in, fields gone wild, its goods left lying; ruins are listed and named on the map.
        Dev: `--demo=war:siege --war-squad=16 --war-ticks=5600 --war-raze`.
  - [x] Wars between peoples (December 2026): a people hostile to another goes to war with it; war bands march on
        each other's nearest sites, a held heart changes hands (it joins the victor and grows by its rules) or is razed,
        a people's last site only yields; peace when one side is worn down. Shown in the Peoples window; news reaches
        the colonies. Dev: `--civs=2 --demo=war:peoples`.
  - [x] Captives, prison labour and slavery (December 2026): struck-down foes are bound and held in a prison (Dungeon /
        Brig) as prisoners, prison labourers or slaves; let go, or a slave freed into the colony after a while; escapes and
        rescues; peoples carry off a colony's colonists, got back by ransom, peace or taking the site. Dev: `--demo=war`.
  - [x] Architecture and closer sites (December 2026): cultural sites built to their kind's symmetric plan as they rise
        (cathedrals with towers and spires, cloisters round open courts, long halls, keeps, rotundas, H-plan libraries),
        towers and storeys in mixed materials; workshops L-shaped or two storeys in their people's materials; buildings
        gathered into blocks, shorter streets, four avenues for straight-laid peoples; a people's sites close together;
        dwarven halls dug half underground (undercrofts); sites joined by tunnels (dwarves) or highways (aliens).
  - [ ] Architecture, next: town walls and gates, bridges for highways, halls in courtyard blocks, towers on workshops.
  - [ ] War, next: resettling ruins.
  - [ ] History: a chronicle of each civilization (foundings, great works, wars), named figures, legends readable in game.
  - [x] Swimming and a third people (December 2026): every colonist swims by skill and race (`RaceBody` in the tech
        tree: dwarves bob a moment and sink and can learn only a little, aliens are average, the Kaijin swim like fish
        and breathe water), gets better by swimming up to its race's cap, holds its breath, drowns, plans paths round
        water it can't cross and surfaces for air. The **Kaijin** (sort of Japanese, sort of fish, sort of Atlantean,
        ancient): a people of the world, not a side (dev mode can play them), slow on land; their folk the **kappa** (since
        made axolotl-folk with crab-folk, the **kani**: Faces, below);
        their own words, goods, shrines, pagoda houses and palette; their civilizations ("The Shogunate of...") and wild
        kappa ponds settle shores and build over the shallows on stilts (`shallows` in `peoples.json`).
  - [x] The Kaijin under the sea (December 2026): kelp beds, oyster beds and fish weirs as farms that grow only under
        water (kelp and fish are food, pearls string into Pearl Rosaries); wild kelp, oysters and shoals at world
        generation (generator 10); their civilizations found on a sea or lake bed and build every hall, street and field
        there (`tide` rules, `underwater`); captives kept alive under the water; a playable side; every view draws any
        number of races (`RaceLooks`, a race's `look`). Water drawn clear in the styled look (tinted by depth, deep
        things in silhouette).
  - [x] Each people its own architecture (December 2026, `build.style`): the dwarves' halls dug into the rock; the
        aliens become the **sky people** (round halls and workshops hung in the air as platforms with lifts down, round
        great buildings, ring streets and a crop-circle plaza); the kaijin's stepped pagodas and torii gates. Water drawn
        blue at every depth (no black), outlines fading into it; swimmers laid out in a crawl at the surface, the kaijin
        walking their halls' floors and swimming low through open water with a fish's kick.
  - [x] The sky (December 2026, world generator 11): islands of cloud over much of the map, each bigger
        than a site, split by channels and joined by isthmuses (cloud bridges); grass, woods and ore lumps on them;
        vines climbed like stairs down to the land; cloud holds itself up. The sky people found only up there, the other
        peoples on the land beneath (each civilization works its own layer). Colonies land on the land; the view opens
        cut under the islands. The far view draws them as a layer of their own.
  - [x] Clouds like clouds (December 2026): the sky's cloudiness varies (clear stretches, small islands where it is
        thin, great merged banks where it is thick; ~13-60% cover by world); islands look like plain cloud until a
        colonist sets foot on one (snapshot 47), like unexplored rock; weather clouds form, drift on the wind and thin
        away among them, drawn the same, so only movement gives the islands away; a few vines per clump of islands
        you can walk between, drawn as real vines (a strand or a loose tangle, leafy), never as stairs; "Shaping
        clouds" in the generation readout.
  - [x] Old keeps of the air (December 2026, world generator 13): ruined castles of a vanished stone-building people on
        about one island in ten (breached curtain walls, fallen towers, a holed two-storey keep with its stair, fallen
        masonry, overgrown courtyards), hidden with their island; a few storied or fabled relics lying in some for
        whoever climbs up; the sky people shun them. Next: ghosts or beasts laired in them, loot beyond relics, a lost
        lord's tale in the relics' stories.
  - [x] Stations and buildings by race (December 2026): every workshop and monument station from the station
        redesign (a model per race and size), lanterns and crates by race, tool racks by race and workshop; walls, doors,
        windows, floors, stairs and roofs keep their material's look and wear the builder's race (footings, copings,
        pillars, doors, panes, floor patterns, roof laying, eave trims and finials). The House tool became
        **Auto-Structure**, with a submenu for its material, floor, roof, windows a wall (0-3) and storeys.
  - [x] Storeys added on top (December 2026): the Add Storey tool puts a storey on a building, any size its walls hold
        up (jutting up to two cells on beams and corbels, or smaller with the old roof left round it as a lean-to), the
        stairs carried on up and the roof raised; upper floors give way when what holds them is taken away; dormers.
  - [ ] Next for the layers: beasts of each layer (the land, its waters, the caverns, the abyss and the sky have theirs: `wildlife.md`), weather between them (rain from the islands'
        clouds; the drifting clouds are drawn only), waterfalls off the islands, a menu option for the sky, sky islands
        on smaller worlds.
  - [ ] Next for the Kaijin: folk that swim; bridges and boats for the landbound; a UI theme; their own relic names.
  - [ ] Next for the sky people (the aliens): flight as a body (short hops over gaps, falls they survive), sites on
        spires and cliff ledges, platforms joined by bridges in the air, wind.
  - [ ] More peoples (inspiration board: the "Peoples inspiration" artifact), each a skin, a people and, where it lives
        unlike the rest, its own rule set:
    - [x] ~~An aerial people~~: the user's call (December 2026): the aliens become the sky people (above).
    - [ ] **A deep people of the evil towers**: a cruel people of the deep caverns whose black towers rise from their
          halls up through the rock to break the surface, each a beacon of their reach; the towers spread a blight on
          the land round them and are what you must climb into or bring down. Needs: deep cavern layers worth living
          in, structures through rock, sites that grow downward as well as up, a surface threat that comes from below.
    - [ ] **The abyss (a hell at the bottom of the world)**: the last layer, over the bedrock: fire, brimstone, magma
          seas and the things that live there; rarely seen, never reasoned with, roused by digging too deep (DF's
          hidden fun). Needs: magma, heat, a bottom layer to the world, monsters as a people with no diplomacy.
  - [ ] Peoples with novel rules (a tunnelling hive). Colonist names per people from data.
  - [ ] Lore hooks: sacred and hated places (biomes, peaks, rivers), religions per people, alliances of kin peoples.
  - [ ] Migration between civilizations and colonies (folk walking between them), refugees from lost sites.

- [x] Injuries and skills (December 2026; `injuries.md`, `skills.md`): health derived from a body of ten parts (head,
      body, arms, legs, eyes, ears); six kinds of harm (cut, stab, blunt, bite, burn, frost) from weapons, beasts and
      relics; bleeding, clotting, pain, festering wounds, arteries, limbs lost or crushed, scars; each race's body takes
      harm as its biology would (dwarves dense-boned, aliens hollow-boned and hard to sicken, kaijin soft-skinned, fast
      to heal and regrowing limbs); a constitution per person (resilience, healing, fortitude, immunity: mostly average,
      rare outliers); doctors (work type Medicine) tend the fallen and the bleeding bind themselves; cave-ins crush
      and falls break legs. 32 skills in eight groups (performance and tavern: music, singing, poetry, dancing,
      storytelling, brewing, hospitality; social: speech, leadership, interviewing, bartering, diplomacy) learned by doing (speed, hit and damage, tending quality, warmer talk, leadership in the field), gifts, a
      day's practice that wears thin, fights that teach by danger, a capped sparring ring. Shown on the colonist's
      Info, Health and Skills tabs.
  - [ ] Next: hospitals and medicine as goods; prosthetics; skill-based
        quality of goods; teaching skills at the academy; skills for folk crews.
## Player feedback (2026-11-22, the user and friends)

Sorted by kind; within each list roughly by how much it hurts play. Agent playtest findings are in
`docs/playtest/reports/`.

### Bugs
- [x] Designating the whole world to dig hangs the game: orders are capped at 100k per colony, and marks redraw cheaply.
- [x] Joining a game that has hung hangs the joining player too (it was the 24 MB snapshot of 10M orders; the cap keeps it small).
- [x] A desynced game kept playing: a client now stops and reloads the game from the host (tested across two processes).
- [x] Enter completed every order instantly in release builds: now Ctrl+Enter, developer builds only.
- [x] Tests in the game seemed broken: `--ui-selftest` clicked before the new world's water had settled, when the world takes no
      orders; it waits now (all pass). Players pressing keys then get told why nothing happens. Tests window: dev builds only.
- [x] Rooms cannot be shrunk: they could (Shift+drag with the room tool), but nothing said so; the tool hint does now, and parts taken down leave their materials.

### Controls and clarity
- [x] One wall tool for everything: click an edge for one piece, drag along it for a line, drag away from it to wall round a box (walls, doors and windows share it).
- [x] Clearer names: every tool is named in one place (`UI.Tools`), materials first ("Plank wall", "Flagstone floor", "Thatch roof"); the dam wall is the "Stone block"; Build has four tabs (Orders, Zones, Structures, Workshops).
- [x] Materials shown: built walls, floors, roofs, plans and workshop parts are named with what they are made of (hover card, Inspect, Build tooltips).
- [x] Production rooms are called workshops (Build tab, tool, hover card, Inspect, messages).
- [x] Inspect on hover: a hover card at the bottom right says what is under the cursor (click still keeps it in Inspect).
- [x] Simpler controls: boxes work by drag-and-release (or two clicks), every tool shows its controls as key hints in the same way (tool card, Build footer), Help is grouped by topic.
- [x] Instead of a tutorial: small tooltips on everything (Build items, tabs, ribbon, dock, buttons), at the cursor after a moment. A guided tutorial can come later if still needed.
- [x] Colonist sheet in tabs (2026-12-29): Inspect on a colonist has Info (the short sheet), Health, Mood (its thoughts: the day's mood term by term, the sim's own sum), Social, Gear, Skills (clickable work priorities) and Story. Next, to give two of them more to show: real injuries (wounds to body parts that heal, scar or maim, in place of one health number) and skill levels that grow with work.

### Building
- [x] A building tool: the House tool plans a whole building in one go: walls round each storey and a door, floors (decks above the ground floor), stairs between storeys, a roof unless rock is overhead; nothing is planned if anything is in the way.
- [ ] General improvements to buildings.

### Mining and orders
- [x] Dig the highest blocks of a designation first (then the nearest).
- [x] Dig priority setting (per order, 1-5: `[ ]` with the dig and stair tools).
- [x] Mining gets harder deeper down (rock kinds, and slower per level below zero), with bigger deposits and gems as the reward.

### Multiplayer
- [x] Saved multiplayer sessions that players can rejoin: each colony remembers its player (by a per-install key, kept only as a digest), so a returning player gets their own colony back, even from a save hosted again another day; the host can free an absent player's colony; Rejoin in the menu.
- [ ] Option to see other colonies' work orders.

### World
- [x] Randomly generated caverns: up to three layers below zero, unseen until a dig breaks in (then all of it shows), wild glowcaps to gather; ore lodes in their walls and floors, still lakes in some hollows (generator 7).
- [x] Depths below zero (levels read from the lowest ground on the map), down to an undiggable bedrock floor that varies within a range.
- [x] Fog of war: rock with no open side is dark on the cut surface ("Unexplored rock") until dug to.
- [ ] Bigger maps, pushing how large a world can be (needs the optimisation below).

### Balance
- [x] Grass regrows more slowly (2-4 days instead of 0.5-1.5).
- [x] Happiness lasts longer (mood moves 35% a day toward the day's, instead of resetting daily).
- [x] Haulers carry more per trip: items have weights and a colonist lifts 30 kg (6 logs, 10 stone, 60 herbs), topped up from small piles beside; trees give fewer logs. Carts and heavy machinery are the way to carry more later.

### New features
- [x] Heavy machinery, built in a workshop: a steam excavator (digs 5x as fast) and a power wagon (8 loads a trip), burning charcoal. Driven by colonists, who fetch one only when the run of work round the job pays for the walk (a big dig fetches it from afar, one tile never does; judged by real paths, so a machine behind a wall counts the way round), drive on while that holds, stoke it, and park it where they stop. The wagon ships trade deals too. Next: more machines (ore crusher, steam tractor), repairs and wear.
- [x] Stockpile settings (F8, or Settings in Inspect): name, priority (goods move up to better stockpiles), items by category and one by one, workshop whitelist/blacklist, haul-from distance (500 tiles by default, or any), keep at most N of each item, and reserve (kept for workshops and trade).
- [ ] Nobility: managers over aspects of production and people.
- [x] Colonist inventory (December 2026): a pack of 10 kg beside gear and the load in hand; colonists pocket a meal or
  two as they eat, drafted ones pack two days' food before marching, and the hungry eat from it far from the stores
  (drafted, wherever they stand). Hauling still goes in hand.
- [ ] Pollution.
- [ ] Simple people models with simple animations per action.
- [x] Dev mode (main menu, F7): instant free construction, orders done at once, no schooling gates, spawn any item, machine or colonist. Single-player only. Next: fold in Enter-completes-all.

- [x] Folk: the population that scales without micromanagement. Halls (3 folk a cell) with market crates fed by haulers
      and belts; folk walk in from the road as a flow field (single file, jams at narrow ways, an ellipse route map drawn up
      a little each tick); four tiers (Commoners, Artisans, Burghers, Luminaries), each adding needs, the worst-met need
      holding a hall back; halls send trained colonists while homes have beds; prosperity as the score. Next:
      migration between colonies, wonders drawing pilgrims, shared market halls (see people.md).
- [x] Guilds: a workshop colonists have proven (20 batches of goods by hand) can be chartered; crews of folk from the
      halls (6 a machine size step, of a tier that has learned the recipe) work its machines from then on and colonists
      move on. Haulers and belts still feed it.
- [x] Folk fields: a farm field handed to the folk is sown and reaped by farm hands from the halls (one per 5 plots,
      after the guild crews); porters carry the crop in, and plots short of hands fall back to colonists.
- [x] Folk you can watch, and what they're for: halls furnished in bays of bunks, tables and hearths by tier; folk
      as a crowd of figures that walk, mill, sit and sleep; markets whose stalls serve every hall in reach; monuments
      whose wonders (renown) draw pilgrims, some of whom stay; folk migrating to the better-kept colony in multiplayer.
- [x] Porters: halls send folk out to haul (one per 12 folk, or as set), so a big colony's logistics grow with its
      halls. With them from the late-game playtest: cancel no longer deletes zones (RemoveZones), sand from stone,
      berry farms, harder glowcaps, dig stone left once stores are full, homes bounded by walls and doors, births in big
      colonies, charter deadlock warnings.
- [x] Tectonic world generation: plates (ranges on colliding seams, coastal ranges and volcanoes, island arcs, rifts),
      wind-carried rain with rain shadows, rain-weighted erosion, seas, 14 biomes with their own ground and flora, rock
      that follows the plates; World options in New colony and a loading screen with the world forming. Old saves keep
      the first generator. Next: rivers that meander, glaciers and fjords, coral reefs, cactus and palm.
- [x] Two sides (see `design/bible.md`): each colony is dwarves (magic-working; homunculi for folk) or aliens (a
      stranded crew from the stars; pips for folk), a skin over one simulation: names per race in the tech tree, colonist
      names, colonist, folk, station, furniture, machine and crop models (aliens farm their own crops), a UI theme each,
      the side picker when founding or joining (a colony keeps its side; dev mode can switch), the launcher showing
      both. Automatons cut (folk are the expendable hands).
- [x] Menus reorganised: the dock's dozen pills became a bar of five square buttons (Orders, Build, Stats, Manage,
      Menu); each opens its windows one at a time in a slot above the bar, with a ribbon of sub-views along the window's
      bottom; any bar window pops out to float so several can be compared; settings, help and dev tools moved into the
      main menu. Next: a tutorial and help that point at the bar.
- [x] Monuments, phase 1 (`design/people.md`, Cultural sites and monuments): six cultural sites (library, temple, mead
      hall, garden, gallery, guildhall; a name each per side; a raised one is a Monument or a Beacon) with daily upkeep
      per rank; raised (and named) once big enough, kept supplied, serving enough folk with a hall of a high enough
      tier, plus keystones at III and V; ranks I-V, falling a rank when kept badly; a sphere of 48 tiles doubling to 96
      at V in which every room takes the best monument of each kind, kinds adding up; named gifts (work speed,
      schooling, tier rise, folk leaving, newcomers, food eaten, porters, mood; pilgrims and renown colony-wide) with
      tooltips; the sphere drawn on the map; a centrepiece that grows with rank; Build > Culture, Inspect, hover
      cards, playtest `raise`/`name`, `--demo=monuments`.
- [x] Monuments reworked after the user's review (December 2026; `design/people.md`, Cultural sites: monuments): every
      cultural site is a monument of rank I once zoned and a workshop of its own two stations (shelves and copying
      desks, altar and reliquary, long table and hearth, planters and fountain, easels and plinths, master's bench and
      assay table) that colonists work, turning delivered goods into the kind's good (tomes, offerings, feasts...) for
      its store; the store buys each kind's own perks a level at a time (no level above the rank), and what it made in
      all is a rank's ask; its sphere is nothing until a station stands; upkeep, decay and the centrepiece are gone;
      stations and crates are a submenu per kind in Orders > Zones. Inspect panels and hover cards for everything
      reorganised (a title head, a strip of key numbers, short notes, explanations in tips; the hover card's subtitle
      on its own row, values right-aligned). Folk of the halls now visit every monument in turn, not only the nearest.
- [x] Monuments, phase 2 (picked by the user, December 2026): gathering (each hall in a sphere sends 1% of its folk
      every 600 ticks on a fourth flow-field lane to the monument whose turn it is) and festivals (paid from a store:
      half a day of six times the gathering, mood +8 and tier rise +100% in its sphere); a war hall kind (Hall of Arms
      / War Dome: weapon rack and sparring ring; perks valour and ward on the ground in its sphere, and champions, a
      daily chance a wandering champion joins); keepers (a colonist appointed to a monument raises its perks 25%);
      learning (a library perk: a recruit from its sphere's halls may come a level higher). Not done: folk sheltering in
      a war hall during a raid and the drafted squads' rally point (with war).
- [x] Monuments, phase 3 (picked; December 2026): expansion needs a monument (halls outside every sphere get fewer newcomers and
      rise no higher than the second tier); culture borders between colonies (rivals can't plan rooms inside your
      sphere; the stronger culture pushes the line) and defection of badly kept rival halls in your sphere; the
      colony's heart (its first monument is where newcomers, pilgrims and caravans arrive); guild seats (guilds
      chartered only inside a sphere, as many as its rank seats); great works (unique wonders only one colony can
      finish); a grandeur score (materials, size, decor, mist) widening the reach. Cut: dedications, monument as
      market. Not done: caravans (trade deals still travel between depots; nothing walks to the heart yet). The border
      line is now drawn on the map (with the civilizations' lived-in layer).
- [x] Relics (asked by the user, December 2026; `design/relics.md`): named one-of-a-kind arms, armour, tomes, crowns,
      beds, horns, idols and more, commissioned at a monument of rank II+ from its store by a skilled keeper (never
      folk) or made by the peoples' champions; four rarities each four times rarer (only three mythics in a world),
      quality from the maker, rolled traits per kind (shared and kind-only), strange mythic powers, revealed over days;
      borne, enshrined, dropped, looted and strewn; the peoples covet their own (a grudge, a minor reason to war) and
      warm to their return. Motes of light and names in the rarity colour on the map, the Relics window.
- [x] Statues (asked by the user, December 2026; `design/culture.md`, Statues): carved by colonists (Artistry) from
      16 stuffs (stone, wood, terracotta, glass, six metals, five gems and mother-of-pearl), small or grand; they show a
      colonist, a beast, a god, a chronicle moment (a slaying carves its beast) or something imagined, ordered or left
      to the carver. Portraits come from the colonists' heads and the animals' models, on the statue's base, in the
      stuff's colours; descriptions in the carvers' voice say more than the image shows but never contradict it. In
      the world: a generic model per stuff class for small statues, the beast's own mesh or a race bust for grand
      ones. Inspect shows a carved statue's portrait and description, a planned one what it was asked to show; Dev
      mode's Statues tab is the sandbox.
- [x] Moving furniture (asked by the user, December 2026; `design/people.md`, Moving furniture): statues and workshop
      stations are moved whole (the move tool, Inspect's Move): a hauler takes the piece down, carries it and sets it
      up where the player said, in half the labour of building it and none of its stuff, training Construction; a
      statue stays the same statue, a station keeps its orders. Called off midway, a piece lies loose to be moved again.

- [x] A batch of play reports (the user, 2026-12-31): lone stairs face the block they touch; a stock limit is the colony's
      (one sawmill set to 50 stopped every sawmill); courts take no crates, haulers bring their furnishing and treasure
      (a hoard); floors and blocks build out over air; beer and glowcap ale at the kitchen; deep and drowned grain and
      fiber crops; flatter fields (generator 16); fat lodes paying several ore a tile, and striking one is told; coal and
      magma boilers, pipes from pumps; the draft window (G: champions and every hall's levy, marching with the squad);
      drawbridges and wide gates; animal portraits whole as they turn. Then the dowsing rods: a miner reads them at an underground spot, the player plays the reading (bearing, depth, hum) and
      hazes of ore and caves show round it (the Dowsing skill). The rods come a grade at a time: none at the start, plain
      rods from the forge (caves, 40), attuned rods from the alchemist (44, ore), a noble of the second tier charters the full 48.
- [x] Doors, gates and drawbridges set from the build menu (the user, 2026-12-31): up to 20 wide and 20 tall as one
      entity, built from the bottom; wood, banded wood, stone or iron, each with its hit points; raiders shut out batter
      a shut gate or raised drawbridge down.
- [x] Choosing the world (the user, 2027-01-01; `design/world.md`, `design/ui.md`): Stop on the loading screen; seeds
      whose seas miss the Seas option turned down before the world is made (`SeaFit`); an embark map to choose where the
      colony lands (the spot saved with the world).
### Direction
- [ ] Colonists as champions (`design/bible.md`): sturdier and more capable than folk (health, speed, combat,
      leadership bonuses for the folk they oversee) and rarer; folk crews take over ordinary labour (digging, building,
      farming).
- [ ] The sides' open question (`design/bible.md`): an alien arsenal (weapon and armour names).
- [ ] Tone down the colony-sim side, lean more toward an automation game (affects needs, moods and families versus
      machines, conveyors and production chains; to decide before big work on either).

### Performance
- [ ] Optimise much further overall (frame time on big maps, sim cost with many orders).
