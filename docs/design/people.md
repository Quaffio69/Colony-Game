# People: needs, homes, families, work, folk, guilds

Hunger, rest, mood and population; homes, layouts and fixtures; faces; families; work priorities; likes; leisure and talk; folk (halls, their flow field and tiers), cultural sites and monuments, and guilds.

Who they are (`bible.md`): colonists are the champions (dwarves, aliens or kaijin: few, tough, learned, costly to lose; each with a face of its own, Faces below); folk are
the expendable many (homunculi, pips or kani). The rules below are the same for both sides; only names and looks differ
(halls are warrens or hives, folk tiers Clayborn..Luminous or Hatchlings..Radiants, education Novice..Archmage or
Basic..Sapient). Colonists are named in their colony's style (`NameGenerator`, `ColonySim.NameFor`).

- **Needs and population (`Agents.Needs`, `Agents.Society`):** a game day is `Needs.Day` (4800 ticks, 4 min at 1x).
  Food is personal: `Colonist.Satiety` (a day when full) drains; below `Hungry` an idle colonist eats before its
  next job, below `Famished` it drops its work (only if food is in reach) and walks to the nearest food pile it may
  use (`Needs.Usable`: never a factory's input crate or construction materials), reserves enough to fill up (never
  more than fits; a loaf can overfill and simply lasts longer) and eats. A famished colonist's meal search ignores the
  tick's shared path budget and looks at three times the candidates (a meal skipped for a busy tick, again and again,
  starved colonists beside full stores in a playtest). **Its pack (`ColonistPack.cs`):** besides what it wears and wields
  (gear) and hauls in hand, a colonist has a pack of `PackKg` (10 kg) of anything: having eaten at a pile it pockets up
  to `PackMealsWork` (2) meals more from it, and drafted it packs `PackMealsDrafted` (6, two days) from food within
  `PackEatReach` (40 tiles; before marching when sent further than that, else in the drafted round after its gear). A
  hungry colonist eats from its pack where it stands when the nearest food is further than `PackEatReach` (or there is
  none); drafted, it eats from it as soon as it is hungry, so a squad holds where it was sent. Dropped on death or
  leaving; the colonist panel shows it as Inventory (gear, in hand, pack). Starving a full day (`StarvingLimit`) makes
  it leave the colony (`ColonySim.Depart`; ids are never reused). Captives (combat.md, Captives) eat from the stores but
  stand outside the colony's society: no home (they sleep in its prison), no mood from it, no settlers, marriages or
  living-standard goods; a starving one dies. Porters and machines (`Colonist.NoNeeds`) don't eat. Foods and need goods are data:
  'food' = meals per unit (berries/glowcaps 1, bread 4), "need: X" uses give `ItemDef.Need`. Once a day `Society`
  uses up the consumable goods (dress, health; per-head rates in `Needs.Goods`) from usable piles, plainest first;
  `Met` per need, `Standard` smoothed. Mood (`Colonist.Happiness`) moves 35% of the way each day (`Balance.MoodChange`) toward the day's: half home (`Housing.Score`), a fifth belly,
  the rest the goods standard, plus likes met and up to `Balance.MistMood` (0.06) for `MistMoodSeconds` (40 s) of the day
  spent in waterfall mist (`Colonist.MistBonus`; the hover card and colonist tooltip say so), plus the colony's ways (`Ways.Mood`: a holiday, feasting or fasting, closed gates, the honoured dead; grief over a champion's death, a forsaken way: `culture.md`, Ways); the day's mood is `Society.Today` (`MoodToday`, term by term, `Ways.MoodParts` for the ways), which Inspect's Mood tab lists as the colonist's thoughts (`ui.md`, Inspect); `WorkSpeed` 0.85-1.15. Unhappy (< 0.25, i.e. homeless counts) 5 days running: the
  unhappiest, newest first, leaves, one a day. A colonist's first `Balance.MoodGraceDays` (14, two seasons) after it joins, founders included, never count (`Needs.InGrace`: time to build homes; the Mood tab says "Settling in"). Neither unhappiness nor starvation takes a colony below
  `Needs.NeverBelow` (7): hardship thins, never empties (no death spirals, by design). Settlers arrive in waves (day 3, then
  every 3 days) while there are >= 3 days of food and nobody starves: pop x (2% + 10% x mood) a day (x1.5 with open gates, x0.5 closed), capped by free
  beds but at least 1, max 24.
  Founders bring ~2 weeks of food; daily warnings below 2 days. `ColonySim.NeedsEnabled` switches needs off (tests).
