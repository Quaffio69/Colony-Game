using System.Numerics;
using Colony.Core.Agents;
using Colony.Core.World;

namespace Colony.Core;

/// <summary>
/// What each colony has seen of the land: one bit per cell of 16x16 columns (a chunk column), set round its colonists
/// and folk as they go and round its landing when it is founded. The world is generated whole; this only says what a
/// colony's player is shown (the fog of war, <see cref="FogOfWar"/>), so the rules never read it. Saved with the game.
/// Civilizations keep none (they know their lands).
/// </summary>
public sealed class Exploration
{
    public const int Shift = Chunk.Shift, Cell = 1 << Shift;
    /// <summary>Ticks between looks round the colonists and folk.</summary>
    public const int Interval = 10;
    /// <summary>How far (tiles) a colonist, folk on the move, a hall and a new colony's landing are seen round.</summary>
    public const int ColonistReach = 48, FolkReach = 24, HallReach = 32, LandingReach = 96;

    private int _cx, _cy, _words;
    private readonly ulong[]?[] _seen = new ulong[Faction.Max][];
    private readonly int[] _counts = new int[Faction.Max];

    /// <summary>Raised with (faction, cell x, cell y) for each cell a colony sees for the first time. For views.</summary>
    public event Action<int, int, int>? Explored;
    /// <summary>Raised when a colony starts keeping track (founded, or an old save loaded): views put up its fog.</summary>
    public event Action<int>? Began;

    public int CellsX => _cx;
    public int CellsY => _cy;

    private void Size(VoxelWorld world)
    {
        if (_cx != 0) return;
        _cx = (world.Width + Cell - 1) >> Shift;
        _cy = (world.Depth + Cell - 1) >> Shift;
        _words = (_cx * _cy + 63) >> 6;
    }

    /// <summary>Whether a colony keeps track of what it has seen (colonies do from their founding; civilizations never).</summary>
    public bool Tracks(int faction) => (uint)faction < Faction.Max && _seen[faction] != null;

    /// <summary>Cells a colony has seen.</summary>
    public int Count(int faction) => Tracks(faction) ? _counts[faction] : 0;

    /// <summary>Whether a colony has seen a cell (true for one that keeps no track, and off the map).</summary>
    public bool Seen(int faction, int cx, int cy)
    {
        if ((uint)faction >= Faction.Max || _seen[faction] is not { } bits || (uint)cx >= (uint)_cx || (uint)cy >= (uint)_cy) return true;
        int i = cy * _cx + cx;
        return (bits[i >> 6] >> (i & 63) & 1) != 0;
    }

    /// <summary>Whether a colony has seen the cell holding a column.</summary>
    public bool SeenAt(int faction, int x, int y) => Seen(faction, x >> Shift, y >> Shift);

    /// <summary>Starts a colony's record (nothing seen yet).</summary>
    public void Begin(VoxelWorld world, int faction)
    {
        Size(world);
        if (Tracks(faction)) return;
        _seen[faction] = new ulong[_words];
        _counts[faction] = 0;
        Began?.Invoke(faction);
    }

    /// <summary>Sees every cell whose middle lies within <paramref name="reach"/> tiles (plus half a cell) of a column.</summary>
    public void Reveal(int faction, int x, int y, int reach)
    {
        if (!Tracks(faction)) return;
        var bits = _seen[faction]!;
        int r = reach + Cell / 2;
        long r2 = (long)r * r;
        int cx0 = Math.Max(0, (x - r) >> Shift), cx1 = Math.Min(_cx - 1, (x + r) >> Shift);
        int cy0 = Math.Max(0, (y - r) >> Shift), cy1 = Math.Min(_cy - 1, (y + r) >> Shift);
        for (int cy = cy0; cy <= cy1; cy++)
        {
            long dy = (cy << Shift) + Cell / 2 - y;
            for (int cx = cx0; cx <= cx1; cx++)
            {
                long dx = (cx << Shift) + Cell / 2 - x;
                if (dx * dx + dy * dy > r2) continue;
                int i = cy * _cx + cx;
                ulong m = 1UL << (i & 63);
                if ((bits[i >> 6] & m) != 0) continue;
                bits[i >> 6] |= m;
                _counts[faction]++;
                Explored?.Invoke(faction, cx, cy);
            }
        }
    }

