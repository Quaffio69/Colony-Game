using Colony.Core.Agents;
using Colony.Core.Navigation;
using Colony.Core.World;

namespace Colony.Core.Orders;

/// <summary>Where a dowsing stands: asked for, the dowser at the spot with the rods out (waiting on the player's reading), or read.</summary>
public enum DowseStage : byte { Asked, Waiting, Read }

/// <summary>One haze a reading left: a lode (ore, minerals, gems) or a hollow (a cave nobody has seen), roughly where.</summary>
public readonly record struct Haze(TilePos Cell, bool Hollow, byte Size, byte Strength);

/// <summary>
/// A dowsing (docs/design/world.md, Dowsing): the player clicks an underground spot with the dowsing rods, a colonist walks
/// there and holds the rods out, the player plays the reading (the game's minigame) and its score, with the dowser's
/// Dowsing skill, sets how sharp the hazes it leaves are: yellow for lodes, blue for hollows, all round the spot, above
/// and below. The rods feel the strongest pull (<see cref="PullX"/>..): the minigame's answer.
/// </summary>
public sealed class Dowsing
{
    public int Id { get; internal init; }
    public int Faction { get; internal init; }
    /// <summary>Where the dowser stands.</summary>
    public TilePos Cell { get; internal init; }
    public DowseStage Stage { get; internal set; }
    /// <summary>The colonist walking there or holding the rods (-1: nobody yet).</summary>
    public int Worker { get; internal set; } = -1;
    /// <summary>When it was asked for, then when the dowser got there, then when it was read.</summary>
    public long Since { get; internal set; }
    /// <summary>The strongest pull the rods feel at the spot (a sum of lode cells over distance; 0,0,0: none), set on arrival.</summary>
    public int PullX { get; internal set; }
    public int PullY { get; internal set; }
    public int PullZ { get; internal set; }
    /// <summary>How far the reading reaches (cells), set on arrival from the dowser's skill.</summary>
    public int Radius { get; internal set; }
    /// <summary>The reading's score (0..100; read only).</summary>
    public int Score { get; internal set; }
    /// <summary>How sharp the hazes are (0..100: the score and the dowser's skill).</summary>
    public int Precision { get; internal set; }
    /// <summary>What the reading found (read only).</summary>
    public List<Haze> Hazes { get; } = new();
    /// <summary>Lode and hollow hazes counted when read.</summary>
    public int Lodes { get; internal set; }
    public int Hollows { get; internal set; }
    /// <summary>The grade of the colony's rods when the dowser got there (<see cref="Dowsings.Grade"/>: 1 caves only, 2 ore
    /// too, 3 chartered), set on arrival.</summary>
    public int Grade { get; internal set; } = Dowsings.MaxGrade;
    /// <summary>Whether these rods feel ore (attuned rods and better: plain rods feel only caves nobody has seen).</summary>
    public bool FeelsOre => Grade >= 2;
}

public sealed class Dowsings
{
    private readonly List<Dowsing> _all = new();
    private int _next = 1;
    /// <summary>The best rods each colony has made, by faction (0 none, 1 dowsing rods, 2 attuned rods; 3: chartered by a
    /// dev command whatever its nobles).</summary>
    private readonly List<byte> _made = new();

    public const int MaxGrade = 3;
    public IReadOnlyList<Dowsing> All => _all;
    /// <summary>Bumped on every change a view draws (a reading, a stage, a grade of rods).</summary>
    public int Version { get; private set; }

    public Dowsing? ById(int id) => _all.Find(d => d.Id == id);

    // ---- The grades of the rods (docs/design/world.md, Dowsing: the rods come a grade at a time) -------------------------

    private static readonly Lazy<(Items.ItemType Rods, Items.ItemType Attuned)> RodItems =
        new(() => (Industry.Catalog.Item("dowsing_rods"), Industry.Catalog.Item("attuned_rods")));
    public static Items.ItemType RodsItem => RodItems.Value.Rods;
    public static Items.ItemType AttunedItem => RodItems.Value.Attuned;

