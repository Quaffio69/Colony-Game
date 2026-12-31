using System.Collections.Generic;
using Colony.Core.World;
using Godot;

namespace ColonyGame.Stations;

/// <summary>
/// What colonies build with, drawn in each race's look after the station redesign's lead (data/stations/palettes.json's
/// shape language): walls, doors, windows and the posts where walls meet, floors, stairs, and the trims round a roof.
/// The material always shows as itself (logs, rubble, planks, cut stone, brick; plank, flagstone and tiled floors are
/// the same colours and textures for everyone, the <c>b_</c> slots); the race dresses it in its own slots and shapes:
/// <list type="bullet">
/// <item>dwarves: stepped stone footings with a lit rune band, chamfered copings on dentils, octagonal corner pillars
/// with glowing rune reliefs, iron-strapped doors, leaded diamond panes, octagon-and-dot flagstones, rune-stone finials;</item>
/// <item>aliens: graphite skirting with a glowing rim, a teal band, rounded hull-white rails, round pylons with a lit
/// ring and a beacon, hatch doors with orange chevrons, slit windows with lit sills, rounded pavers, antennae;</item>
/// <item>kaijin: stone footings with a black-lacquer lip, black tie beams, little tiled copings, red-lacquered bands and
/// bronze caps on the posts, torii-framed paper doors, kumiko lattice windows, river-stone floors, upturned eave horns.</item>
/// </list>
/// Models run along local X (one cell long, centred on the edge), floor at y = 0, faces toward ±Z, as
/// <see cref="EdgeView"/> places them.
/// </summary>
public static class BuildingModels
{
    private static bool s_defined;

    /// <summary>The materials' own slots, the same for every look (the material shows as itself whoever built it).</summary>
    private static void DefineSlots()
    {
        if (s_defined) return;
        s_defined = true;
        var slots = new (string Slot, string Color, string? Tex, float Den, float Rough)[]
        {
            ("b_rubble", "#8f8f94", "stone", 2.2f, 0.95f),
            ("b_rubble_core", "#4d4b4a", "noise", 2f, 1f),
            ("b_plank", "#c49a62", "grain", 2f, 0.8f),
            ("b_plank_dark", "#6e5232", "grain", 2f, 0.85f),
            ("b_block", "#c8c8cf", "stone", 1.6f, 0.9f),
            ("b_mortar", "#7d7a75", "noise", 3f, 1f),
            ("b_brick", "#a8503a", "noise", 3f, 0.9f),
            ("b_brick_mortar", "#d8d0c0", "noise", 3f, 1f),
            ("b_fplank", "#b8895a", "grain", 2f, 0.8f),
            ("b_fplank2", "#a77b4f", "grain", 2f, 0.8f),
            ("b_fseam", "#5e4630", "noise", 3f, 1f),
            ("b_flag", "#a9a9b0", "stone", 1.5f, 0.9f),
            ("b_flag2", "#b6b6bc", "stone", 1.5f, 0.9f),
            ("b_grout", "#626266", "noise", 3f, 1f),
            ("b_tile", "#b4553e", "noise", 3f, 0.7f),
            ("b_tile2", "#d07a5f", "noise", 3f, 0.7f),
            ("b_tilegrout", "#d9d1bf", "noise", 3f, 1f),
        };
        foreach (var look in RaceLooks.Ids)
            foreach (var (slot, color, tex, den, rough) in slots)
                StationData.Define(look, slot, new SlotSpec(Color.FromHtml(color), tex, den, rough, 0, 0, 1));
    }

    private static StationKit Kit(string look)
    {
        DefineSlots();
        return new StationKit(look);
    }

    /// <summary>A log along X: bark round it, end grain at its ends.</summary>
    private static void Log(StationKit k, float r, float len, float x, float y, float z) =>
        k.Rod(r, len, "bark", x, y, z, 'x', 10).Mats = ["bark", "endgrain", "endgrain"];

