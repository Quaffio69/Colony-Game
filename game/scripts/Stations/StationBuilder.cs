using System;
using System.Collections.Generic;
using Godot;

namespace ColonyGame.Stations;

/// <summary>
/// Turns station node trees (<see cref="SNode"/>) into Godot geometry (HANDOFF §8), cheaply: every slot's colour,
/// detail texture, roughness, metal and glow ride on the vertices, so one shader draws all of a station's opaque parts
/// in one call and its glass and water in another, whatever the race or slot. Parts that spin while worked keep a mesh
/// of their own; parts shown only while worked are merged per spinner into one more. Billboards (painted props and fx)
/// and particle emitters are quads expanded and animated in the sprite shaders, one call per blend mode, all from one
/// atlas. A built <see cref="Proto"/> is shared by every placed copy.
/// </summary>
public static class StationBuilder
{
    // ---- Materials, the detail-texture array and the sprite atlas -----------------------------------------

    /// <summary>The detail textures (textures/materials), one layer each of <see cref="s_detail"/>.</summary>
    private static readonly string[] Layers =
        ["art", "bark", "brick", "brushed", "cloud", "concrete", "coral", "data", "grain", "lacquer", "noise", "panel", "rings",
         "sand", "scrolls", "spines", "stone", "tile", "verdigris", "water", "weave"];

    private static ShaderMaterial? s_opaque, s_clear, s_cut, s_mix, s_add;
    private static readonly Dictionary<string, Rect2> s_rects = new();
    private static readonly Dictionary<string, float> s_aspect = new();
    private static readonly HashSet<string> s_missing = new();

    /// <summary>Every station material: the views set <c>cut_height</c> on these when the view level changes.</summary>
    public static IEnumerable<ShaderMaterial> Materials
    {
        get
        {
            Ensure();
            return [s_opaque!, s_clear!, s_cut!, s_mix!, s_add!];
        }
    }

    private static void Ensure()
    {
        if (s_opaque != null) return;
        var images = new Godot.Collections.Array<Image>();
        foreach (var name in Layers)
        {
            var img = Png($"materials/{name}.png") ?? Image.CreateEmpty(128, 128, false, Image.Format.Rgba8);
            if (img.GetWidth() != 128 || img.GetHeight() != 128) img.Resize(128, 128, Image.Interpolation.Bilinear);
            img.GenerateMipmaps();
            images.Add(img);
        }
        s_detail = new Texture2DArray();
        s_detail.CreateFromImages(images);
        s_opaque = new ShaderMaterial();
        s_clear = new ShaderMaterial();
        Refresh();

        var atlas = BuildAtlas();
        s_cut = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/station_sprite_cut.gdshader") };
        s_mix = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/station_sprite_mix.gdshader") };
        s_add = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/station_sprite_add.gdshader") };
        foreach (var m in new[] { s_cut, s_mix, s_add }) m.SetShaderParameter("atlas", atlas);
    }

    private static Texture2DArray? s_detail;

    /// <summary>
    /// A copy of the station materials for another view (walls, floors, roof trims): the same shaders and detail
    /// textures, its own <c>cut_height</c> (each view slices at its own height) and glyph group.
    /// </summary>
    public sealed class MaterialSet
    {
        public required ShaderMaterial Opaque { get; init; }
        public required ShaderMaterial Clear { get; init; }
        public float ObjectId { get; init; }
        public IEnumerable<ShaderMaterial> All => [Opaque, Clear];
    }

    private static readonly Dictionary<string, MaterialSet> s_sets = new();

    /// <summary>The named set (made once, kept across scenes and refreshed with the rest), drawn in glyph group <paramref name="objectId"/>.</summary>
    public static MaterialSet Set(string name, float objectId)
    {
        Ensure();
        if (s_sets.TryGetValue(name, out var set)) return set;
        set = new MaterialSet { Opaque = new ShaderMaterial(), Clear = new ShaderMaterial(), ObjectId = objectId };
        s_sets[name] = set;
        RefreshSet(set);
        return set;
    }