    /// <summary>The best rods a colony has made (0..2; 3 set by the dev command).</summary>
    public int Made(int faction) => (uint)faction < (uint)_made.Count ? _made[faction] : 0;

    /// <summary>
    /// The grade of a colony's rods: 0 none (no dowsing yet), 1 once it has made a pair of dowsing rods (caves only, a short
    /// reach), 2 once it has made attuned rods (farther, ore too), 3 while, on top of that, a noble of
    /// <see cref="Balance.DowseCharterTier"/> or higher holds a title (the surveyors chartered: the full reach, sharper).
    /// </summary>
    public int Grade(ColonySim sim, int faction)
    {
        int made = Made(faction);
        if (made >= MaxGrade) return MaxGrade;
        if (made == 2 && Chartered(sim, faction)) return MaxGrade;
        return made;
    }

    /// <summary>Whether a noble of the charter's tier holds a title in the colony.</summary>
    public static bool Chartered(ColonySim sim, int faction)
    {
        foreach (var t in sim.Nobility.All)
            if (t.Faction == faction && t.Held && t.Tier >= Balance.DowseCharterTier) return true;
        return false;
    }

    /// <summary>Why a colony can't dowse yet (null: it can), and how to get there.</summary>
    public string? Locked(ColonySim sim, int faction) =>
        Grade(sim, faction) > 0 ? null : $"No {RodsItem.Def.NameIn(RaceOf(sim, faction)).ToLowerInvariant()} yet: make a pair at a Forge's anvil (copper and planks)";

    /// <summary>What the next grade of rods wants (null: the rods are at their best).</summary>
    public string? NextGrade(ColonySim sim, int faction)
    {
        int race = RaceOf(sim, faction);
        return Grade(sim, faction) switch
        {
            0 => $"make {RodsItem.Def.NameIn(race).ToLowerInvariant()} at a Forge's anvil: caves within {Balance.DowseReach[1]} paces",
            1 => $"make {AttunedItem.Def.NameIn(race).ToLowerInvariant()} at an alchemist's attunement circle: {Balance.DowseReach[2]} paces, and ore felt",
            2 => $"hold a noble title of the {Ordinal(Balance.DowseCharterTier)} tier to charter the surveyors: {Balance.DowseReach[3]} paces, sharper readings",
            _ => null,
        };
    }

    private static string Ordinal(int n) => n switch { 1 => "first", 2 => "second", 3 => "third", 4 => "fourth", _ => "fifth" };

    private static int RaceOf(ColonySim sim, int faction) => (uint)faction < (uint)sim.Factions.Count ? sim.Factions[faction].Race : 0;

    /// <summary>A colony made goods (a worker's batch or a guild's): the first rods of a grade raise its rods to it.</summary>
    internal void Produced(ColonySim sim, int faction, Items.ItemType item)
    {
        int grade = item == RodsItem ? 1 : item == AttunedItem ? 2 : 0;
        if (grade == 0 || faction < 0 || Made(faction) >= grade) return;
        SetMade(faction, grade);
        string name = item.Def.NameIn(RaceOf(sim, faction));
        sim.Announce(grade == 1
            ? $"The first {name.ToLowerInvariant()} are made: a miner can read the rods under the rock (Orders, Digging): caves nobody has seen within {Balance.DowseReach[1]} paces."
            : $"The first {name.ToLowerInvariant()} are made: readings reach {Balance.DowseReach[2]} paces and feel ore as well as caves.", faction, EventKind.Good);
    }

    private void SetMade(int faction, int grade)
    {
        while (_made.Count <= faction) _made.Add(0);
        _made[faction] = (byte)grade;
        Version++;
    }

    /// <summary>The dev command's grade: the colony's rods set (3: chartered whatever its nobles; 0: no rods).</summary>
    internal void DevSetGrade(int faction, int grade)
    {
        if (faction < 0) return;
        SetMade(faction, Math.Clamp(grade, 0, MaxGrade));
    }

