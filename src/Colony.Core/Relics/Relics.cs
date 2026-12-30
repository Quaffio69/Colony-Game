using Colony.Core.Agents;
using Colony.Core.Civs;
using Colony.Core.Industry;
using Colony.Core.Net;
using Colony.Core.Procedural;
using Colony.Core.World;

namespace Colony.Core.Relics;

/// <summary>
/// Every relic in the world (docs/design/relics.md): named items of a kind, a rarity and a quality, with rolled traits,
/// made rarely at monuments by skilled hands (a colony's keeper, a people's champions) for a monument's store. Each is
/// tracked wherever it goes: borne by a colonist (its powers work for them), laid in a room (a bed in a home, an idol in a
/// monument; anything else is enshrined there, adding grandeur), kept in a people's site, or lying where its bearer fell
/// for anyone to pick up. A people covets the relics its own made that others hold, and wants them back.
/// </summary>
public sealed partial class Relics
{
    private readonly List<Relic> _all = new();
    private int _nextId = 1;
    private readonly List<Commission> _commissions = new();
    /// <summary>The civilization-or-colony day each monument (by room id) last finished a relic.</summary>
    private readonly Dictionary<int, int> _lastMade = new();

    /// <summary>A colony's relic in the making: at a monument, by its keeper, done at a tick.</summary>
    public readonly record struct Commission(int Room, int Faction, int Keeper, long Due);

    public IReadOnlyList<Relic> All => _all;
    public IReadOnlyList<Commission> Commissions => _commissions;
    /// <summary>Bumps whenever a relic is made, changes hands or is lost (views follow; powers are rebuilt).</summary>
    public int Version { get; private set; }

    public Relic? ById(int id)
    {
        foreach (var r in _all)
            if (r.Id == id) return r;
        return null;
    }

    /// <summary>Relics still in the world (not lost) of a rarity.</summary>
    public int CountOf(Rarity rarity) => _all.Count(r => r.Rarity == rarity && r.Place != RelicPlace.Lost);

    public IEnumerable<Relic> BorneBy(int colonist) => _all.Where(r => r.Place == RelicPlace.Bearer && r.Holder == colonist);
    public IEnumerable<Relic> InRoom(int room) => _all.Where(r => r.Place == RelicPlace.Room && r.Holder == room);
    public IEnumerable<Relic> AtSite(int site) => _all.Where(r => r.Place == RelicPlace.Site && r.Holder == site);

    /// <summary>The commission under way at a monument, if any.</summary>
    public Commission? CommissionAt(int room)
    {
        foreach (var c in _commissions)
            if (c.Room == room) return c;
        return null;
    }

    // ---- Making -----------------------------------------------------------------------------------------------------

    /// <summary>What a commission at a monument of a rank costs from its store.</summary>
    public static int Cost(int rank) => Balance.RelicCost[Math.Clamp(rank, 1, Culture.MaxRank) - 1];

    /// <summary>Null if a colony may commission a relic at this monument now, else why not: rank II or better, a keeper who
    /// is a skilled colonist (education one or more; folk never make relics), its store holding the cost, nothing in the
    /// making there, and long enough since its last.</summary>
    public string? CommissionBlock(ColonySim sim, Room room, int player)
    {
        if (room.Type.Culture is not { } kind) return "Only monuments make relics";
        if (room.Faction != player) return "That belongs to another colony";
        if (!RelicData.MadeAt(kind.Id).Any()) return $"A {RoomInfo.Name(room.Type).ToLowerInvariant()} makes no relics";
        if (CommissionAt(room.Id) is { } c) return $"A relic is in the making there (done day {c.Due / Balance.Day + 1})";
        if (room.MonumentRank < Balance.RelicMinRank) return $"Raise {room.Name} to rank {Culture.Numeral(Balance.RelicMinRank)} first";
        if (room.Keeper < 0 || sim.Colonists.FirstOrDefault(x => x.Id == room.Keeper) is not { } keeper) return "Appoint a keeper first: relics are made by a colonist's hand, never folk";
        if (keeper.Education < Balance.RelicMinEducation)
            return $"{keeper.Name} is unskilled: the keeper must be {Catalog.EducationName(Balance.RelicMinEducation)} or better";
        int day = (int)(sim.Tick / Balance.Day);
        int cooldown = Balance.RelicCooldownDays * (kind.Id == "library" ? 2 : 1); // tomes come more rarely
        if (_lastMade.TryGetValue(room.Id, out int last) && day - last < cooldown) return $"{room.Name} made a relic lately: again from day {last + cooldown + 1}";
        int cost = Cost(room.MonumentRank);
        if (room.Store < cost && !sim.DevMode) return $"Its store holds {room.Store} {kind.Good.Name.ToLowerInvariant()}; a relic costs {cost}";
        return null;
    }

