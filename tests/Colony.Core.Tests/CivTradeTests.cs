using Colony.Core.Civs;
using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Items;
using Colony.Core.Net;
using Colony.Core.Trade;
using Colony.Core.World;
using Xunit.Abstractions;

namespace Colony.Core.Tests;

/// <summary>The world's other peoples, layer 3: wild folk, champions, roofs, and trade with their sites by caravan.</summary>
public class CivTradeTests(ITestOutputHelper output)
{
    private static GameSettings World(int seed, CivSettings civs, int size = 256) =>
        new(Seed: seed, Width: size, Depth: size, Height: 96, Colonists: 3, Colonies: 1) { Civs = civs };

    private static readonly Lazy<(GameSettings Settings, ColonySim Sim)> Mixed = new(() =>
    {
        var s = World(21, new CivSettings(2, CivDifficulty.Normal, CivHistory.Established, Wild: 4), size: 384);
        return (s, s.Create());
    });

    [Fact]
    public void Settings_CarryWildFolk_AndOldRecordsStillRead()
    {
        var s = new CivSettings(3, CivDifficulty.Hard, CivHistory.Young, Wild: 5);
        var ms = new MemoryStream();
        s.Write(new BinaryWriter(ms));
        Assert.Equal(s, CivSettings.Read(new BinaryReader(new MemoryStream(ms.ToArray()))));
        // A record from before wild folk: three bytes, the count's top bit clear.
        var old = CivSettings.Read(new BinaryReader(new MemoryStream([2, (byte)CivDifficulty.Easy, (byte)CivHistory.Ancient])));
        Assert.Equal(new CivSettings(2, CivDifficulty.Easy, CivHistory.Ancient), old);
        Assert.Contains("wild", s.Describe());
    }

    [Fact]
    public void WildFolk_LiveInLoneSites_WithNoChampions_RisingNoHigherThanTheirPeoplesCap()
    {
        var sim = Mixed.Value.Sim;
        var wild = sim.Civs.All.Where(c => c.Wild).ToList();
        var civs = sim.Civs.All.Where(c => !c.Wild).ToList();
        Assert.NotEmpty(wild);
        Assert.NotEmpty(civs);
        Assert.Equal(4, wild.Sum(c => c.Sites.Count));
        foreach (var c in wild)
        {
            output.WriteLine($"{c.Name}: {string.Join(", ", c.Sites.Select(s => $"{s.Name} rank {s.Rank(sim)} folk {s.Folk(sim)}"))}");
            Assert.False(c.Rules.FoundsSites(c));
            Assert.All(c.Sites, s => Assert.InRange(s.Rank(sim), 0, c.People.MaxRank));
            Assert.All(c.Sites, s => Assert.Empty(s.Champions));
            Assert.DoesNotContain(sim.Colonists, col => col.Faction == c.Faction);
            // Rough workshops only: the lowest trades their people know.
            foreach (var s in c.Sites)
                foreach (var w in s.Works.Where(w => w.Kind == CivWorkKind.Workshop))
                    Assert.True(c.People.Trades[Catalog.Workshops.ToList().IndexOf(sim.Rooms.ById(w.What)!.Type)] > 0);
        }
        // Many more days: still lone sites, still capped.
        int sites = wild.Sum(c => c.Sites.Count);
        for (int d = 0; d < 60; d++) sim.Civs.RunDay(sim, live: false);
        Assert.Equal(sites, wild.Sum(c => c.Sites.Count));
        Assert.All(wild.SelectMany(c => c.Sites), s => Assert.True(s.Rank(sim) <= 2));
    }