    /// <summary>Why a dowsing can't be asked for here (null: it can): it is underground work, on ground a walker stands on.</summary>
    public static string? Problem(VoxelWorld world, TilePos cell)
    {
        if (!world.InBounds(cell)) return "Off the map";
        if (!Movement.IsStandable(world, cell)) return "The rods need ground to stand on: click a floor someone can walk to";
        if (world.LayerOf(cell.X, cell.Y, cell.Z) != VoxelWorld.LayerDeep) return "The rods are for under the rock: open sky drowns their pull";
        return null;
    }

    internal Dowsing Ask(ColonySim sim, TilePos cell, int faction)
    {
        var d = new Dowsing { Id = _next++, Faction = faction, Cell = cell, Since = sim.Tick };
        _all.Add(d);
        Version++;
        return d;
    }

    internal void Cancel(Dowsing d)
    {
        _all.Remove(d);
        Version++;
    }

    internal void Claim(Dowsing d, int colonist)
    {
        d.Worker = colonist;
        Version++;
    }

    /// <summary>The dowser left it (gone to eat, hurt, called off): someone walks there again later.</summary>
    internal void Release(Dowsing d, int colonist)
    {
        if (d.Worker != colonist || d.Stage == DowseStage.Read) return;
        d.Worker = -1;
        d.Stage = DowseStage.Asked;
        Version++;
    }

    /// <summary>The dowser is at the spot with the rods out: the pull is felt, the reading waits on the player.</summary>
    internal void Arrive(ColonySim sim, Dowsing d, Colonist dowser)
    {
        d.Stage = DowseStage.Waiting;
        d.Since = sim.Tick;
        d.Grade = Math.Max(1, Grade(sim, d.Faction));
        d.Radius = Balance.DowseReach[d.Grade] + dowser.SkillLevel(SkillBook.Dowsing);
        (d.PullX, d.PullY, d.PullZ) = Pull(sim.World, d.Cell, d.Radius, ore: d.FeelsOre);
        Version++;
        sim.Announce($"{dowser.Name} holds out the dowsing rods: the reading is ready.", dowser, EventKind.News);
    }

    /// <summary>The strongest pull at a spot: lode cells within the radius (<paramref name="ore"/>; else the open cells of caves
    /// nobody has seen, all plain rods feel), each weighed by its nearness (a nearer one
    /// pulls harder), summed as a direction. Whole numbers: the same on every machine.</summary>
    public static (int X, int Y, int Z) Pull(VoxelWorld world, TilePos at, int radius, bool ore = true)
    {
        long sx = 0, sy = 0, sz = 0;
        // A cave cell nobody has seen (a world that tracks none: any open cell under the surface).
        bool tracks = world.UnseenCells > 0;
        bool Hollow(int x, int y, int z) => tracks ? world.IsUnseen(x, y, z) : !TileInfo.IsSolid(world.Get(x, y, z)) && z < world.SurfaceLevel(x, y);
        int r2 = radius * radius;
        for (int z = Math.Max(0, at.Z - radius); z <= Math.Min(world.Height - 1, at.Z + radius); z++)
            for (int y = Math.Max(0, at.Y - radius); y <= Math.Min(world.Depth - 1, at.Y + radius); y++)
                for (int x = Math.Max(0, at.X - radius); x <= Math.Min(world.Width - 1, at.X + radius); x++)
                {
                    int dx = x - at.X, dy = y - at.Y, dz = z - at.Z, d2 = dx * dx + dy * dy + dz * dz;
                    if (d2 > r2 || d2 == 0 || (ore ? !TileInfo.IsMineral(world.Get(x, y, z)) : !Hollow(x, y, z))) continue;
                    int weight = 4096 / (d2 + 4);
                    sx += dx * weight; sy += dy * weight; sz += dz * weight;
                }
        return ((int)Math.Clamp(sx, int.MinValue, int.MaxValue), (int)Math.Clamp(sy, int.MinValue, int.MaxValue), (int)Math.Clamp(sz, int.MinValue, int.MaxValue));
    }

