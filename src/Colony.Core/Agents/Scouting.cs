using Colony.Core.Navigation;
using Colony.Core.World;

namespace Colony.Core.Agents;

/// <summary>A levy party sent to scout the land (<see cref="Scouting"/>).</summary>
public sealed class ScoutParty
{
    public int Id { get; internal set; }
    public int Faction { get; internal set; }
    /// <summary>Its levies (colonist ids), the fallen struck off.</summary>
    public List<int> Members { get; } = new();
    /// <summary>How many set out.</summary>
    public int Size { get; internal set; }
    /// <summary>Where it set out from and comes back to.</summary>
    public TilePos Home { get; internal set; }
    /// <summary>Where it is making for now (null: none yet).</summary>
    public TilePos? Goal { get; internal set; }
    /// <summary>On its way home.</summary>
    public bool Homeward { get; internal set; }
    public long Since { get; internal set; }
    /// <summary>Cells its colony had seen when it set out (what it has mapped is the difference).</summary>
    public int SeenAtStart { get; internal set; }
    /// <summary>Places it made for.</summary>
    public int Legs { get; internal set; }
    // Not getting nearer its goal: checks in a row, and how far off it was.
    internal int Stalls, LastDistance = int.MaxValue;
    /// <summary>Goals it gave up on (exploration cells, packed y * cells x + x): not tried again.</summary>
    internal List<int> Tried { get; } = new();
}

/// <summary>
/// Scouting parties (docs/design/combat.md, Scouting): a colony sends some of its levies (<see cref="Commands.SendScouts"/>)
/// off across the land nobody of it has seen yet (<see cref="Exploration"/>). Every <see cref="Balance.ScoutCheckTicks"/>
/// the party makes for the nearest unseen ground it can walk to (of the nearest, the furthest from home: it pushes out),
/// and its levies, drafted, march there together (seeing round themselves as colonists do), fighting what attacks them.
/// It turns home after <see cref="Balance.ScoutDays"/> days, when half of it is down, when recalled, or when nothing unseen
/// lies within reach; home, it disbands and its levies stand at ease at their halls. Deterministic: parties in order, goals
/// by fixed scans of the colony's record.
/// </summary>
public sealed class Scouting
{
    private readonly List<ScoutParty> _parties = new();
    private int _next = 1;

    public IReadOnlyList<ScoutParty> Parties => _parties;
    /// <summary>Bumps when a party sets out, turns home or ends (for views).</summary>
    public int Version { get; private set; }

    /// <summary>The party a colonist scouts with, or null.</summary>
    public ScoutParty? PartyOf(int colonist)
    {
        foreach (var p in _parties)
            if (p.Members.Contains(colonist)) return p;
        return null;
    }

    public bool IsScout(int colonist) => _parties.Count > 0 && PartyOf(colonist) is not null;

    /// <summary>Levies of a colony free to scout: standing, not captive, not on a party; those at ease first, then by id.</summary>
    public List<Colonist> Available(ColonySim sim, int faction) =>
        sim.Colonists.Where(c => c.Faction == faction && c.IsLevy && !c.Dead && !c.Downed && !c.IsCaptive && !c.Bound && !IsScout(c.Id))
            .OrderBy(c => c.AtEase ? 0 : 1).ThenBy(c => c.Id).ToList();

    /// <summary>Sends up to <paramref name="size"/> of a colony's levies to scout. Returns what happened.</summary>
    internal string Send(ColonySim sim, int faction, int size)
    {
        if ((uint)faction >= (uint)sim.Factions.Count || sim.Factions[faction].IsCiv) return "No such colony";
        if (size <= 0) return "A party needs someone in it";
        var free = Available(sim, faction);
        if (free.Count == 0) return "No levies free to scout: raise a levy at a hall first";
        sim.Exploration.Begin(sim.World, faction); // (a colony keeps a record from its founding; a hand-built one starts here)
        var members = free.Take(size).ToList();
        var lead = members[0];
        var party = new ScoutParty
        {
            Id = _next++, Faction = faction, Size = members.Count, Since = sim.Tick, SeenAtStart = sim.Exploration.Count(faction),
            Home = sim.Factions[faction].Folk.Muster(sim, lead.LevyOf, 0) ?? lead.Position,
        };
        foreach (var c in members)
        {
            party.Members.Add(c.Id);
            c.AtEase = false;
        }
        _parties.Add(party);
        Version++;
        Plan(sim, party);
        if (party.Homeward)
        {
            Disband(sim, party);
            return "Nothing unseen the levies can walk to";
        }
        sim.Announce($"{members.Count} {(members.Count == 1 ? "levy sets" : "levies set")} out to scout the land", faction);
        return $"Scouting party of {members.Count} sets out";
    }

