using Colony.Core.Navigation;
using Colony.Core.Procedural;
using Colony.Core.World;

namespace Colony.Core.Nature;

/// <summary>
/// Roaming (docs/design/wildlife.md): the land's animals live all over the map as <see cref="Roamer"/>s, groups that are only
/// a kind, a head count and a place until someone is near. Every <see cref="Balance.RoamEvery"/> ticks each walks a stretch of
/// its leg (grazers wander from pasture to pasture in their biomes, predators follow the herds, ravagers keep well away from
/// the colonies); within <see cref="Balance.AnimalRound"/> of a colony's people, out of sight, it comes out as animals, which
/// roam on through and, once they wander off, fold back into it (the slain are gone for good). New groups come in out of
/// sight while the map holds fewer than it did at first, and groups grow now and then.
/// <para><b>Scent</b>: each colony draws the ravagers more each day (more with more people, and with the blood of what it
/// slays); at 1 the nearest ravagers (never more than the colony can stand) catch it, announced, and travel to fall on it.</para>
/// <para>Deterministic: roamers move in id order, rolls are hashes of the tick and ids, and the presence set is only ever
/// asked how near the nearest is.</para>
/// </summary>
public sealed partial class Wildlife
{
    private readonly List<Roamer> _roamers = new();
    private readonly Dictionary<int, Roamer> _roamerById = new();
    private readonly List<float> _scent = new();
    private readonly List<TilePos> _hearts = new();
    private readonly HashSet<int> _outIds = new();
    private int _nextRoamer;
    private bool _roamSeeded;
    private int _roamTarget, _ravagerTarget;
    // The presence cells' bounds (columns), for a quick "nobody near" before the cells are looked at.
    private int _pMinX, _pMinY, _pMaxX = -1, _pMaxY = -1;

    /// <summary>Every roaming group on the map, in the order they move.</summary>
    public IReadOnlyList<Roamer> Roamers => _roamers;
    public Roamer? RoamerById(int id) => _roamerById.TryGetValue(id, out var r) ? r : null;

    /// <summary>A colony's scent (the ravagers come at 1).</summary>
    public float ScentOf(int faction) => faction < _scent.Count ? _scent[faction] : Balance.ScentStart;

    private void EnsureScent(int faction)
    {
        while (_scent.Count <= faction) _scent.Add(Balance.ScentStart);
    }

    /// <summary>Blood draws the ravagers: an animal slain by a colony's people adds to its scent (more for a bigger one).</summary>
    private void Blood(int faction, AnimalKind k)
    {
        if (faction < 0) return;
        EnsureScent(faction);
        _scent[faction] += Balance.ScentBlood * k.Size switch { AnimalSize.Large => 1f, AnimalSize.Medium => 0.5f, _ => 0.25f };
    }

    /// <summary>For tests: a roaming group of a kind at a column (it moves from the next roam on).</summary>
    internal Roamer AddRoamer(ColonySim sim, AnimalKind kind, int count, int x, int y)
    {
        _roamSeeded = true; // (a hand-placed world: no others)
        var r = new Roamer(_nextRoamer++, kind, count, x, y) { MovedAt = sim.Tick };
        _roamers.Add(r);
        _roamerById[r.Id] = r;
        return r;
    }

    /// <summary>For tests: sets a colony's scent.</summary>
    internal void SetScent(int faction, float scent)
    {
        EnsureScent(faction);
        _scent[faction] = scent;
    }

    // ---- The land -----------------------------------------------------------------------------------------------------

    /// <summary>Dry land a group can be on (from the terrain where there is one; a margin off the map's edge).</summary>
    private static bool Land(ColonySim sim, int x, int y)
    {
        var w = sim.World;
        if (x < 3 || y < 3 || x >= w.Width - 3 || y >= w.Depth - 3) return false;
        if (sim.Terrain is { } t && t.Width == w.Width && t.Depth == w.Depth)
        {
            int i = y * t.Width + x;
            return t.Water[i] == 0 && t.Kind[i] == SurfaceKind.Land;
        }
        int g = w.GroundLevel(x, y);
        return g >= 0 && sim.Water.Level(new TilePos(x, y, g + 1)) < 2;
    }

