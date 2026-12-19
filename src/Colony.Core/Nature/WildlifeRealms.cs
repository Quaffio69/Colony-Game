using Colony.Core.Agents;
using Colony.Core.Navigation;
using Colony.Core.Procedural;
using Colony.Core.World;

namespace Colony.Core.Nature;

/// <summary>
/// The animals of the other layers (docs/design/wildlife.md, realms): the deep caverns, the abyss at the bottom of the world and
/// the sky islands. Each kind keeps to its layer (a ravager on a raid excepted) and comes only where a colony's people are in
/// that layer: dig deep and the deep things come. Fliers fly: besides walking they move through open air in any direction.
/// </summary>
public sealed partial class Wildlife
{
    // ---- Where a cell is ----------------------------------------------------------------------------------------------

    /// <summary>Under thick rock: at least <see cref="Balance.DeepRock"/> solid cells in the <see cref="Balance.DeepLook"/> levels over
    /// it (a house's roof, a tree or an overhang is not the deep; a mine well into the hill is).</summary>
    internal static bool Underground(VoxelWorld w, TilePos p)
    {
        int solid = 0, top = Math.Min(w.Height - 1, p.Z + Balance.DeepLook);
        for (int z = p.Z + 1; z <= top; z++)
            if (w.IsSolid(p.X, p.Y, z) && ++solid >= Balance.DeepRock) return true;
        return false;
    }

    /// <summary>The first level over the abyss in a column: the deepest cavern layer's band and all below it (in a world without
    /// cavern layers, <see cref="Balance.AbyssLevels"/> over the bedrock). A stand-in until the abyss is a layer of its own.</summary>
    internal static int AbyssTop(VoxelWorld w, int x, int y) =>
        w.Geology is { CavernLayers.Length: > 0 } g ? g.CavernLayers[^1] + Chunk.Size
        : (w.Geology?.BedrockTop(x, y) ?? 0) + Balance.AbyssLevels;

    /// <summary>In the sky's layer: on or over an island (not under it), or in the open air at the islands' height.</summary>
    internal static bool InSky(VoxelWorld w, TilePos p)
    {
        if (w.Sky is not { } sky) return false;
        int bottom = sky.BottomAt(p.X, p.Y);
        return bottom != int.MaxValue ? p.Z >= bottom : p.Z >= sky.Level - Balance.SkyAirBelow;
    }

    /// <summary>The layer a cell is in.</summary>
    public static AnimalRealm RealmAt(ColonySim sim, TilePos p)
    {
        var w = sim.World;
        if (InSky(w, p)) return AnimalRealm.Sky;
        if (!Underground(w, p)) return AnimalRealm.Surface;
        return p.Z < AbyssTop(w, p.X, p.Y) ? AnimalRealm.Abyss : AnimalRealm.Caverns;
    }

    /// <summary>Whether a kind may be at a cell by its layer: the land's kinds anywhere out of the sky (and its caves), the caverns'
    /// anywhere below thick rock, the abyss's only in the abyss, the sky's only in the sky.</summary>
    internal static bool FitsRealm(ColonySim sim, AnimalKind k, TilePos p) => k.Realm switch
    {
        AnimalRealm.Surface => !InSky(sim.World, p),
        AnimalRealm.Caverns => Underground(sim.World, p),
        AnimalRealm.Abyss => p.Z < AbyssTop(sim.World, p.X, p.Y) && Underground(sim.World, p),
        _ => InSky(sim.World, p),
    };

    // ---- Flight ---------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A flier's moves through the air, on top of its walking ones: to the 8 cells round it, straight up and down, and up or
    /// down beside it, wherever the air is open and dry. Never through a roof, past a wall's end or into water.
    /// </summary>
    private static void Flights(ColonySim sim, TilePos p, List<(TilePos To, float Cost)> moves)
    {
        var w = sim.World;
        for (int dz = -1; dz <= 1; dz++)
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
        {
            bool diag = dx != 0 && dy != 0, flat = dz == 0;
            if (dx == 0 && dy == 0 && flat || diag && !flat) continue;
            var q = new TilePos(p.X + dx, p.Y + dy, p.Z + dz);
            if (!Movement.IsOpen(w, q.X, q.Y, q.Z) || q.Z <= 0 || sim.Water.Level(q) >= 1) continue;
            // Going up leaves through the top of this cell, going down enters through the top of the one below.
            if (dz > 0 && (w.Roofed(p.X, p.Y, p.Z) || !Movement.IsOpen(w, p.X, p.Y, p.Z + 1))) continue;
            if (dz < 0 && (w.Roofed(q.X, q.Y, q.Z) || !Movement.IsOpen(w, q.X, q.Y, p.Z))) continue;
            // Across, at the upper of the two levels.
            int lz = Math.Max(p.Z, q.Z);
            var from = new TilePos(p.X, p.Y, lz);
            var to = new TilePos(q.X, q.Y, lz);
            if (diag)
            {
                var a = new TilePos(p.X + dx, p.Y, lz);
                var b = new TilePos(p.X, p.Y + dy, lz);
                if (!Movement.IsOpen(w, a.X, a.Y, lz) || !Movement.IsOpen(w, b.X, b.Y, lz) ||
                    Movement.EdgeBlocks(w, from, a) || Movement.EdgeBlocks(w, a, to) || Movement.EdgeBlocks(w, from, b) || Movement.EdgeBlocks(w, b, to)) continue;
            }
            else if ((dx != 0 || dy != 0) && Movement.EdgeBlocks(w, from, to)) continue;
            float cost = dx == 0 && dy == 0 ? Balance.FlyVertical : diag ? Balance.FlyFlat * 1.414f : flat ? Balance.FlyFlat : Balance.FlyFlat * 1.5f;
            moves.Add((q, cost));
        }
    }

