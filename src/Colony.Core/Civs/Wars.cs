using Colony.Core.Agents;
using Colony.Core.Items;
using Colony.Core.Procedural;
using Colony.Core.Trade;
using Colony.Core.World;

namespace Colony.Core.Civs;

/// <summary>A war between a people and a colony: when it began and what each side has lost.</summary>
public sealed class War
{
    public required int Civ { get; init; }
    /// <summary>The colony it is fought with (a faction id).</summary>
    public required int Foe { get; init; }
    /// <summary>The civilization day it began.</summary>
    public required int Since { get; init; }
    /// <summary>Who declared it: true if the colony did.</summary>
    public required bool ByColony { get; init; }
    /// <summary>The people's champions fallen in it, and the colony's colonists.</summary>
    public int TheirFallen { get; internal set; }
    public int FoeFallen { get; internal set; }
    /// <summary>War bands sent, and the day the last set out.</summary>
    public int Raids { get; internal set; }
    public int LastRaid { get; internal set; }
    /// <summary>Levies fallen on each side (folk: they weary a people less than its champions).</summary>
    public int TheirLevies { get; internal set; }
    public int FoeLevies { get; internal set; }
    /// <summary>The people's sites the colony has sacked, and the times the people sacked the colony's heart.</summary>
    public int Sacks { get; internal set; }
    public int Sacked { get; internal set; }
    /// <summary>The people's sites the colony has taken, and the colony's hearts the people have taken.</summary>
    public int SitesTaken { get; internal set; }
    public int HeartsTaken { get; internal set; }
    /// <summary>The people's sites the colony has razed, and whether it razes (rather than takes) those it holds.</summary>
    public int SitesRazed { get; internal set; }
    public bool Raze { get; internal set; }
}

/// <summary>Where a war band is: on the road out, raiding on the map, falling back to where it came in, or on the road home.</summary>
public enum BandLeg : byte { Marching, Raiding, Retreating, Returning }

/// <summary>One of a war band's champions: who it is (kept while it is off the map) and, while on it, its colonist's id.</summary>
public sealed class Raider
{
    public required string Name { get; init; }
    public required int Education { get; init; }
    public int Health { get; internal set; }
    public ushort Weapon { get; internal set; } = ushort.MaxValue;
    public ushort Armour { get; internal set; } = ushort.MaxValue;
    public ushort Shield { get; internal set; } = ushort.MaxValue;
    /// <summary>Its colonist while the band is on the map (-1 off it).</summary>
    public int Id { get; internal set; } = -1;
    /// <summary>A levy's hall (room id; -1: a champion). Levies stay counted in their hall while away.</summary>
    public int Hall { get; init; } = -1;
    /// <summary>The site a champion goes home to (-1: its band's): a band gathers champions from several sites.</summary>
    public int Home { get; init; } = -1;
    public bool Levy => Hall >= 0;
}

/// <summary>
/// A war band: champions of one site sent against a colony. It marches off the map (the time the way takes, like a
/// caravan), comes onto it some way out from the colony (<see cref="Balance.RaidStandoff"/>), hunts the colony's people
/// and carries off goods from its stores, falls back to where it came in when broken, laden or out of time, and goes home.
/// </summary>
public sealed class WarBand
{
    public required int Id { get; init; }
    public required int Civ { get; init; }
    public required int Site { get; init; }
    /// <summary>The faction it is sent against: a colony, or (against a site, <see cref="TargetSite"/>) that site's people.</summary>
    public required int Colony { get; init; }
    /// <summary>The site it is sent against, in a war between peoples (-1: a colony).</summary>
    public int TargetSite { get; internal set; } = -1;
    public required TilePos From { get; init; }
    public BandLeg Leg { get; internal set; }
    /// <summary>Where it came onto the map (and leaves it), and what it makes for there.</summary>
    public TilePos Entry { get; internal set; }
    public TilePos Goal { get; internal set; }
    public long Departed { get; internal set; }
    /// <summary>When it arrives (marching), must fall back (raiding), gives up waiting for stragglers (retreating) or is home (returning).</summary>
    public long Until { get; internal set; }
    /// <summary>How many set out.</summary>
    public int Strength { get; internal set; }
    public List<Raider> Members { get; } = new();
    /// <summary>A siege host (its site's heart is <see cref="Balance.SiegeRank"/>+ and the colony has a heart): it makes for
    /// the colony's heart monument and sacks it once held long enough, rather than looting stores.</summary>
    public bool Siege { get; internal set; }
    /// <summary>Ticks it has held the colony's heart (worn away when defenders come), and whether it has sacked it.</summary>
    public long Hold { get; internal set; }
    public bool Sacked { get; internal set; }
    /// <summary>What it has carried off: goods by item index.</summary>
    public List<(int Type, int Count)> Loot { get; } = new();

    /// <summary>How far along the road it is (0..1), for the view.</summary>
    public float Along(long tick) => Math.Clamp((tick - Departed) / (float)Math.Max(1, Until - Departed), 0f, 1f);

    public float LootWorth => Loot.Sum(l => CivTrade.Value(new ItemType((ushort)l.Type)) * l.Count);
}

/// <summary>
/// War between the peoples and the colonies (<see cref="Civilizations.Wars"/>; docs/design/combat.md). A people hostile to a
/// colony may declare war on it (a roll a day, never when peaceful, not within a truce after the last peace); a colony may
/// declare war on a people (the Peoples window). At war, the two sides' colonists fight on sight (<see cref="AtWar"/>),
/// nobody trades, pacts end and no envoys come; the people sends war bands of its champions (<see cref="WarBand"/>) every
/// few days. Peace comes when the people's opinion, plus its weariness (its champions fallen and the days the war has
/// lasted), climbs far enough: it sues for peace itself at <see cref="Balance.WarSuesAt"/>, and agrees when asked once it
/// is no longer bent on war (<see cref="Balance.CivHostile"/>). Deterministic: rolls hash its seed, the day and the colony.
/// </summary>
public sealed partial class Wars
{
    private readonly List<War> _wars = new();
    private readonly List<WarBand> _bands = new();
    /// <summary>The day each (people, colony) pair last made peace: (civ, faction, day).</summary>
    private readonly List<(int Civ, int Faction, int Day)> _peace = new();
    private int _nextBand = 1;

    public IReadOnlyList<War> All => _wars;
    public IReadOnlyList<WarBand> Bands => _bands;
    /// <summary>Whether any war is being fought (fighting and fleeing are skipped otherwise).</summary>
    public bool Any => _wars.Count > 0 || _feuds.Count > 0;
    /// <summary>Bumps when a war begins or ends or a band sets out, arrives, falls back or comes home.</summary>
    public int Version { get; private set; }
    internal void Touch() => Version++;

    /// <summary>Whether two factions are at war (either way round).</summary>
    public bool AtWar(ColonySim sim, int a, int b)
    {
        if (a == b) return false;
        if (_feuds.Count > 0 && FeudOf(sim, a, b) is not null) return true;
        foreach (var w in _wars)
        {
            int f = sim.Civs.All[w.Civ].Faction;
            if ((f == a && w.Foe == b) || (f == b && w.Foe == a)) return true;
        }
        return false;
    }

    private long _perilTick = -1;
    private int _perilFaction = -1;
    private readonly List<(TilePos Center, int Reach)> _peril = new();

    /// <summary>
    /// Whether a cell lies near a site of a people at war with the colony (within <see cref="Balance.SiegeNear"/> of its
    /// heart), unless the colony holds that heart under siege: where its workers don't go of their own accord. After a
    /// battle at a site, its haulers walked in alone for the arms dropped there and were struck down or carried off, and a
    /// prison labourer sent to fetch them was freed by its own people (a playtest). Derived each tick, not saved.
    /// </summary>
    public bool Perilous(ColonySim sim, int faction, TilePos p)
    {
        if (_wars.Count == 0) return false;
        if (_perilTick != sim.Tick || _perilFaction != faction)
        {
            _perilTick = sim.Tick;
            _perilFaction = faction;
            _peril.Clear();
            foreach (var w in _wars)
            {
                if (w.Foe != faction) continue;
                foreach (var site in sim.Civs.All[w.Civ].SiteList)
                    if (!(site.SiegeBy == faction && site.SiegeHold > 0)) _peril.Add((site.Center, site.Outpost ? Balance.WarFleeRange : Balance.SiegeNear)); // a heart they hold: just round it
            }
        }
        foreach (var c in _peril)
            if (Math.Max(Math.Abs(c.Center.X - p.X), Math.Abs(c.Center.Y - p.Y)) <= c.Reach) return true;
        return false;
    }

    /// <summary>The war between a people and a colony, or null.</summary>
    public War? Between(int civ, int colony)
    {
        foreach (var w in _wars)
            if (w.Civ == civ && w.Foe == colony) return w;
        return null;
    }

