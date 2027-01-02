namespace Colony.Core;

/// <summary>
/// The game's pacing knobs in one place: every number here sets how fast something happens or how much of it there
/// is. The systems keep their own named constants (<see cref="Agents.Needs"/>, <see cref="Agents.Folk"/>...), which
/// point here, so tune here.
///
/// <para><b>Target pace</b> (at 1x, a day = 4 minutes): between an RTS and Dwarf Fortress. Personal rhythms (eating
/// about three times a day, sleeping a fifth of it) are fast so colonists feel alive; the colony's growth is slow
/// enough that each step is a decision. Milestones aimed for:</para>
/// <list type="bullet">
/// <item>Founders' food: about two weeks for seven (~50 min). First settlers on day 3, then a wave every 3 days.</item>
/// <item>Population doubles in ~12-18 days (~1 hour) when homes and food keep up; homes, not arrivals, are the limit.</item>
/// <item>Food: through bread a wheat tile feeds ~0.7 colonists (1.5 tiles each), raw glowcaps ~0.45 (~2.25 tiles each);
/// a farmer tends ~25-40 tiles. Processing pays: bread feeds more per tile than raw crops, for labour and charcoal.</item>
/// <item>Digging: a miner clears ~40-50 stone tiles a working day; a mature tree takes ~8 s to fell, gives ~15 logs.</item>
/// <item>Education: a promotion takes half a day to two days of a teacher's time plus its books and instruments.</item>
/// </list>
/// Measure changes with the bench: <c>-- balance [size] [days]</c> (resources round the landing, food per tile,
/// growth over days with a scripted farm), <c>-- colony</c>, <c>-- families</c>.
/// </summary>
public static class Balance
{
    // ---- Time ------------------------------------------------------------------------------------------------

    /// <summary>A game day in ticks (20 a second: 4 minutes at 1x).</summary>
    public const int Day = 4800;
    /// <summary>Days in a season of the calendar (<see cref="Lore.Calendar"/>): four seasons make a year. The calendar
    /// only names days for now (the chronicle, the clock); nothing grows or weathers by season yet.</summary>
    public const int SeasonDays = 7;

    // ---- Population --------------------------------------------------------------------------------------------

    /// <summary>The first settlers come on this day (the founders get a few days to themselves).</summary>
    public const int FirstSettlerDay = 3;
    /// <summary>Settlers come in waves this many days apart (DF-style migrant waves, more often).</summary>
    public const int SettlerWaveDays = 3;
    /// <summary>Settlers a day per colonist (summed over a wave's days): base, plus this much more at full happiness.</summary>
    public const float SettlerGrowth = 0.02f, SettlerGrowthMood = 0.10f;
    /// <summary>Most settlers in one wave.</summary>
    public const int SettlerWaveMax = 24;
    /// <summary>Days a child takes to grow up (64 minutes at 1x).</summary>
    public const int ChildDays = 16;
    /// <summary>Daily chance a couple marries when there is an empty home for them.</summary>
    public const float MarriageChance = 0.15f;
    /// <summary>Chance a wedding may join two men or two women (otherwise it is a man and a woman). Such couples have
    /// no children.</summary>
    public const float SameSexMarriageChance = 0.04f;
    /// <summary>Daily chance a couple with a free bed at home has a child.</summary>
    public const float BirthChance = 0.08f;
    /// <summary>Most beds a home may have for a couple to claim it as a family home (the couple and two children).</summary>
    public const int FamilyHomeMaxBeds = 4;

    // ---- Farming -----------------------------------------------------------------------------------------------

    /// <summary>Ticks from sowing to harvest.</summary>
    public const int WheatGrowTicks = Day * 4, HerbGrowTicks = Day * 5 / 2;
    /// <summary>Glowcaps grow on any floor under a roof with no water and no milling or baking; a playtest had 227 plots
    /// give 2,700 meals by day 17 (food solved for good by day 10). Slower, and a smaller harvest (<see cref="GlowcapYield"/>).</summary>
    public const int GlowcapGrowTicks = Day * 5, GlowcapYield = 3;
    /// <summary>Flax: the fiber crop (beds, thread, cloth, rope, paper). Before it, fiber came only from wild plants
    /// and a playtest found it the bottleneck of almost every chain.</summary>
    public const int FlaxGrowTicks = Day * 3;
    /// <summary>The deep and drowned crops (stonewheat and threadcaps under a roof, eelgrass and sea flax under water): grain and
    /// fibre where wheat and flax won't grow, half as slow again as the open-field crops they stand in for.</summary>
    public const int DeepGrainGrowTicks = WheatGrowTicks * 3 / 2, DeepFiberGrowTicks = FlaxGrowTicks * 3 / 2;
    /// <summary>A farmed berry bush: from planting (or from being picked, a little less) to ripe. Wine and pigments need
    /// berries, and a playtest found wild bushes far too few to keep them going.</summary>
    public const int BerryGrowTicks = Day * 3;
    /// <summary>Under water (the kaijin's fields, though anyone who can reach the bed may farm them): kelp is a crop like
    /// wheat that needs no milling (raw food, like glowcaps, and as slow); an oyster bed is picked for pearls and grows
    /// more; a shoal kept in a weir is netted for fish and breeds again. Each grows only where water stands over its plot
    /// (<see cref="Nature.Farms.Suits"/>), so a dry colony can't have them without flooding a pond.</summary>
    public const int KelpGrowTicks = Day * 4, OysterGrowTicks = Day * 6, ShoalGrowTicks = Day * 3;
    /// <summary>Pearls a ripe oyster bed gives (precious: few).</summary>
    public const int PearlYield = 2;
    /// <summary>Units a ripe crop gives.</summary>
    public const int CropYield = 4;
    /// <summary>Growth speed of an irrigated plot (water within two tiles).</summary>
    public const float IrrigationSpeed = 1.5f;

    // ---- Yields and hauling ---------------------------------------------------------------------------------------

    /// <summary>Logs a felled tree gives: <see cref="LogYieldScale"/> x (one, plus this per level of its grown height):
    /// a mature oak ~15. Was 0.6, but a playtest piled up 1000+ logs that mostly cost hauling time.</summary>
    public const float LogsPerLevel = 0.4f;
    /// <summary>...times this: a later playtest (December 2026) found wood far too scarce for everything that wants it
    /// (planks, charcoal, paper, building) and asked for five times as much from a tree.</summary>
    public const int LogYieldScale = 5;
    /// <summary>Share of dug stone tiles that leave a usable stone (the rest is rubble that vanishes). Was 0.5; a playtest
    /// (January 2027) found digging buried the colony in stone, so a quarter.</summary>
    public const float StoneYield = 0.25f;
    /// <summary>Kg a colonist carries a trip. A load is this over the item's weight (data/tech-tree.json "weight"): 6 logs,
    /// 10 stone or ore, 15 planks, 60 herbs or grain, 3 beds. A hauler also tops a load up from loose piles of the same
    /// item beside it (Colonist.TopUp). Heavy machinery and carts are the planned way to carry more.</summary>
    public const float CarryKg = 30;

    // ---- Grass and mood -------------------------------------------------------------------------------------------

    /// <summary>Bare dug soil under the sky greens after this many days, plus up to the spread (hashed per cell; a cell
    /// with no grassy neighbour waits a few rounds). Was half a day plus up to one: players found it too quick.</summary>
    public const float GrassRegrowDays = 2, GrassRegrowSpread = 2;
    /// <summary>Forests grow back where they stood at world generation (`Nature.Reforestation`): a cleared spot waits this many
    /// days on average for a sapling, which takes `TreeGrowDays` to grow to full height. Slow on purpose: felling is the
    /// colony's, a wood coming back a season's.</summary>
    public const float TreeRegrowDays = 20, TreeGrowDays = 10;
    /// <summary>Share of the way a colonist's happiness moves each day toward that day's mood (home, food, living
    /// standard, likes), so good days build up and one bad day only dents it. Was 1 (mood reset daily).</summary>
    public const float MoodChange = 0.35f;
    /// <summary>Days after a colonist joins (founders included) in which unhappiness never counts toward leaving: time to
    /// mark out homes and set up beds before anyone gives up on the colony. Two seasons.</summary>
    public const int MoodGraceDays = 2 * SeasonDays;
    /// <summary>Waterfall mist (<see cref="Fluids.Mist"/>): a day's mood rises up to this much for colonists who spent
    /// <see cref="MistMoodSeconds"/> of it standing in mist (pro rata below), so a home or workshop by the falls is a
    /// pleasant one.</summary>
    public const float MistMood = 0.06f;
    public const int MistMoodSeconds = 40;

    // ---- Leisure and talk ----------------------------------------------------------------------------------------

    /// <summary>Mood a day from time at leisure (<see cref="Agents.Colonist.LeisureBonus"/>): all of it after <see cref="LeisureMoodTicks"/> (pro rata below).</summary>
    public const float LeisureMood = 0.05f;
    public const int LeisureMoodTicks = 1200;
    /// <summary>Ticks a line of talk is shown (and the beat of a conversation).</summary>
    public const int TalkLineTicks = 70;
    /// <summary>Silence before a colonist says something in passing again, and before it speaks to the same one again.</summary>
    public const int TalkGap = 300, TalkPairGap = 2400;
    /// <summary>How long before two have another sit-down chat (a third of a day).</summary>
    public const int TalkChatPairGap = Day / 3;
    /// <summary>How often (ticks) each colonist looks about for someone to speak to.</summary>
    public const int TalkStride = 20;
    /// <summary>How long one waits for another coming over to chat.</summary>
    public const int TalkWaitTicks = 400;
    /// <summary>Mist a fall feeds its landing cell each second per level it drops (times the square root of its strength, 0..1; drops count
    /// up to 12 levels). Per mille of the mist lost each second, and passed on to the neighbouring cells: about 12
    /// tiles of mist round a lone 3-level fall, banks across the valley under many big ones.</summary>
    public const int MistPerFallLevel = 9, MistDecay = 45, MistSpread = 300;

    // ---- Orders ----------------------------------------------------------------------------------------------------

    /// <summary>Most work orders (dig, carve, chop, gather) one colony may have at once; farm sowing is not counted.
    /// A box over a whole map at forty levels (10 million orders) hung the game, and joining players with it.</summary>
    public const int MaxOrders = 100_000;

    // ---- Work (ticks) --------------------------------------------------------------------------------------------

    /// <summary>Digging out a tile, by material (stairs add <see cref="StairCarveTicks"/>).</summary>
    public const int DigLoose = 40, DigClay = 55, DigStone = 90, DigOre = 200, DigAetherite = 260, DigStair = 30, DigOther = 60;
    /// <summary>What a mined tile of metal ore leaves (<see cref="ColonySim.MiningCount"/>), and a tile of quartz, sulfur or aetherite:
    /// a lode is worked longer (<see cref="DigOre"/> was 120) and pays far more (it was one ore a tile, a playtest's veins gone in a
    /// few digs).</summary>
    public const int OreYield = 4, MineralYield = 2;

    // ---- Power (Fluids.Waterworks) ------------------------------------------------------------------------------------