    /// <summary>How far each wall material's face stands out from the wall's middle (for trims laid on it).</summary>
    private static float Face(int m) => m switch { 0 => 0.116f, 1 => 0.1f, 2 => 0.056f, 3 => 0.096f, _ => 0.086f };

    /// <summary>The material's own slot, for parts made of it (posts).</summary>
    private static string BodySlot(int m) => m switch { 1 => "b_rubble", 2 => "b_plank", 3 => "b_block", 4 => "b_brick", _ => "bark" };

    // ---- Wall bodies ----------------------------------------------------------------------------------

    /// <summary>A stretch of the material's wall from <paramref name="y0"/> to <paramref name="y1"/>, <paramref name="w"/> long at x.</summary>
    private static void Body(StationKit k, int m, float x, float w, float y0, float y1)
    {
        float h = y1 - y0;
        int row = 0;
        switch (m)
        {
            case 0: // logs, stacked
                for (float y = y0 + 0.11f; y < y1 - 0.05f; y += 0.23f) Log(k, 0.115f, w, x, y, 0);
                break;
            case 1: // rubble: a dark core with uneven stones
                k.Box(w, h, 0.16f, "b_rubble_core", x, y0);
                for (float y = y0 + 0.02f; y < y1 - 0.12f; y += 0.2f, row++)
                    for (float sx = x - w / 2 + 0.12f + (row % 2) * 0.1f; sx < x + w / 2 - 0.08f; sx += 0.26f)
                    {
                        float bw = 0.22f + (row * 7 + (int)((sx + 5) * 10)) % 3 * 0.03f;
                        k.Box(bw, 0.17f, 0.2f, "b_rubble", sx, y);
                    }
                break;
            case 2: // plank panel with seams and a rail
                k.Box(w, h, 0.1f, "b_plank", x, y0);
                for (float bx = x - w / 2 + 0.2f; bx < x + w / 2 - 0.05f; bx += 0.2f) k.Box(0.015f, h, 0.112f, "b_plank_dark", bx, y0);
                break;
            case 3: // coursed stone blocks over mortar
                k.Box(w, h, 0.17f, "b_mortar", x, y0);
                for (float y = y0 + 0.01f; y < y1 - 0.06f; y += 0.245f, row++)
                    for (float sx = x - w / 2 + (row % 2 == 0 ? 0.25f : 0f); sx < x + w / 2 + 0.01f; sx += 0.5f)
                    {
                        float a = Mathf.Max(sx - 0.24f, x - w / 2), b = Mathf.Min(sx + 0.24f, x + w / 2);
                        if (b - a > 0.04f) k.Box(b - a, Mathf.Min(0.225f, y1 - y), 0.19f, "b_block", (a + b) / 2, y);
                    }
                break;
            default: // brick courses over pale mortar
                k.Box(w, h, 0.15f, "b_brick_mortar", x, y0);
                for (float y = y0 + 0.008f; y < y1 - 0.04f; y += 0.125f, row++)
                    for (float sx = x - w / 2 + (row % 2 == 0 ? 0.125f : 0f); sx < x + w / 2 + 0.01f; sx += 0.25f)
                    {
                        float a = Mathf.Max(sx - 0.115f, x - w / 2), b = Mathf.Min(sx + 0.115f, x + w / 2);
                        if (b - a > 0.03f) k.Box(b - a, Mathf.Min(0.105f, y1 - y), 0.17f, "b_brick", (a + b) / 2, y);
                    }
                break;
        }
    }

    // ---- Race trims along a wall -------------------------------------------------------------------------