    private static void RefreshSet(MaterialSet set)
    {
        foreach (var (m, path) in new[] { (set.Opaque, "res://shaders/station.gdshader"), (set.Clear, "res://shaders/station_clear.gdshader") })
        {
            m.Shader = GameLooks.Shader(path);
            m.SetShaderParameter("detail", s_detail);
            GameLooks.Styled(m);
            m.SetShaderParameter("object_id", set.ObjectId);
        }
    }

    /// <summary>
    /// For a new scene: the station materials take the Dwarf Render variants when its look is on (toon-lit, glyph group
    /// in roughness) or the plain ones, and register for the kit's lighting values. The materials themselves live on
    /// (built models keep them), so only their shaders change.
    /// </summary>
    public static void Refresh()
    {
        if (s_opaque == null)
        {
            Ensure(); // which refreshes
            return;
        }
        foreach (var (m, path) in new[] { (s_opaque, "res://shaders/station.gdshader"), (s_clear!, "res://shaders/station_clear.gdshader") })
        {
            m.Shader = GameLooks.Shader(path);
            m.SetShaderParameter("detail", s_detail);
            GameLooks.Styled(m);
        }
        foreach (var set in s_sets.Values) RefreshSet(set);
    }

    private static Image? Png(string name)
    {
        var bytes = StationData.Bytes(name);
        if (bytes == null) return null;
        var img = new Image();
        if (img.LoadPngFromBuffer(bytes) != Error.Ok) return null;
        img.Convert(Image.Format.Rgba8);
        return img;
    }

    /// <summary>Every sprite PNG packed into one texture (shelves, tallest first, padded against mip bleed).</summary>
    private static ImageTexture BuildAtlas()
    {
        const int width = 2048, pad = 4;
        var files = new Dictionary<string, Image>();
        var keysByFile = new Dictionary<string, List<string>>();
        foreach (var (key, file) in StationData.SpriteFiles)
        {
            if (!files.ContainsKey(file))
            {
                var img = Png($"sprites/{file}");
                if (img == null) continue;
                img.FixAlphaEdges(); // transparent texels take their neighbours' colour: no dark fringes as it shrinks
                files[file] = img;
                keysByFile[file] = new List<string>();
            }
            keysByFile[file].Add(key);
        }
        var order = new List<string>(files.Keys);
        order.Sort((a, b) => files[b].GetHeight() != files[a].GetHeight() ? files[b].GetHeight().CompareTo(files[a].GetHeight()) : string.CompareOrdinal(a, b));
        var at = new Dictionary<string, Vector2I>();
        int x = pad, y = pad, row = 0;
        foreach (var f in order)
        {
            var img = files[f];
            if (x + img.GetWidth() + pad > width)
            {
                x = pad;
                y += row + pad;
                row = 0;
            }
            at[f] = new Vector2I(x, y);
            x += img.GetWidth() + pad;
            row = Math.Max(row, img.GetHeight());
        }
        int height = 1;
        while (height < y + row + pad) height *= 2;
        var atlas = Image.CreateEmpty(width, height, false, Image.Format.Rgba8);
        foreach (var f in order)
        {
            var img = files[f];
            atlas.BlitRect(img, new Rect2I(0, 0, img.GetWidth(), img.GetHeight()), at[f]);
            var uv = new Rect2((at[f].X + 0.5f) / width, (at[f].Y + 0.5f) / height, (img.GetWidth() - 1f) / width, (img.GetHeight() - 1f) / height);
            foreach (var key in keysByFile[f])
            {
                s_rects[key] = uv;
                s_aspect[key] = img.GetWidth() / (float)img.GetHeight();
            }
        }
        atlas.GenerateMipmaps();
        return ImageTexture.CreateFromImage(atlas);
    }

    /// <summary>A painted prop's width over height (for props authored in code), 1 if unknown.</summary>
    public static float Aspect(string key)
    {
        Ensure();
        return s_aspect.TryGetValue(key, out float a) ? a : 1f;
    }

    public static bool HasSprite(string key)
    {
        Ensure();
        return s_rects.ContainsKey(key);
    }

