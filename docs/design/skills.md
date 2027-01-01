# Skills

What a colonist is good at, learned by doing the real work. More than RimWorld's dozen, fewer than Dwarf Fortress's
hundred: a skill earns its place when it covers a whole kind of work that a player would staff differently (no
persuasion / judging intent / intimidation splits: one Speech covers talk, while interviewing, bartering and diplomacy are
work of their own). Code: `Agents/SkillBook.cs` (the book,
loaded from `data/skills.json`), `Agents/ColonistSkills.cs` (a colonist's experience, learning, the fight rolls);
numbers in `Balance.cs` (Skills). The Skills tab (`game/scripts/ui/InspectColonist.cs`) shows them group by group.

## The skills (`data/skills.json`)

| Group | Skills |
|---|---|
| Labour | Mining, Woodcutting, Farming (aliens: Hydroponics, kaijin: Kelp-tending), Foraging, Construction, Dowsing (Sounding / Current-reading: a reading of the rods at a fresh spot, by its score; world.md, Dowsing) |
| Crafts | Carpentry, Masonry, Smelting, Smithing (Fabrication / Bronzework), Tailoring, Cooking, Alchemy (Chemistry / Tide-brewing), Artifice (Engineering / Clockwork), Jewelcraft, Artistry |
| Learning | Scholarship (Research / Tide-lore), Teaching |
| Care | Medicine (Field medicine / Salve-craft) |
| Performance | Music (Shell-music), Singing (Tide-song), Poetry (Verse), Dancing, Storytelling (tales and jokes) |
| Tavern | Brewing (Fermentation / Kelp-brewing), Hospitality |
| Combat | Fighting, Archery (Marksmanship) |
| Social | Speech, Leadership (Command), Interviewing, Bartering (Negotiation), Diplomacy |

Each has an id, a name (and a name per race where the race calls it something else: thematic skills only), a group, a
`trains` line (how it is learned, on its tip) and a `does` line (what it does).

## Levels and learning

- **Experience to level:** `XpFor(L) = SkillXpScale (40) x L x (L + 1)`: level 1 at 80, 5 at 1200, 10 at 4400, 20 at
  16800. Levels 0..20 with words (`SkillBook.LevelWord`): untried, novice, apprentice, competent, skilled, proficient,
  expert, accomplished, master, grand master, legendary. Reaching 10, 15 and 20 is told.
- **What a level does:** work at `Speed(L) = 0.85 + 0.0325 x L` (0.85 untried, about 1.0 at 5, 1.5 at 20) for every
  job its skill covers (`SkillPace` in `StartWorking`); a blow lands at `HitBase + HitPerLevel x (mine - theirs)`
  (0.5..0.98, less for poor sight) and hits `DamagePerLevel` (2%) harder a level; medicine tends better
  (`0.3 + 0.035 x L`); speech warms conversations (a step per `SpeechPerStep` levels, never more than doubling a warm
  word, never turning a sour one sweet); leadership makes drafted squadmates within `LeadReach` strike `LeadPerLevel`
  harder a level; a performer's show is better (`Inn.Skill`: 40% of its gift + 3 a level of its art: more revelry);
  a hall's keeper's hospitality makes travellers enjoy their stay a point more a level (and tell more); the colony's best
  trader on Trading work shaves the peoples' asks and raises their bids `BarterPerLevel` (1%) a level
  (`ColonySim.BarterLevel`); a council seat is held better by its two skills (`data/council.json` `skills`: the first counts
  double; `Council.Effect` runs from `SeatFloor` 0.5x untried to `SeatCeil` 2x legendary, so its gift and duty scale with them); interviewing, poetry (composing songs) and brewing go faster.
- **Learned by doing** (`Colonist.Learn`): finishing a dig (`XpDig`), a felled tree (`XpChop`), a gathered plant
  (`XpGather`: Farming in a field, Foraging in the wild), a sowing (`XpSow`); a build or a batch of crafting by its
  work ticks (`XpPerWorkTick`); a works step (`XpWorks`: an interview teaches interviewing, study scholarship, composing a song poetry, a tome
  scholarship, a painting artistry); a statue carved (a build that trains Artistry, not Construction: `ColonistSkills.TaskSkill`); an engraving cut into stone (Artistry, `Balance.XpEngrave`; the engraver's level sets its quality: culture.md, Engravings); a statue or station taken down and set up again to move it (Construction, by those steps' ticks; the carrying teaches nothing: people.md, Moving furniture); a blow struck or taken in a real
  fight (`XpBlow`, `XpBlowTaken`, x danger); a tending (`XpTend` + severity); a conversation (`XpTalk`, both speakers);
  a council seat's duty done (never sitting in it: the Steward's daily tally of goods that moved, `XpLedgerGood` a good:
  bartering; the Warden's muster against a real war band, `XpMuster`: leadership; a commissioned work set down,
  `XpCommission`: scholarship; an envoy answered, a pact proposed and made, `XpTreat`, a haggle, `XpHaggle`: diplomacy; a band
  of newcomers welcomed or turned away, `XpWelcome`: the Hearthkeeper's leadership); a show at the mead hall (`XpShow`, by its
  crowd); a traveller fed at a hall it keeps, a show in it (`XpHost`, `XpHostShow`: hospitality); a load of an agreed
  deal carried (`XpTradeTrip`: bartering); wine brewed (crafts: `berry_wine`); a squadmate's blow near its leader
  (`XpLead`); a console worked (`XpOperate`: Artifice; building a console or a net trap trains Artifice too, not Construction). Learning is faster for the learned (+10% an education level) and for its gifts.
