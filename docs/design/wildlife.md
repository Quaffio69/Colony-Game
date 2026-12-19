# Wildlife: the animals of every layer

Code: `src/Colony.Core/Nature/` (`Animals.cs` the catalogue, `Animal.cs` one animal, `Wildlife.cs` spawning and
saving, `WildlifeBehaviour.cs` what they do, `WildlifeWater.cs` the water's animals, `WildlifeRealms.cs` the other layers' and flight), `Agents/ColonistHunt.cs` (colonists against animals), data
`data/animals.json`, knobs in `Balance.cs` (Wildlife section). Game: `AnimalModels.cs` (+ `AnimalModelsWater.cs`, `AnimalModelsGlb.cs` models from files), `AnimalSprites.cs`,
`AnimalView.cs`, `ui/TexArtAnimals.cs` (portraits). Tests: `WildlifeTests.cs`, `WaterAnimalTests.cs`, `RealmAnimalTests.cs`. Bench: `-- wildlife [size] [days] [seed] [trace file]`.

129 kinds: 85 of the land and its waters, and 44 of the other layers (the deep caverns, the abyss, the sky islands). Not yet:
husbandry (taming, breeding, pens): nothing breeds.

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

The 50 land kinds: hare, marmot, dewmouse, armadillo, jackalope · red deer, antelope, reindeer, zebra, lanternhorn, okapi ·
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


## The water's animals

35 more kinds (`"habitat"` in the data) live in the sea, lakes and rivers or beside them:

- **Aquatic** (22) live only in water (their biomes are only sea, lake, river): silverfin, dolphin, **narwhal**, orca,
  great shark, swordfish, giant squid, manta ray, humpback whale, octopus, sea turtle, glimmerjelly, hippocampus, sea
  serpent (the sea) · trout, carp, pike, sturgeon, electric eel, piranha, axolotl, glassfin (fresh water). They walk the
  water's floor and need water deep enough over it (`Depth`: small 0.6 levels, medium 1, large 1.8, or `"depth"`); a
  swimmer may dive 2-5 levels down into deep water. The view lifts each into the water column by its look's `swim`
  layer (surface, middle, bottom, deep). An aquatic ravager is refused by the loader.
- **Stranded:** an aquatic animal in water under `StrandDepth` (0.3; drained, dug out, carried by a flood) flops for the
  nearest water (`PathToWater`, a search of 1500 nodes) at its pace × `FlopSlow` (12: a tile every several seconds),
  and dies after `StrandTicks` (a third of a day) on dry ground, leaving its meat. Inspect says "stranded, flopping for
  the water".
- **Semiaquatic** (13) live on land beside water and swim as well as walk: otter, beaver, crocodile, hippopotamus, grey
  seal, walrus, penguin, polar bear, marine iguana, snapping turtle, giant crab, kelpie, mudwallow (and capybara and
  platypus of the 50). A frightened one runs for water within `WaterRefuge` (8) tiles, where land hunters can't follow
  it well.
- **Who reaches whom** (`CanReach`): an aquatic hunter takes prey only in water deep enough for itself (a pike hunts
  carp, a shark silverfins; piranhas bite a wader, never a person on the bank); a land hunter never takes a fish unless
  it is stranded; a semiaquatic hunter (a crocodile) takes anything at the water's edge.
- **Climate:** `"climate"` (cold under 5 °C, temperate, warm from 18 °C) limits where a kind comes: walruses
  to the cold (narwhals to cold and temperate seas), piranhas to warm water. Land kinds may use it too.
- **Spawning:** counted apart from the land's groups: the water near each colony carries `AquaGroupsNear` groups per
  `AquaTilesPerGroup` water columns within 130 tiles (sampled every 4 tiles), come 10-75 tiles out. An aquatic animal
  stuck with nobody within 30 tiles slips away.


## The other layers: caverns, abyss, sky

44 kinds (`"realm"` in the data; such kinds have no biomes) live in the world's other layers, and come only where a
colony's people are in that layer: dig deep and the deep things come.

- **The deep caverns** (16): cave bat, pale olm, lumen snail, giant cave cricket, capgrazer, giant mole, glowmoth,
  grotto toad, giant cave spider, giant centipede, cragback beetle, stonegnawer, cave bear, umbral stalker · (raiders)
  deepmaw, cave drake.
- **The abyss** (12): fire salamander, ash crawler, smoulder toad, cinder slug, brimstone beetle, magma tortoise, ash
  vulture, emberhound, obsidian mantis, cinderhorn · (raiders) behemoth, pyre wyrm.
- **The sky islands** (16): cloud swift, skylark, billowfinch, sun parrot, gale owl, cloud heron, albatross, condor,
  harpy eagle, skyray, peryton, griffin, phoenix, thunderbird · (raiders) roc, storm drake.

**Where a cell is** (`Wildlife.RealmAt`): the sky's layer is on or over an island, or open air at the islands' height
(down to `SkyAirBelow` under it); the deep is under thick rock (`DeepRock` 10 solid cells in the `DeepLook` 24 levels
overhead: a roof, a tree or a shallow scrape is not); the abyss is the deepest cavern layer's band and below (in a
world without cavern layers, `AbyssLevels` over the bedrock): a stand-in until the abyss is a layer of its own, with
magma. Each kind keeps to its layer (`FitsRealm`: a cave animal never walks out under an open shaft); a raider on its
raid goes where it must. Hunters only take what is in their layer.