    /// <summary>Power a fired coal boiler makes a water step (a wheel in a strong fall makes up to 20; a pump wants 5).</summary>
    public const float BoilerPower = 25f;
    /// <summary>Water steps (4 ticks each) one charcoal keeps a coal boiler fired: burning flat out it takes 10 a day.</summary>
    public const int BoilerStepsPerCharcoal = 120;
    /// <summary>Charcoal a coal boiler's firebox holds (haulers top it up).</summary>
    public const int BoilerFuelMax = 10;
    /// <summary>Power a magma boiler makes, always: it burns nothing, but must stand over the deep heat.</summary>
    public const float MagmaBoilerPower = 30f;
    /// <summary>How far above the bedrock a magma boiler may stand and still draw on the deep heat.</summary>
    public const int MagmaReach = 12;
    /// <summary>The widest gap a drawbridge spans (cells of decking from its hinge to the far bank: how tall its leaf stands
    /// raised), and the most lanes side by side in one.</summary>
    public const int DrawbridgeMaxSpan = 20, DrawbridgeMaxWidth = 20;
    /// <summary>The widest and tallest a door or gate is, in cells (one entity, built row by row from the bottom).</summary>
    public const int GateMaxSide = 20;
    /// <summary>Doors, gates and drawbridges (<see cref="Orders.DoorMaterials"/>: wood, banded wood, stone, iron): what one cell
    /// of one costs in its stuff, and the iron ingots banded wood's bands cost a cell on top of its planks.</summary>
    public const int DoorCellCost = 2, DoorBandIron = 1;
    /// <summary>How hard each stuff is to break, a cell: a door's or drawbridge's hit points are this times the square root of
    /// its cells (a bigger one is more to break through, but not in proportion: raiders batter one place in it).</summary>
    public static readonly int[] DoorCellHp = [300, 700, 1200, 2000];
    /// <summary>What a raider shut out by a door strikes off it each turn it batters (a band's turn is 20 ticks, so a band of six
    /// breaks a wooden door in about 200 ticks and gives up on a big iron gate when its raid runs out).</summary>
    public const int GateBlow = 5;
    /// <summary>Consoles (<see cref="Orders.Machinery"/>): the wooden gears one costs; how far it reaches (cells across, levels up
    /// or down: it works every machine of its colony within that); the work of throwing its switches (ticks) and what that teaches of Artifice.</summary>
    public const int ConsoleGears = 4, ConsoleReach = 48, ConsoleReachUp = 12, ConsoleWorkTicks = 40;
    public const float XpOperate = 8f;
    /// <summary>The tallest pump stack (a body a level, each drawing a pump's power: docs/design/world.md, Waterworks).</summary>
    public const int PumpStackMax = 16;
    /// <summary>The widest gap a run of pipe spans over open air, held by pipe on ground (or rising) at both ends.</summary>
    public const int PipeSpanMax = 5;
    /// <summary>How far a run of pipe may jut out over open air past its last held length at its end (a spout over a pit or
    /// a cistern: it pours a level down into it).</summary>
    public const int PipeOverhangMax = 2;
    /// <summary>A console's operator (a folk posted at it): how often it looks to its levers (ticks); how near foes or beasts of prey
    /// must come for it to shut the gates and raise the drawbridges in reach (cells across, levels up or down as the console
    /// reaches); how long all must be quiet before it opens them again (ticks); the chance a day that it pulls the wrong lever.</summary>
    public const int OperatorRoundTicks = 20, OperatorWatch = 20, OperatorCalmTicks = 900;
    public const float OperatorBlunder = 0.07f;
    /// <summary>Net traps (<see cref="Orders.Machinery"/>): wooden gears, rope and meat (its bait, again after each catch); how far
    /// round the bait draws animals (cells).</summary>
    public const int TrapGears = 2, TrapRope = 2, TrapBait = 1, TrapLure = 14;
    /// <summary>Dowsing: how far a reading reaches (cells; a level of the dowser's Dowsing skill more: was 16 and half a level, which a
    /// playtest found far too short), the newest readings a colony
    /// keeps on its maps, the hazes one reading may leave, how long the rods wait on the player before a rough reading is taken
    /// anyway (ticks), and that rough reading's score (0..100).</summary>
    public const int DowseRadius = 48, DowseKept = 12, DowseMaxHazes = 2400, DowseWaitTicks = 2400, DowseUnheededScore = 20;
    /// <summary>The rods come a grade at a time (<see cref="Orders.Dowsings.Grade"/>): none at the start; the first pair of
    /// dowsing rods made (forge) feel only caves nobody has seen, within <c>DowseReach[1]</c> (caves come first: ore is little
    /// use early and a cave may hold it anyway; a long reach, as caves are big and few: a playtest found one within 16 of a
    /// spot under 5% of the time, within 48 a fifth); the first attuned rods (alchemy) reach
    /// <c>DowseReach[2]</c> and feel ore too; a held noble title of <see cref="DowseCharterTier"/> or higher charters the
    /// colony's surveyors, the full <see cref="DowseRadius"/> and <see cref="DowseCharterSharp"/> more precision.</summary>
    public static readonly int[] DowseReach = [0, 40, 44, DowseRadius];
    public const int DowseCharterTier = 2, DowseCharterSharp = 10;
    /// <summary>Digging natural rock by kind (<see cref="Procedural.Geology"/>; slate is <see cref="DigStone"/>): soft sediment
    /// near the top, hard granite and basalt deep down. Gems are slow to work free.</summary>
    public const int DigSandstone = 70, DigLimestone = 80, DigGranite = 120, DigBasalt = 150, DigGem = 300;
    /// <summary>Below level zero every dig takes this much longer per level deeper (rock pressure): 100 levels down, half as long again.</summary>
    public const float DigDepthHardening = 0.005f;
    public const int StairCarveTicks = 45;
    /// <summary>Felling: base plus this per level of the tree's height.</summary>
    public const int ChopTicks = 60, ChopTicksPerLevel = 20;
    public const int GatherTicks = 40, SowTicks = 30;
    /// <summary>Building a room part: base plus this per unit of material.</summary>
    public const int PartBuildTicks = 40, PartBuildTicksPerItem = 3;
    /// <summary>Labour per recipe run when the tech tree gives none: base plus this per tier of the product. Was 120 + 45:
    /// the game is about scaling factories up, and the first planks, bread and cloth took long enough to make the early
    /// days a chore of tending the first benches (December 2026).</summary>
    public const int RecipeTicks = 80, RecipeTicksPerTier = 35;
    /// <summary>Building waterworks, walls, floors and roofs: multiplies each structure's base build time. Was 1.5: building
    /// was slow enough that the early colony spent its days on it instead of on its workshops.</summary>
    public const float StructureBuildScale = 1f;
    /// <summary>A station that wants a roof (the tech tree's "indoors": the skilled and delicate ones, from the loom to the
    /// athanor) works at this rate with open sky over it (<see cref="Industry.Rooms.Rate"/>). Rough work doesn't care.</summary>
    public const float OpenSkyRate = 0.6f;

    // ---- Heavy machinery ------------------------------------------------------------------------------------------

    /// <summary>The excavator digs this many times faster than a colonist (any rock), but crawls (steps take this much longer).</summary>
    public const float ExcavatorDigSpeed = 5f, ExcavatorStepScale = 1.6f;
    /// <summary>The power wagon carries this many colonist loads a trip and rolls faster than walking.</summary>
    public const int WagonLoads = 8;
    public const float WagonStepScale = 0.7f;
    /// <summary>Fuel: one charcoal is this much work; a firebox holds this many charcoal. A dig costs the excavator
    /// <see cref="ExcavatorFuelPerDig"/>, a trip costs the wagon <see cref="WagonFuelPerTrip"/>: a load of charcoal digs
    /// ~60 tiles or hauls ~40 loads.</summary>
    public const int FuelPerCharcoal = 10, FuelCharcoalLoad = 12, ExcavatorFuelPerDig = 2, WagonFuelPerTrip = 3;
    /// <summary>Machines are driven: ticks for a colonist to climb in and get the fire up (getting out is free).</summary>
    public const int MachineBoardTicks = 40;
    /// <summary>
    /// Whether a machine is worth fetching is judged on the work it would do before its driver gets out, not one job:
    /// the open dig orders within <see cref="MachineClusterReach"/> tiles (and <see cref="ExcavatorClusterLevels"/>
    /// levels) of the job, at most <see cref="ExcavatorSessionJobs"/>; for the wagon, the loose goods of the kind round
    /// the haul's pickup, at most <see cref="WagonSessionLoads"/> wagon loads.
    /// </summary>
    public const int MachineClusterReach = 8, ExcavatorClusterLevels = 2, ExcavatorSessionJobs = 40, WagonSessionLoads = 3;
    /// <summary>Ticks a colonist that just got out of a machine leaves it be (so it doesn't hop straight back in).</summary>
    public const int MachineRestTicks = 300;

    // ---- Conveyors -------------------------------------------------------------------------------------------------

    /// <summary>
    /// A belt moves its goods one tile every this many ticks at full power (2 tiles a second); a tile holds one packet of
    /// up to <see cref="ConveyorPacketKg"/> (a third of what a colonist lifts, so a running belt carries about as much as
    /// a dozen haulers walking nose to tail). Belts draw power from their colony's water wheels:
    /// <see cref="ConveyorDrivePower"/> a belt plus <see cref="ConveyorPowerPerTile"/> a tile (a wheel in a brisk river
    /// makes ~5, the most 20: a hundred-odd tiles of belt). Short of power, every belt of the colony runs at the share
    /// covered.
    /// </summary>
    public const int ConveyorStepTicks = 10;
    public const float ConveyorPacketKg = 10, ConveyorDrivePower = 0.5f, ConveyorPowerPerTile = 0.04f;
    /// <summary>Ticks to build one tile of belt (planks) and a drive (gears), before <see cref="StructureBuildScale"/>.</summary>
    public const int ConveyorTileTicks = 24, ConveyorDriveTicks = 60;
    /// <summary>Ticks of carving a small and a grand statue take (docs/design/culture.md, Statues), before <see cref="StructureBuildScale"/>
    /// and the carver's Artistry.</summary>
    public const int StatueTicks = 900, StatueGrandTicks = 3000;
    /// <summary>Ticks to engrave a built stone block, and a rough rock face (harder: it is smoothed first).</summary>
    public const int EngraveTicks = 360, EngraveRockTicks = 540;
    /// <summary>Grandeur an engraved block or face adds to a room it bounds, and more per quality step (0-4).</summary>
    public const float EngraveGrandeur = 0.6f, EngraveGrandeurPerQuality = 0.35f;
    /// <summary>A statue's gem garnish (eyes or base): cut gems it takes, small and grand, and the ticks of setting them, once
    /// the carving is done.</summary>
    public const int StatueGemSmall = 2, StatueGemGrand = 4, StatueGemTicks = 300;
    /// <summary>Moving a statue or a workshop station (<see cref="Orders.Relocations"/>): the ticks of taking it down and of setting it
    /// up again, each a share of the ticks building it takes (so a move is half the labour of building it, and no stuff), never
    /// less than <see cref="MoveMinTicks"/>; before the mover's Construction.</summary>
    public const float MoveUninstallShare = 0.25f, MoveInstallShare = 0.25f;
    public const int MoveMinTicks = 20;
    /// <summary>Most tiles one belt may run (draw a longer line in pieces joined end to end, or branch it).</summary>
    public const int ConveyorMaxTiles = 1500;
    /// <summary>An output crate a belt empties is left to the belt by haulers until it is this full (per mille): past it
    /// they help clear it, so a backed-up belt never stops the workshop.</summary>
    public const int ConveyorCrateOverflow = 750;

    // ---- Folk (Agents.Folk: the population of the halls) --------------------------------------------------------