    private static int Cheb(int ax, int ay, int bx, int by) => Math.Max(Math.Abs(ax - bx), Math.Abs(ay - by));

    /// <summary>How far the nearest of the colonies' people is (columns; int.MaxValue: nobody). Order-free over the set.</summary>
    private int NearestPresence(int x, int y)
    {
        int best = int.MaxValue;
        foreach (long cell in _presence)
        {
            int d = Cheb(x, y, (int)(cell >> 32) * 4 + 2, (int)(uint)cell * 4 + 2);
            if (d < best) best = d;
        }
        return best;
    }

    /// <summary>How far the nearest colony's heart is (int.MaxValue: none).</summary>
    private int NearestHeart(int x, int y, out TilePos heart)
    {
        int best = int.MaxValue;
        heart = default;
        foreach (var h in _hearts)
        {
            int d = Cheb(x, y, h.X, h.Y);
            if (d < best) (best, heart) = (d, h);
        }
        return best;
    }

    /// <summary>Whether a ravager (not on a scent) keeps out of a spot: too near a colony's heart or people.</summary>
    private bool TooNearForRavagers(int x, int y) =>
        NearestHeart(x, y, out _) < Balance.RavagerShy || NearestPresence(x, y) < Balance.RavagerShy;

    // ---- Seeding and regrowth ---------------------------------------------------------------------------------------------

    /// <summary>The map's roaming groups, all over its land (as many as each biome carries), and its ravagers well away from
    /// the colonies.</summary>
    private void SeedRoamers(ColonySim sim)
    {
        var w = sim.World;
        Hearts(sim);
        long area = (long)w.Width * w.Depth;
        // (a save from before roaming already has its animals round the colonies: no second lot there)
        bool loaded = _animals.Count > 0;
        int tries = (int)(area * 6 / (Balance.RoamArea * 5)), placed = 0;
        for (int i = 0; i < tries; i++)
        {
            int x = (int)(Noise.Hash(i, 0, 0x5e11, sim.Terrain?.Seed ?? 0) * w.Width), y = (int)(Noise.Hash(i, 1, 0x5e11, sim.Terrain?.Seed ?? 0) * w.Depth);
            if (!Land(sim, x, y) || loaded && !FarFromEveryone(new TilePos(x, y, 0))) continue;
            if (Noise.Hash(i, 2, 0x5e11, 0) * 1.2f >= Richness(BiomeAt(sim, x, y))) continue;
            if (NewRoamer(sim, x, y, ravager: false, i) is not null) placed++;
        }
        _roamTarget = placed;
        _ravagerTarget = (int)Math.Max(2, area / Balance.RavagerRoamArea);
        for (int i = 0, n = 0; i < _ravagerTarget * 6 && n < _ravagerTarget; i++)
        {
            int x = (int)(Noise.Hash(i, 3, 0x5e12, sim.Terrain?.Seed ?? 0) * w.Width), y = (int)(Noise.Hash(i, 4, 0x5e12, sim.Terrain?.Seed ?? 0) * w.Depth);
            if (!Land(sim, x, y) || TooNearForRavagers(x, y) && i < _ravagerTarget * 5) continue;
            if (NewRoamer(sim, x, y, ravager: true, i) is not null) n++;
        }
        _roamSeeded = true;
        Log(sim, $"{_roamers.Count} groups roam the map ({_roamTarget} target, {_ravagerTarget} ravager groups)");
    }

    /// <summary>A new roaming group at a spot, of a kind its land carries (a ravager or not); null if none lives there.</summary>
    private Roamer? NewRoamer(ColonySim sim, int x, int y, bool ravager, int salt)
    {
        var at = new TilePos(x, y, 0);
        float roll = Roll(sim.Tick, salt, x * 31 + y, 0x5e13);
        var kind = ravager ? PickRavager(sim, at, roll) : PickKind(sim, at, roll);
        if (kind is null) return null;
        int count = kind.GroupMin + (int)(Roll(sim.Tick, salt, y * 31 + x, 0x5e14) * (kind.GroupMax - kind.GroupMin + 1));
        var r = new Roamer(_nextRoamer++, kind, Math.Clamp(count, 1, kind.GroupMax), x, y) { MovedAt = sim.Tick };
        _roamers.Add(r);
        _roamerById[r.Id] = r;
        return r;
    }

