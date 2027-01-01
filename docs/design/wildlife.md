# Wildlife: the animals of every layer

Code: `src/Colony.Core/Nature/` (`Animals.cs` the catalogue, `Animal.cs` one animal, `Wildlife.cs` spawning and
saving, `WildlifeBehaviour.cs` what they do, `WildlifeWater.cs` the water's animals, `WildlifeRealms.cs` the other layers' and flight, `WildlifeShy.cs` keeping clear of buildings, `Roamer.cs` + `WildlifeRoamers.cs` the groups roaming the map and the scent that brings ravagers), `Agents/ColonistHunt.cs` (colonists against animals), data
`data/animals.json`, knobs in `Balance.cs` (Wildlife section). Game: `AnimalModels.cs` (+ `AnimalModelsWater.cs`, `AnimalModelsGlb.cs` models from files), `AnimalSprites.cs`,
`AnimalView.cs`, `ui/TexArtAnimals.cs` (portraits). Tests: `WildlifeTests.cs`, `WildlifeShyTests.cs`, `WaterAnimalTests.cs`, `RealmAnimalTests.cs`. Bench: `-- wildlife [size] [days] [seed] [trace file]` (each day also the roaming groups: how many, out, ravagers, drawn, head; and the scent).

129 kinds: 85 of the land and its waters, and 44 of the other layers (the deep caverns, the abyss, the sky islands). Not yet:
husbandry (taming, breeding): only the roaming groups grow, now and then; animals can be caught in net traps and kept (below).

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
| Ravager | roams far from the colonies until a colony's scent draws it (see Scent); then hunts people until it has had its fill, a third of the pack is slain, its time is up (3/4 day) or it is badly hurt, then goes |

Rarity weights: common 1, uncommon 0.3, rare 0.08, mythic 0.025 (×1.3 small, ×0.5 large, ×0.6 predators; a range
whose game has been hunted gives less). A rare or mythic animal is announced when a colonist first sees it.

The 50 land kinds: hare, marmot, dewmouse, armadillo, jackalope · red deer, antelope, reindeer, zebra, lanternhorn, okapi ·
giant tortoise, giraffe, mossback, ground sloth, cloudgrazer, qilin · mountain goat, wild sheep, yak, junglefowl, llama,
capybara, dodo · wild boar, goose, spikehog, kangaroo, ostrich, cassowary, platypus · brown bear, bison, rhinoceros,
moose, woolly mammoth, craghorn · grey wolf, red fox, lynx, hyena, gloamcat, liger, sabretooth, giant scorpion ·
(ravagers) dire wolf, bloodtusk, gorehorn, basilisk, lindworm. Real, exotic (platypus, okapi, liger), lost
(mammoth, sabretooth, dodo) and of legend (jackalope, qilin, basilisk, lindworm), plus our own (lanternhorn, dewmouse,
mossback, cloudgrazer, craghorn, gloamcat).

## Roaming: the land's animals all over the map

The land's animals live everywhere, as **roaming groups** (`Nature.Roamer`: a kind, a head count and a column) that are
only that until someone is near. A new world gets one group per `RoamArea` (5600) tiles of land, by the land's richness
(savanna 1.2 ... snow 0.25: about 12 groups within 130 tiles of anyone on grassland), each of a kind its biome carries
(`PickKind`: rarity × size × predator, the hunted ranges), and one ravager group per `RavagerRoamArea` (90 000) tiles
(at least two), well away from the colonies.

Every `RoamEvery` (300 ticks: four times a minute) each group not out walks a stretch of its leg (8 tiles; a predator or
ravager 12), from one place to the next 30-90 tiles off in its own biomes, over land. **Predators follow the herds**:
a hungry group heads for a roaming group it could take within 160 tiles, even near a colony (drawn there by game); its
own legs otherwise keep `PredatorShy` (60) from any colony's heart. **Ravagers keep away**: never nearer than
`RavagerShy` (170) to a colony's heart or people (inside it, a leg only takes them farther), and never come out unbidden.