    /// <summary>Folk a hall floor cell houses (a 10x10 hall: 300).</summary>
    public const int FolkPerCell = 3;
    /// <summary>The flow field steps this often (twice a second): folk on the move walk a tile a step.</summary>
    public const int FolkStepTicks = 10;
    /// <summary>Folk (hundredths) that cross one tile's edge a step, and that crowd one tile on the road: a one-wide
    /// tunnel lets two folk a second through, a five-wide hall entrance ten.</summary>
    public const int FolkEdgeRate = 100, FolkTransitCap = 300;
    /// <summary>Folk (hundredths) stepping off the road onto the colony's land a step, while a wave arrives.</summary>
    public const int FolkSpawnPerStep = 200;
    /// <summary>Routes are re-planned at most this often while the ground they cross changes.</summary>
    public const int FolkRebuildTicks = 100;
    /// <summary>How far past the road the route map reaches (tiles), and the most tiles it maps.</summary>
    public const int FolkRouteSlack = 24, FolkMaxNodes = 250_000;
    /// <summary>Work a tick spends drawing up a route map (a tile mapped costs 3, a distance settled 1): ~1 ms, so a
    /// 20k-tile map takes a second or two and no tick stalls.</summary>
    public const int FolkPlanBudget = 1800;
    /// <summary>A hall rises a tier once every need up to it is met at least this well (smoothed) for
    /// <see cref="FolkRiseDays"/> days, and falls back when a need of its tier drops below <see cref="FolkFall"/> for
    /// <see cref="FolkFallDays"/>.</summary>
    public const float FolkRise = 0.9f, FolkFall = 0.5f;
    public const int FolkRiseDays = 2, FolkFallDays = 2;
    /// <summary>A day's arrivals: this many, plus <see cref="FolkGrowth"/> of the colony's folk (more the happier and
    /// higher-tiered they are), as many as the halls have room for.</summary>
    public const int FolkArrivalsBase = 8;
    public const float FolkGrowth = 0.15f;
    /// <summary>Share of a hall that leaves a day when it goes hungry, or when its needs are badly met.</summary>
    public const float FolkHungryLeave = 0.15f, FolkUnhappyLeave = 0.05f;
    /// <summary>A hall of at least this many folk sends the colony one of them as a colonist every
    /// <see cref="FolkRecruitDays"/> days, while a home has a free bed.</summary>
    public const int FolkPerRecruit = 40, FolkRecruitDays = 2;
    /// <summary>Market crates are stocked for this many days of a full hall.</summary>
    public const float FolkStockDays = 1.5f;

    // ---- Markets, monuments, migration (Agents.Folk) ---------------------------------------------------------
    /// <summary>A market serves the halls within this many tiles (the gap between their outlines; a level counts two).</summary>
    public const int FolkMarketReach = 40;
    /// <summary>Pilgrims a day per point of renown (an orrery's 15: 45 a day).</summary>
    public const int FolkPilgrimsPerRenown = 3;
    /// <summary>Ticks a pilgrim looks round a monument, on average (a minute of play).</summary>
    public const int FolkPilgrimStay = 1200;
    /// <summary>Share of pilgrims who stay on in the halls (while they have room).</summary>
    public const float FolkPilgrimSettle = 0.25f;
    /// <summary>Each point of renown adds this much to the daily arrivals and to the colony's draw.</summary>
    public const float FolkRenownDraw = 0.02f;
    /// <summary>With several colonies: folk move to one that draws at least this much better (a share more)...</summary>
    public const float FolkMigrateMargin = 0.15f;
    /// <summary>...up to this share of them a day (scaled by how much better it draws).</summary>
    public const float FolkMigrate = 0.06f;
    /// <summary>Folk move to a computer-run people only if one of its sites lies within this many tiles of one of their halls
    /// (and it is neither at war with them, hostile, nor bound by a border pact): word of better halls carries so far.</summary>
    public const int FolkMigrateCivReach = 100;

    // ---- Monuments (Industry.Culture, Agents.Folk: cultural sites, each a monument of rank I..V) ------------------
    /// <summary>A monument's sphere at rank I..V, in tiles from its outline (a level counts two; round). Starts wider
    /// than a market's and doubles by rank V. A site with no station built yet reaches nothing.</summary>
    public static readonly int[] MonumentReach = [48, 60, 72, 84, 96];
    /// <summary>Floor cells a site needs to rise to rank I..V (rank I: any; it is a monument once zoned).</summary>
    public static readonly int[] MonumentCells = [0, 36, 64, 100, 160];
    /// <summary>Folk living in the halls within its reach that rank I..V asks for.</summary>
    public static readonly int[] MonumentFolk = [0, 120, 300, 600, 1000];
    /// <summary>The tier the best hall within reach must have reached for rank I..V (0 Commoners .. 3 Luminaries).</summary>
    public static readonly int[] MonumentTier = [0, 1, 1, 2, 3];
    /// <summary>Its good made in all (by its stations, ever) that rank I..V asks for.</summary>
    public static readonly int[] MonumentMade = [0, 60, 250, 700, 1600];
    /// <summary>What a perk's level 1..5 costs from the site's store.</summary>
    public static readonly int[] PerkCost = [10, 30, 80, 200, 500];
    /// <summary>How much of its good a monument of rank I..V can store (its stations stop when it is full): enough for its
    /// rank's dearest perk level and a festival or two, so a store is spent, not hoarded.</summary>
    public static readonly int[] MonumentStore = [60, 120, 250, 500, 1000];
    /// <summary>Expansion needs a monument: a hall in no built monument's sphere rises no higher than this tier (Artisans)...</summary>
    public const int FolkTierOutsideSphere = 1;
    /// <summary>...and its room draws newcomers at this share of a hall's in a sphere.</summary>
    public const float FolkOutsideDraw = 0.5f;
    /// <summary>Grandeur points a tile of extra reach (<see cref="Agents.Folk.Grandeur"/>), and the most it adds.</summary>
    public const int GrandeurPerTile = 5, GrandeurReachMax = 24;
    /// <summary>The most grandeur waterfall mist gives a site.</summary>
    public const int GrandeurMistMax = 40;
    /// <summary>Culture borders: a monument's pressure on a cell is its reach less the distance, plus this a rank.</summary>
    public const int BorderRankWeight = 8;
    /// <summary>A rival's hall within your culture defects when its satisfaction is under this: a share of its folk a day.</summary>
    public const float FolkDefectSatisfaction = 0.5f, FolkDefectShare = 0.1f;
    /// <summary>A hall's progress toward a rise, per day all its needs are met (a rise takes <see cref="FolkRiseDays"/> of
    /// these; a library's tier rise gift adds its percentage to each day).</summary>
    public const int FolkRiseStep = 100;

    // ---- Gathering and festivals (Agents.Folk) ---------------------------------------------------------------------
    /// <summary>Every this many ticks, each hall in a monument's sphere sends a share of its folk to gather at the monuments...</summary>
    public const int FolkGatherTicks = 600;
    /// <summary>...this share (they walk there, look round a while like pilgrims, and go home).</summary>
    public const float FolkGatherShare = 0.01f;
    /// <summary>Folk a monument's standable floor cell holds at once (visitors beyond it wait for the next one).</summary>
    public const int FolkVisitPerCell = 2;
    /// <summary>A festival: what holding one costs from the monument's store...</summary>
    public const int FestivalCost = 40;
    /// <summary>...how long it lasts...</summary>
    public const int FestivalTicks = Day / 2;
    /// <summary>...how many times more of its sphere's folk gather...</summary>
    public const int FestivalGather = 6;
    /// <summary>...and what it adds to its sphere while it lasts: colonist mood (points) and tier rise (percent).</summary>
    public const int FestivalMood = 8, FestivalRise = 100;

    // ---- Keepers and champions ---------------------------------------------------------------------------------------
    /// <summary>A keeper (a colonist appointed to a monument) raises everything its perks give by this percentage.</summary>
    public const int KeeperBoost = 25;
    // ---- Guilds (Agents.Guilds: chartered workshops worked by folk) ----------------------------------------------

    /// <summary>Batches of goods colonists must make in a workshop before it can be chartered as a guild.</summary>
    public const int GuildProofBatches = 12;
    /// <summary>A colony's first this many charters (by room id) cost nothing to keep; each one past them costs
    /// <see cref="CharterUpkeep"/> of a guildhall's commissions a day (<see cref="Agents.Guilds"/>), paid at the day's
    /// turn. Unpaid, its crews work <see cref="GuildUnpaidFactor"/> times slower until the next day's turn. (A playtest
    /// found tools out of reach without several charters; so the first guilds stay free, and commissions keep the rest.)</summary>
    public const int GuildFreeCharters = 2, CharterUpkeep = 2;
    public const float GuildUnpaidFactor = 2f;
    /// <summary>Folk a guild machine's crew needs per size step (a size-3 loom: 18).</summary>
    public const int GuildCrewPerSize = 6;
    /// <summary>A guild batch's time against a colonist's (who also walks the inputs over: guilds win on that).</summary>
    public const float GuildWorkFactor = 1.25f;
    /// <summary>A crewed, idle guild machine looks at its crates every this many ticks.</summary>
    public const int GuildStartTicks = 10;

    // ---- Folk fields (Nature.Farms + Agents.Guilds: farm fields handed to the folk) -----------------------------

    /// <summary>Plots one folk farm hand keeps (sows and reaps): a colonist farmer tends ~25-40 tiles, but folk are
    /// many hands, not champions. A field of 60 plots takes 12 folk from the halls.</summary>
    public const int FolkFarmPlots = 5;

    // ---- Porters (Agents.Folk: folk who haul) ------------------------------------------------------------------

    /// <summary>A hall sends one porter per this many folk housed (unless the player sets its porters).</summary>
    public const int FolkPerPorter = 12;
    /// <summary>Porters out are matched to what each hall sends every this many ticks, at most <see cref="PortersPerRound"/>
    /// stepping out of a hall a round.</summary>
    public const int PorterRoundTicks = 50, PortersPerRound = 4;
    /// <summary>A porter found idle at a round goes back into its hall, and the hall sends no more for this many ticks
    /// (porters come out for loads, not to stand about).</summary>
    public const int PorterRestTicks = 300;

    /// <summary>Once the stockpiles hold this much stone, haulers leave dig stone where it falls (builds and crates that
    /// want stone still get it).</summary>
    public const int StoneStoreEnough = 400;

    // ---- Civilizations (Civs: computer-run peoples of many sites) -------------------------------------------------
    // Arrays by difficulty: Peaceful, Easy, Normal, Hard. Measured at Normal (2048 map, bench): a capital houses ~200 folk
    // by day 20, is rank II by day 30-40, III by day 60, IV by day 110-120, V past 150; a civilization founds a
    // daughter site about once a month once its capital is rank II. Measure with the bench: `-- civs [size] [days]`.

    /// <summary>Days of history run at world generation for Young, Established and Ancient (<see cref="Civs.CivHistory"/>).</summary>
    public static readonly int[] CivHistoryDays = [20, 60, 150];
    /// <summary>Work a site puts into building each day (labour points), before its size adds to it.</summary>
    public static readonly float[] CivLabour = [0.5f, 0.75f, 1f, 1.4f];
    /// <summary>A site's labour grows by one more point a day per this many folk housed.</summary>
    public const int CivLabourFolk = 300;
    /// <summary>Labour each kind of building step takes: a hall plot, a monument grown a ring, a station, a market, a new
    /// cultural site, a stretch of road, walls round a monument, a field, a workshop, a store yard.</summary>
    public const float CivHallCost = 3f, CivGrowCost = 4f, CivStationCost = 2f, CivMarketCost = 3f, CivCultureCost = 6f, CivRoadCost = 1f, CivWallCost = 2f,
        CivFieldCost = 1f, CivWorkshopCost = 2f, CivYardCost = 1f;
    /// <summary>How fast wild folk's lone sites fill against a civilization's.</summary>
    public const float CivWildGrowth = 0.5f;
    /// <summary>Ticks between a champion's rounds of its site (it walks to another of its places).</summary>
    public const int CivChampionRound = 900;
    /// <summary>How far from its heart a people's champion goes after a grazing beast on its round (tiles).</summary>
    public const int CivHuntReach = 28;

