# Combat

Health, gear, drafting and squads, fighting, and war with the computer-run peoples (`civilizations.md`).

- **Health (`Agents/ColonistBody.cs`, `Injuries.cs`; full design in `injuries.md`):** health is derived from the body:
  100 x its condition (the worst of pain, blood, the head and body's hit points, breath). A blow (`Colonist.TakeHit`,
  naming what struck it and its kind of harm: cut, stab, blunt, bite, burn, frost, times the race's harm) lands on a
  part (head, body, arms, legs, eyes, ears) as a wound that bleeds, hurts, heals, may fester, and can take a limb or an
  eye. At 0 it is struck down (`Downed`: lies where it fell, stands at 25); a blow that fells may kill (`DeathChanceBody`
  6%, x3 when head or body gave out, less for the resilient; a hashed roll), may cut an artery, and the fallen may
  bleed out or die of a festering wound unless a doctor tends them (work type Medicine). `ColonySim.QueueDeath` ->
  `Bury` after the colonists' tick: load and gear dropped, spouse unlinked, `Deaths`. Departing colonists leave their
  gear. Each blow, fall and foe felled is counted (`Wounds`, `Falls`, `Felled`) toward epithets (`culture.md`, section
  2: the Ironclad, the Thrice-Fallen, the Slayer, Kinslayer, the Avenger...). Skill decides who lands blows and how
  hard (`skills.md`: fighting, archery, leadership).
- **Gear (`Combat.Gear`) is catalog data** (`gear`: weapon / body / shield, with damage, cooldown, reach, cleave,
  pierce, hands, protect, block): spear (reach 2, pierce), bow (reach 9, needs `Gear.LineOfSight`: solids and thin walls
  block), war axe (two-handed, cleaves 3: crowds), sword (fast, takes a shield); padded jerkin 1, plate 4, power
  armour 7; wooden shield 25%, iron 40%. Bare hands: 4 dmg / 20 ticks. A two-handed weapon drops the shield, and so does losing an arm; each weapon names its kind of wound (`wound`: spear and bow stab, axe and sword cut). Blows are
  `Gear.Resolve`: a shield blocks `block`% outright, else damage minus body armour's `protect` (less the weapon's
  `pierce`); a fully soaked blow still chips 1 a quarter of the time. Rolls hash (tick, attacker, target).
  Worn gear shows on the colonist (`GearLooks`, `rendering.md`): a model per item, a plain tinted shape for items
  without one; new gear needs only a case there.