    /// <summary>A ravager kind for a spot (the land's by its biome; mythic ones rarer still), weighted by rarity.</summary>
    private static AnimalKind? PickRavager(ColonySim sim, TilePos at, float roll)
    {
        var biome = BiomeAt(sim, at.X, at.Y);
        float total = 0;
        foreach (var k in Animals.All) total += RavagerWeight(k, biome);
        if (total <= 0) return null;
        float pick = roll * total;
        foreach (var k in Animals.All)
        {
            float wgt = RavagerWeight(k, biome);
            if (wgt > 0 && (pick -= wgt) < 0) return k;
        }
        return null;
    }

    private static float RavagerWeight(AnimalKind k, Biome biome) =>
        !k.IsRavager || k.Realm != AnimalRealm.Surface || Array.IndexOf(k.Biomes, biome) < 0 ? 0 : RarityWeight(k.Rarity) * (k.Rarity == AnimalRarity.Mythic ? 6 : 1);

    /// <summary>Once a day: groups grow now and then; new ones come in out of sight where the map has lost some.</summary>
    private void Regrow(ColonySim sim)
    {
        long t = sim.Tick;
        var w = sim.World;
        int land = 0, ravagers = 0;
        foreach (var r in _roamers)
        {
            if (r.Kind.IsRavager) ravagers++;
            else land++;
            if (!r.Out && r.Drawn < 0 && r.Count < r.Kind.GroupMax && Roll(t, r.Id, 0, 0x5e15) < Balance.RoamBreed) r.Count++;
        }
        Hearts(sim);
        int add = land < _roamTarget ? Math.Min(_roamTarget - land, Math.Max(1, (int)MathF.Round(_roamTarget * Balance.RoamRegrow))) : 0;
        for (int i = 0; i < add * 4 && add > 0; i++)
        {
            int x = (int)(Roll(t, i, 0, 0x5e16) * w.Width), y = (int)(Roll(t, i, 1, 0x5e16) * w.Depth);
            if (!Land(sim, x, y) || NearestPresence(x, y) < Balance.AnimalRound + 20) continue; // (they come in out of sight)
            if (NewRoamer(sim, x, y, ravager: false, 0x700 + i) is not null) add--;
        }
        if (ravagers < _ravagerTarget)
            for (int i = 0; i < 6; i++)
            {
                int x = (int)(Roll(t, i, 2, 0x5e16) * w.Width), y = (int)(Roll(t, i, 3, 0x5e16) * w.Depth);
                if (Land(sim, x, y) && !TooNearForRavagers(x, y) && NewRoamer(sim, x, y, ravager: true, 0x800 + i) is not null) break;
            }
    }

    // ---- Moving -------------------------------------------------------------------------------------------------------

    /// <summary>Each playing colony's heart (where it is: <see cref="Anchor"/>).</summary>
    private void Hearts(ColonySim sim)
    {
        _hearts.Clear();
        foreach (var f in sim.Factions)
        {
            if (f.IsCiv) continue;
            foreach (var c in sim.Colonists)
                if (c.Faction == f.Id && IsPlayers(sim, c)) { _hearts.Add(Anchor(sim, f.Id)); break; }
        }
    }