    /// <summary>Starts a colony's commission (see <see cref="CommissionBlock"/>): the store is spent now, and the keeper's
    /// work is done in <see cref="Balance.RelicWorkDays"/>.</summary>
    internal string BeginCommission(ColonySim sim, Room room)
    {
        int cost = Cost(room.MonumentRank);
        if (!sim.DevMode) room.Store -= Math.Min(room.Store, cost);
        var keeper = sim.Colonists.First(x => x.Id == room.Keeper);
        long due = sim.Tick + (sim.DevMode ? 1 : Balance.RelicWorkDays * Balance.Day);
        _commissions.Add(new Commission(room.Id, room.Faction, keeper.Id, due));
        Version++;
        return $"{keeper.Name} sets to work on a relic at {room.Name} ({(sim.DevMode ? "dev: done at once" : $"{Balance.RelicWorkDays} days")})";
    }

    /// <summary>How great a relic's making or finding is in a colony's history: storied and fabled 1, legendary 2, mythic 3.</summary>
    internal static int RelicWeight(Rarity rarity) => rarity switch { Rarity.Mythic => 3, Rarity.Legendary => 2, _ => 1 };

    private void FinishCommissions(ColonySim sim)
    {
        for (int i = 0; i < _commissions.Count; i++)
        {
            var c = _commissions[i];
            if (sim.Tick < c.Due) continue;
            _commissions.RemoveAt(i--);
            Version++;
            var room = sim.Rooms.ById(c.Room);
            var keeper = sim.Colonists.FirstOrDefault(x => x.Id == c.Keeper && !x.Dead);
            if (room is null || room.Faction != c.Faction || keeper is null || keeper.Faction != c.Faction)
            {
                sim.Announce("A relic in the making was abandoned: its maker or its monument is gone", c.Faction, EventKind.Bad);
                continue;
            }
            var relic = Make(sim, room, keeper.Name, sim.Factions[c.Faction].Race, keeper.Education, c.Faction, -1, keeper.Id, live: true);
            if (relic is null) continue;
            Lay(sim, relic, room, null);
            sim.Chronicle.Record(sim, c.Faction, Lore.ChronicleKind.RelicMade, $"The Making of «{relic.Name}»",
                $"{keeper.Name} made «{relic.Name}», {Lore.Chronicle.A(relic.Describe(sim.Factions[c.Faction].Race))}, at {room.Name}",
                RelicWeight(relic.Rarity), [keeper], keeper.Position);
            sim.Epithets.MadeRelic(sim, keeper, relic.Rarity);
        }
    }

