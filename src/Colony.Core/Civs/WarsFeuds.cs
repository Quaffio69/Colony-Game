using Colony.Core.Agents;
using Colony.Core.Procedural;
using Colony.Core.World;

namespace Colony.Core.Civs;

/// <summary>A war between two peoples: who began it, when, and what each side has lost and won (by side: 0 = A, 1 = B).</summary>
public sealed class Feud
{
    /// <summary>The people that declared it, and the one it was declared on (civilization ids).</summary>
    public required int A { get; init; }
    public required int B { get; init; }
    /// <summary>The civilization day it began.</summary>
    public required int Since { get; init; }
    /// <summary>Per side: its champions and levies fallen, war bands sent, the day its last set out, and the other's sites it
    /// sacked, took and razed.</summary>
    public int[] Fallen { get; } = new int[2];
    public int[] Levies { get; } = new int[2];
    public int[] Raids { get; } = new int[2];
    public int[] LastRaid { get; } = new int[2];
    public int[] Sacks { get; } = new int[2];
    public int[] Taken { get; } = new int[2];
    public int[] Razed { get; } = new int[2];

    /// <summary>Which side a people is (0: A, 1: B).</summary>
    public int Side(int civ) => civ == A ? 0 : 1;
    /// <summary>The other people.</summary>
    public int Other(int civ) => civ == A ? B : A;
}

/// <summary>
/// Wars between peoples (docs/design/combat.md, Wars between peoples). A civilization hostile to another people may go to
/// war with it (a roll a day; never at Peaceful, not in a truce; wild folk never begin one, but may be warred on). At war,
/// their champions fight on sight, pacts end, and each side (wild folk excepted) sends war bands against the other's
/// nearest site: they march off the map, come on some way out, make for its heart and hold it as a colony would. The site's
/// own defence (its levy, its champions, the hold) is the same as against a colony; held long enough, the victor takes it
/// (it joins the victor's people, its rooms and the folk who stay with it, the band's champions its garrison) or, with no
/// room for more sites, razes it. Peace comes when one side is worn down (its opinion of the other plus its losses and the
/// days of war) and the other is no longer bent on war.
/// </summary>
public sealed partial class Wars
{
    private readonly List<Feud> _feuds = new();
    public IReadOnlyList<Feud> Feuds => _feuds;

    /// <summary>The war between two peoples (either way round), or null.</summary>
    public Feud? FeudBetween(int civA, int civB)
    {
        foreach (var x in _feuds)
            if ((x.A == civA && x.B == civB) || (x.A == civB && x.B == civA)) return x;
        return null;
    }

    /// <summary>The war between the peoples two factions are, or null (either is a colony, or they're at peace).</summary>
    private Feud? FeudOf(ColonySim sim, int a, int b)
    {
        if ((uint)a >= (uint)sim.Factions.Count || (uint)b >= (uint)sim.Factions.Count) return null;
        int ca = sim.Factions[a].Civ, cb = sim.Factions[b].Civ;
        return ca >= 0 && cb >= 0 ? FeudBetween(ca, cb) : null;
    }

    /// <summary>The wars a people is fighting with other peoples.</summary>
    public IEnumerable<Feud> FeudsOf(int civ)
    {
        foreach (var x in _feuds)
            if (x.A == civ || x.B == civ) yield return x;
    }

    /// <summary>A side's will to go on: its opinion of the other, plus its weariness (its fallen, its sites sacked, taken and
    /// razed, the days of war). It sues for peace at <see cref="Balance.WarSuesAt"/>.</summary>
    public int FeudScore(ColonySim sim, Feud x, int civ)
    {
        int s = x.Side(civ), o = 1 - s;
        var me = sim.Civs.All[civ];
        return me.Opinion(sim, sim.Civs.All[x.Other(civ)].Faction) + Balance.WarWeariness * x.Fallen[s] + Balance.WarLevyWeariness * x.Levies[s]
               + Balance.WarSackWeariness * x.Sacks[o] + Balance.WarTakeWeariness * (x.Taken[o] + x.Razed[o]) + (int)(Balance.WarDayWeariness * (sim.Civs.Day - x.Since));
    }

    private void FeudFallen(ColonySim sim, int faction, int byFaction, bool levy)
    {
        if (_feuds.Count == 0 || (uint)faction >= (uint)sim.Factions.Count || sim.Factions[faction].Civ is var civ && civ < 0) return;
        foreach (var x in _feuds)
        {
            if (x.A != civ && x.B != civ) continue;
            if (byFaction >= 0 && sim.Factions[byFaction].Civ != x.Other(civ)) continue;
            if (levy) x.Levies[x.Side(civ)]++; else x.Fallen[x.Side(civ)]++;
        }
    }