    /// <summary>Every <see cref="Balance.RoamEvery"/> ticks: each group not out walks a stretch of its leg (a drawn one makes
    /// for the colony it smells), and one that comes near a colony's people, out of sight, comes out as animals.
    /// <paramref name="first"/>: the world's first look, when those already near come out (nobody was watching).</summary>
    private void Roam(ColonySim sim, bool first)
    {
        long t = sim.Tick;
        Hearts(sim);
        int n = _roamers.Count;
        for (int i = 0; i < n; i++)
        {
            var r = _roamers[i];
            if (r.Out) continue; // (its animals carry it)
            r.FromX = r.X;
            r.FromY = r.Y;
            r.MovedAt = t;
            if (r.Drawn >= 0)
            {
                FollowScent(sim, r);
                continue;
            }
            int step = r.Kind.IsRavager || r.Kind.IsPredator ? Balance.RoamPredatorStep : Balance.RoamStep;
            bool shy = r.Kind.IsRavager && TooNearForRavagers(r.X, r.Y);
            if (Cheb(r.X, r.Y, r.ToX, r.ToY) <= step || shy && TooNearForRavagers(r.ToX, r.ToY)) NewLeg(sim, r, away: shy);
            Walk(sim, r, r.ToX, r.ToY, step);
            if (!r.Kind.IsRavager && t >= r.RestUntil && !FarFromEveryone(new TilePos(r.X, r.Y, 0))) ComeOut(sim, r, first);
        }
    }

    /// <summary>A stretch toward a spot over land (a ravager not on a scent never nearer a colony than it keeps); blocked
    /// (water, a colony), it picks a new leg and stays put this time.</summary>
    private void Walk(ColonySim sim, Roamer r, int tx, int ty, int step)
    {
        int dx = tx - r.X, dy = ty - r.Y;
        int d = Math.Max(Math.Abs(dx), Math.Abs(dy));
        if (d == 0) return;
        int x = r.X, y = r.Y;
        if (d <= step) (x, y) = (tx, ty);
        else
        {
            x += (int)MathF.Round(dx * step / (float)d);
            y += (int)MathF.Round(dy * step / (float)d);
        }
        bool ok = Land(sim, x, y);
        // Never into the ground round buildings or within sight of the colonies' people (only a picture there, that nobody
        // could click: it comes out farther off); one already there walks on out.
        if (ok && RoamerShuns(sim, r, x, y) && !RoamerShuns(sim, r, r.X, r.Y)) ok = false;
        if (ok && r.Kind.IsRavager && TooNearForRavagers(x, y))
            ok = NearestHeart(x, y, out _) >= NearestHeart(r.X, r.Y, out _) && NearestPresence(x, y) >= NearestPresence(r.X, r.Y); // (only away)
        if (!ok)
        {
            NewLeg(sim, r, away: r.Kind.IsRavager);
            return;
        }
        r.X = x;
        r.Y = y;
    }

    /// <summary>
    /// The group's next leg: a hungry predator group heads for a herd it could take (even near a colony: drawn there by
    /// something); otherwise somewhere 30 to 90 tiles off in its own biomes, a predator not near a colony's heart and a ravager
    /// far from any colony (<paramref name="away"/>: and farther from the people than it is). Nothing suits: it stays.
    /// </summary>
    private void NewLeg(ColonySim sim, Roamer r, bool away = false)
    {
        long t = sim.Tick;
        var k = r.Kind;
        if (k.IsPredator && !away && Roll(t, r.Id, 9, 0x5e17) < 0.6f && PreyFor(sim, r) is { } prey)
        {
            (r.ToX, r.ToY) = (prey.X, prey.Y);
            return;
        }
        int nearHeart = NearestHeart(r.X, r.Y, out var heart);
        int nearPeople = away ? NearestPresence(r.X, r.Y) : 0;
        float awayAngle = MathF.Atan2(r.Y - heart.Y, r.X - heart.X);
        for (int k2 = 0; k2 < 8; k2++)
        {
            // (going away: within a third of a turn of straight away from the nearest heart)
            float angle = away && nearHeart < int.MaxValue ? awayAngle + (Roll(t, r.Id, k2, 0x5e18) - 0.5f) * 2.1f : Roll(t, r.Id, k2, 0x5e18) * MathF.Tau;
            float dist = Balance.RoamLegMin + Roll(t, r.Id, k2, 0x5e19) * (Balance.RoamLegMax - Balance.RoamLegMin);
            int x = r.X + (int)MathF.Round(MathF.Cos(angle) * dist), y = r.Y + (int)MathF.Round(MathF.Sin(angle) * dist);
            if (!Land(sim, x, y)) continue;
            // (its biomes, mostly: after a few tries any land does, or it would never get off a strip of the wrong country)
            if (k2 < 5 && k.Biomes.Length > 0 && Array.IndexOf(k.Biomes, BiomeAt(sim, x, y)) < 0) continue;
            if (k.IsRavager && TooNearForRavagers(x, y) && !away) continue;
            if (away && NearestPresence(x, y) <= nearPeople && nearPeople < int.MaxValue) continue;
            if (k.IsPredator && NearestHeart(x, y, out _) < Balance.PredatorShy) continue;
            if (NearBuilt(sim, x, y)) continue; // (clear of buildings)
            (r.ToX, r.ToY) = (x, y);
            return;
        }
        (r.ToX, r.ToY) = (r.X, r.Y);
    }

