using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;

namespace ColonyGame.Stations;

/// <summary>
/// One node of a station model (docs/design/station-redesign/HANDOFF.md Â§4): a local transform, at most one payload
/// (a primitive mesh with its material slots, a billboard, a particle emitter or a point light) and children. A node
/// flagged <see cref="Active"/> shows only while the machine is worked; one with a <see cref="SpinAxis"/> turns then.
/// The handoff's JSON parses into these, and <see cref="StationKit"/> authors the lanterns, crates and tool racks as these.
/// </summary>
public sealed class SNode
{
    public Vector3 Pos;
    public Quaternion Rot = Quaternion.Identity;
    public Vector3 Scale = Vector3.One;
    public List<SNode>? Children;
    public bool Active;
    /// <summary>-1 none, else 0 x, 1 y, 2 z (local).</summary>
    public int SpinAxis = -1;
    public float SpinSpeed;
    public MeshDesc? Mesh;
    /// <summary>A material slot per surface: one, or side/top/bottom for a log.</summary>
    public string[]? Mats;
    public SpriteDesc? Sprite;
    public EmitterDesc? Emitter;
    public LightDesc? Light;

    public Transform3D Local => new(new Basis(Rot) * Basis.FromScale(Scale), Pos);

    public SNode Add(SNode child)
    {
        (Children ??= new List<SNode>()).Add(child);
        return child;
    }
}

/// <summary>A primitive (three.js conventions, HANDOFF Â§4); <see cref="Key"/> caches its geometry.</summary>
public sealed class MeshDesc
{
    public string Type = "box";
    public string Key = "";
    public Vector3 Size;                 // box
    public float Rt, Rb, H, Ts, Tl = Mathf.Tau, R, Arc = Mathf.Tau, W, Bevel;
    public int Seg = 14, Ws = 14, Hs = 9, Rs = 6, TSeg = 24;
    public bool Open;
    public Vector2[]? Pts;               // lathe profile (radius, y)
    public Vector3[]? Path;              // tube
    public Vector2[]? Outline, Hole;     // slab (x, z)
}

public sealed class SpriteDesc
{
    public string Tex = "";
    public float W, H, Opacity = 1, Flicker;
    public Vector2 Anchor = new(0.5f, 0.5f);
    public bool Add, Cutout;
}

public sealed class EmitterDesc
{
    public string Tex = "";
    public int Count;
    public float Life, Spread, Drift, Gravity, Opacity;
    public Vector3 Vel;
    public Vector2 Size;
    public bool Add;
}

public sealed class LightDesc
{
    public Color Color;
    public float Energy, Range;
    /// <summary>Lit whether worked or not (lanterns); station lights are lit only while worked.</summary>
    public bool Always;
}

/// <summary>A material slot (HANDOFF Â§5): colour, detail texture, roughness, metal, glow, opacity.</summary>
public sealed record SlotSpec(Color Color, string? Texture, float Den, float Roughness, float Metallic, float Emission, float Opacity);

/// <summary>
/// The station redesign's data, embedded in the game assembly (data/stations, see ColonyGame.csproj): the model of
/// every station by race and size, the race palettes and the textures. Loaded lazily, one station file at a time.
/// </summary>
public static class StationData
{
    public const int Sizes = 5;
    private static Dictionary<string, string>? s_keyById;
    private static readonly Dictionary<string, Dictionary<string, SNode[]>> s_models = new();
    private static Dictionary<string, Dictionary<string, SlotSpec>>? s_raceSlots;
    private static Dictionary<string, SlotSpec>? s_shared;
    private static Dictionary<string, string>? s_spriteFiles;

    public static Stream? Open(string name) =>
        typeof(StationData).Assembly.GetManifestResourceStream("stations/" + name);

    public static byte[]? Bytes(string name)
    {
        using var s = Open(name);
        if (s == null) return null;
        using var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }

    private static JsonDocument Json(string name)
    {
        using var s = Open(name) ?? throw new FileNotFoundException($"station data '{name}' is not embedded");
        return JsonDocument.Parse(s);
    }

    /// <summary>Whether the redesign has a model for this station id (e.g. "kiln.kiln").</summary>
    public static bool Has(string stationId) => KeyById.ContainsKey(stationId);