    /// <summary>A site's champions away with a war band (so it doesn't raise new ones in their place).</summary>
    public int AwayFrom(CivSite site)
    {
        int n = 0;
        foreach (var b in _bands)
            foreach (var m in b.Members)
                if (!m.Levy && (m.Home >= 0 ? m.Home : b.Site) == site.Id) n++;
        return n;
    }

    /// <summary>Whether a colonist is one of a band's raiders on the map.</summary>
    public WarBand? BandOf(int colonistId)
    {
        foreach (var b in _bands)
            foreach (var m in b.Members)
                if (m.Id == colonistId) return b;
        return null;
    }

    /// <summary>A people's opinion of a colony plus its weariness of the war, less its zeal while it is winning (the colony's
    /// colonists fallen or carried off, its heart sacked): what peace hangs on.</summary>
    public int PeaceScore(ColonySim sim, Civilization civ, War war) =>
        civ.Opinion(sim, war.Foe) + Balance.WarWeariness * war.TheirFallen + Balance.WarLevyWeariness * war.TheirLevies + Balance.WarSackWeariness * war.Sacks + Balance.WarTakeWeariness * (war.SitesTaken + war.SitesRazed)
        - Balance.WarVictoryZeal * war.FoeFallen - Balance.WarSackZeal * war.Sacked + (int)(Balance.WarDayWeariness * (sim.Civs.Day - war.Since));

    // ---- Beginning and ending ------------------------------------------------------------------------------------------

    internal void Declare(ColonySim sim, Civilization civ, int colony, bool byColony)
    {
        if (Between(civ.Id, colony) is not null) return;
        _wars.Add(new War { Civ = civ.Id, Foe = colony, Since = sim.Civs.Day, ByColony = byColony, LastRaid = sim.Civs.Day });
        civ.Ensure(sim.Factions.Count);
        civ.PactList[colony] = CivPact.None;
        Version++;
        if (!byColony) sim.Announce($"{civ.Name} have declared war on you! Their champions will come: draft your colonists and call the levy to meet them", colony, EventKind.Raid);
        sim.Chronicle.Record(sim, colony, Lore.ChronicleKind.War, $"The War with {civ.Name}",
            byColony ? $"{sim.Factions[colony].Name} went to war with {civ.Name}" : $"{civ.Name} declared war on {sim.Factions[colony].Name}", 2);
    }

    /// <summary>Whether a people has clearly won its war with a colony (<see cref="Balance.WarVictorious"/>).</summary>
    public static bool Victorious(War war)
    {
        int won = Balance.WarVictoryZeal * war.FoeFallen + Balance.WarSackZeal * war.Sacked + Balance.WarHeartZeal * war.HeartsTaken;
        int lost = Balance.WarWeariness * war.TheirFallen + Balance.WarLevyWeariness * war.TheirLevies + Balance.WarSackWeariness * war.Sacks + Balance.WarTakeWeariness * (war.SitesTaken + war.SitesRazed);
        return won >= Balance.WarVictorious && won > 2 * lost;
    }

    /// <summary>A people that has won dictates peace: a tribute from the colony's stores (what it has most worth of, up to
    /// <see cref="Balance.WarVictorTribute"/> marks, never more than half of any), its own captives back, the colony's kept
    /// (to be ransomed), the colony's heart given back.</summary>
    private void VictorsPeace(ColonySim sim, Civilization civ, War war)
    {
        int colony = war.Foe;
        var goods = new List<(int Type, int Count)>();
        var site = civ.SiteList.FirstOrDefault(s => !s.Outpost);
        if (site is not null) Diplomacy.Tribute(sim, civ, site, colony, goods, Balance.WarVictorTribute);
        sim.Relics.Surrender(sim, colony, civ); // and every relic of its making the colony holds
        foreach (var (type, count) in goods) Diplomacy.Take(sim, colony, new ItemType((ushort)type), count);
        string paid = goods.Count == 0 ? "there was nothing to take" : $"they take {string.Join(", ", goods.Select(g => $"{g.Count} {new ItemType((ushort)g.Type).Name.ToLowerInvariant()}"))}";
        int kept = _held.Count(h => h.Colony == colony && HolderOf(sim, h) == civ);
        MakePeace(sim, civ, war, $"{civ.Name} have won the war and dictate peace: {paid}" + (kept > 0 ? $", and keep the {kept} of yours they hold (ransom them in the Peoples window)" : ""), keepHeld: true);
    }

    internal void MakePeace(ColonySim sim, Civilization civ, War war, string message, bool keepHeld = false)
    {
        _wars.Remove(war);
        _peace.RemoveAll(p => p.Civ == civ.Id && p.Faction == war.Foe);
        _peace.Add((civ.Id, war.Foe, sim.Civs.Day));
        civ.Ensure(sim.Factions.Count);
        civ.Grudge[war.Foe] /= 2;
        civ.Regard[war.Foe] = Math.Clamp(civ.Regard[war.Foe] + Balance.DiploPeace, -Balance.DiploRegardMax, Balance.DiploRegardMax);
        foreach (var b in _bands)
            if (b.Civ == civ.Id && b.Colony == war.Foe && b.Leg == BandLeg.Raiding) Retreat(sim, b);
        foreach (var site in civ.SiteList.ToList()) // hearts of the colony they hold are given back
            if (site.TakenFrom == war.Foe && site.Heart(sim) is { } heart)
            {
                HandOver(sim, civ, site, war.Foe, won: false);
                message += $". They give back {heart.Name}";
            }
        Version++;
        sim.Announce(message, war.Foe, EventKind.Good);
        int days = sim.Civs.Day - war.Since;
        string colonyName = sim.Factions[war.Foe].Name;
        sim.Chronicle.Record(sim, war.Foe, Lore.ChronicleKind.Peace, $"The Peace with {civ.Name}",
            keepHeld ? $"{civ.Name} won their war with {colonyName} after {days} days and dictated the peace"
                     : $"The war between {colonyName} and {civ.Name} ended after {days} days", 2);
        ReturnCaptives(sim, civ, war.Foe, keepHeld); // each side gives back the other's captives (slaves stay; a victor keeps those it holds)
    }

    private int LastPeace(int civ, int faction)
    {
        foreach (var p in _peace)
            if (p.Civ == civ && p.Faction == faction) return p.Day;
        return int.MinValue / 2;
    }

    /// <summary>A colony declares war on a people.</summary>
    internal string DeclareByColony(ColonySim sim, Civilization civ, int colony)
    {
        if (Between(civ.Id, colony) is not null) return $"You are already at war with {civ.Name}";
        if (civ.Wild) return $"{civ.Name} have no champions to fight: there is nobody to make war on";
        if (civ.Gone) return $"{civ.Name} are no more";
        Declare(sim, civ, colony, byColony: true);
        civ.Regard[colony] = Math.Clamp(civ.Regard[colony] - Balance.DiploWar, -Balance.DiploRegardMax, Balance.DiploRegardMax);
        return $"You declare war on {civ.Name}. Their champions are your foes now, and they will send war bands against you";
    }

    /// <summary>A colony offers a people peace: agreed once the war has gone on a few days and they are no longer bent on it.</summary>
    internal string OfferPeace(ColonySim sim, Civilization civ, int colony)
    {
        if (Between(civ.Id, colony) is not { } war) return $"You are not at war with {civ.Name}";
        int days = sim.Civs.Day - war.Since, score = PeaceScore(sim, civ, war);
        if (days < Balance.WarMinDays) return $"{civ.Name} will not talk of peace yet: the war is only {days} day{(days == 1 ? "" : "s")} old";
        if (score <= Balance.CivHostile)
            return $"{civ.Name} refuse peace: {(war.FoeFallen + war.Sacked > war.TheirFallen + war.Sacks ? "they think they are winning" : "they are still bent on war")} (peace score {score:+0;-0;0}, they agree above {Balance.CivHostile:+0;-0}). Strike down their champions, sack their sites, or wait them out";
        MakePeace(sim, civ, war, $"{civ.Name} accept your offer of peace. The war is over");
        return $"{civ.Name} accept peace";
    }

    /// <summary>A colonist (or a levy) fell for good: counted against its side in every war it was part of.</summary>
    internal void Fallen(ColonySim sim, int faction, int byFaction, bool levy = false)
    {
        FeudFallen(sim, faction, byFaction, levy);
        foreach (var w in _wars)
        {
            int f = sim.Civs.All[w.Civ].Faction;
            if (faction == f && (byFaction < 0 || byFaction == w.Foe)) { if (levy) w.TheirLevies++; else w.TheirFallen++; }
            else if (faction == w.Foe && (byFaction < 0 || byFaction == f)) { if (levy) w.FoeLevies++; else w.FoeFallen++; }
        }
    }

    // ---- A people's day ------------------------------------------------------------------------------------------------

