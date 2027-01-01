using System;
using System.Collections.Generic;
using System.Linq;
using Colony.Core;
using Colony.Core.Agents;
using Colony.Core.Industry;
using Colony.Core.Orders;
using Colony.Core.World;
using Godot;

namespace ColonyGame.UI;

/// <summary>
/// What is at a tile, laid out for the hover card and Inspect: an icon and title (the thing a click would select),
/// a short subtitle, a few fact lines (with materials: "Plank wall north, east", "Flagstone floor", "Saw horse of
/// logs") and a hint for what a click or key does there.
/// </summary>
/// <summary>One fact on a card: a glyph and text, or a label and a value (drawn right-aligned), or a rule (Tone "Rule").</summary>
public readonly record struct InfoLine(string Glyph, Color Color, string Text, string Tone, string? Value = null);

public sealed class InfoCard
{
    public string Glyph = "·";
    public Color Color = Colors.White;
    public string Title = "";
    public string Sub = "";
    public readonly List<InfoLine> Lines = new();
    public string Hint = "";

    public void Add(string glyph, Color color, string text, string tone = "Text") => Lines.Add(new(glyph, color, text, tone));
    /// <summary>A label with its value at the right ("Folk ...... 240/300").</summary>
    public void KV(string glyph, Color color, string label, string value, string tone = "Hi") => Lines.Add(new(glyph, color, label, tone, value));
    /// <summary>A faint rule: what the thing is above, the ground's facts below.</summary>
    public void Rule() { if (Lines.Count > 0 && Lines[^1].Tone != "Rule") Lines.Add(new("", default, "", "Rule")); }

    /// <summary>Changes when anything shown does (so the card only redraws then).</summary>
    public string Key => $"{Glyph}|{Title}|{Sub}|{Hint}|{string.Join("|", Lines.Select(l => l.Text + l.Value))}";
}

public static class WorldInfo
{
    private static Color Tok(string t) => GlyphTheme.Tok(t);

