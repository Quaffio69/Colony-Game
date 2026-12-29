using Colony.Core.Procedural;
using Colony.Core.World;

namespace Colony.Core.Civs;

/// <summary>
/// The world's computer-run civilizations (<see cref="ColonySim.Civs"/>). Made with the world (<see cref="Create"/>): each
/// is a people of one race founding its capital where that people likes to live, away from the players' landings and from
/// peoples it dislikes, then running <see cref="CivSettings.Days"/> days of history so the world opens with sites already
/// grown. In play it runs a civilization day once a game day (half a day after the folk's): each site banks labour and
/// industry, its monuments make their good, rise and buy perks, and it builds what it lacks most; a civilization whose
/// sites have grown founds another (<see cref="CivRules"/>). Each civilization's rooms belong to its own faction, so its
/// culture presses on its neighbours' through the same borders players have.
/// </summary>
public sealed class Civilizations
{
    private readonly List<Civilization> _civs = new();
    public IReadOnlyList<Civilization> All => _civs;
    public bool Any => _civs.Count > 0;
    /// <summary>What the world was made with.</summary>
    public CivSettings Settings { get; private set; } = CivSettings.None;
    /// <summary>Civilization days run so far (history included): the clock their founding and growth go by.</summary>
    public int Day { get; private set; }
    /// <summary>Bumps when anything a view shows changes (a site founded or grown).</summary>
    public int Version { get; private set; }
    /// <summary>Bumps when the goods shown in any site's yards change.</summary>
    public int GoodsVersion { get; private set; }
    internal void GoodsChanged() => GoodsVersion++;

    /// <summary>Caravans on the road between sites and the colonies' depots (trade).</summary>
    public Caravans Caravans { get; } = new();

    /// <summary>Regard, pacts and envoys between the peoples and the colonies.</summary>
    public Diplomacy Diplomacy { get; } = new();

    /// <summary>Wars between the peoples and the colonies, and the war bands sent in them.</summary>
    public Wars Wars { get; } = new();

    /// <summary>A site by id, with its civilization; null if there is none.</summary>
    public (Civilization Civ, CivSite Site)? SiteById(int id)
    {
        foreach (var c in _civs)
            foreach (var s in c.SiteList)
                if (s.Id == id) return (c, s);
        return null;
    }
    private int _nextSite = 1;

    // Columns taken by sites' plots and roads (derived from the sites: rebuilt on load; only ever tested, never enumerated).
    private readonly HashSet<long> _plots = new(), _roads = new();

    private static long Key(int x, int y) => ((long)x << 32) | (uint)y;

    internal int NextSiteId() => _nextSite++;

    /// <summary>A name for a people's new site that no site or ruin in the world bears yet (the name pools are small).</summary>
    internal string NewSiteName(PeopleDef people, int seed, int salt)
    {
        string name = people.SiteName(seed, salt);
        for (int k = 1; k < 24 && Named(name); k++) name = people.SiteName(seed, salt + k * 7919);
        return name;
    }

    private bool Named(string name)
    {
        foreach (var civ in _civs)
            foreach (var s in civ.SiteList)
                if (s.Name == name) return true;
        foreach (var r in _ruins)
            if (r.Name == name) return true;
        return false;
    }

    /// <summary>Whether a column lies in a site's plot (or, with <paramref name="roadsToo"/>, on its roads).</summary>
    public bool Claimed(int x, int y, bool roadsToo) => _plots.Contains(Key(x, y)) || (roadsToo && _roads.Contains(Key(x, y))) || CivRules.ShunnedKeep(x, y);
    public bool IsRoad(int x, int y) => _roads.Contains(Key(x, y));