    // ---- Trade with civilizations' sites (Civs.CivTrade, Civs.Caravans) ----
    /// <summary>A raw good's worth in trade, and how many times that each tier up multiplies it.</summary>
    public const float TradeValueBase = 2f, TradeValueTier = 2f;
    /// <summary>A made good is worth at least what went into it times this (the work): a cut diamond had sold for a fifth
    /// of a rough one, regalia for less than its gems (a playtest).</summary>
    public const float TradeCraftMarkup = 1.3f;
    /// <summary>What a site asks over a good's worth.</summary>
    public const float TradeMarkup = 1.2f;
    /// <summary>Units of a raw ware a small site keeps (more with folk, less the finer the good).</summary>
    public const int TradeStockBase = 30;
    /// <summary>A site's industry gains a point for this much worth bought; its people warm this much a deal, to at most the max.</summary>
    public const float TradeIndustryPer = 40f;
    public const int TradeWarmth = 2, TradeWarmthMax = 30;
    /// <summary>Caravans: ticks a tile of the way, the shortest leg, and how long one waits at the depot for goods.</summary>
    public const float CaravanTicksPerTile = 6f;
    public const int CaravanMinTicks = 300, CaravanWait = 2400;
    /// <summary>Folk who come to a site's halls each day: this many, plus a share of those housed (by difficulty).</summary>
    public const int CivArrivalsBase = 6;
    public static readonly float[] CivGrowth = [0.03f, 0.05f, 0.07f, 0.1f];
    /// <summary>Good a built station of a civilization's monument makes a day (its people's pride scales it).</summary>
    public static readonly float[] CivMade = [1.2f, 1.6f, 2f, 2.8f];
    /// <summary>A site's industry (what supplies its halls' needs) grows this much a day, more with more halls.</summary>
    public static readonly float[] CivIndustry = [0.3f, 0.4f, 0.5f, 0.7f];
    /// <summary>Industry grows by its base once more per this many folk housed.</summary>
    public const int CivIndustryFolk = 400;
    /// <summary>Industry at which each tier's needs start being met (commoners always are), and how much more meets them fully.</summary>
    public static readonly float[] CivTierIndustry = [0f, 6f, 22f, 55f];
    public const float CivIndustryRamp = 8f;
    /// <summary>Industry that stands in for a keystone delivery at rank III and V.</summary>
    public const float CivKeystoneIndustry = 30f, CivGreatIndustry = 90f;
    /// <summary>Most sites a civilization holds, and days between its foundings.</summary>
    public static readonly int[] CivMaxSites = [3, 4, 5, 7];
    public static readonly int[] CivFoundDays = [50, 40, 32, 22];
    /// <summary>Folk a civilization's sites must hold (all told) per site it has before it founds another, and the rank one must have reached.</summary>
    public const int CivFolkPerSite = 220, CivFoundRank = 2;
    /// <summary>How far a site stays from a player's landing or land (tiles; less on small maps), from a site of its own
    /// civilization (at least; a daughter goes no further than <see cref="CivDaughterRange"/>: a people's sites stand close,
    /// a day's walk apart, joined by tunnels or highways) and from another
    /// civilization's (more if it dislikes them).</summary>
    public const int CivColonyGap = 150, CivSiteGap = 45, CivDaughterRange = 120, CivRivalGap = 85;
    /// <summary>Tiles round a colony's landing where it may always mark out rooms, whatever culture presses there (its home;
    /// a playtest colony landed inside a people's sphere and could mark out no room at all, not even a monument).</summary>
    public const int LandingClaim = 32;
    /// <summary>A site's monument sits on a plot reserved this many tiles round its centre (it grows into it rank by rank).</summary>
    public const int CivCoreRadius = 8;
    /// <summary>How deep the water stands (levels) over the bed a people of the deep (<see cref="Civs.TideRules"/>) founds a site
    /// on: deep enough that its halls stand drowned, shallow enough that the light still reaches its kelp.</summary>
    public const float TideMinDepth = 2.5f, TideMaxDepth = 16f;
    /// <summary>Opinion (-100..100) at or below which a civilization is hostile, below which wary, and at or above which friendly.</summary>
    public const int CivHostile = -40, CivWary = -10, CivFriendly = 25;

    // ---- Diplomacy (docs/design/civilizations.md, Diplomacy) --------------------------------------------------------

    /// <summary>A people's regard for a faction (what it has done by them) stays within this either way.</summary>
    public const int DiploRegardMax = 60;
    /// <summary>Regard fades a point every this many days toward its rest: 0, or <see cref="DiploPactRegard"/> under a trade pact.</summary>
    public const int DiploRegardFade = 5, DiploPactRegard = 15;
    /// <summary>A gift's regard: a point per this many marks it is worth, at most <see cref="DiploGiftMax"/> a gift.</summary>
    public const float DiploGiftPer = 8f;
    public const int DiploGiftMax = 20;
    /// <summary>Regard moved by deeds: an insult, ending a pact, refusing a pact or a tribute, paying a tribute, making a pact.</summary>
    public const int DiploInsult = 25, DiploBreak = 15, DiploRefusePact = 3, DiploRefuseTribute = 15, DiploPaidTribute = 12, DiploPactMade = 5;
    /// <summary>Days at least between a people's envoys to one colony, and the chance a day that one sets out once due.</summary>
    public const int DiploEnvoyDays = 10;
    public const float DiploEnvoyChance = 0.3f;
    /// <summary>Ticks an envoy waits at a colony for its answer (half a day).</summary>
    public const int DiploEnvoyWait = Day / 2;
    /// <summary>An envoy in person: how far out from the colony it comes onto the map (tiles), how often it wanders to
    /// another spot about the colony's heart while it waits (ticks) and how far from it (tiles), how long it has to walk
    /// back out before its people fetch it off the map anyway (ticks), and the regard lost if it dies or is taken here.</summary>
    public const int EnvoyStandoff = 24, EnvoyWanderTicks = Day / 16, EnvoyWanderReach = 5, EnvoyLeaveTicks = Day / 6, DiploEnvoyLost = 10;
    /// <summary>Marks of goods a tribute asks, and a people's gift brings.</summary>
    public const float DiploTribute = 120f, DiploGift = 80f;
    /// <summary>A trade pact's prices: what its sites ask and pay, times these.</summary>
    public const float DiploPactAsk = 0.9f, DiploPactBid = 1.1f;
    /// <summary>Tiles: a people offers a border pact to a colony (or another people) with a site this near.</summary>
    public const int DiploNear = 240;
    /// <summary>Regard a people loses when a colony declares war on it, and gains when peace is made.</summary>
    public const int DiploWar = 30, DiploPeace = 10;

    // ---- War (docs/design/combat.md, Civs.Wars) ----------------------------------------------------------------------

    /// <summary>Tiles: how far a drafted colonist (or a champion) looks for a foe, and how near one must come before a
    /// colonist who isn't drafted runs.</summary>
    public const int WarSight = 14, WarFleeRange = 8;
    /// <summary>Squads (drafted colonists sent to one spot) keep together: one more than this many tiles nearer the spot than
    /// the rearmost of them still on the way waits for it; and one with no foe in sight goes to help a squadmate fighting
    /// within <see cref="SquadAssist"/> tiles (a playtest's squad reached a champion one by one, and was struck down so).</summary>
    public const int SquadSpread = 4, SquadAssist = 24;
    /// <summary>Scouting parties (levies sent to see the land, <see cref="Agents.Scouting"/>): ticks between a party's looks at
    /// where to go; days out before it turns home; how far (exploration cells of 16 tiles) round its leader it looks for
    /// unseen ground; looks in a row without getting nearer its goal before it gives that goal up.</summary>
    public const int ScoutCheckTicks = 20, ScoutDays = 2, ScoutRange = 24, ScoutStalls = 8;
    /// <summary>Ticks a fighter chases a foe who doesn't fight back (a runner) without landing a blow before it lets runners go (for three times as long, unless one comes right up to it).</summary>
    public const int WarChaseTicks = 200;
    /// <summary>The chance a day that a people hostile to a colony declares war on it (never when peaceful).</summary>
    public const float WarDeclareChance = 0.15f;
    /// <summary>Days after a peace before the same people may declare war again, and days a war lasts before peace is talked of.</summary>
    public const int WarTruceDays = 20, WarMinDays = 3;
    /// <summary>A people's weariness of a war: points per champion of its fallen, and per day it has lasted (added to its
    /// opinion for peace). It sues for peace itself once opinion and weariness reach <see cref="WarSuesAt"/>; asked, it
    /// agrees once they are above <see cref="CivHostile"/>.</summary>
    public const int WarWeariness = 8, WarSuesAt = -20;
    public const float WarDayWeariness = 0.5f;
    /// <summary>A people winning a war is slower to stop: points off its peace score for each of the colony's colonists fallen
    /// or carried off, and for each time it sacked the colony's heart.</summary>
    public const int WarVictoryZeal = 4, WarSackZeal = 10;
    /// <summary>A people that has clearly won (its zeal, plus <see cref="WarHeartZeal"/> for each time it took the colony's
    /// heart, at least this, and over twice its own losses' weariness) dictates peace after <see cref="WarMinDays"/>: a
    /// tribute of <see cref="WarVictorTribute"/> marks from the colony's stores, its own captives back, the colony's kept for
    /// ransom, the heart given back. Without it a people raided a beaten colony to its last colonist (a playtest).</summary>
    public const int WarHeartZeal = 30, WarVictorious = 60;
    public const float WarVictorTribute = 400f;
    /// <summary>Days between a people's war bands against a colony, by difficulty (peaceful: none), and the chance a day one sets out once due.</summary>
    public static readonly int[] RaidDays = [0, 8, 5, 3];
    public const float RaidChance = 0.5f;
    /// <summary>Most champions in a war band; tiles out from the colony it comes onto the map; ticks a tile of its march.</summary>
    public const int RaidMax = 6, RaidStandoff = 48;
    /// <summary>Sites a band gathers its champions from, by difficulty (the nearest, and others no further than this many times its
    /// distance and 40 tiles more).</summary>
    public static readonly int[] RaidSites = [0, 1, 2, 3]; // by difficulty
    public const float RaidSiteSpread = 1.6f;
    public const float RaidTicksPerTile = 4f;
    /// <summary>Ticks a band raids before it falls back, and waits at the way out for stragglers; tiles round it it hunts and loots.</summary>
    public const int RaidTicks = Day / 2, RaidRetreatTicks = 1200, RaidHunt = 60;
    /// <summary>Marks of goods each raider carries off at most.</summary>
    public const float RaidLoot = 60f;

    // ---- Levies and sieges (war, layer 2) ------------------------------------------------------------------------------

    /// <summary>When the levy is called, each hall raises one levy in this many of its folk.</summary>
    public const int FolkPerLevy = 8;
    /// <summary>Levies stepping out of a hall each round (<see cref="PorterRoundTicks"/>).</summary>
    public const int LeviesPerRound = 3;
    /// <summary>A levy's health at most (folk are frail beside a colonist), its blows against a colonist's, and its chance
    /// to die when struck down.</summary>
    public const int LevyHealth = 60;
    public const float LevyBlow = 0.75f, LevyDeathChance = 0.4f;
    /// <summary>A people's weariness per levy of its fallen (a champion: <see cref="WarWeariness"/>), and per site of its sacked.</summary>
    public const int WarLevyWeariness = 2, WarSackWeariness = 20;
    /// <summary>Levies a war band takes along per champion, by difficulty; at most; and folk of the site per levy.</summary>
    public static readonly float[] RaidLevies = [0f, 1f, 1.5f, 2f];
    public const int RaidLevyMax = 10, CivFolkPerLevy = 10;
    /// <summary>A site's heart rank from which its war bands lay siege to the colony's heart instead of raiding its stores,
    /// and the fewest fighters (champions and levies) that make a host: a smaller band only raids.</summary>
    public const int SiegeRank = 2, SiegeMinBand = 4;
    /// <summary>Tiles: a site raises its levy and its defenders come out when foes come this near its heart; a monument is
    /// held while no defender stands this near it. Ticks with no foe near before a site's levy goes home.</summary>
    public const int SiegeNear = 28, LevyStandDown = 600;
    /// <summary>Ticks attackers must hold a monument (standing in it, no defender near) to sack it; days before a site can be
    /// sacked again.</summary>
    public const int SiegeHoldTicks = 600, SackRest = 10;
    /// <summary>A sack carries off this share of a site's stock (and of its monument's store), and this share of the folk
    /// in the monument's sphere flee.</summary>
    public const float SackShare = 0.5f, SackFolk = 0.15f;
    /// <summary>Marks of goods a war band carries off when it sacks a colony's heart, per member.</summary>
    public const float SackLoot = 120f;
    /// <summary>Ward (percent) of defenders standing within their own monument: its walls stand between them and the blow.</summary>
    public const int WallWard = 20;