    /// <summary>The card for a hovered (solid) tile: what stands on it first, then the tile's own facts.</summary>
    public static InfoCard For(GameUi ui, TilePos tile)
    {
        var sim = ui.Sim;
        var cell = tile.Offset(0, 0, 1);
        var card = new InfoCard();
        var pick = ui.Main.Selection.PickFor(tile, ui.Me);
        string ground = GroundName(sim, tile);
        bool showsSite = false, showsPile = false, showsFarm = false;
        switch (pick)
        {
            case PickColonist pc:
            {
                var c = pc.Colonist;
                (card.Glyph, card.Color, card.Title) = (c.NoNeeds ? "◘" : "☺", GlyphTheme.Person(c.Id), c.Name);
                string what = c.IsMachine ? "machine" : c.IsPorter ? "porter" : c.IsLevy ? "levy" : c.IsOperator ? "console operator" : c.IsChild ? "child" : c.EducationName;
                card.Sub = $"{what} · {ColonistsWindow.Doing(c)}" + (c.Faction != ui.Me ? $" · {sim.Factions[c.Faction].Name}" : "");
                card.KV("♥", Tok("bad"), "Health", c.Downed ? "struck down" : $"{c.Health}/{Colonist.MaxHealth}", c.Downed || c.Health < 35 ? "Bad" : "Hi");
                if (!c.NoNeeds)
                {
                    card.KV("•", Tok("farm"), "Food", c.Starving ? "starving" : c.Hungry ? "hungry" : "fed", c.Hungry ? "Warn" : "Good");
                    card.KV("☺", Tok("accent"), "Mood", $"{c.Happiness:P0}", c.Happiness < Needs.Unhappy ? "Bad" : "Good");
                }
                if (c.IsMachine)
                {
                    card.KV("☼", Tok("warn"), "Fuel", $"{c.Fuel * 100 / Colonist.FuelCapacity}%", c.OutOfFuel ? "Bad" : c.LowOnFuel ? "Warn" : "Hi");
                    card.Add("☺", Tok("hi"), c.Driver is { } d ? $"driven by {d.Name}" : c.ComingToDrive is { } w ? $"{w.Name} is coming to drive it" : "parked: a miner or hauler drives it when the work pays", "Dim");
                }
                else if (c.Vehicle is { } v)
                    card.Add("☼", Tok("warn"), $"driving {v.Name} (fuel {v.Fuel * 100 / Colonist.FuelCapacity}%)", "Dim");
                if (c.CarryingCount > 0) card.KV("•", ItemLook.Color(c.CarryingType), "Carrying", $"{c.CarryingCount} {c.CarryingType.Name.ToLowerInvariant()}", "Text");
                foreach (var r in sim.Relics.BorneBy(c.Id))
                    card.Add("†", Color.FromHtml(Colony.Core.Relics.RelicData.RarityColor(r.Rarity)), $"{r.Name} ({Colony.Core.Relics.RelicData.RarityName(r.Rarity).ToLowerInvariant()} {r.Def.Name.ToLowerInvariant()})", "Hi");
                card.Hint = "click: details · Colonists (C)";
                break;
            }
            case PickRoom pr:
            {
                var room = pr.Room;
                string owner = room.Faction != ui.Me ? $" · {sim.Factions[room.Faction].Name}" : "";
                if (room.Type.IsHome && sim.Factions[room.Faction].Housing.HomeOf(room) is { } home)
                {
                    (card.Glyph, card.Color, card.Title) = ("⌂", Tok("furn"), home.Name);
                    card.Sub = $"{home.Policy.Name.ToLowerInvariant()} home" + owner;
                    card.KV("☺", Tok("accent"), "Residents", $"{home.Residents.Count}");
                    card.KV("■", Tok("furn"), "Beds", $"{home.Beds}");
                    if (room.Gift(Gift.Mood) > 0) card.KV("♦", Tok("good"), "Mood from monuments", GiftInfo.Amount(Gift.Mood, room.Gift(Gift.Mood)), "Good");
                    card.Hint = room.Faction == ui.Me ? "click: details · F: next housing policy" : "click: details";
                }
                else if (room.Type.IsHall && sim.Factions[room.Faction].Folk.DistrictOf(room) is { } hall)
                {
                    var tier = hall.TierInfo;
                    (card.Glyph, card.Color, card.Title) = ("Ω", new Color(((tier.Color >> 16) & 255) / 255f, ((tier.Color >> 8) & 255) / 255f, (tier.Color & 255) / 255f), room.Name);
                    card.Sub = $"{Catalog.Hall.Name.ToLowerInvariant()} of {tier.Name.ToLowerInvariant()}" + owner;
                    card.KV("☺", Tok("accent"), "Folk", $"{hall.Count}/{hall.Capacity}", hall.Count >= hall.Capacity ? "Warn" : "Hi");
                    if (hall.HeldBy >= 0)
                        card.KV("!", Tok("warn"), "Held back by", $"{Colony.Core.Agents.Folk.Needs[hall.HeldBy].Name.ToLowerInvariant()} {hall.Met[hall.HeldBy]:P0}", "Warn");
                    if (hall.Markets.Count > 0) card.KV("∩", Tok("dim"), "Shops at", hall.Markets[0].Room.Name + (hall.Markets.Count > 1 ? $" +{hall.Markets.Count - 1}" : ""), "Text");
                    else if (room.Count(PartRole.Input) == 0 && room.Faction == ui.Me) card.Add("•", Tok("bad"), "no market crates: place input crates, or a market nearby", "Bad"); // advice for its own colony only
                    card.Hint = "click: details";
                }
                else if (room.Type.IsSite && sim.Factions[room.Faction].Folk.SiteOf(room) is { } site)
                {
                    var folk = sim.Factions[room.Faction].Folk;
                    (card.Glyph, card.Color, card.Title) = (site.Kind?.Glyph ?? "∩", RoomView.RoomColor(room.Type) with { A = 1 }, room.Name);
                    int crates = room.Count(PartRole.Input);
                    if (site.IsMarket)
                    {
                        card.Sub = room.Type.Name.ToLowerInvariant() + owner;
                        card.KV("Ω", Tok("accent"), "Serves", site.Serves.Count == 0 ? "no hall in reach" : $"{G.Plural(site.Serves.Count, "hall")} · {site.Serves.Sum(d => d.Count)} folk", site.Serves.Count == 0 ? "Warn" : "Hi");
                        if (crates == 0) card.Add("•", Tok("bad"), "no stalls: place input crates in it", "Bad");
                    }
                    else
                    {
                        var kind = site.Kind!;
                        card.Sub = $"{room.Type.Name.ToLowerInvariant()} · {folk.MonumentWord(sim).ToLowerInvariant()} {Culture.Numeral(site.Rank)}" + owner;
                        card.KV("○", Tok("accent"), "Sphere", site.Built ? $"{site.Reach} tiles · {site.ServedFolk} folk" : "none yet", site.Built ? "Hi" : "Warn");
                        card.KV(kind.Glyph, RoomView.RoomColor(room.Type) with { A = 1 }, kind.Good.Name, $"{room.Store}/{room.StoreCap} in store", room.StoreRoom == 0 ? "Warn" : "Good");
                        if (room.Great) card.Add("★", Tok("good"), $"{kind.Great!.NameIn(sim.Factions[room.Faction].Race)}: its gifts reach the whole colony", "Good");
                        if (folk.Heart == site) card.Add("♥", Tok("accent"), "the colony's heart: arrivals come here", "Dim");
                        if (room.Grandeur > 0) card.KV("☼", Tok("accent"), "Grandeur", $"{room.Grandeur} · +{Culture.GrandeurReach(room.Grandeur)} reach", "Hi");
                        var perks = kind.Perks.Where(p => site.Gives(p.Gift) > 0).Select(p => GiftInfo.Line(p.Gift, site.Gives(p.Gift))).ToList();
                        if (perks.Count > 0) card.Add("♦", Tok("good"), string.Join(" · ", perks), "Dim");
                        if (!site.Built) card.Add("!", Tok("warn"), "build one of its stations: until then it reaches nothing", "Warn");
                        else if (site.Rank < Culture.MaxRank && room.Faction == ui.Me && folk.RaiseBlock(sim, site) == null)
                            card.Add("▲", Tok("good"), $"ready to rise to rank {Culture.Numeral(site.Rank + 1)}", "Good");
                        if (site.Festive(sim.Tick)) card.Add("♫", Tok("good"), "a festival is on", "Good");
                        if (site.VisitorCount > 0) card.KV("☺", Tok("dim"), "Visitors", $"{site.VisitorCount}", "Text");
                    }
                    card.Hint = "click: details";
                }
                else
                {
                    (card.Glyph, card.Color, card.Title) = (room.Chartered ? "Γ" : "□", RoomView.RoomColor(room.Type) with { A = 1 }, room.Name);
                    card.Sub = $"{room.Type.Name.ToLowerInvariant()} {(room.Chartered ? "guild" : "workshop")}" + owner;
                    string status = Rooms.Status(room, sim);
                    card.Add(status.StartsWith("working") ? "►" : "•", Tok(status.StartsWith("working") ? "good" : "warn"), status, status.StartsWith("working") ? "Text" : "Warn");
                    if (room.Gift(Gift.WorkSpeed) > 0) card.KV("♦", Tok("good"), "Work speed from monuments", GiftInfo.Amount(Gift.WorkSpeed, room.Gift(Gift.WorkSpeed)), "Good");
                    if (!room.Chartered && room.Faction == ui.Me && sim.Factions[room.Faction].Folk.CharterBlock(sim, room) is null) card.Add("Γ", Tok("good"), "proven, and a guild seat free: it can be chartered", "Dim");
                    card.Hint = "click: details";
                }
                foreach (var r in sim.Relics.InRoom(room.Id))
                    card.Add("†", Color.FromHtml(Colony.Core.Relics.RelicData.RarityColor(r.Rarity)), $"{r.Name} ({Colony.Core.Relics.RelicData.RarityName(r.Rarity).ToLowerInvariant()} {r.Def.Name.ToLowerInvariant()})", "Hi");
                if (sim.Relics.CommissionAt(room.Id) is { } job)
                    card.Add("†", Tok("accent"), $"a relic in the making: {G.Plural((int)System.Math.Max(1, (job.Due - sim.Tick + Colony.Core.Agents.Needs.Day - 1) / Colony.Core.Agents.Needs.Day), "day")} more", "Dim");
                break;
            }
            case PickZone { Farm: true } pz:
                (card.Glyph, card.Color, card.Title) = ("τ", Tok("farm"), "Farm field");
                if (sim.Farms.TryGet(pz.Cell, out var crop))
                {
                    var tool = Tools.Of(ui.Tool, DesignationTool.FarmToolFor(crop));
                    (card.Glyph, card.Color, card.Title) = (tool.Glyph, tool.Color, tool.Name);
                    // This plot: how far on, and when it ripens (or what holds it back).
                    if (sim.Flora.TryGet(pz.Cell, out var growing) && (Colony.Core.Nature.PlantInfo.IsFarmable(growing.Kind) || Colony.Core.Nature.PlantInfo.IsTree(growing.Kind)))
                    {
                        bool wet = Colony.Core.Nature.Farms.Irrigated(sim.Water, pz.Cell);
                        string when = growing.Growth >= 255 ? "ripe" : $"{growing.Growth / 255f:P0} grown · ripe in ~{InspectorWindow.Days(Colony.Core.Nature.Farms.TicksToRipe(growing, crop, wet))}";
                        card.Add(tool.Glyph, tool.Color, $"{Colony.Core.Nature.PlantInfo.Name(growing.Kind)}: {when}" + (wet && !Colony.Core.Nature.PlantInfo.IsAquatic(crop) ? " · irrigated" : ""));
                    }
                    else if (!Colony.Core.Nature.PlantInfo.CanGrowAt(sim.World, pz.Cell, crop) || !Colony.Core.Nature.Farms.Suits(sim.Water, pz.Cell, crop))
                        card.Add("✗", Tok("bad"), $"{Colony.Core.Nature.PlantInfo.Name(crop).ToLowerInvariant()} can't grow on this plot", "Dim");
                    else if (crop != Colony.Core.Nature.PlantKind.Grove || Colony.Core.Nature.Farms.IsGroveSpot(pz.Cell))
                        card.Add("·", Tok("dim"), "waiting to be sown", "Dim");
                }
                if (sim.Farms.IsFolk(pz.Cell)) card.Add("Ω", Tok("accent"), "a folk field: farm hands from the halls keep it", "Dim");
                card.Hint = "click: details";
                showsFarm = true;
                break;
            case PickZone pz:
                bool depot = sim.Stockpiles.IsDepot(pz.Cell);
                var store = sim.Stockpiles.ZoneAt(pz.Cell);
                (card.Glyph, card.Color, card.Title) = (depot ? "$" : "≡", Tok(depot ? "accent" : "item"), depot ? "Trade depot" : store?.Name ?? "Stockpile");
                if (store != null) card.Sub = $"priority {store.Priority}" + (store.Reserve ? " · reserve" : "");
                if (sim.Factions.Count > 1) card.Sub = sim.Factions[sim.Stockpiles.OwnerOf(pz.Cell)].Name + (card.Sub.Length > 0 ? " · " + card.Sub : "");
                card.Hint = "click: details";
                break;
            case PickSite ps:
            {
                var bp = ps.Blueprint;
                (card.Glyph, card.Color, card.Title, card.Sub) = ("+", Tok("warn"), Tools.BuiltName(bp), "planned");
                card.Add("…", Tok("warn"), Waiting(ui, bp.Cost.Material, bp.Cost.Count, Constructions.MaterialsOnSite(bp, sim.Items)), "Dim");
                showsSite = true;
                card.Hint = "click: details · Shift+X: cancel";
                break;
            }
            case PickPile pp when sim.Items.TryGet(pp.Cell, out var pile):
                (card.Glyph, card.Color, card.Title, card.Sub) = (ItemLook.Glyph(pile.Type), ItemLook.Color(pile.Type), pile.Type.Name, $"{pile.Count} here");
                showsPile = true;
                card.Hint = "";
                break;
            case PickBelt pb:
            {
                var b = pb.Belt;
                (card.Glyph, card.Color, card.Title) = (b.From.Kind == Colony.Core.Transport.PortKind.Belt ? "╦" : "═", Tok("wood"), $"Conveyor {b.Id}");
                card.Sub = BeltShape(sim, b) + (b.Faction != ui.Me ? $" · {sim.Factions[b.Faction].Name}" : "");
                card.Add("•", Tok(b.Running ? "good" : "warn"), BeltStatus(sim, b), b.Status is Colony.Core.Transport.BeltStatus.Blocked or Colony.Core.Transport.BeltStatus.NoPower ? "Bad" : "Dim");
                card.Add("→", Tok("dim"), BeltEnds(sim, b), "Dim");
                card.Hint = "click: details · Shift+click with the conveyor tool: take down";
                break;
            }
            case PickAnimal pa:
            {
                var a = pa.Animal;
                (card.Glyph, card.Color, card.Title) = (AnimalGlyph(a.Kind), AnimalColor(a), a.Kind.Name);
                card.Sub = $"{AnimalNature(a.Kind)} · {a.Doing}";
                card.KV("♥", Tok("bad"), "Health", $"{a.Health}/{a.Kind.MaxHealth}", a.Health * 100 < a.Kind.MaxHealth * 40 ? "Bad" : "Hi");
                if (AnimalWarning(a.Kind) is { } warn) card.Add("!", Tok(a.Kind.IsRavager || a.Kind.IsPredator ? "bad" : "warn"), warn, "Dim");
                card.Hint = "click: details · drafted (G): click it to hunt it";
                break;
            }
            case PickRoamer pr:
            {
                var r = pr.Roamer;
                var k = r.Kind;
                (card.Glyph, card.Color, card.Title) = (AnimalGlyph(k), KindColor(k), r.Count > 1 ? $"{r.Count} {k.Plural}" : k.Name);
                card.Sub = $"{AnimalNature(k)} · {RoamerDoing(r)}";
                if (AnimalWarning(k) is { } warn) card.Add("!", Tok(k.IsRavager || k.IsPredator ? "bad" : "warn"), warn, "Dim");
                card.Hint = "click: details · they come close only as they come out of the wild";
                break;
            }
            default:
                (card.Glyph, card.Color, card.Title, card.Sub) = ("·", Tok("dim"), ground, $"level {Level(sim, tile.Z)}");
                break;
        }
        card.Rule();
        if (pick is not PickTile) card.Add("·", Tok("faint"), $"on {ground.ToLowerInvariant()}, level {Level(sim, tile.Z)}", "Faint");
        AddBuilt(ui, card, cell);
        AddFacts(ui, card, tile, cell, showsSite, showsPile, showsFarm);
        if (ui.Main.Reveal?.Storeys is { } storeys && ui.Tool.IndoorUnderCursor != null) // the building open under the cursor
            card.Hint = (card.Hint.Length > 0 ? card.Hint + " · " : "") + $"Alt+wheel: storey {storeys.At}/{storeys.Of}";
        return card;
    }

