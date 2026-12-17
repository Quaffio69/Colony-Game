using System.Collections.Generic;
using Godot;

namespace ColonyGame.Stations;

/// <summary>
/// The parts every room takes, in the redesign's style (docs/design/station-redesign): lanterns and input and output
/// crates by race, tool racks by race and workshop. Dwarves build in octagons on stepped stone plinths with iron
/// lanterns and glowcaps; aliens in circles and stadiums on hover pads with beacon lamps; kaijin in pentagons and
/// trapezoids with black-lacquer lips, red posts, stone tōrō and paper talismans. Crates mark input green and
/// output blue in each race's way: a rune, a lit rim, a dyed cloth. A tool rack hangs the tools of its workshop's
/// trade (saws in a carpentry, tongs in a forge, weapons in a war hall) and stocks its bench with that trade's goods.
/// Sizes: pegs (1×1), rack (2×1), wall (3×1), bench (2×2), crib (3×2).
/// </summary>
public static class AuxModels
{
    // ---- Lanterns -----------------------------------------------------------------------------------------

    /// <summary>A lantern (1×1), always lit: a dwarven iron lantern on a rune post, an alien beacon pylon, a kaijin stone tōrō.</summary>
    public static SNode Lantern(string race)
    {
        var k = new StationKit(race);
        if (k.Aliens)
        {
            float top = k.Hover("circle", 0.5f, 0.5f, 0, 0);
            k.Slab("stadium", 0.075f, 0.075f, 0.62f, "darkwood", 0, top, 0, 0.02f);
            k.Slab("circle", 0.12f, 0.12f, 0.03f, "brass", 0, top + 0.28f, 0, 0.01f);
            StationKit.Turn(k.Tor(0.075f, 0.009f, "rune", 0, top + 0.55f, 0), Mathf.Pi / 2);
            StationKit.Turn(k.Tor(0.06f, 0.007f, "rune", 0, top + 0.47f, 0), Mathf.Pi / 2);
            k.Slab("circle", 0.11f, 0.11f, 0.03f, "wood", 0, top + 0.62f, 0, 0.01f);
            k.Prop("lampA", 0, top + 0.65f, 0, 0.18f, glow: "#8ff6ff");
            k.Light(0, top + 0.75f, 0, "#8ff6ff", 0.9f, 3.2f);
            k.Prop("cloud", 0.15f, 0.02f, 0.13f, 0.1f);
            k.Prop("signH", -0.15f, top, 0.12f, 0.09f);
            return k.Root;
        }
        if (k.Kaijin)
        {
            float top = k.Dais(0.5f, 0.5f, 0, 0, 1);
            k.Cyl(0.12f, 0.15f, 0.06f, "stone", 0, top, 0, 5);
            k.Cyl(0.05f, 0.06f, 0.3f, "stone", 0, top + 0.06f, 0, 5);
            k.Cyl(0.14f, 0.1f, 0.05f, "stone", 0, top + 0.36f, 0, 5);
            float fy = top + 0.41f; // the firebox
            k.Box(0.17f, 0.15f, 0.17f, "darkstone", 0, fy, 0);
            foreach (int s in new[] { -1, 1 })
            {
                k.Box(0.1f, 0.09f, 0.006f, "fire", 0, fy + 0.03f, s * 0.086f);
                k.Box(0.006f, 0.09f, 0.1f, "fire", s * 0.086f, fy + 0.03f, 0);
            }
            k.Cyl(0.21f, 0.21f, 0.015f, "darkstone", 0, fy + 0.15f, 0, 5);
            k.Cyl(0.025f, 0.2f, 0.08f, "darkstone", 0, fy + 0.165f, 0, 5);
            k.Sph(0.032f, "stone", 0, fy + 0.27f, 0, 8, 6);
            k.Cyl(0, 0.026f, 0.045f, "stone", 0, fy + 0.29f, 0, 6);
            k.Sprite("glow", "#ffb36b", 0, fy + 0.075f, 0, 0.42f, 0.42f, 0.5f, 0.2f);
            k.Light(0, fy + 0.08f, 0.12f, "#ffb36b", 1f, 3f);
            k.Prop("kelp", -0.18f, top, -0.14f, 0.34f);
            k.Prop("shell", 0.17f, top, 0.15f, 0.06f);
            return k.Root;
        }
        {
            float top = k.Plinth(0.48f, 0.48f, 0, 0, 2);
            k.Slab("oct", 0.13f, 0.13f, 0.04f, "brass", 0, top, 0, 0.01f);
            k.Slab("oct", 0.09f, 0.09f, 0.64f, "darkwood", 0, top, 0, 0.01f);
            k.Slab("oct", 0.12f, 0.12f, 0.03f, "brass", 0, top + 0.46f, 0, 0.008f);
            k.Slab("oct", 0.14f, 0.14f, 0.04f, "darkmetal", 0, top + 0.62f, 0, 0.01f);
            float ay = top + 0.58f; // the bracket
            k.Box(0.24f, 0.03f, 0.03f, "darkmetal", 0.11f, ay, 0);
            StationKit.Turn(k.Box(0.02f, 0.14f, 0.02f, "darkmetal", 0.07f, ay - 0.12f, 0), 0, 0, 0.75f);
            k.Prop("lampD", 0.21f, ay, 0, 0.21f, hang: true, glow: "#ffa040");
            k.Light(0.21f, ay - 0.12f, 0.06f, "#ffa040", 1f, 3.2f);
            k.Prop("glowcap", -0.15f, top, 0.13f, 0.1f);
            k.Sprite("glow", "#4fe0d0", -0.15f, top + 0.05f, 0.13f, 0.16f, 0.16f, 0.35f);
            k.Octa(0.035f, "rune", 0.15f, top + 0.04f, -0.15f);
            return k.Root;
        }
    }