    /// <summary>The nearest roaming group a predator group could take (prey no bigger than one size up: it hunts as a pack),
    /// within <see cref="Balance.PredatorFollow"/> (not among buildings).</summary>
    private Roamer? PreyFor(ColonySim sim, Roamer hunter)
    {
        Roamer? best = null;
        int bestD = Balance.PredatorFollow + 1;
        int reach = hunter.Kind.Size == AnimalSize.Small ? 0 : (int)hunter.Kind.Size + (hunter.Kind.GroupMax >= 3 ? 1 : 0);
        foreach (var o in _roamers)
        {
            if (o == hunter || !o.Kind.IsPrey || (int)o.Kind.Size > reach) continue;
            int d = Cheb(o.X, o.Y, hunter.X, hunter.Y);
            if (d < bestD && !NearBuilt(sim, o.X, o.Y)) (best, bestD) = (o, d);
        }
        return best;
    }

    /// <summary>The group comes out as animals where it is (out of sight of everyone; else it waits for the next move).</summary>
    private void ComeOut(ColonySim sim, Roamer r, bool first)
    {
        var w = sim.World;
        int min = first ? 18 : Balance.RoamOutMin;
        foreach (var c in sim.Colonists)
            if (IsPlayers(sim, c) && Cheb(c.Position.X, c.Position.Y, r.X, r.Y) < min) return;
        var group = SpawnAt(sim, r, r.X, r.Y);
        if (group is null)
        {
            NewLeg(sim, r);
            return;
        }
        Log(sim, $"{(group.Count > 1 ? $"{group.Count} {r.Kind.Plural}" : r.Kind.A)} came to {r.X},{r.Y} ({Biomes.Name(BiomeAt(sim, r.X, r.Y))}), roaming");
    }

    /// <summary>The roamer's animals at a column, each carrying its id; null if there is no ground for them there.</summary>
    private List<Animal>? SpawnAt(ColonySim sim, Roamer r, int x, int y)
    {
        var w = sim.World;
        int g = w.GroundLevel(x, y);
        if (g < 0) return null;
        var p = new TilePos(x, y, g + 1);
        if (!Movement.IsStandable(w, p) || sim.Water.Level(p) >= 2 || sim.Rooms.RoomAt(p) is not null || sim.Rooms.RoomAt(p.Offset(0, 0, -1)) is not null) return null;
        var group = SpawnGroup(sim, r.Kind, p, r.Count);
        if (group.Count == 0) return null;
        TakeOut(r, group);
        return group;
    }

    private static void TakeOut(Roamer r, List<Animal> group)
    {
        foreach (var a in group) a.Roamer = r.Id;
        r.Out = true;
        r.Back = 0;
        r.Count = group.Count;
    }

    /// <summary>
    /// An out group's leader, about to wander: its range drifts along the group's leg (so herds roam through rather than settle),
    /// and at the leg's end it picks the next. False for one with no roaming group (or a raider).
    /// </summary>
    private bool Drift(ColonySim sim, Animal a)
    {
        if (a.Roamer < 0 || RoamerById(a.Roamer) is not { } r || r.Drawn >= 0 || a.RaidFaction >= 0) return false;
        (r.X, r.Y) = (a.Position.X, a.Position.Y);
        if (Cheb(a.Home.X, a.Home.Y, r.ToX, r.ToY) <= 6)
        {
            Hearts(sim);
            NewLeg(sim, r);
        }
        int dx = r.ToX - a.Home.X, dy = r.ToY - a.Home.Y;
        int d = Math.Max(Math.Abs(dx), Math.Abs(dy));
        if (d == 0) return false;
        int s = Math.Min(5, d);
        int hx = a.Home.X + (int)MathF.Round(dx * s / (float)d), hy = a.Home.Y + (int)MathF.Round(dy * s / (float)d);
        if (!sim.World.InBounds(hx, hy, 0)) return false;
        if (NearBuilt(sim, hx, hy) && !NearBuilt(sim, a.Home.X, a.Home.Y))
        {
            // (its way would take it in among buildings: another way)
            Hearts(sim);
            NewLeg(sim, r);
            return false;
        }
        a.Home = new TilePos(hx, hy, sim.World.GroundLevel(hx, hy) + 1);
        return true;
    }