    /// <summary>Floor, roof and the walls, doors and windows round the cell, each with its material.</summary>
    private static void AddBuilt(GameUi ui, InfoCard card, TilePos cell)
    {
        var world = ui.Sim.World;
        if (!world.InBounds(cell) || Veil.Hides(world, cell)) return; // nothing built shows in an unvisited island's cloud or under the fog
        int floor = world.FloorAt(cell), roof = world.RoofAt(cell);
        if (floor > 0) card.Add("_", Tools.Rgb(FloorMaterials.All[floor].Color), Tools.FloorName(floor));
        if (roof > 0) card.Add("▲", Tools.Rgb(RoofMaterials.All[roof].Color), Tools.RoofName(roof));
        // The four edges of the cell (each cell owns its east and north edges; west and south belong to the neighbours).
        var sides = new (string Dir, TilePos Cell, int Side)[]
        {
            ("north", cell, EdgeInfo.North), ("east", cell, EdgeInfo.East),
            ("south", cell.Offset(0, -1, 0), EdgeInfo.North), ("west", cell.Offset(-1, 0, 0), EdgeInfo.East),
        };
        var built = new List<(string Name, string Dir, byte Info)>();
        var planned = new List<(string Name, string Dir)>();
        foreach (var (dir, c, side) in sides)
        {
            if (!world.InBounds(c)) continue;
            byte info = world.Edge(c, side);
            if (Tools.EdgeName(info) is { } name) built.Add((name, dir, info));
            if (ui.Sim.Constructions.EdgeAt(c, side) is { } bp) planned.Add((Tools.BuiltName(bp), dir));
        }
        foreach (var g in built.GroupBy(b => b.Name))
        {
            byte first = g.First().Info;
            var color = EdgeInfo.Kind(first) == EdgeKind.Wall ? Tools.WallColor(EdgeInfo.Material(first)) : Tok(EdgeInfo.Kind(first) == EdgeKind.Door ? "wood" : "water2");
            card.Add(EdgeInfo.Kind(first) == EdgeKind.Door ? "◘" : EdgeInfo.Kind(first) == EdgeKind.Window ? "°" : "#", color, $"{g.Key} {string.Join(", ", g.Select(b => b.Dir))}");
        }
        foreach (var g in planned.GroupBy(p => p.Name))
            card.Add("+", Tok("warn"), $"{g.Key} {string.Join(", ", g.Select(p => p.Dir))} (planned)", "Dim");
    }