    /// <summary>A station with no model of its own yet (one added after the redesign): the race's work bench over its footprint.</summary>
    public static SNode Placeholder(string race, (int W, int D) footprint)
    {
        var k = new StationKit(race);
        float top = k.Bench(footprint.W - 0.3f, Mathf.Min(footprint.D - 0.3f, 0.8f), 0, 0);
        Goods(k, "tools", 0, 0, top);
        Accent(k, footprint.W / 2f - 0.3f, footprint.D / 2f - 0.2f);
        return k.Root;
    }

    // ---- Crates -------------------------------------------------------------------------------------------

    /// <summary>
    /// An input or output crate (1×1), open at the top with low walls so its goods show: a dwarven octagonal iron-bound
    /// bin with a rune chevron (down for input, up for output), an alien hover tub with a lit rim, a kaijin lacquer box
    /// with a dyed cloth and a talisman. Input is green, output blue.
    /// </summary>
    public static SNode Crate(string race, bool output)
    {
        DefineMarks();
        var k = new StationKit(race);
        string mark = output ? "out_mark" : "in_mark";
        string glow = output ? "#4aa8ff" : "#5dff8a";
        if (k.Aliens)
        {
            float top = k.Hover("circle", 0.92f, 0.92f, 0, 0, mark);
            k.Slab("circle", 0.76f, 0.76f, 0.015f, "darkwood", 0, top, 0);
            k.Band("circle", 0.8f, 0.8f, 0.28f, "wood", 0, top, 0, 0.045f);
            k.Band("circle", 0.812f, 0.812f, 0.025f, mark, 0, top + 0.12f, 0, 0.012f);
            k.Band("circle", 0.83f, 0.83f, 0.03f, "brass", 0, top + 0.26f, 0, 0.035f);
            foreach (int s in new[] { -1, 1 }) k.Box(0.04f, 0.035f, 0.14f, "copper", s * 0.415f, top + 0.19f, 0);
            k.Sprite("glow", glow, 0, top + 0.13f, 0.43f, 0.22f, 0.12f, 0.35f);
            return k.Root;
        }
        if (k.Kaijin)
        {
            k.Slab("trap", 0.92f, 0.86f, 0.05f, "darkwood", 0, 0, 0, 0.01f);
            k.Slab("trap", 0.78f, 0.72f, 0.015f, "rope", 0, 0.05f, 0);
            k.Band("trap", 0.84f, 0.78f, 0.3f, "wood", 0, 0.05f, 0, 0.045f);
            k.Band("trap", 0.856f, 0.796f, 0.025f, "brass", 0, 0.12f, 0, 0.02f);
            k.Band("trap", 0.88f, 0.82f, 0.03f, "darkwood", 0, 0.33f, 0, 0.035f);
            // A dyed cloth tied over the front, knotted, and a paper talisman.
            k.Box(0.22f, 0.13f, 0.012f, mark, -0.12f, 0.17f, 0.398f);
            k.Sph(0.028f, mark, -0.12f, 0.31f, 0.405f, 8, 6);
            k.Prop("ofuda", 0.2f, 0.36f, 0.41f, 0.15f, hang: true);
            return k.Root;
        }
        {
            k.Slab("oct", 0.92f, 0.92f, 0.05f, "darkstone", 0, 0, 0, 0.012f);
            k.Slab("oct", 0.8f, 0.8f, 0.02f, "wood", 0, 0.05f, 0);
            k.Band("oct", 0.84f, 0.84f, 0.34f, "darkwood", 0, 0.05f, 0, 0.05f);
            foreach (float y in new[] { 0.1f, 0.32f }) k.Band("oct", 0.856f, 0.856f, 0.035f, "darkmetal", 0, y, 0, 0.02f);
            k.Band("oct", 0.86f, 0.86f, 0.02f, "brass", 0, 0.39f, 0, 0.04f);
            // A stone plaque on the front with a glowing chevron: into the bin, or out of it.
            k.Box(0.22f, 0.14f, 0.02f, "darkstone", 0, 0.16f, 0.425f);
            float cy = 0.23f, dir = output ? -1 : 1;
            foreach (int s in new[] { -1, 1 })
                StationKit.Turn(k.Box(0.075f, 0.016f, 0.01f, mark, s * 0.026f, cy - 0.008f, 0.438f), 0, 0, s * dir * 0.75f);
            k.Sprite("glow", glow, 0, cy, 0.46f, 0.2f, 0.2f, 0.4f);
            return k.Root;
        }
    }