    public static IReadOnlyDictionary<string, string> KeyById
    {
        get
        {
            if (s_keyById != null) return s_keyById;
            var map = new Dictionary<string, string>();
            using var doc = Json("stations.json");
            foreach (var e in doc.RootElement.EnumerateArray())
                map[e.GetProperty("id").GetString()!] = e.GetProperty("key").GetString()!;
            return s_keyById = map;
        }
    }

    /// <summary>The model of a station for a look ("dwarves", "aliens", "kaijin"; others draw as dwarves), size 1..5.</summary>
    public static SNode? Model(string stationId, string look, int size)
    {
        if (!KeyById.TryGetValue(stationId, out var key)) return null;
        if (!s_models.TryGetValue(key, out var byRace))
        {
            byRace = new Dictionary<string, SNode[]>();
            using var doc = Json($"models/{key}.json");
            foreach (var race in doc.RootElement.GetProperty("builds").EnumerateObject())
            {
                var sizes = new SNode[Sizes];
                foreach (var s in race.Value.EnumerateObject())
                    if (int.TryParse(s.Name, out int n) && n >= 1 && n <= Sizes) sizes[n - 1] = Node(s.Value);
                if (doc.RootElement.TryGetProperty("footprints", out var fps))
                    for (int i = 0; i < Sizes; i++)
                        if (sizes[i] != null && fps.TryGetProperty((i + 1).ToString(), out var fp))
                            Recentre(sizes[i], fp[0].GetSingle(), fp[1].GetSingle());
                byRace[race.Name] = sizes;
            }
            s_models[key] = byRace;
        }
        if (!byRace.TryGetValue(look, out var builds) && !byRace.TryGetValue("dwarves", out builds)) return null;
        return builds[Math.Clamp(size, 1, Sizes) - 1];
    }

    /// <summary>
    /// A few builds (the alembic's small sizes) set a prop (a cloud, a coral) past the footprint's edge, into the next tile; slide such a machine (the root's first part) back inside, along x and z, as far as it fits.
    /// </summary>
    private static void Recentre(SNode root, float w, float d)
    {
        if (root.Children is not { Count: > 0 }) return;
        var machine = root.Children[0];
        var lo = Vector3.One * float.MaxValue;
        var hi = Vector3.One * float.MinValue;
        void Walk(SNode n, Transform3D parent)
        {
            var t = parent * n.Local;
            if (n.Mesh != null)
                foreach (var p in Geo.For(n.Mesh).P)
                {
                    var q = t * p;
                    lo = lo.Min(q);
                    hi = hi.Max(q);
                }
            if (n.Sprite != null || n.Emitter != null)
            {
                lo = lo.Min(new Vector3(t.Origin.X, lo.Y, t.Origin.Z));
                hi = hi.Max(new Vector3(t.Origin.X, hi.Y, t.Origin.Z));
            }
            if (n.Children != null)
                foreach (var c in n.Children) Walk(c, t);
        }
        Walk(machine, root.Local);
        if (lo.X > hi.X) return;
        static float Shift(float lo, float hi, float half) =>
            hi - lo > 2 * half ? 0 : hi > half ? half - hi : lo < -half ? -half - lo : 0;
        machine.Pos += new Vector3(Shift(lo.X, hi.X, w / 2f), 0, Shift(lo.Z, hi.Z, d / 2f));
    }

    /// <summary>A slot for a look: the race's own, then the shared goods' (HANDOFF Â§5).</summary>
    public static SlotSpec Slot(string look, string slot)
    {
        LoadPalettes();
        var race = s_raceSlots!.TryGetValue(look, out var own) ? own : s_raceSlots["dwarves"];
        if (race.TryGetValue(slot, out var spec) || s_shared!.TryGetValue(slot, out spec)) return spec;
        if (slot == "fx_water") return new SlotSpec(Color.FromHtml("#cfefff"), "water", 1, 1, 0, 0, 0.8f);
        return s_shared.TryGetValue("fallback", out spec) ? spec : new SlotSpec(new Color(1, 0, 1), null, 1.3f, 1, 0, 0, 1);
    }

