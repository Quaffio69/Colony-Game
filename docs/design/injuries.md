# Injuries

Wounds to parts of the body, blood, pain, tending, infection, lost limbs, and the constitution each person is born with.
In the spirit of RimWorld's and Dwarf Fortress's health, but at the level of limbs and senses (no toes, no organs).
Code: `Agents/Injuries.cs` (the model), `Agents/ColonistBody.cs` (the colonist's side: blows, falls, death, doctors),
numbers in `Balance.cs` (Injuries), each race's body in `data/tech-tree.json` (`races.<race>.body`). Combat (who
strikes whom, gear) is in `combat.md`; skills in `skills.md`.

## Health is derived

A colonist's `Health` (0..`HealthCap`, 100) is no longer a pool: it is `HealthCap x Injuries.Condition`, the worst of

- **pain**: `1 - pain / threshold`, where pain is the sum of each wound's severity x its type's pain (tended wounds hurt
  a quarter less; a festering one adds up to 25) and the threshold is `PainThreshold` (100) x fortitude x the race's
  `pain` (a levy's frailty too). A fresh colonist taking 30 of harm stands at 70, as under the old pool;
- **blood**: `(Blood - FaintBlood) / (1 - FaintBlood)`: it faints at 40% blood;
- **the head and the body**: the share of their hit points left (each goes to 0 and no lower);
- **breath**: `1 - Hypoxia` (drowning).

At 0 it falls (`Downed`); it stands again at `StandUpHealth` (25). Setting `Health` (old saves, the dev's hand, a band
member back from off the map) sets the condition: whole at the cap, else one tended bruise on the body as deep. Health
set above the cap is a **ward** (`_ward`, saved) that takes blows before the body does: tests and dev mode use it for
someone who must not fall. Folk and machines keep a plain pool (Folk, below).

## The body

Ten parts (`BodyPart`): head, body (torso), two arms, two legs, two eyes, two ears. Hit points (`Anatomy.Hp`): head 30,
body 50, arms 30, legs 35, eyes and ears 8, times resilience (and a levy's frailty). A blow lands on a part by hashed
roll (`Anatomy.RollPart`: body 40 of 105, head 9, each arm and leg 14; a fifth of head hits find an eye or an ear; lost
parts are not hit). Force past what the part had left **carries on** into the body (an eye or ear: the head), so a blow
as great as a whole body's health fells it wherever it lands.

Six kinds of harm (`DamageType`): **cut, stab, blunt, bite, burn, frost**. Weapons name theirs in the tech tree (`gear`
items' `wound`: spear and bow stab, axe and sword cut, else blunt); beasts by behaviour (`WildlifeBehaviour.WoundOf`:
brutes blunt, defenders stab, the rest bite); relics by power (flame, sunfire, starfall burn; frost, wither frost;
thorns stab). Each kind has its pain, bleeding and chance to fester (`Anatomy.PainPer`, `BleedPer`, `InfectPer`): cuts
bleed most, bites fester most, burns hurt most and do not bleed, blunt barely bleeds.

When a part's hit points run out: the head or body is **vital** (it falls, and is likelier to die of it); an eye or ear
is **lost**; a limb is lost to a cut, bite, burn or frost, but a blunt blow **shatters** it (it heals crooked: works,
never fully). A lost arm drops what needs two hands (a two-handed weapon, a shield); one arm left cannot hold a shield.

What the body can do (`Injuries.Refresh`, shown on the Health tab): **Moving** (legs, pain, consciousness; legless it
still crawls), **Hands** (arms, pain), **Sight**, **Hearing**, **Awareness** (head, blood, breath). Work speed is
`BodyWork` (hands x sight x awareness), walking `BodyStep`, a blow's force x `0.4 + 0.6 x Hands`.

## Wounds (`Wound`)

Each wound has a part, a type, severity (its hit points taken), peak, bleed rate, tending quality and time, infection
and immunity, and whether it is **mortal** (an artery). At most 32 (more wounds deepen the worst on that part).

- **Bleeding**: severity x the type's bleed per tick, out of `Blood` (1 = full; times the race's `blood`, its volume).
  Wounds clot by themselves over `ClotTicks` (twice as fast tended; faster for quick healers). Blood comes back slowly
  (`BloodRegen`) once the bleeding is slight. At 0 blood it dies (**bled out**).
- **Healing**: `HealRate` severity a tick, half untended, x the colonist's healing and the race's `healing`, x
  `HealAsleep` (2) asleep and `HealDowned` (1.3) lying down, a festering wound at 30%. A healed wound deep enough
  (`ScarShare` of the part) leaves a **scar** (12 kept).
- **Infection**: a wound open `InfectAfter` ticks may fester (a hashed roll: the type's chance, much less tended,
  over immunity). Then infection and the body's immunity race to 1000: the infection at `InfectRate` (slowed by
  tending lately, `RetendTicks`), the immunity at `ImmuneRate` x immunity (faster resting). Immunity first: clean.
  Infection first: a limb **rots away** (lost), the head or body kills (**septic**).