    /// <summary>A people's day of war with other peoples: peace where one side is worn down, war bands where due, and maybe
    /// a new war on a people it is hostile to.</summary>
    private void FeudDay(ColonySim sim, Civilizations civs, Civilization civ)
    {
        foreach (var x in _feuds.Where(x => x.A == civ.Id || x.B == civ.Id).ToList())
        {
            var other = civs.All[x.Other(civ.Id)];
            if (civs.Day - x.Since >= Balance.WarMinDays && FeudScore(sim, x, civ.Id) >= Balance.WarSuesAt
                && (other.Wild || FeudScore(sim, x, other.Id) > Balance.CivHostile))
            {
                FeudPeace(sim, x, $"{civ.Name} sue {other.Name} for peace, worn down by their war. It is over");
                continue;
            }
            MaybeFeudRaid(sim, civs, civ, other, x);
        }
        if (civ.Level <= 0) return;
        foreach (var other in civs.All)
        {
            if (other == civ || other.Gone || FeudBetween(civ.Id, other.Id) is not null) continue;
            if (civ.Stance(sim, other.Faction) != CivStance.Hostile || civs.Day - LastPeace(civ.Id, other.Faction) < Balance.WarTruceDays) continue;
            if (Noise.Hash(civ.Seed, civs.Day, other.Id, 0x3b1) >= Balance.FeudDeclareChance) continue;
            DeclareFeud(sim, civ, other);
        }
    }

    internal void DeclareFeud(ColonySim sim, Civilization a, Civilization b)
    {
        if (a == b || FeudBetween(a.Id, b.Id) is not null) return;
        var x = new Feud { A = a.Id, B = b.Id, Since = sim.Civs.Day };
        x.LastRaid[0] = x.LastRaid[1] = sim.Civs.Day;
        _feuds.Add(x);
        a.Ensure(sim.Factions.Count);
        b.Ensure(sim.Factions.Count);
        a.PactList[b.Faction] = b.PactList[a.Faction] = CivPact.None;
        b.Regard[a.Faction] = Math.Clamp(b.Regard[a.Faction] - Balance.DiploWar, -Balance.DiploRegardMax, Balance.DiploRegardMax);
        Version++;
        sim.Announce(Lore.Voice.Say(sim, "world_war", -1, a.Id * 31 + b.Id, ("a", a.Name), ("b", b.Name)));
    }

    internal void FeudPeace(ColonySim sim, Feud x, string message)
    {
        _feuds.Remove(x);
        var a = sim.Civs.All[x.A];
        var b = sim.Civs.All[x.B];
        foreach (var (p, q) in new[] { (a, b), (b, a) })
        {
            _peace.RemoveAll(e => e.Civ == p.Id && e.Faction == q.Faction);
            _peace.Add((p.Id, q.Faction, sim.Civs.Day));
            p.Ensure(sim.Factions.Count);
            p.Grudge[q.Faction] /= 2;
            p.Regard[q.Faction] = Math.Clamp(p.Regard[q.Faction] + Balance.DiploPeace, -Balance.DiploRegardMax, Balance.DiploRegardMax);
        }
        foreach (var band in _bands)
            if (band.TargetSite >= 0 && band.Leg == BandLeg.Raiding && (band.Civ == a.Id && band.Colony == b.Faction || band.Civ == b.Id && band.Colony == a.Faction))
                Retreat(sim, band);
        Version++;
        sim.Announce($"Word comes: {message}");
    }

    /// <summary>A people that is no more: its wars with other peoples end.</summary>
    private void EndFeuds(ColonySim sim, Civilization civ)
    {
        foreach (var x in _feuds.Where(x => x.A == civ.Id || x.B == civ.Id).ToList())
        {
            _feuds.Remove(x);
            foreach (var band in _bands)
                if (band.TargetSite >= 0 && band.Leg == BandLeg.Raiding && (band.Civ == civ.Id || band.Colony == civ.Faction)) Retreat(sim, band);
        }
    }