    /// <summary>The player's reading came in (or the rods waited too long): the hazes are laid down and the dowser goes back
    /// to work, a lesson the better for the reading (none for a spot already read nearby: no easy ways up).</summary>
    internal string Read(ColonySim sim, Dowsing d, int score)
    {
        if (d.Stage != DowseStage.Waiting) return "The dowser isn't holding the rods there yet";
        var dowser = d.Worker >= 0 ? sim.Colonists.FirstOrDefault(c => c.Id == d.Worker) : null;
        int level = dowser?.SkillLevel(SkillBook.Dowsing) ?? 0;
        d.Score = Math.Clamp(score, 0, 100);
        d.Precision = Math.Clamp(d.Score * 4 / 5 + level * 2 + 4 + (d.Grade >= MaxGrade ? Balance.DowseCharterSharp : 0), 5, 100);
        bool fresh = !_all.Any(o => o != d && o.Faction == d.Faction && o.Stage == DowseStage.Read && Near(o.Cell, d.Cell, Math.Max(4, o.Radius / 2)));
        Survey(sim, d);
        d.Stage = DowseStage.Read;
        d.Since = sim.Tick;
        Version++;
        if (dowser is not null) dowser.FinishDowse(sim, fresh ? Balance.XpDowse * (0.3f + 0.7f * d.Score / 100f) : 0f);
        d.Worker = -1;
        // Old readings fade from the colony's maps: the newest few are kept.
        int kept = 0;
        for (int i = _all.Count - 1; i >= 0; i--)
            if (_all[i].Faction == d.Faction && _all[i].Stage == DowseStage.Read && ++kept > Balance.DowseKept) { _all.RemoveAt(i); }
        string what = (d.Lodes, d.Hollows) switch
        {
            (0, 0) => "nothing stirs the rods",
            (_, 0) => $"{d.Lodes} glints of ore",
            (0, _) => $"{d.Hollows} hollows",
            _ => $"{d.Lodes} glints of ore and {d.Hollows} hollows",
        };
        string sharp = d.Precision >= 75 ? "sharp" : d.Precision >= 45 ? "fair" : "hazy";
        string who = dowser?.Name ?? "The dowser";
        string hint = d.Lodes + d.Hollows > 0 ? "" : d.FeelsOre ? ": deeper rock holds more" : ": caves are few near the surface, try deeper";
        string msg = $"{who}'s reading ({sharp}): {what} within {d.Radius} paces{hint}{(fresh ? "" : " (read here before: nothing new learned)")}.";
        sim.Announce(msg, d.Faction, d.Lodes + d.Hollows > 0 ? EventKind.Good : EventKind.News, dowser?.Id ?? -1, d.Cell);
        return msg;
    }

    private static bool Near(TilePos a, TilePos b, int r) =>
        (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) + (a.Z - b.Z) * (a.Z - b.Z) <= r * r;