    internal void Claim(CivSite site, int x0, int y0, int x1, int y1)
    {
        site.Plots.Add((x0, y0, x1, y1));
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++) _plots.Add(Key(x, y));
    }

    internal void ClaimRoad(int x, int y) => _roads.Add(Key(x, y));

    /// <summary>A site leaves its civilization (taken in war, or a held heart given back): its plots and roads are claimed by
    /// nobody now (the claims are rebuilt from the sites that remain).</summary>
    internal void Remove(Civilization civ, CivSite site)
    {
        civ.SiteList.Remove(site);
        _plots.Clear();
        _roads.Clear();
        foreach (var c in _civs)
            foreach (var s in c.SiteList)
            {
                foreach (var p in s.Plots)
                    for (int y = p.Y0; y <= p.Y1; y++)
                    for (int x = p.X0; x <= p.X1; x++) _plots.Add(Key(x, y));
                foreach (var rc in s.RoadCells) _roads.Add(Key(rc.X, rc.Y));
                if (!s.Tunnel) foreach (var lc in s.LinkCells) _roads.Add(Key(lc.X, lc.Y));
            }
        Version++;
        GoodsVersion++;
    }

    internal void Changed() => Version++;

    // ---- Ruins ----------------------------------------------------------------------------------------------------

    private readonly List<CivRuin> _ruins = new();
    /// <summary>Sites razed or abandoned, in the order they fell.</summary>
    public IReadOnlyList<CivRuin> Ruins => _ruins;

    /// <summary>
    /// A site falls to ruin: razed by a colony at war (<paramref name="razedBy"/>), or abandoned with nobody left in it (-1).
    /// Its stock lies strewn in its heart, its champions and levy leave, its folk scatter; its rooms are gone (stations
    /// broken up), and of what it built, <see cref="Balance.RuinRoofLoss"/> of the roofs and <see cref="Balance.RuinWallLoss"/>
    /// of the walls fall in (rolled per cell: the same ruin on every peer). Its fields go wild. Its streets stay.
    /// </summary>
    internal CivRuin Ruin(ColonySim sim, Civilization civ, CivSite site, int razedBy)
    {
        float worth = site.Heart(sim) is { } heart ? Wars.Strew(sim, site, heart, 1f) : 0;
        sim.Relics.Strew(sim, site, "left in the ruin of"); // its treasury lies in the ruin
        Wars.Evacuate(sim, civ, site);
        int folk = site.Folk(sim);
        var rooms = site.Rooms(sim);
        foreach (var work in site.WorkList)
        {
            if (work.Kind == CivWorkKind.Workshop && sim.Rooms.ById(work.What) is { } shop && !rooms.Contains(shop)) rooms.Add(shop);
            if (work.Kind == CivWorkKind.Field)
                sim.Farms.RemoveBox(new TilePos(work.X0, work.Y0, 0), new TilePos(work.X1, work.Y1, sim.World.Height - 1), civ.Faction);
        }
        foreach (var room in rooms)
            if (room.Faction == civ.Faction) sim.Rooms.Delete(room);
        // What it built falls in: roofs and thin walls over every column it covered, from the ground up through its storeys
        // (a box one wider to the west and south: the walls on those sides belong to the cells there).
        var w = sim.World;
        foreach (var (x0, y0, x1, y1) in site.Plots)
            for (int y = Math.Max(0, y0 - 1); y <= Math.Min(w.Depth - 1, y1); y++)
            for (int x = Math.Max(0, x0 - 1); x <= Math.Min(w.Width - 1, x1); x++)
            {
                int ground = w.LayerTop(x, y, site.Center.Z); // its own layer: the land, or a sky island
                for (int z = Math.Max(0, ground - 1); z <= Math.Min(w.Height - 1, ground + 16); z++)
                {
                    var c = new TilePos(x, y, z);
                    if (w.RoofAt(c) != 0 && Procedural.Noise.Hash(x, y, z, 0x2a1) < Balance.RuinRoofLoss) w.SetRoof(c, 0);
                    if (x + 1 < w.Width && w.Edge(c, World.EdgeInfo.East) != 0 && Procedural.Noise.Hash(x, y, z, 0x2a2) < Balance.RuinWallLoss) w.SetEdge(c, World.EdgeInfo.East, 0);
                    if (y + 1 < w.Depth && w.Edge(c, World.EdgeInfo.North) != 0 && Procedural.Noise.Hash(x, y, z, 0x2a3) < Balance.RuinWallLoss) w.SetEdge(c, World.EdgeInfo.North, 0);
                }
            }
        site.GoodsList.Clear();
        sim.Factions[civ.Faction].Folk.Follow(sim); // its halls are gone: its folk with them
        var ruin = new CivRuin { Id = site.Id, Name = site.Name, Civ = civ.Id, Center = site.Center, Day = Day, RazedBy = razedBy };
        ruin.Plots.AddRange(site.Plots);
        _ruins.Add(ruin);
        Remove(civ, site);
        if (razedBy >= 0 && OfFaction(razedBy) is { } razer)
            sim.Announce(Lore.Voice.Say(sim, "word_razed", -1, site.Id, ("razer", razer.Name), ("site", site.Name), ("civ", civ.Name)));
        else if (razedBy >= 0)
            sim.Announce($"You have razed {site.Name} of {civ.Name}: {folk} folk scatter, its roofs and walls are thrown down" +
                         (worth > 0 ? $", and goods worth {worth:0} marks lie in its ruins for the taking" : ""), razedBy);
        else sim.Announce(Lore.Voice.Say(sim, "site_abandoned", -1, site.Id, ("site", site.Name), ("civ", civ.Name)));
        if (civ.Gone) Wars.Fall(sim, civ);
        return ruin;
    }

    /// <summary>A civilization day's count of each site that stands empty (no folk or levy): one empty
    /// <see cref="Balance.RuinEmptyDays"/> running is abandoned to ruin, unless it is the last its people founded (only war
    /// ends a people). A held heart (an outpost) never is.</summary>
    private void Abandon(ColonySim sim, Civilization civ)
    {
        foreach (var site in civ.SiteList.ToList())
        {
            if (site.Outpost) continue;
            bool empty = site.Folk(sim) == 0 && site.LevyIds.Count == 0; // champions with nobody to lead don't keep it (they leave when it falls)
            site.EmptyDays = empty ? site.EmptyDays + 1 : 0;
            if (site.EmptyDays >= Balance.RuinEmptyDays && civ.SiteList.Count(s => !s.Outpost) > 1) Ruin(sim, civ, site, -1); // never its last: only war ends a people
        }
    }

    /// <summary>The site a colonist is a champion or levy of (null: none, or away with a band).</summary>
    public CivSite? SiteOfChampion(int id)
    {
        foreach (var civ in _civs)
            foreach (var s in civ.SiteList)
                if (s.ChampionIds.Contains(id) || s.LevyIds.Contains(id)) return s;
        return null;
    }

    /// <summary>The civilization a faction is, or null for a player's colony.</summary>
    public Civilization? OfFaction(int faction)
    {
        foreach (var c in _civs)
            if (c.Faction == faction) return c;
        return null;
    }

    /// <summary>The site whose plots take in a column, or null.</summary>
    public CivSite? SiteAt(int x, int y)
    {
        if (!_plots.Contains(Key(x, y)) && !_roads.Contains(Key(x, y))) return null;
        foreach (var c in _civs)
            foreach (var s in c.SiteList)
            {
                foreach (var p in s.Plots)
                    if (x >= p.X0 && x <= p.X1 && y >= p.Y0 && y <= p.Y1) return s;
                foreach (var r in s.RoadCells)
                    if (r.X == x && r.Y == y) return s;
            }
        return null;
    }

    // ---- Making them ------------------------------------------------------------------------------------------------

    /// <summary>
    /// Makes the world's peoples (at generation, after the players' colonies have landed). The civilizations: each a people
    /// of a race in turn (from a rolled first race, so every race shows up), with its temper rolled within its people's
    /// leanings, its capital founded where its people like best. Then the wild folk: <see cref="CivSettings.Wild"/> lone
    /// sites shared out among the races' wild peoples, each wild people one faction whose sites never found others. A
    /// people with nowhere to settle is never made.
    /// </summary>
    internal void Create(ColonySim sim, CivSettings settings, int seed)
    {
        Settings = settings;
        var races = Industry.Catalog.Races;
        int count = Math.Min(Math.Min(settings.Count, CivSettings.MaxCount), Agents.Faction.Max - sim.Factions.Count);
        int offset = (int)(Noise.Hash(seed, 0, 0, 0xc1f) * races.Count) % races.Count;
        for (int i = 0; i < count; i++)
            Make(sim, settings, Peoples.Of((i + offset) % races.Count), (int)(Noise.Hash(seed, i, 1, 0xc1f) * int.MaxValue), 1);
        var wild = Enumerable.Range(0, races.Count).Select(r => Peoples.WildOf((r + offset) % races.Count)).OfType<PeopleDef>().ToList();
        int sites = Math.Clamp(settings.Wild, 0, CivSettings.MaxWild);
        for (int k = 0; k < wild.Count && sites > 0 && sim.Factions.Count < Agents.Faction.Max; k++)
        {
            int share = sites / (wild.Count - k) + (sites % (wild.Count - k) > 0 ? 1 : 0); // shared out, the first ones rounding up
            int before = SiteCount();
            Make(sim, settings, wild[k], (int)(Noise.Hash(seed, 100 + k, 1, 0xc1f) * int.MaxValue), share);
            sites -= SiteCount() - before; // what it found no room for passes on to the next (a people of the water on a dry map)
        }
        Version++;
    }

    private int SiteCount() => _civs.Sum(c => c.Sites.Count);

    /// <summary>A people as a civilization (a faction nobody plays) with up to <paramref name="sites"/> sites founded at once.</summary>
    private void Make(ColonySim sim, CivSettings settings, PeopleDef people, int civSeed, int sites)
    {
        var civ = new Civilization
        {
            Id = _civs.Count, Faction = sim.Factions.Count, Race = people.Race, PeopleIndex = people.Index, Seed = civSeed, Name = people.CivName(civSeed),
            Expansion = people.Expansion.At(Noise.Hash(civSeed, 1, 2, 0xc1f)),
            Pride = people.Pride.At(Noise.Hash(civSeed, 2, 2, 0xc1f)),
            Openness = people.Openness.At(Noise.Hash(civSeed, 3, 2, 0xc1f)),
            Density = people.Density.At(Noise.Hash(civSeed, 4, 2, 0xc1f)),
            Straightness = people.Straightness.At(Noise.Hash(civSeed, 5, 2, 0xc1f)),
            Spread = people.Spread.At(Noise.Hash(civSeed, 6, 2, 0xc1f)),
            Level = (int)settings.Difficulty,
            Style = people.Style,
        };
        civ.Presses = settings.Difficulty != CivDifficulty.Peaceful;
        civ.Warmth = (int)((civ.Openness - 0.5f) * 30 + (Noise.Hash(civSeed, 7, 2, 0xc1f) - 0.5f) * 20);
        using var layer = CivRules.InLayer(sim, civ);
        if (civ.Rules.PlaceCapital(sim, this, civ) is not { } at) return;
        var faction = sim.AddFaction(civ.Name, at);
        faction.Race = people.Race;
        faction.RaceChosen = true;
        faction.Civ = civ.Id;
        faction.Banner = Lore.Heraldry.Roll(civ.Seed, faction.Id);
        faction.Folk.Managed = civ;
        _civs.Add(civ);
        civ.LastFounded = Day;
        civ.Rules.Found(sim, this, civ, at);
        for (int s = 1; s < sites && civ.Rules.PlaceCapital(sim, this, civ) is { } more; s++) civ.Rules.Found(sim, this, civ, more);
    }

    /// <summary>Runs days of history before anyone lands: the same days as in play, without the news.</summary>
    internal void RunHistory(ColonySim sim, int days, WorldGenProgress? progress = null)
    {
        bool quiet = sim.Quiet;
        sim.Quiet = true;
        try
        {
            for (int d = 0; d < days; d++)
            {
                RunDay(sim, live: false);
                progress?.Within((d + 1f) / Math.Max(1, days));
            }
        }
        finally { sim.Quiet = quiet; }
    }

    /// <summary>Every game day, half a day after the folk's turn: a civilization day.</summary>
    internal void Tick(ColonySim sim)
    {
        if (_civs.Count == 0) return;
        Rounds(sim);
        Caravans.Tick(sim, this);
        Diplomacy.Tick(sim);
        Wars.Tick(sim);
        if (sim.Tick % Balance.Day != Balance.Day / 2) return;
        RunDay(sim, live: true);
    }

    /// <summary>Champions walk their sites' rounds, each on its own beat (<see cref="Balance.CivChampionRound"/>).</summary>
    private void Rounds(ColonySim sim)
    {
        foreach (var civ in _civs)
        {
            using var layer = CivRules.InLayer(sim, civ);
            foreach (var site in civ.SiteList)
                foreach (int id in site.ChampionIds)
                    if ((sim.Tick + id * 97L) % Balance.CivChampionRound == 0 && CivRules.ChampionOf(sim, id) is { } c) civ.Rules.Round(sim, civ, site, c);
        }
    }

    /// <summary>A civilization day: each civilization's halls (supplied by its sites), each site's growth, a new site where
    /// one is due, and its opinions of its neighbours.</summary>
    internal void RunDay(ColonySim sim, bool live)
    {
        Day++;
        foreach (var civ in _civs)
        {
            using var layer = CivRules.InLayer(sim, civ);
            civ.Ensure(sim.Factions.Count);
            var rules = civ.Rules;
            foreach (var site in civ.SiteList.ToList())
                if (site.Outpost) site.ChampionIds.RemoveAll(id => CivRules.ChampionOf(sim, id) is null); // a heart held: it never grows
                else rules.Grow(sim, this, civ, site);
            Abandon(sim, civ);
            sim.Factions[civ.Faction].Folk.ManagedDay(sim);
            Expand(sim, civ, live);
            foreach (var site in civ.SiteList.ToList())
                if (!site.Outpost && site.LinkedTo < 0 && Day - site.LinkTried >= CivRules.LinkRetryDays) rules.Link(sim, this, civ, site);
            Drift(sim, civ);
            Diplomacy.Day(sim, this, civ, live);
            Wars.Day(sim, this, civ, live);
            sim.Relics.CivDay(sim, this, civ, live); // relics made, taken up by its champions, coveted
            if (live) Wars.SlaveGrudge(sim, civ);
        }
        if (live) Wars.CaptivesDay(sim);
        Version++;
    }

    /// <summary>A new site, when it is due: room for more (<see cref="Balance.CivMaxSites"/>), long enough since the last
    /// (the keener to expand, the sooner), enough folk across its sites, and a site risen to <see cref="Balance.CivFoundRank"/>.</summary>
    private void Expand(ColonySim sim, Civilization civ, bool live)
    {
        int level = civ.Level;
        if (civ.Gone || civ.SiteList.Count >= Balance.CivMaxSites[level] || !civ.Rules.FoundsSites(civ)) return;
        if (Day - civ.LastFounded < Balance.CivFoundDays[level] * (1.5f - civ.Expansion)) return;
        if (civ.FolkCount(sim) < Balance.CivFolkPerSite * civ.SiteList.Count * (1.3f - 0.6f * civ.Expansion)) return;
        if (civ.SiteList.Max(s => s.Rank(sim)) < Balance.CivFoundRank) return;
        civ.LastFounded = Day; // tried today: whether or not a spot is found, it waits before looking again
        if (civ.Rules.PlaceDaughter(sim, this, civ) is not { } at) return;
        var site = civ.Rules.Found(sim, this, civ, at);
        if (live) sim.Announce(Lore.Voice.Say(sim, "civ_founded", -1, site.Id, ("civ", civ.Name), ("race", Industry.Catalog.Race(civ.Race).Colonists.ToLowerInvariant()),
            ("site", site.Name), ("x", $"{at.X}"), ("y", $"{at.Y}")));
    }

    /// <summary>Opinions move: friction where another's culture holds one of its hearts, slowly forgiven when it doesn't.</summary>
    private void Drift(ColonySim sim, Civilization civ)
    {
        for (int f = 0; f < sim.Factions.Count; f++)
        {
            if (f == civ.Faction) continue;
            bool pressed = false;
            foreach (var s in civ.SiteList)
                if (!s.Outpost && Agents.Folk.CultureOwner(sim, s.Center) == f) { pressed = true; break; }
            if (pressed && (civ.Pacts(f) & CivPact.Borders) == 0) civ.Grudge[f] = Math.Max(-60, civ.Grudge[f] - 2); // a border pact accepts the other's culture
            else if (civ.Grudge[f] < 0 && Day % 5 == 0) civ.Grudge[f]++;
        }
    }

    // ---- Snapshot and hash ----------------------------------------------------------------------------------------------

    internal void SnapSave(BinaryWriter w)
    {
        Settings.Write(w);
        w.Write(Day); w.Write(_nextSite); w.Write(Version);
        w.Write(_civs.Count);
        foreach (var c in _civs)
        {
            w.Write(c.Id); w.Write(c.Faction); w.Write(c.Race); w.Write(c.Name); w.Write(c.Seed);
            w.Write(c.Expansion); w.Write(c.Pride); w.Write(c.Openness); w.Write(c.Density); w.Write(c.Straightness); w.Write(c.Spread);
            w.Write(c.LastFounded); w.Write(c.Founded); w.Write(c.Warmth); w.Write(c.Level); w.Write(c.Presses);
            Net.SnapIO.WriteInts(w, c.Grudge);
            w.Write(Peoples.KeyOf(c.People)); // (version 45: a key adding a race doesn't shift; before, the index)
            Net.SnapIO.WriteInts(w, c.Regard); Net.SnapIO.WriteInts(w, c.PactList.Select(p => (int)p).ToArray()); Net.SnapIO.WriteInts(w, c.EnvoyDay);
            w.Write((byte)c.Style);
            w.Write(c.SiteList.Count);
            foreach (var s in c.SiteList)
            {
                w.Write(s.Id); w.Write(s.Name); Net.SnapIO.Write(w, s.Center); w.Write(s.FoundedDay);
                w.Write(s.Labour); w.Write(s.Industry); w.Write(s.Density); w.Write(s.Straightness); w.Write(s.Spread);
                w.Write(s.Walled); w.Write(s.Plaza); w.Write(s.Floor); w.Write(s.Road); w.Write(s.Wall); w.Write(s.Steps);
                w.Write(s.Stuck ?? ""); w.Write(s.StuckDay);
                Net.SnapIO.WriteInts(w, s.RoomIds.ToArray());
                w.Write(s.RoadCells.Count);
                for (int i = 0; i < s.RoadCells.Count; i++) { Net.SnapIO.Write(w, s.RoadCells[i]); w.Write(s.RoadDirs[i]); w.Write(s.RoadParent[i]); w.Write(s.RoadPaved[i]); }
                w.Write(s.PavedCells.Count);
                foreach (var p in s.PavedCells) Net.SnapIO.Write(w, p);
                w.Write(s.Plots.Count);
                foreach (var p in s.Plots) { w.Write(p.X0); w.Write(p.Y0); w.Write(p.X1); w.Write(p.Y1); }
                w.Write(s.WorkList.Count);
                foreach (var k in s.WorkList) { w.Write((byte)k.Kind); w.Write(k.X0); w.Write(k.Y0); w.Write(k.X1); w.Write(k.Y1); w.Write(k.What); }
                w.Write(s.GoodsList.Count);
                foreach (var g in s.GoodsList) { Net.SnapIO.Write(w, g.Cell); w.Write(g.Type); w.Write(g.Fill); }
                Net.SnapIO.WriteInts(w, s.ChampionIds.ToArray());
                w.Write(s.Roof);
                var stocked = s.Stock is { } st ? Enumerable.Range(0, st.Length).Where(k => st[k] > 0).ToList() : [];
                w.Write(stocked.Count);
                foreach (int k in stocked) { w.Write((ushort)k); w.Write(s.Stock![k]); }
                Net.SnapIO.WriteInts(w, s.LevyIds.ToArray());
                w.Write(s.LevyLastFoe); w.Write(s.SiegeBy); w.Write(s.SiegeHold); w.Write(s.SackedDay);
                w.Write(s.TakenFrom);
                w.Write(s.EmptyDays);
                w.Write(s.Upper); w.Write(s.Accent); w.Write(s.AccentRoof); // version 40
                w.Write(s.LinkedTo); w.Write(s.LinkTried); w.Write(s.Tunnel);
                w.Write(s.LinkCells.Count);
                foreach (var p in s.LinkCells) Net.SnapIO.Write(w, p);
            }
        }
        Caravans.SnapSave(w);
        Diplomacy.SnapSave(w);
        Wars.SnapSave(w);
        w.Write(_ruins.Count); // version 35
        foreach (var ru in _ruins)
        {
            w.Write(ru.Id); w.Write(ru.Name); w.Write(ru.Civ); Net.SnapIO.Write(w, ru.Center); w.Write(ru.Day); w.Write(ru.RazedBy);
            w.Write(ru.Plots.Count);
            foreach (var p in ru.Plots) { w.Write(p.X0); w.Write(p.Y0); w.Write(p.X1); w.Write(p.Y1); }
        }
    }

    internal void SnapLoad(BinaryReader r, ColonySim sim)
    {
        Settings = CivSettings.Read(r);
        Day = r.ReadInt32(); _nextSite = r.ReadInt32(); Version = r.ReadInt32();
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            var c = new Civilization
            {
                Id = r.ReadInt32(), Faction = r.ReadInt32(), Race = r.ReadInt32(), Name = r.ReadString(), Seed = r.ReadInt32(),
                Expansion = r.ReadSingle(), Pride = r.ReadSingle(), Openness = r.ReadSingle(), Density = r.ReadSingle(), Straightness = r.ReadSingle(), Spread = r.ReadSingle(),
            };
            c.LastFounded = r.ReadInt32(); c.Founded = r.ReadInt32(); c.Warmth = r.ReadInt32(); c.Level = r.ReadInt32(); c.Presses = r.ReadBoolean();
            c.Grudge = Net.SnapIO.ReadInts(r);
            c.PeopleIndex = Net.SnapIO.Before(29) ? c.Race : Net.SnapIO.Before(45) ? Peoples.ByOldIndex(r.ReadInt32()).Index : Peoples.ByKey(r.ReadInt32()).Index;
            if (!Net.SnapIO.Before(30))
            {
                c.Regard = Net.SnapIO.ReadInts(r);
                c.PactList = Net.SnapIO.ReadInts(r).Select(p => (CivPact)p).ToArray();
                c.EnvoyDay = Net.SnapIO.ReadInts(r);
            }
            if (!Net.SnapIO.Before(46)) c.Style = (CivStyle)r.ReadByte();
            int ns = r.ReadInt32();
            for (int k = 0; k < ns; k++)
            {
                var s = new CivSite { Id = r.ReadInt32(), Civ = c.Id, Name = r.ReadString(), Center = Net.SnapIO.ReadPos(r), FoundedDay = r.ReadInt32() };
                s.Labour = r.ReadSingle(); s.Industry = r.ReadSingle(); s.Density = r.ReadSingle(); s.Straightness = r.ReadSingle(); s.Spread = r.ReadSingle();
                s.Walled = r.ReadBoolean(); s.Plaza = r.ReadBoolean(); s.Floor = r.ReadInt32(); s.Road = r.ReadInt32(); s.Wall = r.ReadInt32(); s.Steps = r.ReadInt32();
                string stuck = r.ReadString();
                s.Stuck = stuck.Length > 0 ? stuck : null;
                s.StuckDay = r.ReadInt32();
                s.RoomIds.AddRange(Net.SnapIO.ReadInts(r));
                int nr = r.ReadInt32();
                for (int q = 0; q < nr; q++)
                {
                    s.RoadCells.Add(Net.SnapIO.ReadPos(r)); s.RoadDirs.Add(r.ReadByte());
                    bool old = Net.SnapIO.Before(30); // roads from before the plan were all paved as laid
                    s.RoadParent.Add(old ? -1 : r.ReadInt32());
                    s.RoadPaved.Add(old || r.ReadBoolean());
                    if (old) s.PavedCells.Add(s.RoadCells[q]);
                }
                if (!Net.SnapIO.Before(30))
                {
                    int npv = r.ReadInt32();
                    for (int q = 0; q < npv; q++) s.PavedCells.Add(Net.SnapIO.ReadPos(r));
                }
                int np = r.ReadInt32();
                for (int q = 0; q < np; q++) s.Plots.Add((r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32()));
                if (!Net.SnapIO.Before(28))
                {
                    int nw = r.ReadInt32();
                    for (int q = 0; q < nw; q++) s.WorkList.Add(new CivWork((CivWorkKind)r.ReadByte(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32()));
                    int ng = r.ReadInt32();
                    for (int q = 0; q < ng; q++) s.GoodsList.Add(new CivGoods(Net.SnapIO.ReadPos(r), r.ReadUInt16(), r.ReadByte()));
                    if (!Net.SnapIO.Before(29))
                    {
                        s.ChampionIds.AddRange(Net.SnapIO.ReadInts(r));
                        s.Roof = r.ReadInt32();
                        int nk = r.ReadInt32();
                        if (nk > 0) s.Stock = new int[Items.ItemInfo.TypeCount];
                        for (int q = 0; q < nk; q++) { int item = r.ReadUInt16(); int units = r.ReadInt32(); if (item < s.Stock!.Length) s.Stock[item] = units; }
                    }
                    if (!Net.SnapIO.Before(33))
                    {
                        s.LevyIds.AddRange(Net.SnapIO.ReadInts(r));
                        s.LevyLastFoe = r.ReadInt64(); s.SiegeBy = r.ReadInt32(); s.SiegeHold = r.ReadInt64(); s.SackedDay = r.ReadInt32();
                        if (!Net.SnapIO.Before(34)) s.TakenFrom = r.ReadInt32();
                        if (!Net.SnapIO.Before(35)) s.EmptyDays = r.ReadInt32();
                    }
                }
                s.Upper = s.Wall; s.Accent = s.Wall; s.AccentRoof = s.Roof;
                if (!Net.SnapIO.Before(40))
                {
                    s.Upper = r.ReadInt32(); s.Accent = r.ReadInt32(); s.AccentRoof = r.ReadInt32();
                    s.LinkedTo = r.ReadInt32(); s.LinkTried = r.ReadInt32(); s.Tunnel = r.ReadBoolean();
                    int nl = r.ReadInt32();
                    for (int q = 0; q < nl; q++) s.LinkCells.Add(Net.SnapIO.ReadPos(r));
                }
                c.SiteList.Add(s);
                foreach (var p in s.Plots)
                    for (int y = p.Y0; y <= p.Y1; y++)
                    for (int x = p.X0; x <= p.X1; x++) _plots.Add(Key(x, y));
                foreach (var rc in s.RoadCells) _roads.Add(Key(rc.X, rc.Y));
                if (!s.Tunnel) foreach (var lc in s.LinkCells) _roads.Add(Key(lc.X, lc.Y));
            }
            _civs.Add(c);
            var f = sim.Factions[c.Faction];
            f.Civ = c.Id;
            f.Folk.Managed = c;
        }
        if (!Net.SnapIO.Before(29)) Caravans.SnapLoad(r);
        if (!Net.SnapIO.Before(30)) Diplomacy.SnapLoad(r);
        if (!Net.SnapIO.Before(32)) Wars.SnapLoad(r);
        _ruins.Clear();
        if (Net.SnapIO.Before(35)) return;
        int nru = r.ReadInt32();
        for (int i = 0; i < nru; i++)
        {
            var ru = new CivRuin { Id = r.ReadInt32(), Name = r.ReadString(), Civ = r.ReadInt32(), Center = Net.SnapIO.ReadPos(r), Day = r.ReadInt32(), RazedBy = r.ReadInt32() };
            int np = r.ReadInt32();
            for (int q = 0; q < np; q++) ru.Plots.Add((r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32()));
            _ruins.Add(ru);
        }
    }

    /// <summary>What the state hash takes of them.</summary>
    internal IEnumerable<long[]> HashParts()
    {
        yield return [Day, _nextSite, _civs.Count, .. Caravans.HashParts(), .. Diplomacy.HashParts(), .. Wars.HashParts(), _ruins.Count, _ruins.Sum(ru => ru.Id * 31L + ru.Day + ru.RazedBy * 7L)];
        foreach (var c in _civs)
        {
            yield return [c.Id, c.Faction, c.Race, c.LastFounded, c.Founded, c.Warmth, c.Grudge.Sum(), c.SiteList.Count, c.Regard.Sum(), c.PactList.Select((p, i) => (long)p * (i + 1)).Sum(), c.EnvoyDay.Sum()];
            foreach (var s in c.SiteList)
                yield return [s.Id, s.Center.X, s.Center.Y, (long)(s.Labour * 1000), (long)(s.Industry * 1000), s.Steps, s.RoomIds.Count, s.RoadCells.Count, s.PavedCells.Count, s.Plots.Count, s.WorkList.Count, s.GoodsList.Count, s.GoodsList.Sum(g => (long)g.Type * 31 + g.Fill), s.ChampionIds.Sum(), s.Stock?.Sum() ?? 0, s.LevyIds.Sum(), s.LevyLastFoe, s.SiegeBy * 7919L + s.SiegeHold, s.SackedDay, s.TakenFrom, s.EmptyDays, s.Upper * 31L + s.Accent * 7L + s.AccentRoof, s.LinkedTo, s.LinkCells.Count];
        }
    }
}
