# Agent playtesting

An AI agent plays the real simulation a turn at a time through text (`tools/Colony.Playtest`), the way a new player
would, and writes up what it found: pacing, confusion, bugs, balance. Same rules as the game: every order is the
command a player's click issues.

## Running one

1. `dotnet build tools/Colony.Playtest` once.
2. Start a game: `dotnet run --project tools/Colony.Playtest --no-build -- new playtests/<name> [seed] [size]`
   (`playtests/` is gitignored; seed 12345 at 512 is the default). The world gets the New colony menu's neighbours
   (two civilizations, four wild sites, normal, established); change them with `civs=N wild=N difficulty=peaceful|easy|normal|hard
   history=none|young|established|ancient` after the size (`civs=0 wild=0`: none).
3. Give an agent `docs/playtest/AGENT.md` as its brief, with the game folder and any focus ("rush industry",
   "neglect food", "find bugs in homes"). It plays, keeps notes, and writes its report to
   `docs/playtest/reports/<date>-<name>.md`.
4. Watch what it built: `... -- export playtests/<name>` puts the game in the saves (main menu, Load game).

## How a turn works

`turn DIR` loads `DIR/game.colony` (an ordinary save), applies `DIR/orders.txt` (each order's answer is the game's own
message), plays 12 game hours (or the hours given), saves, and writes `DIR/report-NNN.md`: colony numbers, every
colonist and what they are doing, rooms and parts, threats, events, a 64x30 map and a height map. `prospect DIR X1 Y1 X2 Y2 [all]` lists every ore, gem and mineral in a box at all depths (`all`: sand and clay too). `dowse X Y z=LEVEL` sends a miner with the rods (once the colony has made some), `readrods ID SCORE` reads them (playing on until the dowser, sent back by the load, has them out again); the report's Orders section gives the rods' grade and each dowsing. `probe DIR X Y` lists
a column's tiles to the bottom; `view X Y LEVEL` (an order) shows one level DF-style. `DIR/log.md` keeps every order and answer.
The report lists porters (hall folk who haul) apart from the colonists; `porters X Y N|auto` sets a hall's; `folkfarm X Y` hands a farm field to the folk (farm hands from the halls). `cancel` never
removes zones: `unzone X1 Y1 X2 Y2 [stock|farm]` does. UNREACHABLE counts only orders no chain of orders leads to.
The report's Peoples section is the Peoples window as text: war bands, envoys waiting (`envoy ID yes|no`), each people
(stance and what it is made of, pacts, wars, its sites with their stuck step), foreigners within 60 tiles, captives
(`captive ID prisoner|labor|slave|release|free`), colonists the peoples hold (`ransom ID`), ruins, site deals and caravans.
Diplomacy is `parley CIV trade|borders|endtrade|endborders|insult|war|peace`; `offer SITE give ITEM N ... get ITEM N ...`
trades (only `give`: a gift); `waraim`, `callevy`, `levy`, `draftone`, `prison`; `dev [instant]` and `spawn ITEM N X Y`
for lab games. The map marks foes at war `E`, other peoples' `A`, captives `P`. The People list shows gear and hurt health.

Each load settles the game as a save does (loads are put down, work is picked again), like an autosave twice a day.