    private static bool s_marks;

    /// <summary>The crates' marks: glowing green and blue for dwarves (runes) and aliens (rims), jade and indigo cloth for kaijin.</summary>
    private static void DefineMarks()
    {
        if (s_marks) return;
        s_marks = true;
        foreach (var race in new[] { "dwarves", "aliens" })
        {
            StationData.Define(race, "in_mark", new SlotSpec(Color.FromHtml("#5dff8a"), null, 1.3f, 0.5f, 0, 1.8f, 1));
            StationData.Define(race, "out_mark", new SlotSpec(Color.FromHtml("#4aa8ff"), null, 1.3f, 0.5f, 0, 1.8f, 1));
        }
        StationData.Define("kaijin", "in_mark", new SlotSpec(Color.FromHtml("#3e9f5a"), "weave", 2f, 1f, 0, 0.15f, 1));
        StationData.Define("kaijin", "out_mark", new SlotSpec(Color.FromHtml("#2f5d8a"), "weave", 2f, 1f, 0, 0.15f, 1));
    }

    // ---- Tool racks ---------------------------------------------------------------------------------------

    /// <summary>A trade's tools: what hangs on the rails, what stands on the shelves, what lies on the bench.</summary>
    private sealed record Trade(string[] Hang, (string Prop, string? Tint)[] Shelf, string Goods);

    private static readonly Dictionary<string, Trade> Trades = new()
    {
        ["carpentry"] = new(["saw", "axe", "hammer", "chisel", "saw", "axe", "chisel", "hammer"], [("gear", null), ("jar", "#e0a030")], "planks"),
        ["kiln"] = new(["peel", "tongs", "hammer", "peel", "tongs", "peel"], [("pot", "#a7663f"), ("pot", "#3f6f8f"), ("pot", "#b8863a")], "bricks"),
        ["masonry"] = new(["chisel", "hammer", "chisel", "saw", "hammer", "chisel"], [("jar", "#f2ede3"), ("gauge", null)], "stone"),
        ["glassworks"] = new(["tongs", "peel", "tongs", "tongs", "peel"], [("bottle", "#2aa0c0"), ("flask", "#3e9f5a"), ("vial", "#6a52c8")], "glass"),
        ["textiles"] = new(["skein", "herbs", "skein", "skein", "herbs"], [("spool", "#a8322a"), ("spool", "#2f5d8a"), ("spool", "#e8e0c8"), ("spool", "#5e8f3b")], "bolts"),
        ["kitchen"] = new(["peel", "herbs", "herbs", "peel", "herbs"], [("pot", "#3f6f8f"), ("jar", "#e0a030"), ("mug", null)], "bread"),
        ["smelter"] = new(["tongs", "peel", "tongs", "hammer", "tongs"], [("crystal", "#c9a0ff"), ("jar", "#f2ede3")], "ingots"),
        ["forge"] = new(["hammer", "tongs", "sword", "hammer", "axe", "tongs", "sword"], [("gear", null), ("jar", "#f2ede3")], "ingots"),
        ["artificer"] = new(["tongs", "hammer", "gauge", "gear", "tongs", "gauge"], [("gear", null), ("gauge", null), ("gear", null)], "cogs"),
        ["alchemy"] = new(["herbs", "herbs", "tongs", "herbs", "herbs"], [("flask", "#c0442c"), ("vial", "#3e9f5a"), ("bottle", "#6a52c8"), ("jar", "#e0a030")], "jars"),
        ["scriptorium"] = new(["scroll", "scroll", "scroll", "scroll"], [("inkpot", null), ("books", null), ("candle", null)], "paper"),
        ["academy"] = new(["scroll", "gauge", "scroll", "scroll"], [("books", null), ("crystal", "#7fe6ff"), ("candle", null)], "books"),
        ["library"] = new(["scroll", "scroll", "scroll"], [("books", null), ("books", null), ("candle", null)], "books"),
        ["temple"] = new(["herbs", "herbs", "herbs"], [("candle", null), ("crystal", "#c9a0ff"), ("gem", "#e8e8ff")], "candles"),
        ["meadhall"] = new(["peel", "herbs", "peel", "herbs"], [("mug", null), ("sake", null), ("mug", null)], "mugs"),
        ["garden"] = new(["herbs", "peel", "herbs", "herbs", "peel"], [("pot", "#3e8f55"), ("glowcap", null), ("pot", "#a7663f")], "flowers"),
        ["monument"] = new(["painting", "chisel", "painting", "chisel"], [("jar", "#c0442c"), ("jar", "#2aa0c0"), ("jar", "#e0a030")], "pigments"),
        ["guildhall"] = new(["gauge", "hammer", "gear", "gauge"], [("gem", "#c03040"), ("gem", "#3050c0"), ("leaf", null)], "gold"),
        ["warhall"] = new(["sword", "spear", "shield", "bow", "axe", "sword", "spear"], [("shield", null)], "weapons"),
    };