    /// <summary>A flier aloft with nothing to do comes down: to the ground under it, or (over a void) toward its range.</summary>
    private bool Alight(ColonySim sim, Animal a)
    {
        if (!a.Kind.Flies || Movement.IsStandable(sim.World, a.Position)) return false;
        var w = sim.World;
        for (int z = a.Position.Z - 1; z >= Math.Max(1, a.Position.Z - 48); z--)
        {
            if (!Movement.IsOpen(w, a.Position.X, a.Position.Y, z)) break;
            var q = new TilePos(a.Position.X, a.Position.Y, z);
            if (Movement.IsStandable(w, q)) return StepToward(sim, a, q, 1f, path: false);
        }
        return StepToward(sim, a, a.Home, 1f, path: false);
    }

    /// <summary>Where something dropped by an animal at a cell comes to rest: the first standable cell at or under it.</summary>
    internal static TilePos Grounded(ColonySim sim, TilePos p)
    {
        var w = sim.World;
        for (int z = p.Z; z >= Math.Max(1, p.Z - 64); z--)
        {
            var q = new TilePos(p.X, p.Y, z);
            if (Movement.IsStandable(w, q)) return q;
            if (!Movement.IsOpen(w, p.X, p.Y, z)) break;
        }
        return p;
    }

    // ---- Coming in: the other layers' animals, round people who are in them ------------------------------------------

    /// <summary>How many groups a layer carries round someone in it.</summary>
    private static int RealmTarget(AnimalRealm realm) => realm switch
    {
        AnimalRealm.Caverns => Balance.CaveGroupsNear,
        AnimalRealm.Abyss => Balance.AbyssGroupsNear,
        AnimalRealm.Sky => Balance.SkyGroupsNear,
        _ => 0,
    };

    /// <summary>Groups (leaders) of a layer's kinds round a spot (within the round across and <see cref="Balance.RealmRoundUp"/> up or down).</summary>
    private int RealmGroups(TilePos at, AnimalRealm realm)
    {
        int n = 0;
        foreach (var a in _animals)
            if (a.Leads && !a.Dead && !a.Gone && !a.Kind.IsRavager && a.Kind.Realm == realm &&
                Math.Max(Math.Abs(a.Position.X - at.X), Math.Abs(a.Position.Y - at.Y)) <= Balance.AnimalRound + 2 && Math.Abs(a.Position.Z - at.Z) <= Balance.RealmRoundUp) n++;
        return n;
    }

    /// <summary>A roaming kind of a layer, weighted by rarity and abundance; null if the layer has none.</summary>
    private static AnimalKind? PickRealmKind(AnimalRealm realm, float roll)
    {
        float total = 0;
        foreach (var k in Animals.All) total += RealmWeight(k, realm);
        if (total <= 0) return null;
        float pick = roll * total;
        foreach (var k in Animals.All)
        {
            float wgt = RealmWeight(k, realm);
            if (wgt > 0 && (pick -= wgt) < 0) return k;
        }
        return null;
    }

    private static float RealmWeight(AnimalKind k, AnimalRealm realm) =>
        k.Realm != realm || k.IsRavager ? 0 : RarityWeight(k.Rarity) * Abundance(k);

