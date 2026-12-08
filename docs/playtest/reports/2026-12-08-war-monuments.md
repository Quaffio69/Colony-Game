# Playtest: war, monuments, peoples (2026-12-08)

Played by Claude through `tools/Colony.Playtest`, seed 12345 at 512, with the menu's default neighbours (two
civilizations, four wild sites, normal, established). Three games:

- **war:** a normal colony that declared war on its nearest people (Sul'ta, 116 tiles north) on day 10, then lived
  with them: raids, a siege, ransom, peace, tribute demands, and Sul'ta declaring war back on day 47. 67 turns, 55 days.
- **lab:** dev mode, seven founders in plate with swords and iron shields, marched on Taeara Array (rank II, 350 folk)
  to try a siege, captives, prison labour and slavery.
- **mon:** dev mode to stand up two halls, a mead hall and a temple, then real time: folk, tiers, perks, festivals, a
  keeper, ranks I to III, a gift, pacts, an envoy and trade.

Most fixes went in during the games (two commits); later turns ran on fixed code.

## 1. The harness couldn't test any of this

- Playtest worlds had no civilizations at all (`CivSettings.None`), and there were no orders for diplomacy, war,
  levies, captives, ransom, trade or gifts. **Fixed:** `new` takes `civs= wild= difficulty= history=` (default: the
  menu's), the report has a Peoples section (the Peoples window as text, plus foreigners within 60 tiles), the map marks
  foes `E`, other peoples `A` and captives `P`, and `parley`, `envoy`, `offer`, `accept`, `reject`, `depot`, `waraim`,
  `draftone`, `callevy`, `levy`, `captive`, `ransom`, `prison`, `dev`, `spawn` exist, plus a `wares SITE` command.
- The report listed every civilization's rooms, farms and champions as the player's. **Fixed.**
- `reference.md` never listed the cultural sites' stations (no way to build a monument without guessing part ids), and
  its brief said guilds need 5 batches (it's 20) and described monuments as display cases. **Fixed.**

## 2. Bugs and immersion breakers found (fixed)

**Famine**
- **Kitchen deadlock (critical):** the flour crate ran dry and haulers refilled it with grain. With two grain crates
  and no flour crate, the millstone's output filled with flour and the ovens never baked again. The colony starved
  beside 1,800 grain and lost 10 of 16 colonists in a day. Now a duplicate crate (or one holding goods the room doesn't
  need) is cleared whenever another needed input has no crate.
- **Output crate deadlock:** grain set down in the millstone's output crate (on a save/load) blocked the flour. With
  the stores full it was never moved. Odd goods in an output crate are now cleared, onto the floor if need be.
- **Food never came first:** workers try rooms in the order they were built, so the carpentry (built first) always
  won. The colony starved with grain, flour and charcoal in the kitchen crates while 79 wooden shields piled up. A
  colony under 3 days of food now works food machines first.

**War**
- A band of two (1 champion, 1 levy) "laid siege" as a host and sacked the heart. A host now needs 4+ fighters;
  smaller bands raid.
- That band of two then carried off four downed colonists, including the only Scholar, after it had already fallen
  back. A band now carries off at most one captive per member.
- After a battle at an enemy site, the colony's **haulers** walked 100 tiles in alone to fetch dropped bows, spears and
  bread. They were struck down, and a prison labourer sent on the same errand was "freed by his own people". Workers
  now leave loose goods near an enemy site alone, unless the colony is besieging it.
- Sul'ta accepted peace on the spot and handed back all four captives, though it had lost nobody. A winning people now
  has zeal against peace (−4 for each colonist it took, −10 for each sack of the colony's heart), and says "they think
  they are winning" when it refuses.
- A champion's ransom cost 30 grain. `RansomPer` is now 150 marks (450 for a Scholar).
- Sack message read "0 of its store is spent". It now lists only what happened. "1 levies" is now "1 levy".

**Peoples**
- The colony's folk left **every day** for whichever people had the highest tier: a hold 300 tiles off, a wild pip
  hive, and the very people at war with them. Folk now go to a people only if it is near (a site within 100 tiles of a
  hall), not wild, not at war with them, not hostile, and has no border pact with the colony.
- Eredbek founded Morbarak on rough ground. Its rolled hall never fit, so it stood empty and was abandoned 14 days
  later. That happened again later in the same game. A site now falls back to a small 5x4 hall.
- Two wild sites were both named "The Lumop Colony", and two colonists were both "Kora". New site names are unique in
  the world, and a colony's living people never share a name.
- **Trade prices:** a cut diamond cost a fifth of a rough one, and regalia less than the gems in it. A made good is now
  worth at least 1.3x its inputs.

**Monuments**
- A full store stopped the stations, but the next rank needs "made in all". Ranks therefore waited on the player
  spending, and once perks were bought to the rank cap the only sink was festivals. Now the stations work on while
  short of the next rank's making (the surplus is lost but counted, as at the peoples' sites).
- A full monument said "waiting for workers". It now says "store full", with what to do.
- "Its perks go to level II" (they only *can* be bought to II). The keystone ask now says it is asked for once the rest
  is met.
- "Folk leave Hall #72, short of light" named a next-tier need. The real cause, clothing, is now named.
- "Folk wait on the road: no way leads to your halls" showed for days while folk walked in. The route map reads closed
  while it is being redrawn or lacks a gate. The warnings (HUD, hall window, chronicle) now check whether the arrival
  spot and a hall are actually connected.

## 3. Found, not fixed (design calls or larger work)

1. **Colonists arrive at a fight one by one.** Drafted and marched, they trickle in and are struck down singly: one
   rank II champion downed five. In a clean test, ten unarmed colonists beat that champion with no losses. A squad
   that gathers before engaging (a rally point, already on the monuments list) would fix it.
2. **A failed assault can empty the colony.** A site's own defenders carry off any number of downed attackers. Seven
   armoured colonists lost to Taeara's 20 levies and all seven were taken, leaving a colony of nobody until settlers
   came. Faithful to "colonists are costly to lose", but harsh. Consider capping defenders' carry-offs too, or a
   retreat order.
3. **Captives walk to the prison alone,** 100+ tiles from the battlefield, unescorted. They should follow the squad.
4. **Hall crates compete with starving colonists for bread.** Early on the hall's crates took bread while colonists
   starved. Halls could yield food first when the colony is short.
5. **Painting a room over a one-level slope** splits it into several rooms at different levels, and `walls` plans only
   part of the outline (9 of 26 edges). Adjacent halls painted separately merge into one.
6. **The War Hall's rank I chain is deep** (a spear needs planks and stone, and a carpentry with a third crate). It made
   0 glory for 25 days in a normal game.
7. **Thin trade at some sites:** Khazmok Deep, a rank III hold, sells only grain.
8. **Combat numbers:** a 7-strong plated squad can't take a rank II site (20 levies turn out). This matches the
   design note that a take needs a big, fed squad.

## 4. What worked

- Diplomacy reads well: a 100-bread gift took Eredbek from Neutral +18 to Friendly +43. A border pact was agreed at
  once, an envoy offered a trade pact a day later, and the caravan came and went within the day.
- Tribute demands, refusals and their cost in opinion led naturally to Sul'ta declaring war on day 47, after the
  truce.
- Monument ranks, perks, festivals and keepers work end to end, and the next-rank list tells the player what to do.
- An emptied colony recovers through settlers.

## 5. Top suggestions

1. A squad rally: drafted colonists gather at a point and move together (fixes most early combat losses).
2. Escort captives with the squad, or have them wait to be collected.
3. Halls yield bread to colonists when food is short.
4. Make sloped painting forgiving (one room across a one-level step, or a clear warning).
5. Give every site at least two or three wares beyond grain.