    /// <summary>
    /// Makes a relic at a monument: its kind rolled among what the monument's kind makes, its rarity (four-fold rarer each
    /// tier, the odds of the higher ones lifted by the monument's rank; capped in the world: a mythic past the cap comes out
    /// legendary), its quality (the maker's education and the monument's rank), its traits and its name. Where it goes is
    /// the caller's. Null if the monument's kind makes none.
    /// </summary>
    internal Relic? Make(ColonySim sim, Room monument, string maker, int race, int education, int faction, int civ, int salt, bool live)
    {
        if (monument.Type.Culture is not { } culture) return null;
        var kinds = RelicData.MadeAt(culture.Id).ToList();
        if (kinds.Count == 0) return null;
        int id = _nextId++;
        int seed = unchecked(id * 7919 + salt * 31 + (int)sim.Tick);
        float Roll(int k) => Noise.Hash(seed, id, k, 0x2e1c);

        // Kind, weighted.
        int total = kinds.Sum(k => k.Weight);
        int pick = (int)(Roll(1) * total);
        var def = kinds[^1];
        foreach (var k in kinds)
            if ((pick -= k.Weight) < 0) { def = k; break; }

        // Rarity: weights 64:16:4:1, the higher tiers lifted by rank.
        int rank = monument.MonumentRank;
        float lift = 1 + Balance.RelicRankLift * Math.Max(0, rank - 2);
        if (civ < 0 && (uint)faction < (uint)sim.Factions.Count) lift *= sim.Faith.Fortune(faction); // the god of fortune's favour (hidden)
        var w = new float[4];
        for (int t = 0; t < 4; t++) w[t] = (1 << (2 * (3 - t))) * MathF.Pow(lift, t);
        float roll = Roll(2) * w.Sum();
        var rarity = Rarity.Mythic;
        for (int t = 0; t < 4; t++)
            if ((roll -= w[t]) < 0) { rarity = (Rarity)t; break; }
        if (rarity == Rarity.Mythic && CountOf(Rarity.Mythic) >= Balance.RelicMythicMax) rarity = Rarity.Legendary;
        if (rarity == Rarity.Legendary && CountOf(Rarity.Legendary) >= Balance.RelicLegendaryMax) rarity = Rarity.Fabled;

        float q = Roll(3);
        int quality = Math.Clamp(1 + education + (rank - 2) / 2 + (q < 0.3f ? -1 : q > 0.85f ? 1 : 0), 1, 5);

        var relic = new Relic
        {
            Id = id, Kind = def.Kind, Rarity = rarity, Quality = quality, Maker = maker, OriginFaction = faction, OriginCiv = civ,
            MadeTick = sim.Tick, Name = RelicData.MakeName(def.Kind, rarity, race, maker, id, seed),
        };

        RollTraits(relic, def, Roll);

        string where = civ >= 0 && sim.Civs.All[civ] is var c && SiteOfRoom(sim, monument.Id) is { } site ? $"{monument.Name} in {site.Name}" : monument.Name;
        relic.Tell(sim.Tick, $"made by {maker} at {where}");
        relic.Place = RelicPlace.Room;
        relic.Holder = monument.Id;
        relic.Faction = monument.Faction;
        relic.Cell = monument.Cells.Count > 0 ? FirstCell(monument) : default;
        _all.Add(relic);
        _lastMade[monument.Id] = (int)(sim.Tick / Balance.Day);
        Version++;
        if (live)
        {
            string whose = civ >= 0 ? $" of {sim.Civs.All[civ].Name}" : "";
            string what = $"{relic.Describe(race)}";
            if (rarity >= Rarity.Legendary) sim.Announce($"A {RelicData.RarityName(rarity).ToLowerInvariant()} relic has been made{whose}: «{relic.Name}», a {what}", -1, EventKind.Relic);
            else sim.Announce(Lore.Voice.Say(sim, "relic_made", faction, relic.Id, ("relic", relic.Name), ("what", what)), faction, EventKind.Relic);
        }
        return relic;
    }