    [Fact]
    public void Civilizations_AreLedByChampions_WhoWalkTheirRounds()
    {
        var settings = World(22, new CivSettings(2, CivDifficulty.Normal, CivHistory.Young));
        var sim = settings.Create();
        foreach (var civ in sim.Civs.All)
            foreach (var site in civ.Sites)
            {
                Assert.NotEmpty(site.Champions);
                foreach (int id in site.Champions)
                {
                    var c = CivRules.ChampionOf(sim, id)!;
                    Assert.Equal(civ.Faction, c.Faction);
                    Assert.True(c.NoNeeds && c.Drafted);
                }
            }
        var champion = CivRules.ChampionOf(sim, sim.Civs.All[0].Sites[0].Champions[0])!;
        var start = champion.Position;
        for (int i = 0; i < Balance.CivChampionRound * 3; i++) sim.Step();
        Assert.NotEqual(start, champion.Position); // off on its rounds
        Assert.False(champion.Dead);
    }

    [Fact]
    public void Workshops_AreRoofed_CulturalSitesWalledAndStoreyed_AndDwarvesDelveUnderThem()
    {
        var sim = Mixed.Value.Sim;
        int roofed = 0, monuments = 0, delved = 0, delvers = 0, towers = 0, courts = 0, shaped = 0, undercrofts = 0, hallsDelving = 0;
        foreach (var civ in sim.Civs.All)
            foreach (var site in civ.Sites)
            {
                foreach (var w in site.Works.Where(w => w.Kind == CivWorkKind.Workshop))
                {
                    // Walled, and roofed at its top (one storey or two) in one of its people's roofs.
                    var room = sim.Rooms.ById(w.What)!;
                    foreach (var c in room.Cells)
                    {
                        int roof = Enumerable.Range(0, 3).Select(dz => sim.World.RoofAt(c.Offset(0, 0, dz))).FirstOrDefault(r => r != 0);
                        Assert.Contains(roof, civ.People.RoofMaterials);
                    }
                    roofed++;
                }
                // A delving people's halls are dug a level down too: an undercroft joined by a stair, in the same hall.
                if (civ.People.Delve > 0)
                    foreach (var hall in site.Halls(sim))
                    {
                        hallsDelving++;
                        if (hall.Cells.Select(c => c.Z).Distinct().Count() > 1) undercrofts++;
                    }
                // Every cultural site, gardens too, is walled round its ground floor and stands two storeys or more by its
                // plan: every column roofed at its top (none below), its courts open to the sky, towers over its body; a
                // delving people's has halls dug under it, joined by a stair.
                var rules = CivRules.For(civ.People);
                foreach (var m in site.Monuments(sim))
                {
                    monuments++;
                    int ground = m.Cells.Min(c => c.Z), storeys = rules.StoreysWanted(civ, m);
                    Assert.True(storeys >= 2);
                    Assert.True(m.Cells.Max(c => c.Z) - ground <= 2, $"{m.Name}: a floor on the ground, not down in its halls");
                    Assert.True(rules.Storeyed(sim, civ, site, m), $"{m.Name} at {m.Cells.First()} stands short: {rules.Shortfall(sim, civ, site, m)}; rank {m.MonumentRank}, {m.Cells.Count} cells");
                    var floor = m.Cells.Where(c => c.Z == ground).ToList();
                    foreach (var c in m.Cells)
                        foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                            if (!m.CellSet.Contains(c.Offset(dx, dy, 0))) Assert.NotEqual(0, sim.World.EdgeBetween(c, c.Offset(dx, dy, 0)));
                    Assert.Contains(m.Cells, c => sim.World.Get(c.Offset(0, 0, 1)) == TileType.Deck);
                    Assert.Contains(floor, c => sim.World.Get(c.Offset(0, 0, 1)) is TileType.UpDownStair or TileType.DownStair);
                    var profile = rules.Profile(sim, civ, site, m, out var plan, out _);
                    if (plan is { Form: not PlanForm.Block }) shaped++;
                    int body = m.Cells.Max(c => c.Z) + storeys - 1;
                    foreach (var col in profile)
                    {
                        if (col.Cell.Open)
                        {
                            courts++;
                            Assert.NotEqual(TileType.Deck, sim.World.Get(new TilePos(col.X, col.Y, col.Floor + 1)));
                            continue;
                        }
                        if (col.Top > body) towers++;
                        for (int z = col.Floor; z <= col.Top; z++)
                        {
                            int roof = sim.World.RoofAt(new TilePos(col.X, col.Y, z));
                            if (z < col.Top) Assert.Equal(0, roof);
                            else if (!TileInfo.IsSolid(sim.World.Get(new TilePos(col.X, col.Y, z))))
                                Assert.True(roof == site.Roof || roof == site.AccentRoof, $"{m.Name} at {col.X},{col.Y},{z}: roof {roof}");
                        }
                    }
                    if (rules.DelveWanted(civ, m) == 0)
                    {
                        Assert.DoesNotContain(floor, c => TileInfo.IsStair(sim.World.Get(c.Offset(0, 0, -1))));
                        continue;
                    }
                    delvers++;
                    if (floor.Any(c => sim.World.Get(c.Offset(0, 0, -2)) is TileType.UpStair or TileType.UpDownStair))
                    {
                        // Under its ground floor, or (where it grew onto ground a step lower after its halls were dug)
                        // under the column's own floor.
                        var columns = m.Cells.GroupBy(c => (c.X, c.Y)).Select(g => g.Min(c => c.Z) is var own ? (g.Key.X, g.Key.Y, own) : default).ToList();
                        bool Dug(TilePos c) => sim.World.Get(c) == TileType.Air && sim.World.FloorAt(c) != 0;
                        Assert.True(columns.Count(c => Dug(new TilePos(c.X, c.Y, ground - 2)) || Dug(new TilePos(c.X, c.Y, c.own - 2))) > columns.Count / 2, $"{m.Name}: a hall under most of it");
                        delved++;
                    }
                }
            }
        output.WriteLine($"{monuments} monuments ({shaped} shaped), {towers} tower columns, {courts} court columns, {undercrofts}/{hallsDelving} delving halls with undercrofts");
        Assert.True(roofed > 0);
        Assert.True(monuments > 0);
        Assert.True(shaped > 0, "a monument grown into its kind's form");
        Assert.True(towers > 0, "towers over some body");
        Assert.True(delvers > 0, "a dwarven people's site in the world");
        Assert.True(delved * 2 >= delvers, $"most dwarven sites delve ({delved} of {delvers})");
        Assert.True(undercrofts * 2 >= hallsDelving, $"most delving halls have undercrofts ({undercrofts} of {hallsDelving})");
        // Roofs in each people's own materials (wild folk: thatch).
        foreach (var civ in sim.Civs.All)
            Assert.All(civ.Sites, s => Assert.Contains(s.Roof, civ.People.RoofMaterials));
    }

