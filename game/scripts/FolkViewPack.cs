using System.Collections.Generic;
using Colony.Core.Agents;
using Colony.Core.World;
using Godot;
using static ColonyGame.MeshKit;

namespace ColonyGame;

/// <summary>
/// Each hall that shops at a market sends a little pack animal of its race along the shoppers' way (docs/design/people.md,
/// Markets): a hare with saddlebags for homunculi, a pannier beetle with glowing feelers for pips, a basket turtle for kani.
/// It trots to the stalls, waits while its bags are filled, and trots home with them full, over and over. Only for the look:
/// the halls draw on the market's stalls themselves.
/// </summary>
public partial class FolkView
{
    private struct Pack
    {
        public int Path, Step, Look, Hall;
        public Vector3 Pos, Goal;
        public float Wait, Face, Hop;
        public bool Walking, Laden;
    }

    private readonly List<Pack> _packs = new();
    private MultiMeshInstance3D[]? _packMeshes;
    private const float PackScale = 1.6f; // a touch bigger than life, to be made out among the folk

    /// <summary>One pack animal for each hall with a market and folk in it, on the way to its nearest market.</summary>
    private void Packs(Dictionary<int, (int Count, Color Color, int Faction, Colony.Core.Industry.Room Room, FolkDistrict? Hall)> want)
    {
        var wanted = new Dictionary<int, (int Path, int Look)>();
        foreach (var (id, w) in want)
            if (w.Hall is { } d && d.Markets.Count > 0 && w.Count > 0)
            {
                int path = PathIndex(d.Room, d.Markets[0].Room);
                if (path >= 0 && _paths[path].Way != null) wanted[id] = (path, RaceLooks.OfFaction(_sim, w.Faction));
            }
        for (int i = _packs.Count - 1; i >= 0; i--)
        {
            var p = _packs[i];
            if (!wanted.TryGetValue(p.Hall, out var w) || w.Path != p.Path || w.Look != p.Look) _packs.RemoveAt(i);
            else wanted.Remove(p.Hall);
        }
        foreach (var (hall, (path, look)) in wanted)
        {
            var way = _paths[path].Way!;
            int step = _rng.RandiRange(0, way.Count - 1);
            var at = Centre(way[step]);
            bool outward = _rng.Randf() < 0.5f;
            _packs.Add(new Pack { Hall = hall, Path = path, Look = look, Step = outward ? step : -step - 1, Pos = at, Goal = at, Laden = !outward, Wait = _rng.RandfRange(0, 2) });
        }
    }

    private void AnimatePacks(float dt)
    {
        for (int i = 0; i < _packs.Count; i++)
        {
            var p = _packs[i];
            if (p.Path < 0 || p.Path >= _paths.Count || _paths[p.Path].Way is not { } way) continue;
            if (p.Walking)
            {
                var to = p.Goal - p.Pos;
                float step = 1.7f * dt, len = to.Length();
                if (len > 0.001f) p.Face = Mathf.Atan2(to.X, to.Y);
                if (len <= step) { p.Pos = p.Goal; p.Walking = false; }
                else p.Pos += to / len * step;
                p.Hop += dt * 9f;
            }
            if (!p.Walking)
            {
                if (p.Wait > 0) p.Wait -= dt;
                else
                {
                    bool outward = p.Step >= 0;
                    int at = outward ? p.Step : -p.Step - 1;
                    int next = outward ? at + 1 : at - 1;
                    if (next >= way.Count) { p.Step = -way.Count; p.Wait = _rng.RandfRange(3f, 6f); p.Laden = true; }   // loaded at the stalls
                    else if (next < 0) { p.Step = 0; p.Wait = _rng.RandfRange(4f, 8f); p.Laden = false; }            // unloaded at home
                    else
                    {
                        p.Step = outward ? next : -next - 1;
                        var c = way[next];
                        p.Goal = new Vector3(c.X + 0.5f, c.Y + 0.5f, c.Z);
                        p.Walking = true;
                    }
                }
            }
            _packs[i] = p;
        }
    }