- **Homes (`Agents.Housing`):** a home is a room of type `Catalog.Home` (build menu; not a workshop, takes no parts),
  any size and levels, min 4 cells; adjacent home floor merges into one home, but **walls and doors bound homes**
  (`Rooms.Linked`: across a wall, a door or a diagonal they are two homes), and a wall or door built later between
  two parts of a home splits it (`Rooms.FollowEdges`, each tick the edges changed). Other rooms join wherever one can walk.
  **Space:** a quarter of the cells is walkway; beds take 2 cells (one resident each), furniture 1; the policy's
  furniture per resident sets how many fit (`Housing.Plan`: 12 cells sleep 4 as a dormitory, 3 as a cottage, 2 as a
  manor); tableware sits on furniture (4 each), lighting/decor on walls (cells/2 + 1). **Policies** (`HousingPolicy`:
  tier 0-3 and pieces per resident per slot; Dormitory, Cottage, House, Manor; H edits, F over a home switches):
  editing one refurnishes every home on it. Colonists (hauling labor, `TryFurnish`) bring fixtures of exactly the
  wanted tier, promised per home (`Pending`), and install them (`Housing.Install`); a wrong-tier piece is swapped out
  when its replacement arrives and broken down for materials (half its recipe inputs x condition), surplus beyond a
  shrunken plan is trimmed the same way, worn-out pieces (`wear` days, only while installed: stock is never tracked)
  vanish and are replaced. Fixtures follow their floor cell across room splits/merges. **Residents:** reassigned
  from scratch whenever homes, beds or colonists change (and daily): most educated into the best homes (installed
  quality, then room id). **Rest:** `Colonist.Rest` (a day awake); tired -> sleeps in its own bed (rate by bed tier:
  humble 3.2, comfortable 4, fine 4.8 per tick) or on the floor (2); exhausted -> drops where it stands. **Quality:**
  per slot, coverage (pieces per resident vs want) x tier vs expectation (education + 1: Unskilled humble, Literate
  comfortable, Scholar+ fine), weighted bed .3 furniture .2 tableware .15 lighting .15 decor .2. **Layout**
  (`HomeLayout.Arrange`, redone when a home's fixtures or floor change, `Home.Layout` of `Placement`s): seeded by the
  room, so identical homes differ but each is stable. Walls = sides where the floor ends; doorways = sides leading to
  floor outside (kept clear with the cell inside); a home marked out on open ground with no walls yet uses its own edge as walls, one doorway mid-south (its beds showed only once walls were raised). Beds head-to-wall over two cells, deep from the door, spread apart
  (rows only when crowded); furniture becomes tables (one per four sleepers, near the door, chairs facing them), then
  chests by beds and shelves on walls; tableware on tables at the chairs, overflow on shelves/chests; items' `place`
  hint puts lights on tables (rushlights), walls (lanterns, spread) or corners (standing lamps), decor under tables /
  beside beds (rugs), on free wall (tapestries, paintings) or in corners (statues). `HomeView` draws a model per role
  and tier (pallet / framed / canopy bed, stool / chair ...). `--homes-demo` builds one walled home per policy.
  Scale-up path: `Demands` and fixture counts are linear scans per home.
- **Moving furniture (`Orders.Relocations`, `Agents.ColonistMove`, `ColonistTask.Move`; December 2026, the user's call:
  "a colonist or hauler comes to uninstall and reinstall it somewhere else: some labour, but less than demolishing and
  rebuilding"):** a carved **statue** or a built **workshop station** (any room part but a crate: crates cost nothing and
  are placed afresh) can be moved whole. `MoveFurniture(From, To, Facing)` names a cell of the piece, where it is to stand
  (a statue's cell, a station's origin) and its facing (0..3; a station is turned when odd); it is checked by the rules
  that build it there (`Constructions.CanPlace` for a statue, `Rooms.CanPlace` for a station, in a workshop of the same
  colony; a station may shift over its own cells), and only the owning colony may order it (several colonies). A statue
  whose gem is still to be set waits for it. The cells it is bound for are **reserved** (`Relocations.Reserved`, in
  `Constructions.IsOccupied` and `Rooms.IsReserved`): no other plan takes them meanwhile. **The work** is Hauling (a
  champion or a folk porter, `TryRelocate` among the haulers' first errands): the mover walks to the piece and takes it
  down (`Balance.MoveUninstallShare` 0.25 of its build ticks), carries it whole (a statue lifted off the map:
  `Statues.Lift`, same id, design, subject, carver, quality, gem; a station as a `LoosePart`: type, size and every order
  with its priority and stock limit), and sets it up (`MoveInstallShare` 0.25; `Statues.Put`, `Rooms.PlaceMoved`: built
  at once, orders restored), never less than `MoveMinTicks` 20 a step: half the labour of building it and none of its
  stuff. Taking it down and setting it up train **Construction** by their ticks (`XpPerWorkTick`, as building does);
  the carrying between trains nothing. **Going wrong:** called off (`CancelMove`, or the cancel box) before it is taken
  down, it stays; after, it lies loose where it was put down (`Relocation.Loose`, `At`), selectable (Inspect: "taken
  down", bound for nowhere) and moved again from there, or broken up by the demolish box (`Relocations.ScrapIn`: a statue
  half its stuff, a station its cost). A mover who gives up, is drafted, struck down or dies puts it down where it stands
  (`PutDown`; the moves' tick notices a mover gone) and the next hauler fetches it from there. A destination gone bad (built
  over, walled up, the room gone: checked every 50 ticks and on arrival) sends the piece nowhere: still standing, the move
  is dropped and it stays; loose, it lies where it was put down (a warning letter either way). A piece taken down some
  other way (demolished) drops its move. Rooms and homes follow as ever (a station leaving or arriving bumps
  `Rooms.Version`). **Saves:** snapshot 77 (each move: where it stands or lies, where it goes, the lifted statue or the
  station's type, size and orders; the mover is a claim, cleared by `Settle`, so a save mid-carry puts it down where the
  mover stood), in the state hash; protocol 107.
- **Faces (`Agents.Faces`, `Agents.FaceLooks`; painted by `UI.FacePainter`):** every colonist (and every folk) carries
  `Colonist.Genes` (64 bits, snapshot 64): rolled when it joins (`Faces.Roll` of its colony's banner, its id and the
  tick, so each world's founders differ), a child's taken part by part from its mother or father (`Faces.Inherit`: an
  even pick per part, 1 in 16 its own, sex fresh). The genes are bit 0 the sex and nine 7-bit parts (`Gene`: tint,
  hue, skull, eyes, nose, brows, hair, beard, marks); each part seeds its own small generator (`Faces.Seed`, mulberry32)
  that rolls that part's numbers, so a child who takes its father's nose takes the whole nose. A face is those genes
  read through a *look* (`Faces.Of(genes, look, child)`; a colonist in its race's look, a folk in its folk's
  (`FaceLooks.FolkOf`), a captive in its own people's): `FaceLooks.Make` fills `Face.G` (the slots the shaders read)
  and `Face.Colours` (skin, hair, metal, cloth, iris, mark) and names the traits `Face.Describe(noun)` says in a sentence
  under the portrait. Six looks: **dwarves** (the face handoff's generator: skull, jaw, cheeks, brow, eyes and their
  colour, noses, ears, hair (bald, crop, long, mohawk, topknot, side braid, buns, crown braid, mane), beards for grown
  men (short, spade, long, forked, braid, twin braids, chops, bushy), moustaches (walrus, waxed, drooping, handlebar),
  braid cuffs and beads, scars, burns, war paint, soot, a glowing rune, freckles, an eye patch; **never equipment**: no
  helmets, plate or anything the game makes; `FaceLooks.Reference()` is the handoff's Ulfin Slatekeg), **aliens**
  (domed, tall or lobed vaults, almond to huge tilted eyes, antennae with glowing bulbs, crests, frills, gems, a suit
  with glowing piping), **kaijin** (axolotl-folk: the real morphs, the wide smile, beady or gold-ringed eyes, three
  gill fronds a side, pearls, gold gill rings, jade studs, coral beads, robes), **homunculi** (lumpy clay with
  thumbprints, stitches and cracks, ember eyes, sprouts and moss, sackcloth), **pips** (a bean with one great eye,
  little arms, antennae, a leaf, blush), **kani** (a crab: spiked shell, eye stalks, claws, barnacles). Presentation
  only, but for sex: the sim decides nothing else by a face; weddings and births go by sex (`Faces.IsFemale`).
  **The portrait** (`FacePainter.Portrait(face, clothes, turn)`) is the handoff's renderer as GLSL compute on a local
  rendering device (`FaceShaders*.cs`; bytecode cached in `user://face_shaders/`): a raymarched head (signed distance
  fields per race, three-quarter light with marched shadows, sheen, strands and their flow) into three images, the eyes
  again at double resolution in their box, then the look pass sets one glyph per cell (a 5x7 font, ramps per material,
  2x2 dither, five levels) in each material's colour on the backdrop (#183239). The chosen settings (`FacePainter.Chosen`):
  40 columns by 34 rows of 6x8 cells, 480x544, zoom 3.3, pitch 6; per look a frame (centre, zoom, eye box). Five turns
  (-86, -38, 0, 38, 86 degrees), each painted when first seen and cached (160 at most). `FaceView` (Inspect, at 1x when
  the panel is 480 wide, scaled smoothly below that) turns it by dragging or clicking; `UI.FaceArt` for the council's
  seats. No GPU (headless): a placeholder. **The 3D figures** draw the big things: skin through a skin channel in the
  part sprites (`PartSprites.Skin`), the clothes colour, and each feature in its colour (dwarves' hair, beard and moustache by style, aliens' eyes, antennae and crests, a kaijin's gills, eyes and jewels: rendering.md, Colonists), so a colonist on the map is the one in its portrait.
  Dev: `--faces[=look[:count[:from]]]` (looks: dwarves, aliens, kaijin, homunculi, pips, kani, reference;
  `--faces-turns` every turn, `--faces-out=DIR` saves each as PNG), `--inspect-colonist[=N]`,
  `Colony.Bench -- faces [look] [count] [from] [salt]` (as text).
- **Families (`Society.Families`, `Housing.AssignResidents`):** a colonist's `Household` is its own id while single;
  newlyweds get a family id (`ColonySim.NewFamily`), shared by their children (`InFamily`). Daily, after settlers
  arrive (so they take beds first): children grow up after `Needs.ChildDays` (16) and stay home until they marry;
  a couple marries (`MarriageChance`, two adults of different households: never siblings; a man and a woman, or on a rare day (`SameSexMarriageChance`) two men or two women) only into a home of its own
  (`Housing.CoupleHomes`: no family's, not shared, 2+ beds, at most the two of them lodging; one where settlers lodge
  is taken) and claims it (`Home.Family`); a man and a woman at home with a spare bed have children (the mother named first) (`BirthChance`, while
  under a tenth of the colony starves, as for settlers; "while nobody starves" stopped every birth in a big colony,
  where someone far out is nearly always briefly empty): a full home means no more. A wedding needs a home of 4 or
  fewer beds with no other lodgers, so a colony of dormitories has none. Housing: families keep their claimed home (all members, parents
  first); a family that lost its home claims an empty one; singles lodge in homes no family claimed (shared
  dormitories via `HousingPolicy.Shared`, or empty houses), the most educated first, keeping their bed unless a
  clearly better home has room. **Given homes** (`Home.Assigned`, the `AssignHome` command, a home's Inspect: Give
  to...): the player gives a home to a champion; they and their family move in before anyone else is housed and nobody
  else lodges there (bed or none); it lapses when they die. The Housing window's "Who lives here" is "Families or
  singles" or "Singles only" (a dormitory, `HousingPolicy.Shared`). **Nobles want homes befitting them**
  (`Housing.NobleWants`, `Housing.Beneath`; `Balance.NobleHomeTier`, `NoblePrivateHomeTier`, `NobleHomeCells`): the
  fixture tier expected rises with the title (comfortable at the first tier, fine from the second); from the second
  tier lodgers who aren't family halve the home's worth and a home under 12, 20, 30, 42 cells (tiers 2-5) counts 0.7;
  nobles lodge first among singles, and a noble's misery names what is beneath them. Children don't work, are drawn smaller. Only singles ever leave (starving or unhappy,
  warned the day before with what makes them miserable: hungry, no home, no bed, a poor home):
  families stay together. Settlers outpace home growth (40-day bench: ~50 settlers vs ~18 births, 5 weddings);
  `Society.SettlersCome` switches settlers off (tests). Installed fixtures' lifespans vary ±20% so they don't all
  wear out on one day. Bench: `-- families [days]`.
- **Work priorities (`Colonist.Priority`/`SetPriority`, `Work`):** eight work types (Mining = dig/stairs, Woodcutting,
  Farming = sow/harvest/gather, Construction, Hauling incl. furnishing, Industry incl. the Academy, Trading = deliveries of agreed deals,
  Medicine = tending the wounded, `injuries.md`), each off (0) or
  1 (first) to 4 (last), RimWorld-style. `FindWork` tries priority 1, then 2...; at one priority the broad `Labors`
  order (its `PreferredWork` first) breaks ties, and designation kinds of that priority are one nearest-first
  `JobBoard.Candidates` search (kind mask). Defaults: 2 for work in its preferred `Labor`, 3 otherwise (same order as
  before priorities existed). Changing one takes effect at the next search; the job in hand is finished. Each work type trains its skills (`skills.md`: a
  skill per kind of work, learned by doing; a skilled colonist works faster). A new work type goes at the end of `Work`
  and names its skill. **Food first:**
  a colony under `Society.FoodShortDays` (3) days of food (`Society.FoodShort`, checked every `FoodCheckTicks`, saved)
  works the machines that make food or what food is made from (`Society.Feeds`: grain, flour, charcoal...) before any
  other factory work; rooms are otherwise tried in the order they were made, and a playtest colony starved beside a full
  kitchen while its carpenters made 79 shields. Short of food, the halls give way too: no food is hauled to their market
  crates, and colonists may eat from them (`Colonist.TryEat`; a playtest's hall took the bread while colonists starved).
  `CurrentWork` names what it is doing. UI: J opens the grid (`UI.WorkWindow`; left click 1-2-3-4-off, right click back,
  headings set a column).
- **Callings (`Agents.Callings`, `data/callings.json`, `Colonist.Calling`):** what a champion has become by the work it
  has done, Dwarf Fortress style, and the colour it wears (the user's call: no random colours). Thirteen callings, each a
  field of skills with a work type and a colour: Labourer (no skills: everyone's until they earn another; undyed),
  Miner (mining), Forester (woodcutting, foraging), Farmer (farming), Builder (construction, carpentry, masonry), Smith
  (smelting, smithing, jewelcraft), Artisan (tailoring, engineering, artistry, alchemy), Cook (cooking, brewing,
  hospitality), Scholar (scholarship, teaching, interviewing), Healer (medicine), Soldier (melee, archery), Performer
  (music, singing, poetry, dancing, storytelling), Trader (bartering, diplomacy, speech, leadership); named per race. A
  champion's calling is the field with the most experience summed over its skills (experience comes only from doing the
  work, so this is how much of it they have done), once past `CallingFloorXp` (200); the calling held counts
  `CallingStick` (25%) more so it does not flicker. **No calling takes more than `CallingShare` (35%) of a colony's
  champions** (at least `CallingMin`, 2): claims are met strongest first, and one crowded out takes its next best field
  (or stays a labourer). Worked out every quarter day (`Callings.Interval`) for every colony and people. A calling with
  a work type makes it the colonist's `PreferredWork` (its `Labors` order and its liked work) and is tried first among
  work of the same priority (a miner digs before it chops, a builder builds before it digs); the player's priorities
  still rule, and anyone still does any work. **Colours:** the calling's; a noble wears their tier's purple (deeper each
  tier, `nobles.tiers` in `data/council.json`), a councillor a pale purple (`ColonistView.CouncillorRobe`). Inspect shows
  the calling. Saved per colonist (snapshot 79), in the state hash; protocol 109.
- **Clothes (`Agents.Dress`, `Colonist.Clothes`):** what a champion has on, from bare (0) to fully dressed (1). It wears
  away `Balance.ClothesWear` a day (a fiftieth: the clothes a colony starts in last some six weeks, garment by garment,
  long enough to start weaving) and is mended `Balance.ClothesMend` a day times the share of the colony's dress need
  met that day (`Society.Clothe`, after the day's goods are used up), so a colony with clothes in store dresses back up.
  Folk, captives and the peoples' champions are left as they are. Drawn in six stages (`Dress.StageOf`): bare (a smooth
  doll's body, nothing shown), linen smallclothes, trousers, a tunic with sleeves in the calling's colour and the rune
  brooch, belt and boots, then a felt cowl with a strap and pouch. Dwarves come in three builds (stout, round, barrel:
  `ColonistView.PlumpOf`, from their genes), wider at shoulder and hip and with more belly; a dwarf with no tunic left is
  painted bare-shouldered in its portrait. Nobles of every people wear a cape in their tier's purple, deepened, with
  their tier's red trim: a hem stripe, then a collar of red fur, then an ermine mantle. Inspect shows the stage and level.
  Saved per colonist (snapshot 81), in the state hash; protocol 111.
- **Likes (`Colonist`):** fixed per colonist from its id: `FavoriteFood` (walks up to 8 tiles further for it; a treat
  counts for a day), `LikedMaterial` (fixture `material` in its home: wood, stone, metal, glass, cloth, clay),
  `LikedArt` (tapestry/painting/sculpture at home), `PreferredWork` (its `Labors` order; met when most of a day's
  work was that kind). Each met like adds 0.0375 mood (max 0.15); missing one costs nothing.
- **Leisure (`Agents.ColonistLeisure`, `ColonistTask.Leisure`, `LeisureKind`):** a colonist with no work to find (its
  search found nothing and nothing has changed since), and every child, passes the time instead of standing about. No
  buildings needed. After a breather (40-160 ticks after any task) it picks by a hashed roll: walk over for a **chat**
  with someone free nearby (who stops and waits for it), **watch the sky** (lies on its back under open sky), sit by the
  **water**, admire its colony's **monument**, go to the **mead hall** (to perform there if it has the gift and the floor has
  room, else to watch: `Perform`, `Revel`; culture.md, The Inn), potter about at **home**, **sit** and hum/whittle/tinker, else a **stroll**
  (children: play) and a linger at the end. Its `Describe()` reads in its race's words (`talk.json` "leisure"). Leisure
  claims nothing: on its search turn it still looks for work and starts what it finds (`TickLeisure`: the leisure is kept
  if nothing turns up), and hunger, tiredness, a draft or a fight end it. Folk, machines, captives and soldiers take
  none; off with needs off (sandbox tests) or `ColonySim.LeisureEnabled = false`. Time at leisure adds up to
  `Balance.LeisureMood` (0.05) mood after `LeisureMoodTicks` (1200) a day. Transient (a settle ends it); `LeisureTicks`
  is saved.
- **Talk (`Agents.Talk`, `Agents.ColonistTalk`, `Agents.TalkBook`, `data/talk.json`):** colonists talk, for character
  more than consequence. **In passing** (`Talk.Tick`, each colonist every `TalkStride` ticks): one silent for `TalkGap`
  (15 s) near another of its colony (2 tiles, a level) it hasn't spoken to for `TalkPairGap` (2 min) greets it or makes a
  remark (busy: about what it is doing), often with a quick reply; neither stops. Two **free** ones there instead start a
  **chat** in place (as does one walking over at leisure): both stand face to face for a few lines on one topic
  (`Talk.Converse`): small talk, favourite things (same: they bond; different: a shrug or a quarrel, likelier between
  those who dislike each other), the colony's news (`ColonySim.Events` of the last two days), the peoples' history
  (sites founded, ruins, wars, how a people regards the colony), gossip about a third colonist, complaints and sympathy,
  work, race lore, jokes, and memories of the colony's history it lived through (the chronicle: `culture.md`). Lines are `TalkLineTicks` (3.5 s) apart, after any word in passing still in the air.
  **Favourite things:** every colonist has one per category in `talk.json` (colour, season, weather, beast, flower,
  stone, song, pastime, time of day, drink), fixed by id and race (`Colonist.Favorites`); add categories or choices in
  the file. **Opinions** (`OpinionOf`, -100..100): agreeing, laughing and sympathy raise them, quarrels lower them; they
  only steer topics for now (shown as "gets on with / quarrels with" in Inspect). Who talks when is sim state (hashed
  rolls on ids and ticks; `LastSpoke`, the last six partners and opinions are saved and hashed); the words come from
  `TalkBook` in the speaker's race's lists and the viewer's names, and only feed `Talk.Log` (not saved), which the views
  draw: `UI.TalkIcons` over both heads (each line carries a `TalkTone` from its pool, `Talk.ToneOf`: ☺ greeting, … small
  talk or a remark, ♦ favourites, ♥ agreeing or sympathy, ‼ a quarrel, ! news, ⌂ the peoples' history or a memory, ? gossip, ▼ a
  complaint, τ work, ♫ lore, ☼ a joke, ☺ a laugh, × a groan; the speaker's plate pops in, the listener's is smaller and
  fainter; a new pool needs a case there, which a test checks), the words in Inspect ("Overheard"), and `ColonistView` poses (lying back,
  sitting, facing the partner, a hand going as it speaks). Every list in talk.json is an `any` list plus per-race entries
  (`dwarves`, `aliens`, `kaijin`); placeholders are listed at its top.
- **Swimming (`Agents.ColonistSwim`, `RaceBody`, `Balance` Swimming):** every colonist has a swimming skill (0-100,
  kept in tenths) rolled at birth within its race's range (`races[].body.swim` in the tech tree) and a breath (its
  race's `breath`, in ticks; gills never run out). Water at a cell is shallow, wading (`WadeDepth` 0.2 up), deep
  (`DeepDepth` 0.6 up) or over the head (`HeadDepth` 0.85; struck down and lying, `DownedHeadDepth` 0.3). In deep water
  a colonist with at least `SwimFloat` (20) skill swims at the surface, slowest at 20 (`SwimStepSlow` ×3 a step) and
  fastest at 100 (`SwimStepFast` ×1.1), times its race's `swimStep`; below 20 it **sinks** and walks the bottom
  (`SinkStep` ×2.6) holding its breath. Wading is ×1.6; on land a race's `landStep` (the kaijin ×1.45). **Drawn**
  (`ColonistView`): a swimmer under way laid out in a crawl at the surface (treading water when still); one with gills
  never rides the surface: in its halls (a roof over it) it walks the floor, out in open water under way it swims low
  over the bottom, arms swept back and legs kicking together. Under water
  without gills breath runs down a tick at a time and comes back `BreathRegain` (5) a tick in air; at none it drowns,
  `DrownDamage` every `DrownEvery` ticks till dead ("X has drowned"). **Practice:** every `SwimPracticeTicks` (20)
  ticks in deep water adds a tenth of a point, up to the race's `swimCap` (dwarves 25: they learn to keep afloat, just).
  **Paths:** the path weight counts each step's time, and a head-under tile without gills ×`DrownPathFactor` (12), so
  a sinker goes round a lake when it can; a path is refused if any stretch under water would take more than
  `BreathPlan` (0.7) of its breath (a narrow ford it holds its breath across). A colonist under water checks each tick
  that air lies ahead on its path within the breath it has left; if not, it drops its job (marking the target
  unreachable for a while) and makes for the nearest cell it can breathe in (`ColonistTask.Surface`). War bands enter
  on dry ground. Saved per colonist (snapshot 45), in `StateHash`. The view draws a swimmer riding the surface with a
  bob, a sinker bobbing a moment then going down; Inspect shows the skill, its cap, floats or sinks, and breath left
  under water. Folk don't swim yet (they keep to dry ground).
- **Folk (`Agents.Folk`, per colony `Faction.Folk`): the population that scales.** Colonists are the colony's *hands*
  (dozens to a couple hundred, every one simulated); folk are its *people* (hundreds to tens of thousands), and they
  are counts, not agents, so a big population costs the player no extra micromanagement and the sim almost nothing.
  The automation chains exist to keep them supplied.
  - **Halls** (`Catalog.Hall`, room id `hall`, Build > Zones > Homes; `Ω`): a district of
    `Balance.FolkPerCell` (3) folk a floor cell, any shape and levels, so hollowing out a mountain is how you make
    room. It takes only input crates: its **market crates**. `Room.HallWants` (set by Folk from the hall's
    capacity and tier: one good per need, preferring one already stocked there while the colony holds the hall's stock of it, then the first the colony holds enough of, then the one it holds most of (in meals for food), then the
    first listed; `FolkStockDays` of a full hall) feeds `Room.InputNeeds`, so haulers and belts fill them like a
    workshop's crates (a belt from the bakery to the hall is the point). The goods there are the folk's, never the colonists'.
  - **Flow field:** folk on the move are a density (hundredths of a folk, `Folk.Unit`) on walkable tiles.
    Newcomers step off the road at the colony's landing (`FolkSpawnPerStep`) and walk downhill on the walking
    distance to the nearest hall with room; leavers walk to the road and are gone. Every `FolkStepTicks` (half a
    second) each tile sends its folk to its best neighbour first (steepest descent: single file while the way is
    clear), spilling to the next best when that tile is full. An edge passes `FolkEdgeRate` (a folk a step) and a tile
    holds `FolkTransitCap` (3) each way (the two directions have their own lanes, so they never deadlock head-on). So a
    one-wide tunnel passes two folk a second and a crowd piles up in front of it, while a five-wide entrance passes ten.
    Folk reaching a hall's floor join it. With no hall to go to they turn back; off a new map they return to the road.
  - **Route map (derived, never saved):** the tiles between halls and road with each tile's Dijkstra walking
    distance (tenths of a flat step: diagonals 14, climbs dearer) to the nearest hall with room and to the road. It is
    drawn up **a little each tick** (`FolkPlanBudget`, ~1 ms: a tile mapped costs 3, a distance settled 1) while folk
    keep walking on the old map, then swapped in. It covers an ellipse round the way, not a disc: a breadth-first
    search from every hall keeps tiles whose steps plus straight distance to the road fit the farthest hall's straight
    distance (x1, widened x1.5, x2, x4, x8 while it misses the road, i.e. a detour) + `FolkRouteSlack`. It is drawn
    up again when a chunk it covers, a wall or a hall changes (at most every `FolkRebuildTicks`) and dropped when
    nobody is moving. Buffers are double-buffered with the live map, so steady state allocates nothing (the first
    version's 25 MB a plan meant 40 ms gen-2 GCs). `-- folk [size] [distance] [folk]` bench: 1024 map, 200-tile
    walk, digging along the way: an 18k-tile map, worst plan tick ~6 ms (as the bench's other ticks); 2048, 600 tiles: 164k tiles, ~9 ms.
  - **Tiers** (the tech tree's `folk` section; `FolkTier`, `FolkNeed`): Commoners (food, clothing), Artisans
    (+ light, tableware, remedies), Burghers (+ wine, books, fine wares), Luminaries (+ finery, jewellery,
    treatises). Once a day each hall uses up the needs of its tier **and the next** from its crates (`perDay` a
    folk; food in meals, so bread counts four) and smooths how well each was met (`Met`, half old, half new). All
    of them at `FolkRise` (90%) for `FolkRiseDays` (2) raises the hall a tier. A need of its own tier under
    `FolkFall` (50%) for 2 days drops it back. **The worst-met need holds it back** (`HeldBy`: shown in Inspect and on
    the hover card), so a hall stuck short of rushlights stays Commoners however many books it gets.
  - **Arrivals and departures:** a daily wave of `FolkArrivalsBase` + `FolkGrowth` of the folk, more the happier and
    higher-tiered they are (x(0.5 + satisfaction) x(1 + tier/4); x1.1 with a Hearthkeeper on the council, x1.2 once their petition is granted), as many as the halls have room for. None come
    while a hall goes hungry. A hungry hall loses `FolkHungryLeave` (15%) a day, one badly kept `FolkUnhappyLeave` (5%),
    and they walk out. A hall that is erased or shrunk sends whoever doesn't fit away. Merged halls keep their folk.
  - **What they give:** a hall of `FolkPerRecruit` (40)+ sends one of its folk as a colonist every
    `FolkRecruitDays` (2) days while a home has a free bed, educated as the hall's tier (`FolkTier.Education`:
    Artisans send Literates, Burghers and Luminaries Scholars). Raising tiers is how a colony gets trained hands, and
    building homes is how it takes them in. `Prosperity` (folk x (tier + 1)) is the colony's score (HUD `Ω` chip).
  - **Porters (folk who haul):** each hall sends porters out to haul for the colony: one per `FolkPerPorter` (12)
    folk housed, or as many as the player sets (command `SetPorters(cell, n)`, -1 back to automatic; Inspect's hall
    panel − / + / Auto, playtest `porters X Y N|auto`). A porter is a `Colonist` with `PorterOf` = its hall's room id:
    no needs of its own (`NoNeeds`: its hall feeds and houses it), work priorities fixed to hauling at 1, never drafted,
    schooled or counted among the colonists (`GameUi.Mine`, settlers, recruits and the people lists leave porters
    out; the hover card says "Porter"; drawn folk-sized in their hall's tier colour). A porter found idle at a round
    (nothing to carry) goes back in, and its hall sends none for `PorterRestTicks` (300; `FolkDistrict.PorterRestUntil`,
    snapshot 25), so porters come out for loads and a few look now and then, never a crowd standing about. Every `PorterRoundTicks` (50) `Folk.PorterRound` matches each hall's porters out
    (`FolkDistrict.PortersOut`) to `FolkDistrict.Porters` (never more than its folk): up to `PortersPerRound` (4) step
    out of the hall a round, spread over its floor; surplus ones (or those of a hall that is gone) are `Dismissed`,
    finish the load in hand and go back to the hall's count once idle. Guild crews come only from the folk who stay
    in (`Count - Porters`). Why: a playtest's 32 colonists hauled for 540 folk and 13 workshops at 40-59% of their
    time, and nothing a hall did added haulers. State: the hall's setting and count (snapshot 21), the porter flag on
    the colonist.
  - **Levies (folk who fight):** a hall raises the levies set in its window, or one in `FolkPerLevy` (8) of its folk
    when the levy is called (Peoples window). A levy is a `Colonist` with `LevyOf` = its hall: no needs, no work,
    under arms, frail (`LevyHealth`), counted in its hall while out; one who dies is a folk the hall loses. It musters at
    ease at its hall until drafted into the squad (Military window), and levies can be sent out scouting. The rules are
    in `combat.md` (Levies, Scouting).
  - **A hamlet of little houses (`Agents.HallLayout`, derived, not state; the user's call, December 2026: halls should
    not be beds and tables but little houses where the tiny folk live, unique to each race, filling in as they grow):**
    roads first (the user's call: "not on so much of a grid ... randomly laid out, with roads throughout ... angled
    differently ... from a few houses to multistory messy urban sprawl"): a plaza round a well in the middle of each
    level, a street from each way in and one from each of a scatter of points, each the cheapest way over a noisy cost
    to the roads already there, so they wind and branch. Houses (one cell, or a long house of two) line the roads, door
    to the road, each turned a little and set off in its cell; then the cells behind fill in, each on an alley kept clear
    for it; barrels, crates, carts, gardens, trees (a statue for Luminaries) stand beside them. Everything is laid in one
    fixed order and a hall shows as many houses as its folk need (`HallLayout.FolkPerStory` (3) folk a cell a story,
    aiming at 1 + 2.2 x its fill stories each, up to two under a ceiling and four where the level above is open), the
    roads they need and what stands beside them: a few folk are a few cottages on a street, a full hall a packed sprawl.
    Open ground holds trees and gardens (fewer as it fills), lamps line the roads (more as it fills). Nothing that
    blocks a cell is put where the free cells round it would not stay joined round its ring, so the free floor stays one
    piece and every door reachable. Doorways
    stay clear (and, for a hall with 12 or fewer, the cell inside each), as do crates. `HomeView` draws it per race:
    homunculi's cottages (stone ground floor, round door, jettied plaster-and-beam stories, lit windows, a gabled roof
    of thatch, red tile or slate by tier, a chimney), pips' stacked pods (pastel shells, orange trim between stories,
    glowing portholes, a dome and antenna; a glass dome for Luminaries), via the game's `HallFurnishing` cache (rebuilt
    when the rooms, a tier or a hall's stories change).
  - **Markets (room type `market`, `FolkSite`):** input crates only (stalls). Each hall within `FolkMarketReach` (40
    tiles, the gap between outlines, a level counting two) shops there after its own crates run out, nearest market
    first (`FolkDistrict.Markets`, `FolkSite.Serves`, derived). A market's crates want each served hall's needs for
    `FolkStockDays`, a hall served by two markets split between them, so one market a belt keeps stocked feeds a
    quarter of halls with no crates of their own. A market sets out its own stalls like a workshop's crates (`Rooms.KeepMarketCrates`,
    when its wants are set: one input crate a good, two where a stack won't hold it; stalls set by hand are kept, its own
    removed once empty and unwanted): a crate holds one good, so a market short a stall never stocked one of its halls'
    needs and they sat below full contentment for good (a player). Its crates stand in a layout of shop stalls (`MarketLayout`, derived like a hall's hamlet): bands across the room, an aisle then two rows of stalls back to back, each facing an aisle, the way in kept clear; its own crates go to the stall spots from the middle out, each crate drawn as a stall of its race (timber posts under a striped awning; white pylons under a shell canopy; vermilion posts under a flared paper-lantern roof), the aisles paved with lamps, empty spots paved with a barrel now and then. Each hall that shops there sends a pack animal of
    its race along the shoppers' way (`FolkViewPack`, view only: a hare with saddlebags, a pannier beetle with glowing
    feelers, a basket turtle), trotting out empty, waiting at the stalls and home laden.
  - **Galleries and pilgrims (room type `monument`, the gallery kind of cultural site below):** its crates beyond what
    its stations take are plinths. The colony's goods with `renown`
    (tech tree: paintings 2, sculptures 3, jewellery 2, regalia 4, stained glass 3, power armour 6, farseer orb 12,
    orrery 15, philosopher's stone 20) are wanted there one each, most renowned first; each kind counts once
    (`Folk.Renown`, plus each built monument's rank, plus a gallery's renown perk). Daily, `FolkPilgrimsPerRenown` (3)
    pilgrims a renown point (more with a gallery's pilgrims perk) come down the road (not while the last lot still
    waits), walk the flow field's pilgrim lane to the monument whose turn it is (below) and look round it
    (`FolkSite.Visitors`, leaving at `FolkStepTicks / FolkPilgrimStay` of them a step: about a minute each);
    `FolkPilgrimSettle` (25%) then walk on to the halls while they have room, the rest go home. Renown also adds
    `FolkRenownDraw` (2%) a point to the daily arrivals and to the colony's draw.
  - **Cultural sites: monuments (`Industry.Culture`, the tech tree's `culture` section; `FolkSite`; room
    `Rank`/`Title`/`Store`/`Made`/`PerkLevels`/`Keeper`/`FestivalUntil`):** seven kinds, each a skin per side: library
    (Lorehold / Data Vault), temple (Rune Temple / Resonance Spire), mead hall (Mead Hall / Commons Dome), garden
    (Glowcap Grotto / Biodome), gallery (Hall of Wonders / Star Gallery; room id `monument`, so old saves keep theirs),
    guildhall (Guildhall / Trade Nexus), war hall (Hall of Arms / War Dome). Every one is a *Monument* (dwarves) or a
    *Beacon* (aliens; `RaceDef.Monument`) of rank I from the day it is zoned (`Room.MonumentRank`: a saved 0 reads I).
    - **A workshop of its own stations (the user's call, December 2026: "they should behave like workshops"):** each
      kind has two stations (`PartType`s of its room, built in sizes 1-5 like any machine; `RoomInfo.Allows` takes its
      own stations, input crates, tools and lanterns, never output crates): library copying desk (2 paper + ink → 2
      tomes, Literate) and bookshelf (books → 3); temple altar (2 rushlights + herbs → 2 offerings) and reliquary (gold
      leaf + glass → 4, Literate), and a temple dedicated to a god also burns its god's offerings from its crates as
      sacrifices (2 offerings a unit; `culture.md`, Faith); mead hall long table (2 bread + wine → 3 feasts) and hearth (3 berries + charcoal → 2);
      garden planter (2 herbs + clay → 2 blooms) and fountain (2 glowcaps + stone blocks → 3); gallery easel (2
      pigments + cloth → 2 masterworks) and display plinth (3 stone blocks + pigments → 3); guildhall master's bench
      (tools + planks → 4 commissions; was tools + 2 planks → 3) and assay table (2 iron → 2); war hall weapon rack (spear + wooden shield → 3
      glory) and sparring ring (2 planks + rope → 2: wooden practice arms, so a war hall works from the first days; it had wanted bows and made nothing for 25 days in a playtest). Haulers fill its input crates from `Room.InputNeeds` as for any
      workshop; colonists work it (`TryCraft`); its good is `ItemKind.Culture` and a finished batch goes into its
      store (`Rooms.AddCulture`: `Store` and `Made`), never a pile. **A store holds `MonumentStore` (60, 120, 250, 500,
      1000) at rank I..V** (`Room.StoreCap`; the user's call: there should only be so much in it, more each rank): full,
      its stations wait (`TryCraft` skips a batch with no room) until perks or a festival spend some, but only once it has
      made all its next rank asks (`Room.CanMakeCulture`: short of that they work on, the surplus lost but counted, as at
      the peoples' sites; a playtest's ranks waited on the player spending, since a full store stopped the making a rank
      asks for). Its status says "store full" either way. A monument is never chartered as a guild.
    - **Sphere:** `Culture.Reach`: 48, 60, 72, 84, 96 tiles at rank I..V (wider than a market's 40, doubling by V),
      the gap between its outline and a room's, a level counting two, measured round (`Culture.InReach`), so a
      sphere is its outline grown by its reach. **It reaches nothing until a station of its own is built**
      (`FolkSite.Built`, derived): until then no gifts, no folk counted, no visitors.
    - **Perks (`CultureKind.Perks`; command `BuyPerk(cell, perk)`; playtest `perk X Y N`):** the store buys each
      perk a level at a time, at `PerkCost` (10, 30, 80, 200, 500) of its good, no level above the monument's rank
      (dev mode: free, up to V). Each kind sells its own: library tier rise speed +25..150%, schooling speed +10..50%,
      learned recruits 10..60%; temple folk leaving −20..60%, colonist mood +2..6; mead hall newcomers +10..60%, mood
      +1..5; garden food eaten −5..25%, mood +2..6; gallery pilgrims +20..100%, renown +2..10 (both colony-wide: the
      best monument's); guildhall work speed +10..30%, porters +10..50%; war hall fighters' blows +10..50%, raiders'
      blows −10..30% (both on the ground in its sphere), champions 4..20% a day (colony-wide).
    - **Gifts (`Industry.Gift`, `FolkSite.Gives`, `Room.Gift`, derived by `Folk.Influence` whenever the rooms, a
      perk, a keeper or a festival change, and on every settle and load via `Folk.Relink`):** a built monument gives
      its perks' values (raised `KeeperBoost` 25% by a keeper; plus a festival's while one runs); every room of the
      colony takes, per kind, the best of each gift among the monuments of that kind whose sphere it lies in, and the
      kinds add up (two libraries never stack; a library and a guildhall do; mood from a temple and a garden adds).
      Hooks: `Room.WorkRate` (efficiency x (1 + work speed, + schooling for education recipes): colonists' crafts and
      guild batches), a hall's rise counts `FolkRiseStep` x (100 + tier rise)% a day toward `FolkRiseDays` x
      `FolkRiseStep`, leavers x (1 − leaving), food owed x (1 − food eaten), automatic porters x (1 + porters), daily
      newcomers x (1 + the capacity-weighted newcomers gift), colonist mood + mood/100 by their home's room, a recruit's
      learning roll (`Noise.Hash` of tick, room, colony: one level more, never Magister). Ground gifts
      (`GiftInfo.OnGround`, `Folk.GroundGift(cell)`): a colonist's blow x (1 + valour) where it stands, a blow
      on a colonist x (1 − ward) where the colonist stands (at least 1); both wait for war to have blows to change.
    - **Ranks (command `RaiseMonument(cell)`; Inspect's button; playtest `raise X Y`):** `Folk.NextRank` lists the
      asks for rank II..V: `MonumentMade` (60, 250, 700, 1600) of its good made in all, `MonumentCells` (36, 64, 100,
      160) floor cells, `MonumentFolk` (120, 300, 600, 1000) folk living in halls in its sphere, a hall in its sphere of
      `MonumentTier` (Artisans, Artisans, Burghers, Luminaries), and at III and V a keystone (library grimoires /
      farseer orb, temple 2 stained glass / philosopher's stone, mead hall sculptures / 2 regalia, garden sculptures /
      10 elixirs, gallery 2 paintings / orrery, guildhall 2 clockwork / power armour, war hall 2 plate armour / power
      armour). Its crates ask for the keystone only once everything else is met (the ask says so until then; it needs a
      crate of its own beside its stations' inputs); raising uses it up. Dev mode raises
      without the asks. Ranks never fall (the upkeep and decay of phase 1 went with the workshop rework). Command
      `NameMonument(cell, text)` names it (40 characters; empty: by type and number).
    - **Gathering and festivals:** every `FolkGatherTicks` (600) each hall in a built monument's sphere sends
      `FolkGatherShare` (1%) of its folk on the flow field's gathering lane (a fourth lane, like the pilgrims'): they
      walk there, look round (`FolkSite.Locals`, about a minute) and go home, never leaving their hall's count (a
      visit, not a move). Walkers and pilgrims head for one monument at a time, **each in turn** (the open monument
      indexed by the gathering round: the map is redrawn each round when there are several), so over a day a hall's
      folk visit every monument in reach, not only the nearest; a full one (`FolkVisitPerCell` 2 folk a standable
      floor cell) is passed by. A festival (command `HoldFestival(cell)`, `FestivalCost` 40 of its store; playtest
      `festival X Y`) lasts `FestivalTicks` (half a day): its sphere's halls send `FestivalGather` (6) times as many,
      everyone walks to it, and it gives `FestivalMood` (+8) mood and `FestivalRise` (+100%) tier rise. Its end is
      announced and relinks the gifts.
    - **Keepers (command `AppointKeeper(cell, colonist)`, -1 dismisses; playtest `keeper X Y ID`):** a colonist of the
      colony (not a porter) keeps one monument at a time; while they live its perks give `KeeperBoost` (25%) more. A
      keeper who dies or leaves is dismissed at the day's turn (announced).
    - **Works of the chronicle (`culture.md`):** a library keeps tomes of the colony's history (written at its copying
      desks by literate colonists, who interview witnesses; 8 a bookshelf size), a gallery paintings (easel; 2 a plinth
      size; grandeur) and a mead hall songs (hearth; 3 a long table size; festival mood). Inspect draws them as an ASCII
      bookcase; a library's note draws visiting scholars.
    - **Champions:** each day, with a bed free, a chance of the best war hall's champions perk that a wandering
      champion joins (a colonist educated a level below the top, in a sword and plate armour; `Folk.MonumentDay`).
    - **Phase 3 (December 2026): expansion, the heart, guild seats, grandeur, great works, borders, defection.**
      - **Expansion needs a monument:** a hall in no built monument's sphere (`FolkDistrict.InSphere`, derived; a great
        work's sphere takes in every hall of its colony) rises no higher than `FolkTierOutsideSphere` (Artisans;
        `FolkDistrict.TopTier`) and its room draws newcomers at `FolkOutsideDraw` (50%) of one in a sphere.
      - **The colony's heart (`Folk.Heart`):** its first monument with a station built (the lowest room id; one taken in
        war, `Room.Won`, only if it has no other). Newcomers,
        settlers, pilgrims and champions arrive there and leavers set off from it (`ColonySim.ArrivalSpots`, so the folk
        route map's gate moves to it); before one stands, the landing place.
      - **Guild seats:** a workshop is chartered only inside a built monument's sphere, and the monuments in reach seat
        as many guilds as their ranks add up to, a guildhall three a rank (`CultureKind.Seats`, the tech tree's `seats`;
        `Folk.SeatsAt`, `Folk.CharterBlock`, `Folk.Seats`; charters made before keep theirs).
      - **Grandeur (`Room.Grandeur`, `Folk.GrandeurParts`):** size (cells / 2), stations (3 a size) and fittings (4 a
        size), floors and walls (laid floor tiers and wall qualities, / 3) and waterfall mist round it (up to
        `GrandeurMistMax` 40). Assessed whenever the rooms change and every hour (`Balance.GrandeurAssessTicks`: laid floors, each cell its floor's tier, and raised walls count within the hour; only at the day's turn before, so a new floor seemed to add nothing) and saved
        (snapshot 26); every `GrandeurPerTile` (5) widens the sphere a tile, up to `GrandeurReachMax` (24).
        A relic enshrined in the monument adds `RelicGrandeur` by its rarity, and a pilgrimage relic more
        (`relics.md`); a monument of rank II+ with a skilled keeper can be commissioned for a relic.
      - **Great works (`CultureKind.Great`, the tech tree's `great`; command `MakeGreatWork(cell)`; playtest `great X Y`):**
        one per kind, named per side (library: the Deep Archive / the Omniscient Core; temple: the Rune Cathedral / the
        Harmonic Cathedral; mead hall: the Hall of a Thousand Tables / the Grand Commons; garden: the Glowcap Cathedral /
        the World Garden; gallery: the Hall of All Wonders / the Star Museum; guildhall: the Forge of Guilds / the Trade
        Spire; war hall: the Hall of the Ever-Watch / the Vanguard Bastion). A rank V monument's crates ask for its goods
        (four grimoires and two farseer orbs for the library...) and it costs 800 of the store; once raised
        (`Room.Great`) its gifts reach every room of its colony and it adds 20 renown (30 the gallery's). One in the
        world: once any colony raises a kind's, nobody else can (it is lost if the site is torn down).
      - **Culture borders (`Folk.Pressure`, `Folk.CultureOwner`, `Folk.BorderBlock`):** a built monument presses on every
        cell in its sphere with its reach less the distance plus `BorderRankWeight` (8) a rank; the colony pressing
        hardest owns the cell (a tie: nobody). A colony can't mark rooms out (`PaintRoom`) where a rival's culture holds
        (its corners and middle are checked); a nearer, higher or grander monument pushes the line back, and a cultural site
        may itself be marked out in a rival's culture (that is how a border is contested). Within `LandingClaim` (32) of its
        landing a colony may always build (a playtest colony landed inside a people's sphere and could mark out nothing,
        not even the monument it was told to raise). The border is
        drawn on the map (`LandView`): a band in each colony's colour just inside its edge, neighbours' side by side,
        measured with `Folk.PressureOf` (one site's pressure) and redrawn when a site rises, grows or reaches further.
      - **Defection (`Folk.Defection`, at the day's turn):** a rival's hall of 10 or more folk that lies within your
        culture and is badly kept (satisfaction under `FolkDefectSatisfaction` 50%) loses `FolkDefectShare` (10%) of its
        folk a day, who come down your road (you need a hall of your own to take them in).
    - **State:** rank, title, store, made, perk levels, keeper, festival, grandeur and great work on the room (snapshots 23, 24 and 26, kept
      through merges: the higher rank and levels, stores added; split pieces start fresh), gatherers on the move and
      at each site with the folk (24); in `StateHash`. Gifts, spheres and `Built` are derived.
    - **UI:** Orders > Zones has a group per kind (glyphs § ▲ ♫ ♣ ♦ Φ †; ♫ and † drawn from 5x7 bitmaps): mark it
      out, then its two stations, tool pegs, a lantern and input crates, as a workshop's group offers
      (`--build-menu=library` opens it there). Inspect (`MonumentPanel`): the head (name, kind and rank; the about on
      hover), a stat strip (rank, sphere, store, folk near), a name field, its perks (each now, its level, and a buy
      button with the next level's value and cost, or the rank it waits for; hover: what it does, where, every level
      and cost), the festival button, the keeper (Appoint/Next, dismiss), its stations at work and its crates, the next
      rank's asks ticked off with the Raise button, what a gallery shows, visitors and renown, the halls in its sphere.
      Halls, workshops and homes list what reaches them ("From monuments"). Hover card: kind and rank, sphere, store,
      its perks, ready to rise, a festival on, visitors. **`SphereView`** draws the sphere on the map (outline, band and
      a light wash) for the monument selected or pointed at, with a faint band where the next rank reaches (only a
      faint ring where it will reach while no station stands); with a cultural site's tool in hand, every one of yours
      of that kind. **`RoomView`** draws its stations from the station redesign (rendering.md, Stations): each race
      its own bookshelf, altar, reliquary, long table, hearth, planter, fountain, easel, plinth, master's bench, assay
      table, weapon rack and sparring ring, in five sizes. **`FolkView`** draws the visitors at every monument. `--demo=monuments`
      (`--monument-look=KIND`, `--monument-pitch=N`, `--folk-zoom=N`, `--monument-warm=TICKS`) stages all seven kinds
      round two halls: ranks, perks, stores, a keeper at the library and a festival at the mead hall.
  - **Migration (several colonies):** `Folk.Draw` = halls' satisfaction x (1 + tier/4) x (1 + 2% renown), halved
    while they go hungry. Daily, after every colony's day (`Folk.Migrate`, colonies in order), a colony's folk move to
    the best-drawing other colony with room if it draws over `FolkMigrateMargin` (15%) more: up to `FolkMigrate` (6%) of
    them, scaled by the gap, from the worst-kept halls first. They walk out of one colony and join the other's road
    queue (both colonies are told). Toward a computer-run people only when it is near (a site within
    `FolkMigrateCivReach` 100 of one of their halls), not wild, not at war with the colony nor hostile to it, and no
    border pact keeps folk home (`Folk.WillGo`): a playtest's folk left daily for the highest-tiered people in the world,
    for a wild hive, and for the people at war with them. Single player without peoples: nothing.
  - **State:** sites (room, visitors, release counter, anchor, crate wants), the pilgrim queue, pilgrims/settled/
    emigrated/immigrated counts and pilgrims on the move are saved (snapshot 20) and in `StateHash`; markets in reach
    and floors are derived (relinked after a load without touching the saved wants).
  - **UI:** Hall and Market (`∩`) in Build (Homes group), the monuments in Orders > Zones (a group each); hover cards (a hall's folk, tier, what holds it
    back, the market it shops at; a market's halls; a gallery's works on show and pilgrims there) and Inspect panels
    (needs; a market's halls and stock against want; a gallery's plinths, renown, pilgrims a day, pilgrims so far),
    the HUD chip. **`FolkView`** draws the folk as a crowd of persistent figures (the sim only counts, so the view
    keeps its own figures and matches them to the counts whenever they change): residents walk the hamlet's streets on routes
    found over the free floor (a stroll a few streets off, toward the emptier floor; a door, going in a while; a
    bench), cell after cell without stopping, then stand a while; at night (22:00-5:30) most walk to the nearest door
    and stay in till morning (figures indoors are not drawn); movers (newcomers bright, leavers grey, pilgrims in pale robes)
    are matched each flow step to the nearest slot of the new counts (the same tile, then a tile or two off, then a
    surplus resident), each keeping its own line across the lane and its stride between steps, so the crowd
    flows instead of stopping at every tile, and one that reaches a hall becomes a resident; a few
    of each hall's folk (one per 25, at most 8) walk to its market and back along a path found once; guild crews dance
    round their benches. Up to 9000 figures (a share of each hall beyond); one MultiMesh whose buffer is written each
    frame, drawn as billboarded sprites baked from the 3D figures (rendering.md, `FolkSprites`); they stand still while paused. About 0.3 µs a figure a frame (2000 figures: 0.6 ms; `--folk-timing`). Dev
    mode spawns folk ("Folk" under People): they move straight into the halls with room (`Folk.DevHouse`), so it needs a
    hall; `--folk-demo[=wide]` stages a hall behind a wall with a one-wide (or
    five-wide) gap, `--city-demo[=big]` two halls fed by a market and a monument with an orrery.
- **Guilds (`Agents.Guilds`, per colony `Faction.Guilds`): folk take over workshops colonists have proven.** The
  colonists solve a production problem by hand; once solved, it is handed to the folk and the colonists move on.
  - **Proof and charter:** every batch of goods a colonist finishes counts toward its room (`Room.HandBatches`). At
    `Balance.GuildProofBatches` (12: five was trivial, a playtest had every workshop charter-ready within a day; 20 made
    the first guilds too dear, December 2026) the
    workshop can be chartered (command `CharterGuild(cell, on)`; Inspect's "Guild
    charter" section shows the proof bar and the button; `Room.CharterBlock` says why not, then `Folk.CharterBlock`: a
    guild seat free in a monument's sphere, phase 3 of monuments). Halls can't be chartered.
    A charter can end at any time (colonists take the machines back); batches under way finish. Merged rooms keep a
    charter either had and add their proof; split pieces keep both.
  - **Upkeep (December 2026: "commissions should upkeep charters"):** a colony's first `GuildFreeCharters` (2)
    charters (by room id) keep for nothing, so the first guilds on the way to tools need no guildhall; each one past
    them costs `CharterUpkeep` (2) commissions a day from the stores of its guildhalls (kinds with `paysCharters`),
    paid at the day's turn in room order (`Guilds.Upkeep`; dev mode pays nothing). One the stores can't pay goes
    unpaid (`Room.GuildUnpaid`, saved with the rooms: snapshot 54) until the next turn: its batches take
    `GuildUnpaidFactor` (2) times as long; announced as charters fall unpaid. Inspect shows the upkeep on a guild and
    the colony's on a guildhall.
  - **Crews:** each goods machine of a chartered room (`Part.GuildRun`) needs `GuildCrewPerSize` (6) folk a size step
    from the halls, of a tier that has learned its recipe (`FolkTier.Education` >= `Recipe.Education`: Commoners
    work Unskilled recipes, Artisans Literate, Burghers and Luminaries Scholar). Crews are assigned every tick from
    the folk housed (`FolkDistrict.Employed`), most learned recipes first, each from the least learned halls that
    qualify; a machine short of a crew starts nothing. So a guild stands on its halls: hungry folk who leave take the
    work with them, and raising a hall's tier is what lets guilds run learned recipes.
  - **Batches:** a crewed machine checks its crates every `GuildStartTicks` (10) and takes a full batch (or the rest
    when nothing more is coming) straight from its input crates, reserves room in an output crate, and works
    `WorkTicks x GuildWorkFactor (1.25) / Efficiency` at the machine; the products appear in the crate. Nobody walks, so a
    guild out-produces colonists on the same machines; haulers and belts still fill and empty its crates (the reason
    to automate logistics). Colonists skip guild machines (`Colonist.TryCraft`). Only goods recipes: schooling,
    and engines stay with colonists. A machine removed mid-batch frees its crate space and leaves its
    inputs where it stood (`Rooms.Removing`).
  - **State:** run state on the part (`GuildLeft`, recipe, units, output crate) and charter/proof/count on the room,
    saved with the rooms (snapshot 19) and in `StateHash`; the machine list and crews are derived.
  - **UI:** the room's name gains "guild", its hover card a `Γ` and "proven: it can be chartered"; Inspect shows
    crews and batches made, halls show folk at work; `FolkView` stands a figure in the cheapest qualifying tier's
    colour beside each cell of a crewed machine. While a batch runs the crew bustles like fairy-tale helpers: each works a
    moment at its post (the work bob), then hops in a little arc to a free post round the room's busy machines (the free
    floor beside them, diagonals too; nearer posts more often), now and then twirling in the air or skipping in place;
    between batches they stand at their posts. The figures persist through the crowd's re-syncs so the dance carries on. `--guild-demo` stages a chartered carpentry
    beside a hall. Playtest: `charter X Y` / `uncharter X Y`.
- **Folk fields (farm hands; `Nature.Farms` + `Agents.Guilds`, December 2026; the user's call: "folk should be able to
  farm for you"): a farm field handed to the folk is kept by farm hands from the halls.** Why this shape: folk are
  counts, not walkers, and they already work in two ways: porters (real walkers, for loads that must move) and guild
  crews (abstract, working in place). Farming is work in place plus a load to move, so it is both: the sowing and
  reaping are a crew's, the crop is the porters'. Not a charter: farming is unskilled and fields aren't workshops, so
  there is no proof and no guild seat (seats are what the monuments ration), and no hall is tied to a field (fields
  and halls are both big and many; the colony's halls supply all its fields, as they do its guilds).
  - **Handing over:** command `FolkField(cell, on)`: the field holding the cell (its plots joined through any of the 26
    neighbours, as the game selects a field) becomes the folk's, or the colonists' again. Plots later zoned onto a folk
    field join it. A field's Inspect has a Farmers section (hands, plots kept, the button "Hand to the folk" / "Give
    back to colonists"); its hover card says "a folk field". Playtest `folkfarm X Y` / `unfolkfarm X Y`; the report
    gives folk plots and hands.
  - **Hands:** one per `Balance.FolkFarmPlots` (5) plots, against a colonist farmer's ~25-40: folk are the many hands,
    colonists the champions. `Guilds.Crew` assigns them after the guild crews, from the folk left in (not porters),
    any tier, the least learned halls first (`FolkDistrict.Farmers`, `Guilds.FarmHands/FarmHandsWanted`, derived).
  - **Work:** at each farm round (`Farms.GrowInterval`) the colony's folk plots in zoning order are kept while hands
    last (`Farms.Keep`, counting the hands afresh through `Guilds.Hands`, so a loaded game counts the same): a kept
    plot is sown at once when bare and reaped where it stands when ripe (`ColonySim.Harvest`, the same harvest as a
    gather order: yield on the plot, harvest limits respected), no orders; an order nobody has taken is withdrawn, one
    a colonist is on stands. The crop lies on the plot until porters (or colonists hauling) carry it to storage. Plots
    the hands can't cover get orders as before, so colonists fill the gap (and keep a field when there are no folk).
    Cost: one set lookup a plot a round on top of the round's existing pass, and a crew count per colony.
  - **State:** the folk plots (snapshot 53, written in zoning order; never enumerated) in `StateHash` by count and the
    farms' version; hands are derived. A plot taken in war or removed stops being the folk's.
  - **View:** `FolkView` hops a figure per hand (up to 40 a colony) between the plots they keep, like a guild crew,
    in their hall's tier colour; the hall's Inspect says how many of its folk farm, and its residents shown drop by them.