    [Fact]
    public void ASitesPeople_JoinItsSites_DwarvesByTunnel_UnderTheRock_OthersByHighway_OverTheLand()
    {
        var sim = Mixed.Value.Sim;
        int tunnels = 0, highways = 0;
        foreach (var civ in sim.Civs.All)
            foreach (var site in civ.Sites)
            {
                output.WriteLine($"{civ.Name} {site.Name}: linked to {site.LinkedTo}, {(site.Tunnel ? "tunnel" : "highway")} of {site.Link.Count} cells");
                if (site.LinkedTo < 0) continue;
                Assert.False(civ.Wild);
                Assert.Contains(civ.Sites, o => o.Id == site.LinkedTo && o.Id < site.Id);
                Assert.Equal(civ.People.Delve > 0, site.Tunnel);
                foreach (var c in site.Link)
                    if (site.Tunnel)
                    {
                        // Dug and floored (or a stair down to it), sealed under the rock.
                        var t = sim.World.Get(c);
                        Assert.True(t == TileType.Air && sim.World.FloorAt(c) != 0 || TileInfo.IsStair(t), $"tunnel cell {c}: {t}");
                        Assert.True(sim.World.SurfaceLevel(c.X, c.Y) > c.Z, $"tunnel cell {c} open to the sky");
                    }
                    else Assert.True(Navigation.Movement.IsStandable(sim.World, c) && sim.World.FloorAt(c) != 0, $"highway cell {c}");
                if (site.Tunnel) tunnels++;
                else highways++;
            }
        output.WriteLine($"{tunnels} tunnels, {highways} highways");
        Assert.True(tunnels + highways > 0, "some people's sites joined");
    }

