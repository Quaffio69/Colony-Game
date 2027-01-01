# UI (Glyph UI)

The window system, controls, game windows, hotkeys, mouse, selection, notices, alerts and letters, sound and the main menu. Read before touching game/scripts/ui.

## UI (Glyph UI, `game/scripts/ui`)

- **Spec:** `docs/ui/GLYPH_UI.md` (approved direction; `glyph_ui_reference.html` is the live reference, when they disagree
  follow the reference). ASCII structure (a monospace cell grid, CP437 glyphs, `·` leaders, `▁▃▇` sparklines) with a
  modern finish (frosted glass panels, pills, thin bars, switches). The only backdrop is the game itself.
- **Core:** `GlyphTheme` (tokens from `game/ui/glyph_themes.json`, user options + window layout in `user://glyph_ui.json`,
  fonts, `Cell` = advance of M x font size x density, the generated Godot `Theme`: Label tone variations `Dim`/`Faint`/
  `Hi`/`Accent`/`Good`/`Warn`/`Bad`/`Info` and `...Bold`, Button variations default/`Primary`/`Ghost`); `GlyphDraw`
  (5x7 bitmap glyphs from `glyph_glyphs.json` drawn as rects, never the font; chips; bars); `glass.gdshader` (blur via
  screen mipmaps + panel colour, rounded mask, frame, title band; a `BackBufferCopy` before the UI so every panel blurs
  the game). Fonts in `game/fonts` (OFL): JetBrains Mono (default, variable weight), IBM Plex Mono, Space Mono, VT323.
- **Controls:** `GlyphPanel`, `GlyphWindow` (title row, − □ ×, drag/resize in whole cells, double-click maximise,
  `Header`/`Content` (scrolls)/`Footer`, `Build()` on open and theme change, `Tick()` 4x a second while shown),
  `GlyphManager` (z-order = child order, front = active, windows never narrower than their content (`NeededCols`, grown
  on tick; the body clips), hotkeys (a key toggles its window: open, focus, close), Esc order: placement, active window, main menu;
  Ctrl+Tab; the bar and its slot (`Docked`, `PopOut`, `DockBack`); status pill; layout saved), `GlyphChip`, `GlyphBar`, `GlyphSwitch`, `GlyphSegmented`, `GlyphSection`,
  `GlyphKV`, `GlyphSparkline`, `GlyphRow`, `VRule`, factory `G` (labels in cell widths, pill buttons that never take
  keyboard focus, so Space keeps pausing). **Tooltips:** `WithTip` (or `GlyphStatus.Tip`; a tip belongs to the control the mouse was on when it was set, and goes once the mouse is off it or it is freed, whether or not the control clears it; a control freed under a still mouse (a window rebuilding its rows: Inspect every tick) is not the mouse leaving: the tip is held a few frames and the mouse nudged where it is, so the rebuilt row announces its own, with no new delay: `GlyphManager.LiveTip`) shows a wrapped glass box at the cursor once the mouse rests 0.35 s (`GlyphManager.UpdateBanner`, `TipText`; at most 46 columns; a first line ended by `
` is a bold title); HUD items show
  the same box at once (`GlyphStatus.Banner`, `WithBanner`, `GlyphSegmented.BannerTips`). `KeyHints` draws controls as keycaps ("[Drag] a box  [Ctrl] remove"; `GlyphDraw.Keycap`).
  A click that rebuilds its own window must `AcceptEvent()` first (the control may be freed); theme changes rebuild
  deferred. Default window rects: negative X counts from the right edge, resolved on first layout.
