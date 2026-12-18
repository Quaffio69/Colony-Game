# Wildlife: the land animals

Code: `src/Colony.Core/Nature/` (`Animals.cs` the catalogue, `Animal.cs` one animal, `Wildlife.cs` spawning and
saving, `WildlifeBehaviour.cs` what they do), `Agents/ColonistHunt.cs` (colonists against animals), data
`data/animals.json`, knobs in `Balance.cs` (Wildlife section). Game: `AnimalModels.cs`, `AnimalSprites.cs`,
`AnimalView.cs`. Tests: `WildlifeTests.cs`. Bench: `-- wildlife [size] [days] [seed] [trace file]`.

The overworld only for now (the land under the sky islands); beasts of the other layers come later, and so does
husbandry (taming, breeding, pens): nothing breeds yet.

## Kinds are data: a behaviour, a size, a skin

A kind is a **behaviour** (eight) at a **size** (small, medium, large) with a **skin**: its name, where it lives
(biomes, near water), how many come together, how rare it is, and its `look` (the model's description). Stats come from
behaviour and size (`Animals.cs`: health, bite, pace, meat), and data may override any of them. Most wild animals act
alike, so a new animal is a new entry in `animals.json` and nothing else: the model is built from its `look` too.

| Behaviour | What it does |
|---|---|
| Skittish | bolts early (people within 9, predators it notices), runs fastest; never fights |
| Grazer | herds; one takes fright and the herd runs |
| Gentle | too big to fear and too calm to fight: ignores predators, lumbers off when struck |
| Livestock | calm round people; only the drafted send it off (the kinds husbandry will keep) |
| Defender | leaves people be but charges whoever comes within 2 (the herd shares a cooldown: one goose of a gaggle sees you off); stands up to predators its own size, with its herd; otherwise runs |
| Brute | warns at 6 (stops and stares), charges at 3; stands up to predators one size bigger; even wolves give it room |
| Predator | hungry half a day after a meal: hunts prey it can take (a fox small game only; a pack takes one size up); tracks game from 60 tiles when none is in sight; keeps clear of people (further of the drafted); starving after two days, a medium or larger one attacks a colonist found alone, announced |
| Ravager | comes only as an event, for a colony: hunts people until its time is up (1.5 days) or it is badly hurt, then goes |

Rarity weights: common 1, uncommon 0.3, rare 0.08, mythic 0.025 (×1.3 small, ×0.5 large, ×0.6 predators; a range
whose game has been hunted gives less). A rare or mythic animal is announced when a colonist first sees it.

The 50 kinds: hare, marmot, dewmouse, armadillo, jackalope · red deer, antelope, reindeer, zebra, lanternhorn, okapi ·
giant tortoise, giraffe, mossback, ground sloth, cloudgrazer, qilin · mountain goat, wild sheep, yak, junglefowl, llama,
capybara, dodo · wild boar, goose, spikehog, kangaroo, ostrich, cassowary, platypus · brown bear, bison, rhinoceros,
moose, woolly mammoth, craghorn · grey wolf, red fox, lynx, hyena, gloamcat, liger, sabretooth, giant scorpion ·
(ravagers) dire wolf, bloodtusk, gorehorn, basilisk, lindworm. Real, exotic (platypus, okapi, liger), lost
(mammoth, sabretooth, dodo) and of legend (jackalope, qilin, basilisk, lindworm), plus our own (lanternhorn, dewmouse,
mossback, cloudgrazer, craghorn, gloamcat).

## Spawning: what the land carries

Animals live only near the colonies. Each `AnimalSpawnInterval` a colonist is picked; if fewer groups than the land
carries (`AnimalGroupsNear` × the biome's richness: savanna 1.2 ... snow 0.25) are within `AnimalDespawn` (130) of them,
a group comes in 45-85 tiles out, beyond sight. The count and the wandering off use the same measure, so numbers hold
(about 12-20 groups, 35-80 animals, over 20 days in the bench). A group keeps to a range round where it came (20 tiles)
for 2-6 days, then moves on; animals 130 tiles from everyone are gone. A new world is seeded with about 70% of the
target. A colony's kills in a 64-tile range make new animals less likely there for a day each.

**Ravagers** (`Wildlife.SendRavagers`): the first after day 8 (+0-2 days; later on Easy, sooner on Hard, never on
Peaceful), then every 7-12 days; mythic ones from day 30. They appear 60-80 tiles out, are announced ("A pack of dire
wolves are coming for The Colony! Draft your people or keep them in"), follow the colony's scent (the nearest colonist
they can reach) and go after whoever they find; announced again when driven off or when they give up.

## Moving

Animals walk the colonists' moves at their own pace (cost × pace; water slows them). Grazing and wandering animals keep
out of deep water (3/7 or more); an animal with a purpose (fleeing, fighting, hunting, raiding, leaving) swims. Stuck
going somewhere far, an animal searches a path a leg at a time (`FindPathToward`, about 32 tiles nearer each, 6000
nodes) and follows a leg to a fixed spot whole (after a moving target, 16 steps then looks again). Predators stalk
slowly and sprint inside 6 tiles; prey notices a stalker only by a roll that rises as it nears.

## Colonists and animals

- Colonists flee a beast that attacks people (`Wildlife.ThreatTo`: a ravager, or an animal fighting a person).
- Drafted colonists take on such a beast within sight on their own. The squad tool (G) on an animal, or Inspect's
  **Hunt it**, sends every drafted colonist after it (`HuntAnimal` command); they strike with their weapons against its
  hide (armour). A slain animal drops **game meat** (raw food) by its size; large, exotic and ravager kills are announced.
- Struck animals fight back (defenders, brutes, predators, ravagers) or run (the rest); a herd joins in against a person
  or a beast it stands up to.

## Saving and determinism

State: `Wildlife.SnapSave` (snapshot section "animals", version 49), in `StateHash` (part 28). Rolls are `Noise.Hash`
of tick and ids; targets are saved as ids, caches cleared in `Settle`.

## Drawing

`AnimalModels` builds each kind from its `look`: a plan (quadruped, bird, hopper, lizard, shell, scorpion), proportions
(length, girth, legs, legThick, neck, neckTilt, head, snout, rear slope), colours (body, belly, head, legs, neck, eye)
and parts: ears (point, long, round, droop), horns (antlers, straight, curl, great, palmate, ossicones, sabres, tusks,
nose, single), tails (stub, thin, tuft, bushy, long, club, paddle, fan), mane, hump, beard, skirt, trunk, crest, wattle,
bill, shell bands, patterns (stripes, spots, patches, legstripes, quills, plates, spines) and glows (eyes, horns, mane,
tail tip). `AnimalSprites` bakes them into an atlas the first run (cached in `user://cache`; bump `ModelVersion` when the
builder changes): 9 turns (the other 7 mirrored) × 4 view heights per kind, each scaled to fill its cells and drawn back
at its reach. `AnimalView` eases each between cells, turns it the way it goes (or at what it fights), bobs it at a trot or
gallop, lunges as it strikes and flashes red as it is struck. Hover and Inspect show kind, nature, what it is doing,
health and a warning; `--demo=animals[:live]` lines up all 50.