    // ---- Trade ----------------------------------------------------------------------------------------------------

    /// <summary>A world with a site to trade with, the player's depot zoned and goods dropped at its landing.</summary>
    private static (ColonySim Sim, Civilization Civ, CivSite Site, TilePos Depot) Market(int seed = 23)
    {
        var settings = World(seed, new CivSettings(2, CivDifficulty.Normal, CivHistory.Young));
        var sim = settings.Create();
        var civ = sim.Civs.All.First(c => c.Stance(sim, 0) != CivStance.Hostile);
        var site = civ.Sites[0];
        var landing = sim.Factions[0].Landing!.Value;
        int zoned = 0;
        TilePos depot = landing;
        for (int r = 2; r < 12 && zoned == 0; r++)
        {
            var at = landing.Offset(r, r, 0);
            int z = sim.World.SurfaceLevel(at.X, at.Y);
            zoned = sim.Stockpiles.AddFloorBox(new TilePos(at.X, at.Y, z), new TilePos(at.X + 1, at.Y + 1, z), 0, depot: true);
            depot = new TilePos(at.X, at.Y, z + 1);
        }
        Assert.True(zoned > 0);
        sim.Items.Drop(landing, ItemType.Plank, 120);
        return (sim, civ, site, depot);
    }

    [Fact]
    public void ASite_SellsWaresByItsAdvancement_AndPaysMostForWhatItLacks()
    {
        var sim = Mixed.Value.Sim;
        foreach (var civ in sim.Civs.All)
            foreach (var site in civ.Sites)
            {
                var wares = CivTrade.Wares(sim, civ, site);
                Assert.NotEmpty(wares);
                Assert.All(wares, t => Assert.True(t.Def.Tier <= site.Rank(sim) + 1));
                Assert.All(wares, t => Assert.True(CivTrade.InStock(site, t) > 0, $"{site.Name} has no {t.Id}"));
                // It sells dearer than it buys back what it makes.
                foreach (var t in wares) Assert.True(CivTrade.Ask(sim, civ, t, 0) > CivTrade.Bid(sim, civ, site, t, 0));
            }
        // A finer good is worth more.
        Assert.True(CivTrade.Value(Catalog.Item("bread")) > CivTrade.Value(Catalog.Item("grain")));
        // Wild sites sell only the plainest goods; the highest civilization's best goes further.
        int wildTop = sim.Civs.All.Where(c => c.Wild).SelectMany(c => c.Sites.SelectMany(s => CivTrade.Wares(sim, c, s))).Max(t => t.Def.Tier);
        Assert.True(wildTop <= 3);
    }