    private void MaybeFeudRaid(ColonySim sim, Civilizations civs, Civilization civ, Civilization other, Feud x)
    {
        if (civ.Wild) return; // wild folk defend, never march
        int every = (int)MathF.Ceiling(Balance.RaidDays[Math.Clamp(civ.Level, 0, Balance.RaidDays.Length - 1)] * Balance.FeudRaidSlower);
        int s = x.Side(civ.Id);
        if (every <= 0 || civs.Day - x.LastRaid[s] < every) return;
        foreach (var b in _bands)
            if (b.Civ == civ.Id && b.Colony == other.Faction) return; // one band at a time
        if (Noise.Hash(civ.Seed, civs.Day, other.Id, 0x3b2) >= Balance.RaidChance) return;
        if (SendAgainstSite(sim, civs, civ, other, null) is null) return;
        x.Raids[s]++;
        x.LastRaid[s] = civs.Day;
    }

    /// <summary>A war band of a people against the nearest site of another (not a colony's heart it holds), from its own
    /// site nearest that with champions to spare. Null if it has none to send or nowhere to send them.</summary>
    internal WarBand? SendAgainstSite(ColonySim sim, Civilizations civs, Civilization civ, Civilization other, long? march)
    {
        CivSite? from = null, to = null;
        float best = float.MaxValue;
        foreach (var s in civ.SiteList)
        {
            if (s.Outpost || !s.ChampionIds.Any(id => CivRules.ChampionOf(sim, id) is { Downed: false })) continue;
            foreach (var t in other.SiteList)
                if (!t.Outpost && Dist(s.Center, t.Center) < best) (best, from, to) = (Dist(s.Center, t.Center), s, t);
        }
        if (from is null || to is null) return null;
        var ready = from.ChampionIds.Select(id => CivRules.ChampionOf(sim, id)).OfType<Colonist>().Where(c => !c.Downed).OrderBy(c => c.Id).ToList();
        int go = Math.Min(Balance.RaidMax, ready.Count > 1 ? ready.Count - 1 : ready.Count);
        if (go <= 0) return null;
        var band = new WarBand
        {
            Id = _nextBand++, Civ = civ.Id, Site = from.Id, Colony = other.Faction, TargetSite = to.Id, From = from.Center, Leg = BandLeg.Marching,
            Goal = to.Center, Departed = sim.Tick, Siege = true,
        };
        Enlist(sim, civ, from, band, ready.Take(go).Select(c => (c, from.Id)));
        band.Until = sim.Tick + (march ?? Math.Max(Balance.CaravanMinTicks, (long)(Dist(from.Center, to.Center) * Balance.RaidTicksPerTile)));
        _bands.Add(band);
        Version++;
        return band;
    }

    /// <summary>A band against a site: each raider not fighting goes for the nearest foe it can reach, else spreads over the
    /// site's heart (whose own defence counts the hold, <see cref="DefendSite"/>). It falls back when broken, out of time, or
    /// once the site is no longer the foe's (taken or razed); while the heart is held it stays to finish.</summary>
    private void RaidSite(ColonySim sim, WarBand b)
    {
        int standing = Standing(sim, b);
        var civ = sim.Civs.All[b.Civ];
        var aim = sim.Civs.SiteById(b.TargetSite);
        bool gone = aim is not { } found || found.Civ.Faction != b.Colony;
        if (!AtWar(sim, civ.Faction, b.Colony) || standing * 2 < b.Strength || sim.Tick >= b.Until || gone)
        {
            Retreat(sim, b);
            return;
        }
        var site = aim!.Value.Site;
        if (site.SiegeBy == civ.Faction && site.SiegeHold > 0) b.Until = Math.Max(b.Until, sim.Tick + 200);
        var floor = site.Heart(sim) is { } heart ? heart.Cells.Where(c => Navigation.Movement.IsStandable(sim.World, c) && sim.Rooms.PartAt(c) == null).OrderBy(c => (c.Z, c.Y, c.X)).ToList() : [];
        int k = 0;
        foreach (var m in b.Members)
        {
            int slot = k++;
            if (m.Id < 0 || CivRules.ChampionOf(sim, m.Id) is not { Downed: false } c || c.FoeId >= 0) continue;
            if (Nearest(sim, c, b.Colony) is { } prey) c.OrderMove(prey);
            else if (floor.Count > 0) c.OrderMove(floor[(int)((long)(2 * slot + 1) * floor.Count / (2 * b.Members.Count)) % floor.Count]);
            else c.OrderMove(b.Goal);
        }
    }