    /// <summary>A people's day of war: it may declare war on a colony it is hostile to, send a war band where one is due,
    /// and sue for peace once worn down.</summary>
    internal void Day(ColonySim sim, Civilizations civs, Civilization civ, bool live)
    {
        if (!live || civ.Wild || civ.Gone) return;
        for (int f = 0; f < sim.Factions.Count; f++)
        {
            if (sim.Factions[f].IsCiv || sim.Factions[f].Landing is null) continue;
            if (Between(civ.Id, f) is { } war)
            {
                if (civs.Day - war.Since >= Balance.WarMinDays && PeaceScore(sim, civ, war) >= Balance.WarSuesAt)
                {
                    MakePeace(sim, civ, war, $"{civ.Name} sue for peace, worn down by the war. It is over");
                    continue;
                }
                if (civs.Day - war.Since >= Balance.WarMinDays && Victorious(war))
                {
                    VictorsPeace(sim, civ, war);
                    continue;
                }
                MaybeRaid(sim, civs, civ, war);
            }
            else if (civ.Level > 0 && civ.Stance(sim, f) == CivStance.Hostile && civs.Day - LastPeace(civ.Id, f) >= Balance.WarTruceDays
                     && Noise.Hash(civ.Seed, civs.Day, f, 0x3a7) < Balance.WarDeclareChance)
                Declare(sim, civ, f, byColony: false);
        }
        FeudDay(sim, civs, civ);
    }

    private void MaybeRaid(ColonySim sim, Civilizations civs, Civilization civ, War war)
    {
        int every = Balance.RaidDays[Math.Clamp(civ.Level, 0, Balance.RaidDays.Length - 1)];
        if (every <= 0 || civs.Day - war.LastRaid < every) return;
        foreach (var b in _bands)
            if (b.Civ == civ.Id && b.Colony == war.Foe) return; // one band at a time
        if (Noise.Hash(civ.Seed, civs.Day, war.Foe, 0x3a8) >= Balance.RaidChance) return;
        Send(sim, civs, civ, war, march: null);
    }

    /// <summary>Dev (the war demo): a war band of a people at war with a colony (declared now if need be) sets out at once,
    /// arriving within <paramref name="march"/> ticks. Null if it has no champions to send.</summary>
    public WarBand? DevRaid(ColonySim sim, int civId, int colony, long march = 200)
    {
        var civ = sim.Civs.All[civId];
        if (Between(civId, colony) is null) Declare(sim, civ, colony, byColony: true);
        var war = Between(civId, colony)!;
        foreach (var b in _bands)
            if (b.Civ == civId && b.Colony == colony) return b;
        return Send(sim, sim.Civs, civ, war, march);
    }

    private WarBand? Send(ColonySim sim, Civilizations civs, Civilization civ, War war, long? march)
    {
        if (sim.ArrivalSpots(1, war.Foe) is not [var goal, ..]) return null;
        // From its sites nearest the colony with champions to spare (each keeps one home unless it has only one, and only the
        // nearest sends its last): up to RaidSites of them, none much further than the nearest. One site's champions made
        // a band of one champion and a levy, a people of thousands at war sending a pair a week (a playtest).
        List<Colonist> Ready(CivSite s) => s.ChampionIds.Select(id => CivRules.ChampionOf(sim, id)).OfType<Colonist>().Where(c => !c.Downed).OrderBy(c => c.Id).ToList();
        var sites = civ.SiteList.Where(s => !s.Outpost && Ready(s).Count > 0).OrderBy(s => Dist(s.Center, goal)).ThenBy(s => s.Id).ToList();
        if (sites.Count == 0) return null;
        var from = sites[0];
        float near = Dist(from.Center, goal);
        var go = new List<(Colonist Champion, int Home)>();
        foreach (var s in sites.Take(Math.Max(1, Balance.RaidSites[Math.Clamp(civ.Level, 0, Balance.RaidSites.Length - 1)])))
        {
            if (s != from && Dist(s.Center, goal) > near * Balance.RaidSiteSpread + 40) break;
            var ready = Ready(s);
            int give = ready.Count > 1 ? ready.Count - 1 : s == from ? ready.Count : 0;
            foreach (var c in ready.Take(Math.Min(give, Balance.RaidMax - go.Count))) go.Add((c, s.Id));
            if (go.Count >= Balance.RaidMax) break;
        }
        if (go.Count == 0) return null;
        var band = new WarBand { Id = _nextBand++, Civ = civ.Id, Site = from.Id, Colony = war.Foe, From = from.Center, Leg = BandLeg.Marching, Goal = goal, Departed = sim.Tick };
        int levies = Enlist(sim, civ, from, band, go);
        int champions = go.Count;
        band.Siege = from.Rank(sim) >= Balance.SiegeRank && band.Members.Count >= Balance.SiegeMinBand && sim.Factions[war.Foe].Folk.Heart is not null;
        band.Until = sim.Tick + (march ?? Math.Max(Balance.CaravanMinTicks, (long)(Dist(from.Center, goal) * Balance.RaidTicksPerTile)));
        _bands.Add(band);
        war.Raids++;
        war.LastRaid = civs.Day;
        Version++;
        long hours = (band.Until - sim.Tick) * 24 / Balance.Day;
        string who = $"{champions} champion{(champions == 1 ? "" : "s")}{(levies > 0 ? $" and {levies} {(levies == 1 ? "levy" : "levies")}" : "")}";
        int fromSites = go.Select(g => g.Home).Distinct().Count();
        string where = fromSites > 1 ? $"{from.Name} and {fromSites - 1} more of their sites" : from.Name;
        sim.Announce(band.Siege
            ? $"A host of {who} of {civ.Name} sets out from {where} to lay siege to your {sim.Factions[war.Foe].Folk.MonumentWord(sim).ToLowerInvariant()}: it will be here in about {Math.Max(1, hours)} hours"
            : $"A war band of {who} of {civ.Name} sets out from {where} against you: it will be here in about {Math.Max(1, hours)} hours", war.Foe, EventKind.Raid);
        return band;
    }

    /// <summary>Champions set out with a band (off the map, their gear on its record; each remembers its own site), and folk
    /// of the nearest site's halls go along as levies (counted in their halls all the while), more on harder difficulties.
    /// Returns the levies.</summary>
    private static int Enlist(ColonySim sim, Civilization civ, CivSite from, WarBand band, IEnumerable<(Colonist Champion, int Home)> champions)
    {
        int go = 0;
        foreach (var (c, home) in champions)
        {
            band.Members.Add(new Raider
            {
                Name = c.Name, Education = c.Education, Health = c.Health, Home = home,
                Weapon = c.Weapon?.Index ?? ushort.MaxValue, Armour = c.Armour?.Index ?? ushort.MaxValue, Shield = c.Shield?.Index ?? ushort.MaxValue,
            });
            foreach (var s in civ.SiteList) s.ChampionIds.Remove(c.Id);
            sim.Withdraw(c);
            go++;
        }
        var halls = from.Halls(sim);
        int levies = halls.Count == 0 ? 0 : Math.Min(Balance.RaidLevyMax, Math.Min((int)(go * Balance.RaidLevies[Math.Clamp(civ.Level, 0, Balance.RaidLevies.Length - 1)]), from.Folk(sim) / Balance.CivFolkPerLevy));
        var (lw, la, ls) = civ.Rules.LevyArms(sim, from);
        for (int k = 0; k < levies; k++)
            band.Members.Add(new Raider
            {
                Name = sim.NameFor(civ.Faction, civ.Seed + band.Id * 131 + k, sim.ColonistsEver + k), Education = 0, Health = Balance.LevyHealth, Hall = halls[k % halls.Count].Id,
                Weapon = lw?.Index ?? ushort.MaxValue, Armour = la?.Index ?? ushort.MaxValue, Shield = ls?.Index ?? ushort.MaxValue,
            });
        band.Strength = band.Members.Count;
        return levies;
    }

    private static float Dist(TilePos a, TilePos b) => MathF.Sqrt((float)(a.X - b.X) * (a.X - b.X) + (float)(a.Y - b.Y) * (a.Y - b.Y));

    // ---- Bands on the way and on the map --------------------------------------------------------------------------------

    internal void Tick(ColonySim sim)
    {
        if (Any && sim.Tick % 20 == 7) Defend(sim);
        for (int i = 0; i < _bands.Count; i++)
        {
            var b = _bands[i];
            switch (b.Leg)
            {
                case BandLeg.Marching:
                    if (sim.Tick >= b.Until) Arrive(sim, b);
                    break;
                case BandLeg.Raiding:
                    if ((sim.Tick + b.Id) % 20 == 0) Raid(sim, b);
                    break;
                case BandLeg.Retreating:
                    if ((sim.Tick + b.Id) % 20 == 0) FallBack(sim, b);
                    break;
                case BandLeg.Returning:
                    if (sim.Tick >= b.Until)
                    {
                        Home(sim, b);
                        _bands.RemoveAt(i--);
                        Version++;
                    }
                    break;
            }
        }
    }