- **Which skill a recipe trains** (`SkillBook.ForRecipe`): `crafts.stations` (by full station id), else `crafts.items`
  (the output item), else `crafts.categories` (the output's tech-tree category; every category must be listed: the
  loader throws otherwise).
- **Aptitude:** each colonist has two gifts (x1.5) and one slowness (x0.5), from its id (`Gifts`), marked ★ and ▾ on
  the tab.
- **Starting skills** (`RollSkills`, on its first tick): mostly 0-1, now and then 2-3; more in the group of the labour
  it likes (+1..4), +2 for gifts, + its education in crafts and learning; a people's champion is a fighter (+2 +
  education fighting, +1 + education archery); a born performer (the inn's gift) + gift/15 at its art; capped at 12. Children born in the colony start at nothing.

## No easy ways up

Dwarf Fortress's danger rooms (recruits sparring forever against spinning spears) taught us: a skill must cost what it
is worth. The rules, for every skill and every new way of learning one:

1. **Only the real thing teaches.** XP comes from finishing real work with a real result (a tile dug, a batch made, a
   wound tended), never from standing at a station, pressing against nothing, or work that is thrown away.
2. **Practice wears thin within a day.** Each skill's gains that day fall off as `1 / (1 + today / SkillDailySoft)`
   (300): a day of nothing but one skill teaches about half what the same work spread over days would. Grinding is
   allowed, just poor.
3. **Fights teach by danger.** A blow's lesson is x the foe's danger against you (`Danger`: their fighting skill over
   yours, a third for a foe who isn't fighting back; a beast by its damage and health): bullying the weak, the bound or
   a hare teaches next to nothing. The struck-down can't be struck.
4. **Training stations are capped.** A station that exists to practise (the war hall's sparring ring) names a `cap` in
   `crafts.stations`: it teaches only the basics (fighting to 5). Beyond that, only real fights.
5. **Tending needs a real wound.** Doctors learn per severity tended; there is nothing to tend on a whole body, and
   self-binding teaches half.
6. **Talk teaches once per conversation**, not per word in passing; council seats teach only by their duties (a still store, a quiet border and an empty road
   teach their councillors nothing).
7. **Shows teach by their crowd.** Before a full house (`ShowFullHouse`: champions revelling and travellers) a show
   teaches `XpShow`; to an empty hall a tenth (no rehearsing to the walls). A keeper learns only from travellers fed and
   shows watched.
8. **Trade teaches by goods carried** for a deal the other side agreed to, never by proposing.

## Adding a skill (or teaching an old one somewhere new)

When a new system adds work, it names the skill that work trains, or adds one:

1. Add the skill at the **end** of `skills` in `data/skills.json` (experience is saved by index: never reorder or remove;
   retire a skill by leaving it). Give it a group, `trains`, `does`, and a name per race if it is thematic. A new group
   goes in `groups` (the tab shows groups in that order).
2. If code must reach it by id, add it to `SkillBook`'s coded ids (the loader checks they exist).
3. Hook the learning where the real work finishes: `Learn(sim, skill, Balance.XpSomething)`, with the XP in
   `Balance.cs` (Skills), or let `LearnFromWork` pick it up through `TaskSkill` (a new `ColonistTask`) or
   `ForRecipe` (a new station, item or category in `crafts`).
4. Hook what the skill does: usually work speed (`TaskSkill` covers it once the task maps to the skill), else a
   quality or chance beside the existing ones.
5. Check it against **No easy ways up** above: if the work can be repeated without a real result, cap it or tie its XP
   to what it produced.
6. Starting levels come free from `RollSkills` (by group); add a rule there only if some people should start better
   (as champions do at fighting).
7. A new work type (`Work`) goes at the end of the enum, bumps `WorkTypes`, gets a name in `WorkNames`, a `LaborOf`
   and a skill (as Medicine did); old saves read one fewer priority (`SnapIO.Before`).
8. Tests: the skill trains from its work (`SkillTests` has the pattern), and the whole-book test still passes. Update
   this table.

## Saves and determinism

Experience per skill, the day's practice and its day are in `SnapSaveSkills` (snapshot 70), hashed in `SkillHash`. A
save made before skills were added keeps its count; on load the new ones get starting levels (`FillNewSkills`).
Starting rolls and gifts are hashes of the colonist's id; nothing reads names.
