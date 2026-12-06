# Combat

Health, gear, drafting and squads. The foes are the computer-run peoples (`civilizations.md`); war with them is next
(`roadmap.md`).

- **Health (`Agents/ColonistCombat.cs`):** a colonist has 100 health and heals 1 per 60 ticks (per 20 asleep). A blow
  (`Colonist.TakeHit`, naming what struck it in the notice) that brings it to 0 strikes it down (`Downed`: lies where it
  fell, heals 1 per 30 ticks, stands at 25), and it rarely dies (`DeathChance` 12%, a hashed roll;
  `ColonySim.QueueDeath` -> `Bury` after the colonists' tick: load and gear dropped, spouse unlinked, `Deaths`).
  Departing colonists leave their gear.
- **Gear (`Combat.Gear`) is catalog data** (`gear`: weapon / body / shield, with damage, cooldown, reach, cleave,
  pierce, hands, protect, block): spear (reach 2, pierce), bow (reach 9, needs `Gear.LineOfSight`: solids and thin walls
  block), war axe (two-handed, cleaves 3: crowds), sword (fast, takes a shield); padded jerkin 1, plate 4, power
  armour 7; wooden shield 25%, iron 40%. Bare hands: 4 dmg / 20 ticks. A two-handed weapon drops the shield. Blows are
  `Gear.Resolve`: a shield blocks `block`% outright, else damage minus body armour's `protect` (less the weapon's
  `pierce`); a fully soaked blow still chips 1 a quarter of the time. Rolls hash (tick, attacker, target).
- **Drafting** (commands `SetDrafted` (id or -1: all grown), `SquadMove` (a formation round the spot)): drafted
  colonists drop work, fetch the best usable gear lying about (`TryEquip`, task `Equip`, one slot at a time) and march
  to their `Rally` (task `Rally`); they eat when famished and never collapse from tiredness. Stood down, they go back to
  work keeping their gear. `Colonist.AdvanceMove` is the shared walking step (normal tasks and marching). Every combat
  field is in `SnapSaveCombat`/`Settle` (snapshot 31 dropped the old nest order and strike timers; older saves skip them).
- **War halls** (a monument kind, people.md): their valour and ward gifts (`Folk.GroundGift` where a fighter stands:
  blows harder, blows taken softer) wait for war to have blows to change; their champions perk works today (a daily
  chance that a wandering champion joins: a learned colonist in a sword and plate).