    private static int LayerOf(string? texture) => texture == null ? -1 : Array.IndexOf(Layers, texture);

    // ---- Prototypes ---------------------------------------------------------------------------------------

    /// <summary>A built model: its tree of spinners, how tall it stands (spinners at their full reach).</summary>
    public sealed class Proto
    {
        public required Owner Root { get; init; }
        public float Height { get; init; }
    }

    /// <summary>
    /// The root or a spinner: its rest transform under its parent, its own static mesh and sprites, what it shows
    /// only while worked, its lights, and the spinners under it.
    /// </summary>
    public sealed class Owner
    {
        public Transform3D Local = Transform3D.Identity;
        public bool Active;
        public int SpinAxis = -1;
        public float SpinSpeed;
        public ArrayMesh? Static, StaticSprites, Worked, WorkedSprites;
        public readonly List<(Vector3 At, LightDesc Light)> Lights = new();
        public readonly List<Owner> Kids = new();
    }

    private sealed class Bufs
    {
        public readonly Surface Opaque = new(), Clear = new();
        public readonly Sprites Cut = new(), Mix = new(), Add = new();
    }

    private sealed class Building
    {
        public readonly Owner Owner;
        public readonly Bufs Static = new(), Worked = new();
        public readonly List<Building> Kids = new();
        public Building(Owner owner) => Owner = owner;
    }

    /// <summary>Builds a model for a look (the slots' race), its meshes in the station materials or in <paramref name="set"/>.</summary>
    public static Proto Build(SNode root, string look, MaterialSet? set = null)
    {
        Ensure();
        var top = new Building(new Owner());
        Walk(root, top, Transform3D.Identity, false, look);
        float height = 0;
        Finish(top, Transform3D.Identity, ref height, set);
        return new Proto { Root = top.Owner, Height = height };
    }

    /// <summary>
    /// A model's still parts as one mesh in <paramref name="set"/>'s materials (opaque, then clear), for views that draw
    /// many copies at once (MultiMesh): walls, floors, stairs, roof trims. Spinners, sprites and lights are left out.
    /// </summary>
    public static ArrayMesh? StillMesh(SNode root, string look, MaterialSet set) => Build(root, look, set).Root.Static;

    private static void Walk(SNode n, Building owner, Transform3D toOwner, bool worked, string look)
    {
        var t = toOwner * n.Local;
        worked |= n.Active;
        if (n.SpinAxis >= 0)
        {
            var kid = new Building(new Owner { Local = t, Active = worked, SpinAxis = n.SpinAxis, SpinSpeed = n.SpinSpeed });
            owner.Kids.Add(kid);
            owner = kid;
            t = Transform3D.Identity;
            worked = false; // the whole spinner shows or hides
        }
        var bufs = worked ? owner.Worked : owner.Static;
        if (n.Mesh != null && n.Mats is { Length: > 0 } mats)
        {
            var geo = Geo.For(n.Mesh);
            for (int group = 0; group < geo.Groups; group++)
            {
                string slot = mats[Math.Min(group, mats.Length - 1)];
                var spec = StationData.Slot(look, slot);
                var attr = Attr.Of(spec, slot, group > 0 && slot == "endgrain");
                (spec.Opacity < 0.99f ? bufs.Clear : bufs.Opaque).Append(geo, t, group, attr);
            }
        }
        if (n.Sprite is { } sp)
        {
            var target = sp.Cutout ? bufs.Cut : sp.Add ? bufs.Add : bufs.Mix;
            float scale = t.Basis.X.Length();
            target.Quad(Rect(sp.Tex), t.Origin, sp.W * scale, sp.H * scale, sp.Anchor, sp.Opacity, sp.Cutout ? 1 : 0, sp.Flicker);
        }
        if (n.Emitter is { } em)
        {
            var target = owner.Worked; // emitters run only while worked
            (em.Add ? target.Add : target.Mix).Emitter(Rect(em.Tex), t.Origin, em);
        }
        if (n.Light is { } li) owner.Owner.Lights.Add((t.Origin, li));
        if (n.Children != null)
            foreach (var c in n.Children) Walk(c, owner, t, worked, look);
    }

