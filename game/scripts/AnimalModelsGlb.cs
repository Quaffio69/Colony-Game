using System.Collections.Generic;
using Colony.Core.Nature;
using Godot;

namespace ColonyGame;

/// <summary>
/// Animal models from files (docs/design/wildlife.md, Models from files): a kind with a <c>&lt;id&gt;.glb</c> is drawn from it
/// instead of its built model. Looked for in <c>user://animals/</c> (a player's own), next to the game in <c>animals/</c>
/// (a release) and in <c>data/animals/models/</c> (the repository). Loaded at run time with <see cref="GltfDocument"/>, so
/// Godot imports nothing. Each is put in model space: turned so its front (glTF's +z, or the look's <c>modelTurn</c> in
/// degrees) faces +x, stood with its lowest point on y = 0 and centred over the feet, and scaled to the size of the kind's
/// built model (times the look's <c>modelScale</c>), so sizes stay right without fuss. Textures, vertex colours and
/// emission come along: emissive parts glow in the bake.
/// </summary>
public static partial class AnimalModels
{
    /// <summary>The folders searched for a kind's file, the first holding it wins.</summary>
    public static IEnumerable<string> ModelDirs()
    {
        yield return ProjectSettings.GlobalizePath("user://animals");
        yield return OS.GetExecutablePath().GetBaseDir().PathJoin("animals");
        yield return ProjectSettings.GlobalizePath("res://").PathJoin("../data/animals/models").SimplifyPath();
    }

    /// <summary>The file a kind is drawn from, or null (built from its look).</summary>
    public static string? ModelFile(AnimalKind kind)
    {
        foreach (var dir in ModelDirs())
        {
            string path = dir.PathJoin(kind.Id + ".glb");
            if (FileAccess.FileExists(path)) return path;
        }
        return null;
    }

    /// <summary>A stamp of a kind's file (size and time) for the sprite cache's key: 0 if it has none.</summary>
    public static ulong ModelStamp(AnimalKind kind) =>
        ModelFile(kind) is { } path ? FileAccess.GetModifiedTime(path) * 31 + (ulong)new System.IO.FileInfo(path).Length : 0;