    [Fact]
    public void AFairOffer_IsAccepted_AndItsCaravanTradesAtTheDepot()
    {
        var (sim, civ, site, depot) = Market();
        var ware = CivTrade.Wares(sim, civ, site).OrderBy(t => t.Index).First(t => CivTrade.InStock(site, t) >= 4);
        int want = 4;
        float price = want * CivTrade.Ask(sim, civ, ware, 0);
        int planks = (int)MathF.Ceiling(price / CivTrade.Bid(sim, civ, site, ItemType.Plank, 0)) + 1;
        output.WriteLine($"{site.Name}: {want} {ware.Id} for {planks} planks");
        string said = sim.Commands.Execute(new OfferToSite(site.Id, new TradeTerms([new TradeTerm(0, "planks", planks), new TradeTerm(civ.Faction, ware.Id, want)])));
        output.WriteLine(said);
        var deal = Assert.Single(sim.Trades.All);
        Assert.Equal(TradeState.Accepted, deal.State);
        var caravan = Assert.Single(sim.Civs.Caravans.All);
        Assert.Equal(CaravanLeg.Coming, caravan.Leg);
        // Nobody of ours carries anything: the caravan comes for it.
        Assert.Empty(sim.Trades.Owed(0));
        int before = sim.Items.Totals()[ware.Index];
        int warmth = civ.Opinion(sim, 0);
        while (sim.Tick < caravan.Until + 10) sim.Step();
        Assert.Equal(TradeState.Done, deal.State);
        Assert.Equal(before + want, sim.Items.Totals()[ware.Index]);
        Assert.Equal(120 + ColonySim.StartingPlanks - planks, sim.Items.Totals()[ItemType.Plank.Index]); // (the founders bring planks too)
        Assert.Equal(CaravanLeg.Going, caravan.Leg);
        Assert.True(civ.Opinion(sim, 0) > warmth);
        Assert.Contains(sim.Events, e => e.Faction == 0 && e.Text.Contains("caravan"));
    }

    [Fact]
    public void ADearOffer_IsCountered_ThenRefusedOutright_AndHostilePeoplesWontTrade()
    {
        var (sim, civ, site, _) = Market(24);
        // Its dearest ware: ten of them for six planks is too little whoever sells (kelp from the kaijin might not be).
        var ware = CivTrade.Wares(sim, civ, site).Where(t => CivTrade.InStock(site, t) >= 10)
            .OrderByDescending(t => CivTrade.Ask(sim, civ, t, 0)).ThenBy(t => t.Index).First();
        // Ten of its goods for one plank: it counters with as few as one plank buys (maybe none).
        string said = sim.Commands.Execute(new OfferToSite(site.Id, new TradeTerms([new TradeTerm(0, "planks", 6), new TradeTerm(civ.Faction, ware.Id, 10)])));
        output.WriteLine(said);
        var deal = Assert.Single(sim.Trades.All);
        if (deal.State == TradeState.Offered)
        {
            Assert.Equal(0, deal.Turn); // our move
            int offered = deal.From(civ.Faction).Sum(l => l.Count);
            Assert.InRange(offered, 1, 9);
            Assert.True(CivTrade.Worth(sim, civ, site, deal.Lines, 0) >= -0.01f);
            Assert.StartsWith("Trade agreed", sim.Commands.Execute(new AcceptTrade(deal.Id)));
            Assert.Single(sim.Civs.Caravans.All);
        }
        else Assert.Equal(TradeState.Declined, deal.State);
        // Asking for something for nothing: declined.
        string no = sim.Commands.Execute(new OfferToSite(site.Id, new TradeTerms([new TradeTerm(civ.Faction, ware.Id, 5)])));
        Assert.Contains("declines", no);
        // Offering what you don't have: refused before it is made.
        Assert.StartsWith("You have only", sim.Commands.Execute(new OfferToSite(site.Id, new TradeTerms([new TradeTerm(0, "iron_ingot", 3), new TradeTerm(civ.Faction, ware.Id, 1)]))));
        // A people that hates you won't trade at all.
        civ.Regard[0] = -60; civ.Warmth = -100;
        Assert.Contains("hostile", sim.Commands.Execute(new OfferToSite(site.Id, new TradeTerms([new TradeTerm(0, "planks", 50), new TradeTerm(civ.Faction, ware.Id, 1)]))));
    }