    /// <summary>Plants, water, waterworks, crops, parts, plans and piles at the cell.</summary>
    /// <summary>A level as the player reads it: counted from level zero (the lowest ground on the map), negative below.</summary>
    /// <summary>"from the output crate of Carpentry #1 to Stockpile 2".</summary>
    public static string BeltEnds(ColonySim sim, Colony.Core.Transport.Belt b) =>
        $"{Colony.Core.Transport.Conveyors.Describe(sim, b.From, true, b.Faction)} {Colony.Core.Transport.Conveyors.Describe(sim, b.To, false, b.Faction)}";

    /// <summary>"24 tiles, 2 lifts, carries everything".</summary>
    public static string BeltShape(ColonySim sim, Colony.Core.Transport.Belt b)
    {
        int lifts = 0;
        for (int i = 1; i < b.Length; i++)
            if (Colony.Core.Transport.Conveyors.StepOf(b.Cells[i - 1], b.Cells[i]) == Colony.Core.Transport.Conveyors.Step.Lift) lifts++;
        string carries = b.Carries is null ? "carries everything" : b.Carries.Count == 1 ? $"carries only {new Colony.Core.Items.ItemType(b.Carries.First()).Name.ToLowerInvariant()}" : $"carries {b.Carries.Count} kinds";
        return $"{b.Length} tiles{(lifts > 0 ? $", {G.Plural(lifts, "lift")}" : "")}, {carries}";
    }

