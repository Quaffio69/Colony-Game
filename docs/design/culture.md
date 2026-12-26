# Culture: what makes a colony itself

How a colony gets character beyond its name and race: its history, its heroes, its customs, its government, its gods,
its inn and the music played there. Picked by the user in December 2026 from a pitch. Built so far: **the Chronicle**
(phase 1, below). Everything else here is design.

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
- **Memories:** a colonist remembers what its colony lived through since it joined (`Colonist.Joined`, the one thing
  stored per colonist), and what it took part in (the entry's subjects). At leisure a colonist may bring one up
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

### Next for the Chronicle
- **Written works.** Library keepers write entries up into named tomes ("The Fall of Brannoc at Ashford, set down by
  Ilse Tallow"): items with identity like relics, traded, stolen, lost, read (teaching knowledge, below). A people will
  pay well for the story of its own war.
- **Art showing real events.** Gallery works and engravings depict entries ("a carving of the drowning of the lower
  forge"), shown in Inspect.
- **Songs and tales.** Performers at the inn (section 6) tell entries as stories and songs.
- **The peoples' chronicles.** Each civilization keeps one too (foundings, wars, great works), readable in the Peoples
  window (`roadmap.md`, Civilizations: History).

## 2. Epithets and heraldry

### Epithets
Names earned by **great skill or great deeds**, and only those: they should read as a legend's name, never as a chore
done once.
- **By mastery** (needs skills, see `bible.md`): *the Hammerer* (a master of the forge), *the Learned* (a master of lore),
  *the Builder* only for one who raised a great work, *the Golden Voice* (a master singer).
- **By what they lived through:** *the Ironclad* (took and survived a great deal of damage), *the Twice-Fallen* (struck
  down again and again and always rose), *the Unbroken* (came back from captivity).
- **By deeds:** *Basilisk-Bane* (slew a great beast), *Kinslayer* (killed a champion of their own race in war), *the
  Avenger* (slew the one who killed a friend).
- Thresholds are high on purpose, so a colony of a dozen champions has two or three epithets, not twelve. One per
  colonist (a better one replaces a lesser), written to the Chronicle when earned, shown in Inspect, talk and tomes.
  Words per race where the theme differs (a dwarf *the Hammerer*, an alien *the Fabricator*).

### Heraldry
A banner each colony designs (or rolls): a field, a division and a charge from a set per race (an anvil, a rune, a
star, a ship, a wave). Shown on halls, squads, caravans, the culture border, the Peoples window and on tomes and relics
made there. The civilizations roll theirs. In multiplayer it is how colonies are told apart at a glance.

## 3. Ways: customs that make each colony different

At founding, then at milestones (a monument's rank, population marks), the player picks customs, each one side of a
pair:
- *Entomb the dead / Burn the dead*: crypts and ancestor relics, or pyres and ash-glass.
- *Elders rule / Masters rule*: whether seniority or skill wins council seats (section 4).
- *Open gates / Closed gates*: more visitors and migrants, or defence and regard.
- *Feast days / Fast days*, *Oaths of craft / Oaths of war*, *Hoard / Give*...

Each custom is a small rule nudge, a few names, and a festival or two. Some drift from play: a colony that trades a lot
leans toward *Merchant ways*. The peoples already have culture weights (`data/peoples.json`), so customs feed their
regard: shared ways warm, opposed ways sour. Customs belong to the colony, never the race. Data: `data/customs.json`.

## 4. The Council: governance through champions

Offices held by colonists: **Steward** (production), **Warden** (defence), **Loremaster** (learning, the library),
**Envoy** (the peoples), **Hearthkeeper** (halls and folk). Later a **Crown**, once the colony is great enough and holds
a crown relic.
- **Gifts:** each seat gives a gift colony-wide and leadership over the folk crews of its field (the bible's
  "leadership bonuses for the folk they oversee").
- **Petitions, not punishments:** office-holders ask for things ("The Warden asks for a war hall at the east pass", "The
  Loremaster wants the lost tome of Aelmere from the sky keep"). Meeting them earns renown and a Chronicle entry;
  ignoring them costs only the reward.
- **Edicts** the player issues through a seat: a Week of the Forge, a curfew, a levy on a hall, a day of mourning.
- **Succession:** when a holder dies the colony's Ways decide who follows (elders or masters), which is a story, not a
  menu.

## 5. Faith: one pantheon, many believers

### The gods
World generation rolls a pantheon of six to eight gods, each with a domain (forge, harvest, sea, sky, war, lore, death,
the hearth), a temper, and a **preferred sacrifice**: iron, gems, weapons, feasts, tomes, relics, even folk. Every race
worships the **same gods under its own names and looks**, the reskin rule turned into lore: the dwarves' Forge-Father is
the aliens' Prime Engine is the kaijin's Ember Under the Wave. Two peoples sharing a god is a diplomatic hook.

### Believers, sects and outliers
- **Each colonist has a faith of their own:** a god and a devotion. No colony is one faith: there are sects, converts
  and the odd outlier, and colonists talk (and sometimes quarrel) about it.
- **Temples choose the colony's favoured god.** A temple is dedicated to a god when built (the temple monument kind,
  with a dedication). Each temple pulls the colonists about it toward its god, harder the greater its grandeur (the
  grandeur score monuments already have) and its rank. Several temples to several gods make a colony of sects; one great
  cathedral makes most of it devout to one god, with a few holding out.
- **The favoured god** is the one with the most devotion in the colony. It gives the colony's festivals, omens and
  boons their flavour.
- **Sacrifices** at a temple's altar in its god's preferred offering buy favour: boons (a good harvest, a forge that
  burns hotter, a storm on a war band) and omens tied to the sky layer (an eclipse, a comet, a storm over an island).
  A god that wants folk asks the colony how far it will go.
- **Across borders:** faith drifts along culture borders, a pressure with no war in it.

## 6. The Inn: the world comes to you

An inn (a tavern for dwarves, a cantina for aliens, a teahouse for kaijin) draws **visitors** from the world's sites:
bards, scholars, mercenaries, pilgrims, envoys, merchants, and now and then a wandering master who might join (the
bible's recruiting events).

### Visitors on the Inspect screen
Each visitor is a person with a page: name, people and home site, what they came for, how long they stay, their temper
(friendly or cold, social or quiet), how much they are enjoying the inn, and **what they know**. Inspect shows all of
it, with what they have told you so far.

### What they tell
Friendly, social visitors at an inn they enjoy share what they know:
- **Places:** the locations of distant sites, ruins, sky keeps, caverns and relics, revealed on the map.
- **Peoples:** a distant civilization's champions, strength, monuments, wars and how it regards you.
- **Rumours** that become goals: "a fabled blade lies in a keep on the cloud north of the lake", "the Ashkin are
  massing". Rumours lead to expeditions, and expeditions to Chronicle entries.

How much they tell rises with the inn's enjoyment (drink, food, comfort, decor, performers) and their temper; a cold
or bored visitor leaves with what they knew.

### Performers
Performances are what make an inn enjoyable: **singing, dancing, poetry, storytelling, comedy and instruments**. Players
can be visitors or colonists who are good at it (skills). Storytellers and singers tell the colony's Chronicle entries
and the peoples' histories, so a colony's legends spread. Performances also fill festivals at monuments.

### Instruments
At least two per race, made in workshops, played at the inn and festivals:
- **Dwarves:** the rune-horn, the anvil drum, the stone harp.
- **Aliens:** the resonance harp, the pulse drum, the lumen strings.
- **Kaijin:** the shell koto, the tide drum (taiko), the reed flute.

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

1. **The Chronicle** (phase 1 built), then epithets and heraldry.
2. **Ways.**
3. **The Council** with petitions; ambitions beside it.
4. **The Inn** with visitors, performers and instruments, then **Faith**.
5. The flourishes as they fit. Epithets by mastery, performers' quality and tomes that teach wait on **skills and
   knowledge** (`bible.md`).
