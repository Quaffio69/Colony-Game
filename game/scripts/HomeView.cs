using System.Collections.Generic;
using Colony.Core;
using Colony.Core.Agents;
using Colony.Core.Civs;
using Colony.Core.Items;
using Godot;
using static ColonyGame.MeshKit;

namespace ColonyGame;

/// <summary>
/// Draws homes' arranged fixtures (<see cref="Home.Layout"/>): a stand-in model per role and tier, tinted by the item
/// (a straw pallet, a framed bed, a canopy bed; a stool or a chair; a plank table or a fine one; wall lanterns, standing
/// lamps and candles that glow; rugs, tapestries, paintings, statues), instanced per role/item and sliced by the view level; and the halls' hamlets of folk houses (<see cref="HallLayout"/>) in each race's style.
/// Models face +Z (the piece's front, away from its wall); a bed reaches from its head cell over its foot cell.
/// </summary>
public partial class HomeView : Node3D
{
    private ColonySim _sim = null!;
    private WorldView _world = null!;
    private Shader _shader = null!;
    private readonly List<ShaderMaterial> _materials = new();
    private readonly Dictionary<(FixtureRole, int Item, int Tier, int Race), MultiMeshInstance3D> _sets = new();
    private readonly Dictionary<(FixtureRole, int, int, int), List<Transform3D>> _scratch = new();
    private int _drawnVersion = -1, _drawnLevel = int.MinValue;
    private long _drawnHalls = -1;
    private long _drawnRaces = -1;
    /// <summary>Per race (dwarves: wood, linen, brass, candlelight; aliens: composite, graphite, orange trim, cool light).</summary>
    private Material[][] _palettes = null!;
    private Material _wood = null!, _darkWood = null!, _cloth = null!, _metal = null!, _brass = null!, _stone = null!, _flame = null!, _paper = null!;

    public void Initialize(ColonySim sim, WorldView world)
    {
        _sim = sim;
        _world = world;
        _shader = GD.Load<Shader>("res://shaders/flora.gdshader");
        Material[] Pal(bool alien) =>
        [
            Mat(alien ? new Color(0.84f, 0.87f, 0.9f) : new Color(0.58f, 0.42f, 0.27f)),   // wood: composite panels
            Mat(alien ? new Color(0.26f, 0.29f, 0.34f) : new Color(0.33f, 0.2f, 0.13f)),   // dark wood: graphite
            Mat(alien ? new Color(0.8f, 0.86f, 0.92f) : new Color(0.9f, 0.87f, 0.78f)),    // cloth: padding
            Mat(alien ? new Color(0.66f, 0.7f, 0.76f) : new Color(0.55f, 0.57f, 0.6f)),    // metal
            Mat(alien ? new Color(0.93f, 0.56f, 0.22f) : new Color(0.85f, 0.66f, 0.3f)),   // brass: orange trim
            Mat(alien ? new Color(0.64f, 0.67f, 0.71f) : new Color(0.72f, 0.72f, 0.74f)),  // stone
            Mat(alien ? new Color(0.92f, 0.95f, 0.97f) : new Color(0.95f, 0.92f, 0.85f)),  // paper
            Mat(alien ? new Color(0.6f, 0.92f, 1f) : new Color(1f, 0.78f, 0.4f), 1.6f),     // flame: cool light
        ];
        Material[] Kaijin() =>
        [
            Mat(new Color(0.72f, 0.22f, 0.16f)),        // wood: vermilion lacquer
            Mat(new Color(0.16f, 0.12f, 0.12f)),        // dark wood: ebony
            Mat(new Color(0.9f, 0.86f, 0.76f)),         // cloth: undyed silk
            Mat(new Color(0.42f, 0.62f, 0.55f)),        // metal: verdigris bronze
            Mat(new Color(0.88f, 0.7f, 0.32f)),         // brass: gold leaf
            Mat(new Color(0.74f, 0.76f, 0.72f)),        // stone: pale sea-stone
            Mat(new Color(0.95f, 0.93f, 0.86f)),        // paper: rice paper
            Mat(new Color(0.45f, 0.95f, 0.85f), 1.6f),  // flame: deep-sea lantern
        ];
        _palettes = [Pal(false), Pal(true), Kaijin()]; // one per look, in RaceLooks.Ids order
        UsePalette(0);
    }

    private void UsePalette(int race)
    {
        var p = _palettes[race];
        (_wood, _darkWood, _cloth, _metal, _brass, _stone, _paper, _flame) = (p[0], p[1], p[2], p[3], p[4], p[5], p[6], p[7]);
    }

    private ShaderMaterial Mat(Color albedo, float emission = 0f)
    {
        var m = new ShaderMaterial { Shader = _shader };
        m.SetShaderParameter("albedo", albedo);
        m.SetShaderParameter("tint_mix", 0.0f);
        m.SetShaderParameter("emission", emission);
        _materials.Add(m);
        return m;
    }