    /// <summary>After the dead and the gone are swept: a group whose animals have all wandered off folds back into its roamer
    /// (as many as went), keeps out of sight a while and heads away; one with none left is no more.</summary>
    private void FoldBack(ColonySim sim)
    {
        bool any = false;
        foreach (var r in _roamers) if (r.Out) { any = true; break; }
        if (!any) return;
        _outIds.Clear();
        foreach (var a in _animals) if (a.Roamer >= 0) _outIds.Add(a.Roamer);
        bool removed = false;
        Hearts(sim);
        foreach (var r in _roamers)
        {
            if (!r.Out || _outIds.Contains(r.Id)) continue;
            r.Out = false;
            r.Count = r.Back;
            r.Back = 0;
            r.Drawn = -1;
            r.RestUntil = sim.Tick + Balance.RoamRest;
            (r.FromX, r.FromY, r.MovedAt) = (r.X, r.Y, sim.Tick);
            if (r.Count <= 0) { removed = true; continue; }
            NewLeg(sim, r, away: true);
        }
        if (!removed) return;
        foreach (var r in _roamers) if (r.Count <= 0 && !r.Out) _roamerById.Remove(r.Id);
        _roamers.RemoveAll(r => r.Count <= 0 && !r.Out);
    }

    // ---- Scent: what draws the ravagers -----------------------------------------------------------------------------------

    private static float ScentPace(ColonySim sim) => sim.Civs.Settings.Difficulty switch
    {
        Civs.CivDifficulty.Easy => 0.67f, Civs.CivDifficulty.Hard => 1.5f, _ => 1f,
    };

    /// <summary>The most a raid on a colony brings: one, one more per few of its people, one more per ten days.</summary>
    internal static int RaidSize(int people, long tick) => 1 + people / Balance.RaidPerPeople + (int)(tick / Balance.Day) / Balance.RaidPerDays;

    private int QuarryCount(ColonySim sim, int faction)
    {
        int n = 0;
        foreach (var c in sim.Colonists) if (c.Faction == faction && Quarry(sim, c)) n++;
        return n;
    }

    /// <summary>Once a day: each colony's scent grows; at 1 (and nothing already on its way or at it) the nearest ravagers
    /// catch it.</summary>
    private void Scent(ColonySim sim)
    {
        if (sim.Civs.Settings.Difficulty == Civs.CivDifficulty.Peaceful) return;
        long t = sim.Tick;
        foreach (var f in sim.Factions)
        {
            if (f.IsCiv) continue;
            int people = QuarryCount(sim, f.Id);
            if (people == 0) continue;
            EnsureScent(f.Id);
            _scent[f.Id] += (Balance.ScentBase + Balance.ScentPerPerson * Math.Min(people, Balance.ScentPeopleCap)) * ScentPace(sim) * (0.6f + 0.8f * Roll(t, f.Id, 0, 0x7c));
            if (_scent[f.Id] < 1f || Beset(f.Id)) continue;
            if (Summon(sim, f.Id)) _scent[f.Id] = 0f;
        }
    }

    /// <summary>Ravagers are on their way to a colony or at it.</summary>
    private bool Beset(int faction)
    {
        foreach (var r in _roamers) if (r.Drawn == faction) return true;
        foreach (var a in _animals) if (a.RaidFaction == faction && a.Kind.IsRavager && a.Mode != AnimalMode.Leave && !a.Dead && !a.Gone) return true;
        return false;
    }