    /// <summary>It comes onto the map some way out from the colony, on the side its site lies, where it can walk in.</summary>
    private void Arrive(ColonySim sim, WarBand b)
    {
        if (b.TargetSite >= 0) b.Goal = sim.Civs.SiteById(b.TargetSite) is { } aim && aim.Civ.Faction == b.Colony ? aim.Site.Center : b.Goal; // a site: its heart
        else if (sim.ArrivalSpots(1, b.Colony) is [var spot, ..]) b.Goal = spot;
        int component = sim.Connectivity.ComponentOf(b.Goal);
        var entry = component < 0 ? null : Entry(sim, b, component);
        // Shut in behind its gates: the band comes in outside one, to batter it down.
        if (entry is null && component >= 0)
            foreach (int outside in Orders.Gates.Outside(sim, b.Colony, component))
                if ((entry = EntryToward(sim, b.From, b.Goal, outside, Balance.RaidStandoff)) is not null) break;
        if (entry is not { } at)
        {
            GoHome(sim, b); // nowhere to come in: back the way it came
            return;
        }
        b.Entry = at;
        b.Leg = BandLeg.Raiding;
        b.Departed = sim.Tick;
        b.Until = sim.Tick + Balance.RaidTicks;
        foreach (var m in b.Members)
        {
            var c = sim.AddColonist(m.Name, at, m.Education, noNeeds: true, faction: sim.Civs.All[b.Civ].Faction);
            c.Health = Math.Max(1, m.Health);
            c.Kit(Item(m.Weapon), Item(m.Armour), Item(m.Shield));
            if (m.Levy) c.SetUpLevy(sim, m.Hall);
            c.SetDrafted(sim, true);
            c.OrderMove(b.Goal);
            m.Id = c.Id;
        }
        Version++;
        var civ = sim.Civs.All[b.Civ];
        sim.Announce(b.Siege
            ? $"The host of {civ.Name} has come, {b.Members.Count} strong, at {at.X}, {at.Y}: it makes for your heart. Should it hold it unopposed, it will sack it"
            : $"Raiders of {civ.Name} have come: {b.Members.Count} strong at {at.X}, {at.Y}. Your colonists who aren't drafted will run from them", b.Colony, EventKind.Raid, at: at);
    }

    private static ItemType? Item(ushort index) => index == ushort.MaxValue ? null : new ItemType(index);

    /// <summary>Where a band comes in: on the line from the colony toward its site, <see cref="Balance.RaidStandoff"/> out
    /// (nearer if that finds nothing), a standing cell from which the colony can be walked to.</summary>
    private static TilePos? Entry(ColonySim sim, WarBand b, int component) => EntryToward(sim, b.From, b.Goal, component, Balance.RaidStandoff);

    /// <summary>Where someone coming from <paramref name="from"/> (off the map) comes onto it on the way to
    /// <paramref name="goal"/>: on the line between them, <paramref name="standoff"/> out from the goal (nearer if that finds
    /// nothing), a dry standing cell in <paramref name="component"/>. War bands and envoys come in this way.</summary>
    internal static TilePos? EntryToward(ColonySim sim, TilePos from, TilePos goal, int component, int standoff)
    {
        var w = sim.World;
        float dx = from.X - goal.X, dy = from.Y - goal.Y, len = MathF.Max(1f, MathF.Sqrt(dx * dx + dy * dy));
        for (int reach = Math.Min(standoff, (int)len); reach >= 8; reach -= 8)
        {
            int cx = Math.Clamp(goal.X + (int)(dx / len * reach), 1, w.Width - 2), cy = Math.Clamp(goal.Y + (int)(dy / len * reach), 1, w.Depth - 2);
            for (int r = 0; r <= 6; r++)
            for (int oy = -r; oy <= r; oy++)
            for (int ox = -r; ox <= r; ox++)
            {
                if (Math.Max(Math.Abs(ox), Math.Abs(oy)) != r) continue;
                int x = cx + ox, y = cy + oy;
                if (x < 0 || y < 0 || x >= w.Width || y >= w.Depth) continue;
                int top = w.LayerTop(x, y, goal.Z);
                if (top < 0 || top + 1 >= w.Height) continue;
                var p = new TilePos(x, y, top + 1);
                if (Navigation.Movement.IsStandable(w, p) && sim.Water.DepthAt(p).Depth < Balance.WadeDepth && sim.Connectivity.ComponentOf(p) == component) return p; // dry ground (not a river: dwarves sink)
            }
        }
        return null;
    }

    /// <summary>A raiding band's turn: the fallen struck off; it falls back when broken, laden or out of time; each raider
    /// not already fighting makes for the colony's nearest person, else for its stores, and carries off what it reaches.</summary>
    private void Raid(ColonySim sim, WarBand b)
    {
        if (b.TargetSite >= 0) { RaidSite(sim, b); return; }
        RaidColony(sim, b);
    }

    private void RaidColony(ColonySim sim, WarBand b)
    {
        int standing = Standing(sim, b);
        var heart = b.Siege ? sim.Factions[b.Colony].Folk.Heart : null;
        if (!AtWar(sim, sim.Civs.All[b.Civ].Faction, b.Colony) || standing * 2 < b.Strength || sim.Tick >= b.Until
            || heart is null && (b.Sacked || b.LootWorth >= Balance.RaidLoot * b.Strength))
        {
            Retreat(sim, b);
            return;
        }
        int k = 0;
        foreach (var m in b.Members)
        {
            int slot = k++;
            if (m.Id < 0 || CivRules.ChampionOf(sim, m.Id) is not { Downed: false } c || c.FoeId >= 0) continue; // fighting already
            if (Nearest(sim, c, b.Colony) is { } prey) c.OrderMove(prey);
            else if (Batter(sim, b, c, heart?.Anchor ?? b.Goal)) { } // shut out: at the colony's gate
            else if (heart is not null && heart.Floor.Count > 0)
                c.OrderMove(heart.Floor[(int)((long)(2 * slot + 1) * heart.Floor.Count / (2 * b.Members.Count)) % heart.Floor.Count]); // spread over its floor
            else if (!Loot(sim, b, c)) c.OrderMove(b.Goal);
        }
        if (heart is not null) Besiege(sim, b, heart);
    }

    /// <summary>
    /// A raider shut out of what it came for (it can't walk to <paramref name="aim"/>: the colony's gates are shut, its drawbridges
    /// up) makes for the nearest shut gate it can reach and batters it (<see cref="Balance.GateBlow"/> a turn); a broken gate lets
    /// the band in. False: it isn't shut out, or there is nothing it can batter.
    /// </summary>
    private static bool Batter(ColonySim sim, WarBand b, Colonist c, TilePos aim)
    {
        if (sim.Gates.All.Count == 0 && sim.Drawbridges.All.Count == 0) return false;
        int here = sim.Connectivity.ComponentOf(c.Position);
        if (here < 0 || sim.Connectivity.ComponentOf(aim) == here) return false;
        if (Orders.Gates.BarrierFor(sim, b.Colony, c.Position, here) is not var (thing, stand)) return false;
        if (Math.Max(Math.Abs(c.Position.X - stand.X), Math.Abs(c.Position.Y - stand.Y)) <= 1 && c.Position.Z == stand.Z)
            Orders.Gates.Strike(sim, thing, Balance.GateBlow);
        else c.OrderMove(stand);
        return true;
    }

    /// <summary>A siege host at the colony's heart: held while one of it stands in the monument and none of the colony's
    /// fighters (drafted, on its feet) is within <see cref="Balance.SiegeNear"/>; defenders coming wear its hold away. Held
    /// <see cref="Balance.SiegeHoldTicks"/>, the heart is sacked: a share of its store spent, goods carried off from the
    /// colony's stores nearest it, some of its sphere's folk flee; then the host falls back.</summary>
    private void Besiege(ColonySim sim, WarBand b, Agents.FolkSite heart)
    {
        bool inside = false;
        foreach (var m in b.Members)
            if (m.Id >= 0 && CivRules.ChampionOf(sim, m.Id) is { Downed: false } c && sim.Rooms.RoomAt(c.Position) == heart.Room) { inside = true; break; }
        bool held = inside && !Defended(sim, heart.Anchor, b.Colony);
        b.Hold = held ? b.Hold + 20 : Math.Max(0, b.Hold - 40);
        if (held) b.Until = Math.Max(b.Until, sim.Tick + 200); // a host holding a heart stays to finish what it began
        var civ = sim.Civs.All[b.Civ];
        var room = heart.Room;
        if (!b.Sacked && b.Hold >= Balance.SiegeHoldTicks)
        {
            b.Sacked = true;
            int store = (int)(room.Store * Balance.SackShare);
            room.Store -= store;
            float want = Balance.SackLoot * b.Members.Count;
            while (b.LootWorth < want && TakeNear(sim, b, heart.Anchor)) { }
            int fled = sim.Factions[b.Colony].Folk.Scatter(room, Balance.SackFolk);
            if (Between(b.Civ, b.Colony) is { } war) war.Sacked++;
            Version++;
            var lost = new List<string>();
            if (store > 0) lost.Add($"{store} {room.Type.Culture?.Good.Name.ToLowerInvariant() ?? "goods"} of its store burnt");
            lost.Add(b.LootWorth > 0 ? $"{b.LootWorth:0} marks of goods carried off" : "nothing worth carrying off found");
            if (fled > 0) lost.Add($"{fled} folk fled");
            sim.Announce($"{civ.Name} have sacked {room.Name}! {string.Join(", ", lost)}. " +
                         "Should they hold it on, it will be theirs", b.Colony, EventKind.Loss, at: room.Spot);
            sim.Chronicle.Record(sim, b.Colony, Lore.ChronicleKind.Sacked, $"The Sack of {room.Name}",
                $"{civ.Name} sacked {room.Name}: {string.Join(", ", lost)}", 2, at: room.Spot);
        }
        if (b.Hold >= Balance.TakeHoldTicks) TakeHeart(sim, b, heart);
    }