    private void WritePacks()
    {
        if (_packMeshes == null)
        {
            _packMeshes = new MultiMeshInstance3D[RaceLooks.Count];
            for (int look = 0; look < RaceLooks.Count; look++)
            {
                _packMeshes[look] = new MultiMeshInstance3D
                {
                    Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = PackMesh(look), InstanceCount = 0 },
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
                };
                AddChild(_packMeshes[look]);
            }
        }
        int top = _world.ViewLevel + 1;
        for (int look = 0; look < _packMeshes.Length; look++)
        {
            var mm = _packMeshes[look].Multimesh;
            int n = 0;
            foreach (var p in _packs) if (p.Look == look) n++;
            if (mm.InstanceCount < n) mm.InstanceCount = System.Math.Max(8, (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)n));
            int k = 0;
            foreach (var p in _packs)
            {
                if (p.Look != look) continue;
                var cell = new TilePos(Mathf.FloorToInt(p.Pos.X), Mathf.FloorToInt(p.Pos.Y), Mathf.FloorToInt(p.Pos.Z + 0.01f));
                bool shown = cell.Z <= top && !Veil.Hides(_sim.World, cell);
                // A hare hops, a beetle scuttles (a shiver), a turtle waddles (a roll side to side).
                float lift = !p.Walking ? 0 : look == RaceLooks.Dwarves ? Mathf.Abs(Mathf.Sin(p.Hop)) * 0.12f : look == RaceLooks.Aliens ? Mathf.Abs(Mathf.Sin(p.Hop * 2f)) * 0.012f : 0;
                float roll = p.Walking && look == RaceLooks.Kaijin ? Mathf.Sin(p.Hop * 0.6f) * 0.12f : 0;
                var basis = (new Basis(Vector3.Up, p.Face) * new Basis(Vector3.Back, roll)).Scaled(Vector3.One * PackScale);
                if (!shown) basis = basis.Scaled(Vector3.Zero);
                var pos = SimSpace.ToGodot(p.Pos.X, p.Pos.Y, p.Pos.Z) + new Vector3(0, lift, 0);
                mm.SetInstanceTransform(k, new Transform3D(basis, pos));
                k++;
            }
            for (int j = k; j < mm.InstanceCount; j++) mm.SetInstanceTransform(j, new Transform3D(Basis.Identity.Scaled(Vector3.Zero), Vector3.Zero));
        }
    }

    private static StandardMaterial3D PackMat(Color c, float glow = 0)
    {
        var m = new StandardMaterial3D { AlbedoColor = c, Roughness = 0.9f };
        if (glow > 0) { m.EmissionEnabled = true; m.Emission = c; m.EmissionEnergyMultiplier = glow; }
        return m;
    }

    /// <summary>A pack animal facing +Z, its feet at y = 0, about half a cell long.</summary>
    private static ArrayMesh PackMesh(int look)
    {
        var p = new Parts();
        var bag = PackMat(new Color(0.55f, 0.38f, 0.2f));
        var strap = PackMat(new Color(0.3f, 0.2f, 0.12f));
        switch (look)
        {
            case RaceLooks.Aliens: // a pannier beetle: a pastel dome on six short legs, feelers tipped with light
            {
                var shell = PackMat(new Color(0.62f, 0.78f, 0.86f));
                var dark = PackMat(new Color(0.25f, 0.27f, 0.36f));
                p.Add(Ball(1f, 2f, 12), Shaped(0, 0.1f, 0, new Vector3(0.13f, 0.08f, 0.17f)), shell);
                p.Add(Ball(1f, 2f, 10), Shaped(0, 0.09f, 0.16f, new Vector3(0.07f, 0.055f, 0.06f)), dark);
                foreach (float sx in new[] { -1f, 1f })
                {
                    for (int l = 0; l < 3; l++) p.Add(Cyl(0.012f, 0.12f, 5), At(sx * 0.13f, 0.04f, -0.08f + l * 0.08f, 0, 0, sx * 1.1f), dark);
                    p.Add(Cyl(0.007f, 0.16f, 4), At(sx * 0.04f, 0.18f, 0.24f, 0.7f, 0, sx * -0.35f), dark);
                    p.Add(Ball(0.018f), sx * 0.075f, 0.24f, 0.3f, PackMat(new Color(0.5f, 0.95f, 1f), 2.5f));
                    MeshKit.Soft(p, 0.06f, 0.08f, 0.14f, 0.025f, sx * 0.15f, 0.1f, -0.02f, PackMat(new Color(0.93f, 0.56f, 0.22f)));
                }
                p.Add(Box(0.32f, 0.015f, 0.03f), 0, 0.17f, -0.02f, dark);
                break;
            }
            case RaceLooks.Kaijin: // a basket turtle: a domed shell with a woven basket strapped on it
            {
                var skin = PackMat(new Color(0.45f, 0.62f, 0.5f));
                var shellC = PackMat(new Color(0.36f, 0.42f, 0.3f));
                p.Add(Ball(1f, 2f, 12), Shaped(0, 0.1f, 0, new Vector3(0.15f, 0.08f, 0.18f)), shellC);
                p.Add(Ball(1f, 2f, 10), Shaped(0, 0.08f, 0.2f, new Vector3(0.05f, 0.045f, 0.06f)), skin);
                foreach (float sx in new[] { -1f, 1f })
                foreach (float sz in new[] { -0.11f, 0.11f })
                    p.Add(Ball(1f, 2f, 8), Shaped(sx * 0.13f, 0.03f, sz, new Vector3(0.04f, 0.025f, 0.05f)), skin);
                p.Add(Cyl(0.08f, 0.07f, 10), 0, 0.2f, -0.01f, PackMat(new Color(0.72f, 0.58f, 0.34f)));
                p.Add(Ring(0.07f, 0.085f, 12), At(0, 0.235f, -0.01f), strap);
                break;
            }
            default: // a hare with saddlebags
            {
                var fur = PackMat(new Color(0.62f, 0.5f, 0.38f));
                var pale = PackMat(new Color(0.9f, 0.86f, 0.78f));
                p.Add(Ball(1f, 2f, 12), Shaped(0, 0.12f, -0.02f, new Vector3(0.09f, 0.09f, 0.15f)), fur);          // body
                p.Add(Ball(1f, 2f, 10), Shaped(0, 0.2f, 0.13f, new Vector3(0.06f, 0.06f, 0.07f)), fur);            // head
                foreach (float sx in new[] { -1f, 1f })
                {
                    p.Add(Capsule(0.018f, 0.16f, 6), At(sx * 0.025f, 0.31f, 0.1f, -0.35f, 0, sx * 0.2f), fur);        // ears
                    p.Add(Ball(1f, 2f, 8), Shaped(sx * 0.055f, 0.045f, -0.08f, new Vector3(0.03f, 0.04f, 0.07f)), fur); // haunches
                    MeshKit.Soft(p, 0.06f, 0.09f, 0.12f, 0.025f, sx * 0.1f, 0.11f, -0.03f, bag);                      // saddlebags
                }
                p.Add(Ball(0.035f), 0, 0.14f, -0.17f, pale);                                                         // tail
                p.Add(Box(0.2f, 0.015f, 0.04f), 0, 0.205f, -0.03f, strap);                                          // strap over the back
                break;
            }
        }
        return Compose(p);
    }
}