    // ---- Sites lost and taken (war, layer 3) ---------------------------------------------------------------------------

    /// <summary>Ticks attackers must hold a heart (as for a sack, which comes on the way) for it to change hands: half a day.</summary>
    public const int TakeHoldTicks = Day / 2;
    /// <summary>Share of a taken site's folk who flee rather than live under the colony.</summary>
    public const float TakeFolk = 0.3f;
    /// <summary>A people's weariness per site of its taken.</summary>
    public const int WarTakeWeariness = 40;

    // ---- A colonist's pack (its inventory beside its gear and what it hauls in hand) --------------------------------

    /// <summary>Kg a colonist's pack holds.</summary>
    public const float PackKg = 10;
    /// <summary>Meals of food a drafted colonist packs (two days' eating), and one at work keeps (topped up as it eats at
    /// the stores).</summary>
    public const int PackMealsDrafted = 6, PackMealsWork = 2;
    /// <summary>Tiles: a hungry colonist with food packed eats it rather than walk further than this to the stores.</summary>
    public const int PackEatReach = 40;

    // ---- Ruins ---------------------------------------------------------------------------------------------------------

    /// <summary>Days a site stands with no folk or levy before it is abandoned to ruin (its champions leave).</summary>
    public const int RuinEmptyDays = 15;
    /// <summary>Share of a razed or abandoned site's roofs and walls that fall in.</summary>
    public const float RuinRoofLoss = 0.7f, RuinWallLoss = 0.5f;

    // ---- Wars between peoples ------------------------------------------------------------------------------------------

    /// <summary>A day's chance a people hostile to another (not wild folk, who never start one) goes to war with it.</summary>
    public const float FeudDeclareChance = 0.05f;
    /// <summary>A people at war with another sends a war band against its nearest site this many times less often than
    /// against a colony (<see cref="RaidDays"/>).</summary>
    public const float FeudRaidSlower = 1.5f;

    // ---- Captives (prison labour and slavery) --------------------------------------------------------------------------

    /// <summary>Ticks a colonist takes to bind a struck-down foe.</summary>
    public const int CaptureTicks = 60;
    /// <summary>Tiles a colonist at work goes to bind a struck-down foe, and a drafted one (it keeps near its post).</summary>
    public const int CaptureReach = 48, CaptureReachDrafted = 6;
    /// <summary>A captive's chance a day to escape, by its fate (prisoner, prison labourer, slave), held in a prison of its
    /// captors; times <see cref="EscapeNoPrison"/> with no prison to hold it, and <see cref="EscapeUnhappy"/> when unhappy.</summary>
    public static readonly float[] CaptiveEscape = [0.01f, 0.03f, 0.02f];
    public const float EscapeNoPrison = 4f, EscapeUnhappy = 3f;
    /// <summary>A bound captive's chance a day to slip its bonds and go home (none while a fit captor stands within
    /// <see cref="RescueGuard"/>): it lies where it was taken until escorted to its captors' prison or their site.</summary>
    public const float EscapeBound = 0.25f;
    /// <summary>Tiles from its site's heart at which a people's defender escorting a captive hands it over (held there).</summary>
    public const int EscortHome = 4;
    /// <summary>Tiles: a captive with a fighter of its own people this near, and none of its captors fit to fight within
    /// <see cref="RescueGuard"/>, is freed.</summary>
    public const int RescueReach = 2, RescueGuard = 5;
    /// <summary>Regard a people gives a colony that lets one of its folk go home (a champion counts double).</summary>
    public const int ReleaseRegard = 3;
    /// <summary>Regard a people loses for each of its folk enslaved, and its grudge a day while a colony keeps any of them
    /// as slaves (one a slave, at most <see cref="SlaveGrudgeMax"/> a day).</summary>
    public const int EnslaveRegard = 4, SlaveGrudgeMax = 3;
    /// <summary>Days a slave must serve before it may be freed into the colony.</summary>
    public const int SlaveFreeDays = 5;
    /// <summary>Marks a people asks to give back a colonist it holds, per level of its education plus one.</summary>
    public const int RansomPer = 150;

    // ---- Relics (Relics.Relics; docs/design/relics.md) ------------------------------------------------------------

    /// <summary>A monument's rank before it can make relics, and a maker's education (keepers and champions; folk never).</summary>
    public const int RelicMinRank = 2, RelicMinEducation = 1;
    /// <summary>What a commission costs from a monument's store, by its rank I..V (rank I can't).</summary>
    public static readonly int[] RelicCost = [999, 100, 200, 350, 600];
    /// <summary>Days between a monument's relics (a library's twice as long: tomes come more rarely), and the days a colony's
    /// keeper works on one.</summary>
    public const int RelicCooldownDays = 12, RelicWorkDays = 2;
    /// <summary>The chance a day that a people's monument able to make a relic (rank, store, a learned champion) makes one.</summary>
    public const float RelicCivChance = 0.02f;
    /// <summary>How much each rank over II lifts the odds of the rarer tiers (per tier: Fabled once, Legendary twice...).</summary>
    public const float RelicRankLift = 0.25f;
    /// <summary>The most mythic and legendary relics the world holds at once (past it, one made comes out a tier lower).</summary>
    public const int RelicMythicMax = 3, RelicLegendaryMax = 8;
    /// <summary>Days a colony holds a relic per trait revealed (the first after this, the second after twice...; a mythic's
    /// strange trait twice as long).</summary>
    public const int RelicRevealDays = 3;
    /// <summary>Every so many days a people's grudge against whoever holds a relic of its making deepens by its rarity tier.</summary>
    public const int RelicCovetDays = 4;
    /// <summary>Marks of a relic's worth per point of regard when it is given to a people (twice for their own, and +10).</summary>
    public const int RelicRegardPer = 40;
    /// <summary>Grandeur a relic enshrined in a monument adds, by rarity.</summary>
    public static readonly int[] RelicGrandeur = [5, 12, 25, 50];
    /// <summary>Lines a relic's story keeps (its making always stays).</summary>
    public const int RelicStoryMax = 12;
    /// <summary>The odds that a ruined sky keep holds none, one, two or three relics (Procedural.SkyKeep; laid at world
    /// generation, lying loose for whoever climbs up).</summary>
    public static readonly float[] KeepRelicOdds = [0.3f, 0.42f, 0.2f, 0.08f];
    /// <summary>The share of a keep's relics that are fabled (the rest storied; never higher).</summary>
    public const float KeepFabledChance = 0.2f;

    // ---- Injuries (Agents.Injuries, ColonistBody.cs; docs/design/injuries.md) -----------------------------------------------

    /// <summary>Pain (wound severity times its type's pain) that sends an average colonist into shock (struck down). Times
    /// its fortitude and its race's pain.</summary>
    public const float PainThreshold = 100f;
    /// <summary>Blood at or under this share faints (struck down); at none it dies.</summary>
    public const float FaintBlood = 0.4f;
    /// <summary>Blood made back a tick (share of all), times its healing, while it bleeds less than this.</summary>
    public const float BloodRegen = 0.00008f;
    /// <summary>Ticks over which an untended wound's bleeding clots away (about two thirds of it); tended, twice as fast.</summary>
    public const float ClotTicks = 600f;
    /// <summary>Severity a wound heals a tick (average healing, untended halves it, tending adds up to as much again).</summary>
    public const float HealRate = 1f / 90f;
    /// <summary>Healing asleep and lying struck down, against awake.</summary>
    public const float HealAsleep = 2f, HealDowned = 1.3f;
    /// <summary>Age (ticks) at which a wound festers or not (one hashed roll); infection and immunity race to 1000 at these
    /// rates a tick (a day untended for infection; immunity a little faster for an average body).</summary>
    public const int InfectAfter = 600;
    public const float InfectRate = 1000f / Day, ImmuneRate = 1000f / (0.9f * Day);
    /// <summary>A tended infection is re-tended after this many ticks (tending slows it by half its quality).</summary>
    public const int RetendTicks = Day / 2;
    /// <summary>A wound whose peak severity was this share of its part's health or more leaves a scar.</summary>
    public const float ScarShare = 0.4f;
    /// <summary>Severity a lost part regrows a tick (races that regrow: the kaijin), against healing.</summary>
    public const float RegrowRate = 1f / 600f;
    /// <summary>Chance a downing blow kills outright: a champion, x3 when it falls to its head or body giving out, / its
    /// resilience (a levy dies at <see cref="LevyDeathChance"/>). The rest of death is bleeding out and festering.</summary>
    public const float DeathChanceBody = 0.06f, VitalDeathMul = 3f;
    /// <summary>A downing cut or stab that strikes an artery bleeds this much more and never clots until tended.</summary>
    public const float MortalBleed = 4f, MortalChance = 0.15f;
    /// <summary>Tend ticks: this, plus this per point of untended severity (divided by its medicine speed).</summary>
    public const int TendTicks = 60, TendPerSeverity = 3;
    /// <summary>Tending one's own bleeding, against a doctor's: its quality times this.</summary>
    public const float SelfTend = 0.6f;
    /// <summary>A patient a doctor goes to: up to this far (tiles, Manhattan with levels doubled).</summary>
    public const int TendReach = 64;
    /// <summary>Cave-ins (ColonySim.Crush): what falling rock does to one it passes through: this, plus this a level it fell
    /// (counted up to the cap). A one-level slump hurts; seven levels fells a champion.</summary>
    public const int CaveInDamage = 20, CaveInPerLevel = 12, CaveInMaxLevels = 10;
    /// <summary>Falls (Colonist.Landed): levels one may drop unhurt (a step down), and the harm a level past that, landing on
    /// a leg. Two levels bruise, three break a leg, six fell; water at least this deep breaks a fall.</summary>
    public const int FallSafeLevels = 1, FallDamagePerLevel = 20;
    public const float FallWaterDepth = 1f;

    // ---- Hospitals (Agents.Hospitals, ColonistHospital.cs; docs/design/injuries.md) ------------------------------------------

    /// <summary>A colonist goes to a hospital bed with a wound at least this severe, a festering one, or blood under this.</summary>
    public const float HospitalSeverity = 4f, HospitalBlood = 0.75f;
    /// <summary>Healing in a hospital bed, against awake (sleeping at home is <see cref="HealAsleep"/>), and what each bed tier
    /// above the first adds to it.</summary>
    public const float HealHospital = 2.6f, HospitalBedTier = 0.15f;
    /// <summary>Tending in a hospital, against the same doctor's in the field; a dose of medicine from its store adds this to
    /// the quality (an assigned doctor's: <see cref="HospitalStaff"/> more).</summary>
    public const float HospitalTend = 1.2f, MedicineQuality = 0.2f, HospitalStaff = 0.05f;
    /// <summary>An assigned doctor looks again at a patient's wound tended worse than this after this many ticks.</summary>
    public const float HospitalCareTo = 0.85f;
    public const int HospitalRound = Day / 4;
    /// <summary>A new hospital's beds and medicine stock (the player changes both).</summary>
    public const int HospitalBeds = 4, HospitalMedicine = 10, HospitalMaxBeds = 64, HospitalMaxMedicine = 200;
    /// <summary>Mending rites (Agents.Rites): the alchemy an alchemist needs to work one, the ticks it takes (sped by its skill)
    /// and the experience it teaches.</summary>
    public const int RiteAlchemy = 6, RiteTicks = Day / 4;
    /// <summary>Folk (no limbs: a plain pool of health) heal a point every this many ticks on their feet, half as fast struck
    /// down (they lie a quarter day before they stand): a champion's worth of hurt is gone in about half a day.</summary>
    public const int FolkHealTicks = 24;
    public const float XpRite = 120f;