    /// <summary>The race's footing under a stretch of wall.</summary>
    private static void Footing(StationKit k, int m, float x, float w)
    {
        float f = Face(m);
        if (k.Aliens)
        {
            k.Box(w, 0.08f, 2 * f + 0.07f, "darkmetal", x, 0);
            foreach (int s in new[] { -1, 1 }) k.Box(w, 0.014f, 0.006f, "rune", x, 0.07f, s * (f + 0.036f));
        }
        else if (k.Kaijin)
        {
            k.Box(w, 0.1f, 2 * f + 0.1f, "stone", x, 0);
            k.Box(w, 0.022f, 2 * f + 0.12f, "darkwood", x, 0.1f);
        }
        else
        {
            k.Box(w, 0.09f, 2 * f + 0.11f, "darkstone", x, 0);
            k.Box(w, 0.05f, 2 * f + 0.06f, "stone", x, 0.09f);
            foreach (int s in new[] { -1, 1 }) k.Box(w, 0.014f, 0.006f, "rune", x, 0.11f, s * (f + 0.032f));
        }
    }

    /// <summary>The race's coping along the top of a stretch, and what it lays on the wall's faces.</summary>
    private static void Coping(StationKit k, int m, float x, float w, bool full)
    {
        float f = Face(m);
        if (k.Aliens)
        {
            k.Rod(0.065f, w, "wood", x, 1.0f, 0, 'x', 14);
            if (full)
            {
                k.Rod(0.068f, 0.06f, "brass", x, 1.0f, 0, 'x', 14);
                foreach (int s in new[] { -1, 1 }) k.Box(w, 0.026f, 0.006f, "copper", x, 0.6f, s * (f + 0.003f));
            }
        }
        else if (k.Kaijin)
        {
            if (full) k.Box(w, 0.05f, 2 * f + 0.04f, "darkwood", x, 0.78f); // the black tie beam through the wall
            k.Box(w + 0.02f, 0.025f, 2 * f + 0.16f, "darkwood", x, 0.96f);
            k.Box(w + 0.02f, 0.04f, 2 * f + 0.06f, "darkstone", x, 0.985f);
            k.Rod(0.022f, w + 0.02f, "darkstone", x, 1.035f, 0, 'x', 8);
        }
        else
        {
            k.Box(w + 0.02f, 0.05f, 2 * f + 0.1f, "darkstone", x, 0.96f);
            k.Box(w, 0.035f, 2 * f + 0.04f, "stone", x, 1.01f);
            if (full)
                for (int i = 0; i < 4; i++)
                    foreach (int s in new[] { -1, 1 }) k.Box(0.08f, 0.045f, 0.03f, "darkstone", x - w / 2 + 0.125f + i * 0.25f, 0.915f, s * (f + 0.015f));
        }
    }

    // ---- Pieces --------------------------------------------------------------------------------------

    /// <summary>A wall, door or window on one cell edge, of a wall material, in a look.</summary>
    /// <param name="joins">For a door: which ends meet another door along the wall (1 the near end, 2 the far): doors side by
    /// side make one wide gate, its jambs only at the run's ends, its lintel running through and the leaves meeting.</param>
    public static SNode Edge(EdgeKind kind, int m, string look, int joins = 0)
    {
        var k = Kit(look);
        float f = Face(m);
        switch (kind)
        {
            case EdgeKind.Door when joins != 0:
                if ((joins & 1) == 0) { Body(k, m, -0.45f, 0.1f, 0, 1); Footing(k, m, -0.45f, 0.1f); }
                if ((joins & 2) == 0) { Body(k, m, 0.45f, 0.1f, 0, 1); Footing(k, m, 0.45f, 0.1f); }
                Body(k, m, 0, 1f, 0.84f, 1); // the lintel, end to end
                Coping(k, m, 0, 1f, false);
                Door(k, m, f);
                foreach (int s in new[] { -1, 1 }) // the leaf carried on across where a jamb would stand, to meet the next door's
                    if ((joins & (s < 0 ? 1 : 2)) != 0)
                    {
                        k.Box(0.14f, 0.82f, 0.05f, "darkwood", s * 0.44f, 0);
                        k.Box(0.14f, 0.045f, 0.066f, "darkmetal", s * 0.44f, 0.4f);
                    }
                break;
            case EdgeKind.Door:
                Body(k, m, -0.45f, 0.1f, 0, 1);
                Body(k, m, 0.45f, 0.1f, 0, 1);
                Body(k, m, 0, 0.8f, 0.84f, 1);
                Footing(k, m, -0.45f, 0.1f);
                Footing(k, m, 0.45f, 0.1f);
                Coping(k, m, 0, 1f, false);
                Door(k, m, f);
                break;
            case EdgeKind.Window:
                Body(k, m, 0, 1f, 0, 0.36f);
                Body(k, m, 0, 1f, 0.8f, 1f);
                Body(k, m, -0.44f, 0.12f, 0.36f, 0.8f);
                Body(k, m, 0.44f, 0.12f, 0.36f, 0.8f);
                Footing(k, m, 0, 1f);
                Coping(k, m, 0, 1f, false);
                Window(k, m, f);
                break;
            default:
                Body(k, m, 0, 1f, 0, 1f);
                Footing(k, m, 0, 1f);
                Coping(k, m, 0, 1f, true);
                break;
        }
        return k.Root;
    }