    private static readonly Trade Common = new(["hammer", "saw", "tongs", "chisel", "axe"], [("jar", "#e0a030")], "tools");

    /// <summary>How tall each prop is drawn (world units).</summary>
    private static float PropHeight(string p) => p switch
    {
        "saw" => 0.3f, "hammer" => 0.22f, "axe" => 0.28f, "tongs" => 0.3f, "chisel" => 0.18f, "peel" => 0.38f, "herbs" => 0.22f,
        "spool" => 0.08f, "bolt" => 0.3f, "sword" => 0.34f, "spear" => 0.5f, "shield" => 0.22f, "bow" => 0.36f, "books" => 0.13f,
        "gear" => 0.1f, "scroll" => 0.15f, "gauge" => 0.11f, "flask" => 0.12f, "vial" => 0.1f, "jar" => 0.1f, "bottle" => 0.13f,
        "pot" => 0.14f, "mug" => 0.08f, "sake" => 0.14f, "candle" => 0.1f, "crystal" => 0.11f, "painting" => 0.2f, "inkpot" => 0.07f,
        "gem" => 0.05f, "leaf" => 0.07f, "glowcap" => 0.1f, _ => 0.18f,
    };

    /// <summary>A tool rack for a race and a workshop (the room's type id; others hang common tools), sizes 1..5.</summary>
    public static SNode ToolRack(string race, string workshop, int size)
    {
        var k = new StationKit(race);
        var trade = Trades.TryGetValue(workshop, out var t) ? t : Common;
        var (w, d) = size switch { 1 => (1, 1), 2 => (2, 1), 3 => (3, 1), 4 => (2, 2), _ => (3, 2) };
        float back = -d / 2f + 0.14f;
        int hung = 0;
        switch (size)
        {
            case 1:
            {
                // Pegs: one post on a footing with a short peg rail; a jar of the trade at its foot.
                float y0 = Footing(k, 0, back + 0.04f, 0.32f);
                Post(k, 0, back, y0, 0.84f);
                Rail(k, -0.3f, 0.3f, 0.78f, back + 0.04f, true);
                hung = Hang(k, trade, hung, 3, -0.27f, 0.27f, 0.78f, back + 0.08f);
                Shelved(k, trade, 0, 2, -0.12f, 0.18f, 0, 0.2f);
                Accent(k, 0.3f, 0.3f);
                break;
            }
            case 2:
            {
                // Rack: two posts, a rail of tools, a low shelf between them, goods on the floor.
                float x0 = -0.78f, x1 = 0.78f;
                foreach (float x in new[] { x0, x1 }) Post(k, x, back, Footing(k, x, back, 0.22f), 0.86f);
                Rail(k, x0, x1, 0.8f, back, true);
                hung = Hang(k, trade, hung, 6, x0 + 0.14f, x1 - 0.14f, 0.8f, back + 0.04f);
                Board(k, x0, x1, 0.3f, back + 0.02f, 0.16f);
                Shelved(k, trade, 0, 3, x0 + 0.25f, x1 - 0.25f, 0.33f, back + 0.02f);
                Goods(k, trade.Goods, 0.45f, 0.22f);
                Accent(k, -0.6f, 0.25f);
                break;
            }
            case 3:
            {
                // Wall: a panel with two rails of tools and a shelf, the trade's goods before it.
                float x0 = -1.35f, x1 = 1.35f;
                Wall(k, x0, x1, back, 0.88f);
                Rail(k, x0 + 0.05f, x1 - 0.05f, 0.82f, back + 0.04f, true);
                Rail(k, x0 + 0.05f, x1 - 0.05f, 0.56f, back + 0.04f, false);
                hung = Hang(k, trade, hung, 8, x0 + 0.2f, x1 - 0.2f, 0.82f, back + 0.08f);
                hung = Hang(k, trade, hung, 7, x0 + 0.3f, x1 - 0.3f, 0.56f, back + 0.08f, short_: true);
                Board(k, x0 + 0.1f, x1 - 0.1f, 0.22f, back + 0.1f, 0.16f);
                Shelved(k, trade, 0, 4, x0 + 0.35f, x1 - 0.35f, 0.25f, back + 0.1f);
                Goods(k, trade.Goods, 0.85f, 0.25f);
                Accent(k, -1.1f, 0.25f);
                break;
            }
            case 4:
            {
                // Bench: a tool wall behind a work bench laid with the trade's goods.
                float x0 = -0.9f, x1 = 0.9f;
                Wall(k, x0, x1, back, 0.92f);
                Rail(k, x0 + 0.05f, x1 - 0.05f, 0.86f, back + 0.04f, true);
                Rail(k, x0 + 0.05f, x1 - 0.05f, 0.62f, back + 0.04f, false);
                hung = Hang(k, trade, hung, 6, x0 + 0.18f, x1 - 0.18f, 0.86f, back + 0.08f);
                hung = Hang(k, trade, hung, 5, x0 + 0.25f, x1 - 0.25f, 0.62f, back + 0.08f, short_: true);
                float top = k.Bench(1.6f, 0.6f, 0, 0.3f, 0.5f);
                Goods(k, trade.Goods, -0.4f, 0.3f, top);
                Shelved(k, trade, 0, 3, 0.15f, 0.65f, top, 0.25f);
                Accent(k, 0.75f, -0.15f);
                break;
            }
            default:
            {
                // Crib: on a base, a tool wall with side wings, a bench before it, a lamp; kaijin roof it.
                float y0 = k.Base(2.9f, 1.9f, 0, 0, 2);
                float x0 = -1.32f, x1 = 1.32f, h = k.Kaijin ? 0.74f : 0.92f; // kaijin keep room for a roof under the storey
                Wall(k, x0, x1, back + 0.06f, h, y0);
                foreach (float x in new[] { x0 - 0.02f, x1 + 0.02f }) Wing(k, x, back + 0.06f, y0, h, 0.55f);
                Rail(k, x0 + 0.05f, x1 - 0.05f, h - 0.06f, back + 0.1f, true);
                Rail(k, x0 + 0.05f, x1 - 0.05f, h - 0.3f, back + 0.1f, false);
                hung = Hang(k, trade, hung, 9, x0 + 0.2f, x1 - 0.2f, h - 0.06f, back + 0.14f, short_: k.Kaijin);
                hung = Hang(k, trade, hung, 8, x0 + 0.3f, x1 - 0.3f, h - 0.3f, back + 0.14f, short_: true);
                Board(k, x0 + 0.1f, x1 - 0.1f, y0 + 0.2f, back + 0.16f, 0.16f);
                Shelved(k, trade, 0, 5, x0 + 0.3f, x1 - 0.3f, y0 + 0.23f, back + 0.16f);
                float top = k.Bench(1.9f, 0.55f, -0.25f, 0.45f, 0.5f, y0);
                Goods(k, trade.Goods, -0.75f, 0.45f, top);
                Goods(k, trade.Goods, 0.15f, 0.45f, top);
                Shelved(k, trade, 1, 3, -1.05f, 0.5f, top, 0.5f);
                Lamp(k, 1.2f, 0.55f, y0);
                Accent(k, 1.2f, 0.1f, y0);
                if (k.Kaijin) k.Roof(2.86f, 0.5f, 0, h + 0.01f, back + 0.16f);
                break;
            }
        }
        return k.Root;
    }