    /// <summary>A relic's traits: one or two (storied), two, three, three and a strange one (mythic); distinct, never both
    /// doom and mercy; strengths by rarity and quality. <paramref name="Roll"/> gives the rolls by salt.</summary>
    private void RollTraits(Relic relic, RelicKindDef def, Func<int, float> Roll)
    {
        var rarity = relic.Rarity;
        int quality = relic.Quality;
        int count = rarity switch { Rarity.Storied => Roll(4) < 0.4f ? 2 : 1, Rarity.Fabled => 2, _ => 3 };
        var pool = def.Pool.ToList();
        for (int k = 0; k < count && pool.Count > 0; k++)
        {
            var t = pool[(int)(Roll(10 + k) * (pool.Count - 1e-3f))];
            pool.Remove(t);
            if (t == Trait.Doom) pool.Remove(Trait.Mercy);
            if (t == Trait.Mercy) pool.Remove(Trait.Doom);
            relic.TraitList.Add((t, (byte)StrengthRoll(Roll(20 + k), rarity, quality)));
        }
        if (rarity == Rarity.Mythic && def.Mythic.Length > 0)
        {
            // The strangest power not yet abroad in the world, if there is one.
            var taken = _all.Where(r => r.Rarity == Rarity.Mythic && r.Place != RelicPlace.Lost).SelectMany(r => r.TraitList).Select(x => x.Trait).ToHashSet();
            var fresh = def.Mythic.Where(m => !taken.Contains(m)).ToArray();
            var from = fresh.Length > 0 ? fresh : def.Mythic;
            relic.TraitList.Add((from[(int)(Roll(30) * (from.Length - 1e-3f))], (byte)StrengthRoll(Roll(31), rarity, quality)));
        }
        relic.Revealed = rarity == Rarity.Storied ? 1 : 0;
    }

    /// <summary>
    /// The relics left in the ruined keeps on the sky islands (docs/design/relics.md: Left in the old keeps), laid once
    /// when the world is made: none, one, two or three to a keep (<see cref="Balance.KeepRelicOdds"/>), on its keep's floors
    /// and its standing towers' rooms, lying loose for whoever climbs up and takes them. Only the low rarities: storied,
    /// now and then fabled (<see cref="Balance.KeepFabledChance"/>), of a plain quality; any kind (weighted as made). Their
    /// makers are long gone, so no people covets them. Every roll is a hash of the world's seed and the keep.
    /// </summary>
    internal void PlaceKeepRelics(ColonySim sim, int seed)
    {
        if (sim.World.Sky is not { Keeps.Count: > 0 } sky) return;
        foreach (var keep in sky.Keeps)
        {
            float r = Noise.Hash(keep.Id, seed, 1, 0x6ee9);
            int count = 0;
            for (float acc = 0; count < Balance.KeepRelicOdds.Length - 1 && r >= (acc += Balance.KeepRelicOdds[count]); ) count++;
            var spots = keep.RelicSpots().ToList();
            for (int i = 0; i < count && spots.Count > 0; i++)
            {
                int pick = (int)(Noise.Hash(keep.Id, seed, 10 + i, 0x6ee9) * (spots.Count - 1e-3f));
                var at = spots[pick];
                spots.RemoveAt(pick);
                Unearth(sim, keep, at, unchecked(seed * 31 + keep.Id * 7 + i));
            }
        }
    }

    /// <summary>One relic of a vanished keep's making, lying loose at a cell of it (see <see cref="PlaceKeepRelics"/>).</summary>
    private Relic Unearth(ColonySim sim, Procedural.SkyKeep keep, TilePos at, int salt)
    {
        int id = _nextId++;
        float Roll(int k) => Noise.Hash(salt, id, k, 0x6eea);
        int total = RelicData.Kinds.Sum(k => k.Weight);
        int pick = (int)(Roll(1) * total);
        var def = RelicData.Kinds[^1];
        foreach (var k in RelicData.Kinds)
            if ((pick -= k.Weight) < 0) { def = k; break; }
        var rarity = Roll(2) < Balance.KeepFabledChance ? Rarity.Fabled : Rarity.Storied;
        var relic = new Relic
        {
            Id = id, Kind = def.Kind, Rarity = rarity, Quality = Roll(3) < 0.6f ? 1 : 2, Maker = $"the lords of {keep.Name}",
            OriginFaction = -1, OriginCiv = -1, MadeTick = sim.Tick,
            // Named in the dwarvish manner (stone-builders' compounds), by its keep's name.
            Name = RelicData.MakeName(def.Kind, rarity, 0, keep.Name, id, salt),
        };
        RollTraits(relic, def, Roll);
        relic.Tell(sim.Tick, $"made by the lords of {keep.Name}, before the peoples' memory");
        _all.Add(relic);
        Drop(sim, relic, at, $"left lying in the ruins of {keep.Name}");
        return relic;
    }