    /// <summary>
    /// A host takes the colony's heart: the monument is its people's now, an outpost (<see cref="CivSite.Outpost"/>) held by
    /// the champions of the host still on the map, which never grows and is given back at peace. The colony can take it
    /// back as it would any site (hold it). The rest of the host (its levies) goes home with the loot.
    /// </summary>
    private void TakeHeart(ColonySim sim, WarBand b, Agents.FolkSite heart)
    {
        var civs = sim.Civs;
        var civ = civs.All[b.Civ];
        var room = heart.Room;
        // Its centre: the floor cell nearest the middle of the monument.
        int mx = 0, my = 0;
        foreach (var c in room.Cells) { mx += c.X; my += c.Y; }
        mx /= Math.Max(1, room.Cells.Count); my /= Math.Max(1, room.Cells.Count);
        var center = room.Cells.Where(c => Navigation.Movement.IsStandable(sim.World, c))
            .OrderBy(c => Math.Abs(c.X - mx) + Math.Abs(c.Y - my)).ThenBy(c => (c.Z, c.Y, c.X)).FirstOrDefault(heart.Anchor);
        var site = new CivSite
        {
            Id = civs.NextSiteId(), Civ = civ.Id, Center = center, FoundedDay = civs.Day, Name = civs.NewSiteName(civ.People, civ.Seed, 100 + civ.Founded),
            Density = civ.Density, Straightness = civ.Straightness, Spread = civ.Spread, TakenFrom = b.Colony,
        };
        civ.Founded++;
        sim.Rooms.SetOwner(room, civ.Faction, won: true);
        site.RoomIds.Add(room.Id);
        int x0 = room.Cells.Min(c => c.X), y0 = room.Cells.Min(c => c.Y), x1 = room.Cells.Max(c => c.X), y1 = room.Cells.Max(c => c.Y);
        civs.Claim(site, x0, y0, x1, y1);
        site.SackedDay = civs.Day;
        civ.SiteList.Add(site);
        // Its champions on the map stay to hold it; the levies go home.
        foreach (var m in b.Members.ToList())
        {
            if (m.Levy || m.Id < 0 || CivRules.ChampionOf(sim, m.Id) is not { } c) continue;
            b.Members.Remove(m);
            site.ChampionIds.Add(c.Id);
            if (!c.Downed) c.OrderMove(center);
        }
        if (Between(b.Civ, b.Colony) is { } war) war.HeartsTaken++;
        civs.Changed();
        Version++;
        sim.Announce($"{civ.Name} have taken {room.Name}! They hold it as {site.Name} with {site.ChampionIds.Count} champion{(site.ChampionIds.Count == 1 ? "" : "s")}. " +
                     "Take it back by holding it as they did, or make peace: they will give it back", b.Colony, EventKind.Loss, at: room.Spot);
        sim.Chronicle.Record(sim, b.Colony, Lore.ChronicleKind.Fallen, $"The Fall of {room.Name}",
            $"{civ.Name} took {room.Name} and held it as {site.Name}", 3, at: room.Spot);
        Retreat(sim, b);
    }

    /// <summary>Whether a faction has a fighter fit to hold a line (drafted, on its feet, at half its health or better: one just
    /// back on its feet doesn't count) within <see cref="Balance.SiegeNear"/> of a place.</summary>
    private static bool Defended(ColonySim sim, TilePos at, int faction)
    {
        foreach (var c in sim.Colonists)
            if (c.Faction == faction && c.Drafted && !c.Downed && !c.Dead && !c.IsMachine && c.Health * 2 >= c.HealthCap &&
                Math.Max(Math.Abs(c.Position.X - at.X), Math.Abs(c.Position.Y - at.Y)) <= Balance.SiegeNear && Math.Abs(c.Position.Z - at.Z) <= 12) return true;
        return false;
    }

    /// <summary>A sack takes armfuls from the colony's store pile nearest a place (any distance). False: nothing left to take.</summary>
    private static bool TakeNear(ColonySim sim, WarBand b, TilePos at)
    {
        TilePos? best = null;
        long bestD = long.MaxValue;
        foreach (var (p, pile) in sim.Items.All)
        {
            if (pile.Available <= 0 || !CivTrade.Tradable(pile.Type) || !sim.Stockpiles.Contains(p) || sim.Stockpiles.OwnerOf(p) != b.Colony) continue;
            long d = Math.Max(Math.Abs(p.X - at.X), Math.Abs(p.Y - at.Y)) + 2L * Math.Abs(p.Z - at.Z);
            if (d < bestD || (d == bestD && (p.Z, p.Y, p.X).CompareTo((best!.Value.Z, best.Value.Y, best.Value.X)) < 0)) (best, bestD) = (p, d);
        }
        return best is { } cell && Take(sim, b, cell);
    }

    /// <summary>Carries off a few armfuls from a pile into the band's loot. False: nothing taken.</summary>
    private static bool Take(ColonySim sim, WarBand b, TilePos cell)
    {
        var type = sim.Items.All[cell].Type;
        float value = Math.Max(0.5f, CivTrade.Value(type));
        int n = Math.Max(1, (int)(Balance.RaidLoot / 4 / value)); // a few armfuls a turn
        n = sim.Items.Consume(cell, n);
        if (n <= 0) return false;
        int at = b.Loot.FindIndex(l => l.Type == type.Index);
        if (at >= 0) b.Loot[at] = (type.Index, b.Loot[at].Count + n);
        else b.Loot.Add((type.Index, n));
        return true;
    }

    private static int Standing(ColonySim sim, WarBand b)
    {
        int n = 0;
        foreach (var m in b.Members)
            if (m.Id >= 0 && CivRules.ChampionOf(sim, m.Id) is { Downed: false }) n++;
        b.Members.RemoveAll(m => m.Id >= 0 && CivRules.ChampionOf(sim, m.Id) is null); // dead
        return n;
    }

    /// <summary>The colony's nearest fighter standing (drafted) that the raider can walk to, within the band's hunting range.
    /// (Those who don't fight are struck only when they are caught near: the band doesn't hunt runners.)</summary>
    private static TilePos? Nearest(ColonySim sim, Colonist raider, int colony)
    {
        int component = sim.Connectivity.ComponentOf(raider.Position);
        TilePos? best = null;
        int bestD = Balance.RaidHunt + 1, bestId = int.MaxValue;
        foreach (var c in sim.Colonists)
        {
            if (c.Faction != colony || !c.Drafted || c.Downed || c.Dead || c.IsMachine) continue;
            int d = Math.Max(Math.Abs(c.Position.X - raider.Position.X), Math.Abs(c.Position.Y - raider.Position.Y));
            if (d > bestD || (d == bestD && c.Id > bestId)) continue;
            if (sim.Connectivity.ComponentOf(c.Position) != component) continue;
            (best, bestD, bestId) = (c.Position, d, c.Id);
        }
        return best;
    }

    /// <summary>A raider carries off goods from the colony's stores: from a pile beside it (up to its share of the band's
    /// haul), else it makes for the nearest one. False: nothing to take within reach.</summary>
    private static bool Loot(ColonySim sim, WarBand b, Colonist c)
    {
        TilePos? best = null;
        int bestD = Balance.RaidHunt + 1;
        foreach (var (p, pile) in sim.Items.All)
        {
            if (pile.Available <= 0 || !CivTrade.Tradable(pile.Type) || !sim.Stockpiles.Contains(p) || sim.Stockpiles.OwnerOf(p) != b.Colony) continue;
            int d = Math.Max(Math.Abs(p.X - c.Position.X), Math.Abs(p.Y - c.Position.Y)) + 2 * Math.Abs(p.Z - c.Position.Z);
            if (d < bestD || (d == bestD && (p.Z, p.Y, p.X).CompareTo((best!.Value.Z, best.Value.Y, best.Value.X)) < 0)) (best, bestD) = (p, d);
        }
        if (best is not { } cell) return false;
        if (bestD > 2)
        {
            c.OrderMove(cell);
            return true;
        }
        return Take(sim, b, cell);
    }