- **Drafting** (commands `SetDrafted` (id or -1: all grown), `SquadMove` (a formation round the spot)): drafted
  colonists drop work, fetch the best usable gear lying about (`TryEquip`, task `Equip`, one slot at a time) and march
  to their `Rally` (task `Rally`); they pack two days' food (the same task; before marching when sent far: people.md,
  Its pack), eat from it where they stand when hungry (from the stores only when it is empty and they are famished), and
  never collapse from tiredness. **Squads keep together** (`WaitsForSquad`): marching, one more than `SquadSpread` (4)
  tiles nearer the spot than the rearmost of the colony's drafted sent within a formation's spread of it (not stuck)
  waits ("waiting for the squad"), so a squad arrives as one (a playtest's reached a champion one by one and fell so).
  Stood down, they go back to
  work keeping their gear. `Colonist.AdvanceMove` is the shared walking step (normal tasks and marching). Every combat
  field is in `SnapSaveCombat`/`Settle` (snapshot 31 dropped the old nest order and strike timers; older saves skip them).
- **War halls** (a monument kind, people.md): valour (`Folk.GroundGift` where the striker stands: its blows harder) and
  ward (where the struck stands: blows softer, at most 90%) work on every blow; their champions perk adds a daily
  chance that a wandering champion joins (a learned colonist in a sword and plate).
- **Relics** (`relics.md`, `ColonistRelics.cs`): a weapon, armour or shield relic fights as its base gear and more
  (flame, frost, storm, thirst, echo, ward, phantom, undying...), and its traits hook into the blow (`Strike`,
  `TakeHit(doom)`, `RelicBlow`); a bearer struck down drops what they bear, and second dawn / sanctuary keep the felled
  from dying.

## Fighting (`ColonistCombat`: `Fighting`, `Strike`, `Fleeing`)

Colonists fight colonists of factions at war with theirs (`Wars.AtWar`; nothing below runs while no war is fought).
- **Drafted** (a player's, and every civilization's champion): every 10 ticks it looks for the nearest foe within
  `WarSight` (14) it can get at (same walkable component, or in a ranged weapon's line of fire) and turns on one clearly
  nearer than the one it has. It closes in (`Chase`) and strikes when within its weapon's reach with a clear line
  (`Gear.LineOfSight`), once per weapon cooldown; a cleaving weapon hits more foes within reach. A foe who doesn't fight
  (not drafted: a runner) counts only within `WarFleeRange` + 2, and after `WarChaseTicks` chasing one without a blow it
  lets runners be (unless one comes right up) for three times as long: nobody crosses the map after someone running at
  the same pace. A colony's drafted with no foe in sight goes to the side of a squadmate fighting within `SquadAssist`
  (24) (`SquadmatesFoe`). Nobody strikes a child. Champions holding a colony's heart (an outpost) take on only fighters
  and whoever walks into the heart (`HeldHeart`): five holders had hunted a colony down a worker a day. With no foe it
  goes back to its orders (rally, gear).
- **Spreading out** (`Combat.Melee`, `Colonist.CloseIn`; the user's report, 2026-12-22: "combatants are still bunching up
  on the same tile to fight"): within its weapon's reach + `Melee.Near` (4) of its foe, a fighter in close combat (any
  weapon but a bow) claims a cell of its own round the foe (`Melee.Pick`): within reach, with a clear line, standable and
  in its walkable component, that no other fighter (colonist, levy, champion or beast, either side) stands on, is
  stepping onto or has claimed. Of those it takes where it stands if free, else the one it already holds, else the
  nearest; a spear prefers the ring two tiles off (it strikes over the front rank). So a crowd on one foe spreads round
  it and flanks it, up to eight on a sword's ring. With no free cell in reach it waits a ring or two out ("waiting for
  room to strike", `WaitingForRoom`) and steps in when one frees. It strikes only from its own cell. Picked again when
  the foe changes or moves off it, and every ten ticks. Claims are fighters' own fields (`_slot`, `Animal.Slot`), caches
  cleared by `Settle`: fighters pick one after another in the colonists' (then the animals') fixed order, so it is
  deterministic. Beasts do the same round what they attack or hunt (`Wildlife.MeleeSlot`; fliers and swimmers close in
  as before), so a pack surrounds its quarry rather than piling onto one tile.
- **Not drafted:** every 10 ticks it looks for a drafted foe within `WarFleeRange` (8); if one comes it drops its work
  and runs to the spot (of eight, 14 or 8 tiles off, it can walk to) furthest from it, again on arrival while a foe is
  within 12, and goes back to its life once none is.
- Blows: `Gear.Resolve` (shields, armour, pierce) after valour and ward; a downing blow's rare death counts in the war's
  tally (`Wars.Fallen`). Saved: foe, next blow, last blow, when it took on its foe, until when it lets runners be, where
  it runs to (snapshot 32). The view tags a foe's name red (`ColonistView.Viewer`).

## War with the peoples (`Civs.Wars`)

- **Declared** by a colony (Peoples window: War; regard −`DiploWar`) on any civilization (wild folk have no champions to
  fight), or by a civilization hostile to a colony: a `WarDeclareChance` roll a day, never at Peaceful, not within
  `WarTruceDays` of their last peace. At war: pacts end, no trade (`CivTrade.Refuses`), no envoys, no new pacts.
- **Peace:** a people's peace score is its opinion of the colony + `WarWeariness` per champion of its fallen +
  `WarDayWeariness` a day of war, less its zeal while winning (`WarVictoryZeal` 4 per colonist of the colony's fallen or
  carried off, `WarSackZeal` 10 per sack of the colony's heart: a people that took four colonists and lost nobody no longer
  makes peace on the spot and hands them all back, a playtest). Asked (Offer peace, from `WarMinDays`), it agrees once the score is above
  `CivHostile`; it sues for peace itself at `WarSuesAt`. Peace halves its grudge, adds `DiploPeace` regard, sends its
  raiders home, and starts a truce.
- **A victor's peace** (`Wars.Victorious`, `VictorsPeace`): a people that has clearly won (`WarVictoryZeal` per colonist
  fallen, `WarSackZeal` per sack, `WarHeartZeal` 30 per heart taken: at least `WarVictorious` 60 and over twice its own
  losses' weariness) dictates peace after `WarMinDays`: a tribute of up to `WarVictorTribute` (400) marks from the
  colony's stores (what it has most worth of, never more than half of any), its own captives back, the colony's it holds
  kept for ransom, the heart given back. Without it a people raided a beaten colony to its last colonist (a playtest).
- **Champions' arms** (`CivRules.Arm`, daily): by their site's rank, given (`Colonist.Kit`, nothing dropped): spear and
  padded jerkin at I; sword and wooden shield from II (a bow for one in four); plate and iron shield from III; a war axe
  for one in three from IV. Their fallen drop it all: spoils.
- **War bands** (`WarBand`): every `RaidDays` (by difficulty: none at Peaceful, 8, 5, 3) a `RaidChance` roll sends one
  (one at a time per colony) from its sites nearest the colony with champions standing (up to `RaidSites` by
  difficulty: 1, 2, 3; none much further than the nearest; each keeps one home, and every raider remembers its own site,
  `Raider.Home`, snapshot 39), at most
  `RaidMax`. They leave the map (`ColonySim.Withdraw`, gear kept on the band's record; the site doesn't replace them),
  march the straight distance x `RaidTicksPerTile`, and come onto the map `RaidStandoff` (48) tiles out on their site's
  side, at a standing cell the colony can be walked to from (`Entry`; nearer if none; home again if none at all). On the
  map they are drafted colonists of the civilization making for the colony's arrival spot: each not fighting heads for
  the colony's nearest drafted fighter within `RaidHunt`, else its nearest stockpiled good, taking armfuls (`RaidLoot`
  marks each at most). Shut out (a shut gate, a barred door or a raised drawbridge between them and the colony: `Gates.BarrierFor`, the
  raider in another connected piece than its aim), it goes to the barrier and batters it, `GateBlow` a turn, until it
  breaks (see world.md: doors and gates; a sliding drawbridge drawn back leaves nothing to batter, so they look for another way); with no way in at all it comes in outside a shut gate (`Gates.Outside`). It falls back to its entry when half are down, when laden, or after `RaidTicks` (half a day), and
  leaves once those standing are there (or after `RaidRetreatTicks`); those left lying die where they fell (gear and
  all left behind). Home, the champions take up their places again and the haul goes into the site's stock. Every step
  is announced to the colony; the Peoples window lists bands on the way and on the map; the road view draws a band as a
  file of champions (out and home).