    /// <summary>A relic made to order (tests and dev demos): lying at a cell until someone takes it up.</summary>
    internal Relic Forge(ColonySim sim, RelicKind kind, Rarity rarity, int quality, string name, TilePos at, params (Trait Trait, int Strength)[] traits)
    {
        var relic = new Relic
        {
            Id = _nextId++, Kind = kind, Rarity = rarity, Quality = quality, Name = name, Maker = "the forge", OriginFaction = -1, OriginCiv = -1,
            MadeTick = sim.Tick,
        };
        foreach (var (t, s) in traits) relic.TraitList.Add((t, (byte)s));
        relic.Tell(sim.Tick, "forged");
        _all.Add(relic);
        Drop(sim, relic, at, null);
        return relic;
    }

    /// <summary>Dev (--relics): one relic of each rarity near a cell; the two rarest go to the faction's first colonists.</summary>
    public void DevScatter(ColonySim sim, TilePos near, int faction)
    {
        var made = new[]
        {
            Forge(sim, RelicKind.Tome, Rarity.Storied, 2, "The Quiet Ledger", near.Offset(2, 0, 0), (Trait.Insight, 2)),
            Forge(sim, RelicKind.Bow, Rarity.Fabled, 3, "Gallowsong", near.Offset(-2, 1, 0), (Trait.Far, 3), (Trait.Frost, 2)),
            Forge(sim, RelicKind.Sword, Rarity.Legendary, 4, "Emberwake, the Unquiet", near.Offset(0, 2, 0), (Trait.Flame, 4), (Trait.Thirst, 3), (Trait.Keen, 2)),
            Forge(sim, RelicKind.Crown, Rarity.Mythic, 5, "The Crown of Second Dawn", near.Offset(1, -2, 0), (Trait.Command, 4), (Trait.Clarity, 3), (Trait.SecondDawn, 5)),
        };
        var mine = sim.Colonists.Where(c => c.Faction == faction && !c.IsMachine).Take(2).ToList();
        for (int i = 0; i < mine.Count; i++) Give(sim, made[3 - i], mine[i], $"given by the forge to {mine[i].Name}");
    }

    /// <summary>A trait's strength: 1..3 rolled, lifted by rarity (half a step a tier) and by a masterful hand.</summary>
    private static int StrengthRoll(float roll, Rarity rarity, int quality) =>
        Math.Clamp(1 + (int)(roll * 2.99f) + ((int)rarity + 1) / 2 + (quality >= 4 ? 1 : 0), 1, 5);

    private static TilePos FirstCell(Room room)
    {
        var best = room.Cells.First();
        foreach (var c in room.Cells) if ((c.Z, c.Y, c.X).CompareTo((best.Z, best.Y, best.X)) < 0) best = c;
        return best;
    }

    private static CivSite? SiteOfRoom(ColonySim sim, int room)
    {
        foreach (var civ in sim.Civs.All)
            foreach (var s in civ.Sites)
                if (s.RoomIds.Contains(room)) return s;
        return null;
    }

    internal static CivSite? SiteById(ColonySim sim, int id)
    {
        foreach (var civ in sim.Civs.All)
            foreach (var s in civ.Sites)
                if (s.Id == id) return s;
        return null;
    }

    // ---- Passing hands ----------------------------------------------------------------------------------------------

    private static string Who(ColonySim sim, Colonist c) =>
        sim.Factions[c.Faction].IsCiv ? $"{c.Name} of {sim.Factions[c.Faction].Name}" : $"{c.Name} of {sim.Factions[c.Faction].Name}";