    /// <summary>What a belt is doing, in a few words.</summary>
    // ---- Animals ------------------------------------------------------------------------------------------

    /// <summary>An animal's glyph: its name's first letter, a capital for the big (as on a DF map).</summary>
    public static string AnimalGlyph(Colony.Core.Nature.AnimalKind k) =>
        k.Size == Colony.Core.Nature.AnimalSize.Large ? k.Name[..1].ToUpperInvariant() : k.Name[..1].ToLowerInvariant();

    /// <summary>Red for what hunts people or is at someone now, amber for what fights back, else the land's brown.</summary>
    public static Color AnimalColor(Colony.Core.Nature.Animal a) =>
        a.Kind.IsRavager || a.Hostile && !a.TargetIsAnimal && a.TargetId >= 0 ? Tok("bad")
        : a.Kind.IsPredator || a.Kind.FightsBack ? Tok("warn") : a.Kind.Exotic ? Tok("accent") : Tok("wood");

    /// <summary><see cref="AnimalColor"/> for a kind (a roaming group: nobody it is at yet).</summary>
    public static Color KindColor(Colony.Core.Nature.AnimalKind k) =>
        k.IsRavager ? Tok("bad") : k.IsPredator || k.FightsBack ? Tok("warn") : k.Exotic ? Tok("accent") : Tok("wood");