    private static void Door(StationKit k, int m, float f)
    {
        if (k.Aliens)
        {
            foreach (int s in new[] { -1, 1 }) k.Box(0.06f, 0.84f, 2 * f + 0.04f, "wood", s * 0.39f, 0);
            k.Box(0.84f, 0.06f, 2 * f + 0.04f, "wood", 0, 0.8f);
            k.Box(0.72f, 0.8f, 0.05f, "darkwood", 0, 0);
            foreach (float y in new[] { 0.16f, 0.24f })
                foreach (int s in new[] { -1, 1 }) StationKit.Turn(k.Box(0.3f, 0.035f, 0.06f, "brass", s * 0.13f, y), 0, 0, s * 0.45f);
            foreach (int s in new[] { -1, 1 }) k.Sph(0.025f, "aether", 0.27f, 0.55f, s * 0.03f, 8, 6);
            k.Box(0.02f, 0.62f, 0.058f, "rune", 0, 0.1f);
        }
        else if (k.Kaijin)
        {
            foreach (int s in new[] { -1, 1 }) k.Cyl(0.045f, 0.05f, 0.94f, "wood", s * 0.41f, 0, 0, 12);
            k.Box(1.08f, 0.05f, 2 * f + 0.1f, "darkwood", 0, 0.92f); // the torii's top beam
            k.Box(0.86f, 0.045f, 0.08f, "wood", 0, 0.8f);
            k.Box(0.74f, 0.76f, 0.03f, "cloth", 0, 0.02f);              // paper
            for (int i = -1; i <= 1; i++) k.Box(0.025f, 0.76f, 0.045f, "darkwood", i * 0.185f, 0.02f);
            foreach (float y in new[] { 0.02f, 0.27f, 0.52f, 0.76f }) k.Box(0.74f, 0.025f, 0.045f, "darkwood", 0, y);
        }
        else
        {
            k.Box(0.82f, 0.05f, 2 * f + 0.06f, "darkstone", 0, 0.82f);
            k.Box(0.76f, 0.82f, 0.05f, "darkwood", 0, 0);
            foreach (float y in new[] { 0.12f, 0.4f, 0.68f }) k.Box(0.76f, 0.045f, 0.066f, "darkmetal", 0, y);
            foreach (int s in new[] { -1, 1 }) k.Tor(0.04f, 0.009f, "brass", 0.26f, 0.44f, s * 0.04f, Mathf.Tau, 12);
            foreach (int s in new[] { -1, 1 }) k.Octa(0.04f, "rune", 0, 0.92f, s * (f + 0.01f));
        }
    }