    /// <summary>
    /// The hazes of a reading: the sphere round the spot cut into blocks, each block with a lode cell (or enough hollow
    /// cells nobody has seen) left as a haze, its place shaken by how hazy the reading is. A sharp reading uses small blocks
    /// near the dowser; far off, and on a poor reading, the blocks are coarser.
    /// </summary>
    internal static void Survey(ColonySim sim, Dowsing d)
    {
        var world = sim.World;
        d.Hazes.Clear();
        d.Lodes = d.Hollows = 0;
        int p = d.Precision, radius = d.Radius;
        int near = p >= 80 ? 2 : p >= 55 ? 3 : p >= 30 ? 4 : 6;
        bool tracksUnseen = world.UnseenCells > 0;
        // Open ground the colony can walk to from the dowser (the shaft dug to get there, its galleries) is no hollow to find:
        // a playtest's every reading found the shaft it came down.
        int known = sim.Connectivity.ComponentOf(d.Cell);
        bool Known(int x, int y, int z)
        {
            if (known < 0) return false;
            var c = new TilePos(x, y, z);
            if (sim.Connectivity.ComponentOf(c) == known) return true;
            var below = c.Offset(0, 0, -1); // the air over a reachable floor (a tall gallery, a channel)
            return below.Z >= 0 && !TileInfo.IsSolid(world.Get(below)) && sim.Connectivity.ComponentOf(below) == known;
        }
        var surface = new Dictionary<int, int>(); // column top, by packed x/y (a cache: never enumerated)
        int Surface(int x, int y)
        {
            int key = y * world.Width + x;
            if (!surface.TryGetValue(key, out int s)) surface[key] = s = world.SurfaceLevel(x, y);
            return s;
        }
        // Three rings: inside a third of the radius at the near block size, then twice and four times that (far off a reading
        // is coarse, and that many cells would be too many hazes to draw).
        int r1 = radius / 3, r2 = radius * 2 / 3;
        for (int ring = 0; ring < 3; ring++)
        {
            int size = near << ring;
            int shake = (100 - p) * size / 140; // cells a haze may sit off its block's middle
            int lo = -radius - size, hi = radius + size;
            for (int bz = lo; bz <= hi; bz += size)
                for (int by = lo; by <= hi; by += size)
                    for (int bx = lo; bx <= hi; bx += size)
                    {
                        int cx = bx + size / 2, cy = by + size / 2, cz = bz + size / 2, c2 = cx * cx + cy * cy + cz * cz;
                        if (c2 > radius * radius) continue;
                        int isRing = c2 <= r1 * r1 ? 0 : c2 <= r2 * r2 ? 1 : 2;
                        if (isRing != ring) continue;
                        int ore = 0, hollow = 0, cells = 0;
                        for (int z = bz; z < bz + size; z++)
                            for (int y = by; y < by + size; y++)
                                for (int x = bx; x < bx + size; x++)
                                {
                                    int wx = d.Cell.X + x, wy = d.Cell.Y + y, wz = d.Cell.Z + z;
                                    if (!world.InBounds(wx, wy, wz)) continue;
                                    cells++;
                                    var t = world.Get(wx, wy, wz);
                                    if (TileInfo.IsMineral(t)) ore++;
                                    else if (!TileInfo.IsSolid(t) && wz < Surface(wx, wy) && (!tracksUnseen || world.IsUnseen(wx, wy, wz)) && !Known(wx, wy, wz)) hollow++;
                                }
                        if (cells == 0) continue;
                        var mid = new TilePos(d.Cell.X + cx, d.Cell.Y + cy, d.Cell.Z + cz);
                        if (ore > 0 && d.FeelsOre) Add(d, Shaken(mid, shake, d.Id, 1), false, size, ore * 255 * 3 / cells, world);
                        if (hollow >= 2 && hollow * 8 >= cells) Add(d, Shaken(mid, shake, d.Id, 2), true, size, hollow * 255 / cells, world);
                        if (d.Hazes.Count >= Balance.DowseMaxHazes) return;
                    }
        }
    }

    private static void Add(Dowsing d, TilePos at, bool hollow, int size, int strength, VoxelWorld world)
    {
        at = new TilePos(Math.Clamp(at.X, 0, world.Width - 1), Math.Clamp(at.Y, 0, world.Depth - 1), Math.Clamp(at.Z, 0, world.Height - 1));
        d.Hazes.Add(new Haze(at, hollow, (byte)size, (byte)Math.Clamp(strength, 40, 255)));
        if (hollow) d.Hollows++; else d.Lodes++;
    }

    private static TilePos Shaken(TilePos p, int shake, int id, int salt)
    {
        if (shake <= 0) return p;
        int span = shake * 2 + 1;
        int Off(int axis) => (int)(Procedural.Noise.Hash(p.X * 31 + p.Y, p.Z * 17 + axis, id * 7 + salt, 5113) * span) - shake;
        return p.Offset(Off(0), Off(1), Off(2));
    }