    /// <summary>Adds a slot of our own to a look's palette (the crates' input and output marks).</summary>
    public static void Define(string look, string slot, SlotSpec spec)
    {
        LoadPalettes();
        if (!s_raceSlots!.TryGetValue(look, out var slots)) s_raceSlots[look] = slots = new Dictionary<string, SlotSpec>();
        slots[slot] = spec;
    }

    /// <summary>The sprite PNG for a key ("glow#ff8a2a", "PlampD"), or null.</summary>
    public static string? SpriteFile(string key)
    {
        if (s_spriteFiles == null)
        {
            var map = new Dictionary<string, string>();
            using var doc = Json("sprite_index.json");
            foreach (var f in doc.RootElement.GetProperty("files").EnumerateObject()) map[f.Name] = f.Value.GetString()!;
            s_spriteFiles = map;
        }
        return s_spriteFiles.TryGetValue(key, out var file) ? file : null;
    }

    public static IEnumerable<KeyValuePair<string, string>> SpriteFiles
    {
        get
        {
            SpriteFile("");
            return s_spriteFiles!;
        }
    }

    private static void LoadPalettes()
    {
        if (s_raceSlots != null) return;
        using var doc = Json("palettes.json");
        var races = new Dictionary<string, Dictionary<string, SlotSpec>>();
        foreach (var race in doc.RootElement.GetProperty("races").EnumerateObject())
            races[race.Name] = Slots(race.Value.GetProperty("slots"));
        s_shared = Slots(doc.RootElement.GetProperty("shared_slots"));
        s_raceSlots = races;
    }

    private static Dictionary<string, SlotSpec> Slots(JsonElement e)
    {
        var map = new Dictionary<string, SlotSpec>();
        foreach (var s in e.EnumerateObject())
        {
            var v = s.Value;
            map[s.Name] = new SlotSpec(
                Color.FromHtml(v.GetProperty("c").GetString()!),
                v.TryGetProperty("t", out var t) ? t.GetString() : null,
                F(v, "den", 1.3f), F(v, "r", 1f), F(v, "m", 0f), F(v, "e", 0f), F(v, "o", 1f));
        }
        return map;
    }

    // ---- Parsing a node tree --------------------------------------------------------------------------------

    private static float F(JsonElement e, string name, float fallback) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetSingle() : fallback;

    private static Vector3 V3(JsonElement e) => new(e[0].GetSingle(), e[1].GetSingle(), e[2].GetSingle());