    /// <summary>A small footing under a post: an octagonal stone, a hover disc, a pentagonal stone. Returns its top.</summary>
    private static float Footing(StationKit k, float x, float z, float s)
    {
        if (k.Aliens)
        {
            k.Slab("circle", s, s * 0.7f, 0.03f, "darkmetal", x, 0, z);
            k.Slab("circle", s * 0.9f, s * 0.62f, 0.012f, "rune", x, 0.028f, z);
            k.Slab("circle", s * 0.8f, s * 0.56f, 0.03f, "wood", x, 0.035f, z, 0.012f);
            return 0.065f;
        }
        if (k.Kaijin)
        {
            k.Slab("pent", s, s * 0.8f, 0.05f, "stone", x, 0, z, 0.01f);
            k.Slab("pent", s + 0.04f, s * 0.8f + 0.04f, 0.02f, "darkwood", x, 0.035f, z);
            return 0.055f;
        }
        k.Slab("oct", s, s * 0.8f, 0.06f, "darkstone", x, 0, z, 0.012f);
        return 0.06f;
    }

    private static void Post(StationKit k, float x, float z, float y0, float h)
    {
        if (k.Aliens)
        {
            k.Slab("stadium", 0.06f, 0.08f, h - y0, "darkwood", x, y0, z, 0.02f);
            k.Slab("stadium", 0.075f, 0.095f, 0.03f, "brass", x, h - 0.03f, z, 0.01f);
            return;
        }
        if (k.Kaijin)
        {
            k.Box(0.06f, h - y0, 0.06f, "wood", x, y0, z);
            k.Box(0.08f, 0.03f, 0.08f, "darkwood", x, h - 0.02f, z);
            return;
        }
        k.Slab("oct", 0.07f, 0.07f, h - y0, "darkwood", x, y0, z, 0.008f);
        k.Slab("oct", 0.09f, 0.09f, 0.03f, "brass", x, y0, z, 0.006f);
        k.Slab("oct", 0.09f, 0.09f, 0.03f, "brass", x, h - 0.08f, z, 0.006f);
    }