    [Fact]
    public void ACaravanOnTheRoad_SavesAndPlaysOnIdentically()
    {
        var settings = World(25, new CivSettings(2, CivDifficulty.Normal, CivHistory.Young, Wild: 2));
        var sim = settings.Create();
        var civ = sim.Civs.All.First(c => c.Stance(sim, 0) != CivStance.Hostile);
        var site = civ.Sites[0];
        var landing = sim.Factions[0].Landing!.Value;
        sim.Items.Drop(landing, ItemType.Plank, 60);
        // A gift: no depot needed for what we give; the caravan comes to take it.
        Assert.Contains("accepts", sim.Commands.Execute(new OfferToSite(site.Id, new TradeTerms([new TradeTerm(0, "planks", 20)]))));
        for (int i = 0; i < 50; i++) sim.Step();
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        Assert.Single(loaded.Civs.Caravans.All);
        Assert.Equal(site.Id, loaded.Trades.All.Single().Site);
        long until = sim.Civs.Caravans.All[0].Until;
        while (sim.Tick < until + 200) { sim.Step(); loaded.Step(); }
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        Assert.Equal(TradeState.Done, loaded.Trades.All.Single().State);
        Assert.Equal(40 + ColonySim.StartingPlanks, sim.Items.Totals()[ItemType.Plank.Index]); // (the founders bring planks too)
    }

    [Fact]
    public void ACivsBuildings_AreFurnishedByKind_OnEveryStorey_KeepingTheWayInAndStationsClear()
    {
        var sim = Mixed.Value.Sim;
        var roles = new Dictionary<string, HashSet<Agents.FixtureRole>>();
        int upper = 0, rooms = 0;
        foreach (var room in sim.Rooms.All.Where(r => sim.Civs.OfFaction(r.Faction) is not null && r.Type.Id is not ("hall" or "market")))
        {
            var layout = CivFurnishing.Arrange(room, sim.World, c => sim.Rooms.PartAt(c) != null, c => sim.Rooms.RoomAt(c) is { } r && r != room);
            Assert.Equal(layout, CivFurnishing.Arrange(room, sim.World, c => sim.Rooms.PartAt(c) != null, c => sim.Rooms.RoomAt(c) is { } r && r != room)); // the same picture every time
            rooms++;
            string kind = room.Type.Culture?.Id ?? "workshop";
            if (!roles.TryGetValue(kind, out var set)) roles[kind] = set = new();
            foreach (var p in layout)
            {
                set.Add(p.Role);
                Assert.True(sim.Rooms.RoomAt(p.Cell) is null || sim.Rooms.RoomAt(p.Cell) == room, $"{p.Role} in another room");
                Assert.True(Navigation.Movement.IsStandable(sim.World, p.Cell), $"{p.Role} in the air or rock");
                Assert.Null(sim.Rooms.PartAt(p.Cell));
                Assert.False(TileInfo.IsStair(sim.World.Get(p.Cell)), $"{p.Role} on a stair in {room.Name}");
                if (!room.Cells.Contains(p.Cell)) upper++;
            }
            // Floor pieces never stand two to a cell.
            var floor = layout.Where(p => p.Role is not (Agents.FixtureRole.WallLamp or Agents.FixtureRole.WallHanging or Agents.FixtureRole.Rug)).ToList();
            Assert.Equal(floor.Count, floor.Select(p => p.Cell).Distinct().Count());
        }
        output.WriteLine($"{rooms} rooms; {upper} pieces upstairs; " + string.Join("; ", roles.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => $"{k.Key}: {string.Join(" ", k.Value.OrderBy(r => r))}")));
        Assert.True(upper > 0, "no upper storey is furnished");
        Assert.Contains(Agents.FixtureRole.WallLamp, roles["workshop"]);
        if (roles.TryGetValue("temple", out var temple)) Assert.Contains(Agents.FixtureRole.Chair, temple);
        if (roles.TryGetValue("library", out var library)) Assert.Contains(Agents.FixtureRole.Shelf, library);
        if (roles.TryGetValue("meadhall", out var mead)) Assert.Contains(Agents.FixtureRole.Table, mead);
    }
}