    // ---- Skills (Agents.SkillBook, ColonistSkills.cs; data/skills.json; docs/design/skills.md) ------------------------------

    /// <summary>Experience to a level: <c>SkillXpScale × L × (L+1)</c>; levels 0..<see cref="Agents.SkillBook.MaxLevel"/>.</summary>
    public const int SkillXpScale = 40;
    /// <summary>A day's practice of one skill past this much experience teaches less and less (1 / (1 + today / this)):
    /// no grinding a skill in a day.</summary>
    public const float SkillDailySoft = 300f;
    /// <summary>Work speed at skill level 0, and what each level adds (level 5 is about the old pace).</summary>
    public const float SkillSpeedBase = 0.85f, SkillSpeedPerLevel = 0.0325f;
    /// <summary>Experience: a dig or stair carved, a tree felled, a plant gathered, a field sown.</summary>
    public const float XpDig = 12f, XpChop = 15f, XpGather = 6f, XpSow = 4f;
    /// <summary>Artistry learned by cutting one engraving.</summary>
    public const float XpEngrave = 14f;
    /// <summary>Experience per work tick of building and crafting.</summary>
    public const float XpPerWorkTick = 0.05f;
    /// <summary>Experience for a blow struck or taken in a real fight, times how dangerous the foe is (0.05..2).</summary>
    public const float XpBlow = 6f, XpBlowTaken = 3f;
    /// <summary>Experience for tending: this, plus this per point of severity tended.</summary>
    public const float XpTend = 10f, XpTendSeverity = 1.5f;
    /// <summary>Experience for a conversation, a works step (interview, study, compose).</summary>
    public const float XpTalk = 3f, XpWorks = 10f;
    /// <summary>Experience for a dowsing read at a fresh spot, times 0.3..1 by how good the reading was (none where the colony read before).</summary>
    public const float XpDowse = 30f;
    /// <summary>Speech: a step of warmth (or of a sour word softened) a speaker's conversation gives per this many levels.</summary>
    public const int SpeechPerStep = 6;
    /// <summary>Bartering: a load of an agreed deal carried teaches this; the colony's best trader (on Trading work) shaves
    /// the peoples' asks and raises their bids by this a level.</summary>
    public const float XpTradeTrip = 8f, BarterPerLevel = 0.01f;
    /// <summary>Leadership: a squadmate's blow near the squad's leader (a council seat teaches by its duty: Council).</summary>
    public const float XpLead = 1f;
    /// <summary>Hit chance in a fight: this, plus this per level the striker has over the one struck (0.5..0.98).</summary>
    public const float HitBase = 0.85f, HitPerLevel = 0.01f;
    /// <summary>Damage a level of fighting skill adds.</summary>
    public const float DamagePerLevel = 0.02f;
    /// <summary>Valor a leader's level gives drafted squadmates within this many tiles of it.</summary>
    public const float LeadPerLevel = 0.01f;
    public const int LeadReach = 8;

    // ---- Swimming (Agents.Colonist, ColonistSwim.cs; docs/design/people.md, Swimming) ------------------------------------
    // What each race can do is its body in the tech tree (Industry.RaceBody): dwarves sink, aliens swim, the sea people
    // swim like fish and breathe under water.

    /// <summary>Swimming skill (0..100) a colonist needs to keep afloat in deep water; below it, it sinks and walks the bottom.</summary>
    public const int SwimFloat = 20;
    /// <summary>Water over a cell's floor (in levels) from which a walker wades, and from which it must swim (or sink).</summary>
    public const float WadeDepth = 0.2f, DeepDepth = 0.6f;
    /// <summary>Water over its floor at which a colonist on the bottom has its head under: standing, and lying struck down.</summary>
    public const float HeadDepth = 0.85f, DownedHeadDepth = 0.3f;
    /// <summary>Step time wading, and trudging the bottom (sunk).</summary>
    public const float WadeStep = 1.6f, SinkStep = 2.6f;
    /// <summary>Step time swimming at the least skill that floats, and at 100 (times the race's own swim step).</summary>
    public const float SwimStepSlow = 3f, SwimStepFast = 1.1f;
    /// <summary>How much more a path weighs a tile it would have to cross with its head under and no gills (sunk, or in a
    /// drowned tunnel): enough to walk well round a lake, not so much that a short ford is never taken.</summary>
    public const float DrownPathFactor = 12f;
    /// <summary>Breath (ticks) won back each tick in the air.</summary>
    public const int BreathRegain = 5;
    /// <summary>Out of breath under water: this much health lost every <see cref="DrownEvery"/> ticks; at none it drowns.</summary>
    public const int DrownDamage = 5, DrownEvery = 10;
    /// <summary>Breath (a share of the race's) a colonist under water keeps in hand: working or at a path's end under water,
    /// it drops what it was doing and makes for the air once it has no more than this.</summary>
    public const float SurfaceAt = 0.5f;
    /// <summary>The most of its breath a planned path may spend in one stretch with its head under (no gills); a longer
    /// stretch is no way at all for it.</summary>
    public const float BreathPlan = 0.7f;
    /// <summary>Ticks of swimming (deep water) for a tenth of a point of skill; wading counts a quarter.</summary>
    public const int SwimPracticeTicks = 20;

    // ---- Wildlife (Nature.Wildlife, Nature.Animal; docs/design/wildlife.md) ----------------------------------------------
    // The land's animals roam the whole map as groups (see Roamers below) and come into being near the colonies; water and
    // deep animals come in round people and wander off again when nobody is near. No husbandry yet.

    /// <summary>Ticks between looks at whether a colony's surroundings hold as many animals as their land carries.</summary>
    public const int AnimalSpawnInterval = 240;
    /// <summary>Groups (a herd, a pack, a lone beast) round each colonist's ground on land of richness 1 (grassland, forest).</summary>
    public const int AnimalGroupsNear = 12;
    /// <summary>The ground counted as "round" a colonist: animals farther than this from every colonist of a colony wander off
    /// for good, so everything still about is counted (or groups would pile up just outside the count).</summary>
    public const int AnimalDespawn = 130, AnimalRound = AnimalDespawn;
    /// <summary>Where newcomers appear: beyond sight, well within the round.</summary>
    public const int AnimalSpawnMin = 45, AnimalSpawnMax = 85;
    /// <summary>How far an animal strays from the place it came to (its range), wandering and grazing.</summary>
    public const int AnimalRange = 20;
    /// <summary>Days a group keeps to its range before it moves on (and others come in its place).</summary>
    public const float AnimalStayMin = 2f, AnimalStayMax = 6f;
    /// <summary>A kill by a colony's people in a 64-tile range makes new animals that much less likely there (1 / (1 + kills)); a
    /// kill wears off a day.</summary>
    public const int AnimalHuntedRange = 64;
    /// <summary>A predator hungers again this long after a meal, and is starving (ready to try a colonist alone) after this.</summary>
    public const int PredatorHungry = Day / 2, PredatorStarving = Day * 2;
    /// <summary>How far a hungry predator with no game in sight picks up the scent of some, and moves its range there.</summary>
    public const int PredatorTrack = 60;
    /// <summary>How long a hunt runs before the predator gives up, and how long a defender or brute keeps up a fight.</summary>
    public const int HuntTicks = 300, AnimalFightTicks = 260;
    /// <summary>A defender charges whoever comes within this; a brute warns at the first range and charges at the second.</summary>
    public const int DefenderCharge = 2, BruteWarn = 6, BruteCharge = 3;
    /// <summary>Ticks before the same defender or brute charges again unprovoked.</summary>
    public const int ChargeCooldown = Day / 3;
    /// <summary>The deep's and the sky's raiders' clock (the land's come by scent): first after this many days, then every 7 to 12
    /// days (times the difficulty), when some of the colony's people are down there or up there.</summary>
    public const int RavagerFirstDay = 8, RavagerGapMin = 7, RavagerGapMax = 12;
    /// <summary>Mythic ravagers (basilisks, lindworms) come only after this many days.</summary>
    public const int MythicRavagerDay = 30;
    /// <summary>A ravager gives up and leaves after this long without being slain (or once badly hurt).</summary>
    public const int RavagerTicks = Day * 3 / 4;

    // Roamers: the land's animals across the whole map, as groups that are only a place and a head count until someone is near
    // (docs/design/wildlife.md, Roaming).
    /// <summary>Ticks between a roaming group's moves (four a minute).</summary>
    public const int RoamEvery = 300;
    /// <summary>Land (tiles) that carries one roaming group at richness 1; one ravager group roams per this much land.</summary>
    public const int RoamArea = 5600, RavagerRoamArea = 90000;
    /// <summary>A roaming group's legs: from one place to the next, this many tiles; it goes this far each move (wandering, a
    /// predator's prowl, a ravager on a scent).</summary>
    public const int RoamLegMin = 30, RoamLegMax = 90, RoamStep = 8, RoamPredatorStep = 12, RoamScentStep = 28;
    /// <summary>A roaming group comes into being (out of sight) no nearer than this to anyone; once it has wandered off again it
    /// keeps away this long before it may come back.</summary>
    public const int RoamOutMin = 40, RoamRest = Day / 2;
    /// <summary>Ravagers keep this far from any colony's people and heart; predators this far from a heart (unless after game).</summary>
    public const int RavagerShy = 170, PredatorShy = 60;
    /// <summary>Wild animals at ease (and roaming groups) keep this far from anything built: a room (workshop, home, hall) or a
    /// wall, door, window, floor or roof (by 8-tile columns: this and up to 7 more). Raiders, hunters on a chase and the
    /// frightened go where they must.</summary>
    public const int WildShy = 16;
    /// <summary>How far a hungry predator group follows the herds.</summary>
    public const int PredatorFollow = 160;
    /// <summary>A roaming group grows by one now and then (a day's chance) up to its kind's largest; new groups come in out of
    /// sight while the map holds fewer than it did at first (a share of that a day).</summary>
    public const float RoamBreed = 0.1f, RoamRegrow = 0.05f;

    // Scent (a colony's draw on the ravagers): it grows each day (more with more people, and with blood: animals the colony
    // slays), and at 1 the nearest ravagers come. Small first raids, a pack that leaves once glutted or bloodied.
    /// <summary>Scent a day: a base and per person (up to the cap), times the difficulty; where it starts.</summary>
    public const float ScentBase = 0.06f, ScentPerPerson = 0.004f, ScentStart = 0.3f;
    public const int ScentPeopleCap = 25;
    /// <summary>Scent per animal slain by the colony (a large one; medium half, small a quarter).</summary>
    public const float ScentBlood = 0.04f;
    /// <summary>A drawn pack falls on the colony from this far.</summary>
    public const int ScentArrive = 75;
    /// <summary>The most a raid brings: one, and one more per this many of the colony's people and per this many days.</summary>
    public const int RaidPerPeople = 3, RaidPerDays = 10;
    /// <summary>Chance, when a colony's scent draws raiders, that the sky's swoop down on it instead.</summary>
    public const float SkySwoop = 0.12f;