    /// <summary>Each tick: a reading left waiting too long is taken anyway (a rough one), so a dowser never stands forever.</summary>
    internal void Tick(ColonySim sim)
    {
        if (_all.Count == 0 || sim.Tick % 20 != 0) return;
        for (int i = _all.Count - 1; i >= 0; i--)
        {
            var d = _all[i];
            if (d.Stage == DowseStage.Waiting && sim.Tick - d.Since >= Balance.DowseWaitTicks) Read(sim, d, Balance.DowseUnheededScore);
        }
    }

    /// <summary>After a load: nobody is walking to or standing at a dowsing (tasks are not saved); the asked ones wait again.</summary>
    internal void Settle()
    {
        foreach (var d in _all)
        {
            d.Worker = -1;
            if (d.Stage == DowseStage.Waiting) d.Stage = DowseStage.Asked;
        }
    }

    internal long Hash()
    {
        long h = _all.Count;
        foreach (var d in _all)
            h = h * 1000003 + d.Id * 31L + d.Cell.X * 7 + d.Cell.Y * 13 + d.Cell.Z * 3 + (int)d.Stage * 5 + d.Worker * 11 + d.Score * 17 + d.Hazes.Count * 19 + d.PullX + d.PullY * 3 + d.PullZ * 5 + d.Grade * 23;
        for (int i = 0; i < _made.Count; i++) h = h * 31 + _made[i];
        return h;
    }

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(_next);
        w.Write(_all.Count);
        foreach (var d in _all)
        {
            w.Write(d.Id); w.Write(d.Faction); Net.SnapIO.Write(w, d.Cell); w.Write((byte)d.Stage); w.Write(d.Worker); w.Write(d.Since);
            w.Write(d.PullX); w.Write(d.PullY); w.Write(d.PullZ); w.Write(d.Radius); w.Write(d.Score); w.Write(d.Precision);
            w.Write(d.Lodes); w.Write(d.Hollows);
            w.Write(d.Hazes.Count);
            foreach (var z in d.Hazes) { Net.SnapIO.Write(w, z.Cell); w.Write(z.Hollow); w.Write(z.Size); w.Write(z.Strength); }
            w.Write((byte)d.Grade);
        }
        w.Write(_made.Count); // snapshot 94: the rods each colony has made, and each dowsing's grade
        foreach (var g in _made) w.Write(g);
    }

    internal void SnapLoad(BinaryReader r)
    {
        _all.Clear();
        _next = r.ReadInt32();
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            var d = new Dowsing { Id = r.ReadInt32(), Faction = r.ReadInt32(), Cell = Net.SnapIO.ReadPos(r) };
            d.Stage = (DowseStage)r.ReadByte(); d.Worker = r.ReadInt32(); d.Since = r.ReadInt64();
            d.PullX = r.ReadInt32(); d.PullY = r.ReadInt32(); d.PullZ = r.ReadInt32(); d.Radius = r.ReadInt32(); d.Score = r.ReadInt32(); d.Precision = r.ReadInt32();
            d.Lodes = r.ReadInt32(); d.Hollows = r.ReadInt32();
            int h = r.ReadInt32();
            for (int k = 0; k < h; k++) d.Hazes.Add(new Haze(Net.SnapIO.ReadPos(r), r.ReadBoolean(), r.ReadByte(), r.ReadByte()));
            if (!Net.SnapIO.Before(94)) d.Grade = r.ReadByte();
            _all.Add(d);
        }
        _made.Clear();
        if (!Net.SnapIO.Before(94)) { int m = r.ReadInt32(); for (int i = 0; i < m; i++) _made.Add(r.ReadByte()); }
        else for (int i = 0; i < 16; i++) _made.Add(2); // a colony of an older save kept the rods it had (they needed nothing then)
        Version++;
    }
}