    /// <summary>
    /// The nearest ravagers catch a colony's scent (no more of the pack than the colony can stand: the rest roam on; mythic ones
    /// only after <see cref="Balance.MythicRavagerDay"/>), announced with where they come from. Now and then the sky's raiders
    /// swoop instead (straight in, as before). False if none could come.
    /// </summary>
    public bool Summon(ColonySim sim, int faction)
    {
        long t = sim.Tick;
        int day = (int)(t / Balance.Day);
        var colony = sim.Factions[faction];
        int people = QuarryCount(sim, faction);
        if (people == 0) return false;
        Hearts(sim);
        var heart = Anchor(sim, faction);
        if (Roll(t, faction, 1, 0x7c) < Balance.SkySwoop)
        {
            var sky = Animals.All.Where(k => k.IsRavager && k.Realm == AnimalRealm.Sky && (k.Rarity != AnimalRarity.Mythic || day >= Balance.MythicRavagerDay)).ToList();
            if (sky.Count > 0 && SendRavagers(sim, sky[(int)(Roll(t, faction, 2, 0x7c) * sky.Count) % sky.Count], faction)) return true;
        }
        Roamer? best = null;
        long bestD = long.MaxValue;
        foreach (var r in _roamers)
        {
            if (!r.Kind.IsRavager || r.Out || r.Drawn >= 0 || r.Kind.Rarity == AnimalRarity.Mythic && day < Balance.MythicRavagerDay) continue;
            long d = (long)(r.X - heart.X) * (r.X - heart.X) + (long)(r.Y - heart.Y) * (r.Y - heart.Y);
            if (d < bestD) (best, bestD) = (r, d);
        }
        if (best is null)
        {
            // None roams (all slain): some come in from far off.
            var w = sim.World;
            for (int i = 0; i < 12 && best is null; i++)
            {
                int x = (int)(Roll(t, i, 4, 0x7c) * w.Width), y = (int)(Roll(t, i, 5, 0x7c) * w.Depth);
                if (Land(sim, x, y) && (i >= 8 || !TooNearForRavagers(x, y))) best = NewRoamer(sim, x, y, ravager: true, 0x900 + i);
                if (best is { Kind.Rarity: AnimalRarity.Mythic } && day < Balance.MythicRavagerDay) best = null;
            }
            if (best is null) return false;
        }
        int size = Math.Min(best.Count, RaidSize(people, t));
        if (best.Count > size)
        {
            // The rest of the pack roams on.
            var rest = new Roamer(_nextRoamer++, best.Kind, best.Count - size, best.X, best.Y) { MovedAt = t };
            _roamers.Add(rest);
            _roamerById[rest.Id] = rest;
            NewLeg(sim, rest, away: true);
            best.Count = size;
        }
        best.Drawn = faction;
        (best.ToX, best.ToY) = (heart.X, heart.Y);
        var k = best.Kind;
        string from = Compass(best.X - heart.X, best.Y - heart.Y);
        sim.Announce(size > 1 ? $"{size} {k.Plural} have caught the scent of {colony.Name}: they are coming from the {from}!"
            : $"{Cap(k.A)} has caught the scent of {colony.Name}: it is coming from the {from}!", faction, EventKind.Raid);
        Log(sim, $"{size} {k.Plural} drawn to {colony.Name} from {best.X},{best.Y}, {(int)MathF.Sqrt(bestD == long.MaxValue ? 0 : bestD)} tiles off");
        return true;
    }

    /// <summary>A drawn group closes on its colony (over land or water: it has the scent) and falls on it from
    /// <see cref="Balance.ScentArrive"/>; if the colony is gone or has nobody left, it roams again.</summary>
    private void FollowScent(ColonySim sim, Roamer r)
    {
        int f = r.Drawn;
        if (f >= sim.Factions.Count || QuarryCount(sim, f) == 0)
        {
            r.Drawn = -1;
            NewLeg(sim, r, away: true);
            return;
        }
        var heart = Anchor(sim, f);
        (r.ToX, r.ToY) = (heart.X, heart.Y);
        int d = Cheb(r.X, r.Y, heart.X, heart.Y);
        if (d <= Balance.ScentArrive + Balance.RoamScentStep && FallOn(sim, r, f, heart)) return;
        if (d <= Balance.ScentArrive) return; // (no ground to come out on yet: next time)
        int step = Math.Min(Balance.RoamScentStep, d - Balance.ScentArrive + 5);
        r.X += (int)MathF.Round((heart.X - r.X) * step / (float)d);
        r.Y += (int)MathF.Round((heart.Y - r.Y) * step / (float)d);
    }