- **Game windows (`GameUi`):** HUD pill (colony, date, people, food days, logs, planks, stone, mood, beds/homeless with
  daily ↑↓ from 8 samples a day, alert pill, view level, speed ‖ ► ►► ►►►), the bar, status pill (what the last order did and other messages, for a few seconds).
  **The bar** (`UI.HubBar`, bottom left; replaced the one-pill-per-window dock): five square buttons framed box-drawing
  style (10x4 cells, key in a notch on the top edge, `+N` on the bottom edge for views popped out): **Orders** (orders,
  zones), **Build** B (structures, workshops), **Stats** (colonists C, stocks I, production F11, chronicle L, peoples), **Manage** (work J, housing
  H, military M, council, faith, trade F6, stockpiles F8), **Menu** Esc. A category opens its last view in **the slot** above the bar
  (one window at a time, its bottom on the bar, resized from its top edge); its button again closes it, another swaps
  it; a view's own hotkey opens it there too. A docked window has a **ribbon** of its category's views along its bottom
  (`WindowRibbon`; Build and Orders are one `BuildWindow` each whose two pages are ribbon views). The title's first
  button (or dragging the title) **pops it out** to float where it last floated (`WindowState.Float`, saved), so another
  view can open in the slot beside it to compare; the same button docks it back. No minimise. Free windows (no bar
  category, reached by key or the main menu): Inspect V, Help F3, Appearance F2, Graphics F10, Sound, Letter, Dev mode F7, Tests F1.
  **One source for tools:** `UI.Tools` names every tool (icon, colour, name, short name, one line on what it does, key hints, DF hotkeys) and names built things with their material first ("Plank wall", "Flagstone floor", "Thatch roof"); the Build window, ribbon, tool card and help all read it. Windows and hotkeys: Colonists C (Overview/Needs/Family,
  click to find), Stocks I, Orders and Build B (`BuildWindow`, pages Orders (digging, plants, remove) / Zones (storage, farms, homes) in the Orders window, Structures (walls by material, doors & windows, floors, roofs, stone blocks, waterworks, conveyors) / Workshops (mark out, then stations) in Build; groups (each with its own glyph: ▼ digging, ≈ waterworks, a sign per workshop chosen by id) | items with hotkey and cost and a few dimmed words on what each does (`ModeBrief`, `RoomBrief`, a station's products), a tooltip each (a group's tooltip says what it is); footer
  with the tool's name, what it does, its key hints and size/Turn/Done (the row under the mouse: what it is and costs, in two lines; nothing picked: what the selected group is, e.g. a workshop's or monument's about); drives `DesignationTool`'s public selection API; closing it drops build tools unless the other is open), Chronicle L (four pages: History, the colony's chronicle by era with Rename and New era, each entry set down, only remembered or forgotten, see `culture.md`; News, the passing news; Heraldry, the colony's banner drawn as a shield with its blazon and a designer stepping through each part or rolling anew, and its heroes: colonists with epithets and those named of old; Ways, the colony's customs with each one's lean, both ways as buttons (take up, turn, forsake), its holidays by date and the peoples' ways; the hub shows the banner by the colony's name, the Peoples window each people's), Council (Manage; `CouncilWindow`: the five seats side by side, wrapping, each drawn as an ASCII throne (`CouncilSeatArt`: blocks, lines and the symbols fonts lack drawn as shapes) with the flair of its field (anvil and ingots, spears and shields, shelves and candles, pennants and scales, houses and a hearth), the holder's face inside it and their name on its plaque (★ once their petition is granted; click: find them); under each its gift, its holder's petition and how far along, Appoint/Replace (the champions who may sit, longest-serving first, with their seat and petition) and Step down)
  (events + cave-ins, sticks to the bottom), Housing H, Work J, Inspect V (home/workshop under the cursor), Stockpiles F8 (`UI.StockpileWindow`: one stockpile's settings at a time, ‹ › to step; name field, priority pills, a haul-from `GlyphNotchSlider` (10 … 500 … 2000 tiles, then any distance; one command on release), cap − +, a reserve switch, workshop access pills with a switch per workshop, items by category folding open to single items; opened from Inspect's Settings button on a stockpile), Military M
  (fighters: colonists, then levies, each with health, gear and a draft switch (a levy's: in the squad or at ease at its
  hall); a scouting row (party size − +, Send scouts, Recall all) and the scouting parties out, each with Recall), Trade F6 (`UI.TradeWindow`: offers and deals
  with Accept/Counter/Decline/Withdraw and delivery progress; an offer composer: give from your stores, ask from
  theirs, click to add, − + (Shift: tens); with a site, Give as gift sends your side asking nothing; diplomacy itself is
  in Stats, Peoples: envoys to answer, pacts, insults), Dev mode F7 (`UI.DevWindow`, see below), Tests & demos
  F1, Appearance F2 (theme, frame, corners, font, size, spacing, UI scale, glass/shadows/chips), Help F3 (keys, debug).
  Home key looks at the colony; G opens the draft window (`UI.DraftWindow`, combat.md: champions and every hall's levy; its Squad orders turns on `DesignationTool.SquadOrders`: click ground to march; G/RMB/Esc: done), Shift+G stands everyone down, Ctrl+C copies the selected workshop or home (else starts the copy box; see Copy tool below). **Orders ribbon** (`UI.OrdersRibbon`): a
  pill row beside the bar with every order's icon, name and hotkey (DF-style display: lowercase = the key, uppercase =
  Shift+key; `Tools.Hotkeys`): n dig, y stairway, u up, k down, o up/down, t chop, p gather, P stockpile, F farm (again: next crop),
  B stone block (dams), O demolish box (DF o: remove construction), X (or Del) cancel box. DF letters where free (d/j/i are pan right, Work, Stocks). It shows while an order
  is in hand (any order hotkey brings it up) and the Orders window (which lists them all) is closed; clicking picks.
  Window hotkeys ignore Shift (shifted letters are orders). The ribbon and the bar are `GlyphManager.Blockers` (no clicks
  through to the world). **Mouse:** no tool by default (`ToolMode.None`): LMB drag moves the view level (14 px a level,
  up = up), and with any tool in hand Shift+LMB drag does (while boxing it moves the box's free corner, so a box can be
  clicked on one level and finished on another; Shift and Ctrl tapped alone no longer change the level), RMB drag pans (`CameraRig.Pan`: the ground follows the mouse),
  RMB click (≤ 6 px) steps back: aborts the box, then drops the tool (`CancelPlacement`, also Esc). Ctrl+LMB starts
  the removal box for any tool (stockpile and farm tools: `RemoveZones`; the cancel box `CancelOrders` never removes zones). **Boxes** apply on drag-and-release, or click one corner and then the other (`_pressAt`). **Stone blocks** (`ToolMode.Block`): the box's corner is the ground a block stands on (`BlockGround`: the top of the clicked tile, the open cell in front of a side face dropped to the ground, raised over blocks already planned so a click on one stacks), and the box and cursor are drawn at the level the blocks go, a level above it. **One wall tool** (`ToolMode.Edge`, for walls, doors and windows): click an edge for one piece; drag along it for a line (`EdgeLine`); drag more than half a cell away from it (walls only) to wall round the box between the edge and the mouse (`PlaceOutline`; Ctrl: `ClearWalls`); it ends on release. **Auto-Structure** (`ToolMode.House`, Build > Structures > Buildings): drag a box of ground and a whole building is planned in it. Its submenu (the rows under it in Buildings, `BuildWindow.BuildingItems`: ◄ ► steppers, a click on a row steps on) picks its own **material** (the walls; the floor and roof change to go with it, `Houses.Matching`: logs thatch over plank floors, rubble thatch over flagstones, planks shingle, cut stone slate over flagstones, brick clay tile over tiles), then floor, roof, **windows a wall** (0-3) and storeys, apart from the wall, floor and roof tools' picks (`DesignationTool.HouseWall`/`HouseFloor`/`HouseRoof`/`HouseWindows`); the footer offers windows and storeys while it is in hand. `[ ]` (or Z/X while dragging) sets the storeys (1-6); the box is drawn through every storey, green when it fits, red with every cell in the way marked, and the door (brown) and windows (pale blue) marked where they will go (`Houses.Survey`, cached per box/storeys/world revision); the tool card names the materials and the first problem; release issues `PlaceHouse` (Ctrl: cancels the plans in the box). **Copy tool** (`ToolMode.Copy`, `DesignationToolCopy.cs`; Ctrl+C, Inspect's Copy button on a workshop or home, or Build > Structures > Buildings > Copy): Ctrl+C copies the selected room (else the room under the mouse) with the building round it (`Copies.Capture(sim, faction, room)`: everything in the box its cells span, the walls on its outline, the storeys and roof above, but of the rooms only that one); with nothing to copy it starts the copy box, which lifts whatever is built or planned in a box (`Copies.Capture(sim, faction, a, b)`, trimmed to what is there). The copy goes in hand (`CopyInHand`): a ghost follows the mouse, centred on it with its lowest level over the hovered ground (floors, decks and roofs as plates, walls/doors/windows as panes, room cells tinted the room's colour, stations as blocks), green when it fits, red with every cell in the way marked (`Copies.Survey`, cached per spot/turn/world revision); R / Shift+R turn it a quarter (`CopyTurns`); a click issues `PlaceCopy` and the copy stays in hand for the next, until RMB / Esc. **Move tool** (`ToolMode.Move`, `DesignationToolMove.cs`; Build > Orders > Move, Inspect's ↔ Move on a statue, a workshop's "Moving stations" section, or a piece lying loose): click a statue or a workshop station to pick it up (`MoveFrom`; it faces as it stands), then where it goes: a ghost of its footprint (a statue's front bar) follows the mouse, green where it can stand, red where not (`Relocations.Check`, the build rules), R turns it; a click issues `MoveFurniture` and the tool waits for the next piece; RMB puts the piece back, then drops the tool. Inspect on a piece being moved says where to and who has it, with Call off (`CancelMove`); the cancel box calls off moves in it and the demolish box breaks up pieces lying loose (people.md, Moving furniture). **Dowsing rods** (`ToolMode.Dowse`, Shift+N, an order on the ribbon though appended after the build modes): a click on a floor with rock over it asks for a dowsing; a flat ghost on the hovered floor is green where it may be, red with the reason where not (`Dowsings.Problem`). The reading (`DowseWindow`, id `dowse`) opens by itself when the dowser holds out the rods, once (`GameUi.WatchDowse`); put down, it comes back when the tool is picked again (world.md, Dowsing). The tool card names it ("Copy: Carpentry, 6×4, 2 levels") and the first problem. **Add Storey** (`ToolMode.Storey`, under
  Auto-Structure in Buildings, with its own "Dormers a side" row, 0-3, `HouseDormers`): drag a box over a building, at any
  level (the roof is looked for from two levels under the box's corners up, `DesignationTool.StoreyPlan`); it uses
  Auto-Structure's material, floor, roof and windows. The preview is the storey's box on the level it will stand on,
  green or red with every cell in the way marked, its windows marked; the footer offers windows and dormers; release
  issues `AddStorey` (Ctrl: cancels the plans on its level). **Dormers** (`ToolMode.Dormer`): a box like the Roofs tool
  puts dormers on its roofed cells (`SetDormers`), Ctrl takes them off. **Dig priority:** the dig and stair tools (`DesignationTool.IsDigTool`) take `[ ]` for the priority their orders get (1 dug first ... 5 last, default 3; `DigPriority`, shown in the tool's name and card); each box sends `SetOrderPriority` after it (silent: `ShowResult` ignores an empty message). The hover card says "ordered: dig, priority N". **Levels** read from level zero (`WorldInfo.Level`: z minus `VoxelWorld.ZeroLevel`, negative below), in the HUD, hover card and Inspect; unexplored rock is named "Unexplored rock" (`WorldInfo.GroundName`). `--orders` opens the Orders window. **Selection (`SelectionView`, `Main.Selection`):** a click (≤ 6 px, level
  unchanged) with no tool picks what is under it (`Pick` records: colonist in the cell, room, stockpile or farm
  field (`ZoneCells`: zoned cells joined 8-way or a level up/down), blueprint, pile, a colonist beside it, else the tile)
  and opens Inspect, but only for something of interest (`SelectionView.Selectable`: a colonist or machine, room,
  zone or blueprint); a click on a bare tile or a pile clears the selection instead (the hover card names those); accent plates over a room/zone, a ring under a colonist, a box otherwise; with no tool the room or
  zone under the cursor gets faint plates (what a click would select), and the building under the cursor (else round the selected room) opens up (the **building reveal**, `BuildingReveal`): any wall, roof or upper floor picks the storey it belongs to (`Tool.IndoorUnderCursor`: the first room, floored or roofed cell the hover ray enters), and everything over that storey (the storeys above with their walls, floors, furniture and folk, and the roofs) rises apart and dissolves in about a quarter second, settling back when the cursor leaves. A storey is a room or the cells walls shut in (`World.Enclosure`), so unzoned houses open too; the hover ray passes through what is lifted; Alt+wheel steps it a storey down or up (ground floors, halls under them, tower rooms), kept while the cursor stays over it. See rendering.md. Esc / RMB click clear it (`Tool.NothingToCancel`,
  the last step of `CancelPlacement`). Colonists and Military rows select too. **Inspect** (V) shows the selection, else
  whatever is under the cursor: colonists in **tabs** under the header (`InspectColonist.cs`; its rows are the compact sheet rows of `InspectSheet.cs`: a fact's label in a dim column with its value straight after it (no dotted leader), a meter a `GlyphMeter` (an icon, a label, twelve square cells in its tone and its value); each tab in its hue (Info accent, Health body, Mood mind, Social kin, Gear arms, Skills craft, Story lore: the chosen tab's pill and its sections' frames; `docs/ui/GLYPH_UI.md` 4b); skills in their tier's colour, names you can click in `link`; constitution and skills use the same cells, in the way of RimWorld and Dwarf Fortress unit sheets; the chosen tab is kept from one colonist to the next; a header row of its own, built once, so clicks are never lost to the rebuild): **Info** the short sheet (a small portrait beside what it is doing (a highlighted line of its own), health/food/rest/mood as short block meters, home, spouse, drafted, keeper, council seat, then notes for what needs seeing to: drowning, struck down, starving, unhappy days before it leaves, homeless; a captive's fate and orders), **Health** (health, armour and block, state, last hurt, food and rest, floats or sinks and breath, scars), **Mood** (its thoughts: mood now and what today adds up to, rising or falling, then the day's mood term by term from `Society.Today` (`MoodToday`; the sim's own sum, so the list always adds up): home "of 50", belly "of 20", living standard "of 30", likes met, mist, leisure, sites near home, relics, each of the colony's ways (`Ways.MoodParts`), the hearth's hidden boon unnamed ("a warmth at the hearth"), dread, revelry; then the four likes ticked when met, favourite things), **Social** (spouse and family, every opinion from friend to rival with the names as buttons that select them, faith, council seat and petition, overheard talk), **Gear** (damage, time a blow, reach, armour; weapon, armour, shield; relics borne with their traits; in hand; pack), **Skills** (learning level, the recipes it may work and how many the next level opens, work priorities as clickable cells like the Work window's, the work it likes, swimming, a performer's art), **Story** (epithet and why, born or joined, foes felled, deeds in the chronicle, works, memories no one wrote down, then the full turnable portrait and its looks in words). Machines and folk get Info, Health and Gear; children no Gear or Skills; captives no Mood; `--inspect-tab=NAME` opens one (with `--inspect-colonist` or `--hero-inspect`). The game has no injuries or skill levels yet: the tabs show what the sim keeps;
  homes and workshops as before, stockpiles (cells, racks, stacks used/capacity, contents), farm fields (crops sown,
  ripe), piles (role), blueprints (what they wait for), tiles. Every panel opens the same way (December 2026, the
  user found them hard to parse): a `GlyphTitle` head (chip, name in bold, what it is on its own dim line, wrapped, never
  cut; the long explanation in its hover tip instead of a paragraph), then a `GlyphStats` strip of the key numbers (a
  bold value over a faint label each, spread across the row, wrapping when narrow, a tip each), short `Note` lines (`GlyphCallout`: bad, warn and good ones on a wash of their tone with a bar down the left)
  (glyph + one sentence) for warnings, and `Section`s: each a `GlyphFrame` in the panel's hue (accent unless a colonist tab's) holding the rows after it until the next section or anything added straight to Content (panels add with `Into.AddChild`); the colour rules are GLYPH_UI.md 4b; explanations live in row tips. Its panel is rebuilt every tick, except while the
  pointer is on one of its buttons and it still shows the same thing (`GlyphWindow.PointerOnButtonIn`; a button freed under
  the mouse flickered and lost clicks; also on a row with a tip or a portrait (meta `GlyphWindow.HoldsTip`) and while a mouse button is held); any window that rebuilds rows (`G.Clear`) then sends a motion where the mouse already is, a frame later, so the row made under a still mouse hears it come in (Godot only sends MouseEntered on motion: hovers and tips otherwise dropped until the mouse moved); a press refreshes it at once and again after the next sim tick; Go to, Follow (camera tracks the colonist until
  WASD/RMB), clear; a tile lists what is built and lying there with materials. **Hover card** (`UI.HoverCard`, `UI.WorldInfo`): inspect on hover, a glass card at the bottom right describing what is under the cursor (what a click would select on the title row, its subtitle on its own wrapped row so a rank or tier is never cut off, its facts as label and right-aligned value where they are numbers (`InfoCard.KV`), a faint rule, then the tile's facts: ground and level, on the surface of a tectonic world its biome, temperature and rain, floor, roof, walls/doors/windows by side with materials, plants, water, parts "of logs", plans and what they wait for, piles; a hint for click and F); hidden over the UI and while boxing. **Hall tag** (`UI.HallTag`): with no tool in hand, the folk hall under the mouse shows "x/x folk" (living there / it houses) on a glass pill over its hamlet's tallest roof, edged in its tier's colour (warn when full); hidden over the UI, while boxing and in the menu. **Talk icons** (`UI.TalkIcons`): colonists talking show a small glyph over both heads for what the line is (a greeting, a quarrel, a joke...; the speaker's pops in, the listener's smaller and fainter), not words (the user found the speech bubbles ugly); the words are in Inspect ("Overheard"); see people.md. World marks like these are the first children of the `GlyphManager`, so they draw under the glass and the windows. **Notices** (`UI.Notices`): the tool card (bottom centre, accent pill: the tool's icon and name from `Tools`, its key hints as keycaps, the box size or wall piece count,
  the box size or why it can't be placed), the box size at the cursor while dragging, a Paused pill, and toasts for the
  colony's passing news (coloured by the event's severity; click: go to whom or where it is about, else the Chronicle; the big
  events come as letters instead, see Alerts). Window shadows are a tight contact shadow (the old 34 px one smeared
  a dark band under windows). **Main menu** (`MainMenu`, solid `bg` backdrop for now): Continue, New colony (seed,
  map size (Small 512² to Colossal 16384² (maps past 8192 since the water's pipes stopped packing a block index), each named with its side, generation time, memory and the machine it suits on
  lines under the row that wrap within the box, `MainMenu.MapSizes`; where a size's measured peak (`PeakGb`) passes three
  quarters of the machine's memory a caution follows, past all of it a red warning that it will page and may fail, and
  Start must then be pressed twice ("Start anyway"); a world that fails to make, out of memory or otherwise, brings New
  colony back with why, its seed kept, and the heap compacted), colonies, and a World section: climate, rain, seas, peaks, rivers, each a segmented row with tips, kept for
  the session in `Main.WorldOptions`; Start makes the world on a background task, `MainWorldGen.cs`, and the menu becomes
  the **loading screen**: "Making the world", the recipe, a map of the world as it forms (the plates and the rain in
  colour, pixel-sharp; from the valleys on an old chart that shows the shape of the land and not what grows there:
  `old_map.gdshader` draws `WorldGenProgress.Chart` (RGBA: height, sea, woods, fresh water; `Landform.Chart`,
  `Terrain.Chart`) as parchment with an inked coast and ripples off it, rivers and lakes, contour lines, hatched slopes
  and tree marks, in a glyph frame) beside the step under way (an accent title such as "Eroding valleys" or "Baking
  deserts" and a line about it), the progress bar and the last ten finished steps with their times; Esc can't close it;
  under the recipe, the seeds turned down because their seas didn't fit the Seas option (`SeaFit`, world.md) and the one
  kept; **Stop** (`Main.StopGenerating`: `WorldGenProgress.Cancel`, the generating thread throws at its next step and
  the world is let go of) brings New colony back and the old world plays on ("Stopping…" until the step ends). Once the
  terrain is made the screen becomes the **embark map** (`MainMenu.BuildEmbark`, "Choose where to land"): the terrain in
  biome colours as big as the window allows (`EmbarkMap`, `Terrain.Picture`), the generator's pick as a small diamond and
  the landing as an accent box (~64 tiles) with a cross; a click snaps to the best flat, dry ground near it
  (`Terrain.LandingNear`) or says there is none; beside the map the landing's biome, height over the sea, hills to dig and
  nearest water (`Terrain.DescribeLanding`), the biome under the mouse, and Embark here (`Main.Embark`: the rest of the
  world is made round the spot behind the loading screen, as before), Suggested spot, Another world (a new seed, same
  options, `Main.AnotherWorld`) and Back (stops). Dev runs (`--gen-world`, `--gen-shot`, `--embark=auto`) skip the map.
  The scene reloads onto the new world when it is done and the screen stays up, sim waiting, with a last step "Raising
  the ground" until the view round the colony is built (`Main.FinishGenerating`, `ViewBuilt`, 2 min at most): the first
  sight of a world is the finished one),
  Save, Load, Multiplayer, Dev mode (switches it on and opens its window), Graphics, Appearance, Sound, Help, Tests, Quit to
  title (autosaves first; not online), Quit (the bar's Menu button opens it too); opened by Esc when nothing is left to
  close; the sim waits while it is up. **Saving box** (`UI.SaveBox`, on the overlay over everything): F5 and the autosave put
  up a small centred panel, "SAVING" (the save's name under it) or "AUTOSAVING", with a `GlyphBar` and its percentage while
  the save writes; it takes the mouse (the world waits too) and goes when the save is done (`--save-box=0.4` holds it up).
  **Title screen** (`UI.TitleScreen`, `MainTitle.cs`): a player's launch (no command-line flags), `--title[=SEED]` or Quit
  to title opens the game on it. Behind it a fresh 256² world (a new seed each launch, 7 colonists going about their
  day, never saved), the sim running and the camera looping slowly round the landing (a lap every five minutes); the HUD,
  bar, ribbon, notices and windows hide (`GlyphManager.Title`). A shade from the left under the name, carved in big 5x7
  glyph blocks in the theme's accent with depth below and a glint sweeping across every 7 s, the tagline under it; a
  column of entries (mouse, or Up/Down/W/S and Enter; the chosen one slides right behind a ► and an accent bar, what it
  does written under the column): Continue (the newest save by name, day and age), New colony, Load game (off with no
  saves), Multiplayer, Settings (Graphics, Interface, Sound, Keys & help: the title steps aside while that window is open and
  comes back when it closes), Tests & demos (dev builds), Quit. A page opens in the glass panel right of the name (or
  beside the column, below it, on a narrow screen) and the column marks it; Esc goes back to the column. Making a world
  and loading take the screen (the column hides, the panel centres over the live world). A tip at the foot, right, in a
  dark pill, changes every 9 s (true hints of the game). `--menu-page=PAGE` opens the title (with `--title`) on a page.
- **Alerts and letters** (`UI.AlertStack`, `UI.AlertKinds`, `UI.LetterWindow`; RimWorld's way, not Dwarf Fortress's): a
  column down the right edge under the HUD. The sim tags every announcement with a `SimEvent.Kind` (`EventKind`: News,
  Good, Bad, Arrival, Death, Downed, Raid, Attack, Envoy, Trade, Loss, Captive, Relic), the colonist it is about
  (`Subject`, an id), where (`At`) and the other side it concerns (`Party`, a faction id: an envoy's people, the colony
  offering a trade; snapshot 76); `ColonySim.Announce(text, colonist, kind)` fills the first two from a colonist (snapshot 56
  saves them). The game reads severity from the kind: **threat** red (death, downed, raid, attack, captive), **warning**
  amber (bad, loss, cave-ins), **good** green (good, arrival, relic, trade), **word** blue (envoy, news). First in the
  column come the **alerts**, ongoing problems worked out from the sim twice a second and shown until resolved: a raid
  on the map (beasts come for the colony, war bands raiding it), colonists downed, starving, about to leave, a war band
  on its way (hours till it comes), food under a day, an envoy waiting for an answer, trade offers, homeless, idle (at
  leisure, nothing to do, for over an hour of the day; tracked by the view). Threat alerts pulse. A click steps through
  the colonists (or places) it concerns, centring the camera, selecting each and opening Inspect (raids, war bands and
  envoys open Military / Peoples too); a right-click hides it until its count grows. Below them the **letters**, the big
  events (raid, death, captive, newcomer, envoy or trade offer, loss, relic, and cave-ins from `RecentCaveIns`), newest on
  top, sliding in with the chime of their severity; a solid seal in the severity's colour carries the kind's glyph, the
  title is bold until read, the age on the right; they fade after two days (at most ten). A click opens it in the
  **Letter** window (title, date, what happened in the severity's colour, a few lines on what it means and what to do;
  Go to, the window that answers it: Military, Peoples, Trade, Colonists, Relics; Show civilization when its party is a
  people, the camera to their capital's heart monument at its level; Dismiss) and centres the camera on its
  subject, selecting them and opening Inspect on them (a newcomer, an envoy in person; else the place, at its own
  level: a column is never shown at the world's floor); a toast's click does the same. A right-click dismisses. A raid's letter also acts on the speed (the Sound window's "On a big threat": keep
  going, back to normal speed (default), pause; never online). The column sits under the windows and glides left of any
  window open over it. Passing news (everything not a letter) stays a toast under the HUD (Notices); attacks and
  downings chime. `--letters[=open]` posts one letter of each kind (and opens the newest).
- **Sound** (`Audio.Sfx`, `Audio.SoundSynth`; the game's first sounds): no audio assets; every sound is synthesised in
  code at startup into an `AudioStreamWav` (16-bit mono, 44.1 kHz, a fixed-seed noise hash): a dry tick for UI clicks
  (buttons via `G.Button`, switches, segmented pills, rows, cyclers, the bar and ribbon, the title's entries), the alert
  chimes (good: two bell notes rising a fifth; word: one soft bell; warning: a marimba pair falling a third; threat:
  three low horn pulses under a bell) and a low rumble for cave-ins. Buses (`game/default_bus_layout.tres`, and made at
  runtime if missing): Master, with UI, Alerts and World sending to it; clicks play on UI, chimes on Alerts, the rumble
  on World. A few players per bus under the `Sfx` node of `GameUi`; the same sound asked again within a moment plays
  once. **Sound window** (`UI.SoundWindow`, main menu and the title's Settings): a slider per bus (master, interface,
  alerts, world; squared, so half way is about -12 dB; each plays a sample as it moves), Mute everything, a button per
  chime, and On a big threat. Kept in `GlyphOptions` (`VolumeMaster`, `VolumeUi`, `VolumeAlerts`, `VolumeWorld`, `Muted`,
  `ThreatSpeed`) in user://glyph_ui.json with the other preferences (saved half a second after the last change;
  Appearance's Reset leaves them be).
- **Dev mode** (`ColonySim.DevMode`, `ColonySimDev.cs`; commands `SetDevMode(On, InstantOrders)` and `DevSpawn(At, ItemId,
  Count)`, so saves replay it; single-player games only): every blueprint stands the tick it is placed, with no
  materials (structures via `CompleteConstruction`, never a wall on a colonist; room parts via `Rooms.InstantBuild`);
  with "orders done at once" up to `DevOrdersPerTick` (4096) unclaimed orders a tick are carried out, top level first;
  recipes and room status ignore schooling. The window (F7) switches it, sets how many to spawn (1/10/50/200) and lists
  colonist, folk, machines, then every good by category: pick one and the `Spawn` tool drops it where you click
  (machines roll out fuelled; folk move straight into the halls with room, so they need a hall first). It also lets a
  colony switch side (the Side row on the main menu). Below the switch, a Demos section offers every dev demo by group
  (building, industry, people, world, threats; the list is `Main.Demos`, shared with Tests & demos F1): each is built
  beside the colony and framed, the same as its `--xxx-demo` flag (every demo flag has an entry, its variants too: huge
  dig, cavern lake, tall house, materials, gear and gear live, relics, sky, statues). A **Statues** tab (`UI.Sandbox`, `StatueSandbox.cs`) sandboxes statues: pick what one
  shows (random, imagined, a colonist, an animal, a god, a chronicle moment) and which, the material, small or grand,
  the carvers' race (their voice and faces), a carver (quality from Artistry) and a seed; it draws that design's
  portrait, title and description (`Statues.Design`, nothing placed); Reroll tries another seed, Place it puts the
  Statue tool in hand with those choices (`--statue[=SPEC]` opens it, `docs/dev-commands.md`). `--dev` starts a game with it on. Snapshot
  10, `StateHash`. **Reveal everything** (a switch under "Orders done at once"; `--reveal-all`): draws the world as it
  is (`VoxelWorld.SetShowAll`): no fog of war (neither over the land no colonist has seen nor on the cut surface), unbreached caverns and cavern lakes shown, unvisited
  sky islands drawn as they are. A view setting only: the sim still decides by `IsUnseen` and `SkyIslands.Found`, so
  nothing is saved or hashed and no island counts as found; views use `LooksUnseen`/`Veil`, and those holding meshes
  redraw `ShowAllChunks` on `ShowAllChanged`. Turning dev mode off turns it off.
- **Item art (`UI.TexArt`, `TexIcon`; designs in `TexArtDesigns.cs` and `TexArtMachines.cs`):** every good is a dense
  picture made of characters, not a grid: glyphs of many sizes, rotated and overlapping, drawn from IBM Plex Mono
  SemiBold as an MSDF font (JetBrains Mono for symbols Plex lacks, the Glyph bitmaps for ☼ ♠ ♣ ♦). The variable
  JetBrains font breaks under MSDF on overlapping contours, hence Plex. Each good has its own design, built from shapes
  (ellipses, cylinders, polygons) filled with a texture that suits the material: wood grain of `-=~`, rock of `#%@`,
  powder of `.:`, brushed metal with a sheen, `8`s strung into chainmail and necklaces, `/` hairs that sway on fibre and
  quills, `o`s rising from flasks, teardrop flames, spinning gear teeth. What reads best: every part edged with strokes
  (`Edges`, `Capsule`), filled in neat rows with little jitter (`Plate`), one lit accent; a jittered hatch over a whole
  body reads as fuzz (the first machines, redrawn). A design is a list of marks built once per good, seeded by its id;
  animation (sway, drift, twinkle, flicker, spin, orbit, sheen, pulse, bob) only moves marks. Used in every menu that
  shows a good large: the production tree (nodes make still icons lazily as they scroll into view; the picked and
  hovered goods and the strip portrait play), the workshop output cards, a pile in Inspect. **Simple sprites**
  (`TexArt.Simple`, `TexArtSprites.cs`): each detailed design boiled down to an upright 12x7 grid of characters (per
  cell the glyph its marks use most, front marks counting more, line glyphs turned to the nearest upright slant; their
  mean colour), so the two always match; they draw items on the ground (rendering.md, item sprites).
  `--art-gallery[=simple][:ids]` lays them all out. **Animal portraits** (`TexArtAnimals.cs`, `AnimalPortrait` in
  Inspect under the animal's name): an offscreen render of the animal's model painted by the
  faces' look pass (wildlife.md, portraits; people.md, Faces), turned by dragging; `--portraits` lays them out.
  **Statue portraits** (`StatuePortrait` in `TexArtStatues.cs`, Inspect on a statue and the dev Statues tab) turn the
  same way: press and drag to walk round the statue in 15° steps (the back too), double click to set it back; the drag
  follows the mouse through rebuilds and never reaches the world (culture.md, Statues).
- **Workshop output cards (Inspect, workshops):** machines are grouped by station and what they make; each group has a
  head row (count × station, at work, units a minute between them) and a card per output its station can make: the
  portrait, name, the rate the group would make it at (each machine's own batch and rate: `Rooms.Rate`, less under the open sky), its inputs as count
  and coloured glyph, the colony's stock in the corner, "needs Scholar" (dimmed) when no colonist is schooled enough.
  The cards being made are framed in the accent and play (with several, ● marks the one on the bench now, and each carries
  its priority on its foot, ‹ priority 5 ›: a click on an arrow issues `SetRecipePriority`, 1-10); others play under the
  mouse; a click adds the card (`SetRecipeOrder`) or drops it (never the last), shift-click makes only it (`SetMachineRecipe`). Head rate: each order's rate by its share of priority. One Keep in store row per goods order. Formerly a click issued
  `SetMachineRecipe(cell, item, Alike)` for the group (F over one machine still steps it alone). Cards are buttons, so
  Inspect holds its rebuild under the pointer. "In the production tree" opens the tree on the room's product. Another colony's workshop shows its cards read-only (no click, its owner named in the tip, no limits); its hall hides porters and levies, its guild hides the charter: the sim already refuses those commands, the UI no longer offers them.
- **Workshop efficiency (Inspect, workshops; `InspectorWindow.EfficiencyRows`):** a section headed with the machines' speed
  ("Efficiency · 130%", a range when they differ), a line each from `Rooms.RateLines`: ✓ green what helps (tools +30%,
  monuments +15%, under a roof), ✗ red what is missing or hurts ("No tools", "No lantern", "Loom: open to the sky −40% (2 of
  3)"), · faint notes ("Saw bench: works in the open"); room-wide lines first, then the roof a line per kind of station. Each
  line's hover banner says what it is and what to do. It replaced the "Tools and fittings" count list. The Crates section
  starts with who places them: "Kept by the workshop" with a Place by hand button, or "Placed by hand" with Let it keep them
  (`SetCrates`).
- **Workshop supplies (Inspect, workshops; `InspectorWindow.SupplyRows`):** a line per input of its machines: held in its
  crates of what it keeps there (two batches), the colony's stock, and on hover where it comes from (a workshop of yours that
  makes it, your fields, or the item's `source`), green when stocked, white while haulers bring it, yellow when only a
  maker of yours could bring it, red with what to do when nothing does.
- **Farm field Inspect (`InspectorWindow.FarmPanel`):** titled by its crop's farm tool (glyph, colour, "Grain farm"), a stats
  strip (sown of spots, average growth, ripe now or next ripe in days or hours, a day's yield), then per crop a growth bar,
  each harvest, the cycle and a day's yield, and its growing conditions as ✓/✗ lines (`CropReport.Lines`, the same rows as a
  workshop's efficiency); **Crop** chips (one per crop some plot can grow, the current lit; `SetFarmCrop`), Farmers, Harvest
  limits. The hover card over a field names its crop's farm and the plot under the pointer: its growth and "ripe in ~N", or
  that it can't grow there, or waits to be sown.
- **Production tree (`UI.ProductionWindow`, Stats, F11, `--tree[=ITEM]`):** every raw resource and recipe output as a
  node (portrait, name, workshop or source, stock, ● when one of the colony's machines makes it now), read top to
  bottom (the user's call, December 2026: simple ingredients at the top, scroll down the pyramid to the advanced goods):
  a band per tier (RAW, TIER I...), its goods in centred rows as many to a row as the pane is wide (laid out again when
  it changes, so the tree only scrolls down; it opens at the top), each band ordered by where its inputs read. No
  threads unless a good is under the mouse (drawn everywhere they cluttered it): then Bezier threads run down from its
  inputs (accent) and from it to what it goes into (info). The good under the mouse (else the one clicked) lights its
  whole upstream chain and its uses and dims the rest, its portrait playing (`--tree-hover=ITEM` fakes the mouse on one
  for screenshots). Drag or middle-drag pans, the wheel scrolls. The
  strip along the bottom tells the picked good's story: tier and category, workshop and station, who may make it, stock,
  its recipe (inputs click through), rates for the smallest and grandest machine, and what it goes into.