    private void Retreat(ColonySim sim, WarBand b)
    {
        b.Leg = BandLeg.Retreating;
        b.Departed = sim.Tick;
        b.Until = sim.Tick + Balance.RaidRetreatTicks;
        foreach (var m in b.Members)
            if (m.Id >= 0 && CivRules.ChampionOf(sim, m.Id) is { } c) c.OrderMove(b.Entry);
        Version++;
        var civ = sim.Civs.All[b.Civ];
        string haul = string.Join(", ", b.Loot.Select(l => $"{l.Count} {new ItemType((ushort)l.Type).Name.ToLowerInvariant()}"));
        sim.Announce(haul.Length > 0 ? Lore.Voice.Say(sim, "raiders_back_loot", b.Colony, b.Civ, ("civ", civ.Name), ("loot", haul))
            : Lore.Voice.Say(sim, "raiders_back", b.Colony, b.Civ, ("civ", civ.Name)), b.Colony, EventKind.Good);
    }

    /// <summary>A falling-back band leaves the map once every raider still on its feet is at the way out (or it gives up
    /// waiting); those left lying are lost to it (a colony takes them captive where they fell; against a site they die there).</summary>
    private void FallBack(ColonySim sim, WarBand b)
    {
        Standing(sim, b);
        bool all = true;
        foreach (var m in b.Members)
        {
            if (m.Id < 0 || CivRules.ChampionOf(sim, m.Id) is not { Downed: false } c) continue;
            if (Math.Max(Math.Abs(c.Position.X - b.Entry.X), Math.Abs(c.Position.Y - b.Entry.Y)) > 3) { all = false; c.OrderMove(b.Entry); }
        }
        if (!all && sim.Tick < b.Until) return;
        var civ = sim.Civs.All[b.Civ];
        foreach (var m in b.Members.ToList())
        {
            if (m.Id < 0 || CivRules.ChampionOf(sim, m.Id) is not { } c) { b.Members.Remove(m); continue; }
            if (c.Downed)
            {
                b.Members.Remove(m);
                if (b.TargetSite < 0) c.Capture(sim, b.Colony, null); // left behind: the colony's captive where it lies
                else
                {
                    Fallen(sim, c.Faction, b.Colony, m.Levy);
                    sim.QueueDeath(c, $"{c.Name} of {civ.Name}, left behind by the raiders, dies where they fell");
                }
                continue;
            }
            m.Health = c.Health;
            m.Weapon = c.Weapon?.Index ?? ushort.MaxValue; m.Armour = c.Armour?.Index ?? ushort.MaxValue; m.Shield = c.Shield?.Index ?? ushort.MaxValue;
            if (c.Led(sim) is { } led) CarryAway(sim, c, led, b); // off the map with the band
            m.Id = -1;
            sim.Withdraw(c);
        }
        GoHome(sim, b);
    }

    private void GoHome(ColonySim sim, WarBand b)
    {
        b.Leg = BandLeg.Returning;
        b.Departed = sim.Tick;
        b.Until = sim.Tick + Math.Max(Balance.CaravanMinTicks, (long)(Dist(b.From, b.Entry == default ? b.Goal : b.Entry) * Balance.RaidTicksPerTile));
        Version++;
    }

    /// <summary>Home: its champions take up their places at their site again (or the capital, if the site is gone), its
    /// haul goes into the site's stock.</summary>
    private static void Home(ColonySim sim, WarBand b)
    {
        var civ = sim.Civs.All[b.Civ];
        var site = civ.SiteList.FirstOrDefault(s => s.Id == b.Site) ?? civ.SiteList.FirstOrDefault(s => !s.Outpost);
        if (site is null) return;
        sim.Civs.Wars.Lodge(b, site); // those it carried off are held there
        if (site.Stock is { } stock)
            foreach (var (type, count) in b.Loot)
                if (type < stock.Length) stock[type] += count;
        foreach (var m in b.Members)
        {
            if (m.Levy) continue; // back in its hall (counted there all along)
            var own = civ.SiteList.FirstOrDefault(s => s.Id == m.Home && !s.Outpost) ?? site; // home to its own site
            if (civ.Rules.ChampionSpot(sim, own) is not { } at) continue;
            var c = sim.AddColonist(m.Name, at, m.Education, noNeeds: true, faction: civ.Faction);
            c.Health = Math.Max(1, m.Health);
            c.Kit(Item(m.Weapon), Item(m.Armour), Item(m.Shield));
            c.SetDrafted(sim, true);
            own.ChampionIds.Add(c.Id);
        }
    }

    // ---- Its sites at war: levies, defence, sieges ---------------------------------------------------------------------

    /// <summary>Every 20 ticks while a war is on: each site of a people at war looks to its defence.</summary>
    private void Defend(ColonySim sim)
    {
        foreach (var civ in sim.Civs.All)
        {
            bool atWar = false;
            foreach (var w in _wars)
                if (w.Civ == civ.Id) { atWar = true; break; }
            foreach (var x in _feuds)
                if (x.A == civ.Id || x.B == civ.Id) { atWar = true; break; }
            if (!atWar && civ.SiteList.All(s => s.LevyIds.Count == 0 && s.SiegeHold == 0)) continue;
            foreach (var site in civ.SiteList.ToList()) DefendSite(sim, civ, site); // (a site taken drops out)
        }
    }

    /// <summary>
    /// A site's defence. When foes (drafted fighters of a colony at war with it, on their feet) come within
    /// <see cref="Balance.SiegeNear"/> of its heart, it calls its levy (one in <see cref="Balance.CivFolkPerLevy"/> of its
    /// folk step out of its halls, armed by its rank) and its champions and levies not already fighting go for the nearest
    /// foe; its levy goes home once no foe has come near for <see cref="Balance.LevyStandDown"/>. Its heart is held while
    /// a foe stands in it and none of its people's fighters stands near: held <see cref="Balance.SiegeHoldTicks"/>, it is
    /// sacked (<see cref="Sack"/>); defenders coming back wear the hold away.
    /// </summary>
    private void DefendSite(ColonySim sim, Civilization civ, CivSite site)
    {
        site.LevyIds.RemoveAll(id => CivRules.ChampionOf(sim, id) is null);
        var c0 = site.Center;
        List<Colonist>? foes = null;
        foreach (var c in sim.Colonists)
            if (c.Drafted && !c.Downed && !c.Dead && !c.IsMachine && c.Faction != civ.Faction &&
                Math.Max(Math.Abs(c.Position.X - c0.X), Math.Abs(c.Position.Y - c0.Y)) <= Balance.SiegeNear && Math.Abs(c.Position.Z - c0.Z) <= 12 &&
                AtWar(sim, civ.Faction, c.Faction))
                (foes ??= new()).Add(c);
        if (foes is null)
        {
            site.SiegeHold = Math.Max(0, site.SiegeHold - 40);
            if (site.LevyIds.Count > 0 && sim.Tick - site.LevyLastFoe >= Balance.LevyStandDown)
            {
                foreach (int id in site.LevyIds.ToList())
                    if (CivRules.ChampionOf(sim, id) is { Downed: false } levy) { sim.Withdraw(levy); site.LevyIds.Remove(id); } // back into its hall
                Version++;
            }
            return;
        }
        if (site.LevyIds.Count == 0 && site.LevyLastFoe < sim.Tick - Balance.LevyStandDown && RaiseLevy(sim, civ, site) > 0) // once an alarm: the fallen aren't replaced
            sim.Announce($"{site.Name} of {civ.Name} calls its levy against you: {site.LevyIds.Count} folk take up arms", foes[0].Faction, EventKind.Raid, at: site.Center);
        site.LevyLastFoe = sim.Tick;
        // Its defenders not fighting yet go for the nearest foe they can walk to.
        foreach (int id in site.ChampionIds.Concat(site.LevyIds))
        {
            if (CivRules.ChampionOf(sim, id) is not { Downed: false } d || d.FoeId >= 0) continue;
            int component = sim.Connectivity.ComponentOf(d.Position);
            Colonist? best = null;
            int bestD = int.MaxValue;
            foreach (var f in foes)
            {
                int dist = Math.Max(Math.Abs(f.Position.X - d.Position.X), Math.Abs(f.Position.Y - d.Position.Y)) + 2 * Math.Abs(f.Position.Z - d.Position.Z);
                if (dist < bestD && sim.Connectivity.ComponentOf(f.Position) == component) (best, bestD) = (f, dist);
            }
            if (best is not null) d.OrderMove(best.Position);
        }
        // The siege of its heart.
        if (site.Heart(sim) is not { } heart) return;
        Colonist? inside = null;
        foreach (var f in foes)
            if (sim.Rooms.RoomAt(f.Position) == heart && (inside is null || f.Id < inside.Id)) inside = f;
        if (inside is not null && !Defended(sim, c0, civ.Faction))
        {
            if (site.SiegeBy != inside.Faction) { site.SiegeBy = inside.Faction; site.SiegeHold = 0; }
            long before = site.SiegeHold;
            site.SiegeHold += 20;
            if (before < Balance.SiegeHoldTicks && site.SiegeHold >= Balance.SiegeHoldTicks && !site.Outpost && sim.Civs.Day - site.SackedDay >= Balance.SackRest)
                Sack(sim, civ, site, heart, inside.Faction);
            if (site.SiegeHold >= Balance.TakeHoldTicks)
            {
                if (sim.Civs.OfFaction(inside.Faction) is { } taker) Conquer(sim, civ, site, taker); // another people
                else TakeSite(sim, civ, site, inside.Faction);
            }
        }
        else site.SiegeHold = Math.Max(0, site.SiegeHold - 40);
    }