    /// <summary>
    /// A group of a layer's kind (or of <paramref name="only"/>) a little way round a spot (<paramref name="min"/> to
    /// <paramref name="max"/> tiles across, within <see cref="Balance.RealmRoundUp"/> levels), on a standable cell of that layer no
    /// nearer than <paramref name="min"/> to anyone: in the caverns and the abyss on open cave floor, in the sky on an island.
    /// </summary>
    private List<Animal>? TrySpawnRealm(ColonySim sim, TilePos centre, AnimalRealm realm, int min, int max, int salt, AnimalKind? only = null, int count = -1)
    {
        var w = sim.World;
        long t = sim.Tick;
        for (int attempt = 0; attempt < 8; attempt++)
        {
            float angle = Roll(t, salt, attempt, 0x69) * MathF.Tau;
            float dist = min + Roll(t, salt, attempt, 0x6a) * (max - min);
            int x = centre.X + (int)MathF.Round(MathF.Cos(angle) * dist), y = centre.Y + (int)MathF.Round(MathF.Sin(angle) * dist);
            if (x < 2 || y < 2 || x >= w.Width - 2 || y >= w.Depth - 2) continue;
            TilePos? cell = null;
            if (realm == AnimalRealm.Sky)
            {
                int top = w.Sky?.TopAt(x, y) ?? -1;
                if (top < 0) continue;
                var p = new TilePos(x, y, top + 1);
                if (Movement.IsStandable(w, p)) cell = p;
            }
            else
                // Down the column from over the spot to under it: the first open floor of the layer.
                for (int z = Math.Min(w.Height - 2, centre.Z + Balance.RealmRoundUp); z >= Math.Max(1, centre.Z - Balance.RealmRoundUp); z--)
                {
                    var p = new TilePos(x, y, z);
                    if (!Movement.IsStandable(w, p) || sim.Water.Level(p) >= 2 || RealmAt(sim, p) != realm) continue;
                    cell = p;
                    break;
                }
            if (cell is not { } at || sim.Rooms.RoomAt(at) is not null) continue;
            bool near = false;
            foreach (var c in sim.Colonists)
                if (!c.Dead && Dist(c.Position, at) < min - 4) { near = true; break; }
            if (near) continue;
            var kind = only ?? PickRealmKind(realm, Roll(t, salt, attempt, 0x6b));
            if (kind is null) return null;
            int n = count > 0 ? count : kind.GroupMin + (int)(Roll(t, salt, attempt, 0x6c) * (kind.GroupMax - kind.GroupMin + 1));
            var group = SpawnGroup(sim, kind, at, Math.Min(n, kind.GroupMax));
            if (group.Count > 0)
            {
                Log(sim, $"{(group.Count > 1 ? $"{group.Count} {kind.Plural}" : kind.A)} came out of the {RealmName(realm)} at {at.X},{at.Y},{at.Z}, {(int)dist} tiles out");
                return group;
            }
        }
        return null;
    }

    internal static string RealmName(AnimalRealm realm) => realm switch
    {
        AnimalRealm.Caverns => "deep", AnimalRealm.Abyss => "abyss", AnimalRealm.Sky => "sky", _ => "land",
    };

    /// <summary>Each colonist's layer, for the spawner and for wandering off: (realm, 4-tile cell) pairs where people are.</summary>
    private readonly HashSet<long> _realmPresence = new();

    private static long RealmCell(AnimalRealm realm, TilePos p) => ((long)realm << 56) | ((long)(p.X >> 2) << 28) | (uint)(p.Y >> 2);

    /// <summary>A layer's animal is gone once nobody is in its layer within the round: the deep things don't linger under a colony
    /// that has gone back up. Order doesn't matter: it only finds whether one is near.</summary>
    private bool NobodyInRealm(Animal a)
    {
        foreach (long cell in _realmPresence)
        {
            if ((AnimalRealm)(cell >> 56) != a.Kind.Realm) continue;
            int x = (int)((cell >> 28) & 0xfffffff) * 4 + 2, y = (int)(cell & 0xfffffff) * 4 + 2;
            if (Math.Max(Math.Abs(a.Position.X - x), Math.Abs(a.Position.Y - y)) <= Balance.AnimalDespawn + 2) return false;
        }
        return true;
    }

    /// <summary>A layer some of a colony's people are in now (the deepest first: the abyss, then the caverns, then the sky), or the
    /// surface; with the one of them who is there.</summary>
    private static (AnimalRealm Realm, Colonist? Who) DeepestRealm(ColonySim sim, int faction)
    {
        Colonist? caverns = null, sky = null;
        foreach (var c in sim.Colonists)
        {
            if (c.Faction != faction || !Quarry(sim, c)) continue;
            switch (RealmAt(sim, c.Position))
            {
                case AnimalRealm.Abyss: return (AnimalRealm.Abyss, c);
                case AnimalRealm.Caverns: caverns ??= c; break;
                case AnimalRealm.Sky: sky ??= c; break;
            }
        }
        return caverns != null ? (AnimalRealm.Caverns, caverns) : sky != null ? (AnimalRealm.Sky, sky) : (AnimalRealm.Surface, null);
    }
}