- **Saved** (`Wars.SnapSave`, after diplomacy; snapshot 32, protocol 45): wars (tallies, raids), truces, bands (leg,
  entry, goal, members with their health and gear and colonist ids, loot). `StateHash` takes `Wars.HashParts`.
- **Dev:** `--demo=war[:open]` (`Wars.DevRaid`: a band sent at once; two colonists armed and drafted unless `open`).

## Levies (`Folk.LevyRound`, `Colonist.LevyOf`)

Folk who fight: the expendable tier under arms, beside the colonists (champions).
- **The colony's:** a hall raises the levies set in its window (−/+ five, None), or every hall one in `FolkPerLevy` (8)
  of its folk at once (Peoples window: Call the levy / Stand down; commands `SetLevy`, `CallLevy`). Every
  `PorterRoundTicks`, half a round after the porters, missing levies step out of the hall (`LeviesPerRound` a round) as
  colonists flagged `LevyOf` = the hall's room: no needs, no work, always under arms (`Drafted`: they fight foes in
  sight and never run). They fetch whatever arms and armour lie in the colony's stores (the drafted round) and are left
  out of the colonist list. Surplus ones, and those of a hall that is gone, go home once not fighting or lying wounded
  (`Depart`: their gear stays where they stand for the haulers).
- **The draft window (G; `UI.DraftWindow`, command `MusterHall(cell, levy, squad)`):** a playtest found the levy controls
  scattered and the Military window's steppers hard to follow. G now opens one window: Draft everyone / Call every hall /
  Stand all down / Squad orders (which hands over to the squad tool; G again ends it), every hall with its folk, its levy
  (− + by one, its usual share, all, none) and a March switch, and every champion with a draft switch. `MusterHall` sets a
  hall's levy (-1 keeps it, -2 its share) and whether its levies **march with the squad** (`FolkDistrict.Squad`, snapshot
  82): those under arms join the squad or stand at ease, and new ones step out the same way; a cell off the map means every
  hall. Draft all (`SetDrafted(-1, true)`) sets every hall marching too, Stand down clears it.