    /// <summary>A rail tools hang from, at height y; the top one is the frame's head (kaijin: a kasagi beam with ends past the posts).</summary>
    private static void Rail(StationKit k, float x0, float x1, float y, float z, bool head)
    {
        float w = x1 - x0, cx = (x0 + x1) / 2;
        if (k.Aliens)
        {
            k.Slab("stadium", w + 0.06f, 0.05f, 0.04f, "darkwood", cx, y - 0.02f, z, 0.015f);
            k.Box(w - 0.04f, 0.008f, 0.01f, "rune", cx, y - 0.03f, z + 0.026f);
            return;
        }
        if (k.Kaijin)
        {
            k.Box(w + (head ? 0.24f : 0.04f), 0.045f, 0.05f, "darkwood", cx, y - 0.02f, z);
            if (head) k.Box(w + 0.06f, 0.035f, 0.045f, "wood", cx, y - 0.09f, z);
            return;
        }
        k.Box(w + 0.06f, 0.05f, 0.05f, "darkwood", cx, y - 0.025f, z);
        if (head) k.Box(w + 0.1f, 0.02f, 0.07f, "darkmetal", cx, y + 0.025f, z);
    }

    /// <summary>A back panel from x0 to x1 standing to height h (on y0): planked oak, a hull panel, a black-lacquer screen.</summary>
    private static void Wall(StationKit k, float x0, float x1, float z, float h, float y0 = 0)
    {
        float w = x1 - x0, cx = (x0 + x1) / 2;
        if (k.Aliens)
        {
            k.Slab("stadium", w, 0.1f, 0.05f, "darkmetal", cx, y0, z);
            k.Box(w - 0.04f, h - y0 - 0.08f, 0.035f, "wood", cx, y0 + 0.05f, z - 0.01f);
            k.Box(w - 0.12f, 0.025f, 0.01f, "copper", cx, h - 0.1f, z + 0.012f);
            foreach (float x in new[] { x0, x1 }) k.Slab("stadium", 0.07f, 0.09f, h - y0, "darkwood", x, y0, z, 0.025f);
            k.Slab("stadium", w + 0.08f, 0.09f, 0.04f, "darkwood", cx, h - 0.04f, z, 0.015f);
            return;
        }
        if (k.Kaijin)
        {
            k.Slab("rect", w, 0.12f, 0.04f, "stone", cx, y0, z);
            k.Box(w - 0.06f, h - y0 - 0.1f, 0.025f, "darkwood", cx, y0 + 0.04f, z - 0.012f);
            k.Box(w - 0.06f, 0.025f, 0.03f, "brass", cx, y0 + 0.12f, z);
            foreach (float x in new[] { x0, x1 }) k.Box(0.065f, h - y0 - 0.02f, 0.065f, "wood", x, y0, z);
            k.Box(w + 0.26f, 0.045f, 0.07f, "darkwood", cx, h - 0.045f, z);
            return;
        }
        k.Slab("oct", w + 0.06f, 0.14f, 0.07f, "darkstone", cx, y0, z, 0.012f);
        k.Box(w - 0.04f, h - y0 - 0.1f, 0.035f, "darkwood", cx, y0 + 0.07f, z - 0.012f);
        int planks = Mathf.Max(2, Mathf.RoundToInt(w / 0.3f));
        for (int i = 1; i < planks; i++) k.Box(0.012f, h - y0 - 0.12f, 0.008f, "wood", x0 + w * i / planks, y0 + 0.08f, z + 0.008f);
        foreach (float x in new[] { x0, x1 }) Post(k, x, z, y0 + 0.07f, h);
        k.Box(w + 0.1f, 0.035f, 0.07f, "darkmetal", cx, h - 0.035f, z);
    }

    /// <summary>A side wing of a crib's wall, running forward from it.</summary>
    private static void Wing(StationKit k, float x, float z, float y0, float h, float depth)
    {
        string panel = k.RW("darkwood", "wood", "darkwood");
        k.Box(0.035f, h - y0 - 0.15f, depth, panel, x, y0, z + depth / 2);
        k.Box(0.05f, 0.04f, depth + 0.04f, k.RW("darkmetal", "darkwood", "wood"), x, h - 0.2f, z + depth / 2);
        if (k.Kaijin) k.Box(0.06f, h - y0 - 0.1f, 0.06f, "wood", x, y0, z + depth);
    }

    /// <summary>A shelf board from x0 to x1 at height y.</summary>
    private static void Board(StationKit k, float x0, float x1, float y, float z, float depth)
    {
        float cx = (x0 + x1) / 2;
        if (k.Aliens) k.Slab("stadium", x1 - x0, depth, 0.03f, "wood", cx, y, z, 0.012f);
        else k.Box(x1 - x0, 0.03f, depth, k.RW("wood", "wood", "darkwood"), cx, y, z);
    }