    private static void Window(StationKit k, int m, float f)
    {
        k.Box(0.76f, 0.42f, 0.02f, "glass", 0, 0.37f);
        if (k.Aliens)
        {
            k.Box(0.84f, 0.04f, 2 * f + 0.06f, "darkmetal", 0, 0.34f);
            foreach (int s in new[] { -1, 1 }) k.Box(0.76f, 0.012f, 0.006f, "rune", 0, 0.372f, s * (f + 0.033f));
            foreach (int s in new[] { -1, 1 }) k.Box(0.05f, 0.42f, 2 * f + 0.02f, "wood", s * 0.39f, 0.37f);
            k.Box(0.84f, 0.05f, 2 * f + 0.04f, "wood", 0, 0.78f);
        }
        else if (k.Kaijin)
        {
            k.Box(0.82f, 0.035f, 2 * f + 0.04f, "darkwood", 0, 0.345f);
            k.Box(0.94f, 0.025f, 2 * f + 0.22f, "darkwood", 0, 0.8f); // a little hood over it
            foreach (float x in new[] { -0.19f, 0f, 0.19f }) k.Box(0.022f, 0.42f, 0.04f, "wood", x, 0.37f);
            foreach (float y in new[] { 0.5f, 0.64f }) k.Box(0.76f, 0.022f, 0.04f, "wood", 0, y);
        }
        else
        {
            k.Box(0.88f, 0.05f, 2 * f + 0.08f, "stone", 0, 0.33f);
            k.Box(0.86f, 0.045f, 2 * f + 0.05f, "darkstone", 0, 0.78f);
            // Leaded diamond panes.
            foreach (float x in new[] { -0.19f, 0.19f })
                foreach (float a in new[] { 0.78f, -0.78f })
                    StationKit.Turn(k.Box(0.012f, 0.55f, 0.03f, "darkmetal", x, 0.305f), 0, 0, a);
        }
    }

    /// <summary>
    /// The post at a grid corner walls meet, of a wall material, in a look: at a <paramref name="corner"/> (or a wall's
    /// end) the race's full pillar with its reliefs; where a wall runs straight on, a plainer joint (a pilaster, a rib, a
    /// red-banded post) so a long wall isn't a row of monuments.
    /// </summary>
    public static SNode Post(int m, string look, bool corner = true)
    {
        var k = Kit(look);
        string body = BodySlot(m);
        if (!corner)
        {
            if (k.Aliens)
            {
                k.Cyl(0.075f, 0.075f, 1.0f, "wood", 0, 0.02f, 0, 12);
                k.Cyl(0.08f, 0.08f, 0.02f, "rune", 0, 0.5f, 0, 12);
            }
            else if (k.Kaijin)
            {
                k.Cyl(0.075f, 0.075f, 0.96f, "wood", 0, 0.02f, 0, 12);
                k.Cyl(0.085f, 0.085f, 0.04f, "brass", 0, 0.94f, 0, 12);
            }
            else
            {
                var p = m == 0 ? k.Cyl(0.11f, 0.11f, 0.9f, "bark", 0, 0.08f, 0, 10) : k.Slab("oct", 0.2f, 0.2f, 0.9f, body, 0, 0.08f, 0, 0.01f);
                if (m == 0) p.Mats = ["bark", "endgrain", "endgrain"];
                k.Slab("oct", 0.26f, 0.26f, 0.05f, "darkstone", 0, 0.93f, 0, 0.008f);
            }
            return k.Root;
        }
        if (k.Aliens)
        {
            k.Cyl(0.16f, 0.17f, 0.08f, "darkmetal", 0, 0, 0, 16);
            var shaft = k.Cyl(0.11f, 0.11f, 0.86f, body, 0, 0.08f, 0, 16);
            if (m == 0) shaft.Mats = ["bark", "endgrain", "endgrain"];
            k.Cyl(0.13f, 0.13f, 0.1f, "wood", 0, 0.92f, 0, 16);
            StationKit.Turn(k.Tor(0.13f, 0.012f, "rune", 0, 0.9f, 0, Mathf.Tau, 20), Mathf.Pi / 2);
            k.Sph(0.034f, "aether", 0, 1.05f, 0, 10, 7);
        }
        else if (k.Kaijin)
        {
            k.Slab("pent", 0.32f, 0.32f, 0.09f, "darkstone", 0, 0, 0, 0.01f);
            var shaft = k.Cyl(0.1f, 0.1f, 0.88f, body, 0, 0.09f, 0, 14);
            if (m == 0) shaft.Mats = ["bark", "endgrain", "endgrain"];
            foreach (float y in new[] { 0.12f, 0.84f }) k.Cyl(0.112f, 0.112f, 0.06f, "wood", 0, y, 0, 14);
            k.Cyl(0.07f, 0.12f, 0.06f, "brass", 0, 0.97f, 0, 14);
            k.Sph(0.03f, "brass", 0, 1.05f, 0, 8, 6);
        }
        else
        {
            k.Slab("oct", 0.34f, 0.34f, 0.08f, "darkstone", 0, 0, 0, 0.01f);
            if (m == 0) k.Cyl(0.125f, 0.125f, 0.86f, "bark", 0, 0.08f, 0, 10).Mats = ["bark", "endgrain", "endgrain"];
            else k.Slab("oct", 0.26f, 0.26f, 0.86f, body, 0, 0.08f, 0, 0.012f);
            k.Slab("oct", 0.34f, 0.34f, 0.06f, "darkstone", 0, 0.94f, 0, 0.01f);
            k.Slab("oct", 0.28f, 0.28f, 0.04f, "stone", 0, 1.0f, 0, 0.008f);
            foreach (var (x, z) in new[] { (0.135f, 0f), (-0.135f, 0f), (0f, 0.135f), (0f, -0.135f) })
                k.Octa(0.034f, "rune", x, 0.55f, z);
        }
        return k.Root;
    }