- **Drafted like colonists** (the user's call, 2026-12-22: levies weren't draftable): a levy steps out **at ease**
  (`Colonist.AtEase`, snapshot 55): it musters on its hall's floor (`Folk.Muster`) and stands guard there, taking on foes
  that come within its sight, but squad orders leave it be. Drafted (its switch in the Military window, or `SetDrafted`
  with its id; Draft all and G take every levy too) it **joins the squad** (`InSquad`): `SquadMove` and `HuntAnimal` move
  it with the drafted colonists. Stood down (its switch, Stand down, Shift+G) it goes back to its hall at ease, still
  under arms: only its hall's levy setting sends it home. The Military window lists levies under the colonists (hall,
  health of `LevyHealth`, gear, what it is doing, a squad switch).
- **Frail:** health at most `LevyHealth` (60), blows x `LevyBlow` (0.75), `LevyDeathChance` (40%) to die when struck
  down. They stay counted in their hall: one who dies is a folk the hall loses (`Folk.LevyFell`, from `Bury`).
- **The peoples':** a war band takes levies from its site's halls, `RaidLevies` per champion by difficulty (1, 1.5, 2;
  at most `RaidLevyMax`, one per `CivFolkPerLevy` of its folk), armed by its rank (`CivRules.LevyArms`: spear; padded
  jerkin from III; wooden shield from IV). Off the map they're `Raider`s with a `Hall`; home, they go back into their
  hall (they never left its count) rather than among the champions. A site's own levy: see sieges.
- **Weariness:** a levy fallen counts `WarLevyWeariness` (2) toward a people's peace, a champion `WarWeariness` (8);
  the war's tally keeps both (`TheirLevies`, `FoeLevies`).

## Scouting (`Agents.Scouting`, commands `SendScouts`, `RecallScouts`)

