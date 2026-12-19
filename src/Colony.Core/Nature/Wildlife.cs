using Colony.Core.Agents;
using Colony.Core.Navigation;
using Colony.Core.Procedural;
using Colony.Core.World;

namespace Colony.Core.Nature;

/// <summary>
/// The land animals of the overworld (docs/design/wildlife.md). They live only near the colonies: groups wander in from
/// beyond sight while a colony's surroundings hold fewer than their land carries (<see cref="Balance.AnimalGroupsNear"/>
/// times the biome's richness), keep to a range round where they came, and wander off again once nobody is near. Which
/// kinds come is the land's (each kind's biomes), weighted by rarity, size (big beasts are fewer) and how hunted out the
/// ground is. No breeding: that is husbandry's. <b>Ravagers</b> never roam: every week or two one (or a pack) comes for a
/// colony, announced.
/// <para>Deterministic: every roll is a hash of the tick and ids, animals act in list order, and lookups by id or cell
/// never enumerate a dictionary.</para>
/// </summary>
public sealed partial class Wildlife
{
    /// <summary>The faction blows from animals are booked to (no war counts them).</summary>
    public const int WildFaction = -2;

    private readonly List<Animal> _animals = new();
    private readonly Dictionary<int, Animal> _byId = new();
    private readonly Dictionary<int, int> _hunted = new();
    private readonly HashSet<long> _presence = new();
    private int _nextId;
    private bool _seeded;
    private long _nextRavager = -1;

    /// <summary>Every animal on the map, in the order they act.</summary>
    public IReadOnlyList<Animal> All => _animals;
    /// <summary>Bumps when an animal comes or goes (views follow it).</summary>
    public int Version { get; private set; }
    /// <summary>Animals slain by colonists, and by predators.</summary>
    public int Slain { get; private set; }
    public int Kills { get; private set; }
    /// <summary>Animals come and go by themselves near the colonies (on in generated worlds; tests place their own).</summary>
    public bool Spawning { get; set; }
    /// <summary>Some animal is attacking people or raiding this tick (colonists look for animals to run from only then).</summary>
    public bool Dangerous { get; private set; }
    /// <summary>When the next ravager comes (-1: not yet planned).</summary>
    public long NextRavager => _nextRavager;

    public Animal? ById(int id) => _byId.TryGetValue(id, out var a) && !a.Dead && !a.Gone ? a : null;

    // ---- The tick -------------------------------------------------------------------------------------------------

    internal void Tick(ColonySim sim)
    {
        long t = sim.Tick;
        if (Spawning)
        {
            if (!_seeded) Seed(sim);
            else if (t % Balance.AnimalSpawnInterval == 0) SpawnRound(sim);
            if (t % Balance.Day == 0) Daily(sim);
            if (t % 40 == 0 || _presence.Count == 0) MapPresence(sim);
        }
        Dangerous = false;
        if (_animals.Count == 0) return;
        Buckets(sim);
        int n = _animals.Count;
        for (int i = 0; i < n; i++)
        {
            var a = _animals[i];
            if (!a.Dead && !a.Gone) Step(sim, a);
        }
        foreach (var a in _animals)
            if (!a.Dead && !a.Gone && (a.Mode == AnimalMode.Raid || a.Mode == AnimalMode.Fight && !a.TargetIsAnimal)) { Dangerous = true; break; }
        Sweep();
    }

    /// <summary>The dead and the gone off the map; a herd that lost its leader follows the next of it.</summary>
    private void Sweep()
    {
        bool any = false;
        foreach (var a in _animals) if (a.Dead || a.Gone) { any = true; break; }
        if (!any) return;
        foreach (var r in _animals)
        {
            if (!(r.Dead || r.Gone) || !r.Leads) continue;
            Animal? next = null;
            foreach (var a in _animals)
                if (!a.Dead && !a.Gone && a.Herd == r.Id) { next = a; break; }
            if (next is null) continue;
            foreach (var a in _animals)
                if (!a.Dead && !a.Gone && a.Herd == r.Id) a.Herd = next.Id;
        }
        foreach (var a in _animals)
            if (a.Dead || a.Gone) _byId.Remove(a.Id);
        _animals.RemoveAll(a => a.Dead || a.Gone);
        Version++;
    }