    /// <summary>A colonist takes it up (found, given, taken from a room).</summary>
    internal void Give(ColonySim sim, Relic r, Colonist c, string? how)
    {
        int was = r.Faction;
        r.Place = RelicPlace.Bearer;
        r.Holder = c.Id;
        r.Faction = c.Faction;
        r.Cell = c.Position;
        Changed(sim, r, was, how);
    }

    /// <summary>Laid in a room: a bed in a home, an idol in a monument; anything else is enshrined there.</summary>
    internal void Lay(ColonySim sim, Relic r, Room room, string? how)
    {
        int was = r.Faction;
        r.Place = RelicPlace.Room;
        r.Holder = room.Id;
        r.Faction = room.Faction;
        r.Cell = FirstCell(room);
        Changed(sim, r, was, how);
    }

    /// <summary>Into a people's site: its treasury (its champions take up the arms and things to carry).</summary>
    internal void ToSite(ColonySim sim, Relic r, CivSite site, string? how)
    {
        int was = r.Faction;
        r.Place = RelicPlace.Site;
        r.Holder = site.Id;
        r.Faction = sim.Civs.All[site.Civ].Faction;
        r.Cell = site.Center;
        Changed(sim, r, was, how);
    }

    /// <summary>Left lying (its bearer fell, its room was lost): whoever comes by first takes it up.</summary>
    internal void Drop(ColonySim sim, Relic r, TilePos at, string? how)
    {
        int was = r.Faction;
        r.Place = RelicPlace.Ground;
        r.Holder = -1;
        r.Faction = -1;
        r.Cell = sim.Items.Settle(at);
        Changed(sim, r, was, how);
    }

    /// <summary>Spent and gone for good (its power drawn out in a mending rite at an alchemy station): it is lost to the world.</summary>
    internal void Spend(ColonySim sim, Relic r, string how)
    {
        int was = r.Faction;
        r.Place = RelicPlace.Lost;
        r.Holder = -1;
        r.Faction = -1;
        Changed(sim, r, was, how);
    }

    private void Changed(ColonySim sim, Relic r, int was, string? how)
    {
        if (r.Faction != was) r.HeldDays = 0;
        if (how is not null) r.Tell(sim.Tick, how);
        Version++;
    }

    /// <summary>A colonist leaving the map for good or dying lets fall every relic it bears where it lies.</summary>
    internal void DropAll(ColonySim sim, Colonist c, string why)
    {
        foreach (var r in _all)
            if (r.Place == RelicPlace.Bearer && r.Holder == c.Id)
            {
                Drop(sim, r, c.Position, $"{why} {c.Name}");
                if (r.Rarity >= Rarity.Legendary) sim.Announce($"«{r.Name}» lies where {c.Name} fell", -1);
            }
    }

    /// <summary>A site sacked or lost: what its treasury held lies strewn over its heart's floor for the taking.</summary>
    internal void Strew(ColonySim sim, CivSite site, string why)
    {
        var heart = site.Heart(sim);
        var floor = heart?.Cells.OrderBy(c => (c.Z, c.Y, c.X)).ToList();
        int i = 0;
        foreach (var r in _all)
            if (r.Place == RelicPlace.Site && r.Holder == site.Id)
            {
                var at = floor is { Count: > 0 } ? floor[(i++ * 7) % floor.Count] : site.Center;
                Drop(sim, r, at, $"{why} {site.Name}");
                sim.Announce($"«{r.Name}» lies strewn in the ruin of {site.Name}'s treasury", -1);
            }
    }