    /// <summary>What a roaming group is about, in a few words.</summary>
    public static string RoamerDoing(Colony.Core.Nature.Roamer r) =>
        r.Drawn >= 0 ? "on a colony's scent" : r.Kind.IsPredator ? "prowling after the herds" : r.Count > 1 ? "roaming the wild" : "wandering the wild";

    /// <summary>"large grazer · rare", in a few words.</summary>
    public static string AnimalNature(Colony.Core.Nature.AnimalKind k)
    {
        string size = k.Size.ToString().ToLowerInvariant();
        string what = k.Behaviour switch
        {
            Colony.Core.Nature.AnimalBehaviour.Skittish => "skittish",
            Colony.Core.Nature.AnimalBehaviour.Grazer => "grazer",
            Colony.Core.Nature.AnimalBehaviour.Gentle => "gentle giant",
            Colony.Core.Nature.AnimalBehaviour.Livestock => "wild herd beast",
            Colony.Core.Nature.AnimalBehaviour.Defender => "defends itself",
            Colony.Core.Nature.AnimalBehaviour.Brute => "brute",
            Colony.Core.Nature.AnimalBehaviour.Predator => "predator",
            _ => "ravager",
        };
        if (k.Size == Colony.Core.Nature.AnimalSize.Large && k.Behaviour == Colony.Core.Nature.AnimalBehaviour.Gentle) size = "";
        string rare = k.Rarity switch { Colony.Core.Nature.AnimalRarity.Rare => " · rare", Colony.Core.Nature.AnimalRarity.Mythic => " · of legend", _ => "" };
        return (size.Length > 0 ? size + " " : "") + what + rare;
    }

    /// <summary>What a colonist should know before going near, if anything.</summary>
    public static string? AnimalWarning(Colony.Core.Nature.AnimalKind k) => k.Behaviour switch
    {
        Colony.Core.Nature.AnimalBehaviour.Defender => "charges anyone who comes too close",
        Colony.Core.Nature.AnimalBehaviour.Brute => "warns, then charges, anyone who comes near",
        Colony.Core.Nature.AnimalBehaviour.Predator => "keeps clear of people, unless starving and finding one alone",
        Colony.Core.Nature.AnimalBehaviour.Ravager => "hunts people: draft your squad or keep them in",
        _ => null,
    };