- **Mortal wounds**: a cut, stab or bite that fells someone may have struck an artery (`MortalChance` 15%): it bleeds
  `MortalBleed` (4x) and never clots until tended.

## Falling and dying

A blow that fells (`Colonist.Fall`) may kill outright: `DeathChanceBody` (6%), x `VitalDeathMul` (3) when the head or
body gave out, x 100 / resilience; a levy `LevyDeathChance`; a relic's doom, the god of death's favour and a sheltering
relic still have their say. Later deaths: bleeding out, a septic wound, drowning (hypoxia). Each is told in the
colony's voice (`data/voice.json`: `bled_out`, `festered`, `part_lost`, `part_rotted`, `regrown`) and credited to
whoever struck the wound (epithets, wars).

## Cave-ins and falls

- **Falls** (`Colonist.ApplyGravity` -> `Landed`): a colonist with nothing under it drops to the first footing (stairs
  catch it). One level is a step down (`FallSafeLevels`); each level past that is `FallDamagePerLevel` (20) of blunt
  harm landing on a leg (`Anatomy.RollLanding`; legless, the body), the rest carrying into the body: two levels bruise,
  three break a leg, six fell, more kill. Water at least `FallWaterDepth` (1 level) deep anywhere down the drop breaks
  the fall. Those riding a cave-in down fall the same way.
- **Cave-ins** (`ColonySim.Crush`, after `World.CaveIns` drops a mass): anyone whose cell a falling tile passed
  through is struck from above (`Anatomy.RollFromAbove`: head 30, body 40, arms 15 each) for `CaveInDamage` (20) +
  `CaveInPerLevel` (12) a level the rock fell (up to `CaveInMaxLevels`): a one-level slump hurts, seven levels fell.
  Beasts take the same from their health. Then gravity pushes the buried up out of the rock.
- **The fallen are not spared** (`TakeHit(evenDowned)`): rock and falls strike those already down (no one beats the
  fallen in a fight); a crushed head or body may finish them (the death roll, x3).

## Tending (`Work.Medicine`, task `Tend`)

A colonist with Medicine on (a work priority like the others) looks, at that priority, for someone of its colony who
**lies still** (struck down, bound, or asleep) with a wound that needs tending (bleeding, open and untended, or
festering and not tended lately), within `TendReach`, claims them (`TendClaim`, cleared by `Settle`) and walks over.
It takes `TendTicks + TendPerSeverity x severity` at its medicine skill's speed. Quality: `0.3 + 0.035 x level`
(plus a small hashed roll) x its hands and sight; binding oneself (`SelfTend`) x 0.6. A tended wound stops bleeding by
that share, clots and heals faster, festers less. Anyone bleeding hard (`SelfTendBleeding`) binds its own wounds first,
drafted or not. Each tending teaches medicine (`XpTend` + `XpTendSeverity` x severity tended). Prisoners never doctor.

## Folk: a plain pool (`Colonist.PlainBody`)

The folk out of their halls (porters and levies: homunculi, pips, kani; a civilization's levies too) are clay, crabs and
stranger organisms: no limbs to lose, no blood to spill, no doctor needed. Like machines they keep a **plain pool** of
health (`HealthCap`: `MaxHealth`, a levy `LevyHealth`) and **no body**: they hold no `Injuries` at all (`Injuries.Whole`
is read for them and never written), so the many folk cost nothing per wound and their bodies are not saved.

- A blow comes off the pool whole, times the race's toughness to its kind of harm (`RaceBody.Harm`); a ward (health set
  over the cap) soaks first. At 0 it falls (the death roll as before: a levy `LevyDeathChance`); no part is lost, nothing
  bleeds or festers. Drowning takes breath off the pool. In a word (`FolkHurt`, the Health tab): hurt (under the cap),
  badly hurt (under half), struck down.