    // ---- Floors and stairs ------------------------------------------------------------------------------

    /// <summary>One cell of floor (1 plank, 2 flagstone, 3 tiles), centred, on y = 0, in a look.</summary>
    public static SNode Floor(int floor, string look)
    {
        var k = Kit(look);
        switch (floor)
        {
            case 1:
                k.Box(1f, 0.02f, 1f, "b_fseam", 0, 0);
                for (int i = 0; i < 5; i++) k.Box(0.185f, 0.035f, 1f, i % 2 == 0 ? "b_fplank" : "b_fplank2", -0.4f + i * 0.2f, 0.002f);
                if (k.Aliens) foreach (int s in new[] { -1, 1 }) k.Box(1f, 0.006f, 0.022f, "copper", 0, 0.035f, s * 0.489f);
                else if (k.Kaijin) foreach (int s in new[] { -1, 1 }) k.Box(0.05f, 0.04f, 1f, "darkwood", s * 0.475f, 0);
                else for (int i = 0; i < 5; i++) foreach (int s in new[] { -1, 1 }) k.Box(0.03f, 0.006f, 0.03f, "darkmetal", -0.4f + i * 0.2f, 0.035f, s * 0.43f);
                break;
            case 2:
                if (k.Aliens)
                {
                    k.Box(1f, 0.02f, 1f, "darkmetal", 0, 0);
                    foreach (int s in new[] { -1, 1 }) k.Slab("stadium", 0.92f, 0.44f, 0.035f, s < 0 ? "b_flag" : "b_flag2", 0, 0.002f, s * 0.245f, 0.008f);
                }
                else if (k.Kaijin)
                {
                    k.Box(1f, 0.02f, 1f, "sand", 0, 0);
                    foreach (var (x, z, w, d, t) in new[] { (-0.24f, -0.25f, 0.44f, 0.4f, "pent"), (0.25f, -0.22f, 0.42f, 0.48f, "circle"), (-0.26f, 0.24f, 0.4f, 0.44f, "circle"), (0.24f, 0.27f, 0.44f, 0.4f, "pent"), (0f, 0f, 0.2f, 0.18f, "circle") })
                        StationKit.Turn(k.Slab(t, w, d, 0.035f, x * z > 0 ? "b_flag" : "b_flag2", x, 0.002f, z, 0.012f), 0, x * 9 + z * 5);
                }
                else
                {
                    // Octagon and dot: an octagonal flag, dark stone set in its corners.
                    k.Box(1f, 0.02f, 1f, "b_grout", 0, 0);
                    k.Slab("oct", 0.97f, 0.97f, 0.035f, "b_flag", 0, 0.002f, 0, 0.01f);
                    foreach (var (x, z) in new[] { (0.44f, 0.44f), (-0.44f, 0.44f), (0.44f, -0.44f), (-0.44f, -0.44f) })
                        StationKit.Turn(k.Box(0.09f, 0.036f, 0.09f, "darkstone", x, 0.002f, z), 0, Mathf.Pi / 4);
                }
                break;
            default:
                if (k.Aliens)
                {
                    k.Box(1f, 0.02f, 1f, "darkmetal", 0, 0);
                    for (int i = 0; i < 2; i++)
                        for (int j = 0; j < 2; j++)
                            k.Slab("round", 0.46f, 0.46f, 0.035f, (i + j) % 2 == 0 ? "b_tile" : "b_tile2", -0.25f + i * 0.5f, 0.002f, -0.25f + j * 0.5f, 0.01f);
                }
                else if (k.Kaijin)
                {
                    // Scales of round tiles, row over row.
                    k.Box(1f, 0.02f, 1f, "b_tile2", 0, 0);
                    for (int j = 0; j < 4; j++)
                        for (int i = 0; i < 4; i++)
                        {
                            float x = -0.375f + i * 0.25f + (j % 2) * 0.125f;
                            if (x > 0.45f) continue;
                            k.Slab("circle", 0.25f, 0.25f, 0.03f + j * 0.002f, "b_tile", x, 0.002f, -0.36f + j * 0.24f);
                        }
                    foreach (int s in new[] { -1, 1 }) k.Box(1f, 0.04f, 0.04f, "darkwood", 0, 0, s * 0.48f);
                }
                else
                {
                    k.Box(1f, 0.02f, 1f, "b_tilegrout", 0, 0);
                    for (int i = 0; i < 4; i++)
                        for (int j = 0; j < 4; j++)
                            k.Box(0.23f, 0.035f, 0.23f, (i + j) % 2 == 0 ? "b_tile" : "b_tile2", -0.375f + i * 0.25f, 0.002f, -0.375f + j * 0.25f);
                    StationKit.Turn(k.Box(0.1f, 0.038f, 0.1f, "brass", 0, 0.002f, 0), 0, Mathf.Pi / 4);
                }
                break;
        }
        return k.Root;
    }