**Coming out:** a group (not a ravager's) within `AnimalDespawn` (130) of a colony's people, and no nearer than
`RoamOutMin` (40) to anyone (out of sight), comes out as animals (each carries its `Roamer` id), as many as it holds.
Out, it behaves as below, and its range **drifts along its leg** (5 tiles each time its leader wanders), so herds roam
on through rather than settle; after 2-6 days (`AnimalStay`) it moves off anyway. Its animals that wander off (130 tiles
from everyone, or leaving) **fold back** into it where they went; once none is left out it is a roamer again (as many as
went: the slain are gone for good), keeps out of sight `RoamRest` (half a day) and heads away from the people. A group
with nobody left is no more. Each day a group grows by one now and then (`RoamBreed`, up to its kind's largest) and new
ones come in out of sight while the map holds fewer than at first (`RoamRegrow`: a twentieth of that a day), so a
hunted-out country fills again from round about. A colony's kills in a 64-tile range still make kinds less likely there.
The world's first look brings out those already near (from 18 tiles: nobody was watching).

The water's and the deep's animals still come in round people (below). The game draws the groups not out round where
the camera looks when it is near (`AnimalView`, within 220 back): a few figures wandering about each group's place,
eased between its moves, walking the way it goes. Only a picture: the sim knows them as animals only once someone is
near. A click on one of its figures selects the group (`PickRoamer`: its kind, count and what it is about in the hover
card and Inspect, a ring round the group; once it comes out its leader is selected instead). Cost: a few hundred groups on a 1024 map, moved four times a minute; the presence check is a bounding box first.

## Scent: what brings the ravagers

Each colony has a **scent** (`Wildlife.ScentOf`), starting at 0.3. Each day it grows by 0.06 + 0.004 a person (up to
25), times 0.6-1.4 (a roll) and the difficulty (Easy ×0.67, Hard ×1.5, never on Peaceful); every animal its people slay
adds blood (0.04 a large one, half a medium, a quarter a small). At 1, if nothing is already on its way or at it, the
**nearest ravager group** catches it (mythic ones only from day 30), announced with where they come from ("4 dire wolves
have caught the scent of The Colony: they are coming from the northwest!"), and the scent starts again from 0. Only as
many come as the colony can stand (`RaidSize`: one, one more per 3 of its people, one more per 10 days); the rest of
the pack roams on. The drawn group travels to the colony (28 tiles a move, over land or water: it has the scent) and
comes out on its way in, 75 tiles from its heart (`ScentArrive`; round it if no ground suits there): "The dire wolves
fall on The Colony! Draft your people or keep them in". Now and then (`SkySwoop`, 12%) the sky's raiders swoop down
instead, straight in as before. With 7-9 people on Normal the first comes about day 8 and the next 9-11 days later.

**Raids** (`StartRaid`): the pack makes for the colony's people, the nearest it can reach, for `RavagerTicks` (3/4 day)
at most. It **has its fill** once it has struck down `Glut` people (one, and one more per two that came) and goes back
to the wild, announced; it **breaks and runs** once a third of it is slain ("bloodied"); one badly hurt goes alone.
So a raid costs a few people downed (each with the usual chance of dying of the wounds), not the colony. Gone, it folds
back into its group, which roams again. The deep's and the sky's raiders keep the old clock (`SendRavagers`: first after
day 8, then every 7-12 days), coming only when some of a colony's people are down there or up there (by the layer's
chance), 25-45 tiles round them.
## Moving

Animals walk the colonists' moves at their own pace (cost × pace; water slows them). Grazing and wandering animals keep
out of deep water (3/7 or more); an animal with a purpose (fleeing, fighting, hunting, raiding, leaving) swims. Stuck
going somewhere far, an animal searches a path a leg at a time (`FindPathToward`, about 32 tiles nearer each, 6000
nodes) and follows a leg to a fixed spot whole (after a moving target, 16 steps then looks again). Predators stalk
slowly and sprint inside 6 tiles; prey notices a stalker only by a roll that rises as it nears.

## Keeping clear of buildings

`WildlifeShy.cs`. Animals move by the colonists' rules, where a door lets walkers through and a workshop's floor is open
ground, so before December 2026 deer wandered in through doors and over the stations. Now **no animal goes through a
door, onto a part (a station, a machine, a crate), a rack or a water wheel or pump, or into a room (a workshop, a home, a
hall: any colony's or people's) from outside one**, except one besetting people (a raider, or a beast fighting a person):
"keep them in" still keeps out the curious, and a raid still reaches people working in an open-air workshop. One that
finds itself inside may walk out.

Beyond that, wild animals **keep their distance**: `Balance.WildShy` (16 tiles) from anything built, a room or a thin
wall, door, window, floor or roof, measured by 8-tile columns (so 16 to 23). An animal at ease (grazing, wandering,
resting, feeding) never steps from clear ground in among them; a wander whose goal falls among them turns out the far
side instead, and a range (its `Home`) with buildings round it moves off with it (`ShyGoal`). An out group's drifting
range picks another leg rather than drift in. Roaming groups never walk into that ground (one already there walks on
out), never take a leg's end there, and a predator group never follows a herd that is there. Hunters on a chase, the
frightened, the stranded and raiders (on a scent, or the deep's and sky's) go where they must: the scent's raids come in
as before.

Cost: a coarse map of built 8x8 columns (`EnsureBuilt`), made again only when asked and the rooms' version, the edges'
or the covers' revision has moved: the chunks with any edges or covers (two counters a chunk), and every room cell. A
query reads 25 or so entries. A pure function of the world, so it isn't saved (cleared in `Settle`). Roaming groups also
never walk within `RoamOutMin` (40) of the colonies' people (only ever a picture there: they come out farther off).

## Colonists and animals

- Colonists flee a beast that attacks people (`Wildlife.ThreatTo`: a ravager, or an animal fighting a person).
- Drafted colonists take on such a beast within sight on their own. The squad tool (G) on an animal, or Inspect's
  **Hunt it**, sends every drafted colonist after it (`HuntAnimal` command); they strike with their weapons against its
  hide (armour). A slain animal drops **game meat** (raw food) by its size; large, exotic and ravager kills are announced.
- Struck animals fight back (defenders, brutes, predators, ravagers) or run (the rest); a herd joins in against a person
  or a beast it stands up to.

## Net traps and kept animals

- **Net traps** (`Orders.Machinery`, `Trap`, `StructureKind.Trap`; Structures > Machinery): one cell, built in three
  stages (`TrapStage`), each its own blueprint placed when the last is done (`Constructions.PlaceStage`): `TrapGears` (2)
  wooden gears, `TrapRope` (2) rope for the net, `TrapBait` (1) meat. Set, every 40 ticks it draws grazing, wandering or
  resting animals within `TrapLure` (14) cells to the bait (`Goal`), and the first to come within a cell on its level is
  caught (`Machinery.Catch`): `Animal.Caged` = the trap, out of its roaming group, held still in the cell, safe from the
  hunt command. Ravagers tear through and the water's animals never come (`Machinery.Catchable`). Building one trains
  Artifice.
- **Letting out** (any console of the colony within reach: Let out, from the console's Inspect or the trap's own; see world.md, Consoles): the animal is freed where the trap
  stands, **kept** by the colony (`Animal.Kept` = faction, `Home` = the trap's cell): it grazes there, never senses people
  as a threat or leaves the map, and wanders only round its home, so a pen walled round the trap makes a zoo. The trap
  wants baiting again (a new bait blueprint). A caught animal that dies in the net frees the trap the same way; a trap
  taken down sets its catch loose, wild. Caught and kept are saved on the animal (snapshot 85); the net is drawn thrown
  over the cell (`WaterView.TrapNode`) and Inspect tells both.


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
is in their layer near. **Raids:** on their own clock (the land's come by scent), when one is due and some of the colony's people are down in the abyss (60%), the
caverns (40%) or up on the islands (40%), it comes from that layer, 25-45 tiles from them ("A deepmaw is coming out of
the deep for The Colony!"), and only as many as the colony can stand; when a colony's scent draws raiders the sky's swoop on the land instead now and then (12%).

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

Inspect shows each animal in the faces' look (people.md, Faces): the model is rendered offscreen (colour and
surface-direction passes, `TexArtAnimals.Stage`), turned into the samples the faces' head pass makes (normal, material:
slick skin, fur or feathers, shell, scales, glow, eyes; lit by the faces' light) and set in glyphs by the faces' look
pass (`FacePainter.PaintSamples`, 64 columns by 30 rows) on the faces' backdrop. Portraits are cached per kind and turn
and built on demand. `--portraits[=FROM-TO|ID,ID]` shows a gallery of them (`--portrait-turn=N` from turn step N). **Turning:** in Inspect the player drags the portrait left or right to turn the animal (double-click: back to its pose; "◄ drag to turn ►" in its corner). Each of 24 turns (15°) is rendered and painted when first seen and cached (the nearest made one shows meanwhile); the frame is sized to the widest turn so turning never zooms. **Thin parts and dark coats** (a playtest saw the giant mole and cave bat break up as they turned): each sample takes any covered pixel of its own block when its centre misses, so a tail's root, a neck or a wing seen edge-on never falls between samples; very dark coats are lifted toward slate the darker they are and every covered cell gets a floor of light, so the side away from the light stays drawn; spread-winged fliers are seen from 34° up (wings, not a slab); a stub tail is set into the rump. **Every turn whole (December 2026):** renders are four times finer than the portrait (`RenderScale`) and each sample is drawn where at least a twenty-fourth of its block is covered (from the covered pixel nearest its centre), so legs, tails and wings seen edge-on stay solid instead of breaking into scattered glyphs; a turn that shows the beast narrower (a long fish or crocodile end-on) closes in on it down to 0.6 of the widest frame, so it never shrinks to a speck; spread-winged birds are seen from 52° up (wings from every turn, never a streak), other fliers from 34°; both faces of every surface are drawn (single-sided wings in the files); the camera stands far back so no beast is cut by the near plane; and the portrait is held to the left of its box (where the panel's text starts), so a panel wider than the screen never carries it out of sight. `--portrait-sheet=PATH` paints every kind (`--sheet-animals=FROM-TO`) from `--sheet-turns` (8) sides into one PNG (dev-commands.md). The turn and the drag are kept per kind outside the control, which Inspect rebuilds every tick.
## Saving and determinism

State: `Wildlife.SnapSave` (snapshot section "animals", version 49; 50: a semiaquatic animal running for the water; the other layers add no state: protocol 71; 51: the roaming groups, each animal's group, a raiding pack's strength and toll, each colony's scent: protocol 72; keeping clear of buildings adds no state: protocol 76; an older save gets its roaming groups on loading, none where its animals already are), in `StateHash` (part 28). Rolls are `Noise.Hash`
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
gallop, lunges as it strikes and flashes red as it is struck. **Picking** is by the sprite on the screen, not the cell:
`AnimalView.AnimalUnder` projects each drawn animal (where it is drawn: mid-step, afloat, aloft) and takes the nearest
whose sprite (a circle a little over the feet, of 0.7 × its reach, at least 10 pixels) holds the mouse; the hover card,
a click and the squad's hunt click use it (`DesignationTool.HoveredAnimal`), with the old cell test behind it. (Before,
the pick was the sim's cell only, so a beast mid-step, a big one or one lifted in the water or air was drawn where no
click found it; and a predator group prowling as a picture had no pick at all.) Hover and Inspect show kind, nature, what it is doing,
health and a warning; `--demo=animals[:live]` lines up all 129 (the water's in a pool beyond the field; `--inspect` with `--animal-look=ID` opens its Inspect).