    public static string BeltStatus(ColonySim sim, Colony.Core.Transport.Belt b)
    {
        float power = sim.NeedsEnabled && !sim.DevMode ? sim.Waterworks.SupplyOf(b.Faction) : 1;
        string slow = power is > 0 and < 0.999f ? $" at {power:P0} power" : "";
        return b.Status switch
        {
            Colony.Core.Transport.BeltStatus.Planned => $"being built: {b.Length - b.Unbuilt} of {b.Length} tiles (a plank a tile, wooden gears for the drive)",
            Colony.Core.Transport.BeltStatus.Blocked => "stopped: a tile is filled in (dig it out)",
            Colony.Core.Transport.BeltStatus.NoPower => "stopped: no power (build water wheels: Build, Structures)",
            Colony.Core.Transport.BeltStatus.NoSource => "stopped: the crate it starts at is gone",
            Colony.Core.Transport.BeltStatus.Backed => "waiting: nothing at its end wants what it has" + slow,
            Colony.Core.Transport.BeltStatus.Running => $"running{slow}: {G.Plural(b.Packets, "load")} on it",
            _ => (b.HasHopper ? "idle: its hopper waits for goods" : b.From.Kind == Colony.Core.Transport.PortKind.Belt ? "idle: nothing for its end yet" : "idle: nothing to carry") + slow,
        };
    }

    public static string Level(ColonySim sim, int z) => (z - sim.World.ZeroLevel).ToString();

    /// <summary>What a tile is called: natural rock by its kind, unexplored rock (fog of war) by nothing more.</summary>
    public static string GroundName(ColonySim sim, TilePos tile) =>
        sim.World.Fogged(tile.X, tile.Y) ? "Unexplored land" : sim.World.IsHidden(tile.X, tile.Y, tile.Z) ? "Unexplored rock" : Veil.Hides(sim.World, tile) ? "Cloud" : sim.World.TileName(tile);