    /// <summary>Hangs up to <paramref name="count"/> of the trade's tools along a rail, continuing its list from <paramref name="from"/>. Returns where it stopped.</summary>
    private static int Hang(StationKit k, Trade trade, int from, int count, float x0, float x1, float y, float z, bool short_ = false)
    {
        var tools = new List<string>();
        for (int i = 0; tools.Count < count && i < trade.Hang.Length * 2; i++)
        {
            string t = trade.Hang[(from + i) % trade.Hang.Length];
            if (short_ && PropHeight(t) > 0.3f) continue; // the lower rail takes what fits above the shelf
            tools.Add(t);
        }
        int n = tools.Count;
        for (int i = 0; i < n; i++)
        {
            float x = n == 1 ? (x0 + x1) / 2 : x0 + (x1 - x0) * i / (n - 1);
            string t = tools[i];
            if (t == "skein")
            {
                // A skein of yarn over a peg.
                var s = k.Tor(0.05f, 0.016f, i % 2 == 0 ? "redcloth" : "bluecloth", x, y - 0.06f, z + 0.01f);
                StationKit.Scaled(s, 0.7f, 1.2f, 1);
                continue;
            }
            k.Prop(t, x, y, z, PropHeight(t) * (short_ ? 1f : 1.25f), hang: true);
        }
        return from + n;
    }

    /// <summary>Stands <paramref name="count"/> of the trade's shelf things in a row (from its <paramref name="from"/>th).</summary>
    private static void Shelved(StationKit k, Trade trade, int from, int count, float x0, float x1, float y, float z)
    {
        for (int i = 0; i < count; i++)
        {
            var (p, tint) = trade.Shelf[(from + i) % trade.Shelf.Length];
            float x = count == 1 ? (x0 + x1) / 2 : x0 + (x1 - x0) * i / (count - 1);
            k.Prop(p, x, y, z + ((i * 7) % 3 - 1) * 0.015f, PropHeight(p), c: tint);
            if (p == "candle") k.Sprite("flame", k.Col("fire"), x, y + PropHeight(p) + 0.02f, z, 0.03f, 0.06f, 1, 1);
        }
    }