    /// <summary>
    /// A colony takes a site, its heart held <see cref="Balance.TakeHoldTicks"/>: every room of it (monuments, halls,
    /// workshops) and its fields are the colony's now, with the folk of its halls who stay (<see cref="Balance.TakeFolk"/>
    /// flee); what is left of its stock lies strewn in its heart; its champions and levies withdraw to the people's nearest
    /// other site. A heart of the colony's own that its foes held comes back to it. A people left with no site is no more:
    /// its wars end.
    /// </summary>
    private void TakeSite(ColonySim sim, Civilization civ, CivSite site, int colony)
    {
        FreeAt(sim, site, colony); // its colonists held there are free
        sim.Relics.Strew(sim, site, $"left lying when {sim.Factions[colony].Name} took"); // its treasury, for the taking
        string heartName = site.Heart(sim)?.Name ?? site.Name;
        bool back = site.TakenFrom == colony;
        if (!site.Outpost && Between(civ.Id, colony) is { Raze: true } razing)
        {
            razing.SitesRazed++;
            sim.Civs.Ruin(sim, civ, site, colony);
            return;
        }
        float worth = site.Heart(sim) is { } heart ? Strew(sim, site, heart, 1f) : 0;
        var (stayed, fled) = HandOver(sim, civ, site, colony, won: !back);
        if (Between(civ.Id, colony) is { } war && !site.Outpost) war.SitesTaken++;
        sim.Announce(back
            ? $"You have taken back {heartName}! {civ.Name} are driven out of it"
            : $"You have taken {site.Name} from {civ.Name}! Its halls and monuments are yours, with {stayed} of its folk ({fled} fled)" +
              (worth > 0 ? $"; goods worth {worth:0} marks lie in {heartName} for the taking" : ""), colony, EventKind.Good);
        if (civ.Gone) Fall(sim, civ);
    }

    /// <summary>A site's people under arms leave it: its champions withdraw to the people's nearest other site it founded
    /// (or are gone), its levies go back among the folk.</summary>
    internal static void Evacuate(ColonySim sim, Civilization civ, CivSite site)
    {
        CivSite? refuge = null;
        foreach (var s in civ.SiteList)
            if (s != site && !s.Outpost && (refuge is null || Dist(s.Center, site.Center) < Dist(refuge.Center, site.Center))) refuge = s;
        foreach (int id in site.ChampionIds.Concat(site.LevyIds).ToList())
        {
            if (CivRules.ChampionOf(sim, id) is not { } c) continue;
            bool champion = !c.IsLevy;
            var (name, education, health) = (c.Name, c.Education, c.Health);
            var (weapon, armour, shield) = (c.Weapon, c.Armour, c.Shield);
            sim.Withdraw(c);
            if (!champion || refuge is null || civ.Rules.ChampionSpot(sim, refuge) is not { } at) continue; // levies flee among the folk
            var again = sim.AddColonist(name, at, education, noNeeds: true, faction: civ.Faction);
            again.Health = Math.Max(1, health);
            again.Kit(weapon, armour, shield);
            again.SetDrafted(sim, true);
            refuge.ChampionIds.Add(again.Id);
        }
        site.ChampionIds.Clear();
        site.LevyIds.Clear();
    }

    /// <summary>A site's rooms and fields change hands (to a colony or another people), with the folk of its halls who stay
    /// (<see cref="Balance.TakeFolk"/> flee); its champions and levies withdraw first. Returns folk stayed and fled.</summary>
    private (int Stayed, int Fled) MoveRooms(ColonySim sim, Civilization civ, CivSite site, int colony, bool won)
    {
        Evacuate(sim, civ, site);
        var from = sim.Factions[civ.Faction].Folk;
        var to = sim.Factions[colony].Folk;
        int stayed = 0, fled = 0;
        var rooms = site.Rooms(sim);
        foreach (var work in site.WorkList)
        {
            if (work.Kind == CivWorkKind.Workshop && sim.Rooms.ById(work.What) is { } shop && !rooms.Contains(shop)) rooms.Add(shop);
            if (work.Kind == CivWorkKind.Field) sim.Farms.SetOwner(work.X0, work.Y0, work.X1, work.Y1, civ.Faction, colony);
        }
        foreach (var room in rooms)
        {
            if (room.Faction != civ.Faction) continue;
            var (units, tier) = room.Type.IsHall ? from.Release(sim, room) : (0, 0);
            int gone = (int)(units * Balance.TakeFolk) / Folk.Unit * Folk.Unit;
            sim.Rooms.SetOwner(room, colony, won);
            if (!room.Type.IsHall) continue;
            to.Receive(sim, room, units - gone, tier);
            stayed += (units - gone) / Folk.Unit;
            fled += gone / Folk.Unit;
        }
        from.Follow(sim);
        to.Follow(sim);
        return (stayed, fled);
    }

    /// <summary>A site leaves its people for a colony: its rooms and fields (and the folk who stay) are the colony's, and it
    /// is a site no more. Returns folk stayed and fled.</summary>
    private (int Stayed, int Fled) HandOver(ColonySim sim, Civilization civ, CivSite site, int colony, bool won)
    {
        var moved = MoveRooms(sim, civ, site, colony, won);
        site.GoodsList.Clear();
        sim.Civs.Remove(civ, site);
        Version++;
        return moved;
    }

    /// <summary>A people has lost every site it founded: it is no more. Its wars end; hearts it held are given back.</summary>
    internal void Fall(ColonySim sim, Civilization civ)
    {
        EndFeuds(sim, civ);
        foreach (var site in civ.SiteList.ToList())
            if (site.Outpost) HandOver(sim, civ, site, site.TakenFrom, won: false);
        foreach (var w in _wars.ToList())
            if (w.Civ == civ.Id)
            {
                _wars.Remove(w);
                sim.Chronicle.Record(sim, w.Foe, Lore.ChronicleKind.PeopleFell, $"The End of {civ.Name}",
                    $"{civ.Name}, at war with {sim.Factions[w.Foe].Name}, lost the last of their sites and are no more", 3);
                foreach (var b in _bands)
                    if (b.Civ == civ.Id && b.Leg == BandLeg.Raiding) Retreat(sim, b);
            }
        Version++;
        sim.Announce(Lore.Voice.Say(sim, "civ_gone", -1, civ.Id, ("civ", civ.Name)));
    }

    /// <summary>A share of a site's stock taken out and strewn over its heart's floor (items anyone may haul). Returns its worth.</summary>
    internal static float Strew(ColonySim sim, CivSite site, Industry.Room heart, float share)
    {
        var floor = heart.Cells.Where(c => Navigation.Movement.IsStandable(sim.World, c) && sim.Rooms.PartAt(c) == null).OrderBy(c => (c.Z, c.Y, c.X)).ToList();
        float worth = 0;
        if (site.Stock is not { } stock || floor.Count == 0) return 0;
        int i = 0;
        for (int k = 0; k < stock.Length; k++)
        {
            int n = (int)(stock[k] * share);
            if (n <= 0) continue;
            stock[k] -= n;
            var type = new ItemType((ushort)k);
            // An empty cell of the heart for each good (stepping through it), so goods don't spill off it onto one another.
            int start = (i++ * 5) % floor.Count;
            var at = floor[start];
            for (int t = 1; t < floor.Count && sim.Items.TryGet(at, out var there) && there.Type != type; t++) at = floor[(start + t) % floor.Count];
            sim.Items.Drop(at, type, n);
            worth += CivTrade.Value(type) * n;
        }
        return worth;
    }

    /// <summary>A site calls its levy: up to one in <see cref="Balance.CivFolkPerLevy"/> of its folk (at most twice a war
    /// band's) step out of its halls, armed by its rank (<see cref="CivRules.LevyArms"/>), under arms. Returns how many.</summary>
    private int RaiseLevy(ColonySim sim, Civilization civ, CivSite site)
    {
        int want = Math.Min(2 * Balance.RaidLevyMax, site.Folk(sim) / Balance.CivFolkPerLevy);
        if (site.LevyIds.Count >= want) return 0;
        var halls = site.Halls(sim);
        if (halls.Count == 0) return 0;
        var (w, a, s) = civ.Rules.LevyArms(sim, site);
        for (int k = site.LevyIds.Count; k < want; k++)
        {
            var hall = halls[k % halls.Count];
            var floor = hall.Cells.Where(c => Navigation.Movement.IsStandable(sim.World, c)).OrderBy(c => (c.Z, c.Y, c.X)).ToList();
            if (floor.Count == 0) continue;
            var at = floor[(k / halls.Count * 7) % floor.Count];
            var levy = sim.AddColonist(sim.NameFor(civ.Faction, civ.Seed + site.Id * 37 + k, sim.ColonistsEver), at, noNeeds: true, faction: civ.Faction);
            levy.Kit(w, a, s);
            levy.SetUpLevy(sim, hall.Id);
            site.LevyIds.Add(levy.Id);
        }
        Version++;
        return site.LevyIds.Count;
    }