    private static Rect2 Rect(string key)
    {
        if (s_rects.TryGetValue(key, out var r)) return r;
        if (s_missing.Add(key)) GD.PrintErr($"Stations: no sprite '{key}'");
        return new Rect2(0, 0, 0, 0);
    }

    private static void Finish(Building b, Transform3D toRoot, ref float height, MaterialSet? set)
    {
        var o = b.Owner;
        var here = toRoot * o.Local;
        o.Static = Mesh(b.Static.Opaque, b.Static.Clear, set);
        o.Worked = Mesh(b.Worked.Opaque, b.Worked.Clear, set);
        o.StaticSprites = Sprites.Mesh(b.Static.Cut, b.Static.Mix, b.Static.Add, Opaque(o.Static));
        o.WorkedSprites = Sprites.Mesh(b.Worked.Cut, b.Worked.Mix, b.Worked.Add, Opaque(o.Worked));
        // How tall: static parts as they stand; a spinner by its hub plus its reach.
        if (o.SpinAxis >= 0) height = Mathf.Max(height, here.Origin.Y + b.Static.Opaque.MaxR * here.Basis.Y.Length());
        else height = Mathf.Max(height, b.Static.Opaque.MaxY);
        foreach (var k in b.Kids)
        {
            Finish(k, here, ref height, set);
            o.Kids.Add(k.Owner);
        }
    }

    private static Aabb? Opaque(ArrayMesh? m) => m?.GetAabb();

    private static ArrayMesh? Mesh(Surface opaque, Surface clear, MaterialSet? set)
    {
        if (opaque.Count == 0 && clear.Count == 0) return null;
        var mesh = new ArrayMesh();
        if (opaque.Count > 0) opaque.Commit(mesh, set?.Opaque ?? s_opaque!);
        if (clear.Count > 0) clear.Commit(mesh, set?.Clear ?? s_clear!);
        return mesh;
    }

    // ---- Placing ------------------------------------------------------------------------------------------

    /// <summary>A placed copy: its root, the spinners to turn while worked, and what shows only while worked.</summary>
    public sealed class Placed
    {
        public required Node3D Root { get; init; }
        public readonly List<(Node3D Node, Vector3 Axis, float Speed)> Spinners = new();
        public readonly List<Node3D> Worked = new();
    }

    /// <summary>
    /// A copy of a model. A ghost (unbuilt) draws its meshes in <paramref name="ghost"/> and leaves out props, fx,
    /// lights and what shows only while worked (HANDOFF §2).
    /// </summary>
    public static Placed Instantiate(Proto proto, Material? ghost)
    {
        var placed = new Placed { Root = new Node3D() };
        Make(proto.Root, placed.Root, placed, ghost, true);
        return placed;
    }

    private static readonly Vector3[] Axes = [Vector3.Right, Vector3.Up, Vector3.Back];

