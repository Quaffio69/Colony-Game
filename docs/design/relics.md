# Relics

Named, one-of-a-kind things worth fighting over: blades, bows, mail, grimoires, crowns, beds that keep their sleepers
young. A relic is not an item in a pile (piles are anonymous counts); each one lives in its own registry
(`Colony.Core.Relics`) with a name, a maker, a rarity, a quality, a few rolled traits and a story of where it has been.
They are rare by design: a world of three peoples with an ancient history holds a handful, and only a few mythics
ever exist.

## How one is made (`Relics.BeginCommission`, `FinishCommissions`, `Make`)

- **Only at a monument, only by a skilled hand.** A monument of rank II or more whose keeper (a colonist, never folk)
  has some education can be *commissioned*: the store pays `RelicCost[rank]` of its good, and after `RelicWorkDays`
  the keeper lays the finished relic in the monument. One at a time per monument, then a `RelicCooldownDays` rest
  (doubled for libraries: tomes are rarer). The command is `CommissionRelic(cell)`; the Relics window lists every
  monument with its button or what it still lacks.
- **The monument decides the kind** (a weighted pick from the kinds it makes):

  | Monument | Makes |
  |---|---|
  | war hall | sword, axe, spear, bow, armour, shield |
  | library | tome (grimoire / star codex) |
  | gallery (monument) | crown, bed (canopy bed / dream pod) |
  | mead hall | horn |
  | temple | chalice, idol |
  | guild hall | lantern, hammer |
  | garden | staff |

  Every kind has a name per race (`RelicKindDef`); a relic's own name is made in its maker's tongue (dwarvish
  compounds, alien designations) in one of three forms, with an epithet for legendary and mythic ones.
- **Peoples make them too** (`Relics.CivDay`): each day a civilization monument of rank II+ with the store has a
  `RelicCivChance` (halved for libraries) of a relic made by the site's best-educated champion; it goes into the
  site's treasury and is taken up by its champions. This runs through world-generation history, so an old world
  starts with relics already abroad.

## Left in the old keeps (`Relics.PlaceKeepRelics`)

The ruined keeps on the sky islands (`world.md`; the bible's "old keeps of the air") hold a few relics their vanished
lords left behind, laid once when the world is made (before the peoples' history runs): none, one, two or three to a
keep (`KeepRelicOdds`: 30/42/20/8%). They lie loose (`RelicPlace.Ground`) on the keep's ground floor, on its upper
floor beside the head of its stair, or in a standing tower's room (`SkyKeep.RelicSpots`, every one reached from the
gate). Only the low tiers: storied, fabled a fifth of the time (`KeepFabledChance`), of fine or superior quality, of any
kind (weighted as made); named in the stone-builders' manner by the keep ("Corwick's Answer"), made "by the lords of
Corwick", with no people of origin, so nobody covets them. Hidden with their island until it is found (no motes, no
name, not listed in the Relics window); a colonist who climbs up and steps beside one takes it up like any loose relic
(draft one and walk it there). Every roll is a hash of the seed and the keep.

## Rarity and quality

Four tiers, each four times rarer than the one below (weights 64 : 16 : 4 : 1), lifted a little by the monument's
rank (`RelicRankLift`):

| Tier | Colour | Traits | Worth | Notes |
|---|---|---|---|---|
| Storied | green | 1-2 | ×1 | one trait known from the start |
| Fabled | blue | 2 | ×4 | |
| Legendary | violet | 3 | ×16 | at most `RelicLegendaryMax` in the world; its making is told to everyone |
| Mythic | amber | 3 + one strange power | ×64 | at most `RelicMythicMax` (3); past a cap a relic comes out a tier lower |

Quality (fine, superior, exquisite, masterful, peerless) comes from the maker's education and the monument's rank;
it lifts trait strengths and worth (`Relic.Worth` = kind worth × (1 + ½(q−1)) × 4^tier).

## Traits (`RelicData.Traits`)

Each kind has a pool; a relic rolls distinct traits from it, each with a strength 1-5 (some are simply there).
Traits are shared across kinds where it makes sense (fleet armour and a fleet staff) and many are not. A colony's
own relic shows only omens at first ("It drinks.") and reveals one trait every few days it is held
(`RelicRevealDays`, slower for the mythic power).