    /// <summary>A flight of four plank treads up across the cell (rising to +Z) on two stringers, in a look.</summary>
    public static SNode Stair(string look)
    {
        var k = Kit(look);
        for (int i = 0; i < 4; i++)
        {
            float y = 0.15f + i * 0.25f, z = -0.375f + i * 0.25f;
            k.Box(0.8f, 0.1f, 0.25f, "b_fplank", 0, y, z);
            if (k.Aliens) k.Box(0.8f, 0.012f, 0.012f, "rune", 0, y + 0.085f, z - 0.126f);
            else if (k.Dwarves) k.Box(0.8f, 0.03f, 0.03f, "brass", 0, y + 0.07f, z - 0.12f);
            else k.Box(0.8f, 0.025f, 0.03f, "darkwood", 0, y + 0.075f, z - 0.12f);
        }
        string side = k.RW("darkstone", "wood", "wood");
        foreach (int s in new[] { -1, 1 })
            StationKit.Turn(k.Box(k.Dwarves ? 0.1f : 0.08f, 0.1f, 1.38f, side, s * 0.43f, 0.45f, 0), -Mathf.Pi / 4);
        return k.Root;
    }

    // ---- Roof trims (local: the eave line along X at y = 0, the outside toward +Z) ---------------------------

    /// <summary>The board along one exposed side of a roofed cell.</summary>
    public static SNode Eave(string look)
    {
        var k = Kit(look);
        if (k.Aliens)
        {
            k.Box(1.0f, 0.05f, 0.06f, "wood", 0, -0.05f, 0.03f);
            k.Box(1.0f, 0.012f, 0.006f, "rune", 0, -0.035f, 0.063f);
        }
        else if (k.Kaijin)
        {
            k.Box(1.0f, 0.05f, 0.12f, "darkwood", 0, -0.05f, 0.05f);
            k.Box(1.0f, 0.016f, 0.02f, "brass", 0, -0.058f, 0.11f);
        }
        else
        {
            k.Box(1.0f, 0.07f, 0.05f, "darkwood", 0, -0.07f, 0.03f);
            for (int i = 0; i < 3; i++) k.Box(0.03f, 0.03f, 0.012f, "brass", -0.33f + i * 0.33f, -0.05f, 0.058f);
        }
        return k.Root;
    }