    /// <summary>The trade's goods in a heap on the floor or a bench (at y).</summary>
    private static void Goods(StationKit k, string goods, float x, float z, float y = 0)
    {
        void Tray() => k.Box(0.3f, 0.04f, 0.2f, "darkwood", x, y, z);
        switch (goods)
        {
            case "planks":
                for (int l = 0; l < 4; l++)
                for (int j = 0; j < 2; j++)
                    k.Box(0.5f, 0.03f, 0.095f, "plank", x + (((l * 7 + j * 3) % 5) - 2) * 0.008f, y + l * 0.032f, z + (j - 0.5f) * 0.1f);
                break;
            case "bricks":
                for (int l = 0; l < 4; l++)
                for (int i = 0; i < 3; i++)
                {
                    if (l % 2 == 1) k.Box(0.075f, 0.05f, 0.24f, "brickgood", x + (i - 1) * 0.085f, y + l * 0.052f, z);
                    else k.Box(0.24f, 0.05f, 0.075f, "brickgood", x, y + l * 0.052f, z + (i - 1) * 0.085f);
                }
                break;
            case "stone":
                for (int i = 0; i < 3; i++)
                for (int j = 0; j < 2; j++)
                    k.Box(0.13f, 0.11f, 0.13f, "stoneblock", x + (j - 0.5f) * 0.14f, y + i * 0.11f, z + ((i + j) % 2 - 0.5f) * 0.03f);
                break;
            case "glass":
                k.Box(0.3f, 0.03f, 0.18f, "darkwood", x, y, z);
                for (int i = 0; i < 4; i++) StationKit.Turn(k.Box(0.26f, 0.2f, 0.01f, "glassgood", x, y + 0.03f, z - 0.06f + i * 0.04f), -0.15f);
                break;
            case "bolts":
                string[] cs = ["#a8322a", "#2f5d8a", "#d8c36a"];
                for (int i = 0; i < 3; i++) k.Prop("bolt", x - 0.1f + i * 0.1f, y, z + (i % 2) * 0.04f, 0.24f, c: cs[i]);
                break;
            case "bread":
                k.Box(0.3f, 0.05f, 0.22f, "darkwood", x, y, z);
                k.Prop("bread", x - 0.06f, y + 0.05f, z, 0.09f);
                k.Prop("bread", x + 0.07f, y + 0.05f, z + 0.04f, 0.08f);
                break;
            case "ingots":
                string[] metal = ["iron", "silver", "gold"];
                for (int l = 0; l < 3; l++)
                for (int i = 0; i < 3 - l; i++)
                    k.Box(0.12f, 0.04f, 0.05f, metal[(i + l) % 3], x + (i - (2 - l) / 2f) * 0.13f, y + l * 0.04f, z);
                break;
            case "cogs":
                Tray();
                for (int i = 0; i < 3; i++) k.Prop("gear", x - 0.08f + i * 0.08f, y + 0.04f, z, 0.07f);
                break;
            case "jars" or "pigments":
                Tray();
                k.Prop("jar", x - 0.08f, y + 0.04f, z, 0.1f, c: goods == "jars" ? "#e0a030" : "#c0442c");
                k.Prop("jar", x + 0.06f, y + 0.04f, z + 0.03f, 0.09f, c: goods == "jars" ? "#6a52c8" : "#2aa0c0");
                break;
            case "paper":
                k.Box(0.26f, 0.06f, 0.2f, "parchment", x, y, z);
                k.Box(0.24f, 0.05f, 0.18f, "parchment", x + 0.01f, y + 0.06f, z);
                break;
            case "books":
                Tray();
                k.Prop("books", x - 0.06f, y + 0.04f, z, 0.14f);
                k.Prop("books", x + 0.08f, y + 0.04f, z + 0.03f, 0.12f);
                break;
            case "candles":
                k.Box(0.26f, 0.04f, 0.16f, "darkwood", x, y, z);
                for (int i = 0; i < 3; i++)
                {
                    float h = 0.09f + i * 0.02f, cx = x - 0.08f + i * 0.08f;
                    k.Prop("candle", cx, y + 0.04f, z, h);
                    k.Sprite("flame", k.Col("fire"), cx, y + 0.06f + h, z, 0.03f, 0.06f, 1, 1);
                }
                break;
            case "mugs":
                k.Box(0.3f, 0.05f, 0.2f, "darkwood", x, y, z);
                k.Prop("mug", x - 0.08f, y + 0.05f, z, 0.08f);
                k.Prop("mug", x + 0.06f, y + 0.05f, z + 0.04f, 0.08f);
                break;
            case "flowers":
                k.Prop("pot", x - 0.08f, y, z, 0.14f, c: "#3e8f55");
                k.Prop("flowers", x + 0.06f, y, z + 0.03f, 0.24f);
                break;
            case "gold":
                Tray();
                k.Prop("leaf", x - 0.05f, y + 0.04f, z, 0.08f);
                k.Prop("gem", x + 0.07f, y + 0.04f, z, 0.05f, c: "#c03040");
                break;
            case "weapons":
                k.Box(0.3f, 0.04f, 0.12f, "darkwood", x, y, z);
                k.Prop("spear", x - 0.1f, y + 0.04f, z, 0.5f);
                k.Prop("sword", x, y + 0.04f, z, 0.34f);
                k.Prop("shield", x + 0.1f, y + 0.04f, z + 0.03f, 0.22f);
                break;
            default:
                k.Box(0.3f, 0.04f, 0.14f, "darkwood", x, y, z);
                k.Prop("hammer", x - 0.08f, y + 0.04f, z, 0.18f);
                k.Prop("tongs", x + 0.06f, y + 0.04f, z, 0.24f);
                break;
        }
    }

    /// <summary>A lamp on a crib: an iron lantern on a bracket, a beacon, a paper lantern.</summary>
    private static void Lamp(StationKit k, float x, float z, float y0)
    {
        if (k.Aliens)
        {
            k.Slab("stadium", 0.06f, 0.06f, 0.7f - y0, "darkwood", x, y0, z, 0.02f);
            k.Prop("lampA", x, 0.7f, z, 0.16f, glow: "#8ff6ff");
            return;
        }
        k.Box(0.05f, 0.86f - y0, 0.05f, k.Kaijin ? "wood" : "darkwood", x, y0, z);
        k.Box(0.16f, 0.03f, 0.03f, "darkwood", x - 0.06f, 0.83f, z);
        k.Prop(k.Kaijin ? "lampK" : "lampD", x - 0.12f, 0.82f, z, 0.18f, hang: true, glow: k.Kaijin ? "#ffb070" : "#ffa040");
    }

    /// <summary>The race's touch at a rack's foot: glowcaps and a rune crystal, a data pad and a hazard sign, a shell and kelp.</summary>
    private static void Accent(StationKit k, float x, float z, float y = 0)
    {
        if (k.Aliens)
        {
            k.Prop("pad", x, y, z, 0.1f);
            k.Prop("signH", x + 0.12f, y, z - 0.05f, 0.08f);
            return;
        }
        if (k.Kaijin)
        {
            k.Prop("shell", x, y, z, 0.06f);
            k.Prop("kelp", x + 0.1f, y, z - 0.08f, 0.3f);
            return;
        }
        k.Prop("glowcap", x, y, z, 0.1f);
        k.Sprite("glow", "#4fe0d0", x, y + 0.05f, z, 0.16f, 0.16f, 0.3f);
    }
}