Levies sent to see the land (the user's call, 2026-12-22: "levies should be ... able to be sent on automatic scouting
parties around the map").
- **Sent** (Military window: Scouting party − N +, Send scouts; `SendScouts(size)`): up to N of the colony's levies on
  their feet, those at ease first, then by id, make a party (`ScoutParty`: members, size, home = the first's hall
  muster, the colony's cells seen when it set out). Scouts answer to their party: squad orders and drafting leave them
  be.
- **Out:** every `ScoutCheckTicks` (20) the party looks at its leader (its first member on its feet). It makes for the
  nearest unseen ground it can walk to (`Frontier`): of the exploration cells (16 tiles, the fog of war's,
  `Exploration`) within `ScoutRange` (24) cells, in rings outward, the first ring holding an unseen cell with a standing
  cell on the land (a few columns looked at, `GroundLevel`) in the leader's walkable component; of that ring the one
  furthest from home, so it pushes out rather than doubling back. Its levies march there in a loose knot
  (`SquadMove.Formation`; they wait for each other as a squad does), seeing round themselves as colonists do (48 tiles),
  fighting what attacks them. Reached (within 4), it picks the next; not getting nearer for `ScoutStalls` (8) looks it
  gives that goal up for good (`Tried`).
- **Home** after `ScoutDays` (2) days, when half its number are down or dead, when nothing unseen lies within reach, or
  when recalled (`RecallScouts(id)`, -1: all; a party's Recall button). Within 4 of home it disbands: its levies stand
  at ease at their halls, and the colony hears how many came back and how many stretches of land they mapped. The
  fallen, the carried off and those their hall sent home are struck off; a party with no one left is lost.
- The Military window lists parties out (members, where they are making for, hours out, land mapped; click to find).
  The scouting rules are the only ones that read the fog of war (`Exploration`, saved and the same on every peer).
- **Saved** (snapshot 55, protocol 78): parties (members, goal, leg, stalls, goals given up), a levy's `AtEase`.
  `StateHash` takes both.

## Sieges (`Wars.Defend`, `Besiege`, `Sack`)

- **A colony at a people's site** (every 20 ticks while a war is on): when drafted foes come within `SiegeNear` (28) of
  a site's heart it calls its levy, once an alarm (one in `CivFolkPerLevy` of its folk, at most twice `RaidLevyMax`,
  out of its halls; the fallen aren't replaced), and its champions and levies not fighting go for the nearest foe. The
  levy goes home `LevyStandDown` ticks after the last foe was near. Its heart is **held** while a foe stands in it and
  none of its people's fighters fit to hold a line (drafted, on its feet, at half its health or better: one just back on
  its feet doesn't count) stands within `SiegeNear`: held `SiegeHoldTicks` (600, three hours) it is **sacked**:
  `SackShare` (half) of its stock lies strewn over the heart's floor for the taking, its store loses as much, `SackFolk`
  of its sphere's folk flee, and its people's peace score gains `WarSackWeariness` (20); not again for `SackRest` days.
  Held on, it is taken (see below).
  Defenders coming back wear the hold away (40 per check).
- **Workers keep away from enemy sites:** loose goods within `SiegeNear` of a site of a people at war with the colony
  (unless the colony holds its heart under siege) are neither hauled nor eaten by its workers (`Wars.Perilous`, used by
  `Hauling.Plans` and `Needs.Owned`): after a battle its haulers walked in alone for the dropped arms and were struck
  down, and a prison labourer sent for them was freed by its own people (a playtest). Drafted colonists still go.
- **A people at the colony's heart:** a war band from a site of heart rank `SiegeRank` (II)+ against a colony with a
  heart is a **host** (`WarBand.Siege`) if it is at least `SiegeMinBand` (4) strong (a playtest saw "a host of 1 champion
  and 1 levy" sack a heart; a smaller band only raids): its members not fighting spread over the heart's floor instead of looting. Held
  (one of it in the monument, none of the colony's fighters fit to hold a line within `SiegeNear`) for `SiegeHoldTicks`, it sacks
  it: half its store burnt, `SackLoot` marks a member carried off from the stores nearest it, `SackFolk` of its sphere's
  folk flee (`Folk.Scatter`). It stays on while it holds (its time out is put off), and held on it takes the heart.
- **Walls:** a defender standing within its own faction's monument takes `WallWard` (20%) less from each blow, on top of
  any war hall's ward. A heart walled shut can't be held at all: attackers have to walk in.
- **Saved** (snapshot 33, protocol 46): colonists' `LevyOf`; each hall's levy setting; wars' levies fallen and sacks; a
  band's raiders' halls and its siege, hold and sack; each site's levy, last alarm, siege and last sack.
- **Dev:** `--demo=war:siege` (six colonists, or `--war-squad=N`, in plate with war axes and two loaves in their packs, on a street of the nearest people's most peopled
  site, sent into its heart).

## Sites lost and taken (`Wars.TakeSite`, `TakeHeart`, `HandOver`)

A heart held on past its sack, `TakeHoldTicks` (half a day) in all, changes hands (`Rooms.SetOwner`: the room's faction,
no keeper, `Room.Won`).
- **A colony takes a people's site:** every room of it (heart, monuments, halls, and workshops) and its fields
  (`Farms.SetOwner`) are the colony's. The folk of its halls come with them (`Folk.Release` / `Receive`, keeping their
  tier), but `TakeFolk` (30%) flee. Its champions withdraw to the people's nearest other site, its levies are gone
  among the folk, and what is left of its stock lies strewn in the heart for the taking. The site leaves its people
  (`Civilizations.Remove`: its plots and roads are nobody's claim now, the yards' shown goods go). Its people's peace
  score gains `WarTakeWeariness` (40). A people left with no site it founded is **no more** (`Civilization.Gone`): its
  wars end, hearts it held go back, it declares and sends nothing, and the Peoples window lists it so.
- **A host takes the colony's heart:** the monument is its people's, an **outpost** (`CivSite.TakenFrom` = the colony): a
  site of the one room, named by its people, held by the host's champions on the map (its levies go home with the loot).
  It never grows or calls a levy, sends no war bands, and its champions fallen aren't replaced. The colony's heart moves
  to its next monument. Taking it back is the same as taking any site (hold it; no sack on the way), and it comes back
  as the colony's own (`Won` off). Peace gives it back.
- **The colony's heart** prefers a monument of its own: one it won (`Room.Won`) is its heart only if it has no other, so
  arrivals don't start coming to a far site it took.
- **Fit to hold a line:** a defender counts against a hold only when it is drafted, on its feet and at half its health or
  better. Otherwise the struck-down, getting up at 25 health, would wear a hold away forever (nobody finishes the downed).
- **Saved** (snapshot 34, protocol 47): `Room.Won`; a site's `TakenFrom`; each war's sites and hearts taken.
- **Dev:** `--demo=war:siege --war-squad=16 --war-ticks=5600` takes the site (prints `taken True` and the folk housed).

## Ruins (`Civilizations.Ruin`, `CivRuin`)

- **Razed:** a colony at war sets its aim against a people (Peoples window: Take sites / Raze sites; command
  `SetWarAim`, saved on the `War`). With Raze, a site whose heart it holds `TakeHoldTicks` falls to ruin rather than
  changing hands (a held heart of a colony's own is still taken back). It counts toward the people's weariness as a
  site taken (`SitesRazed`).
- **Abandoned:** a site with no folk and no levy for `RuinEmptyDays` (15) civilization days running (`CivSite.EmptyDays`)
  falls to ruin, never the last site its people founded (only war ends a people). This happens in the history too, so a
  world can open with ruins of failed sites.
- **A ruin:** its stock lies strewn in its heart for the taking. Its champions withdraw to the people's nearest site and
  its levy and folk scatter. Its rooms are deleted (`Rooms.Delete`: stations broken up), its fields go wild (plots
  removed, crops left standing), its yards' goods go. Over every column it covered, `RuinRoofLoss` (70%) of the roofs and
  `RuinWallLoss` (50%) of the thin walls fall in, rolled per cell (`Noise.Hash`: the same ruin on every peer). Its streets
  and storey floors stay. It leaves its people (its plots and roads no one's claim); a people left with no site is no
  more.
- **Remembered** (`Civilizations.Ruins`): name, people, centre, day, who razed it (-1: abandoned) and the plots it
  covered. The Peoples window lists ruins (Look), and the map names them from afar ("ruins of ...").
- **Saved** (snapshot 35, protocol 48): ruins; a site's empty days; a war's aim and sites razed.
- **Dev:** `--demo=war:siege --war-squad=16 --war-ticks=5600 --war-raze` (the squad carries two loaves each).

## Wars between peoples (`WarsFeuds.cs`: `Feud`)

- **Declared** by a civilization hostile to another people (a `FeudDeclareChance` roll a day; never at Peaceful, not in
  a `WarTruceDays` truce). Wild folk never start one but can be warred on. Their pacts end and the people declared on
  takes it ill (regard −`DiploWar`); no pacts while it lasts. `Wars.AtWar` covers it, so the two peoples' champions and
  levies fight on sight. `Wars.Any` counts it too: fighting and site defence run.
- **War bands** (`SendAgainstSite`): every `RaidDays` x `FeudRaidSlower` (1.5) a `RaidChance` roll sends one (one at
  a time). It goes from the attacker's site with champions to spare that is nearest a site of the foe (never a colony's
  heart it holds), against that site (`WarBand.TargetSite`, `Colony` = the foe's faction), with levies as against a
  colony (`Enlist`). It marches off the map, comes on `RaidStandoff` out, and each raider not fighting goes for the
  nearest foe within `RaidHunt`, else spreads over the site's heart. The site defends itself as against a colony
  (`DefendSite`: levy, champions, the hold, a sack at `SiegeHoldTicks`). While the heart is held the band stays. It
  falls back when broken, out of time, or once the site isn't the foe's.
- **Taken** (`Conquer`, the heart held `TakeHoldTicks`): the site joins the victor (`MoveRooms`: its rooms, fields
  and the folk who stay; `CivSite.Civ` changes, so it grows by the victor's rules from now on). The victor's champions
  of the band there are its garrison. A victor at `CivMaxSites` razes it instead (`Civilizations.Ruin`). **A people's
  last site is never taken**: held, it yields, and the war ends in peace. Only a colony ends a people.
- **Peace** (`FeudScore`: a side's opinion of the other + `WarWeariness` per champion fallen, `WarLevyWeariness` per
  levy, `WarSackWeariness` per site of its sacked, `WarTakeWeariness` per site lost, `WarDayWeariness` a day). From
  `WarMinDays`, a side at `WarSuesAt` sues and the other agrees once above `CivHostile` (wild folk always do). Peace
  halves grudges, adds `DiploPeace` regard, sends bands home and starts a truce.
- **News:** the colonies hear of each war, site taken or razed, and peace ("Word comes …"). The Peoples window shows
  each people's wars (days, the fallen, sites taken, razed and lost) and their will to go on.
- **Saved** (snapshot 36, protocol 49): each war between peoples, and a band's target site. Wars between peoples start
  only in play (no war bands run during world history).
- **Dev:** `--civs=2 --demo=war:peoples` (`Wars.DevFeud`: the first two peoples go to war and a band sets out at once).

## Captives (`ColonistCaptive.cs`, `WarsCaptives.cs`)

Prison labour and slavery.
- **Bound:** a struck-down foe (`Colonist.Bindable`: a person, at war with the binder's side, no captive already, not a
  child) is bound. A colonist at work goes up to `CaptureReach` (48) tiles to do it (task `Bind`, hauling work,
  `CaptureTicks`; idle colonists look again whenever someone is struck down, `ColonySim.DownedVersion`). A drafted one
  binds those within `CaptureReachDrafted` (6: it keeps near its post) at once, before it chases runners (not while it
  is being struck). Raiders left lying when
  their band falls back from a colony are its captives where they fell (against a site they still die).
- **Taken** (`Colonist.Capture`): its arms and pack drop where it lies (spoils). It is struck off its people's sites and
  band and counted among the war's fallen (a levy is a folk lost to its hall). It is its captors' colonist now
  (`Faction`), with needs (`NoNeeds` off), and remembers whom it was taken from (`CaptiveFrom`). It is no one's spouse,
  never housed, never drafted, and outside its colony's society (mood, settlers, families). Captives never fight and
  nobody fights them. A captive is drawn as its own people's race, its name tag grey.
- **Its fate** (`Fate`, command `SetCaptive`: the colonist panel's Captive section):
  - **Prisoner** (at first): does no work, waits in the colony's **prison** (a room, Build > Homes: Dungeon / Brig,
    no parts), and eats from the stores (a food stockpile in the prison keeps it there).
  - **Prison labourer:** digs, fells, farms, builds and hauls, never crafts or trades. It goes back to the prison to
    sleep and whenever it has nothing to do.
  - **Slave:** any work its learning allows but trading, and yours for good. Its people lose `EnslaveRegard` at once
    and bear a grudge (`SlaveGrudge`: up to `SlaveGrudgeMax` a day while any of theirs serve). After `SlaveFreeDays`
    (5) it may be **freed** into the colony as one of its own (a learned champion is a colonist hard to find any other
    way).
  - **Let go:** it goes home, and its people think better of the colony (`ReleaseRegard`, double for a champion).
  - Captives sleep in the prison (on the floor). Their mood is their belly and their fate (a slave's also the colony's
    living standard), and a starving one dies.
- **Escape:** a daily roll (`CaptiveEscape`: prisoner 1%, labourer 3%, slave 2%; x `EscapeNoPrison` with no prison, x
  `EscapeUnhappy` when unhappy; bound: below). A captive with a drafted fighter of its own people (any of its own, when
  bound) within `RescueReach` and no fit
  guard of its captors within `RescueGuard` is freed.
- **Going home** (`Wars.SendHome`): a people's champion comes back at its people's nearest site as a champion again; a
  levy melts back among its folk; a colony's colonist is its colony's again.
- **A people's captives** (`Held`): a people's champion (a raider, or a site's champion defending it) carries off a
  colony's struck-down colonist (never its folk), leading it off the map (below): held on its band's record until home,
  then at its site. A fighter leads one captive at a time (a band of two once carried off four). The colony gets it back:
  - by **ransom** (Peoples window, Captives: `RansomPer` (150) x (education + 1) marks in goods from its stores, the most
    worth first; command `Ransom`);
  - at **peace** (each side gives back the other's captives; a colony's slaves stay; a victor keeps those it holds);
  - by **taking the site** that holds it (freed in its heart);
  - and it slips home if its site is gone.
- **Bound where they fall** (the user's call, 2026-12-08; `Colonist.Bound`, snapshot 39, protocol 52): a captive of
  either side lies bound where it was taken. It doesn't move, work, eat or sleep until it is led away, and each day slips
  its bonds (`EscapeBound` 25%) unless someone leads it or a fit captor stands within `RescueGuard`. A colony's worker at
  hauling leads the colony's bound captives to the prison one at a time (`TryEscort`, task `Escort`: it fetches one, then
  the captive follows a step behind, `FollowEscort`; none without a prison, never near an enemy site), where it is
  unbound and lives by its fate. A people's fighter that binds a colonist stands over it until it can walk, then leads it
  to its band's way off the map, or its site's heart, where it is carried off (`Wars.CarryAway`). Bound colonists are
  freed by any of their own beside them (a worker goes to free one, `Freeable`, when no captor stands guard), and lie
  there again if their escort falls.
- **Saved** (snapshot 37, protocol 50): a colonist's fate, who it was taken from, when, when enslaved, whether a levy;
  the colonists the peoples hold.
- **Dev:** `--demo=war` (a prison beside the colony; it prints the captives taken and in the prison).

Next: resettling ruins, war between colonies.

## Animals (`ColonistHunt.cs`, `Wildlife`)

Beasts are the first threat a colony meets (`wildlife.md`). Colonists flee one attacking people (`Fleeing` reads
`Wildlife.ThreatTo` beside the war foes); drafted ones take it on within sight. `HuntAnimal` (the squad tool on an
animal, or Inspect's Hunt it) sends every drafted colonist after one; blows go through `Gear.Resolve` against the kind's
hide, and valor and cleave apply as in war. The hunt order (`_hunt`) is saved (snapshot 49).
