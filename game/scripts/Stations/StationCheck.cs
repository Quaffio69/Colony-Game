using System;
using System.Collections.Generic;
using System.Diagnostics;
using Colony.Core.Industry;
using Godot;

namespace ColonyGame.Stations;

/// <summary>
/// <c>--stations-check</c> (HANDOFF §8.7): builds every station for every race and size, and every lantern, crate and
/// tool rack (by race and workshop), and checks each stays inside its footprint and under a storey (the bookshelf
/// stands exactly one). Prints what fails, the build time and the draw calls a placed copy costs, then the game quits.
/// </summary>
public static class StationCheck
{
    private const float Slack = 0.03f; // a lip or a bevel's rounding

    public static bool Run()
    {
        var sw = Stopwatch.StartNew();
        int builds = 0, bad = 0, maxCalls = 0;
        long calls = 0;
        void One(string what, SNode? tree, string look, int w, int d, float maxHeight)
        {
            if (tree == null)
            {
                GD.PrintErr($"[stations] {what}: no model");
                bad++;
                return;
            }
            var (lo, hi) = Bounds(tree);
            var problems = new List<string>();
            bool Outside(Vector3 l, Vector3 h) => l.X < -w / 2f - Slack || h.X > w / 2f + Slack || l.Z < -d / 2f - Slack || h.Z > d / 2f + Slack;
            if (Outside(lo, hi))
            {
                // Which of the root's parts (0 the machine, then the loose extras) stray, and their extent.
                var strays = new List<string>();
                for (int i = 0; tree.Children != null && i < tree.Children.Count; i++)
                {
                    var (cl, ch) = Bounds(tree.Children[i], tree.Local);
                    if (Outside(cl, ch)) strays.Add($"part {i} x {cl.X:0.00}..{ch.X:0.00} z {cl.Z:0.00}..{ch.Z:0.00}");
                }
                problems.Add($"leaves its {w}x{d} footprint ({string.Join(", ", strays)})");
            }
            if (hi.Y > maxHeight + 0.005f) problems.Add($"stands {hi.Y:0.000} tall (max {maxHeight})");
            if (lo.Y < -0.05f) problems.Add($"sinks to {lo.Y:0.000}"); // lumps of rubble and coal sit a little in the floor by design
            var proto = StationBuilder.Build(tree, look);
            int c = Calls(proto.Root);
            calls += c;
            maxCalls = Math.Max(maxCalls, c);
            builds++;
            if (problems.Count == 0) return;
            bad++;
            GD.PrintErr($"[stations] {what}: {string.Join("; ", problems)}");
        }

        (int, int)[] machine = [(2, 1), (2, 2), (3, 2), (4, 2), (4, 3)];
        (int, int)[] tools = [(1, 1), (2, 1), (3, 1), (2, 2), (3, 2)];
        var workshops = new List<string>();
        foreach (var w in Catalog.Workshops) workshops.Add(w.Id);
        foreach (var k in Catalog.Cultures) workshops.Add(k.Room.Id);
        foreach (var look in RaceLooks.Ids)
        {
            foreach (var id in StationData.KeyById.Keys)
                for (int size = 1; size <= 5; size++)
                {
                    var (w, d) = machine[size - 1];
                    One($"{id} {look} {size}", StationData.Model(id, look, size), look, w, d, 1.0f);
                }
            One($"lantern {look}", AuxModels.Lantern(look), look, 1, 1, 0.99f);
            One($"input crate {look}", AuxModels.Crate(look, false), look, 1, 1, 0.99f);
            One($"output crate {look}", AuxModels.Crate(look, true), look, 1, 1, 0.99f);
            foreach (var shop in workshops)
                for (int size = 1; size <= 5; size++)
                {
                    var (w, d) = tools[size - 1];
                    One($"tool rack {look} {shop} {size}", AuxModels.ToolRack(look, shop, size), look, w, d, 0.99f);
                }
        }
        // What colonies build with (BuildingModels): every wall piece, post, floor, stair and roof trim in every look,
        // each held to its cell (walls and posts may lean a few hundredths past their edge: copings and beams overhang).
        var set = StationBuilder.Set("check", 0);
        foreach (var look in RaceLooks.Ids)
        {
            void Piece(string what, SNode tree, float halfX, float halfZ, float maxY)
            {
                var (lo, hi) = Bounds(tree);
                var mesh = StationBuilder.StillMesh(tree, look, set);
                builds++;
                if (mesh == null || lo.X < -halfX || hi.X > halfX || lo.Z < -halfZ || hi.Z > halfZ || hi.Y > maxY)
                {
                    GD.PrintErr($"[stations] {what} {look}: x {lo.X:0.00}..{hi.X:0.00} z {lo.Z:0.00}..{hi.Z:0.00} up to {hi.Y:0.00}{(mesh == null ? ", no mesh" : "")}");
                    bad++;
                }
            }
            for (int m = 0; m < Colony.Core.World.WallMaterials.Count; m++)
            {
                foreach (var kind in new[] { Colony.Core.World.EdgeKind.Wall, Colony.Core.World.EdgeKind.Door, Colony.Core.World.EdgeKind.Window })
                    Piece($"{kind} {m}", BuildingModels.Edge(kind, m, look), 0.56f, 0.25f, 1.08f); // hoods over windows jut out
                Piece($"corner post {m}", BuildingModels.Post(m, look), 0.2f, 0.2f, 1.1f);
                Piece($"joint post {m}", BuildingModels.Post(m, look, false), 0.2f, 0.2f, 1.1f);
            }
            for (int f = 1; f < Colony.Core.World.FloorMaterials.Count; f++) Piece($"floor {f}", BuildingModels.Floor(f, look), 0.52f, 0.52f, 0.06f);
            Piece("stair", BuildingModels.Stair(look), 0.5f, 0.75f, 1.2f);
            Piece("eave", BuildingModels.Eave(look), 0.52f, 0.2f, 0.1f);
            Piece("roof corner", BuildingModels.Corner(look), 0.3f, 0.3f, 0.2f);
            Piece("finial", BuildingModels.Finial(look), 0.2f, 0.2f, 0.45f);
        }
        // Every station in the catalog has a model of its own.
        foreach (var part in Catalog.Parts)
            if (part.Role == PartRole.Machine && !StationData.Has(part.Id))
            {
                GD.PrintErr($"[stations] {part.Id}: no redesign model (drawn as a plain bench)");
                bad++;
            }
        GD.Print($"[stations] {builds} models built in {sw.ElapsedMilliseconds} ms; draw calls per copy: average {(builds > 0 ? calls / (float)builds : 0):0.0}, max {maxCalls}; {bad} problems");
        return bad == 0;
    }

    /// <summary>The model's bounds as it stands (spinners at rest), from its meshes and the anchors of its sprites.</summary>
    private static (Vector3 Lo, Vector3 Hi) Bounds(SNode root) => Bounds(root, Transform3D.Identity, true);

    private static (Vector3 Lo, Vector3 Hi) Bounds(SNode root, Transform3D parent, bool isRoot = false)
    {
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
            if (n.Sprite != null)
            {
                lo = lo.Min(new Vector3(t.Origin.X, lo.Y, t.Origin.Z));
                hi = hi.Max(new Vector3(t.Origin.X, hi.Y, t.Origin.Z));
            }
            if (n.Children != null)
                foreach (var c in n.Children) Walk(c, t);
        }
        Walk(root, isRoot ? Transform3D.Identity : parent);
        return (lo, hi);
    }

    private static int Calls(StationBuilder.Owner o)
    {
        int c = (o.Static?.GetSurfaceCount() ?? 0) + (o.StaticSprites?.GetSurfaceCount() ?? 0)
            + (o.Worked?.GetSurfaceCount() ?? 0) + (o.WorkedSprites?.GetSurfaceCount() ?? 0);
        foreach (var k in o.Kids) c += Calls(k);
        return c;
    }
}