    public override void _Process(double delta)
    {
        if (_sim == null) return;
        int level = _world.ViewLevel;
        if (level != _drawnLevel)
        {
            _drawnLevel = level;
            foreach (var m in _materials) m.SetShaderParameter("cut_height", (float)(level + 1));
        }
        long halls = HallFurnishing.Signature(_sim);
        long races = RaceLooks.Signature(_sim);
        if (_sim.Rooms.Version != _civRoomsVersion) { _civRoomsVersion = _sim.Rooms.Version; _civSignature = CivSignature(); }
        halls += _civSignature * 104723L + Veil.Revision(_sim.World) * 7_368_787L; // an island found: what stands on it shows
        halls += _sim.Hospitals.Version * 15_485_863L; // hospital beds set up or taken away
        halls += _sim.Courts.Version * 32_452_843L; // court furnishing set up or dropped
        if (_sim.Housing.Version == _drawnVersion && halls == _drawnHalls && races == _drawnRaces) return;
        _drawnRaces = races;
        _drawnVersion = _sim.Housing.Version;
        _drawnHalls = halls;
        foreach (var list in _scratch.Values) list.Clear();
        void Add(Placement p, int race)
        {
            var key = (p.Role, (int)p.Item.Index, p.Tier, race);
            if (!_scratch.TryGetValue(key, out var list)) _scratch[key] = list = new List<Transform3D>();
            list.Add(Place(p));
        }
        foreach (var home in _sim.Housing.All)
            foreach (var p in home.Layout) Add(p, RaceLooks.OfFaction(_sim, 0)); // _sim.Housing: the first colony's homes
        DrawHamlets(); // halls: the folk's houses and yards (HallLayout)
        foreach (var bed in _sim.Hospitals.Beds) // hospital beds (Hospitals): a bed fixture, its head against the wall
            if (_sim.Hospitals.Of(bed.Room) is { } hospital)
                Add(new Placement(FixtureRole.Bed, bed.Item, bed.Tier, bed.Head, bed.Facing, 0, 0, 0), RaceLooks.OfFaction(_sim, hospital.Faction));
        foreach (var piece in _sim.Courts.Pieces) // court furnishing (Courts): the throne, its table, rugs, hangings, lamps
            if (_sim.Rooms.ById(piece.Room) is { } court)
                Add(piece.Placement, RaceLooks.OfFaction(_sim, court.Faction));
        foreach (var room in _sim.Rooms.All) // the civilizations' buildings, furnished by kind (CivFurnishing)
            if (_civLayouts.TryGetValue(room.Id, out var civ) && !Veil.Hides(_sim.World, room))
                foreach (var p in civ.Layout) Add(p, RaceLooks.OfFaction(_sim, room.Faction));
        foreach (var (key, list) in _scratch)
        {
            if (!_sets.TryGetValue(key, out var mmi))
            {
                mmi = new MultiMeshInstance3D
                {
                    Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = Model(key.Item1, new ItemType((ushort)key.Item2), key.Item3, key.Item4) },
                };
                AddChild(mmi);
                _sets[key] = mmi;
            }
            var mm = mmi.Multimesh;
            mm.InstanceCount = list.Count;
            for (int i = 0; i < list.Count; i++)
            {
                mm.SetInstanceTransform(i, list[i]);
                mm.SetInstanceCustomData(i, new Color(1, 1, 1));
            }
        }
    }

    // ---- The civilizations' buildings (CivFurnishing) -----------------------------------------------------------

    private int _civRoomsVersion = -1;
    private long _civSignature;
    /// <summary>Per civilization room: what it was laid out from (cells, parts, rank, first cell) and its pieces.</summary>
    private readonly Dictionary<int, (long Key, List<Placement> Layout)> _civLayouts = new();

    /// <summary>Lays out afresh each civilization room that changed (its cells, parts or rank) and drops the gone;
    /// returns a signature that changes whenever any layout did.</summary>
    private long CivSignature()
    {
        long sig = 0;
        var live = new HashSet<int>();
        foreach (var room in _sim.Rooms.All)
        {
            if (_sim.Civs.OfFaction(room.Faction) is null || room.Cells.Count == 0) continue;
            var first = System.Linq.Enumerable.First(room.Cells);
            long key = ((room.Cells.Count * 397L + room.Parts.Count) * 31 + room.MonumentRank) * 1000003L + first.X * 7919L + first.Y * 131L + first.Z;
            live.Add(room.Id);
            if (!_civLayouts.TryGetValue(room.Id, out var had) || had.Key != key)
                _civLayouts[room.Id] = (key, CivFurnishing.Arrange(room, _sim.World, c => _sim.Rooms.PartAt(c) != null || _sim.Rooms.IsPartBlocked?.Invoke(c) == true, c => _sim.Rooms.RoomAt(c) is { } r && r != room));
            sig = sig * 1000003L + key + room.Id;
        }
        foreach (int id in System.Linq.Enumerable.ToList(_civLayouts.Keys))
            if (!live.Contains(id)) _civLayouts.Remove(id);
        return sig;
    }

    private static readonly float[] Angle =[Mathf.Pi / 2, -Mathf.Pi / 2, 0, Mathf.Pi];

    private static Transform3D Place(Placement p) =>
        new(new Basis(Vector3.Up, Angle[p.Facing]), new Vector3(p.Cell.X + 0.5f + p.X, p.Cell.Z + p.Height, p.Cell.Y + 0.5f + p.Y));

    // ---- Halls: the folk's hamlets (HallLayout) ------------------------------------------------------------------

    private readonly Dictionary<(HamletKind, int Race, int Tier, int Stories, int Variant), MultiMeshInstance3D> _hamletSets = new();
    private readonly Dictionary<(HamletKind, int, int, int, int), List<Transform3D>> _hamletScratch = new();

    /// <summary>Every hall's houses, roads and yards, instanced per kind, race, tier, height and variant; each turned and
    /// set off in its cell as the layout says (a long house centred on its two cells).</summary>
    private void DrawHamlets()
    {
        foreach (var list in _hamletScratch.Values) list.Clear();
        foreach (var f in _sim.Factions)
            foreach (var d in f.Folk.Districts)
                if (!Veil.Hides(_sim.World, d.Room)) // on an unvisited island: cloud
                foreach (var p in HallFurnishing.Of(_sim, d))
                {
                    int race = RaceLooks.Of(f.Race);
                    var key = (p.Kind, race, System.Math.Clamp(d.Tier, 0, 3), p.Kind is HamletKind.House or HamletKind.LongHouse ? p.Stories : 1, p.Variant);
                    if (!_hamletScratch.TryGetValue(key, out var list)) _hamletScratch[key] = list = new List<Transform3D>();
                    var at = new Vector3(p.Cell.X + 0.5f + p.X, p.Cell.Z, p.Cell.Y + 0.5f + p.Y);
                    if (p.Kind == HamletKind.LongHouse)
                    {
                        var second = HallLayout.Second(p);
                        at += new Vector3((second.X - p.Cell.X) * 0.5f, 0, (second.Y - p.Cell.Y) * 0.5f);
                    }
                    list.Add(new Transform3D(new Basis(Vector3.Up, Angle[p.Facing] + p.Yaw), at));
                }
        // Markets: rows of stalls round their crates, paved aisles between, lamps (MarketLayout); not the civilizations'
        // (their buildings are furnished by kind).
        foreach (var room in _sim.Rooms.All)
        {
            if (!room.Type.IsMarket || _sim.Civs.OfFaction(room.Faction) != null || Veil.Hides(_sim.World, room)) continue;
            int race = RaceLooks.OfFaction(_sim, room.Faction);
            foreach (var p in HallFurnishing.Market(_sim, room))
            {
                var key = (p.Kind, race, 2, 1, p.Variant);
                if (!_hamletScratch.TryGetValue(key, out var list)) _hamletScratch[key] = list = new List<Transform3D>();
                list.Add(new Transform3D(new Basis(Vector3.Up, Angle[p.Facing] + p.Yaw), new Vector3(p.Cell.X + 0.5f + p.X, p.Cell.Z, p.Cell.Y + 0.5f + p.Y)));
            }
        }
        foreach (var (key, mmi) in _hamletSets)
            if (!_hamletScratch.TryGetValue(key, out var l) || l.Count == 0) mmi.Multimesh.InstanceCount = 0;
        foreach (var (key, list) in _hamletScratch)
        {
            if (list.Count == 0) continue;
            if (!_hamletSets.TryGetValue(key, out var mmi))
            {
                mmi = new MultiMeshInstance3D
                {
                    Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = HamletModel(key.Item1, key.Item2, key.Item3, key.Item4, key.Item5) },
                };
                AddChild(mmi);
                _hamletSets[key] = mmi;
            }
            var mm = mmi.Multimesh;
            mm.InstanceCount = list.Count;
            for (int i = 0; i < list.Count; i++)
            {
                mm.SetInstanceTransform(i, list[i]);
                mm.SetInstanceCustomData(i, new Color(1, 1, 1));
            }
        }
    }

    private readonly Dictionary<uint, ShaderMaterial> _tints = new();

    /// <summary>A material of a colour (shared per colour and glow).</summary>
    private ShaderMaterial Tint(Color c, float glow = 0)
    {
        uint key = (uint)(c.R8 << 24 | c.G8 << 16 | c.B8 << 8) | (uint)System.Math.Min(255, glow * 60);
        if (!_tints.TryGetValue(key, out var m)) _tints[key] = m = Mat(c, glow);
        return m;
    }

    /// <summary>
    /// One hamlet piece, centred on the origin, front (the door) toward +Z; a house fits its cell (a long house its two,
    /// along X). Homunculi build timber-and-stone cottages: a stone ground floor with a round door and a lantern by it
    /// (Artisans up), jettied plaster-and-beam stories above, lit windows, a gabled roof (thatch for Commoners, red tile
    /// for Artisans, slate for Burghers, slate with gilt for Luminaries) and a chimney. Pips stack round pods (a long house:
    /// two, joined) in pastel composite with orange trim between the stories, porthole windows glowing cool, a dome and
    /// an antenna on top (a glass dome for Luminaries). A story is 0.3 tall: a folk's height is 0.45.
    /// </summary>
    /// <summary>
    /// A kaijin house: a little pagoda. A pale sea-stone plinth, then a story of rice-paper walls between vermilion posts
    /// (lit with the cold glow of deep-sea lanterns) under a wide flared roof, the next story set in under it; reed thatch
    /// for the poorest, green glaze, then dark tile, with a gilt finial and a pearl on top for the Moonlit.
    /// </summary>
    private void KaijinHouse(Parts p, float w, float d, float sh, int tier, int stories, int variant)
    {
        var stone = Tint(new Color(0.74f, 0.76f, 0.72f).Darkened(0.06f * variant));
        var paper = Tint(new Color(0.95f, 0.92f, 0.84f));
        var post = Tint(new Color(0.72f, 0.22f, 0.16f));
        var lamp = Tint(new Color(0.45f, 0.95f, 0.85f), 1.6f);
        Color roofColour = tier switch
        {
            0 => new Color(0.66f, 0.58f, 0.36f),                // reed thatch
            1 => new Color(0.25f, 0.48f, 0.38f),                // green glaze
            _ => new Color(0.16f, 0.22f, 0.26f),                // dark tile
        };
        var roof = Tint(roofColour.Lightened(0.05f * variant));
        p.Add(Box(w + 0.08f, 0.07f, d + 0.08f), 0, 0.035f, 0, stone);
        float y = 0.07f, stretch = w / d;
        for (int s = 0; s < stories; s++)
        {
            float shrink = 1f - 0.12f * s, ww = (w - 0.08f) * shrink, dd = (d - 0.08f) * shrink;
            p.Add(Box(ww, sh * 0.82f, dd), 0, y + sh * 0.41f, 0, paper);
            foreach (var (x, z) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) })
                p.Add(Box(0.045f, sh * 0.82f, 0.045f), x * ww / 2, y + sh * 0.41f, z * dd / 2, post);
            // A lit lattice strip along the front and both sides.
            float wy = y + sh * 0.45f;
            p.Add(Box(ww * 0.6f, 0.08f, 0.02f), 0, wy, dd / 2 + 0.01f, lamp);
            p.Add(Box(0.02f, 0.08f, dd * 0.5f), ww / 2 + 0.01f, wy, 0, lamp);
            p.Add(Box(0.02f, 0.08f, dd * 0.5f), -ww / 2 - 0.01f, wy, 0, lamp);
            if (s == 0) p.Add(Box(0.18f, sh * 0.6f, 0.02f), 0, y + sh * 0.3f, dd / 2 + 0.012f, Tint(new Color(0.16f, 0.12f, 0.12f))); // the sliding door
            // The flared roof: a squat four-sided cone, wider than the walls, its faces square to them.
            float eave = (d + 0.24f) * shrink * 0.7071f;
            p.Add(Cone(eave, eave * 0.35f, sh * 0.32f, 4), Shaped(0, y + sh * 0.82f + sh * 0.16f, 0, new Vector3(stretch, 1, 1), 0, Mathf.Pi / 4), roof);
            y += sh;
        }
        float top = y - sh * 0.02f;
        p.Add(Cone(0.05f, 0.012f, 0.16f, 6), 0, top + 0.08f, 0, tier >= 2 ? Tint(new Color(0.9f, 0.72f, 0.3f), 0.3f) : roof);
        if (tier >= 3) p.Add(Ball(0.04f), 0, top + 0.19f, 0, Tint(new Color(0.94f, 0.93f, 1f), 1.2f));
    }

    /// <summary>
    /// A market stall round its crate (which stands in the middle, drawn by the rooms): posts at the corners, a counter along
    /// the front (+Z, toward the aisle) and a roof, in the race's style. Homunculi: timber posts, a plank counter and a
    /// striped canvas awning sloping down to the front with a scalloped valance and a lantern. Pips: white composite pylons,
    /// a rounded counter lit along its edge, a shell canopy in a bright colour. Kaijin: vermilion posts, a pale sea-stone
    /// counter and a little flared roof with a paper lantern. <paramref name="variant"/> (0-2) picks the colours.
    /// </summary>
    private void MarketStall(Parts p, int race, int variant)
    {
        float fx = 0.42f, fz = 0.41f;
        if (race == RaceLooks.Aliens)
        {
            var hull = Tint(new Color(0.88f, 0.91f, 0.94f));
            Color[] shell = [new(0.93f, 0.56f, 0.22f), new(0.45f, 0.78f, 0.9f), new(0.78f, 0.5f, 0.86f)];
            foreach (float x in new[] { -fx, fx })
                foreach (float z in new[] { -fz, fz }) p.Add(Cyl(0.03f, 0.9f, 6), x, 0.45f, z, hull);
            p.Add(Box(0.86f, 0.06f, 0.16f), 0, 0.36f, 0.36f, hull);
            p.Add(Box(0.86f, 0.02f, 0.02f), 0, 0.39f, 0.45f, Tint(new Color(0.55f, 0.92f, 1f), 1.4f)); // its lit edge
            p.Add(Box(0.8f, 0.3f, 0.03f), 0, 0.17f, 0.43f, hull);
            p.Add(Ball(0.47f, 0.24f, 14), Shaped(0, 0.95f, 0.04f, new Vector3(1f, 1f, 1.05f)), Tint(shell[variant]));
            p.Add(Cyl(0.4f, 0.02f, 14), 0, 0.88f, 0.04f, Tint(new Color(0.55f, 0.92f, 1f), 0.9f)); // a glow under the rim
            return;
        }
        if (race == RaceLooks.Kaijin)
        {
            var post = Tint(new Color(0.78f, 0.2f, 0.16f));
            Color[] roof = [new(0.2f, 0.52f, 0.5f), new(0.24f, 0.4f, 0.6f), new(0.32f, 0.5f, 0.34f)];
            foreach (float x in new[] { -fx, fx })
                foreach (float z in new[] { -fz, fz }) p.Add(Box(0.05f, 0.82f, 0.05f), x, 0.41f, z, post);
            p.Add(Box(0.86f, 0.07f, 0.17f), 0, 0.35f, 0.36f, Tint(new Color(0.86f, 0.84f, 0.78f)));
            p.Add(Box(0.8f, 0.3f, 0.04f), 0, 0.16f, 0.43f, Tint(new Color(0.78f, 0.76f, 0.7f)));
            p.Add(Cone(0.6f, 0.12f, 0.26f, 4), Shaped(0, 0.95f, 0, Vector3.One, 0, Mathf.Pi / 4), Tint(roof[variant]));
            p.Add(Box(0.3f, 0.06f, 0.3f), 0, 1.04f, 0, Tint(roof[variant].Darkened(0.2f)));
            p.Add(Cyl(0.05f, 0.1f, 8), fx, 0.66f, fz + 0.06f, Tint(new Color(1f, 0.45f, 0.3f), 1.3f)); // a paper lantern
            return;
        }
        // Homunculi: timber and striped canvas.
        Color[] stripe = [new(0.74f, 0.2f, 0.16f), new(0.24f, 0.46f, 0.26f), new(0.22f, 0.36f, 0.62f)];
        var cream = Tint(new Color(0.9f, 0.86f, 0.74f));
        var colour = Tint(stripe[variant]);
        p.Add(Box(0.05f, 0.82f, 0.05f), -fx, 0.41f, fz, _darkWood);
        p.Add(Box(0.05f, 0.82f, 0.05f), fx, 0.41f, fz, _darkWood);
        p.Add(Box(0.05f, 0.98f, 0.05f), -fx, 0.49f, -fz, _darkWood);
        p.Add(Box(0.05f, 0.98f, 0.05f), fx, 0.49f, -fz, _darkWood);
        p.Add(Box(0.9f, 0.05f, 0.17f), 0, 0.36f, 0.36f, _wood);                // the counter's top
        p.Add(Box(0.86f, 0.31f, 0.03f), 0, 0.17f, 0.44f, _darkWood);           // its front board
        const int stripes = 6;
        float slope = 0.16f;
        for (int i = 0; i < stripes; i++)
        {
            float x = -0.45f + (i + 0.5f) * 0.9f / stripes;
            p.Add(Box(0.9f / stripes + 0.002f, 0.024f, 1.06f), Shaped(x, 0.9f, 0.05f, Vector3.One, slope), i % 2 == 0 ? colour : cream);
        }
        for (int i = 0; i < stripes; i++) // a scalloped valance along the front edge
        {
            float x = -0.45f + (i + 0.5f) * 0.9f / stripes;
            p.Add(Ball(0.075f, 0.09f, 8), Shaped(x, 0.8f, 0.58f, new Vector3(1f, 1f, 0.35f)), i % 2 == 0 ? colour : cream);
        }
        p.Add(Box(0.07f, 0.09f, 0.07f), fx, 0.66f, fz + 0.07f, Tint(new Color(1f, 0.76f, 0.4f), 1.7f)); // a lantern on the post
    }

    private Mesh HamletModel(HamletKind kind, int race, int tier, int stories, int variant)
    {
        UsePalette(race);
        var p = new Parts();
        bool pip = race == RaceLooks.Aliens;
        var glowWarm = Tint(new Color(1f, 0.76f, 0.4f), 1.7f);
        var glowCool = Tint(new Color(0.55f, 0.92f, 1f), 1.7f);
        var glow = pip ? glowCool : glowWarm;
        switch (kind)
        {
            case HamletKind.House:
            case HamletKind.LongHouse:
            {
                bool wide = kind == HamletKind.LongHouse;
                float w = wide ? 1.66f : 0.74f, d = 0.74f, sh = 0.3f;
                if (race == RaceLooks.Kaijin) KaijinHouse(p, w, d, sh, tier, stories, variant);
                else if (!pip)
                {
                    Color[] stoneTint = [new(0.6f, 0.56f, 0.5f), new(0.55f, 0.53f, 0.52f), new(0.62f, 0.52f, 0.44f)];
                    Color[] plasterTint = [new(0.92f, 0.86f, 0.72f), new(0.88f, 0.84f, 0.78f), new(0.9f, 0.8f, 0.66f)];
                    Color[] roofTint = tier switch
                    {
                        0 => [new(0.74f, 0.6f, 0.33f), new(0.7f, 0.56f, 0.3f), new(0.78f, 0.65f, 0.38f)],   // thatch
                        1 => [new(0.64f, 0.3f, 0.22f), new(0.58f, 0.27f, 0.2f), new(0.68f, 0.36f, 0.24f)],  // red tile
                        _ => [new(0.33f, 0.38f, 0.46f), new(0.3f, 0.34f, 0.42f), new(0.38f, 0.4f, 0.44f)],  // slate
                    };
                    var stone = Tint(stoneTint[variant]);
                    var plaster = Tint(plasterTint[(variant + stories) % 3]);
                    var beam = Tint(new Color(0.3f, 0.19f, 0.12f));
                    var roof = Tint(roofTint[(variant + stories) % 3]);
                    p.Add(Box(w + 0.06f, 0.05f, d + 0.06f), 0, 0.025f, 0, Tint(stoneTint[variant].Darkened(0.25f)));
                    float y = 0.05f;
                    for (int s = 0; s < stories; s++)
                    {
                        float j = s > 0 ? 0.05f : 0; // upper stories jut out a little
                        float ww = w + j, dd = d + j;
                        p.Add(Box(ww, sh, dd), 0, y + sh / 2, 0, s == 0 ? stone : plaster);
                        if (s > 0)
                        {
                            p.Add(Box(ww + 0.03f, 0.04f, dd + 0.03f), 0, y + 0.02f, 0, beam);
                            foreach (var (x, z) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) })
                                p.Add(Box(0.04f, sh, 0.04f), x * ww / 2, y + sh / 2, z * dd / 2, beam);
                            p.Add(Box(0.035f, sh * 0.9f, 0.02f), (variant - 1) * ww * 0.12f, y + sh / 2, dd / 2 + 0.005f, beam);
                        }
                        // Windows: on the front (two on a long house, and beside the door below), one each side.
                        float wy = y + sh * 0.55f, fz = dd / 2 + 0.012f;
                        var xs = wide ? new[] { -ww * 0.32f, ww * 0.32f } : s == 0 ? new[] { ww * 0.28f } : new[] { -ww * 0.22f, ww * 0.22f };
                        foreach (float x in xs) p.Add(Box(0.11f, 0.12f, 0.02f), x, wy, fz, glow);
                        p.Add(Box(0.02f, 0.12f, 0.11f), ww / 2 + 0.012f, wy, 0, glow);
                        p.Add(Box(0.02f, 0.12f, 0.11f), -ww / 2 - 0.012f, wy, 0, glow);
                        y += sh;
                    }
                    // A round-topped door (and a lantern beside it from Artisans up).
                    var door = Tint(new Color(0.36f, 0.22f, 0.12f));
                    float dx = wide ? 0 : -w * 0.15f;
                    p.Add(Box(0.17f, 0.15f, 0.03f), dx, 0.125f, d / 2 + 0.01f, door);
                    p.Add(Cyl(0.085f, 0.03f, 12), AlongZ(dx, 0.2f, d / 2 + 0.01f), door);
                    if (tier >= 1)
                    {
                        p.Add(Box(0.02f, 0.02f, 0.06f), dx + 0.15f, 0.26f, d / 2 + 0.03f, _metal);
                        p.Add(Box(0.05f, 0.07f, 0.05f), dx + 0.15f, 0.22f, d / 2 + 0.06f, glowWarm);
                    }
                    // A gabled roof (ridge along the front), and a chimney.
                    float span = d + 0.18f, a = span / 1.4142f, pitch = 0.6f;
                    p.Add(Box(w + 0.16f, a, a), Shaped(0, y, 0, new Vector3(1, pitch, 1), Mathf.Pi / 4), roof);
                    float rh = span / 2 * pitch;
                    if (tier >= 3) p.Add(Box(w + 0.18f, 0.03f, 0.03f), 0, y + rh, 0, Tint(new Color(0.9f, 0.72f, 0.3f), 0.3f)); // gilt ridge
                    p.Add(Box(0.11f, rh + 0.1f, 0.11f), w * (variant == 1 ? -0.3f : 0.3f), y + (rh + 0.1f) / 2, -d * 0.18f, stone);
                    if (tier >= 2 && stories > 1) p.Add(Box(0.3f, 0.08f, 0.06f), wide ? -w * 0.32f : 0, y - sh * 0.55f, d / 2 + 0.07f, Tint(new Color(0.75f, 0.25f, 0.3f))); // a flower box
                }
                else
                {
                    Color[] shell = [new(0.82f, 0.92f, 0.9f), new(0.86f, 0.84f, 0.94f), new(0.93f, 0.9f, 0.82f)];
                    var body = Tint(shell[variant]);
                    var trim = Tint(tier >= 3 ? new Color(0.95f, 0.78f, 0.35f) : new Color(0.93f, 0.56f, 0.22f), tier >= 3 ? 0.3f : 0);
                    var dark = Tint(new Color(0.24f, 0.27f, 0.32f));
                    float r = 0.36f;
                    foreach (float px in wide ? new[] { -0.44f, 0.44f } : new[] { 0f })
                    {
                        int tall = wide && px > 0 ? System.Math.Max(1, stories - 1) : stories; // a long house steps down
                        float y = 0.04f;
                        p.Add(Cyl(r + 0.04f, 0.04f, 18), px, 0.02f, 0, dark);
                        for (int s = 0; s < tall; s++)
                        {
                            float rr = r * (1f - 0.07f * s);
                            p.Add(Cyl(rr, sh, 18), px, y + sh / 2, 0, body);
                            p.Add(Ring(rr - 0.01f, rr + 0.03f, 18), px, y + sh, 0, trim);
                            float wy = y + sh * 0.55f;
                            p.Add(Cyl(0.055f, 0.02f, 10), AlongZ(px + (s == 0 ? rr * 0.5f : 0), wy, rr + 0.002f), glow);
                            p.Add(Cyl(0.055f, 0.02f, 10), AlongX(px + rr + 0.002f, wy, 0), glow);
                            p.Add(Cyl(0.055f, 0.02f, 10), AlongX(px - rr - 0.002f, wy, 0), glow);
                            y += sh;
                        }
                        float top = r * (1f - 0.07f * (tall - 1));
                        p.Add(Ball(top * 0.96f, top, 16), px, y, 0, tier >= 3 ? glowCool : body);
                        if (px <= 0)
                        {
                            p.Add(Cyl(0.01f, 0.24f, 5), px, y + top * 0.45f + 0.1f, 0, dark);
                            p.Add(Ball(0.035f), px, y + top * 0.45f + 0.23f, 0, Tint(Rgb(Colony.Core.Industry.Catalog.FolkTiers[tier].Color), 1.6f));
                        }
                    }
                    if (wide) p.Add(Box(0.4f, sh * 0.8f, 0.34f), 0, 0.04f + sh * 0.4f, 0, body); // the passage between
                    // A door with trim over it, and a lit sill for the well-to-do.
                    float ddx = wide ? 0 : -0.1f, dz = wide ? 0.18f : r;
                    p.Add(Box(0.16f, 0.22f, 0.04f), ddx, 0.04f + 0.11f, dz + 0.005f, dark);
                    p.Add(Box(0.2f, 0.025f, 0.05f), ddx, 0.04f + 0.23f, dz + 0.005f, trim);
                    if (tier >= 1) p.Add(Ball(0.03f), ddx + 0.14f, 0.24f, dz + 0.03f, glowCool); // a lamp by the door
                }
                break;
            }
            case HamletKind.Road:
                if (!pip)
                {
                    Color[] dirt = [new(0.5f, 0.42f, 0.32f), new(0.47f, 0.4f, 0.31f), new(0.53f, 0.45f, 0.34f)];
                    p.Add(Box(1.0f, 0.02f, 1.0f), 0, 0.01f, 0, Tint(tier >= 2 ? new Color(0.56f, 0.54f, 0.5f) : dirt[variant]));
                    var cob = Tint(tier >= 2 ? new Color(0.66f, 0.64f, 0.6f) : new Color(0.6f, 0.52f, 0.4f));
                    for (int i = 0; i < 5; i++)
                    {
                        float x = -0.32f + ((i * 37 + variant * 13) % 7) * 0.1f, z = -0.36f + ((i * 23 + variant * 7) % 8) * 0.1f;
                        p.Add(Box(0.14f, 0.025f, 0.1f), x, 0.02f, z, cob);
                    }
                }
                else
                {
                    p.Add(Box(1.0f, 0.02f, 1.0f), 0, 0.01f, 0, Tint(new Color(0.72f, 0.75f, 0.8f)));
                    p.Add(Box(0.9f, 0.022f, 0.04f), 0, 0.012f, variant == 1 ? 0.2f : -0.2f, Tint(new Color(0.55f, 0.92f, 1f), 0.6f)); // a guide line
                }
                break;
            case HamletKind.Crates:
                if (!pip)
                {
                    p.Add(Box(0.3f, 0.26f, 0.3f), -0.1f, 0.13f, 0, _wood);
                    p.Add(Box(0.24f, 0.22f, 0.24f), 0.16f, 0.11f, 0.08f, _darkWood);
                    p.Add(Box(0.22f, 0.2f, 0.22f), -0.08f, 0.36f, 0.02f, _wood);
                    p.Add(Box(0.32f, 0.03f, 0.04f), -0.1f, 0.2f, 0.15f, _metal);
                }
                else
                {
                    var hull = Tint(new Color(0.86f, 0.9f, 0.93f));
                    p.Add(Box(0.34f, 0.24f, 0.28f), -0.08f, 0.12f, 0, hull);
                    p.Add(Box(0.26f, 0.2f, 0.22f), 0.16f, 0.1f, 0.06f, Tint(new Color(0.93f, 0.56f, 0.22f)));
                    p.Add(Box(0.3f, 0.03f, 0.29f), -0.08f, 0.24f, 0, glowCool);
                }
                break;
            case HamletKind.Cart:
                if (!pip)
                {
                    p.Add(Box(0.56f, 0.16f, 0.34f), 0, 0.22f, 0, _wood);
                    foreach (float x in new[] { -0.16f, 0.16f })
                        foreach (float z in new[] { -0.19f, 0.19f }) p.Add(Cyl(0.11f, 0.03f, 10), AlongZ(x, 0.11f, z), _darkWood);
                    p.Add(Box(0.4f, 0.03f, 0.03f), 0.45f, 0.18f, 0, _darkWood);                 // the shafts
                    p.Add(Ball(0.09f, 0.1f, 8), -0.06f, 0.33f, 0, Tint(new Color(0.7f, 0.6f, 0.3f))); // a load of grain
                }
                else
                {
                    var hull = Tint(new Color(0.86f, 0.9f, 0.93f));
                    p.Add(Box(0.56f, 0.14f, 0.32f), 0, 0.2f, 0, hull);                             // a hover sled
                    p.Add(Box(0.5f, 0.03f, 0.28f), 0, 0.1f, 0, glowCool);
                    p.Add(Capsule(0.07f, 0.3f, 8), AlongX(0, 0.33f, 0), Tint(new Color(0.93f, 0.56f, 0.22f)));
                }
                break;
            case HamletKind.Well:
                if (!pip)
                {
                    var stone = Tint(new Color(0.6f, 0.58f, 0.55f));
                    p.Add(Cyl(0.3f, 0.26f, 14), 0, 0.13f, 0, stone);
                    p.Add(Cyl(0.23f, 0.02f, 14), 0, 0.25f, 0, Tint(new Color(0.2f, 0.35f, 0.5f)));
                    foreach (float x in new[] { -0.27f, 0.27f }) p.Add(Box(0.05f, 0.5f, 0.05f), x, 0.4f, 0, _wood);
                    p.Add(Box(0.7f, 0.04f, 0.4f), At(0, 0.68f, 0.1f, 0.5f), Tint(new Color(0.6f, 0.3f, 0.2f)));
                    p.Add(Box(0.7f, 0.04f, 0.4f), At(0, 0.68f, -0.1f, -0.5f), Tint(new Color(0.6f, 0.3f, 0.2f)));
                    p.Add(Cyl(0.03f, 0.56f, 6), AlongX(0, 0.55f, 0), _darkWood);
                }
                else
                {
                    p.Add(Cyl(0.24f, 0.4f, 16), 0, 0.2f, 0, Tint(new Color(0.86f, 0.9f, 0.93f)));
                    p.Add(Ring(0.22f, 0.27f, 16), 0, 0.4f, 0, glowCool);
                    p.Add(Cyl(0.04f, 0.3f, 6), 0, 0.55f, 0, Tint(new Color(0.24f, 0.27f, 0.32f)));
                    p.Add(Ball(0.08f), 0, 0.72f, 0, glowCool);
                }
                break;
            case HamletKind.Tree:
                if (!pip)
                {
                    Color[] leaf = [new(0.3f, 0.52f, 0.24f), new(0.36f, 0.56f, 0.22f), new(0.26f, 0.46f, 0.28f)];
                    p.Add(Cyl(0.06f, 0.5f, 7), 0, 0.25f, 0, _darkWood);
                    p.Add(Ball(0.32f, 0.5f, 10), 0, 0.62f, 0, Tint(leaf[variant]));
                    p.Add(Ball(0.22f, 0.32f, 8), 0.1f, 0.86f, 0.05f, Tint(leaf[variant].Lightened(0.12f)));
                    if (tier >= 2) p.Add(Ball(0.04f), 0.2f, 0.62f, 0.2f, Tint(new Color(0.85f, 0.25f, 0.2f)));
                }
                else
                {
                    Color[] cap = [new(0.6f, 0.36f, 0.85f), new(0.3f, 0.7f, 0.8f), new(0.85f, 0.4f, 0.6f)];
                    p.Add(Cyl(0.05f, 0.62f, 8), 0, 0.31f, 0, Tint(new Color(0.88f, 0.86f, 0.8f)));
                    p.Add(Ball(0.3f, 0.2f, 12), 0, 0.66f, 0, Tint(cap[variant], 0.35f));
                    foreach (var (x, z) in new[] { (0.14f, 0.1f), (-0.12f, 0.12f), (0.02f, -0.16f) })
                        p.Add(Ball(0.035f), x, 0.74f, z, glowCool);
                }
                break;
            case HamletKind.Barrels:
                if (!pip)
                {
                    foreach (var (x, z) in new[] { (-0.16f, -0.1f), (0.16f, -0.12f) })
                    {
                        p.Add(Cyl(0.13f, 0.3f, 10), x, 0.15f, z, _wood);
                        p.Add(Ring(0.12f, 0.14f, 10), x, 0.24f, z, _metal);
                    }
                    p.Add(Box(0.26f, 0.2f, 0.22f), 0, 0.1f, 0.2f, _darkWood);
                }
                else
                {
                    foreach (var (x, z) in new[] { (-0.15f, -0.1f), (0.15f, -0.08f), (0f, 0.18f) })
                    {
                        p.Add(Capsule(0.1f, 0.34f, 10), x, 0.17f, z, Tint(new Color(0.86f, 0.9f, 0.93f)));
                        p.Add(Ring(0.095f, 0.11f, 10), x, 0.2f, z, Tint(new Color(0.93f, 0.56f, 0.22f)));
                    }
                }
                break;
            case HamletKind.Garden:
                p.Add(Box(0.86f, 0.06f, 0.86f), 0, 0.03f, 0, Tint(pip ? new Color(0.25f, 0.24f, 0.3f) : new Color(0.36f, 0.25f, 0.16f)));
                for (int i = 0; i < 3; i++)
                    for (int j = 0; j < 3; j++)
                    {
                        float x = -0.27f + i * 0.27f, z = -0.27f + j * 0.27f;
                        if (pip) p.Add(Ball(0.05f, 0.12f, 6), x, 0.12f, z, (i + j + variant) % 2 == 0 ? glowCool : Tint(new Color(0.55f, 0.4f, 0.85f), 0.6f));
                        else p.Add(Ball(0.08f, 0.1f, 6), x, 0.1f, z, Tint((i + j + variant) % 3 == 0 ? new Color(0.85f, 0.7f, 0.25f) : new Color(0.35f, 0.6f, 0.25f)));
                    }
                break;
            case HamletKind.Lamp:
                if (!pip)
                {
                    p.Add(Cyl(0.025f, 0.7f, 6), 0, 0.35f, 0, _darkWood);
                    p.Add(Box(0.1f, 0.12f, 0.1f), 0, 0.74f, 0, glowWarm);
                    p.Add(Cone(0.08f, 0.01f, 0.06f, 4), 0, 0.83f, 0, _metal);
                }
                else
                {
                    p.Add(Cyl(0.02f, 0.72f, 6), 0, 0.36f, 0, Tint(new Color(0.86f, 0.9f, 0.93f)));
                    p.Add(Ball(0.065f), 0, 0.78f, 0, glowCool);
                }
                break;
            case HamletKind.Bench:
                var seat = pip ? Tint(new Color(0.86f, 0.9f, 0.93f)) : _wood;
                p.Add(Box(0.7f, 0.05f, 0.22f), 0, 0.2f, 0, seat);
                p.Add(Box(0.7f, 0.18f, 0.04f), 0, 0.32f, -0.1f, seat);
                foreach (float x in new[] { -0.28f, 0.28f }) p.Add(Box(0.05f, 0.2f, 0.18f), x, 0.1f, 0, pip ? Tint(new Color(0.93f, 0.56f, 0.22f)) : _darkWood);
                break;
            case HamletKind.Stall:
                MarketStall(p, race, variant);
                break;
            case HamletKind.Statue:
                p.Add(Box(0.4f, 0.24f, 0.4f), 0, 0.12f, 0, _stone);
                if (pip)
                {
                    p.Add(Cone(0.12f, 0.03f, 0.7f, 4), 0, 0.59f, 0, Tint(new Color(0.3f, 0.32f, 0.4f)));
                    p.Add(Ball(0.06f), 0, 0.98f, 0, glowCool);
                }
                else
                {
                    var bronze = Tint(new Color(0.72f, 0.5f, 0.26f), 0.1f);
                    p.Add(Ball(0.12f, 0.28f, 8), 0, 0.4f, 0, bronze);
                    p.Add(Ball(0.1f, 0.18f, 8), 0, 0.6f, 0, bronze);
                    p.Add(Cyl(0.015f, 0.3f, 5), At(0.12f, 0.62f, 0, 0, 0, -0.5f), bronze);
                }
                break;
        }
        return Compose(p);
    }

    // ---- Models (unit cell, floor at y = 0, front towards +Z, wall at z = -0.5) ----------------------------------

    private Mesh Model(FixtureRole role, ItemType item, int tier, int race)
    {
        UsePalette(race);
        var c = Mat(Rgb(item.Def.Color));
        var p = new Parts();
        var wood = tier >= 3 ? _darkWood : _wood;
        switch (role)
        {
            case FixtureRole.Bed:
                if (tier <= 1)
                {
                    MeshKit.Soft(p, 0.78f, 0.13f, 1.75f, 0.14f, 0, 0.065f, 0.5f, c);   // a straw pallet on the floor, plumped
                    p.Add(Ball(1f, 2f, 10), MeshKit.Shaped(0, 0.15f, -0.2f, new Vector3(0.22f, 0.06f, 0.12f)), _cloth); // a rolled pillow
                    p.Add(Capsule(0.045f, 0.74f, 8), MeshKit.AlongX(0, 0.14f, 0.55f), c); // the rug pulled up, rolled
                    break;
                }
                MeshKit.Soft(p, 0.88f, 0.14f, 1.86f, 0.09f, 0, 0.2f, 0.5f, wood);      // frame, its corners turned
                foreach (var (x, z) in new[] { (-0.38f, -0.38f), (0.38f, -0.38f), (-0.38f, 1.38f), (0.38f, 1.38f) })
                    p.Add(Cyl(0.045f, 0.2f, 8), x, 0.1f, z, wood);                      // turned legs
                // An arched headboard: a slab with a flattened disc over it, a knob on each post.
                p.Add(Box(0.8f, 0.36f, 0.07f), 0, 0.32f, -0.43f, wood);
                p.Add(Cyl(1f, 0.07f, 20), new Transform3D(new Basis(Vector3.Right, Mathf.Pi / 2).Scaled(new Vector3(0.4f, 0.24f, 1f)), new Vector3(0, 0.5f, -0.43f)), wood);
                foreach (float x in new[] { -0.42f, 0.42f })
                {
                    p.Add(Cyl(0.045f, 0.62f, 8), x, 0.31f, -0.43f, wood);
                    p.Add(Ball(0.06f, 0.12f, 8), x, 0.66f, -0.43f, tier >= 3 ? _brass : wood);
                }
                MeshKit.Soft(p, 0.8f, 0.13f, 1.72f, 0.12f, 0, 0.335f, 0.52f, _cloth);  // mattress, plump
                MeshKit.Soft(p, 0.84f, 0.05f, 1.08f, 0.1f, 0, 0.415f, 0.84f, c);       // blanket
                p.Add(Capsule(0.05f, 0.86f, 10), MeshKit.AlongX(0, 0.43f, 0.3f), c);   // its top turned down
                p.Add(Ball(1f, 2f, 12), MeshKit.Shaped(0, 0.45f, -0.18f, new Vector3(0.26f, 0.07f, 0.13f)), _cloth); // pillow
                if (tier >= 3)
                {
                    foreach (var (x, z) in new[] { (-0.42f, -0.42f), (0.42f, -0.42f), (-0.42f, 1.42f), (0.42f, 1.42f) })
                        p.Add(Cyl(0.035f, 0.92f, 8), x, 0.46f, z, wood); // under the ceiling: a level is one tile
                    MeshKit.Soft(p, 0.94f, 0.04f, 1.94f, 0.12f, 0, 0.93f, 0.5f, c);    // canopy
                    p.Add(Box(0.92f, 0.22f, 0.02f), 0, 0.8f, -0.45f, c);
                    foreach (float x in new[] { -0.3f, -0.1f, 0.1f, 0.3f })          // a scalloped valance along the foot
                        p.Add(Ball(1f, 2f, 8), MeshKit.Shaped(x, 0.88f, 1.46f, new Vector3(0.1f, 0.07f, 0.015f)), c);
                }
                break;
            case FixtureRole.Table:
                p.Add(Box(tier <= 1 ? 0.76f : 0.84f, 0.06f, tier <= 1 ? 0.76f : 0.84f), 0, 0.43f, 0, tier <= 1 ? _wood : c);
                foreach (var (x, z) in new[] { (-0.32f, -0.32f), (0.32f, -0.32f), (-0.32f, 0.32f), (0.32f, 0.32f) })
                    p.Add(Box(0.06f, 0.42f, 0.06f), x, 0.21f, z, wood);
                if (tier >= 3) p.Add(Box(0.86f, 0.02f, 0.86f), 0, 0.4f, 0, _brass); // gilt edge
                break;
            case FixtureRole.Chair:
                if (tier <= 1)
                {
                    p.Add(Cyl(0.15f, 0.05f, 8), 0, 0.3f, 0.12f, _wood);           // a stool by the table
                    foreach (var (x, z) in new[] { (-0.09f, 0.05f), (0.09f, 0.05f), (0f, 0.2f) })
                        p.Add(Cyl(0.025f, 0.3f, 5), x, 0.14f, z, _wood);
                    break;
                }
                p.Add(Box(0.34f, 0.05f, 0.34f), 0, 0.3f, 0.12f, c);
                p.Add(Box(0.34f, 0.4f, 0.05f), 0, 0.52f, -0.04f, wood);
                foreach (var (x, z) in new[] { (-0.14f, -0.02f), (0.14f, -0.02f), (-0.14f, 0.26f), (0.14f, 0.26f) })
                    p.Add(Box(0.04f, 0.3f, 0.04f), x, 0.15f, z, wood);
                break;
            case FixtureRole.Chest:
                p.Add(Box(0.7f, 0.34f, 0.42f), 0, 0.17f, -0.25f, tier <= 1 ? _wood : c);
                p.Add(Box(0.72f, 0.06f, 0.44f), 0, 0.37f, -0.25f, wood);
                p.Add(Box(0.08f, 0.1f, 0.02f), 0, 0.3f, -0.03f, _metal);
                break;
            case FixtureRole.Shelf:
                foreach (float x in new[] { -0.38f, 0.38f }) p.Add(Box(0.05f, 0.94f, 0.3f), x, 0.47f, -0.33f, wood);
                for (int i = 0; i < 4; i++) p.Add(Box(0.8f, 0.04f, 0.3f), 0, 0.05f + i * 0.29f, -0.33f, wood);
                for (int i = 0; i < 5; i++) p.Add(Box(0.07f, 0.22f, 0.2f), -0.25f + i * 0.09f, 0.45f, -0.35f, i % 2 == 0 ? c : _paper);
                break;
            case FixtureRole.Tableware:
                if (tier <= 1)
                {
                    p.Add(Cyl(0.08f, 0.045f, 8), 0, 0.022f, 0, c);                 // a wooden bowl
                    break;
                }
                p.Add(Cyl(0.1f, 0.015f, 12), 0, 0.008f, 0, c);                       // plate
                p.Add(tier >= 3 ? Cone(0.035f, 0.045f, 0.14f, 8) : Cyl(0.035f, 0.07f, 8), 0.1f, tier >= 3 ? 0.07f : 0.035f, -0.06f, c);
                break;
            case FixtureRole.TableLamp:
                p.Add(Cyl(0.04f, 0.02f, 8), 0, 0.01f, 0, _metal);
                p.Add(Cyl(0.015f, 0.12f, 6), 0, 0.08f, 0, c);
                p.Add(Ball(0.022f), 0, 0.16f, 0, _flame);
                break;
            case FixtureRole.WallLamp:
                p.Add(Box(0.04f, 0.04f, 0.16f), 0, 0, -0.42f, _metal);              // bracket
                p.Add(Cyl(0.06f, 0.14f, 8), 0, -0.04f, -0.34f, _flame);              // glowing glass
                p.Add(Cone(0.075f, 0.02f, 0.06f, 8), 0, 0.06f, -0.34f, c);
                break;
            case FixtureRole.FloorLamp:
                p.Add(Cyl(0.13f, 0.04f, 10), 0, 0.02f, 0, c);
                p.Add(Cyl(0.025f, 0.78f, 6), 0, 0.41f, 0, _brass);
                p.Add(Ball(0.1f), 0, 0.86f, 0, Mat(Rgb(item.Def.Color), 1.4f));
                break;
            case FixtureRole.Rug:
                p.Add(Box(0.95f, 0.012f, 1.35f), 0, 0.006f, 0, c);
                p.Add(Box(0.75f, 0.014f, 1.15f), 0, 0.008f, 0, tier >= 2 ? _brass : _cloth);
                p.Add(Box(0.6f, 0.016f, 1.0f), 0, 0.009f, 0, c);
                break;
            case FixtureRole.WallHanging:
                if (item.Def.Model == "frames")
                {
                    p.Add(Box(0.62f, 0.46f, 0.04f), 0, 0, -0.47f, _brass);           // a painting
                    p.Add(Box(0.52f, 0.36f, 0.02f), 0, 0, -0.445f, c);
                    break;
                }
                p.Add(Box(0.76f, 0.03f, 0.03f), 0, 0.42f, -0.47f, wood);            // a tapestry on its rod
                p.Add(Box(0.7f, 0.85f, 0.015f), 0, 0, -0.475f, c);
                break;
            case FixtureRole.Statue:
                p.Add(Box(0.42f, 0.32f, 0.42f), 0, 0.16f, 0, _stone);
                p.Add(Cyl(0.11f, 0.5f, 8), 0, 0.57f, 0, c);
                p.Add(Ball(0.1f), 0, 0.9f, 0, c);
                break;
        }
        return Compose(p);
    }
}