    // Water animals (aquatic kinds live in the water, semiaquatic ones by it).
    /// <summary>At most this many groups of aquatic animals round a colonist, however much water there is.</summary>
    public const int AquaGroupsNear = 8;
    /// <summary>Water (columns of sea, lake or river round a colonist) that carries one group of aquatic animals.</summary>
    public const int AquaTilesPerGroup = 500;
    /// <summary>Water an aquatic animal needs over the floor to swim, by size (levels; a kind's data may ask more).</summary>
    public const float SwimDepthSmall = 0.6f, SwimDepthMedium = 1f, SwimDepthLarge = 1.8f;
    /// <summary>An aquatic animal in less water than this over the floor is stranded: it flops for the water.</summary>
    public const float StrandDepth = 0.3f;
    /// <summary>A stranded aquatic animal dies after this long out of the water (it loses its health evenly).</summary>
    public const int StrandTicks = Day / 3;
    /// <summary>How much slower a stranded animal flops than it swims (a step's time, times its pace).</summary>
    public const float FlopSlow = 12f;
    /// <summary>How far a semiaquatic animal looks for water to run into when frightened.</summary>
    public const int WaterRefuge = 8;

    // The other layers' animals (docs/design/wildlife.md, realms).
    /// <summary>Under this many solid cells in the <see cref="DeepLook"/> levels overhead a cell is the deep (a roof is not).</summary>
    public const int DeepRock = 10, DeepLook = 24;
    /// <summary>Levels over the bedrock that are the abyss in a world without cavern layers.</summary>
    public const int AbyssLevels = 12;
    /// <summary>Open air this many levels under the islands' height still counts as the sky (between islands).</summary>
    public const int SkyAirBelow = 6;
    /// <summary>Groups each layer carries round someone in it.</summary>
    public const int CaveGroupsNear = 4, AbyssGroupsNear = 3, SkyGroupsNear = 4;
    /// <summary>Levels up or down a layer's animals are counted and come in round someone.</summary>
    public const int RealmRoundUp = 24;
    /// <summary>Chance a raid comes for the colony's people down in the abyss, in the caverns or up in the sky (when some are there)
    /// instead of over the land.</summary>
    public const float AbyssRaidChance = 0.6f, CaveRaidChance = 0.4f, SkyRaidChance = 0.4f;
    /// <summary>A flier's moves through the air: across a cell and straight up or down (times its pace).</summary>
    public const float FlyFlat = 0.8f, FlyVertical = 1.2f;

    // ---- Works: tomes, art and songs of the chronicle (Lore.Works; docs/design/culture.md) -------------------------

    /// <summary>How near (tiles, a level counting two) a colonist must be to remember a minor and a notable moment it did
    /// not take part in; a great one every colonist of the colony remembers, as does one with no place.</summary>
    public const int WitnessMinor = 24, WitnessNotable = 48;
    /// <summary>Ticks a historian spends taking down a witness's account (or reading a tome), and the tiles it may stand
    /// off from a witness to do it.</summary>
    public const int InterviewTicks = 240, InterviewReach = 3;
    /// <summary>Times a historian walks after a witness who moved off before it gives up.</summary>
    public const int InterviewChases = 3;
    /// <summary>A library's note: points a tome of a minor, notable and great moment is worth (a foreign one counts as minor).</summary>
    public static readonly int[] NotePoints = [1, 3, 9];
    /// <summary>The note a library needs to be Known, Noted, Renowned and Famed.</summary>
    public static readonly int[] NoteMarks = [6, 20, 50, 120];
    /// <summary>The chance a day that a scholar comes to a library, by its standing (Unknown: none).</summary>
    public static readonly float[] ScholarChance = [0f, 0.2f, 0.35f, 0.5f, 0.7f];
    /// <summary>Days a visiting scholar stays at a library before it leaves its people's chronicle behind.</summary>
    public const int ScholarStayDays = 2;
    /// <summary>The most scholars visiting a library at once.</summary>
    public const int ScholarsMax = 3;
    /// <summary>Tiles round a site a foreign chronicle reveals on the map.</summary>
    public const int ScholarReveal = 40;
    /// <summary>Grandeur an artwork of a minor, notable and great moment adds to the gallery that shows it.</summary>
    public static readonly int[] ArtGrandeur = [2, 4, 8];
    /// <summary>Mood a festival gives per song in its hall's repertoire, and the most songs can add.</summary>
    public const int SongFestivalMood = 1, SongFestivalMoodMax = 4;

    // ---- Epithets (docs/design/culture.md, Epithets: high on purpose, two or three in a colony of a dozen) ----
    /// <summary>Health lost to blows over a life (a colonist has 100) that makes the Ironclad, once it stands again.</summary>
    public const int IroncladWounds = 800;
    /// <summary>Times struck down and risen that make the Thrice-Fallen and the Deathless.</summary>
    public const int FallsThrice = 3, FallsDeathless = 6;
    /// <summary>Foes struck down that make the Slayer.</summary>
    public const int SlayerFelled = 12;
    /// <summary>How well a colonist must have thought of one slain (opinion) to be its avenger.</summary>
    public const int AvengerFriendship = 20;
    /// <summary>Tomes set down that make the Chronicler; songs made that make the Golden Voice.</summary>
    public const int ChroniclerTomes = 8, GoldenVoiceSongs = 4;

    // ---- Ways: customs (Lore.Ways; docs/design/culture.md, Ways) ----

    /// <summary>Notable moments of a colony's history that give it another voice (each great one gives one).</summary>
    public const int WayNotablePerVoice = 4;
    /// <summary>Deeds that make a colony take up a way by itself (its lean, either way).</summary>
    public const int WayDrift = 8;
    /// <summary>What each way a people shares with a colony adds to its opinion, and each it holds opposed takes away.</summary>
    public const int WayShared = 4, WayOpposed = 4;
    /// <summary>A forsaken way: days the colony is sore about it, and the mood it costs.</summary>
    public const int WaySoreDays = 3;
    public const float WaySoreMood = 0.08f;
    /// <summary>A way's holiday: mood on the day.</summary>
    public const float HolidayMood = 0.06f;
    /// <summary>Grief over a champion's death: days (fewer if the colony burns its dead, more if it entombs them), and mood.</summary>
    public const int GriefDays = 2, GriefDaysBurn = 0, GriefDaysEntomb = 4;
    public const float GriefMood = 0.05f;
    /// <summary>Entombing the dead: mood for each champion whose death is set down in a tome, and the most.</summary>
    public const float AncestorMood = 0.01f, AncestorMoodMax = 0.05f;
    /// <summary>Open gates: settlers and visiting scholars, as shares of the usual. Closed gates: settlers, and mood.</summary>
    public const float OpenSettlers = 1.5f, OpenScholars = 1.5f, ClosedSettlers = 0.5f, ClosedMood = 0.03f;
    /// <summary>Feast and fast days: how fast colonists get hungry, and mood. A season with this many days of food leans a colony toward feasting.</summary>
    public const float FeastEat = 1.25f, FeastMood = 0.04f, FastEat = 0.8f, FastMood = 0.02f, FeastFoodDays = 20f;
    /// <summary>Oaths: what the sworn side gains (work or blows) and what the other costs.</summary>
    public const float OathBoost = 0.1f, OathCost = 0.08f;
    /// <summary>Wealth: keeping the hoard bargains harder (both prices) and gifts count for less; giving freely warms the peoples more with gifts and trade, and bargains softer.</summary>
    public const float HoardBargain = 0.08f, HoardGifts = 0.5f, GiveGifts = 1.5f, GiveTrade = 2f, GiveBargain = 0.05f;
    /// <summary>Memory: the time a work in the colony's favoured form takes, and in the other; interviews under the spoken word.</summary>
    public const float WordFast = 0.7f, WordSlow = 1.25f, SpokenInterview = 0.5f;

    // ---- The council (Lore.Council: five seats held by champions, a petition each in their life) ----------------------

    /// <summary>What each seat gives while held (times <see cref="PetitionBoost"/> once its holder's petition is granted):
    /// the Steward champions' work, the Warden their blows, the Loremaster the pace of works and interviews, the Envoy every
    /// people's opinion, the Hearthkeeper the folk coming to the halls.</summary>
    public const float StewardWork = 0.05f, WardenStrike = 0.05f, LoremasterLore = 0.15f, EnvoyOpinion = 5f, HearthFolk = 0.1f;
    /// <summary>A granted petition makes its councillor's gift this many times as strong, for good.</summary>
    public const float PetitionBoost = 2f;
    /// <summary>Days in a seat before its holder petitions the council.</summary>
    public const int PetitionDelayDays = 2;
    /// <summary>What petitions ask: more tomes, foes struck down, folk in the halls (at least 100), a people's opinion raised by (and capped at).</summary>
    public const int PetitionTomes = 2, PetitionFelled = 5, PetitionFolk = 60, PetitionOpinion = 20, PetitionOpinionMax = 60;
    /// <summary>A holder's effectiveness in their seat: this untried, the ceiling at legendary in the seat's skills (the
    /// first counting double); times <see cref="PetitionBoost"/> once honoured. Gifts and duties scale with it.</summary>
    public const float SeatFloor = 0.5f, SeatCeil = 2f;
    /// <summary>The Steward's ledger: days of tallies kept at most; days a Steward shows (this, plus the rest of
    /// <see cref="LedgerKeep"/> by their skill); a tally's lesson per good that moved since the last, and at most.</summary>
    public const int LedgerKeep = 30, LedgerShownMin = 5;
    public const float XpLedgerGood = 0.5f, XpLedgerMax = 25f;
    /// <summary>The Warden's muster: checked this often (ticks); a war band within this many hours (times the Warden's
    /// effectiveness) of the colony is mustered against; what a muster teaches.</summary>
    public const int MusterCheck = Day / 48;
    public const float MusterLeadHours = 3f, XpMuster = 40f;
    /// <summary>The Envoy's haggling: the chance (this, plus this at legendary skill), the share of a tribute taken off
    /// (this times effectiveness, at most <see cref="HaggleCutMax"/>); a failed haggle chills the people by this; what a
    /// haggle, and an envoy answered or a pact made, teaches.</summary>
    public const float HaggleChance = 0.35f, HaggleChanceSkill = 0.5f, HaggleCut = 0.25f, HaggleCutMax = 0.6f, XpHaggle = 25f, XpTreat = 15f;
    public const int DiploHaggleFail = 6;
    /// <summary>The Loremaster: a commissioned work set down teaches this.</summary>
    public const float XpCommission = 40f;
    /// <summary>The Hearthkeeper: a band of newcomers welcomed, or turned away at the folk limit, teaches this.</summary>
    public const float XpWelcome = 12f;

    // ---- The council grows with the colony (Lore.Council gates; data/council.json "opens") ---------------------------

    /// <summary>The late seats' gifts: the Guildmaster's guild batches faster, the Marshal's levies strike harder, the
    /// Sovereign's every other seat's gift (all times effectiveness).</summary>
    public const float GuildmasterWork = 0.1f, MarshalLevy = 0.15f, SovereignSeats = 0.2f;
    /// <summary>The Guildmaster's charters beyond any monument's sphere: this many, and this many more at legendary.</summary>
    public const int GuildmasterCharters = 2, GuildmasterChartersMax = 6;
    /// <summary>The Marshal's call to arms teaches this (once a call).</summary>
    public const float XpCallToArms = 30f;
    /// <summary>The Sovereign's decree: noble spheres widen by this many tiles (times effectiveness).</summary>
    public const int SovereignReach = 8;

    // ---- Courts (Lore.Courts: the rooms councillors and nobles hold court in) ----------------------------------------