    /// <summary>The drawn group comes out on its way in, out of sight (where it is, or round the colony from its side), and
    /// raids. False if no ground suits yet.</summary>
    private bool FallOn(ColonySim sim, Roamer r, int faction, TilePos heart)
    {
        // Its way in, at the arrival distance.
        int d = Math.Max(1, Cheb(r.X, r.Y, heart.X, heart.Y));
        int x = heart.X + (r.X - heart.X) * Balance.ScentArrive / d, y = heart.Y + (r.Y - heart.Y) * Balance.ScentArrive / d;
        List<Animal>? group = null;
        bool clear = true;
        foreach (var c in sim.Colonists)
            if (IsPlayers(sim, c) && Cheb(c.Position.X, c.Position.Y, x, y) < Balance.RoamOutMin) { clear = false; break; }
        if (clear && sim.World.InBounds(x, y, 0)) group = SpawnAt(sim, r, x, y);
        if (group is null)
        {
            group = TrySpawnGroup(sim, heart, Balance.ScentArrive - 15, Balance.ScentArrive + 5, 0x7d00 + r.Id, r.Kind, r.Count);
            if (group is null) return false;
            TakeOut(r, group);
        }
        StartRaid(sim, group, sim.Factions[faction], heart);
        (r.X, r.Y) = (group[0].Position.X, group[0].Position.Y);
        string what = group.Count > 1 ? $"The {r.Kind.Plural} fall" : $"The {r.Kind.Name.ToLowerInvariant()} falls";
        sim.Announce($"{what} on {sim.Factions[faction].Name}! Draft your people or keep them in", faction, EventKind.Raid, at: group[0].Position);
        return true;
    }

    /// <summary>"north", "southeast"... of a direction (y grows southwards: north is the top of the map).</summary>
    internal static string Compass(int x, int y)
    {
        if (x == 0 && y == 0) return "wilds";
        int octant = (int)MathF.Round((MathF.Atan2(-y, x) / (MathF.PI * 2f) + 1f) * 8f) % 8;
        return octant switch { 0 => "east", 1 => "northeast", 2 => "north", 3 => "northwest", 4 => "west", 5 => "southwest", 6 => "south", _ => "southeast" };
    }

    // ---- Snapshot -----------------------------------------------------------------------------------------------------

    private void SnapSaveRoamers(BinaryWriter w)
    {
        w.Write(_roamSeeded); w.Write(_nextRoamer); w.Write(_roamTarget); w.Write(_ravagerTarget);
        w.Write(_roamers.Count);
        foreach (var r in _roamers) r.SnapSave(w);
        w.Write(_scent.Count);
        foreach (float s in _scent) w.Write(s);
    }

    private void SnapLoadRoamers(BinaryReader r)
    {
        _roamSeeded = r.ReadBoolean(); _nextRoamer = r.ReadInt32(); _roamTarget = r.ReadInt32(); _ravagerTarget = r.ReadInt32();
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            var ro = Roamer.SnapLoad(r);
            _roamers.Add(ro);
            _roamerById[ro.Id] = ro;
        }
        int ns = r.ReadInt32();
        for (int i = 0; i < ns; i++) _scent.Add(r.ReadSingle());
    }

    private IEnumerable<long[]> RoamerHashParts()
    {
        yield return [_nextRoamer, _roamers.Count, _roamTarget, _ravagerTarget, _roamSeeded ? 1 : 0, _scent.Count];
        foreach (var r in _roamers) yield return r.Hash();
        foreach (float s in _scent) yield return [(long)(s * 100000)];
    }
}