    private static void Make(Owner o, Node3D node, Placed placed, Material? ghost, bool root)
    {
        if (!root) node.Transform = o.Local;
        var shadow = ghost == null ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
        if (o.Static != null) node.AddChild(new MeshInstance3D { Mesh = o.Static, MaterialOverride = ghost, CastShadow = shadow });
        if (ghost == null)
        {
            if (o.StaticSprites != null) node.AddChild(Billboards(o.StaticSprites));
            Node3D? worked = null;
            Node3D Worked()
            {
                if (worked != null) return worked;
                worked = new Node3D { Name = "Worked", Visible = false };
                node.AddChild(worked);
                placed.Worked.Add(worked);
                return worked;
            }
            if (o.Worked != null) Worked().AddChild(new MeshInstance3D { Mesh = o.Worked, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            if (o.WorkedSprites != null) Worked().AddChild(Billboards(o.WorkedSprites));
            foreach (var (at, li) in o.Lights)
            {
                var light = new OmniLight3D
                {
                    Position = at, LightColor = li.Color, LightEnergy = li.Energy * 0.6f, OmniRange = li.Range, ShadowEnabled = false,
                    LightSpecular = 0.2f,
                };
                (li.Always ? node : Worked()).AddChild(light);
            }
        }
        foreach (var k in o.Kids)
        {
            if (ghost != null && k.Active) continue;
            var kid = new Node3D();
            node.AddChild(kid);
            Make(k, kid, placed, ghost, false);
            if (k.SpinAxis >= 0) placed.Spinners.Add((kid, Axes[k.SpinAxis], k.SpinSpeed));
            if (k.Active)
            {
                kid.Visible = false;
                placed.Worked.Add(kid);
            }
        }
    }

    private static MeshInstance3D Billboards(ArrayMesh mesh) =>
        new() { Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };

    // ---- Vertex buffers -----------------------------------------------------------------------------------

    /// <summary>A slot as vertex data: linear colour and opacity; detail layer, texture repeats, roughness, metal; glow and mapping.</summary>
    private readonly record struct Attr(Color Color, float Layer, float Den, float Rough, float Metal, float Emission, float Mode)
    {
        /// <summary>Mapping: 0 triplanar in model space, 1 by UV (a log's end grain: rings), 2 falling water (UV, scrolling, unlit).</summary>
        public static Attr Of(SlotSpec s, string slot, bool endGrain)
        {
            float mode = slot == "fx_water" ? 2 : endGrain ? 1 : 0;
            var c = s.Color.SrgbToLinear();
            c.A = s.Opacity;
            return new Attr(c, LayerOf(s.Texture), s.Den, s.Roughness, s.Metallic, s.Emission, mode);
        }
    }

    private sealed class Surface
    {
        private readonly List<Vector3> _p = new(), _n = new();
        private readonly List<Vector2> _uv = new();
        private readonly List<Color> _c = new();
        private readonly List<float> _c0 = new(), _c1 = new();
        private readonly List<int> _i = new();
        public float MaxY = 0, MaxR = 0;
        public int Count => _i.Count;

        /// <summary>Appends a primitive's triangles of one surface group, turned to face their normals (clockwise fronts).</summary>
        public void Append(Geo g, Transform3D t, int group, Attr a)
        {
            var normalBasis = t.Basis.Determinant() != 0 ? t.Basis.Inverse().Transposed() : Basis.Identity;
            var map = new int[g.P.Count];
            for (int pass = 0; pass < (g.TwoSided ? 2 : 1); pass++)
            {
                Array.Fill(map, -1);
                float side = pass == 0 ? 1 : -1;
                for (int k = 0; k < g.I.Count; k += 3)
                {
                    int ia = g.I[k], ib = g.I[k + 1], ic = g.I[k + 2];
                    if (g.G[ia] != group) continue;
                    int va = Vertex(g, ia, t, normalBasis, side, a, map), vb = Vertex(g, ib, t, normalBasis, side, a, map), vc = Vertex(g, ic, t, normalBasis, side, a, map);
                    var face = (_p[vb] - _p[va]).Cross(_p[vc] - _p[va]);
                    var nrm = _n[va] + _n[vb] + _n[vc];
                    if (face.Dot(nrm) > 0) (vb, vc) = (vc, vb);
                    _i.Add(va);
                    _i.Add(vb);
                    _i.Add(vc);
                }
            }
        }

        private int Vertex(Geo g, int i, Transform3D t, Basis nb, float side, Attr a, int[] map)
        {
            if (map[i] >= 0) return map[i];
            var p = t * g.P[i];
            var n = (nb * g.N[i]).Normalized() * side;
            _p.Add(p);
            _n.Add(n);
            _uv.Add(g.Uv[i]);
            _c.Add(a.Color);
            _c0.Add(a.Layer); _c0.Add(a.Den); _c0.Add(a.Rough); _c0.Add(a.Metal);
            _c1.Add(a.Emission); _c1.Add(a.Mode); _c1.Add(0); _c1.Add(0);
            MaxY = Mathf.Max(MaxY, p.Y);
            MaxR = Mathf.Max(MaxR, p.Length());
            return map[i] = _p.Count - 1;
        }

        public void Commit(ArrayMesh mesh, Material material)
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Godot.Mesh.ArrayType.Max);
            arrays[(int)Godot.Mesh.ArrayType.Vertex] = _p.ToArray();
            arrays[(int)Godot.Mesh.ArrayType.Normal] = _n.ToArray();
            arrays[(int)Godot.Mesh.ArrayType.TexUV] = _uv.ToArray();
            arrays[(int)Godot.Mesh.ArrayType.Color] = _c.ToArray();
            arrays[(int)Godot.Mesh.ArrayType.Custom0] = _c0.ToArray();
            arrays[(int)Godot.Mesh.ArrayType.Custom1] = _c1.ToArray();
            arrays[(int)Godot.Mesh.ArrayType.Index] = _i.ToArray();
            mesh.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles, arrays, null, null, CustomFormat(2));
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);
        }
    }

    /// <summary>The flags for <paramref name="count"/> custom channels of four floats each.</summary>
    private static Godot.Mesh.ArrayFormat CustomFormat(int count)
    {
        long flags = 0;
        int[] shifts = [(int)Godot.Mesh.ArrayFormat.FormatCustom0Shift, (int)Godot.Mesh.ArrayFormat.FormatCustom1Shift,
            (int)Godot.Mesh.ArrayFormat.FormatCustom2Shift, (int)Godot.Mesh.ArrayFormat.FormatCustom3Shift];
        for (int i = 0; i < count; i++) flags |= (long)Godot.Mesh.ArrayCustomFormat.RgbaFloat << shifts[i];
        return (Godot.Mesh.ArrayFormat)flags;
    }

    /// <summary>
    /// Billboards and particles for one blend mode. A quad's four corners all sit at its anchor (VERTEX); UV2 holds
    /// each corner's offset in world units, and the sprite shaders open it to face the camera. CUSTOM0 = (kind: 0 faces
    /// the camera, 1 stands upright, 2 particle; flicker; seed). Particles: CUSTOM1 = (velocity, life), CUSTOM2 =
    /// (sideways drift x, z, gravity, phase), CUSTOM3 = (start size, end size).
    /// </summary>
    private sealed class Sprites
    {
        private readonly List<Vector3> _p = new();
        private readonly List<Vector2> _uv = new(), _uv2 = new();
        private readonly List<Color> _c = new();
        private readonly List<float> _c0 = new(), _c1 = new(), _c2 = new(), _c3 = new();
        private readonly List<int> _i = new();
        private Aabb? _box;
        private static readonly Vector2[] Corners = [new(0, 1), new(1, 1), new(1, 0), new(0, 0)];

        public void Quad(Rect2 uv, Vector3 at, float w, float h, Vector2 anchor, float opacity, int kind, float flicker)
        {
            if (uv.Size == Vector2.Zero) return;
            float seed = Hash(at) * 100f;
            foreach (var c in Corners)
                Corner(at, uv, new Vector2((c.X - anchor.X) * w, (c.Y - anchor.Y) * h), c, opacity, kind, flicker, seed, default, default, default);
            Grow(at, Mathf.Max(w, h) * 1.5f);
        }

        public void Emitter(Rect2 uv, Vector3 at, EmitterDesc e)
        {
            if (uv.Size == Vector2.Zero || e.Count <= 0) return;
            var rng = new Random((int)(Hash(at) * 1e6f));
            float R() => (float)rng.NextDouble();
            for (int k = 0; k < e.Count; k++)
            {
                var offset = new Vector3((R() - 0.5f) * e.Spread, (R() - 0.5f) * e.Spread * 0.5f, (R() - 0.5f) * e.Spread);
                float ang = R() * Mathf.Tau, drift = R() * e.Drift;
                var p1 = new Color(e.Vel.X, e.Vel.Y, e.Vel.Z, Mathf.Max(0.05f, e.Life));
                var p2 = new Color(Mathf.Cos(ang) * drift, Mathf.Sin(ang) * drift, e.Gravity, (float)k / e.Count);
                var p3 = new Color(e.Size.X, e.Size.Y, 0, 0);
                foreach (var c in Corners)
                    Corner(at + offset, uv, new Vector2(c.X - 0.5f, c.Y - 0.5f), c, e.Opacity, 2, 0, R() * 100f, p1, p2, p3);
            }
            float reach = (e.Vel.Length() + e.Drift) * e.Life + Mathf.Max(e.Size.X, e.Size.Y) + e.Spread;
            Grow(at, reach);
        }

        private void Corner(Vector3 at, Rect2 uv, Vector2 offset, Vector2 corner, float opacity, int kind, float flicker, float seed, Color p1, Color p2, Color p3)
        {
            if (corner == Corners[0]) // first corner of a quad: its two triangles
            {
                int b = _p.Count;
                _i.Add(b); _i.Add(b + 1); _i.Add(b + 2);
                _i.Add(b); _i.Add(b + 2); _i.Add(b + 3);
            }
            _p.Add(at);
            _uv.Add(uv.Position + new Vector2(corner.X * uv.Size.X, (1 - corner.Y) * uv.Size.Y));
            _uv2.Add(offset);
            _c.Add(new Color(1, 1, 1, opacity));
            _c0.Add(kind); _c0.Add(flicker); _c0.Add(seed); _c0.Add(0);
            _c1.Add(p1.R); _c1.Add(p1.G); _c1.Add(p1.B); _c1.Add(p1.A);
            _c2.Add(p2.R); _c2.Add(p2.G); _c2.Add(p2.B); _c2.Add(p2.A);
            _c3.Add(p3.R); _c3.Add(p3.G); _c3.Add(p3.B); _c3.Add(p3.A);
        }

        private void Grow(Vector3 at, float r)
        {
            var box = new Aabb(at - Vector3.One * r, Vector3.One * 2 * r);
            _box = _box is { } b ? b.Merge(box) : box;
        }

        private static float Hash(Vector3 p)
        {
            float x = Mathf.Sin(p.X * 127.1f + p.Y * 311.7f + p.Z * 74.7f) * 43758.5453f;
            return x - Mathf.Floor(x);
        }

        /// <summary>One mesh of up to three surfaces (cut-out props, blended fx, glowing fx), its bounds opened to what the shader draws.</summary>
        public static ArrayMesh? Mesh(Sprites cut, Sprites mix, Sprites add, Aabb? around)
        {
            if (cut._i.Count == 0 && mix._i.Count == 0 && add._i.Count == 0) return null;
            var mesh = new ArrayMesh();
            Aabb? box = around;
            foreach (var (s, m) in new[] { (cut, s_cut!), (mix, s_mix!), (add, s_add!) })
            {
                if (s._i.Count == 0) continue;
                var arrays = new Godot.Collections.Array();
                arrays.Resize((int)Godot.Mesh.ArrayType.Max);
                arrays[(int)Godot.Mesh.ArrayType.Vertex] = s._p.ToArray();
                arrays[(int)Godot.Mesh.ArrayType.TexUV] = s._uv.ToArray();
                arrays[(int)Godot.Mesh.ArrayType.TexUV2] = s._uv2.ToArray();
                arrays[(int)Godot.Mesh.ArrayType.Color] = s._c.ToArray();
                arrays[(int)Godot.Mesh.ArrayType.Custom0] = s._c0.ToArray();
                arrays[(int)Godot.Mesh.ArrayType.Custom1] = s._c1.ToArray();
                arrays[(int)Godot.Mesh.ArrayType.Custom2] = s._c2.ToArray();
                arrays[(int)Godot.Mesh.ArrayType.Custom3] = s._c3.ToArray();
                arrays[(int)Godot.Mesh.ArrayType.Index] = s._i.ToArray();
                mesh.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles, arrays, null, null, CustomFormat(4));
                mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, m);
                if (s._box is { } sb) box = box is { } bb ? bb.Merge(sb) : sb;
            }
            if (box is { } final) mesh.CustomAabb = final;
            return mesh;
        }
    }
}