    /// <summary>A victor's peace: a people takes back every relic of its own making the colony holds.</summary>
    internal void Surrender(ColonySim sim, int colony, Civilization civ)
    {
        if (civ.Sites.FirstOrDefault(s => !s.Outpost) is not { } home) return;
        foreach (var r in _all)
            if (r.Faction == colony && r.OriginCiv == civ.Id && r.Place is RelicPlace.Bearer or RelicPlace.Room)
            {
                ToSite(sim, r, home, $"surrendered to {civ.Name} in their peace");
                sim.Announce($"«{r.Name}» goes back to {civ.Name} by the terms of the peace", colony);
            }
    }

    /// <summary>A colony gives a relic to a people (back to its makers, or as a gift): it goes to their first site, and they
    /// warm to the colony by its worth, the more if it is their own.</summary>
    internal string Return(ColonySim sim, Relic r, Civilization civ, int colony)
    {
        if (civ.Sites.FirstOrDefault(s => !s.Outpost) is not { } home) return $"{civ.Name} have no site to take it to";
        civ.Ensure(sim.Factions.Count);
        bool theirs = r.OriginCiv == civ.Id;
        int warmth = Math.Min(Balance.DiploRegardMax, r.Worth / Balance.RelicRegardPer * (theirs ? 2 : 1) + (theirs ? 10 : 0));
        civ.Regard[colony] = Math.Clamp(civ.Regard[colony] + warmth, -Balance.DiploRegardMax, Balance.DiploRegardMax);
        if (theirs) civ.Grudge[colony] = Math.Min(0, civ.Grudge[colony] / 2);
        ToSite(sim, r, home, theirs ? $"given back to {civ.Name}, its makers" : $"given to {civ.Name}");
        return theirs ? $"{civ.Name} take back «{r.Name}» with joy (regard +{warmth})" : $"{civ.Name} accept «{r.Name}» (regard +{warmth})";
    }

    /// <summary>Whether a faction holds it (borne by one of its colonists or laid in one of its rooms).</summary>
    public static bool HeldBy(Relic r, int faction) => r.Faction == faction && r.Place is RelicPlace.Bearer or RelicPlace.Room;

    // ---- Where it is, in words ----------------------------------------------------------------------------------------

    /// <summary>"borne by Thrain of The Colony", "enshrined in Lorehold #4", "kept in Gunddor's treasury", "lying in the open".</summary>
    public string Where(ColonySim sim, Relic r) => r.Place switch
    {
        RelicPlace.Bearer => sim.Colonists.FirstOrDefault(c => c.Id == r.Holder) is { } c
            ? $"borne by {c.Name} of {sim.Factions[c.Faction].Name}"
            : $"far afield with its bearer ({sim.Factions[Math.Clamp(r.Faction, 0, sim.Factions.Count - 1)].Name})",
        RelicPlace.Room => sim.Rooms.ById(r.Holder) is { } room
            ? $"{(r.Def.Slot == RelicSlot.Installed ? "set" : "enshrined")} in {room.Name} ({sim.Factions[room.Faction].Name})"
            : "in a room no longer standing",
        RelicPlace.Site => SiteById(sim, r.Holder) is { } site ? $"kept in the treasury of {site.Name} ({sim.Civs.All[site.Civ].Name})" : "kept in a lost site",
        RelicPlace.Ground => "lying in the open, for anyone to take up",
        _ => "lost",
    };

    /// <summary>Where it is on the map now (a bearer's live position), or null if off the map or lost.</summary>
    public TilePos? Position(ColonySim sim, Relic r) => r.Place switch
    {
        RelicPlace.Bearer => sim.Colonists.FirstOrDefault(c => c.Id == r.Holder)?.Position,
        RelicPlace.Lost => null,
        _ => r.Cell,
    };