**Coming in:** round a colonist in the caverns, the abyss or the sky, each spawn round brings that layer's groups up to
`CaveGroupsNear` 4, `AbyssGroupsNear` 3, `SkyGroupsNear` 4 (counted within the round across and `RealmRoundUp` 24
levels), 20-60 tiles out: on open cave floor of the layer, or on an island's top. They are gone once nobody of a colony
is in their layer near. **Raids:** when a raid is due and some of the colony's people are down in the abyss (60%), the
caverns (40%) or up on the islands (40%), it comes from that layer, 25-45 tiles from them ("A deepmaw is coming out of
the deep for The Colony!"); the sky's raiders also swoop on the land now and then.

**Fliers** (`"flies": true`: the sky's birds and skyray, bats, moths, vultures): besides walking, they move through open
air to the 8 cells round them, straight up or down and up or down beside them (`Flights`; never through a roof, past a
wall's end or into water; `FlyFlat` 0.8, `FlyVertical` 1.2 × pace), so they cross chasms and channels between islands.
Aloft with nothing to do, a flier comes down to the ground under it (`Alight`); one killed aloft drops its meat on the
ground below. The view lifts a flier on the wing (hurrying, or off the ground) with quick wingbeats. Flight as a body for
people (the sky people) is separate (roadmap).

## Models from files

Every kind has a generated model in `data/animals/models/` (December 2026; the built models remain as fallbacks). A kind with a `<id>.glb` is drawn from it instead of its built model (`AnimalModelsGlb.cs`): the sprites and the
portrait are baked from it. Looked for in `user://animals/` (a player's own), `animals/` next to the game (a release:
the release workflow copies `data/animals/models/*.glb` there) and `data/animals/models/` (the repository); loaded at run
time with `GltfDocument`, so Godot imports nothing. Each file is turned so its front (glTF's +z; the look's `modelTurn` in
degrees adds to it) faces +x, stood with its lowest point on the ground, centred and scaled to the largest extent of the
kind's built model (times `modelScale`). Albedo colour and texture, vertex colours, emission (glowing in the bake) and
alpha cut come along (an emissive part glows in its emission's hue, from 0.4 bright); bones are dropped (the saved pose is drawn). A file's size and time are in the sprite cache's key,
so adding or changing one bakes afresh. `--export-animals[=id,id] [--to=DIR]` writes the built models as .glb (front
+z, feet on y = 0, in tiles): references for a replacement's facing and size, and the loader's round trip.
## Portraits

Inspect shows each animal as a moving portrait drawn in text characters, the way UNLIT NIGHT draws its world: the model
is rendered offscreen once per kind (colour and surface-direction passes, `TexArtAnimals.Stage`), then sampled into
thousands of coloured glyphs (`TexArt` marks): shading from the coat's ramp of glyphs, outlines turned along the edge
with a rim of moonlight, bands following the surface, glinting eyes, glows that twinkle, a slow breath. Land animals
stand in a night field of grass glyphs under stars (beside water for semiaquatic kinds); aquatic ones hang in dark water
with drifting ripples, light shafts, rising bubbles and swaying weed. Portraits are cached per kind and built on demand
(`TexArt.Portrait`). `--portraits[=FROM-TO|ID,ID]` shows a gallery of them (`--portrait-turn=N` from turn step N). **Turning:** in Inspect the player drags the portrait left or right to turn the animal (double-click: back to its pose; "◄ drag to turn ►" in its corner). Each of 24 turns (15°) is rendered and sketched when first seen and cached (the nearest made one shows meanwhile); the frame is sized to the widest turn so turning never zooms. The turn and the drag are kept per kind outside the control, which Inspect rebuilds every tick.
## Saving and determinism

State: `Wildlife.SnapSave` (snapshot section "animals", version 49; 50: a semiaquatic animal running for the water; the other layers add no state: protocol 71), in `StateHash` (part 28). Rolls are `Noise.Hash`
of tick and ids; targets are saved as ids, caches cleared in `Settle`.

## Drawing

`AnimalModels` builds each kind from its `look`: a plan (quadruped, bird, hopper, lizard, shell, scorpion; for the water fish, whale, squid, ray, jelly, serpent, pinniped, crab, plus upright birds and mer-tails), proportions
(length, girth, legs, legThick, neck, neckTilt, head, snout, rear slope), colours (body, belly, head, legs, neck, eye)
and parts: ears (point, long, round, droop), horns (antlers, straight, curl, great, palmate, ossicones, sabres, tusks,
nose, single), tails (stub, thin, tuft, bushy, long, club, paddle, fan), mane, hump, beard, skirt, trunk, crest, wattle,
bill, shell bands, patterns (stripes, spots, patches, legstripes, quills, plates, spines) and glows (eyes, horns, mane,
tail tip). `AnimalSprites` bakes them into an atlas the first run (cached in `user://cache`; bump `ModelVersion` when the
builder changes): 9 turns (the other 7 mirrored) × 4 view heights per kind, each scaled to fill its cells and drawn back
at its reach. `AnimalView` eases each between cells, turns it the way it goes (or at what it fights), bobs it at a trot or
gallop, lunges as it strikes and flashes red as it is struck. Hover and Inspect show kind, nature, what it is doing,
health and a warning; `--demo=animals[:live]` lines up all 129 (the water's in a pool beyond the field; `--inspect` with `--animal-look=ID` opens its Inspect).