    /// <summary>The kind's model from its file, fitted to the built one's size; null if it has no file or it won't load.</summary>
    private static ArrayMesh? FromFile(AnimalKind kind, Paint paint, ArrayMesh built, Look look)
    {
        if (ModelFile(kind) is not { } path) return null;
        var doc = new GltfDocument();
        var state = new GltfState();
        if (doc.AppendFromFile(path, state) != Error.Ok || doc.GenerateScene(state) is not Node root)
        {
            GD.PushWarning($"Animal model {path} would not load: {kind.Id} is drawn from its look");
            return null;
        }
        try
        {
            var raw = new List<(Godot.Collections.Array Arrays, Material? Mat)>();
            Gather(root, Transform3D.Identity, raw);
            if (raw.Count == 0) return null;
            // Front to +x, then fit: lowest point on the ground, centred, as big as the built model.
            var turn = new Basis(Vector3.Up, Mathf.Pi / 2 + Mathf.DegToRad(look.F("modelTurn", 0f)));
            var box = Bounds(raw, turn);
            var want = BoundsOf(built);
            float fit = Mathf.Max(want.Size.X, Mathf.Max(want.Size.Y, want.Size.Z)) / Mathf.Max(0.001f, Mathf.Max(box.Size.X, Mathf.Max(box.Size.Y, box.Size.Z)));
            fit *= look.F("modelScale", 1f);
            var shift = new Vector3(-(box.Position.X + box.Size.X / 2), -box.Position.Y, -(box.Position.Z + box.Size.Z / 2));
            var mesh = new ArrayMesh();
            foreach (var (arrays, mat) in raw)
            {
                var verts = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                for (int i = 0; i < verts.Length; i++) verts[i] = (turn * verts[i] + shift) * fit;
                arrays[(int)Mesh.ArrayType.Vertex] = verts;
                if (arrays[(int)Mesh.ArrayType.Normal].VariantType != Variant.Type.Nil)
                {
                    var normals = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
                    for (int i = 0; i < normals.Length; i++) normals[i] = (turn * normals[i]).Normalized();
                    arrays[(int)Mesh.ArrayType.Normal] = normals;
                }
                arrays[(int)Mesh.ArrayType.Tangent] = default;
                mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
                mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, BakeMaterial(paint, mat, arrays));
            }
            return mesh;
        }
        finally
        {
            root.Free();
        }
    }

    /// <summary>Every triangle surface under a node, its vertices and normals in the file's root frame.</summary>
    private static void Gather(Node node, Transform3D parent, List<(Godot.Collections.Array, Material?)> into)
    {
        var at = node is Node3D n3 ? parent * n3.Transform : parent;
        if (node is MeshInstance3D { Mesh: { } mesh } mi)
            for (int s = 0; s < mesh.GetSurfaceCount(); s++)
            {
                if (mesh is ArrayMesh am && am.SurfaceGetPrimitiveType(s) != Mesh.PrimitiveType.Triangles) continue;
                var arrays = mesh.SurfaceGetArrays(s);
                var verts = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                for (int i = 0; i < verts.Length; i++) verts[i] = at * verts[i];
                arrays[(int)Mesh.ArrayType.Vertex] = verts;
                if (arrays[(int)Mesh.ArrayType.Normal].VariantType != Variant.Type.Nil)
                {
                    var normals = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
                    for (int i = 0; i < normals.Length; i++) normals[i] = (at.Basis * normals[i]).Normalized();
                    arrays[(int)Mesh.ArrayType.Normal] = normals;
                }
                // Bones and weights are dropped: the bake draws the pose the file was saved in.
                arrays[(int)Mesh.ArrayType.Bones] = default;
                arrays[(int)Mesh.ArrayType.Weights] = default;
                into.Add((arrays, mi.GetActiveMaterial(s) ?? mesh.SurfaceGetMaterial(s)));
            }
        foreach (var child in node.GetChildren()) Gather(child, at, into);
    }

    private static Aabb Bounds(List<(Godot.Collections.Array Arrays, Material? Mat)> raw, Basis turn)
    {
        var box = new Aabb();
        bool first = true;
        foreach (var (arrays, _) in raw)
            foreach (var v in arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array())
            {
                var q = turn * v;
                if (first) { box = new Aabb(q, Vector3.Zero); first = false; }
                else box = box.Expand(q);
            }
        return box;
    }

    private static Aabb BoundsOf(ArrayMesh mesh)
    {
        var box = new Aabb();
        bool first = true;
        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
            foreach (var v in mesh.SurfaceGetArrays(s)[(int)Mesh.ArrayType.Vertex].AsVector3Array())
            {
                if (first) { box = new Aabb(v, Vector3.Zero); first = false; }
                else box = box.Expand(v);
            }
        return box;
    }

    /// <summary>The bake's material for a surface of a file: its albedo colour and texture, vertex colours if it has them,
    /// its emission (glowing in the bake), its alpha cut.</summary>
    private static ShaderMaterial BakeMaterial(Paint paint, Material? source, Godot.Collections.Array arrays)
    {
        var m = paint.Blank();
        bool vcolor = arrays[(int)Mesh.ArrayType.Color].VariantType != Variant.Type.Nil;
        if (source is BaseMaterial3D b)
        {
            m.SetShaderParameter("tint", new Color(b.AlbedoColor.R, b.AlbedoColor.G, b.AlbedoColor.B));
            if (b.AlbedoTexture != null) m.SetShaderParameter("albedo_tex", b.AlbedoTexture);
            vcolor &= b.VertexColorUseAsAlbedo || b.AlbedoTexture == null;
            if (b.EmissionEnabled)
            {
                var e = b.Emission * b.EmissionEnergyMultiplier;
                m.SetShaderParameter("emission_col", new Color(e.R, e.G, e.B));
                if (b.EmissionTexture != null) m.SetShaderParameter("emission_tex", b.EmissionTexture);
            }
            if (b.Transparency is BaseMaterial3D.TransparencyEnum.AlphaScissor or BaseMaterial3D.TransparencyEnum.Alpha or BaseMaterial3D.TransparencyEnum.AlphaHash)
                m.SetShaderParameter("alpha_cut", b.Transparency == BaseMaterial3D.TransparencyEnum.AlphaScissor ? b.AlphaScissorThreshold : 0.5f);
        }
        m.SetShaderParameter("use_vcolor", vcolor);
        return m;
    }

    /// <summary>
    /// Writes a kind's built model as a glTF binary (<c>--export-animals</c>): front to +z as glTF has it, feet on y = 0, at
    /// its size in tiles, one plain material per colour (emissive where it glows). A reference for a replacement's facing and
    /// size, and the loader's round trip.
    /// </summary>
    public static Error Export(AnimalKind kind, string path)
    {
        var paint = new Paint(new Shader { Code = AnimalSprites.BakeCode });
        var built = Build(kind, paint, fromFile: false);
        var turn = new Basis(Vector3.Up, -Mathf.Pi / 2);
        var mesh = new ArrayMesh();
        for (int s = 0; s < built.GetSurfaceCount(); s++)
        {
            var arrays = built.SurfaceGetArrays(s);
            var verts = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            for (int i = 0; i < verts.Length; i++) verts[i] = turn * verts[i];
            arrays[(int)Mesh.ArrayType.Vertex] = verts;
            if (arrays[(int)Mesh.ArrayType.Normal].VariantType != Variant.Type.Nil)
            {
                var normals = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
                for (int i = 0; i < normals.Length; i++) normals[i] = turn * normals[i];
                arrays[(int)Mesh.ArrayType.Normal] = normals;
            }
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            var std = new StandardMaterial3D();
            if (built.SurfaceGetMaterial(s) is ShaderMaterial sm)
            {
                var c = (Color)sm.GetShaderParameter("tint");
                std.AlbedoColor = c;
                if ((int)sm.GetShaderParameter("glow") == 1) { std.EmissionEnabled = true; std.Emission = c; }
            }
            mesh.SurfaceSetMaterial(s, std);
        }
        var root = new Node3D { Name = kind.Id };
        root.AddChild(new MeshInstance3D { Name = "model", Mesh = mesh });
        try
        {
            var doc = new GltfDocument();
            var state = new GltfState();
            var err = doc.AppendFromScene(root, state);
            return err != Error.Ok ? err : doc.WriteToFilesystem(state, path);
        }
        finally
        {
            root.Free();
        }
    }
}
