# Culture: what makes a colony itself

How a colony gets character beyond its name and race: its history, its heroes, its customs, its government, its gods,
its inn and the music played there. Picked by the user in December 2026 from a pitch. Built so far: **the Chronicle**
(phase 1, below), **the calendar**, and **works of the chronicle** (tomes written by historians who interview
witnesses, paintings, songs, a library's note and the scholars it draws), **epithets** (names earned by great deeds),
**heraldry** (a banner per colony and people), **ways** (customs taken up or drifted into), **the council** (eight seats
opening as the colony grows, held by champions from courts given to their roles, each with one petition in their life; noble titles in a pyramid) and **faith** (a pantheon per world, each champion's god,
temples dedicated to known gods, sacrifices and hidden boons) and **the inn** (the mead hall's performers, instruments and revelry, and doors the colony may open to travellers who tell what they know). Everything else here is design.

## The rule behind all of it

Races are skins (`bible.md`): two dwarf colonies play by the same rules. What sets one colony apart from another is
**what it has done and what it has chosen**. Two colonies in the same world should end up with different histories,
heroes, customs, gods and banners, and the game should show those off.

Three things keep it honest:
- **Colony and champion level, not folk level.** Culture gives the colonists (the champions) and the colony as a whole
  character. It adds no needs that folk must be kept supplied with one by one, so the open question in `roadmap.md`
  (colony sim versus automation) is not forced either way.
- **Big, not trivial.** Only what a player would retell gets written down or named: a death, a war, a great work, a
  slain basilisk. Never the first flax sown.
- **Same contract as the rest of the sim.** Choices are `Command`s, rolls are hashes of (tick, ids), content is data
  with a name per race, and everything is in snapshots.

---

## 1. The Chronicle (phase 1 built)

The colony's book of history. The sim writes down the big moments as they happen, each with a title in the colony's
own words ("The Death of Brannoc Tallow", "The Raising of the Deep Archive"), a line of what happened, who it was
about, where, and how great it was. Unlike the news (`ColonySim.Events`, the last 400 passing items), entries are kept
forever.

### Built (`Colony.Core.Lore.Chronicle`)
- **What is written** (each a `Chronicle.Record` call where it happens): the founding (the first tick a colony has
  people, naming its founders); a colonist's death; a wandering champion or Magister joining; the first step onto a sky
  island, and each old keep the colony finds; a monument reaching rank III and V; a great work raised; a relic made by
  its keeper, taken up from the ground (one not already the colony's), or looted (for the looter and the loser); a war
  with a people and its peace; a monument of the colony sacked or taken, a people's site sacked by the colony, a people
  at war with it falling; a great beast (a ravager) slain; a colonist carried off and coming home; the colony's folk
  passing 100, 500, 1 000, 5 000 and 10 000. Firsts are written once (`Chronicle.First`). Not written: anything a
  civilization does (no player reads it), history run at world generation, folk and machines dying.
- **Weight:** each entry is minor (1), notable (2) or great (3): a founding, a great work, a heart taken, a people
  destroyed and a mythic relic are great. The window marks them and talk favours the great ones.
- **Words:** titles are noun phrases ("The Death of…", "The Making of «…»", "The War with…") so talk can say them in a
  sentence (`ChronicleEntry.Phrase`). Written in the colony's own words at the time, like the news; when a colony
  chooses its side its colonists' new names replace the old in its chronicle (`Chronicle.Renamed`).
- **Eras:** history is divided into ages the player names. A colony starts in "The Founding Years"; the `NameEra` command (the History page's header)
  renames the current era or begins a new one from now ("The Copper Years"). Each entry belongs to the era it fell in.
- **Memories:** a colonist remembers what it witnessed or was told (see Works, below: `ChronicleEntry.Known`;
  first it remembered what its colony lived through since it joined), and what it took part in. At leisure a colonist may bring one up
  (talk topic Memory, `Talk.Converse`: `mem_open`, `mem_there` for what it took part in, `mem_mourn` naming the dead,
  and the replies `mem_react`, `mem_mourn_react` in `data/talk.json`; placeholders `{deed}` and `{who}`), the great ones
  (weight squared) and the ones it took part in (three times) more often; a shared memory warms them to each other.
- **On screen:** the Chronicle window (L) has two pages: **History** (the book, by era: ★ great, ♦ notable, • minor;
  click an entry to go to whom or where it is about; Rename and New era in the header) and
  **News** (the passing news it showed before). Inspect on a colonist lists the last five entries it took part in.
- **Saves:** snapshot 60 (entries, eras, firsts; `Colonist.Joined`); the entries and eras go into `StateHash`; protocol 87.

### The calendar (`Colony.Core.Lore.Calendar`, built)
- **Four seasons** of `Balance.SeasonDays` (7) days make a 28-day year, counted from the world's first day (the 1st of
  spring, year 1). Every race counts the same days; a function of the tick alone, so nothing is saved.
- **Named per race** (the tech tree's `races` → `seasons`, spring first; plain Spring..Winter if left out), obvious at a
  glance: dwarves by gems (**Emerald, Ruby, Amber, Diamond**), aliens by constellations (**the Sower, the Flame, the
  Reaper, the Frost**), the kaijin by the tides (**the Spawning Tide, the Bright Tide, the Storm Tide, the Cold Tide**).
  A new race brings its own four (sky, tower-deep and abyssal peoples: winds, bells, pressures...).
- **Dates read** "7th of Ruby" (`Calendar.Date`), with the year where history needs it: "7th of Ruby, year 2"
  (`Calendar.Full`). Views use the viewer's race; anything the sim stores would use the owning colony's.
- **On screen:** the HUD clock ("7th of Ruby · 14:30", the banner adds the year, the day count and the season names),
  the History page (each entry's date, each era "from the 1st of Emerald, year 1"), a colonist's chronicle entries in
  Inspect, alerts, a relic's due date. Save names and the Peoples window still count days.
- **Next:** seasons that matter (crops that sow and reap by season, winter cold, weather by season), festivals on set
  days, favourite seasons in talk in the race's words, relic stories dated by the calendar, the peoples' own calendars.

### Works of the chronicle: tomes, art and songs (built, `Colony.Core.Lore.Works`)
The user's idea (December 2026): a moment of history belongs to the colony only once it is **written down in a tome**,
and the tomes are written by library workers who go round **interviewing** those who lived through it, like historians.
- **Witnesses (`ChronicleEntry.Known`, `Witnesses`):** every entry remembers who was there: those it is about, and the
  colony's colonists within `Balance.WitnessMinor` (24) tiles of a minor moment or `WitnessNotable` (48) of a notable one;
  a great moment, or one with no place (a war declared), every colonist of the colony. Folk and machines keep no
  memories. A colonist's memories in talk are now what it witnessed or was told (`Chronicle.Memories`); `Colonist.Joined`
  only fills in witnesses for snapshots before 61.
- **Keeping (`Chronicle.KeepingOf`):** *Written* (a tome of it stands on a colony's shelf: the colony's for good),
  *Remembered* (only in the minds of living witnesses) or *Forgotten* (unwritten, and the last who remembered it died).
  The History page shows each entry's keeping ("set down by Ilse", "remembered by 3, not yet written", "forgotten", the
  title greyed and its line replaced) and how much of the colony's history is set down; Inspect on a colonist says how
  many unwritten moments it alone carries.
- **Works are data:** a culture kind's `works` in the tech tree: its `form` (tome, art, song), the station that `make`s
  them, the station that `keep`s them (`slots` a size), the `education` a maker needs, the `ticks` one takes (more for a
  greater moment: `WorksDef.TicksFor`), `minWeight` (tomes of every moment; paintings and songs of notable and great ones),
  the site's good each adds a weight to its store (`culture`), and names per race: the library's **tomes** (aliens *data
  records*, kaijin *scrolls*; "An Account of the Death of Brannoc", "A Record of...", "The Scroll of...") made at the
  copying desk, 8 a bookshelf size; the gallery's **paintings** (*holo-murals*, *painted screens*; "The Slaying of the
  Basilisk, Painted / in Light / on Silk") at the easel, 2 a plinth size; the mead hall's **songs** (dwarves *lays*, aliens
  *signal-songs*, kaijin *tide-songs*; "The Lay of the War with the Ashkin") at the hearth, 3 a long table size.
- **Making one (`Colonist.TryWorks`, before its crafts at Industry):** a colonist schooled enough takes a seat at a site
  with a maker's station built and a slot free (one seat a station size; `Works.Openings` lists, per site, the moments the
  colony has no work of in that form, greatest then oldest). It must **know the moment** first: from its own memory; for a
  painting or song, by **reading** a tome of it at a library's shelf (`ColonistTask.Study`); otherwise by finding the
  nearest colonist who remembers it and **asking** (`ColonistTask.Interview`: it walks over, after it a few times if it
  moves off, and takes down its account for `InterviewTicks` (240): the question and the telling go into the talk log,
  `mem_ask`, `mem_tell`, `mem_tell_there`, `mem_thanks` in `data/talk.json`, and the two warm to each other). Then it now
  remembers the moment too, walks to the station and works (its keeper faster); the work is set down
  (`Works.Add`), its good added to the site's store, and the news says from whom it was learned. A moment nobody alive
  remembers can't be written, only read: write the great ones down before their witnesses die.
- **What works do:** a library's tomes give it its **note** (`NotePoints` 1, 3, 9 a minor, notable, great moment; a
  foreign one counts as minor), and its standing: Unknown, Known (6), Noted (20), Renowned (50), Famed (120). A known
  library draws **visiting scholars** (`ScholarChance` 20..70% a day, at most 3 at once) from a people at peace with the
  colony (not the wild ones) or another colony; each stays `ScholarStayDays` (2) and leaves a **foreign history** on its
  shelves (a people's site founding, oldest first, the first its seat, then its towns' falls; another colony's greatest moments), and the place
  it tells of is **revealed on the map** (`ScholarReveal` 40 tiles). Paintings add grandeur to their gallery
  (`ArtGrandeur` 2, 4, 8). Songs are sung at their mead hall's festivals (+1 mood each, at most +4; the festival's news
  names one) and hummed at leisure (`mem_song`, `mem_song_react`, the `{song}` placeholder).
- **Travellers at the inn as sources:** a historian with a free seat at a library's copying desk may
  walk to the mead hall and ask a traveller staying there of its people's past (`ColonistTask.Interview`, the same
  interview time as a witness), then set it down at the desk as a **foreign history** by the colonist, "as Ysolt of
  the Ashkin told it". What a people can tell (`Works.HistoriesOf`, shared with the scholars, who bring the first): its
  towns' **foundings** (oldest first, its seat the greatest) and their **falls** (razed by a colony, a notable moment,
  or abandoned). Friendly or talkative travellers tell, and scholars and bards always, while the hall has food to serve
  them (`Inn.WillTell`); one historian to a traveller and to a history at a time; being asked cheers the traveller
  (`InnAskedEnjoyment` 6). The place it tells of is revealed on the map, like a scholar's. Inspect on the mead hall
  says, under each traveller, whether it will tell, how many histories it knows that the libraries lack, and who is
  asking it now. No new saved state (a historian's errand is dropped on a settle); protocol 97.
- **Works follow their room:** a library taken in war takes its tomes to its new owner; one torn down loses them
  (announced). Each work keeps its title, the moment's line and date, who witnessed it, who made it, from whom, and when.
- **On screen:** Inspect on a library, gallery or mead hall draws its shelves as an **ASCII bookcase** (`GlyphShelf`: a
  double frame, a plank over every shelf of 16 slots, book spines in leather colours and heights, a gilt band for a great
  moment and silver for a notable one, pale vellum for a foreign history; framed pictures for paintings, notes for songs;
  faint dots for the empty places). Hovering a work tells its title, its moment's date and era, what happened, who
  witnessed it, who made it, when and from whom; a click goes to where it happened. Under it: the library's note and
  standing, scholars visiting and what they bring, who is at work on what, and how much of the colony's history is set
  down (or painted, or sung). Inspect on a colonist lists its works. `--demo=monuments --works` stages it all.
- **Saves:** snapshot 61 (works, scholars, who remembers each moment); in the state hash; protocol 88.

### Next for the Chronicle
- **Tomes as things:** carried, traded, stolen in war, copied; a people pays well for the story of its own war.
- **The peoples' chronicles.** Each civilization keeps one too (foundings, wars, great works), readable in the Peoples
  window (`roadmap.md`, Civilizations: History), and what its scholars bring.

## The library: the root of learning (design)

The user's direction (December 2026): the tome is the seed of an **organic, simulated research system instead of
another tech tree**. Everything a colony knows is written somewhere and read by someone.
- **More forms of work:** after histories, **poems, songs, plays and treatises** (`WorkForm` grows at the end), each
  made at its site by colonists with the skill, each kept on shelves and readable by scholars. A treatise is knowledge:
  of a craft (smelting, brewing, masonry), of beasts, of places, of peoples, of the sky.
- **Knowledge, not unlocks:** a colonist knows things (the bible's skills and knowledge, Dwarf Fortress style), learned
  by doing, by being taught, and by **reading**. A treatise is written by one who knows its subject well and teaches the
  readers a little of it; better works teach more. Knowledge drives quality and speed, and some recipes and stations
  want a colony that knows enough (somebody literate in it, or the treatise on its shelves) rather than a node clicked.
- **Scholars share:** visiting scholars bring their people's treatises as well as their histories, and a famed library
  draws better ones; colonies trade copies. A library of a hundred works is an ambition (section 7).
- **Schooling becomes reading time:** the **academy** stops being a recipe that promotes; it assigns colonists **hours
  in the library** reading the works that fit their next tier, until they know enough to rise (Literate, Scholar, Sage...).
  The tiers stay the broad measure; what they read decides what they become good at.
- **Research is the sum of it:** what a colony can make grows out of what its people know and what its shelves hold,
  so two colonies with different libraries grow differently. It is the same tome system all the way down.

## 2. Epithets and heraldry (built: `Colony.Core.Lore.Epithets`, `Colony.Core.Lore.Heraldry`)

### Epithets
Names earned by **great skill or great deeds**, and only those: they read as a legend's name, never as a chore done
once. Thresholds are high on purpose (`Balance.cs`, Epithets), so a colony of a dozen champions has two or three.

**Built** (`data/epithets.json`: an id, a rank 1-3, a name with per-race words where the theme differs, the deed the
chronicle writes; what earns each is code):

| Epithet | Rank | Earned by | Per race |
|---|---|---|---|
| the Chronicler | 1 | 8 tomes set down (`ChroniclerTomes`) | the Archivist, the Rememberer |
| the Golden Voice | 1 | 4 songs made (`GoldenVoiceSongs`) | the Resonant, the Siren |
| the Slayer | 2 | 12 foes struck down (`SlayerFelled`) | the Reaper, the Undertow |
| the Ironclad | 2 | 800 health lost to blows over a life, still standing (`IroncladWounds`; a colonist has 100) | the Hull-Hard, the Shell-Hard |
| the Thrice-Fallen | 2 | struck down a third time and risen (`FallsThrice`) | |
| the Unbroken | 2 | came home from captivity | |
| Kinslayer | 2 | struck down a champion of its own race, of another colony, who died of it | |
| the Deathless | 3 | struck down six times and risen (`FallsDeathless`) | |
| {Beast}-Bane | 3 | slew a great beast (a ravager): *Dire-Wolf-Bane* | {Beast}-Drowner (kaijin) |
| the Avenger | 3 | struck down, for good, the one who killed a colonist it thought well of (opinion `AvengerFriendship`) | |
| the Builder | 3 | kept the monument the day it became the colony's wonder | the Architect, the Reef-Raiser |
| the Hammerer | 3 | made a legendary or mythic relic | the Fabricator, the Pearlwright |

- **One per colonist** (`Colonist.Epithet`, an id, and `EpithetArg`, the beast's kind for a Bane): only a higher rank
  replaces it. The words are resolved by the colony's race when shown (a skin), so `Name` never changes; views show
  `Epithets.Called` ("Brannoc Tallow the Ironclad").
- **What counts:** each colonist keeps `Wounds` (health lost to blows, overkill not counted), `Falls` and `Felled` (foes
  it struck down: colonists, levies included). Kills are known by the striker passed to `TakeHit`; who slew which
  champion is kept (`Epithets`' slain list, saved) so a friend can be avenged. Folk, machines and captives bear none. A
  colonist carried off by a people keeps its epithet while held (`Held.Epithet`).
- **When earned:** announced, and written to the Chronicle (`ChronicleKind.Epithet`, notable: "The Naming of Brannoc
  Tallow the Ironclad"), so it is remembered by witnesses, told in talk and set down in tomes like any moment.
- **Shown:** the Inspector's title and a Renown section (how it was earned; scars: wounds, falls, foes felled); the
  colonists list (the name in accent, the full name on hover); the Chronicle's Heraldry tab (heroes and those named of
  old who are gone); gossip (`gossip_epithet` in `data/talk.json`, `{epithet}`).
- **Next:** by mastery (*the Hammerer* for a master of the forge, *the Learned*, *the Golden Voice* for a master singer)
  once skills exist (`bible.md`); epithets for the civilizations' champions.

### Heraldry
A banner every colony and civilization flies: a field tincture, a division, a second tincture and a charge drawn in an
ink (`Lore.Banner`, five bytes on `Faction.Banner`, saved and in the state hash).
- **Data** (`data/heraldry.json`): eight tinctures (two metals, gold and silver), fourteen divisions drawn by code by id
  (plain, per pale, per fess, per bend, per bend sinister, quarterly, per chevron, per saltire, a chief, a pale, a fess,
  paly, barry, checky) with how each reads, and eight charges per race as 11x11 bitmaps: dwarves an anvil, hammer, axe,
  mountain, crown, rune, tower, flame; aliens a star, ship, ringed world, eye, crescent, comet, cloud, sun; kaijin a
  wave, shell, fish, trident, lotus, kraken, coral, pearl. A charge is an index, so the same banner is an anvil for
  dwarves and a star for aliens: a race is still a skin.
- **Rolled at founding** (`Heraldry.Roll(seed, faction)`, a hash): metal on colour, plain a third of the time, the ink
  standing out from the field. Colonies roll from the game seed, civilizations from their own.
- **Designed by the player** in the Chronicle's Heraldry tab: each part stepped through, or rolled anew; every change is
  the `SetBanner` command. `Heraldry.Blazon` says it in words ("Per pale red and gold, an anvil black").
- **Shown:** by the colony's name in the hub, in the Heraldry tab (a pixel-art heater shield, `GlyphBanner`), and by
  each people in the Peoples window.
- **Next:** on halls, squads, caravans, the culture border, and on tomes and relics made there; in multiplayer, on the
  other colonies' people, so colonies are told apart at a glance.

## 3. Ways: customs that make each colony different (built: `Colony.Core.Lore.Ways`)

Six pairs of opposed customs; a colony keeps one way of a pair, or neither. Each way is a small nudge to the rules, a
holiday on the calendar and a Chronicle entry when taken up. Customs belong to the colony, never the race: the words are
the race's (`data/customs.json`: names, flavour, Chronicle titles, holidays and their dates, per race; what each does is
code and `Balance.cs`, Ways).

| Custom | First way | Second way |
|---|---|---|
| The dead | **Entomb the dead** (aliens *seal the dead in the vaults*, kaijin *lay the dead in the reef*): grief lasts 4 days, not 2; each champion whose death is set down in a tome watches over the colony, +1% mood each, up to +5% | **Burn the dead** (*scatter the dead on the wind*, *give the dead to the current*): no grief lingers |
| Strangers | **Open gates** (*open docks*, *open currents*): settlers ×1.5, visiting scholars ×1.5 | **Closed gates** (*sealed hatches*, *closed reefs*): settlers ×0.5, +3% mood |
| The table | **Feast days**: colonists eat ×1.25, +4% mood | **Fast days**: eat ×0.8, −2% mood |
| Oaths | **Oaths of craft** (*of the work*, *of the hand*): champions work +10% faster, strike −8% | **Oaths of war**: strike +10% harder, work −8% |
| Wealth | **Keep the hoard** (*the reserve*, *the pearl-hoard*): prices with the peoples 8% better both ways, gifts warm them ×0.5 | **Give freely**: gifts warm ×1.5, trade ×2, prices 5% worse |
| Memory | **The written word** (*the record*, *the scroll*): tomes take ×0.7 the time, songs and paintings ×1.25 | **The spoken word** (*the broadcast*, *the tide-song*): songs and paintings ×0.7, tomes ×1.25, interviews ×0.5 |

- **Grief** is new with ways and applies to every colony: a champion's death costs the colony 5% mood for
  `GriefDays` (2), changed by how it treats its dead.
- **Voices:** the player takes a way up with a voice (the `AdoptWay` command). A colony has one from its founding (a great
  moment), one more for each other great moment of its history and one for every four notable ones (ways taken up don't
  count), at most six. Changing sides on a custom reuses its voice; **forsaking** a way gives the voice back and leaves
  the people sore (−8% mood for 3 days).
- **Drift:** what a colony keeps doing, it takes to by itself, with no voice spent (and a minor Chronicle entry, "has taken
  to ... of its own accord"). Each custom has a lean, ±8: settlers arriving and scholars visiting lean toward open gates;
  a war on it or a monument sacked toward closed (2); a season begun with 20 days of food toward feasting, one begun
  hungry toward fasting; foes struck down toward oaths of war; a monument rising or a relic made toward craft (2), a great
  work (4); trade toward the hoard, gifts toward giving (2); tomes toward the written word, songs and paintings toward the
  spoken; champions dying in battle toward the pyre; a tome of a death toward the tomb (2). A lean the other way never
  overturns a way kept: only forsaking does.
- **Holidays:** each way kept has a day a year (the Night of Pyres on the 6th of autumn; aliens the Night of Ashes on the
  Wind, kaijin the Night of Lanterns...): announced in the morning, +6% mood that day, and the talk of the colony
  (`holiday_open`, `holiday_reply`; on other days now and then `way_open`, `way_reply`; placeholders `{way}`, `{holiday}`).
- **The peoples keep ways too:** each civilization keeps one way of a custom or neither, rolled from its seed against its
  people's leanings (`customs` in `data/peoples.json`; a weight of 1 for neither), so nothing is saved. Each way a colony
  shares with a people adds 4 to its opinion, each it holds opposed takes 4 away (`Ways.Warmth`, in `Civilization.Opinion`).
- **On screen:** the Chronicle's **Ways** tab: voices to spare, grief and soreness; per custom its lean as a bar
  (`····■■│········`), its status (taken up by choice, taken to by custom, leaning toward...) and both ways as buttons (the
  one kept lit; tips give what it does, its holiday, what leans a colony toward it; a click takes up, turns or forsakes);
  the holidays by date with the days till each; the peoples' ways with what they add to their opinion of you. The Peoples
  window's opinion tip has the ways' share.
- **Saves:** snapshot 63 (each colony's ways, whether chosen, its leans, when grief and soreness end); in the state hash;
  protocol 90. `--demo=monuments --ways --ways-tab` stages it.
- **Next:** festivals at monuments on holidays; crypts, pyres and their rooms (the dead have no bodies yet); ways the peoples drift into; the
  regard between colonies in multiplayer.

## 4. The Council: governance through champions (built: `Colony.Core.Lore.Council`)

Eight seats a colony fills with its champions (any grown, free colonist of the colony, never folk; one seat or noble
title each), opening as it grows. The player seats them in the **Council** window (Manage; the `Appoint` command: a seat
and a colonist, or -1 to empty it). **Nothing is seated by itself** (the user's call): no seat or title is ever filled
automatically, not even on a death.

**Seats open with the colony** (`opens` in `data/council.json`: champions, folk, or both; `Council.Closed`, `Opens`,
`Stage`). A closed seat cannot be filled (`Appoint` refuses with what it waits for); one already held stays held.
- **Founding seats** (from the first day): Steward, Warden.
- **Seats of a growing colony:** Envoy at 8 champions, Loremaster at 12, Hearthkeeper at 60 folk.
- **Seats of a great colony:** Guildmaster at 50 champions *and* 1000 folk, Marshal at 120 champions, Sovereign at 300
  champions *and* 5000 folk, whose holder must also bear a **crown relic** (`crown: true`; a crown seat held without one
  gives nothing).
Seat names, their skills and their duties are data (`data/council.json`, names per race); what each gives is code and
`Balance.cs` (Council).

**Each seat wants two skills, and unlocks a duty** (the user's call: positions filled unlock features, like Dwarf
Fortress's manager, bookkeeper or mayor; numeric gifts stay as secondary effects). How well a seat is held
(`Council.Effect`) runs from `SeatFloor` (0.5x, untried) to `SeatCeil` (2x, legendary in both skills; the first counts
double), times `PetitionBoost` once the holder's petition is granted; it is read from the holder's skills as they are now.
Its gift and its duty scale with it. A seat teaches **only by doing its duty**: sitting in it teaches nothing (skills.md,
no easy ways up).

| Seat | Aliens | Kaijin | Skills (first ×2) | Gift (× effect) | Duty: unlocked only while held | Its duty teaches | Ways it may ask for |
|---|---|---|---|---|---|---|---|
| **Steward** | Quartermaster | Keeper of Stores | bartering, leadership | champions work 5% faster | **The ledger** (manifest; tally-shells): the stores tallied at each day's turn, exact counts, the change since yesterday and over the days kept, how long falling goods will last, food days; keeps `LedgerShownMin` (5) days untried up to `LedgerKeep` (30) | a tally where goods moved: bartering, `XpLedgerGood` a good (at most `XpLedgerMax`) | oaths of craft, keep the hoard |
| **Warden** | Chief of Security | Shell-Warden | leadership, fighting | champions strike 5% harder | **The muster** (alert protocol; shell-call): name a militia of champions (`SetMilitia`); when a war band marching on the colony is within `MusterLeadHours` (3) × effect hours, or at its gates, the militia is drafted and the levy called; once no band marches on it, those the muster drafted stand down and its levy goes home | a muster: leadership, `XpMuster` | oaths of war, closed gates |
| **Loremaster** | Archivist | Tide-Scribe | scholarship, teaching | tomes, songs, paintings, interviews 15% faster | **Commissions** (research directives; tide-commissions): choose the chronicle moment the next works tell of (`CommissionWork`; it heads every site's openings until a work of it is set down) | a commissioned work set down: scholarship, `XpCommission` | the written word, the spoken word |
| **Envoy** | Liaison | Current-Speaker | diplomacy, speech | every people's opinion +5 | **Haggling** (counter-proposals; current-bargaining): bargain down a waiting envoy's tribute, once an envoy (`HaggleTribute`; Peoples window and the Envoy's card): won at `HaggleChance` + `HaggleChanceSkill` × skill, it falls by `HaggleCut` × effect (at most 60%); lost, regard −`DiploHaggleFail` | an envoy answered, a pact proposed and made (`XpTreat`), a haggle (`XpHaggle`): diplomacy | open gates, give freely |
| **Hearthkeeper** | Habitat Officer | Nestkeeper | leadership, speech | 10% more folk come to the halls | **The folk limit** (habitat quota; nest-count): how many folk the halls take in (`SetFolkLimit`, 0 none): past it newcomers are turned back on the road and folk of other colonies do not move in; the limit set stays but holds only while the seat is held | a band of newcomers welcomed or turned away: leadership, `XpWelcome` | feast days, entomb the dead |
| **Guildmaster** | Production Chief | Reef-Master | leadership, teaching | guild crews work 10% faster (`GuildmasterWork`) | **Charters beyond the spheres** (off-grid licences; open-water charters): guilds chartered in workshops no monument's sphere reaches, `GuildmasterCharters` (2) up to `GuildmasterChartersMax` (6) by effect | a guild chartered beyond the spheres: leadership | oaths of craft, keep the hoard |
| **Marshal** | Fleet Marshal | Tide-Marshal | leadership, archery | the levies strike 15% harder (`MarshalLevy`) | **The call to arms** (general quarters; the deep-call): draft the militia and call the levy at a word (`CallToArms`), war band or none; the muster does not stand them down while called | a call to arms: leadership, `XpCallToArms` | oaths of war, closed gates |
| **Sovereign** | Star-Regent | Pearl Throne | leadership, diplomacy | every other seat gives 20% more (`SovereignSeats`), noble spheres `SovereignReach` (8) tiles wider | **Royal decree** (regency writ; the tide-decree): the gift itself, held only with a crown relic borne | each day holding court: leadership, `XpHoldCourt` | feast days, the written word |

A vacant seat's duty is locked with its reason (`Council.Locked`): the card says what is missing and how to get it, the
duty's commands refuse with the same words.

- **Petitions: one per councillor, in their life** (the user's call: never yearly). `PetitionDelayDays` (2) after taking
  a seat, its holder asks for something their seat cares about and the colony lacks, rolled from what is possible:
  - **Steward:** the first workshop the colony lacks built, a relic made, a monument raised a rank, or a way.
  - **Warden:** 5 foes struck down (counted from the asking), a prison, or a way.
  - **Loremaster:** 2 more tomes, a song or painting, or a way.
  - **Envoy:** a pact with the people that thinks best of the colony among those it has none with; that people's opinion
    raised by 20 (to at most 60); or a way.
  - **Hearthkeeper:** folk in the halls (60 more, at least 100), a hall risen a tier, a market, or a way.
  - **Guildmaster:** a workshop the colony lacks, a monument raised a rank, or a way.
  - **Marshal:** 5 foes struck down, a prison, or a way.
  - **Sovereign:** a relic made, a monument raised a rank, or a way.

  A **way** petition asks the colony to take up one of the seat's two ways, which costs a voice (section 3): the council
  and the customs pull on each other.
- **Granting:** checked each morning. Once met, the petition is granted: a notable Chronicle entry ("The Petition of ...",
  which counts toward the colony's voices), and that councillor's gift is `PetitionBoost` (2) times as strong **for good**,
  on whatever seat they hold, even if what they asked for is later undone. Ignoring a petition costs only the reward. A
  councillor who moves seat or steps down keeps their petition (it can still be granted); they never ask a second.
  A petition naming a people that falls is dropped, and its councillor asks again.
- **No edicts** (the user's call: cut).
- **No succession:** when a councillor dies their petition dies with them and the seat **stands empty** (an announcement:
  "Seat another in the Council window"); its court waits for the next holder. A councillor taken captive or gone from
  the colony leaves the seat empty the same way.

### Courts: where a councillor or a noble holds court (built: `Colony.Core.Lore.Courts`)

Not an office (the user's call): a **court**, a civic room named per race (**Audience Hall** for dwarves, **Bridge** for
aliens, **Pearl Grotto** for kaijin; Build › Civic). A court is **given to a role, never a person** (the user's call):
a seat or a noble title (`AssignCourt`: a cell of it, the role's kind and index; a role has one court, so giving it moves
it). When the holder dies, the court waits, given to the role, for whoever is named next.
- **A seat is held fully only from its court:** without one, or with one under `CourtSeatGrandeur` (25), its gift is
  `CourtlessSeat` (50%) and its duty is locked ("the Steward holds no court").
- **Furnishing comes by itself, with no crates:** a court asks for what its furnishing tier (`SetCourt`: tier 0..3 and
  treasure 0..`CourtTreasureMax`) wants (`Courts.Wanted`): a throne and a table (furniture), one rug or hanging and one
  more for every dozen cells (at most six), one lamp and one more every sixteen cells (at most four); haulers bring them
  and they are set up where each kind stands (the throne against the middle of a wall facing in, the table two cells
  before it, lamps and statue-like pieces in corners, hangings and wall lamps on walls, rugs on open floor). Pieces of a
  room that stops being a court drop as goods. Treasure is asked for as jewellery (half), cut rubies (a quarter) and
  regalia (an eighth). A playtest found a court asking for input crates and nothing to fill them. Now haulers carry each
  piece straight from the stores to the court (`Courts.Demands`, `Colonist.TryFurnishCourt`: the nearest usable pile, a
  better tier of the same fixture also fits, promised while on its way, `Courts.Promise`), and `Courts.Deliver` sets it up or
  lays treasure in the court's **hoard** (`Court.Hoard`, saved: snapshot 82; old crates' treasure moves into it, `Absorb`).
  Inspect lists each wanted good with the colony's stock of it ("none made yet" when there is none) beside the tier and
  treasure −/+. A court that is lost drops its hoard as goods.
- **Grandeur** (`Courts.PartsOf`, assessed when it changes and every hour, `Balance.GrandeurAssessTicks`): its size (half its cells), fittings,
  laid floors and walls by tier and quality, the furnishing (`CourtPieceGrandeur` a tier, the throne twice), statues in
  it (`StatueGrandeurSmall`/`Grand`, more for metal, gem, a gem garnish and a fine hand), relics laid there, paintings
  hung there, and the worth of treasure in its hoard (regalia 8, a cut ruby 3, jewellery and pearl strands 2, gold and
  silver 1).
- **Nobles' courts** must reach their tier's grandeur (`NobleGrandeur`: 40, 90, 160, 260, 400) for the noble's sphere.

### Nobility: titles in a pyramid (built: `Colony.Core.Lore.Nobility`)

Five tiers per race (data: `nobles.tiers` in `data/council.json`; the robe and trim each wears, for the callings' colours):

| Tier | Dwarves | Aliens | Kaijin | Court needs | Sphere |
|---|---|---|---|---|---|
| 1 | Reeve | Navigator | Shoal-Elder | 40 | 20 |
| 2 | Thane | Commander | Reef-Lord | 90 | 28 |
| 3 | Earl | Captain | Tide-Baron | 160 | 38 |
| 4 | Duke | Commodore | Deep-Duke | 260 | 50 |
| 5 | High King | Star-Admiral | Abyssal Sovereign | 400 | 64 |

- **Slots grow with the colony:** a tier-1 title for every `NobleColonistsPer` (6) champions and every `NobleFolkPer`
  (200) folk (`Nobility.Slots`), made vacant at the day's turn; vacant extras are struck off (those without a court first);
  held titles are never taken away.
- **Named by hand** (`Ennoble`: a title and a colonist, -1 to vacate). **One title at a time:** a noble given a seat, or
  a councillor given a title, leaves the other (the appoint list puts those holding something last, so a swap is
  deliberate). A noble's death leaves the title vacant, announced, its court waiting.
- **The pyramid** (`PromoteTitle`): a held title rises a tier only while the tier beneath holds `NoblePromoteNeed` (3)
  held titles for each title above it (counting the one that rises). Its court must then reach the new tier's grandeur.
- **A noble is a monument in small:** from a court of its title as grand as its tier needs, it gives what a monument
  gives, in a sphere round the court (`NobleReach` plus a tile for every 5 grandeur over, at most 24, plus the
  Sovereign's decree): the gift of the field of the noble's best skills (`Nobility.Favour`) at `NobleMood`/`NobleWork`/
  `NobleRise`/`NobleLeaving` per tier, scaled from `NobleFloor` to `NobleCeil` by leadership (×2) and speech. Folk
  spheres fold the best noble value per gift into each room's gifts beside the monuments'.
- **A Thane (the second tier) or higher charters the surveyors:** while one holds a title, a colony with attuned rods reads
  them at their best (the full reach, sharper; world.md, Dowsing).

### On screen

- **The Council window** (Manage) has a strip of the colony's numbers (champions, folk, seats held of open, titles held,
  courts) and four pages:
  - **Seats**, under three headings (*Founding seats*, *Seats of a growing colony*, *Seats of a great colony*): each seat an
    ASCII throne with the flair of its field (an anvil and ingots; battlements and spears; shelves and candles; pennants and
    scales; houses and a hearth; banners and tools; drums and arrows; a crown and orb), the holder's face in its back and
    their name on its plaque (★ once their petition is granted). A closed seat is drawn faint with what it waits for, as
    meters. Under an open one: its skills and how well it is held, its gift, its court and grandeur, its duty (or why it is
    locked), the petition, Appoint/Replace, Step down, and the small duties inline (the Envoy's haggle, the folk limit, the
    call to arms, the charters beyond).
  - **Nobility:** the pyramid drawn tier by tier, then a frame per tier listing its titles: holder, court and grandeur
    against the tier's need, sphere and gifts, Ennoble/Replace, Vacate, Promote (greyed with the reason).
  - **Courts:** each court's role, grandeur meter against its role's need, every part of its grandeur, furnishing tier and
    treasure (−/+), pieces set up, Give to… and Show.
  - **Duties:** the ledger, the muster's militia, commissions, the call to arms and the charters, each in its own frame.
- **The appoint pop-up** (`AppointWindow`): who may take a seat or title, the best suited first (by what they would hold
  it at), in three frames: who holds it now, those free to take it, and those holding another title or seat (last, with a
  warning: taking this leaves the other empty). For a court: the seats and titles it can be given to, each with the
  grandeur it needs.
- **Inspect:** a court shows its role and holder, grandeur and its parts, Give to… and Council; a colonist shows their seat
  and noble title.
- **Saves:** snapshot 65 (each colony's seats, holders and since when, foes felled; every petition); snapshot 74 the
  duties; snapshot 78 the eight seats, the call to arms, courts (role, furnishing, treasure, grandeur, pieces) and titles;
  in the state hash; protocol 108. `--demo=monuments --council --courts --council-window` stages it (`--courts`: a small
  pyramid of nobles and two furnished courts, one the Steward's, one the Earl's; `--council-page=N` opens a page,
  `--council-choose=N` pops up the candidates for seat N, `--council-duty=N`, `--council-scroll=PX`, `--court-inspect`
  selects and frames the grandest court). Screenshots: `docs/screenshots/council/`.
- **Next:** wild beasts' raids and sieges' sappers in the muster; the ledger's estimate of goods in transit; councillors
  leading the folk crews of their field; councillors and nobles in talk; a throne model of its own; the peoples' councils
  and nobles, met through envoys; ambitions (section 7), where "hold a seat on the council" is one dream.

## 5. Faith: one pantheon, many believers (built)

### The gods
Each world rolls a pantheon of six to eight gods from its seed (`Faith.Roll`), one per **domain** of eight: the forge,
the harvest, the sea, war, lore, the hearth, fortune and death (so some worlds lack a god of the sea or of war). Every
race worships the **same gods under its own names**, each named for what it rules (`data/faith.json`): the forge's god
is the dwarves' Forge-Father, the aliens' Prime Engine and the kaijin's Ember Under the Wave; the sea's the Drowned King
(dwarves sink), the Endless Current and the Old Leviathan; death's the Stone Sleeper, the Long Dark and the Abyss
Lantern. Each has a realm (per race too), a temper (stern, patient, moody, wrathful...) and **preferred offerings**
(the forge steel, iron, bronze and tools; the harvest bread and grain; the sea pearls and fish; war weapons; lore books
and treatises; the hearth wine and wares; fortune cut gems, jewellery and gold; death tinctures, elixirs, glowcaps and
sculptures), each unit worth some favour. Each people holds one god first (rolled from its seed, `Faith.CivGod`).

### Built (`Colony.Core.Lore.Faith`)
- **Each champion holds a god and a devotion** (0..100, in words zealous / devout / faithful / lukewarm / wavering).
  Founders are given theirs at world creation, newcomers at the next day's turn: a child takes its household's; others
  hold the colony's favoured god (55%), another god it knows (25%) or any god of the pantheon (the rest). Folk and
  machines hold none. A champion's faith dies with them. Inspect shows it.
- **A colony knows only the gods its people brought it**: a god is known once one of its champions holds it, once a
  people it has a pact with holds it first, or once it holds a temple dedicated to it (taken in war). Known stays known.
  A few founders never hold every god, so a colony starts knowing a handful; a newcomer bringing a new god is told
  ("Brannoc brings word of the Drowned King, god of deep water, which dwarves fear...").
- **Temples are dedicated** to a known god (`Dedicate`, from the temple's Inspect panel; -1 to none). A temple never
  named by the player takes the god's name ("Rune Temple of the Forge-Father"). Turning a temple to another god casts out
  the offerings in its store. A dedication is a minor Chronicle entry (`ChronicleKind.Faith`).
- **A temple pulls its sphere** each day: every champion whose home (or, homeless, whose spot) lies in its sphere is
  pulled by `Balance.TemplePull` (3..11 by rank, +1 a 40 grandeur; a great work the whole colony). Its god's believers
  grow devout; others lose devotion and at none convert (told), unless a temple of their own god also reaches them. One
  champion in six holds out (pulled a third as hard). Faith no temple reaches settles back toward a habit (30).
  Several temples to several gods make a colony of sects; one great temple makes most of it one faith.
- **Sacrifices:** a dedicated temple's crates also ask for its god's offering (the first of its list the colony holds,
  6 units), and each day it burns up to 3 of any it takes: favour with the god (its worth a unit), and 2 offerings a
  unit for its store (while there is room).
- **The favoured god** is the one most devoutly held (devotion summed; a rival must pass it). A change is told and is a
  minor Chronicle entry. A people whose first god it is thinks better of the colony (+10, `Balance.SharedGodWarmth`).
- **The hidden boon.** Each day each god's **worship** is reckoned: its believers' share of the colony times
  (0.5 + their average devotion / 200), counting from 0.3 (nothing) to 0.7 (all); and its **favour** (sacrifices, up to
  100, losing 4 a day). Its boon is 0.55 × worship + 0.55 × favour, at most 1: a god widely and devoutly held, or given
  regular sacrifices, gives a little over half; both, the whole. A full boon gives, in its domain: **forge** champions'
  work +15%; **harvest** land crops grow 30% faster; **sea** water crops (kelp, oysters, fish weirs) 30% faster; **war**
  champions' blows +15%; **lore** tomes, songs, paintings and interviews 25% faster; **hearth** colonists' mood +0.06;
  **fortune** the odds of rarer relics made at the colony's monuments lifted up to 2×; **death** a struck-down champion
  half as likely to die (`Balance.ForgeBoon`..`DeathBoon`). **None of this is shown.** The player hears an **omen** when
  a boon reaches half ("An omen in the Colony: sparks fly upward in the shape of a hammer. The Forge-Father is pleased")
  and its fading when it drops below a quarter ("The forges feel colder of late: the Forge-Father has turned away"); the
  Faith window gives each god's regard only as a word (silent, watchful, pleased, generous).
- **A god that wants folk:** the god of death (the Stone Sleeper, the Long Dark, the Abyss Lantern; `"folk": true` in
  `data/faith.json`) asks a colony with a built temple dedicated to it, and halls holding enough folk, for some of its
  folk given to it alive (3, then 5, 8, 13, 20, 30: more each time it is given; `Balance.FolkDemand`). It asks some
  days after the last answer (6), and the colony has 3 days to answer at the temple (`AnswerGod`): **give** them (taken
  from the halls nearest the temple; the god's favour is full and does not fade for 10 days; the colony's champions who
  hold other gods are afraid, −0.08 mood for 2 days; for 20 days a people holding that god first thinks 8 better of the
  colony and every other people 8 worse; the first offering is a notable Chronicle entry, later ones minor) or **refuse**
  (its favour is lost; the first refusal is a minor Chronicle entry). Unanswered, it is refused. A temple turned to
  another god lets its asking lapse. The temple's Inspect panel shows the demand with Give and Refuse.
- **On screen:** the **Faith window** (Manage) shows a card per known god, the favoured first (★): its name and realm in
  the colony's words, an ASCII sigil of its domain, its temper, believers (how many, how devout, the most devout named),
  temples, regard and offerings; the gods not yet known are only counted. A temple's Inspect panel shows its god (sigil,
  offerings asked, believers, regard) and a button per known god to dedicate or turn it.
- **Saves:** snapshot 66 (the pantheon and seed; each champion's god and devotion; each colony's known gods, favoured god,
  favour, boons and omens; each temple's god); in the state hash; protocol 94. Worlds from before roll a pantheon at
  their next day's turn; snapshot 67 adds each colony's demand for folk, its answers and its last offering (protocol 95).
  `--demo=monuments --faith` stages it (`--faith-window`, `--faith-max`; `--faith-folk` gives the temple to the god of
  death, which asks at once: a world without one says so, `--seed=1` has one).
- **Next:** colonists talking and quarrelling about faith; festivals, omens tied to the sky layer (an eclipse, a comet,
  a storm over an island); faith drifting along culture
  borders; the peoples' temples dedicated to their gods (today a people only holds a god first).

## 6. The Inn: the mead hall, and the world coming to it (built: `Colony.Core.Lore.Inn`)

The inn is the **mead hall** (the aliens' Commons Dome, the kaijin's Bathhouse): no new room. What it does for the
colony's own people (performers, instruments, revelry) needs no outsiders; its doors are **closed until the player opens
them** (the user's call, December 2026), and only then does the world come in.

### Performers
- **Who performs:** a grown champion (not folk, machines or children) with a performer's **gift** (0..100, rolled from
  its id, like its face: nothing saved), if at least `Balance.PerformerGift` (40): about three in five. Its **art** is
  rolled the same way: singing, dancing, poetry, storytelling, comedy or an instrument (its instrument too). **Skill** (0..100) is
  `PerformGiftShare` (40%) of the gift plus `PerformPerLevel` (3) a level of the art's skill (`skills.md`, Performance:
  music, singing, poetry, dancing, storytelling for tales and jokes): clumsy, plain, fine, stirring, masterful. A show
  teaches its art by its crowd (`XpShow` before `ShowFullHouse` (4) watchers, champions revelling or travellers; a tenth
  to an empty hall), and the hall's keeper learns hospitality from it; a born performer starts better at its art.
- **At leisure** (`LeisureKind.Perform`, `Revel`; people.md, Leisure) a champion may go to its colony's nearest mead hall
  (built, within 80 tiles): one with the gift **takes the floor** while fewer than `InnStage` (2) are on it, the rest
  come to **watch**. A show is counted on arrival (`Inn.Perform`), and says what it is ("telling the tale of the Death of
  Orsa Flint at the Mead Hall #3", "playing the anvil drum at ..."). Watching while a show is on (a champion on the
  floor, or a bard staying) counts leisure half as much again.
- **Legends spread:** a storyteller tells a moment it remembers (its greatest), a singer a song from the hall's songbook;
  those watching **come to remember** that moment (`Chronicle.Learn`), so a historian can later interview them.
- **A musician** plays its instrument only if the hall's crates keep one; otherwise it sings.

### Instruments
Three goods, one id each, named per race in the tech tree (a skin): the **horn** (dwarves' rune-horn, aliens' lumen
pipes, kaijin reed flute; at the artificer's tinker's bench, 2 bronze), the **drum** (anvil drum, pulse drum, tide drum;
at the joinery bench, 2 planks and cloth) and the **harp** (stone harp, resonance harp, shell koto; joinery bench,
Literate, 2 planks and 2 thread). A mead hall's crates ask for one of each the colony holds anywhere (`Inn.Wanted`) and
keep it: instruments are never used up.

### Revelry
Each hall has a **revelry** of 0..100: a show adds `ShowRevelry` (1) and a point every 20 skill; each kind of instrument
kept adds 3 a day, each visiting bard about 8; a **festival** there adds 30 and 10 an instrument kind (the news says
which play); it loses 30% a day. Champions whose home lies in the hall's sphere (homeless: where they stand; a great work:
the whole colony) gain up to `RevelryMood` (0.06) mood from the merriest hall in reach.

### Opening the doors (`SetInnOpen`)
An open hall draws a **traveller** some days: `InnVisitBase` (12%) a day, up to 30% more at full revelry, 3% a rank
(times the strangers way: open gates ×1.5, closed ×0.5), at most 2 plus one every two ranks at once. Closing the doors
sees those staying out. Travellers come from the peoples at peace with the colony (never the wild ones) and stay 2 to
5 days. Each has a name (in its people's tongue), its people and home site, a **purpose** (bard, scholar, mercenary,
pilgrim, merchant, envoy, wanderer), a **temper** (friendly, likelier the better its people thinks of you, or cold;
talkative or quiet) and an **enjoyment** (0..100) that moves each day toward what the hall offers: revelry, rank, songs,
instruments, and **3 feasts a day** from its store (`VisitorFeasts`; none to serve costs a lot). Cold travellers enjoy
less; one below 15 after its first day leaves early.
- **What they know** (one to three things the colony has not heard, `Tiding`): **places** (the road to a town of its
  people, the ruins of a fallen town), **peoples** (towns, folk, seat, wars, and how they regard you), **rumours**
  (treasures in a ruined sky keep, a people at war with you gathering warriors, a hostile one talking of war). Merchants,
  pilgrims and wanderers know places best, scholars and envoys peoples, bards and mercenaries rumours.
- **Telling:** each day a traveller may tell one thing: the likelier the more it enjoys itself, at full odds if friendly
  and talkative, half if one of them, rarely if neither. A told place is **revealed on the map** (`InnReveal` 32 tiles)
  and announced; a colony hears each thing once. A traveller who leaves takes what it never told.
- **Bards** add revelry and are listed among the performers. A friendly **wanderer** enjoying it 70+ when it leaves
  **stays for good** if a bed is free (a minor Chronicle entry). Welcoming travellers leans the colony toward open gates.
- **Historians ask them** of their people's past for the colony's libraries (section 1, Travellers at the inn as
  sources): the towns' foundings and falls, set down as foreign tomes.

### On screen
Inspect on a mead hall: **the inn** (revelry as a bar with what makes it, the doors: Open to travellers / Close the
doors), **performers** (each champion's art, skill and shows, who is on the floor now or watching; tips give gift,
practice and the last show; visiting bards), **instruments** (each kind in the colony's words, how many its crates keep,
how many play it, where it is made) and **travellers** (purpose, people, home, temper, an enjoyment bar, what each has
told, how much more they know, when they leave). Inspect on a colonist shows its art. `--demo=monuments --inn`
(`--civs=3` for travellers, `--monument-look=meadhall`) stages it: the hall open and merry, a horn and a drum in its
crates, travellers staying, performers practised.

**Saves:** snapshot 68 (open halls, revelry, each champion's shows, what each colony has heard, the travellers and what
they know); in the state hash; protocol 96.

**Next:** the peoples' bards singing their own histories; performers'
quality from skills; instruments as relics (the horn relic is the mead hall's already); performances at festivals of
other monuments; mercenaries for hire and envoys treating from the inn.

## 6b. Statues: the colony's people and history in stone (built: `Colony.Core.Lore.Statues`, `StatueText`)

A statue is a structure (`StructureKind.Statue`, the `PlaceStatue` command: cell, material, size, facing, and an order
that says what it should show). Haulers bring the stuff and a builder carves it (`Balance.StatueTicks` 900 for a small
one, `StatueGrandTicks` 3000 for a grand one). **Carving trains Artistry**, not Construction, and the carver's Artistry
sets the quality (level / 4, from 0 to 4). Carving over a standing statue replaces it, and removing one gives back
half its stuff.

**Stuff** (`data/statues.json`, 16 materials in six classes): stone (stone blocks), wood (planks), clay (terracotta),
glass, metal (copper, bronze, iron, silver, gold, aether-steel), gem (garnet, sapphire, ruby, emerald, diamond: the cut
gems; and mother-of-pearl). Each material has a word, a colour and a cost for small and for grand. A statue wholly of gems is very dear (16 cut gems small, 48 grand; pearl 20/60): gems are meant as a **garnish**. The Statue tool's Gem row (optional) sets `Balance.StatueGemSmall` (2) or `StatueGemGrand` (4) cut gems **as its eyes or in its base** (the Set in row): `PlaceStatue` carries the gem and setting in the blueprint's code (`Statues.Code` bits 9-14), and once the carving stands a second blueprint in its cell (`Constructions.PlaceGarnish`, the garnish stage, bit 15) asks for the gems; a builder sets them (`StatueGemTicks`, Artistry) and the design takes `Gem`/`GemSetting` (`StatueDesign.WithGem`). The portrait draws the gems in their colour, faceted with glints, in the face's eye samples (a beast with none: a row of studs round the base), and the description says so (`gem.eyes`, `gem.base`, `{gem}`). **Turning:** R while placing (a bar on the ghost marks its front), R / Shift+R over a statue with no tool, or Inspect's Turn buttons (`TurnStatue`, standing or planned). **Moving:** Inspect's Move button (or the move tool) has a hauler take it down, carry it whole and set it up elsewhere, the same statue (id, design, carver, quality, gem) in half the work of carving it and none of its stuff (people.md, Moving furniture); taken down, it is drawn lying on its back, or small in its mover's arms, and its destination as a bare plinth.

**What it shows** is decided when the carving is finished (`Statues.Design`), with a seed hashed from the tick and
the cell. You can order a specific subject: a living colonist, an animal kind, a god of the pantheon, a chronicle
moment, or something imagined. Left to chance, the colony's own people and history come first: colonists weigh 5,
moments 4 (picked by greatness squared), then gods, animals and imagined subjects 2 each. A moment carves who was in it
and the beast of a slaying (`ChronicleEntry.Beast`, saved since snapshot 71). Two subjects make a group of two figures.
A god takes a face mixed from its id and domain, in the look of the carvers' race. The design is a set of facts: the
figures (faces or beasts), which way the head turns (left, front or right), the base (square, round drum, stepped), an
inscription or none, the quality, the carvers' race, the sculptor and the tick. It is saved whole, and both the portrait
and the words are drawn from it.

**Descriptions in the carvers' voice** (`StatueText`; banks per race, dry ledger dwarves, catalogue aliens, tide kaijin,
with an "any" fallback). The text runs in this order: an opening by group and size; the turn or pose; a carved feature
(the shape of the beard, hair or crest, never its colour, so stone, gold and glass all agree with it); the second
figure; what it is about; the mood; the base; the inscription's words; a line on the stuff; the quality; the maker.
Every line names only facts the portrait also shows: turn, base, figures, inscription and size. Everything else (the
mood, what the sculptor meant, what the words say, the story) is left to what the image cannot show. Many phrasings
fit each portrait, and none contradicts it. Tests check this for every race, subject and 120 seeds.

**Portraits** (`TexArtStatues.cs`) use the colonists' portrait pipeline: the same raymarched heads (`FacePainter.HeadSamples`,
turned by the design's yaw) or the animal Inspect models, set on a base, then recoloured by the stuff: stone keeps the
face's split of tones, wood is all grain, clay all one body, metal shines, glass is pale and bright, gems are cut into
facets with glints. **One camera** sees base and figure: the base (square with a foot and cornice, a drum with rings, or
three steps) is a solid raycast per sample from the beast's own view height (its portrait pose, held to 8-16°; 7° over a
bust), so its top shows as the beast's ground does. A lone beast's base is turned by the beast's pose too (its body along an
edge), its top lit as a flat bright plane, its sides falling off with the light and every block's edges cut in, so it reads
as a solid from every turn. `--statue-sheet=PATH` paints beasts from every side into one sheet (dev-commands.md). A beast turns about the middle of its feet (`BeastFrame.Pivot`), set
on the middle of the base's top, at one scale for every turn (`FrameOf`: its reach either side, above and below over all
24 turns), so it stays planted as it goes round; the base is sized to its feet. Swimmers and spread-winged fliers
(fish, whales, squid, rays, jellies, birds in flight) are carved held up on a post over a smaller base. A beast's
samples take any covered pixel of their block when the middle misses (thin trunks, legs and wings never break off).
Small statues are drawn 40×44, grand ones 60×66; a lone beast and groups are wider (a beast 1.4× wide, 0.86× tall).
Each character covers 2×2 samples. A gem garnish on a beast is a row of studs under the base's cornice.

**Walking round it:** press and drag across a statue's portrait (in Inspect and the dev Statues tab: `StatuePortrait`) to
turn the picture round, toward the side you drag, any amount, back included; it keeps the angle you let go at, a double click sets it
back as it stands, and a faint `◄ 30° ►` in its corner says how far round it is. Only the picture turns: the statue in the world turns
with R or the Turn buttons. Each turn is a step of 15° (`TexArt.StatueTurns`, 24 round) painted once and cached (64
pictures kept); while one is being painted the nearest step already made shows, so a drag never waits. A step is the whole
picture composed again from that angle: each head raymarched at its yaw plus the turn (the back of the head included), a
beast's model rendered turned about its feet (at one scale, so turning doesn't zoom), a square base showing two
sides and widening across its corners, a drum its inscription going round with it (on a square base, on its front side),
and a pair of figures going round the middle of the base, whichever is nearer drawn in front. The light stays put. A
warm step costs about 2 ms for a small statue and 5 ms for a grand pair. The drag follows the mouse off the picture
and through Inspect's rebuilds (the turn and the drag are kept by design, not by the control), and the world under the
window never sees the click. `--statue-yaw=DEG` starts every portrait turned (the screenshot check; with `--statue-out`).

**In the world** (`StatueView`): small statues use one generic model per material class (stone a robed figure on a
plinth, wood a carved post, clay a squat figure on a drum, glass a crystal, metal a bust on a pedestal, gem a cut stone),
coloured by the material and instanced per material. Grand statues get a detailed model on a tall plinth: the animal's own mesh
in the stuff's colour, or a bust shaped by the race (dwarf beard and hair, alien vault, kaijin fronds). A planned statue
shows its bare plinth.

**Where:** Build > Structures > Statues (the Statue tool, with rows for stuff, size, subject and which); Inspect on a carved statue shows its portrait, description, sculptor and quality (`InspectStatue.cs`), on a planned one its size, stuff and what it was asked to show; Dev mode's
Statues tab is the sandbox (`docs/design/ui.md`); `--demo=statues`. **Saves:** snapshot 71 (the statues and their
designs, a chronicle entry's beast; 75 the gem and setting, the facing hashed), in the state hash; protocol 102 (105: the garnish and `TurnStatue`).

**Next:** statues as perks of monuments and as relics; the peoples
raising statues in their sites.

## 6c. Engravings: designs cut into stone (built: `Colony.Core.Lore.Engravings`)

- **The order:** Orders > Digging > Engrave, a box like Dig (with its priority). It takes only stone blocks and bare rock
  (not soil, ore, gems or bedrock) with a face open to the air beside or above, not engraved already
  (`Engravings.CanEngrave`); the rest of the box is skipped. `DesignationKind.Engrave`, sent by `DesignateBox`.
- **The work:** a colonist on Construction work walks up and cuts it (`Balance.EngraveTicks`, rock faces
  `EngraveRockTicks`: they are smoothed first; scaffolds for high ones as for digging). The tile stays. It trains
  **Artistry** (`Balance.XpEngrave`), and the engraver's Artistry sets the engraving's **quality**, 0-4 (level / 4).
- **One order, one composition** (`Engravings.Plan`, when the box is ordered): the engrave orders of the colony in the box
  are laid out as a whole, each tile's place kept (`EngravePlan`: the scheme, a role, its face, where it sits in its
  surface and its bay) until it is cut, then on the engraving. Each tile is a **wall** (a side open to the air: it joins
  the face whose run along it is longest) or a **floor** (open only above). Wall faces join by the tiles beside and above
  them in their plane, so a doorway splits a wall in two and a wall two or three levels high is one face. Each face gets
  **pillars** at its ends and between bays of the scheme's width (2-4), set out from the middle so the halves mirror,
  an odd count of bays so one is the middle (`Engravings.PillarColumns`), the middle tiles of it the **centrepiece**.
  Floors join by the tiles beside them on their level: the rim is **border**, its corners **rosettes**, the heart a
  **medallion** (1, 3 or 5 across as the floor allows), the rest **field**. A tile alone is a design of its own.
- **The look** (`EngravingView`, grown in the shader from the plan): each piece of a scheme is drawn from a pool of the
  cutting people's, picked by the scheme's seed, so two orders rarely look alike while a people keeps its own hand:
  - **Bands** (a wall's cornice along its top, its base along its foot, a floor's border; each picked apart): dentils,
    egg and dart, a key, scallops, bead and reel, a running scroll, a zigzag, a guilloche (two plaited strands), a rope,
    battlements, lotus leaves, rosettes. Dwarves lean to dentils, keys, battlements, ropes and zigzags; the sky people
    to egg and dart, scallops, scrolls, rosettes and guilloches; the Kaijin to scallops, keys, waves, lotus and zigzags.
  - **Pillars** with capital (a block, volutes, leaves under it, or stepped), shaft and base: fluted, twisted, banded,
    a chain of lozenges, a lattice, scales, a climbing vine or stacked drums.
  - **Niches** in each bay, three shapes a people: dwarves a chamfered panel, a stepped head or a lintel with ears;
    the sky people a round arch, a horseshoe or a trefoil; the Kaijin a flame (like a temple's bell window), a gable or
    a many-lobed arch. Through each a **frieze**: scrolls, a vine, runes, chevrons, a key, rosettes, a guilloche,
    lozenges, stars or waves; the running motifs turning about the wall's middle.
  - **Centrepieces** (the middle bay, and a floor's heart): a medallion, a sunburst, a tree of life, or the people's
    emblem (dwarves twin peaks under a sun, the sky people a crescent and a star, the Kaijin a whorl of water).
    Medallions and lone tiles fold eight ways: rings, petals, lattice bands, spokes, waves, eight-point stars, chains of
    interlaced rings, lobes.
  - **Floors:** the border band, corner rosettes, knots of four loops or whorls, and a carpet across the field:
    dwarves lozenges, basketweave, slanted brick or keyed squares; the sky people interlaced rings, a flower of life or
    stars; the Kaijin scales, waves (seigaiha), hemp leaves or tortoiseshell.
  - A wall's top shows its cornice seen from above, a boss over each pillar.
- **Quality** decides how much is cut: a novice's is plain outlines; motifs in the bands from quality 1, flutes, the
  base's motif and the frieze from 2, volutes, a second line in each niche and richer lattices from 3; a master's
  (quality 4) adds a keystone and is inlaid with gold, its lines finest. Each engraver cuts at its own hand, so a wall
  cut by several shows who cut what. Grooves are dark with a lit lip over the stone's own colour; only faces open to the
  air and under the view's cut are drawn.
- **Grandeur:** an engraved block or rock face bounding a monument or court, and an engraved floor under it, adds
  `Balance.EngraveGrandeur` + `EngraveGrandeurPerQuality` × quality to its Materials (`Folk.GrandeurParts`).
- **Lost with its stone:** dug, caved in or taken down (`VoxelWorld.GroundLost`).
- **Saves:** snapshot 92 (in the order cut), 93 (each engraving's place and the plans waiting for an engraver), in the state hash; protocol 126, 129 (compositions). `--demo=works --works-look=engrave` (`--engrave-skill=N`).

**Next:** engraved scenes from the chronicle (as DF's), engravings counting toward homes' quality.

## 7. Ambitions: goals that aren't winning

- **A dream per champion:** forge a mythic relic, stand on a sky island, write a great work, avenge a friend, found a
  guild, hold a seat on the council. Fulfilling it gives a large lasting gift, often an epithet, and a Chronicle entry.
- **Aspirations the player picks** (never win conditions): *a city in the clouds*, *a library of a hundred works*,
  *peace with every people*, *a hall under the sea*, *a festival every season*. Kept in a Deeds book beside the
  Chronicle.

## 8. Smaller flourishes

- **Medicine with personality:** an infirmary and a healer champion; injuries heal over days and some leave **scars that
  become traits** ("One-Eyed"). Lost limbs are replaced by prosthetics, a skin with the same rules: rune-iron limbs for
  dwarves, cybernetics for aliens, coral grafts for kaijin.
- **Naming:** halls, roads, districts and eras named by the player, shown on the map and in the Chronicle.

---

## Order

1. **The Chronicle** (phase 1 built), the calendar, works of the chronicle, epithets and heraldry, ways, the council (built); the
   library as the root of learning grows alongside skills and knowledge.
2. **Ambitions**, beside the council.
3. **The Inn** (built: performers, instruments, revelry, travellers at open doors); **Faith** (built: the pantheon, believers, temples, sacrifices, hidden boons).
4. The flourishes as they fit. Epithets by mastery, performers' quality and tomes that teach wait on **skills and
   knowledge** (`bible.md`).