    /// <summary>
    /// A people takes another's site, its heart held <see cref="Balance.TakeHoldTicks"/>: the site joins the victor (its
    /// rooms, fields and the folk who stay; the champions of the victor's bands there its garrison; it grows by the victor's
    /// rules from now on), or, when the victor has no room for more sites (<see cref="Balance.CivMaxSites"/>), it is razed.
    /// A people left with no site is no more.
    /// </summary>
    private void Conquer(ColonySim sim, Civilization loser, CivSite site, Civilization taker)
    {
        var x = FeudBetween(loser.Id, taker.Id);
        int side = x?.Side(taker.Id) ?? 0;
        if (loser.SiteList.Count(s => !s.Outpost) <= 1 && !site.Outpost)
        {
            // Its last site: it yields rather than fall (only a colony ends a people), and the war is over.
            site.SiegeHold = 0;
            loser.Ensure(sim.Factions.Count);
            loser.Regard[taker.Faction] = Math.Clamp(loser.Regard[taker.Faction] + Balance.DiploPeace, -Balance.DiploRegardMax, Balance.DiploRegardMax);
            if (x is not null) FeudPeace(sim, x, $"{loser.Name} yield to {taker.Name}, {site.Name} held against them: their war is over");
            return;
        }
        if (site.Outpost || taker.SiteList.Count(s => !s.Outpost) >= Balance.CivMaxSites[Math.Clamp(taker.Level, 0, Balance.CivMaxSites.Length - 1)])
        {
            if (x is not null) x.Razed[side]++;
            sim.Civs.Ruin(sim, loser, site, taker.Faction);
            return;
        }
        var (stayed, _) = MoveRooms(sim, loser, site, taker.Faction, won: true);
        loser.SiteList.Remove(site);
        site.Civ = taker.Id;
        taker.SiteList.Add(site);
        site.SiegeBy = -1;
        site.SiegeHold = 0;
        site.EmptyDays = 0;
        site.LevyLastFoe = long.MinValue / 2;
        site.Stuck = null;
        // The victor's champions standing there hold it.
        foreach (var band in _bands)
        {
            if (band.Civ != taker.Id || band.TargetSite != site.Id) continue;
            foreach (var m in band.Members.ToList())
            {
                if (m.Levy || m.Id < 0 || CivRules.ChampionOf(sim, m.Id) is not { } c) continue;
                band.Members.Remove(m);
                site.ChampionIds.Add(c.Id);
            }
        }
        if (x is not null) x.Taken[side]++;
        sim.Civs.Changed();
        sim.Civs.GoodsChanged();
        Version++;
        sim.Announce($"Word comes that {taker.Name} have taken {site.Name} from {loser.Name}, and {stayed} of its folk with it");
        if (loser.Gone) Fall(sim, loser);
    }

    /// <summary>Dev (tests, the feud demo): a people goes to war with another (if it isn't already) and sends a band against
    /// its nearest site at once, arriving within <paramref name="march"/> ticks. Null if it has no champions to send.</summary>
    public WarBand? DevFeud(ColonySim sim, int civA, int civB, long march = 200)
    {
        var a = sim.Civs.All[civA];
        var b = sim.Civs.All[civB];
        DeclareFeud(sim, a, b);
        foreach (var band in _bands)
            if (band.Civ == civA && band.Colony == b.Faction) return band;
        return SendAgainstSite(sim, sim.Civs, a, b, march);
    }

    // ---- Snapshot and hash ---------------------------------------------------------------------------------------------

    private void SnapSaveFeuds(BinaryWriter w)
    {
        w.Write(_feuds.Count);
        foreach (var x in _feuds)
        {
            w.Write(x.A); w.Write(x.B); w.Write(x.Since);
            foreach (var arr in new[] { x.Fallen, x.Levies, x.Raids, x.LastRaid, x.Sacks, x.Taken, x.Razed }) { w.Write(arr[0]); w.Write(arr[1]); }
        }
    }

    private void SnapLoadFeuds(BinaryReader r)
    {
        _feuds.Clear();
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            var x = new Feud { A = r.ReadInt32(), B = r.ReadInt32(), Since = r.ReadInt32() };
            foreach (var arr in new[] { x.Fallen, x.Levies, x.Raids, x.LastRaid, x.Sacks, x.Taken, x.Razed }) { arr[0] = r.ReadInt32(); arr[1] = r.ReadInt32(); }
            _feuds.Add(x);
        }
    }

    private IEnumerable<long> FeudHashParts()
    {
        foreach (var x in _feuds)
        {
            yield return x.A * 131L + x.B; yield return x.Since;
            foreach (var arr in new[] { x.Fallen, x.Levies, x.Raids, x.LastRaid, x.Sacks, x.Taken, x.Razed }) yield return arr[0] * 7919L + arr[1];
        }
    }
}