    /// <summary>
    /// Every <see cref="Interval"/> ticks: colonies (not civilizations) look round their colonists, their halls and their
    /// folk on the move. A colony seen for the first time (just founded, or from a save that kept no record) also sees round
    /// its landing. Only sets bits, so the order of looks doesn't matter.
    /// </summary>
    internal void Tick(ColonySim sim)
    {
        if (sim.Tick % Interval != 0) return;
        Size(sim.World);
        var factions = sim.Factions;
        BeginAll(sim);
        for (int f = 0; f < factions.Count && f < Faction.Max; f++)
        {
            var fac = factions[f];
            if (fac.IsCiv || !Tracks(f)) continue;
            if (sim.Tick % (Interval * 10) == 0)
            {
                foreach (var d in fac.Folk.Districts) RevealRoom(f, d.Room);
                foreach (var (cell, _, _, _) in fac.Folk.Movers()) Reveal(f, cell.X, cell.Y, FolkReach);
            }
        }
        foreach (var c in sim.Colonists)
            if (!c.IsCaptive && (uint)c.Faction < (uint)factions.Count && !factions[c.Faction].IsCiv)
                Reveal(c.Faction, c.Position.X, c.Position.Y, ColonistReach);
    }

    /// <summary>Starts the record of each colony that has a landing or colonists and keeps none yet, seeing round its
    /// landing and halls (a new game calls it once generated, a load once loaded, so the first frame has its fog).</summary>
    public void BeginAll(ColonySim sim)
    {
        var factions = sim.Factions;
        for (int f = 0; f < factions.Count && f < Faction.Max; f++)
        {
            var fac = factions[f];
            if (fac.IsCiv || Tracks(f)) continue;
            if (fac.Landing is null && !HasColonist(sim, f)) continue;
            Begin(sim.World, f);
            if (fac.Landing is { } l) Reveal(f, l.X, l.Y, LandingReach);
            foreach (var d in fac.Folk.Districts) RevealRoom(f, d.Room);
            foreach (var s in fac.Folk.Sites) RevealRoom(f, s.Room);
            foreach (var c in sim.Colonists)
                if (c.Faction == f && !c.IsCaptive) Reveal(f, c.Position.X, c.Position.Y, ColonistReach);
        }
    }

    private static bool HasColonist(ColonySim sim, int faction)
    {
        foreach (var c in sim.Colonists)
            if (c.Faction == faction && !c.IsCaptive) return true;
        return false;
    }

    private void RevealRoom(int faction, Industry.Room room)
    {
        if (room.Cells.Count == 0) return;
        var (lo, hi) = Agents.Folk.Box(room);
        Reveal(faction, (lo.X + hi.X) / 2, (lo.Y + hi.Y) / 2, HallReach + Math.Max(hi.X - lo.X, hi.Y - lo.Y) / 2);
    }

    internal void SnapSave(BinaryWriter w)
    {
        int n = 0;
        for (int f = 0; f < Faction.Max; f++) if (_seen[f] != null) n++;
        w.Write(n);
        w.Write(_cx); w.Write(_cy);
        for (int f = 0; f < Faction.Max; f++)
        {
            if (_seen[f] is not { } bits) continue;
            w.Write(f);
            foreach (ulong b in bits) w.Write(b);
        }
    }

    internal void SnapLoad(BinaryReader r, VoxelWorld world)
    {
        int n = r.ReadInt32();
        int cx = r.ReadInt32(), cy = r.ReadInt32();
        Size(world);
        bool fits = cx == _cx && cy == _cy; // a record of another size (a hand-built world loaded onto another) is dropped:
        int words = (cx * cy + 63) >> 6;     // BeginAll then sees round each colony's people again
        for (int k = 0; k < n; k++)
        {
            int f = r.ReadInt32();
            var bits = new ulong[words];
            int count = 0;
            for (int i = 0; i < bits.Length; i++) { bits[i] = r.ReadUInt64(); count += BitOperations.PopCount(bits[i]); }
            if (!fits) continue;
            _seen[f] = bits;
            _counts[f] = count;
        }
    }
}