    /// <summary>Calls a party (or, -1, every party of the colony) home.</summary>
    internal string Recall(ColonySim sim, int faction, int party)
    {
        int n = 0;
        foreach (var p in _parties)
        {
            if (p.Faction != faction || p.Homeward || (party >= 0 && p.Id != party)) continue;
            TurnHome(sim, p, null);
            n++;
        }
        return n == 0 ? "No scouting party out" : n == 1 ? "The scouts are called home" : $"{n} scouting parties called home";
    }

    internal void Tick(ColonySim sim)
    {
        if (_parties.Count == 0) return;
        for (int i = 0; i < _parties.Count; i++)
        {
            var p = _parties[i];
            if ((sim.Tick + p.Id) % Balance.ScoutCheckTicks != 0) continue;
            Check(sim, p);
        }
        if (_parties.RemoveAll(p => p.Members.Count == 0) > 0) Version++;
    }

    private void Check(ColonySim sim, ScoutParty p)
    {
        // The fallen, the carried off and those gone home are struck off.
        p.Members.RemoveAll(id => ById(sim, id) is not { } c || c.Dead || c.Faction != p.Faction || c.IsCaptive || !c.IsLevy);
        if (p.Members.Count == 0)
        {
            sim.Announce("A scouting party is lost: none of it came back", p.Faction);
            Version++;
            return;
        }
        var standing = p.Members.Select(id => ById(sim, id)!).Where(c => !c.Downed).ToList();
        if (!p.Homeward)
        {
            if (2 * standing.Count < p.Size) TurnHome(sim, p, "the scouts have lost half their number and turn back");
            else if (sim.Tick - p.Since >= (long)Balance.ScoutDays * Balance.Day) TurnHome(sim, p, "the scouts have been out long enough and turn for home");
        }
        if (standing.Count == 0) return; // they lie where they fell; any who get up go on
        var lead = standing[0];
        if (p.Homeward)
        {
            if (Near(lead.Position, p.Home, 4)) { Disband(sim, p); return; }
            Order(sim, p, standing, p.Home);
            return;
        }
        if (p.Goal is { } goal)
        {
            int d = Math.Max(Math.Abs(goal.X - lead.Position.X), Math.Abs(goal.Y - lead.Position.Y));
            if (d < p.LastDistance) { p.LastDistance = d; p.Stalls = 0; }
            else p.Stalls++;
            if (d <= 4) p.Goal = null;
            else if (p.Stalls >= Balance.ScoutStalls)
            {
                p.Tried.Add(Pack(sim, goal)); // no way on there: try elsewhere
                p.Goal = null;
            }
        }
        if (p.Goal is null) Plan(sim, p);
        if (!p.Homeward && p.Goal is { } g) Order(sim, p, standing, g);
    }

    /// <summary>The party's next goal: unseen ground near its leader it can walk to, or home when there is none.</summary>
    private void Plan(ColonySim sim, ScoutParty p)
    {
        var lead = p.Members.Select(id => ById(sim, id)).FirstOrDefault(c => c is { Downed: false });
        if (lead is null) return;
        if (Frontier(sim, p, lead) is { } goal)
        {
            p.Goal = goal;
            p.Legs++;
            p.Stalls = 0;
            p.LastDistance = int.MaxValue;
            return;
        }
        TurnHome(sim, p, "the scouts find nothing more they can reach and turn for home");
    }

    /// <summary>
    /// Of the unseen exploration cells within <see cref="Balance.ScoutRange"/> cells of the leader, in rings outward, the first
    /// ring holding any it can walk to (a standing cell on the ground there in its walkable component); of that ring the one
    /// furthest from home (ties: scan order).
    /// </summary>
    private static TilePos? Frontier(ColonySim sim, ScoutParty p, Colonist lead)
    {
        var ex = sim.Exploration;
        int component = sim.Connectivity.ComponentOf(lead.Position);
        if (component < 0 || !ex.Tracks(p.Faction)) return null;
        int lx = lead.Position.X >> Exploration.Shift, ly = lead.Position.Y >> Exploration.Shift;
        for (int r = 1; r <= Balance.ScoutRange; r++)
        {
            TilePos? best = null;
            long bestFar = -1;
            for (int cy = ly - r; cy <= ly + r; cy++)
            for (int cx = lx - r; cx <= lx + r; cx++)
            {
                if (Math.Max(Math.Abs(cx - lx), Math.Abs(cy - ly)) != r || (uint)cx >= (uint)ex.CellsX || (uint)cy >= (uint)ex.CellsY) continue;
                if (ex.Seen(p.Faction, cx, cy) || p.Tried.Contains(cy * ex.CellsX + cx)) continue;
                if (Ground(sim, cx, cy, component) is not { } at) continue;
                long far = (long)(at.X - p.Home.X) * (at.X - p.Home.X) + (long)(at.Y - p.Home.Y) * (at.Y - p.Home.Y);
                if (far > bestFar) (best, bestFar) = (at, far);
            }
            if (best is not null) return best;
        }
        return null;
    }

    private static readonly (int X, int Y)[] Samples = [(8, 8), (4, 4), (12, 4), (4, 12), (12, 12)];