    /// <summary>The ornament at an outer corner of a roof (the outside toward +X +Z).</summary>
    public static SNode Corner(string look)
    {
        var k = Kit(look);
        if (k.Aliens)
        {
            k.Cyl(0.04f, 0.05f, 0.06f, "darkmetal", 0.02f, -0.04f, 0.02f, 10);
            k.Sph(0.03f, "aether", 0.02f, 0.05f, 0.02f, 8, 6);
        }
        else if (k.Kaijin)
        {
            // An upturned horn off the eave's corner, a bronze bead at its tip.
            var g = k.Grp(0, -0.03f, 0, Mathf.Pi / 4);
            k.Into(g, () =>
            {
                StationKit.Turn(k.Box(0.06f, 0.045f, 0.3f, "darkwood", 0, 0, 0.12f), -0.45f);
                k.Sph(0.025f, "brass", 0, 0.12f, 0.27f, 8, 6);
            });
        }
        else
        {
            k.Box(0.12f, 0.12f, 0.12f, "darkstone", 0.03f, -0.1f, 0.03f);
            k.Octa(0.035f, "rune", 0.03f, 0.07f, 0.03f);
        }
        return k.Root;
    }

    /// <summary>The finial on a roof's peak (y = 0 on the roof).</summary>
    public static SNode Finial(string look)
    {
        var k = Kit(look);
        if (k.Aliens)
        {
            k.Cyl(0.05f, 0.07f, 0.05f, "darkmetal", 0, -0.02f, 0, 12);
            k.Cyl(0.012f, 0.012f, 0.34f, "metal", 0, 0.03f, 0, 6);
            StationKit.Turn(k.Tor(0.07f, 0.008f, "wood", 0, 0.24f, 0, Mathf.Tau, 16), Mathf.Pi / 2);
            k.Sph(0.03f, "aether", 0, 0.39f, 0, 8, 6);
        }
        else if (k.Kaijin)
        {
            k.Slab("pent", 0.16f, 0.16f, 0.06f, "darkstone", 0, -0.02f, 0);
            foreach (int s in new[] { -1, 1 }) StationKit.Turn(k.Box(0.05f, 0.18f, 0.08f, "darkstone", s * 0.05f, 0.03f, 0), 0, 0, -s * 0.35f);
            k.Sph(0.045f, "pearl", 0, 0.22f, 0, 10, 7);
        }
        else
        {
            k.Slab("oct", 0.18f, 0.18f, 0.06f, "darkstone", 0, -0.02f, 0, 0.01f);
            k.Cyl(0.02f, 0.06f, 0.2f, "stone", 0, 0.04f, 0, 8);
            k.Octa(0.05f, "rune", 0, 0.32f, 0);
        }
        return k.Root;
    }
}