    // ---- Snapshot -----------------------------------------------------------------------------------------------------

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(_nextId);
        w.Write(_all.Count);
        foreach (var r in _all)
        {
            w.Write(r.Id); w.Write((byte)r.Kind); w.Write((byte)r.Rarity); w.Write((byte)r.Quality);
            w.Write(r.Name); w.Write(r.Maker); w.Write(r.OriginFaction); w.Write(r.OriginCiv); w.Write(r.MadeTick);
            w.Write((byte)r.TraitList.Count);
            foreach (var (t, s) in r.TraitList) { w.Write((byte)t); w.Write(s); }
            w.Write((byte)r.Place); w.Write(r.Holder); w.Write(r.Cell); w.Write(r.Faction);
            w.Write(r.Felled); w.Write(r.Revealed); w.Write(r.HeldDays); w.Write(r.Ready); w.Write(r.UndyingDay); w.Write(r.StarDay);
            w.Write(r.StoryList.Count);
            foreach (var line in r.StoryList) w.Write(line);
        }
        w.Write(_commissions.Count);
        foreach (var c in _commissions) { w.Write(c.Room); w.Write(c.Faction); w.Write(c.Keeper); w.Write(c.Due); }
        w.Write(_lastMade.Count);
        foreach (var (room, day) in _lastMade.OrderBy(kv => kv.Key)) { w.Write(room); w.Write(day); }
        w.Write(_slowed.Count);
        foreach (var (id, s) in _slowed.OrderBy(kv => kv.Key)) { w.Write(id); w.Write(s.Until); w.Write(s.Factor); }
    }

    internal void SnapLoad(BinaryReader r)
    {
        _all.Clear();
        _nextId = r.ReadInt32();
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            var relic = new Relic
            {
                Id = r.ReadInt32(), Kind = (RelicKind)r.ReadByte(), Rarity = (Rarity)r.ReadByte(), Quality = r.ReadByte(),
                Name = r.ReadString(), Maker = r.ReadString(), OriginFaction = r.ReadInt32(), OriginCiv = r.ReadInt32(), MadeTick = r.ReadInt64(),
            };
            int nt = r.ReadByte();
            for (int k = 0; k < nt; k++) relic.TraitList.Add(((Trait)r.ReadByte(), r.ReadByte()));
            relic.Place = (RelicPlace)r.ReadByte(); relic.Holder = r.ReadInt32(); relic.Cell = r.ReadPos(); relic.Faction = r.ReadInt32();
            relic.Felled = r.ReadInt32(); relic.Revealed = r.ReadInt32(); relic.HeldDays = r.ReadInt32(); relic.Ready = r.ReadInt64();
            relic.UndyingDay = r.ReadInt32(); relic.StarDay = r.ReadInt32();
            int ns = r.ReadInt32();
            for (int k = 0; k < ns; k++) relic.StoryList.Add(r.ReadString());
            _all.Add(relic);
        }
        _commissions.Clear();
        int nc = r.ReadInt32();
        for (int i = 0; i < nc; i++) _commissions.Add(new Commission(r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt64()));
        _lastMade.Clear();
        int nl = r.ReadInt32();
        for (int i = 0; i < nl; i++) _lastMade[r.ReadInt32()] = r.ReadInt32();
        _slowed.Clear();
        int nw = r.ReadInt32();
        for (int i = 0; i < nw; i++) _slowed[r.ReadInt32()] = (r.ReadInt64(), r.ReadSingle());
        Version++;
        _builtFor = (-1, -1);
    }

    /// <summary>Numbers for <see cref="StateHash"/>: each relic's identity, place and tallies, and the commissions.</summary>
    internal IEnumerable<long[]> HashParts()
    {
        yield return [_nextId, _all.Count, _commissions.Count, _slowed.Count];
        foreach (var r in _all)
            yield return [r.Id, (long)r.Kind, (long)r.Rarity, r.Quality, (long)r.Place, r.Holder, r.Faction, r.Felled, r.Revealed, r.HeldDays,
                r.Cell.X * 73856093L ^ r.Cell.Y * 19349663L ^ r.Cell.Z * 83492791L, r.Ready, r.UndyingDay, r.StarDay, r.TraitList.Sum(t => (long)t.Trait * 7 + t.Strength)];
        foreach (var c in _commissions) yield return [c.Room, c.Faction, c.Keeper, c.Due];
    }
}