    /// <summary>A standing cell on the land of an exploration cell in a walkable component (null: none of a few looked at).</summary>
    private static TilePos? Ground(ColonySim sim, int cx, int cy, int component)
    {
        var w = sim.World;
        foreach (var (sx, sy) in Samples)
        {
            int x = (cx << Exploration.Shift) + sx * Exploration.Cell / 16, y = (cy << Exploration.Shift) + sy * Exploration.Cell / 16;
            if (x >= w.Width || y >= w.Depth) continue;
            int z = w.GroundLevel(x, y) + 1;
            if (z <= 0 || z >= w.Height) continue;
            var at = new TilePos(x, y, z);
            if (Movement.IsStandable(w, at) && sim.Connectivity.ComponentOf(at) == component) return at;
        }
        return null;
    }

    private static int Pack(ColonySim sim, TilePos p) => (p.Y >> Exploration.Shift) * sim.Exploration.CellsX + (p.X >> Exploration.Shift);

    /// <summary>Sends the party's levies on their feet to a spot: a loose knot round it (as a squad's formation).</summary>
    private static void Order(ColonySim sim, ScoutParty p, List<Colonist> standing, TilePos goal)
    {
        var spots = Commands.SquadMove.Formation(sim, goal, standing.Count);
        for (int i = 0; i < standing.Count; i++)
        {
            standing[i].ScoutLeg = (byte)(p.Homeward ? 2 : 1);
            standing[i].OrderMove(spots.Count > 0 ? spots[i % spots.Count] : goal);
        }
    }

    private void TurnHome(ColonySim sim, ScoutParty p, string? why)
    {
        p.Homeward = true;
        p.Goal = p.Home;
        Version++;
        if (why is not null) sim.Announce($"{char.ToUpperInvariant(why[0])}{why[1..]}", p.Faction);
    }

    /// <summary>Home: the party breaks up, its levies at ease at their halls.</summary>
    private void Disband(ColonySim sim, ScoutParty p)
    {
        int mapped = Math.Max(0, sim.Exploration.Count(p.Faction) - p.SeenAtStart);
        foreach (var id in p.Members)
            if (ById(sim, id) is { } c) { c.ScoutLeg = 0; c.StandAtEase(sim); }
        if (p.Legs > 0) sim.Announce($"The scouts are home ({p.Members.Count} of {p.Size}): {mapped} stretches of land newly mapped", p.Faction);
        p.Members.Clear();
        Version++;
    }

    private static bool Near(TilePos a, TilePos b, int d) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)) <= d && Math.Abs(a.Z - b.Z) <= 3;

    private static Colonist? ById(ColonySim sim, int id)
    {
        foreach (var c in sim.Colonists)
            if (c.Id == id) return c;
        return null;
    }

    // ---- Snapshot (version 53) -------------------------------------------------------------------------------------

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(_next);
        w.Write(_parties.Count);
        foreach (var p in _parties)
        {
            w.Write(p.Id); w.Write(p.Faction); w.Write(p.Size);
            Net.SnapIO.Write(w, p.Home);
            w.Write(p.Goal.HasValue);
            if (p.Goal is { } g) Net.SnapIO.Write(w, g);
            w.Write(p.Homeward); w.Write(p.Since); w.Write(p.SeenAtStart); w.Write(p.Legs); w.Write(p.Stalls); w.Write(p.LastDistance);
            w.Write(p.Members.Count);
            foreach (var m in p.Members) w.Write(m);
            w.Write(p.Tried.Count);
            foreach (var t in p.Tried) w.Write(t);
        }
    }

    internal void SnapLoad(BinaryReader r)
    {
        _next = r.ReadInt32();
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            var p = new ScoutParty { Id = r.ReadInt32(), Faction = r.ReadInt32(), Size = r.ReadInt32(), Home = Net.SnapIO.ReadPos(r) };
            p.Goal = r.ReadBoolean() ? Net.SnapIO.ReadPos(r) : null;
            p.Homeward = r.ReadBoolean(); p.Since = r.ReadInt64(); p.SeenAtStart = r.ReadInt32(); p.Legs = r.ReadInt32();
            p.Stalls = r.ReadInt32(); p.LastDistance = r.ReadInt32();
            int m = r.ReadInt32();
            for (int k = 0; k < m; k++) p.Members.Add(r.ReadInt32());
            int t = r.ReadInt32();
            for (int k = 0; k < t; k++) p.Tried.Add(r.ReadInt32());
            _parties.Add(p);
        }
    }

    /// <summary>For the state hash: each party's id, members, goal and leg.</summary>
    internal long Hash()
    {
        long h = _next;
        foreach (var p in _parties)
        {
            h = h * 31 + p.Id;
            h = h * 31 + (p.Homeward ? 1 : 0);
            if (p.Goal is { } g) h = h * 31 + g.X * 7919L + g.Y * 31L + g.Z;
            foreach (var m in p.Members) h = h * 31 + m;
        }
        return h;
    }
}