- **They heal whole by themselves**: a point every `FolkHealTicks` (24) on their feet, half as fast struck down (a levy
  lies about a quarter day before it stands at `StandUpHealth`). Doctors never tend them, hospitals and rites never take
  them.
- A levy taken captive is folk no more: it takes up a body of parts (`TakeUpBody`), one tended bruise as deep as its
  pool was down.
- Saves: from snapshot 73 a plain body writes none (`SnapSaveBody`); older saves' folk bodies are read past and dropped,
  their health already the pool.

## Hospitals (`Agents/Hospitals.cs`, `Agents/ColonistHospital.cs`)

A civic room (Build, Civic: **Hospital**; dwarves' House of Mending, aliens' Med Bay, kaijin's Healing Pools) of any
shape. It is a workshop of crates only: it keeps its own input crates (`Rooms.KeepCrates`, as workshops do) and tells
them what to hold (`Room.HallWants`): the beds it still wants and its **medicine** (tinctures: med-gel, kelp salve).
Haulers fill them from the stores like any workshop's.

- **Beds are its slots, and are consumed.** A bed delivered to its crates (any bed; it asks for its setting's tier) is
  taken from the crate and set up on free floor, two cells long, its head against the room's edge where it can
  (`HospitalBed`; crates and parts keep off bed cells). It is part of the hospital now: no longer a good. Each bed is a
  place for one patient. The floor erased or lost, its beds come back as goods where they stood. Settings per hospital
  (command `SetHospital(cell, beds, tier, medicine)`; Inspect − / +): beds wanted (`HospitalBeds` 4 at first), their
  tier, medicine kept (`HospitalMedicine` 10).
- **Patients.** A colonist hurt enough (`Injuries.WantsHospital`: a wound of `HospitalSeverity` 4 or more, a festering
  one, or blood under `HospitalBlood` 75%), on its feet, not drafted or a captive, walks to the nearest free bed of its
  colony's hospitals (from idle, or breaking off leisure; every 30 ticks) and lies in it: a sleep that lasts until it
  is **mended** (no wound of 1 or more, nothing festering, blood back over 85%) or hungry (it eats, then comes back).
  In the bed it heals at `HealHospital` (2.6, against 2 asleep at home), each bed tier above the first
  `HospitalBedTier` (15%) more. Downed colonists are still tended where they fell; they come once on their feet.
- **Doctors.** Colonists are assigned to a hospital (command `AssignDoctor(cell, colonist, on)`; Inspect, the hospital's
  panel lists the best at medicine first; one hospital each; their Medicine work turned on). An assigned doctor does its
  rounds there first, however far (`TryTend`): a patient needs it while a wound is untended or festering, or was tended
  worse than `HospitalCareTo` (0.85) before it came in or more than `HospitalRound` (a quarter day) ago
  (`Injuries.NeedsHospitalCare`). Field doctors still tend patients' fresh wounds. Treatment in a bed
  (`Injuries.Treat`: tends what a field doctor would, and re-tends wounds tended worse) is better than in the field:
  quality x `HospitalTend` (1.2), + `HospitalStaff` (0.05) by its own doctors, + `MedicineQuality` (0.2) when a dose of
  medicine is taken from its crates (each treatment uses one). It trains **Medicine** like tending (by severity treated).
- **State:** settings, doctors and beds (`Hospitals.SnapSave`, snapshot 72); a bed's patient is a claim (`Settle` frees
  it; every task ends at a settle). The crates' wants are worked out again after loading (`Loaded`). Hashed in
  `StateHash` (72). Tests: `HospitalTests`.

## Lost parts grow back

- **The kaijin by nature** (Races, below): a lost part of a body that regrows starts a regrowing wound
  (`Wound.Regrow`) that fills back over `RegrowRate` (about 600 ticks a point of the part's hit points); a crushed limb
  knits true. Told in the colony's voice (`regrown`).
- **Anyone by a mending rite** (`Agents/Rites.cs`, `Agents/ColonistRite.cs`): the one way for dwarves and aliens (and a
  quicker one for kaijin) to grow back what a body has lost. On the alchemy workshop's Inspect (`InspectRite.cs`; the colonist's Health tab only says how its rite goes and where to ask),
  the player picks with ◄ ► a colonist with something to mend and a relic the colony holds (command `AskRite(relic, colonist, cell)`, the cell an alchemy room's: the
  Runewright's Sanctum, Xenolab or Moon Pool) whose **circle** (rune circle, quantum resonator, tide circle) is built.
  First a **hauler carries the patient** there (Hauling work, `TryRiteCarry`; the patient waits where it is, eating if hungry, then rides its bearer's shoulders, `Colonist.CarriedBy`) and lays it in the circle (`MendingRite.Placed`, saved since snapshot 75). Then an alchemist of `RiteAlchemy` (6) or better, on Industry work, walks to the circle and works the rite over it (`RiteTicks`,
  a quarter day, sped by its skill). Done: the relic is **spent and gone for good** (`Relics.Spend`: lost to the
  world), and the colonist is made whole wherever it lies (`Injuries.RestoreWhole`: every wound, every lost or crushed
  part back, blood full; scars stay). It teaches alchemy (`XpRite`, a real rite: never practice). Told in the
  colony's voice (`rite_mended`). The cost is the point: relics are few, and each one spent is a weapon, crown or tome
  the colony and its peoples' covetousness lose. A rite whose relic, colonist or circle is gone is called off
  (`CancelRite` by hand). Folk are never mended so: they heal whole by themselves. State: the rites asked for
  (snapshot 73; the alchemist's and carrier's claims cleared by `Settle`). In the world (`RiteView`): a ring glows in the circle round the patient lying there; while the rite is worked it burns bright and turns, a column of light stands over it and motes spiral up, in the race's colour. Tests: `RiteTests`.

## Constitution (`Constitution`)

Four stats each person is born with, 100 the middle: **resilience** (part hit points; dies of a fall less often),
**healing** (wounds close and clot faster), **fortitude** (pain borne), **immunity** (fights festering). Rolled from its
genes (`Constitution.Roll`: a sum of four hashes, sd about 10; one stat in 30 an outlier 30-55 off the middle;
45..160); children take the mean of their parents' with a little drift (`Inherit`). Words by band (`Constitution.Word`):
fragile / delicate / - / sturdy / iron-boned, slow to mend ... heals like a hound, wilts at pain ... unflinching,
sickly ... never sickens. Shown on the Info tab ("Body: sturdy, prone to fever") and as bars on the Health tab.

## Races (`RaceBody`)

A race's body (tech tree `races.<race>.body`) sets `harm` (per kind of harm, 1 = as anyone), `healing`, `pain`,
`immunity`, `blood`, `regrows` and a `hardiness` line for the Health tab. Biology first:

- **Dwarves** (dense bones, a forge-hardened hide): blunt x0.8, burn x0.8, frost x0.85; more blood (x1.1), pain borne
  x1.15; heal slowly (x0.9), as long-lived folk do.
- **Aliens** (hollow sky-bones, alien blood): blunt x1.2, frost x0.8 (thin high air); immunity x1.5 (our germs find
  little purchase); heal a little faster (x1.1).
- **Kaijin** (axolotl-folk): soft wet skin cuts and bites easily (cut x1.25, bite x1.2), burns badly (x1.4), shrugs
  off cold (frost x0.7) and blows (blunt x0.8, rubbery); heal fast (x1.6), immunity x1.2, feel less pain (x0.9), and
  **regrow lost parts** (Lost parts grow back, above).

A new race names its body numbers in the same place (the loader checks the keys).

## Saves and determinism

All of it is in `SnapSaveBody`/`SnapLoadBody` (snapshot 70, plain bodies none from 73; older saves turn the plain health into one tended bruise,
`RefreshLoaded`), hashed in `BodyHash` (`StateHash`). Every roll is a hash of (tick, ids); the body ticks every 10
ticks (`TickBody`). The Health tab (`game/scripts/ui/InspectColonist.cs`) reads it all; `--demo=monuments --heroes
--hero-inspect --inspect-tab=health` shows a colonist with staged wounds of each kind.

## Next

Doctors carrying the downed to a hospital bed; elixirs as stronger medicine;
prosthetics from the factories; pain relief; the inn's healers.