    /// <summary>
    /// A colony sacks a site: a share of its stock (<see cref="Balance.SackShare"/>) lies strewn over its heart's floor
    /// for the taking, its heart's store is spent alike, some of the folk in its sphere flee, and the people's weariness
    /// grows (<see cref="Balance.WarSackWeariness"/>). It can't be sacked again for <see cref="Balance.SackRest"/> days.
    /// </summary>
    private void Sack(ColonySim sim, Civilization civ, CivSite site, Industry.Room heart, int colony)
    {
        site.SackedDay = sim.Civs.Day;
        float worth = Strew(sim, site, heart, Balance.SackShare);
        sim.Relics.Strew(sim, site, $"strewn when {sim.Factions[colony].Name} sacked"); // its treasury
        heart.Store -= (int)(heart.Store * Balance.SackShare);
        int fled = sim.Factions[civ.Faction].Folk.Scatter(heart, Balance.SackFolk);
        if (Between(civ.Id, colony) is { } war) war.Sacks++;
        if (sim.Civs.OfFaction(colony) is { } sacker && FeudBetween(civ.Id, sacker.Id) is { } feud) feud.Sacks[feud.Side(sacker.Id)]++;
        Version++;
        sim.Announce($"You have sacked {site.Name} of {civ.Name}! Goods worth {worth:0} marks lie strewn in {heart.Name} for the taking, and {fled} of its folk flee. Hold it on and it will be yours", colony, EventKind.Good, at: heart.Spot);
        sim.Chronicle.Record(sim, colony, Lore.ChronicleKind.SackedSite, $"The Sack of {site.Name}",
            $"{sim.Factions[colony].Name} sacked {site.Name} of {civ.Name}, strewing goods worth {worth:0} marks; {fled} of its folk fled", 2, at: heart.Spot);
    }

    // ---- Snapshot and hash ---------------------------------------------------------------------------------------------

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(_nextBand);
        w.Write(_wars.Count);
        foreach (var x in _wars)
        {
            w.Write(x.Civ); w.Write(x.Foe); w.Write(x.Since); w.Write(x.ByColony);
            w.Write(x.TheirFallen); w.Write(x.FoeFallen); w.Write(x.Raids); w.Write(x.LastRaid);
            w.Write(x.TheirLevies); w.Write(x.FoeLevies); w.Write(x.Sacks); w.Write(x.Sacked);
            w.Write(x.SitesTaken); w.Write(x.HeartsTaken);
            w.Write(x.SitesRazed); w.Write(x.Raze);
        }
        w.Write(_peace.Count);
        foreach (var (civ, faction, day) in _peace) { w.Write(civ); w.Write(faction); w.Write(day); }
        w.Write(_bands.Count);
        foreach (var b in _bands)
        {
            w.Write(b.Id); w.Write(b.Civ); w.Write(b.Site); w.Write(b.Colony); Net.SnapIO.Write(w, b.From);
            w.Write((byte)b.Leg); Net.SnapIO.Write(w, b.Entry); Net.SnapIO.Write(w, b.Goal); w.Write(b.Departed); w.Write(b.Until); w.Write(b.Strength);
            w.Write(b.Members.Count);
            foreach (var m in b.Members)
            {
                w.Write(m.Name); w.Write(m.Education); w.Write(m.Health); w.Write(m.Weapon); w.Write(m.Armour); w.Write(m.Shield); w.Write(m.Id);
                w.Write(m.Hall);
                w.Write(m.Home); // version 39
            }
            w.Write(b.Siege); w.Write(b.Hold); w.Write(b.Sacked);
            w.Write(b.TargetSite); // version 36
            w.Write(b.Loot.Count);
            foreach (var (type, count) in b.Loot) { w.Write((ushort)type); w.Write(count); }
        }
        SnapSaveFeuds(w); // version 36
        SnapSaveCaptives(w); // version 37
    }

    internal void SnapLoad(BinaryReader r)
    {
        _wars.Clear(); _peace.Clear(); _bands.Clear();
        _nextBand = r.ReadInt32();
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            var x = new War { Civ = r.ReadInt32(), Foe = r.ReadInt32(), Since = r.ReadInt32(), ByColony = r.ReadBoolean() };
            x.TheirFallen = r.ReadInt32(); x.FoeFallen = r.ReadInt32(); x.Raids = r.ReadInt32(); x.LastRaid = r.ReadInt32();
            if (!Net.SnapIO.Before(33)) { x.TheirLevies = r.ReadInt32(); x.FoeLevies = r.ReadInt32(); x.Sacks = r.ReadInt32(); x.Sacked = r.ReadInt32(); }
            if (!Net.SnapIO.Before(34)) { x.SitesTaken = r.ReadInt32(); x.HeartsTaken = r.ReadInt32(); }
            if (!Net.SnapIO.Before(35)) { x.SitesRazed = r.ReadInt32(); x.Raze = r.ReadBoolean(); }
            _wars.Add(x);
        }
        int np = r.ReadInt32();
        for (int i = 0; i < np; i++) _peace.Add((r.ReadInt32(), r.ReadInt32(), r.ReadInt32()));
        int nb = r.ReadInt32();
        for (int i = 0; i < nb; i++)
        {
            var b = new WarBand { Id = r.ReadInt32(), Civ = r.ReadInt32(), Site = r.ReadInt32(), Colony = r.ReadInt32(), From = Net.SnapIO.ReadPos(r) };
            b.Leg = (BandLeg)r.ReadByte(); b.Entry = Net.SnapIO.ReadPos(r); b.Goal = Net.SnapIO.ReadPos(r); b.Departed = r.ReadInt64(); b.Until = r.ReadInt64(); b.Strength = r.ReadInt32();
            int nm = r.ReadInt32();
            for (int k = 0; k < nm; k++)
            {
                string name = r.ReadString();
                int education = r.ReadInt32(), health = r.ReadInt32();
                ushort weapon = r.ReadUInt16(), armour = r.ReadUInt16(), shield = r.ReadUInt16();
                int id = r.ReadInt32();
                int hall = Net.SnapIO.Before(33) ? -1 : r.ReadInt32();
                int home = Net.SnapIO.Before(39) ? -1 : r.ReadInt32();
                b.Members.Add(new Raider { Name = name, Education = education, Health = health, Weapon = weapon, Armour = armour, Shield = shield, Id = id, Hall = hall, Home = home });
            }
            if (!Net.SnapIO.Before(33)) { b.Siege = r.ReadBoolean(); b.Hold = r.ReadInt64(); b.Sacked = r.ReadBoolean(); }
            if (!Net.SnapIO.Before(36)) b.TargetSite = r.ReadInt32();
            int nl = r.ReadInt32();
            for (int k = 0; k < nl; k++) b.Loot.Add((r.ReadUInt16(), r.ReadInt32()));
            _bands.Add(b);
        }
        if (!Net.SnapIO.Before(36)) SnapLoadFeuds(r); else _feuds.Clear();
        _held.Clear();
        _nextHeld = 1;
        if (!Net.SnapIO.Before(37)) SnapLoadCaptives(r);
    }

    internal IEnumerable<long> HashParts()
    {
        yield return _nextBand;
        foreach (long v in FeudHashParts()) yield return v;
        foreach (long v in CaptiveHashParts()) yield return v;
        foreach (var x in _wars)
        {
            yield return x.Civ * 131L + x.Foe; yield return x.Since; yield return x.TheirFallen * 7L + x.FoeFallen; yield return x.Raids * 13L + x.LastRaid;
            yield return x.TheirLevies * 7L + x.FoeLevies; yield return x.Sacks * 31L + x.Sacked; yield return x.SitesTaken * 37L + x.HeartsTaken; yield return x.SitesRazed * 2L + (x.Raze ? 1 : 0);
        }
        foreach (var p in _peace) yield return p.Civ * 977L + p.Faction * 31L + p.Day;
        foreach (var b in _bands)
        {
            yield return b.Id; yield return (long)b.Leg; yield return b.Until; yield return b.Members.Count;
            foreach (var m in b.Members) yield return m.Id * 17L + m.Health + m.Hall * 7919L + m.Home * 104729L;
            yield return b.Hold * 2 + (b.Siege ? 1 : 0) + (b.Sacked ? 4 : 0); yield return b.TargetSite;
            yield return b.Loot.Sum(l => l.Type * 31L + l.Count);
        }
    }
}