    // ---- Who is near: buckets of 8x8 columns ------------------------------------------------------------------------

    private readonly Dictionary<long, List<Colonist>> _people = new();
    private readonly Dictionary<long, List<Animal>> _beasts = new();
    private const int Shift = 3;
    private static long Key(int x, int y) => ((long)(x >> Shift) << 32) | (uint)(y >> Shift);

    private void Buckets(ColonySim sim)
    {
        foreach (var l in _people.Values) l.Clear(); // (order is no matter: each list is emptied)
        foreach (var l in _beasts.Values) l.Clear();
        foreach (var c in sim.Colonists)
        {
            if (c.Dead) continue;
            long k = Key(c.Position.X, c.Position.Y);
            if (!_people.TryGetValue(k, out var list)) _people[k] = list = new List<Colonist>();
            list.Add(c);
        }
        foreach (var a in _animals)
        {
            if (a.Dead || a.Gone) continue;
            long k = Key(a.Position.X, a.Position.Y);
            if (!_beasts.TryGetValue(k, out var list)) _beasts[k] = list = new List<Animal>();
            list.Add(a);
        }
    }

    internal static int Dist(TilePos a, TilePos b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)) + Math.Abs(a.Z - b.Z);

    /// <summary>The nearest colonist within a range that passes a test (ties: the lower id), over the buckets.</summary>
    private Colonist? NearestColonist(TilePos at, int range, Func<Colonist, bool> ok)
    {
        Colonist? best = null;
        int bestD = int.MaxValue;
        for (int bx = (at.X - range) >> Shift; bx <= (at.X + range) >> Shift; bx++)
        for (int by = (at.Y - range) >> Shift; by <= (at.Y + range) >> Shift; by++)
        {
            if (!_people.TryGetValue(((long)bx << 32) | (uint)by, out var list)) continue;
            foreach (var c in list)
            {
                int d = Dist(at, c.Position);
                if (d > range || d > bestD || (d == bestD && c.Id > best!.Id) || !ok(c)) continue;
                (best, bestD) = (c, d);
            }
        }
        return best;
    }

    /// <summary>The nearest other animal within a range that passes a test (ties: the lower id).</summary>
    private Animal? NearestAnimal(Animal me, int range, Func<Animal, bool> ok)
    {
        var at = me.Position;
        Animal? best = null;
        int bestD = int.MaxValue;
        for (int bx = (at.X - range) >> Shift; bx <= (at.X + range) >> Shift; bx++)
        for (int by = (at.Y - range) >> Shift; by <= (at.Y + range) >> Shift; by++)
        {
            if (!_beasts.TryGetValue(((long)bx << 32) | (uint)by, out var list)) continue;
            foreach (var a in list)
            {
                if (a == me || a.Dead || a.Gone) continue;
                int d = Dist(at, a.Position);
                if (d > range || d > bestD || (d == bestD && a.Id > best!.Id) || !ok(a)) continue;
                (best, bestD) = (a, d);
            }
        }
        return best;
    }

    /// <summary>Colonists within a range passing a test (counted over the buckets).</summary>
    private int CountColonists(TilePos at, int range, Func<Colonist, bool> ok)
    {
        int n = 0;
        for (int bx = (at.X - range) >> Shift; bx <= (at.X + range) >> Shift; bx++)
        for (int by = (at.Y - range) >> Shift; by <= (at.Y + range) >> Shift; by++)
        {
            if (!_people.TryGetValue(((long)bx << 32) | (uint)by, out var list)) continue;
            foreach (var c in list)
                if (Dist(at, c.Position) <= range && ok(c)) n++;
        }
        return n;
    }

    /// <summary>A colonist of a playable colony an animal may set upon: standing, grown, a person, free.</summary>
    internal static bool Quarry(ColonySim sim, Colonist c) =>
        !c.Dead && !c.Downed && !c.IsMachine && !c.IsCaptive && !c.IsChild && (uint)c.Faction < (uint)sim.Factions.Count && !sim.Factions[c.Faction].IsCiv;

    /// <summary>Someone on their feet (whom animals notice and keep clear of).</summary>
    private static bool Afoot(Colonist c) => !c.Dead && !c.Downed;

    // ---- Presence: where the colonies' people are (4-tile cells), for wandering off -------------------------------

    private void MapPresence(ColonySim sim)
    {
        _presence.Clear();
        _realmPresence.Clear();
        foreach (var c in sim.Colonists)
            if (IsPlayers(sim, c))
            {
                _presence.Add(((long)(c.Position.X >> 2) << 32) | (uint)(c.Position.Y >> 2));
                _realmPresence.Add(RealmCell(RealmAt(sim, c.Position), c.Position));
            }
    }

    private static bool IsPlayers(ColonySim sim, Colonist c) =>
        !c.Dead && !c.IsCaptive && (uint)c.Faction < (uint)sim.Factions.Count && !sim.Factions[c.Faction].IsCiv;

    /// <summary>No colony's people within <see cref="Balance.AnimalDespawn"/> (across: the measure the spawner counts by, so
    /// what it counts is exactly what stays). The order of the set doesn't matter: it only finds whether any is near.</summary>
    private bool FarFromEveryone(TilePos p)
    {
        foreach (long cell in _presence)
        {
            int x = (int)(cell >> 32) * 4 + 2, y = (int)(uint)cell * 4 + 2;
            if (Math.Max(Math.Abs(p.X - x), Math.Abs(p.Y - y)) <= Balance.AnimalDespawn + 2) return false;
        }
        return true;
    }

    // ---- Coming and going -------------------------------------------------------------------------------------------

    /// <summary>One animal of a kind at a cell (alone, or in a herd led by <paramref name="herd"/>).</summary>
    public Animal Spawn(ColonySim sim, AnimalKind kind, TilePos at, int herd = -1)
    {
        var a = new Animal(_nextId++, kind, at, sim.Tick);
        if (herd >= 0) a.Herd = herd;
        a.ModeUntil = sim.Tick + 20 + (int)(Roll(sim.Tick, a.Id, 0x5a, 1) * 120);
        _animals.Add(a);
        _byId[a.Id] = a;
        Version++;
        return a;
    }

    /// <summary>A group of a kind round a cell: a herd (the first leads), a pack, or one alone; spread over standable cells near it.</summary>
    public List<Animal> SpawnGroup(ColonySim sim, AnimalKind kind, TilePos at, int count)
    {
        var group = new List<Animal>();
        var w = sim.World;
        // A layer's kind spreads over its own layer's cells (unless it comes over another's, a raider).
        bool ownLayer = kind.Realm != AnimalRealm.Surface && FitsRealm(sim, kind, at);
        for (int r = 0; r <= 4 && group.Count < count; r++)
        for (int dy = -r; dy <= r && group.Count < count; dy++)
        for (int dx = -r; dx <= r && group.Count < count; dx++)
        {
            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r || (r > 0 && ((dx + dy) & 1) != 0 && count < 6)) continue; // a loose spread
            int x = at.X + dx, y = at.Y + dy;
            if (!w.InBounds(x, y, 0)) continue;
            TilePos? cell = null;
            foreach (int dz in (ReadOnlySpan<int>)[0, 1, -1, 2, -2])
            {
                var p = new TilePos(x, y, at.Z + dz);
                if (Movement.IsStandable(w, p) && (kind.Water && !kind.IsAquatic || Suits(sim, kind, p)) && (!ownLayer || FitsRealm(sim, kind, p))) { cell = p; break; }
            }
            if (cell is not { } c) continue;
            var a = Spawn(sim, kind, c, group.Count == 0 ? -1 : group[0].Id);
            a.Home = at;
            group.Add(a);
        }
        return group;
    }

    /// <summary>The first animals round each colony: most of what its land carries, nearer than later comers (within sight).</summary>
    private void Seed(ColonySim sim)
    {
        bool any = false;
        foreach (var f in sim.Factions)
        {
            if (f.IsCiv) continue;
            TilePos? anchor = null;
            foreach (var c in sim.Colonists)
                if (c.Faction == f.Id && !c.Dead) { anchor = c.Position; break; }
            if (anchor is not { } at) continue;
            any = true;
            int target = Target(sim, at);
            int placed = 0;
            for (int k = 0; k < target * 4 && placed < target * 7 / 10; k++)
                if (TrySpawnGroup(sim, at, 18, 75, k * 7 + f.Id * 1009) is not null) placed++;
            int aqua = AquaTarget(sim, at);
            for (int k = 0, placedAqua = 0; k < aqua * 4 && placedAqua < aqua * 7 / 10; k++)
                if (TrySpawnAquatic(sim, at, 10, 75, k * 11 + f.Id * 2003) is not null) placedAqua++;
        }
        if (any) _seeded = true;
    }

    /// <summary>Every <see cref="Balance.AnimalSpawnInterval"/>: round one colonist (each in turn by the tick), a group comes if
    /// fewer groups are about than the land carries.</summary>
    private void SpawnRound(ColonySim sim)
    {
        int count = 0;
        foreach (var c in sim.Colonists) if (IsPlayers(sim, c)) count++;
        if (count == 0) return;
        int pick = (int)(Roll(sim.Tick, 0, 0x5b, 1) * count) % count;
        Colonist? anchor = null;
        foreach (var c in sim.Colonists)
            if (IsPlayers(sim, c) && pick-- == 0) { anchor = c; break; }
        if (anchor is null) return;
        int groups = 0;
        foreach (var a in _animals)
            if (a.Leads && !a.Dead && !a.Gone && !a.Kind.IsRavager && !a.Kind.IsAquatic && a.Kind.Realm == AnimalRealm.Surface && Math.Max(Math.Abs(a.Position.X - anchor.Position.X), Math.Abs(a.Position.Y - anchor.Position.Y)) <= Balance.AnimalRound + 2) groups++;
        if (groups < Target(sim, anchor.Position)) TrySpawnGroup(sim, anchor.Position, Balance.AnimalSpawnMin, Balance.AnimalSpawnMax, 0);
        // The water round it (if any) carries its own: fish and the like come in under the surface, so nearer.
        if (AquaGroups(anchor.Position) < AquaTarget(sim, anchor.Position)) TrySpawnAquatic(sim, anchor.Position, 25, Balance.AnimalSpawnMax, 1);
        // Down in the deep or up on the islands, that layer's own come round them (out of sight in the dark or over the rise).
        var realm = RealmAt(sim, anchor.Position);
        if (realm != AnimalRealm.Surface && RealmGroups(anchor.Position, realm) < RealmTarget(realm))
            TrySpawnRealm(sim, anchor.Position, realm, 20, 60, 2);
    }

    /// <summary>How many groups the land round a spot carries.</summary>
    private static int Target(ColonySim sim, TilePos at) =>
        Math.Max(1, (int)MathF.Round(Balance.AnimalGroupsNear * Richness(BiomeAt(sim, at.X, at.Y))));

    /// <summary>How much life a biome carries (grassland and forest about 1).</summary>
    public static float Richness(Biome b) => b switch
    {
        Biome.Savanna => 1.2f, Biome.Grassland => 1.1f, Biome.Forest or Biome.Jungle => 1f, Biome.Steppe => 0.9f,
        Biome.Taiga or Biome.Swamp => 0.8f, Biome.Tundra => 0.6f, Biome.Alpine or Biome.Beach => 0.5f,
        Biome.Badlands => 0.4f, Biome.Desert => 0.35f, Biome.Snow or Biome.Volcanic => 0.25f, _ => 0.5f,
    };

    internal static Biome BiomeAt(ColonySim sim, int x, int y) =>
        sim.Terrain is { Landform: not null } t ? Biomes.At(t, x, y).Biome : Biome.Grassland;

    /// <summary>A river or lake within 10 tiles (from the terrain; none in a hand-built world).</summary>
    private static bool NearWater(ColonySim sim, int x, int y)
    {
        if (sim.Terrain is not { } t) return false;
        for (int dy = -10; dy <= 10; dy += 2)
        for (int dx = -10; dx <= 10; dx += 2)
        {
            int qx = x + dx, qy = y + dy;
            if (qx < 0 || qy < 0 || qx >= t.Width || qy >= t.Depth) continue;
            if (t.Kind[qy * t.Width + qx] is SurfaceKind.RiverBed or SurfaceKind.LakeBed) return true;
        }
        return false;
    }

    public static float RarityWeight(AnimalRarity r) => r switch
    {
        AnimalRarity.Common => 1f, AnimalRarity.Uncommon => 0.3f, AnimalRarity.Rare => 0.08f, _ => 0.025f,
    };

    /// <summary>How likely a kind is to turn up on a spot of a biome, before rarity: big beasts and hunters are fewer.</summary>
    private static float Abundance(AnimalKind k) =>
        (k.Size switch { AnimalSize.Small => 1.3f, AnimalSize.Medium => 1f, _ => 0.5f }) * (k.IsPredator ? 0.6f : 1f);

    /// <summary>A roaming kind for a spot (by its biome and whether water is near), weighted; null if none lives there.</summary>
    internal AnimalKind? PickKind(ColonySim sim, TilePos at, float roll)
    {
        var biome = BiomeAt(sim, at.X, at.Y);
        bool water = NearWater(sim, at.X, at.Y);
        var climate = ClimateAt(sim, at.X, at.Y);
        float hunted = 1f / (1 + _hunted.GetValueOrDefault(HuntedKey(at)));
        float total = 0;
        foreach (var k in Animals.All) total += Weight(k, biome, water, climate);
        if (total <= 0) return null;
        // A hunted-out range is quieter: often nothing comes at all.
        if (Roll(sim.Tick, at.X, at.Y, 0x5c) > hunted) return null;
        float pick = roll * total;
        foreach (var k in Animals.All)
        {
            float wgt = Weight(k, biome, water, climate);
            if (wgt <= 0) continue;
            if ((pick -= wgt) < 0) return k;
        }
        return null;
    }

    private static float Weight(AnimalKind k, Biome biome, bool water, AnimalClimate climate) =>
        k.IsRavager || k.IsAquatic || k.Realm != AnimalRealm.Surface || (k.Climate & climate) == 0 || Array.IndexOf(k.Biomes, biome) < 0 || (k.Water && !water) ? 0 : RarityWeight(k.Rarity) * Abundance(k);

    private static int HuntedKey(TilePos p) => (p.X / Balance.AnimalHuntedRange) * 4096 + p.Y / Balance.AnimalHuntedRange;

    /// <summary>A group a little way round a spot (between <paramref name="min"/> and <paramref name="max"/> tiles), of a kind the
    /// land there carries (or of <paramref name="only"/>), no nearer than <paramref name="min"/> to any colonist; null if no spot
    /// in a few tries suits.</summary>
    private List<Animal>? TrySpawnGroup(ColonySim sim, TilePos centre, int min, int max, int salt, AnimalKind? only = null, int count = -1)
    {
        var w = sim.World;
        long t = sim.Tick;
        for (int attempt = 0; attempt < 6; attempt++)
        {
            float angle = Roll(t, salt, attempt, 0x61) * MathF.Tau;
            float dist = min + Roll(t, salt, attempt, 0x62) * (max - min);
            int x = centre.X + (int)MathF.Round(MathF.Cos(angle) * dist), y = centre.Y + (int)MathF.Round(MathF.Sin(angle) * dist);
            if (x < 2 || y < 2 || x >= w.Width - 2 || y >= w.Depth - 2) continue;
            var p = new TilePos(x, y, w.GroundLevel(x, y) + 1);
            if (!Movement.IsStandable(w, p) || sim.Water.Level(p) >= 2 || sim.Rooms.RoomAt(p) is not null || sim.Rooms.RoomAt(p.Offset(0, 0, -1)) is not null) continue;
            bool near = false;
            foreach (var c in sim.Colonists)
                if (!c.Dead && Dist(c.Position, p) < min - 4) { near = true; break; }
            if (near) continue;
            var kind = only ?? PickKind(sim, p, Roll(t, salt, attempt, 0x63));
            if (kind is null) continue;
            int n = count > 0 ? count : kind.GroupMin + (int)(Roll(t, salt, attempt, 0x64) * (kind.GroupMax - kind.GroupMin + 1));
            var group = SpawnGroup(sim, kind, p, Math.Min(n, kind.GroupMax));
            if (group.Count > 0)
            {
                Log(sim, $"{(group.Count > 1 ? $"{group.Count} {kind.Plural}" : kind.A)} came to {p.X},{p.Y} ({Biomes.Name(BiomeAt(sim, p.X, p.Y))}), {(int)dist} tiles out");
                return group;
            }
        }
        return null;
    }

    private void Daily(ColonySim sim)
    {
        // Kills wear off (each range's count falls by one a day; order makes no difference).
        if (_hunted.Count > 0)
        {
            var keys = _hunted.Keys.ToList();
            keys.Sort();
            foreach (int k in keys)
                if (--_hunted[k] <= 0) _hunted.Remove(k);
        }
        Ravagers(sim);
    }

    // ---- Ravagers ---------------------------------------------------------------------------------------------------

    private static float RavagerGap(ColonySim sim) => sim.Civs.Settings.Difficulty switch
    {
        Civs.CivDifficulty.Easy => 1.5f, Civs.CivDifficulty.Hard => 0.65f, _ => 1f,
    };

    private void Ravagers(ColonySim sim)
    {
        if (sim.Civs.Settings.Difficulty == Civs.CivDifficulty.Peaceful) return;
        long t = sim.Tick;
        if (_nextRavager < 0)
        {
            _nextRavager = t + (long)(Balance.Day * (Balance.RavagerFirstDay + Roll(t, 0, 0x71, 1) * 2) * RavagerGap(sim));
            return;
        }
        if (t < _nextRavager) return;
        _nextRavager = SendRavagers(sim)
            ? t + (long)(Balance.Day * (Balance.RavagerGapMin + Roll(t, 0, 0x71, 2) * (Balance.RavagerGapMax - Balance.RavagerGapMin)) * RavagerGap(sim))
            : t + Balance.Day; // nowhere to come from (all sea round): tomorrow
    }

    /// <summary>A ravager (or a pack) comes for a colony now: from 60 to 80 tiles out, making for its heart. False if it couldn't.</summary>
    public bool SendRavagers(ColonySim sim, AnimalKind? kind = null, int faction = -1)
    {
        long t = sim.Tick;
        var colonies = sim.Factions.Where(f => !f.IsCiv && sim.Colonists.Any(c => c.Faction == f.Id && Quarry(sim, c))).ToList();
        if (colonies.Count == 0) return false;
        var colony = faction >= 0 ? colonies.FirstOrDefault(f => f.Id == faction) : colonies[(int)(Roll(t, 0, 0x72, 1) * colonies.Count) % colonies.Count];
        if (colony is null) return false;
        var anchor = Anchor(sim, colony.Id);
        int day = (int)(t / Balance.Day);
        // People down in the abyss or the caverns, or up on the islands, may rouse that layer's raiders instead of the land's.
        var (deep, who) = DeepestRealm(sim, colony.Id);
        var realm = AnimalRealm.Surface;
        if (kind is null)
        {
            float chance = deep switch
            {
                AnimalRealm.Abyss => Balance.AbyssRaidChance, AnimalRealm.Caverns => Balance.CaveRaidChance, AnimalRealm.Sky => Balance.SkyRaidChance, _ => 0f,
            };
            if (who != null && Roll(t, 0, 0x72, 3) < chance) realm = deep;
            var biome = BiomeAt(sim, anchor.X, anchor.Y);
            bool Raids(AnimalKind k) => k.IsRavager && (k.Rarity != AnimalRarity.Mythic || day >= Balance.MythicRavagerDay) &&
                (realm == AnimalRealm.Surface ? k.Realm is AnimalRealm.Surface or AnimalRealm.Sky : k.Realm == realm);
            var choices = Animals.All.Where(Raids).ToList();
            if (choices.Count == 0 && realm != AnimalRealm.Surface)
            {
                realm = AnimalRealm.Surface;
                choices = Animals.All.Where(Raids).ToList();
            }
            if (choices.Count == 0) return false;
            if (realm == AnimalRealm.Surface)
            {
                // The land's raiders by its biome; the sky's swoop down on any land now and then.
                var local = choices.Where(k => k.Realm == AnimalRealm.Sky || Array.IndexOf(k.Biomes, biome) >= 0).ToList();
                if (local.Count > 0) choices = local;
            }
            float Weigh(AnimalKind k) => RarityWeight(k.Rarity) * (k.Rarity == AnimalRarity.Mythic ? 6 : 1) * (k.Realm != realm ? 0.3f : 1f);
            float total = choices.Sum(Weigh);
            float pick = Roll(t, 0, 0x72, 2) * total;
            foreach (var k in choices)
                if ((pick -= Weigh(k)) < 0) { kind = k; break; }
            kind ??= choices[^1];
        }
        else if (kind.Realm == deep && deep != AnimalRealm.Surface) realm = deep;
        if (realm != AnimalRealm.Surface) anchor = who!.Position;
        int count = Math.Min(kind.GroupMax, kind.GroupMin + day / 20);
        var group = realm == AnimalRealm.Surface
            ? TrySpawnGroup(sim, anchor, 60, 80, 0x7a00 + colony.Id, kind, count)
            : TrySpawnRealm(sim, anchor, realm, 25, 45, 0x7b00 + colony.Id, kind, count);
        if (group is null) return false;
        foreach (var a in group)
        {
            a.Mode = AnimalMode.Raid;
            a.RaidFaction = colony.Id;
            a.Home = anchor;
            a.Goal = anchor;
            a.ModeUntil = t + Balance.RavagerTicks;
        }
        string what = group.Count > 1 ? $"A pack of {kind.Plural}" : Cap(kind.A);
        string from = realm switch
        {
            AnimalRealm.Abyss => " up out of the abyss", AnimalRealm.Caverns => " out of the deep", AnimalRealm.Sky => " across the sky", _ => "",
        };
        sim.Announce($"{what} {(group.Count > 1 ? "are" : "is")} coming{from} for {colony.Name}! Draft your people or keep them in", colony.Id);
        return true;
    }

    /// <summary>Where a colony is: its heart's middle, its landing, or one of its people.</summary>
    internal static TilePos Anchor(ColonySim sim, int faction)
    {
        var f = sim.Factions[faction];
        if (f.Folk.Heart is { } heart && heart.Floor.Count > 0) return heart.Floor[heart.Floor.Count / 2];
        foreach (var c in sim.Colonists)
            if (c.Faction == faction && !c.Dead && !c.IsCaptive) return c.Position;
        return f.Landing is { } l ? new TilePos(l.X, l.Y, sim.World.GroundLevel(l.X, l.Y) + 1) : default;
    }

    internal static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>A deterministic roll in [0, 1).</summary>
    internal static float Roll(long tick, int a, int b, int salt) => Noise.Hash(unchecked((int)tick), a, b, salt ^ 0x41e1);

    // ---- Snapshot ---------------------------------------------------------------------------------------------------

    internal void Settle()
    {
        foreach (var a in _animals) a.Settle();
        _presence.Clear();
        _realmPresence.Clear();
        Dangerous = false;
    }

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(Spawning); w.Write(_seeded); w.Write(_nextId); w.Write(_nextRavager); w.Write(Slain); w.Write(Kills);
        var keys = _hunted.Keys.ToList();
        keys.Sort();
        w.Write(keys.Count);
        foreach (int k in keys) { w.Write(k); w.Write(_hunted[k]); }
        w.Write(_animals.Count);
        foreach (var a in _animals) a.SnapSave(w);
    }

    internal void SnapLoad(BinaryReader r)
    {
        Spawning = r.ReadBoolean(); _seeded = r.ReadBoolean(); _nextId = r.ReadInt32(); _nextRavager = r.ReadInt64(); Slain = r.ReadInt32(); Kills = r.ReadInt32();
        int nh = r.ReadInt32();
        for (int i = 0; i < nh; i++) _hunted[r.ReadInt32()] = r.ReadInt32();
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            var a = Animal.SnapLoad(r);
            _animals.Add(a);
            _byId[a.Id] = a;
        }
        Version++;
    }

    /// <summary>For <see cref="Net.StateHash"/>: the counters, then each animal.</summary>
    public IEnumerable<long[]> HashParts()
    {
        yield return [_nextId, _nextRavager, Slain, Kills, _animals.Count, _seeded ? 1 : 0];
        foreach (var a in _animals)
            yield return [a.Id, a.Kind.Index, a.Position.X, a.Position.Y, a.Position.Z, a.Health, (long)a.Mode, a.TargetId, a.Herd, a.ModeUntil];
    }
}