    /// <summary>A councillor without a court of at least <see cref="CourtSeatGrandeur"/> grandeur holds their seat at this
    /// share of their effectiveness (and its duty stays locked).</summary>
    public const float CourtlessSeat = 0.5f;
    public const int CourtSeatGrandeur = 25;
    /// <summary>Furnishing tiers a court may ask for (each piece the tier of its slot, capped by the slot's tiers).</summary>
    public const int CourtFurnishMax = 4;
    /// <summary>Grandeur a furnishing piece adds per tier (the throne twice).</summary>
    public const int CourtPieceGrandeur = 3;
    /// <summary>Treasure a court's crates may hold for show, at most.</summary>
    public const int CourtTreasureMax = 120;
    /// <summary>Grandeur a statue standing in a court adds: small, grand; more for metal and gem, a gem garnish, its quality.</summary>
    public const int StatueGrandeurSmall = 8, StatueGrandeurGrand = 20, StatueGrandeurMetal = 6, StatueGrandeurGem = 15, StatueGrandeurGarnish = 10;

    // ---- Nobility (Lore.Nobility: titles in five tiers, a pyramid) ------------------------------------------------------

    /// <summary>Tier-1 titles: one per this many grown champions, plus one per this many folk.</summary>
    public const int NobleColonistsPer = 6, NobleFolkPer = 200;
    /// <summary>A title may rise a tier while its tier holds this many held titles for each of the tier above (counting the new one).</summary>
    public const int NoblePromoteNeed = 3;
    /// <summary>The grandeur a noble's court needs at each tier for their sphere to reach at all.</summary>
    public static readonly int[] NobleGrandeur = [40, 90, 160, 260, 400];
    /// <summary>Monuments' and courts' grandeur is assessed again this often (an hour; a multiple of Courts.Interval): laid
    /// floors and raised walls count within the hour. Only at the day's turn before, so a new floor seemed to add nothing.</summary>
    public const int GrandeurAssessTicks = 200;
    /// <summary>The fixture tier (1 humble, 2 comfortable, 3 fine) a noble of each tier expects of their home, whatever their
    /// learning (Housing.NobleWants).</summary>
    public static readonly int[] NobleHomeTier = [2, 3, 3, 3, 3];
    /// <summary>From this tier up a noble wants a home of their own: lodgers who aren't family cost them (NobleLodgersFactor).</summary>
    public const int NoblePrivateHomeTier = 2;
    /// <summary>The floor (cells) a noble's home should have at each tier; less is cramped (NobleCrampedFactor).</summary>
    public static readonly int[] NobleHomeCells = [0, 12, 20, 30, 42];
    /// <summary>What a noble's home counts for with lodgers under their roof, and when cramped.</summary>
    public const float NobleLodgersFactor = 0.5f, NobleCrampedFactor = 0.7f;
    /// <summary>A noble's sphere at each tier (tiles from the court's outline, levels counting two), widened a tile for every
    /// <see cref="GrandeurPerTile"/> grandeur over its tier's need, up to <see cref="GrandeurReachMax"/>.</summary>
    public static readonly int[] NobleReach = [20, 28, 38, 50, 64];
    /// <summary>What a noble's sphere gives at each tier (before the holder's skill): colonist mood, work speed %, hall
    /// tier rise %, folk leaving −%, and their favour (a gift of their best field) at the work-speed scale.</summary>
    public static readonly int[] NobleMood = [2, 3, 5, 7, 10], NobleWork = [3, 5, 8, 12, 16], NobleRise = [10, 15, 25, 40, 60], NobleLeaving = [5, 8, 12, 16, 20];
    /// <summary>How much of a tier's gifts a noble gives: this untried, up to this at legendary leadership and speech.</summary>
    public const float NobleFloor = 0.75f, NobleCeil = 1.5f;
    /// <summary>Holding court in their court (a sitting) teaches a noble or councillor leadership: this much, once a day at most.</summary>
    public const float XpHoldCourt = 8f;

    // ---- Callings (Agents.Callings: what a champion has become by the work they have done; data/callings.json) ---------

    /// <summary>The experience in a field (summed over its skills) a champion needs before it can be their calling (a skill
    /// at level 2 is 240): below it they are a labourer.</summary>
    public const float CallingFloorXp = 200f;
    /// <summary>How much more the calling a champion holds counts against another (so callings do not flicker).</summary>
    public const float CallingStick = 0.25f;
    /// <summary>The share of a colony's champions one calling may hold (the strongest claims first; the rest take their next best).</summary>
    public const float CallingShare = 0.35f;
    /// <summary>A calling may always hold this many, however small the colony.</summary>
    public const int CallingMin = 2;

    // ---- Clothes (Agents.Dress: what a champion has on, worn away and mended from the colony's clothes) --------------

    /// <summary>How much of a full set of clothes wears away each day (the starting clothes go garment by garment over some
    /// six weeks, long enough for a colony to start weaving).</summary>
    public const float ClothesWear = 0.02f;
    /// <summary>How much is mended each day the colony's dress need is fully met (so a clothed colony dresses back up).</summary>
    public const float ClothesMend = 0.05f;

    // ---- Faith (Lore.Faith: one pantheon, believers, temples dedicated to gods, sacrifices, hidden boons) --------------

    /// <summary>Gods in a world's pantheon (of the eight domains).</summary>
    public const int PantheonMin = 6, PantheonMax = 8;
    /// <summary>A newcomer's faith: the chance it holds the colony's favoured god, else one it already knows; the rest
    /// bring a god of the whole pantheon (perhaps one the colony never heard of).</summary>
    public const float NewcomerFavoured = 0.55f, NewcomerKnown = 0.25f;
    /// <summary>Devotion a colonist starts with, drifts toward untended (no temple of their god reaches their home), and
    /// starts again from on converting; at most 100.</summary>
    public const int DevotionStart = 40, DevotionRest = 30, DevotionConvert = 15;
    /// <summary>A temple's daily pull on the colonists whose homes lie in its sphere, by rank I..V (its god's believers
    /// grow devout, the others waver and at no devotion left convert); and grandeur adds one a this many.</summary>
    public static readonly int[] TemplePull = [3, 4, 6, 8, 11];
    public const int GrandeurPerPull = 40;
    /// <summary>One colonist in this many holds out: a temple of another god pulls on them a third as hard.</summary>
    public const int HoldoutOneIn = 6;
    /// <summary>Sacrifices: units of its god's offering a dedicated temple asks its crates to hold, and burns a day; the
    /// offerings each unit adds to its store.</summary>
    public const int SacrificeStock = 6, SacrificePerDay = 3, SacrificeOfferings = 2;
    /// <summary>A god's favour with a colony: at most, and lost a day.</summary>
    public const int FavourMax = 100, FavourDecay = 4;
    /// <summary>Worship counts toward a god's boon from this share of the colony's devotion (0) to this one (1).</summary>
    public const float WorshipFrom = 0.3f, WorshipFull = 0.7f;
    /// <summary>A boon (0..1) is this much worship plus this much favour (each 0..1): either alone gives a little over
    /// half, both the whole.</summary>
    public const float BoonWorship = 0.55f, BoonFavour = 0.55f;
    /// <summary>An omen is told when a boon reaches this (percent), and its fading when it drops below that.</summary>
    public const int OmenAt = 50, OmenFades = 25;
    /// <summary>What a full boon gives (hidden from the player): the forge champions' work, the harvest land crops'
    /// growth, the sea water crops' growth, war champions' blows, lore the pace of works and interviews, the hearth
    /// colonists' mood, fortune the odds of a rarer relic, death the chance a struck-down champion lives.</summary>
    public const float ForgeBoon = 0.15f, HarvestBoon = 0.3f, SeaBoon = 0.3f, WarBoon = 0.15f, LoreBoon = 0.25f,
        HearthBoon = 0.06f, FortuneBoon = 1f, DeathBoon = 0.5f;
    /// <summary>A people thinks this much better of a colony whose favoured god is its own.</summary>
    public const int SharedGodWarmth = 10;
    /// <summary>A god that wants folk (the god of death): days after the last answer before it asks again, and days the
    /// colony has to answer (unanswered is refused); how many folk it asks for, rising each time it is given.</summary>
    public const int FolkDemandEveryDays = 6, FolkDemandWaitDays = 3;
    public static readonly int[] FolkDemand = [3, 5, 8, 13, 20, 30];
    /// <summary>Given its folk, the god's favour is full and does not fade for this many days.</summary>
    public const int FolkSatedDays = 10;
    /// <summary>After folk are given: the mood lost a day by champions who hold another god (dread), for this many days.</summary>
    public const float FolkDread = 0.08f;
    public const int FolkDreadDays = 2;
    /// <summary>After folk are given, for this many days: peoples who hold another god first think this much worse of
    /// the colony, and a people who holds that god this much better.</summary>
    public const int FolkScorn = 8, FolkScornDays = 20;

    // ---- The inn: the mead hall's revelry, performers, instruments and visitors (Lore.Inn; docs/design/culture.md, The Inn) ----
    /// <summary>A champion performs if its gift (0..100, rolled from its id) is at least this: about three in five do.</summary>
    public const int PerformerGift = 40;
    /// <summary>A performer's skill (0..100): this share (%) of its gift, plus this a level of its art's skill (Inn.Skill).</summary>
    public const int PerformGiftShare = 40, PerformPerLevel = 3;
    /// <summary>A show's lesson: XpShow before a full house of this many (champions revelling and travellers), less
    /// before fewer (a tenth to an empty hall); the hall's keeper learns hospitality by XpHostShow a full house.</summary>
    public const int ShowFullHouse = 4;
    public const float XpShow = 12f, XpHostShow = 4f;
    /// <summary>Hospitality: a traveller fed at the keeper's hall teaches it this; travellers enjoy their stay this much more a level.</summary>
    public const float XpHost = 8f;
    public const int HostPerLevel = 1;
    /// <summary>The most champions performing at one mead hall at once (the rest come to watch).</summary>
    public const int InnStage = 2;
    /// <summary>Revelry a show adds (a hall holds 0..100): this much, plus a point for every so much skill.</summary>
    public const int ShowRevelry = 1, ShowRevelrySkill = 20;
    /// <summary>Revelry a day from each kind of instrument kept in the hall's crates, and from each visiting bard.</summary>
    public const int InstrumentRevelry = 3, BardRevelry = 8;
    /// <summary>The share of a hall's revelry lost each day.</summary>
    public const float RevelryDecay = 0.3f;
    /// <summary>Mood a hall at full revelry gives the champions living in its sphere (the best hall in reach counts).</summary>
    public const float RevelryMood = 0.06f;
    /// <summary>Revelry a festival at a mead hall adds: this much, and this much more for each kind of instrument it keeps.</summary>
    public const int FestivalRevelry = 30, InstrumentFestivalRevelry = 10;
    /// <summary>The chance a day a traveller comes to an open inn: this, plus this much at full revelry, plus this a rank.</summary>
    public const float InnVisitBase = 0.12f, InnVisitRevelry = 0.3f, InnVisitRank = 0.03f;
    /// <summary>The most travellers at one inn at once: this, plus one every two ranks.</summary>
    public const int InnVisitorsMax = 2;
    /// <summary>Days a traveller means to stay: this, and up to this many more.</summary>
    public const int VisitorStayDays = 2, VisitorStayMore = 3;
    /// <summary>What a traveller eats and drinks a day from the hall's store (its good, feasts).</summary>
    public const int VisitorFeasts = 3;
    /// <summary>A traveller enjoying the inn less than this (after its first day) leaves early, with what it knew.</summary>
    public const int VisitorBored = 15;
    /// <summary>A wanderer enjoying the inn this much (and friendly) stays for good when it leaves, if a bed is free.</summary>
    public const int WandererJoins = 70;
    /// <summary>Tiles round a place a traveller tells of that it reveals on the map.</summary>
    public const int InnReveal = 32;
    /// <summary>How much a traveller enjoys being asked of its people's past by a historian (a share of 100).</summary>
    public const int InnAskedEnjoyment = 6;
}