    private static Vector2[]? Pts2(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var a) || a.ValueKind != JsonValueKind.Array) return null;
        var pts = new Vector2[a.GetArrayLength()];
        int i = 0;
        foreach (var p in a.EnumerateArray()) pts[i++] = new Vector2(p[0].GetSingle(), p[1].GetSingle());
        return pts;
    }

    private static SNode Node(JsonElement e)
    {
        var n = new SNode();
        if (e.TryGetProperty("pos", out var pos)) n.Pos = V3(pos);
        if (e.TryGetProperty("rot", out var rot)) n.Rot = new Quaternion(rot[0].GetSingle(), rot[1].GetSingle(), rot[2].GetSingle(), rot[3].GetSingle()).Normalized();
        if (e.TryGetProperty("scale", out var sc)) n.Scale = V3(sc);
        if (e.TryGetProperty("active", out var act)) n.Active = act.ValueKind == JsonValueKind.True;
        if (e.TryGetProperty("spin", out var spin))
        {
            n.SpinAxis = spin.GetProperty("axis").GetString() switch { "x" => 0, "y" => 1, _ => 2 };
            n.SpinSpeed = F(spin, "speed", 1);
        }
        if (e.TryGetProperty("mesh", out var mesh))
        {
            n.Mesh = Mesh(mesh);
            var mat = e.GetProperty("mat");
            if (mat.ValueKind == JsonValueKind.Array)
            {
                n.Mats = new string[mat.GetArrayLength()];
                int i = 0;
                foreach (var m in mat.EnumerateArray()) n.Mats[i++] = m.GetString()!;
            }
            else n.Mats = [mat.GetString()!];
        }
        if (e.TryGetProperty("sprite", out var sp))
        {
            var anchor = sp.TryGetProperty("anchor", out var a) ? new Vector2(a[0].GetSingle(), a[1].GetSingle()) : new Vector2(0.5f, 0.5f);
            n.Sprite = new SpriteDesc
            {
                Tex = sp.GetProperty("tex").GetString()!, W = F(sp, "w", 0.2f), H = F(sp, "h", 0.2f), Opacity = F(sp, "opacity", 1),
                Flicker = F(sp, "flicker", 0), Anchor = anchor, Add = sp.TryGetProperty("blend", out var b) && b.GetString() == "add",
                Cutout = sp.TryGetProperty("cutout", out var c) && c.ValueKind == JsonValueKind.True,
            };
            n.Scale = Vector3.One; // three.js sprites are sized by their scale: the export repeats w and h there
        }
        if (e.TryGetProperty("emitter", out var em))
        {
            var size = em.GetProperty("size");
            n.Emitter = new EmitterDesc
            {
                Tex = em.GetProperty("tex").GetString()!, Count = em.GetProperty("count").GetInt32(), Life = F(em, "life", 1),
                Vel = V3(em.GetProperty("vel")), Spread = F(em, "spread", 0), Drift = F(em, "drift", 0), Gravity = F(em, "gravity", 0),
                Size = new Vector2(size[0].GetSingle(), size[1].GetSingle()), Opacity = F(em, "opacity", 1),
                Add = em.TryGetProperty("blend", out var b) && b.GetString() == "add",
            };
            n.Scale = Vector3.One;
        }
        if (e.TryGetProperty("light", out var li))
            n.Light = new LightDesc { Color = Color.FromHtml(li.GetProperty("color").GetString()!), Energy = F(li, "energy", 1), Range = F(li, "range", 2.5f) };
        if (e.TryGetProperty("children", out var kids))
        {
            n.Children = new List<SNode>(kids.GetArrayLength());
            foreach (var k in kids.EnumerateArray()) n.Children.Add(Node(k));
        }
        return n;
    }

    private static MeshDesc Mesh(JsonElement e)
    {
        var d = new MeshDesc { Type = e.GetProperty("type").GetString()!, Key = e.GetRawText() };
        switch (d.Type)
        {
            case "box": d.Size = V3(e.GetProperty("size")); break;
            case "cyl":
                (d.Rt, d.Rb, d.H) = (F(e, "rt", 0.1f), F(e, "rb", 0.1f), F(e, "h", 0.1f));
                d.Seg = (int)F(e, "seg", 14);
                d.Open = e.TryGetProperty("open", out var o) && o.ValueKind == JsonValueKind.True;
                (d.Ts, d.Tl) = (F(e, "ts", 0), F(e, "tl", Mathf.Tau));
                break;
            case "sphere":
                d.R = F(e, "r", 0.1f);
                (d.Ws, d.Hs) = ((int)F(e, "ws", 14), (int)F(e, "hs", 9));
                (d.Ts, d.Tl) = (F(e, "ts", 0), F(e, "tl", Mathf.Pi));
                break;
            case "torus":
                (d.R, d.Rt) = (F(e, "R", 0.2f), F(e, "r", 0.02f)); // Rt holds the tube radius
                (d.Rs, d.TSeg, d.Arc) = ((int)F(e, "rs", 6), (int)F(e, "ts", 24), F(e, "arc", Mathf.Tau));
                break;
            case "lathe":
                d.Pts = Pts2(e, "pts");
                d.Seg = (int)F(e, "seg", 16);
                break;
            case "tube":
            {
                var path = e.GetProperty("path");
                d.Path = new Vector3[path.GetArrayLength()];
                int i = 0;
                foreach (var p in path.EnumerateArray()) d.Path[i++] = V3(p);
                (d.Rt, d.Rs) = (F(e, "r", 0.01f), (int)F(e, "rs", 6));
                break;
            }
            case "slab":
                d.Outline = Pts2(e, "outline");
                d.Hole = Pts2(e, "hole");
                (d.H, d.Bevel) = (F(e, "h", 0.05f), F(e, "bevel", 0));
                break;
            case "dodeca" or "octa": d.R = F(e, "r", 0.05f); break;
            case "plane": (d.W, d.H) = (F(e, "w", 0.2f), F(e, "h", 0.2f)); break;
        }
        return d;
    }
}