    private static void AddFacts(GameUi ui, InfoCard card, TilePos tile, TilePos cell, bool showsSite, bool showsPile, bool showsFarm)
    {
        var sim = ui.Sim;
        if (sim.World.Fogged(tile.X, tile.Y)) // under the fog of war: nothing known but that
        {
            card.Add("?", Tok("dim"), "no colonist has been here yet", "Dim");
            return;
        }
        if (sim.Designations.TryGet(tile, out var order) || sim.Designations.TryGet(cell, out order))
        {
            var at = sim.Designations.Contains(tile) ? tile : cell;
            int pri = sim.Designations.PriorityOf(at);
            string what = Colony.Core.Orders.Designations.IsPlantOrder(order) ? order.ToString().ToLowerInvariant() : order == Colony.Core.Orders.DesignationKind.Dig ? "dig" : "carve stairs";
            card.Add("▼", Tok("ore"), $"ordered: {what}" + (pri != Colony.Core.Orders.Designations.DefaultPriority ? $", priority {pri}" : ""), "Dim");
        }
        if (sim.Flora.TryGet(cell, out var plant) && !Veil.Hides(sim.World, cell))
        {
            bool ripe = Colony.Core.Nature.PlantInfo.IsGatherable(plant);
            card.Add("♣", Tok("pine"), Colony.Core.Nature.PlantInfo.Name(plant.Kind) + (ripe ? " (ripe)" : ""));
        }
        // Out in the open (tectonic worlds): the biome and its climate.
        if (sim.Terrain is { Landform: not null } terrain && tile.Z >= sim.World.LayerTop(tile.X, tile.Y, tile.Z))
        {
            var c = Colony.Core.Procedural.Biomes.At(terrain, tile.X, tile.Y);
            if (sim.World.Sky is { } sky && tile.Z > sky.BottomAt(tile.X, tile.Y)) // up on a sky island
                card.Add("☼", Tok("dim"), (Veil.Hides(sim.World, tile) ? "a cloud" : "a sky island") + $", high over {Colony.Core.Procedural.Biomes.Name(c.Biome).ToLowerInvariant()}", "Dim");
            else
            {
                string rain = c.Rain < 0.25f ? "arid" : c.Rain < 0.45f ? "dry" : c.Rain < 0.9f ? "moist" : "wet";
                card.Add("☼", Tok("dim"), $"{Colony.Core.Procedural.Biomes.Name(c.Biome)} · {c.Temperature:0} °C · {rain}", "Dim");
            }
        }
        if (!sim.World.LooksUnseen(cell) && sim.Water.MassAt(cell) >= Colony.Core.Fluids.Water.MinMass) // an unfound cavern lake stays hidden
            card.Add("≈", Tok("water"), $"water {sim.Water.Level(cell)}/7" + (sim.Water.Pressure(cell) is var pr and > 0.05f ? $", pressed by {pr:0.0}" : ""));
        if (sim.Mist.At(cell) is var mist and >= Colony.Core.Fluids.Mist.Felt)
            card.Add("~", Tok("water2"), (mist >= Colony.Core.Fluids.Mist.Full ? "thick waterfall mist" : "waterfall mist") + " · lifts the mood of people who linger", "Dim");
        if (sim.Waterworks.At(cell) is { } thing)
            card.Add("☼", Tok("water"), thing switch
            {
                Colony.Core.Fluids.WaterWheel ww => $"Water wheel making {ww.Power:0.#} power",
                Colony.Core.Fluids.Pump { Off: true } => "Pump, stopped",
                Colony.Core.Fluids.Pump pp => $"Pump moving {pp.Pumped} a step",
                Colony.Core.Fluids.Boiler { Magma: true } mb => $"Magma boiler making {mb.Power:0.#} power",
                Colony.Core.Fluids.Boiler bo => bo.Fuel > 0 ? $"Coal boiler: {(bo.Fuel + Colony.Core.Balance.BoilerStepsPerCharcoal - 1) / Colony.Core.Balance.BoilerStepsPerCharcoal} charcoal in the firebox" + (bo.Power > 0 ? $", making {bo.Power:0.#} power" : ", banked (nothing needs it)") : "Coal boiler, cold: haulers bring it charcoal",
                Colony.Core.Fluids.Waterworks.PipeCell => "Pipe: a pump beside its run pours at the far end",
                _ => "Waterworks",
            });
        if (sim.Machinery.ConsoleAt(cell) is { } console)
            card.Add("☼", Tok("accent"), $"Console of gears · works the machinery within {Colony.Core.Balance.ConsoleReach} cells" + (console.Pending.Count > 0 ? $", {console.Pending.Count} switch{(console.Pending.Count == 1 ? "" : "es")} waiting" : ""));
        else if (sim.Machinery.TrapAt(cell) is { } trap)
            card.Add("#", Tok("wood"), sim.Wildlife.ById(trap.Caught) is { } caught ? $"Net trap holding {caught.Kind.A}" : trap.Armed ? "Net trap, set and baited" : "Net trap, unbaited");
        if (!showsFarm && sim.Farms.TryGet(cell, out var crop))
            card.Add("τ", Tok("farm"), $"{Colony.Core.Nature.PlantInfo.Name(crop)} farm plot");
        if ((sim.Rooms.PartAt(cell) ?? sim.Rooms.PartAt(tile)) is { } part)
        {
            string made = $"{part.Name} of {part.Cost.Material.Name.ToLowerInvariant()}";
            if (!part.Built)
                card.Add("+", Tok("warn"), $"{made} (planned) · {Waiting(ui, part.Cost.Material, part.Cost.Count, part.Cells.Sum(c => sim.Items.TryGet(c, out var p) && p.Type == part.Cost.Material ? p.Count : 0))}", "Dim");
            else if (part.Recipe is { } making)
            {
                card.Add("÷", Tok("warn"), $"{made}, making {making.Name.ToLowerInvariant()}");
                if (part.Room.Faction == ui.Me) card.Hint = (card.Hint.Length > 0 ? card.Hint + " · " : "") + "F: next recipe";
            }
            else card.Add(Tools.PartGlyph(part.Type), Tok("dim"), made);
        }
        if (!showsSite && (sim.Constructions.At(cell) ?? sim.Constructions.CoverAt(cell, false) ?? sim.Constructions.CoverAt(cell, true)) is { } site)
            card.Add("+", Tok("warn"), $"{Tools.BuiltName(site)} (planned) · {Waiting(ui, site.Cost.Material, site.Cost.Count, Constructions.MaterialsOnSite(site, sim.Items))}", "Dim");
        if (!showsPile && sim.Items.TryGet(cell, out var pile) && pile.Count > 0)
            card.Add(ItemLook.Glyph(pile.Type), ItemLook.Color(pile.Type), $"{pile.Count} {pile.Type.Name.ToLowerInvariant()}");
    }

    /// <summary>"0/2 logs here · no logs to bring: chop trees (T)", or "... waiting for a builder".</summary>
    public static string Waiting(GameUi ui, Colony.Core.Items.ItemType material, int needed, int delivered)
    {
        string mat = material.Name.ToLowerInvariant();
        string s = $"{Math.Min(delivered, needed)}/{needed} {mat} here";
        if (delivered >= needed) return s + " · waiting for a builder (Construction work)";
        if (ui.Count(material) - delivered > 0) return s + " · haulers will bring the rest";
        string from = material == Colony.Core.Items.ItemType.Log ? "chop trees (T)" : material == Colony.Core.Items.ItemType.Plank ? "saw logs at a saw bench (Carpentry workshop)"
            : material == Colony.Core.Items.ItemType.Stone ? "dig rock (N)" : "make some";
        return s + $" · no {mat} to bring: {from}";
    }
}