- **Arms:** flame (burns through armour), frost (slows), storm (blows leap to another foe), thirst (heals the bearer),
  keen, swift, far-reaching, doom (the felled die more often), mercy (the felled never die), hunger (stronger for every
  life it has taken), echo (blows land twice), stagger.
- **Armour and shields:** ward, fleet, thorns, mending, undying (a felling blow leaves the bearer standing, once in a
  while), phantom (blows pass through).
- **Carried (tomes, crowns, horns, lanterns, staves...):** insight (learns), mending word (heals allies near),
  sunfire (sears foes at war), farsight, tongues (every people warms to the colony), clarity (works faster),
  wakeful, sated, joy, command (allies near strike harder).
- **Laid in a room (beds, idols, chalices):** restful, dreams, sanctuary (the wounded never die), pilgrimage
  (grandeur), hallowed (foes strike softer).
- **Mythic only:** second dawn (its bearer never dies and rises whole), hollow step (steps through stone to its foe),
  unmaking (shatters the foe's gear), wither (foes nearby wither), starfall (a star falls on the foe once a day),
  beckoning (wandering champions come), gilding (gold at its feet each dawn), thousand cuts (each blow strikes every
  foe in reach).

## Bearing and keeping (`RelicsTick.Prepare`, `ColonistRelics.cs`)

A relic is somewhere (`RelicPlace`): borne by a colonist, laid in a room, kept in a site's treasury, lying loose, or
lost. A bearer uses its best weapon, body and shield relic by worth (a two-handed weapon leaves no hand for a shield)
and every carried relic; a weapon or armour relic fights as its base gear and more. Installed kinds work where they
are laid (a bed for whoever sleeps in it, an idol for its room). Every enshrined relic adds `RelicGrandeur[tier]` to
its monument's grandeur (folk see a relic). Commands: `HandRelic` (the Relics window's Hand to… list of champions who can bear it, or Inspect's Gear tab: Give a relic, Bear it), `KeepRelic` (enshrine or set in a room),
`GiveRelic` (back to a people).

## Fought over (`Relics.Felled`, `DropAll`, `Strew`, `Surrender`, `Return`, `CivDay`)

- A bearer struck down drops what they bear; a loose relic is taken up by the nearest bearer who passes. A foe at war
  standing in a room loots what is enshrined there.
- A ruined or taken site strews its treasury on the ground; a peace on the victor's terms surrenders the loser's relics.
- **Covet:** every `RelicCovetDays` a people's grudge against whoever holds one of *its* relics deepens by the relic's
  tier: a minor, steady reason to war. Giving one back warms them (`RelicRegardPer`, more for their own, and their
  grudge is halved).
- **Spent:** a relic the colony holds can be spent in a mending rite at an alchemy circle to make a colonist whole, lost
  limbs and all (`Relics.Spend`; `injuries.md`, Lost parts grow back): gone for good (`RelicPlace.Lost`).
- Every relic keeps a story (made, borne, felled with, lost, taken), up to `RelicStoryMax` lines, the making always kept.

## On screen

- `RelicView`: every relic on the map sheds motes of light in its rarity colour (more, larger, longer-lived the rarer;
  legendary and mythic ones shine through walls, a mythic also casts light) and carries its name in that colour
  above it; names stack over a bearer. A rarer name shows from further off (a mythic's from anywhere), so the few
  great ones can be followed across the land.
- The hover card lists the relics a colonist bears and a room keeps, and a commission in the making.
- The Relics window (Stats views): commissions, yours, lying loose, abroad (where each is, by whom), traits (omens until
  revealed), story; Look, Hand, Enshrine and Give back.

## Saves, hash, determinism

The registry, commissions and per-room cooldowns are a "relics" snapshot section (v41+) and part 27 of `StateHash`.
Every roll is a hash of (tick, ids, salt); nothing decides by names.

## Balance (`Balance.cs`, relic section)

`RelicMinRank`, `RelicMinEducation`, `RelicCost`, `RelicCooldownDays`, `RelicWorkDays`, `RelicCivChance`,
`RelicRankLift`, `RelicMythicMax`, `RelicLegendaryMax`, `RelicRevealDays`, `RelicCovetDays`, `RelicRegardPer`,
`RelicGrandeur`, `RelicStoryMax`, `KeepRelicOdds`, `KeepFabledChance`.

## Next

- War aims: a people may march for a coveted relic in particular (today it only feeds the grudge).
- Envoys demanding a relic as tribute; relics as trade goods.
