using Colony.Core.Agents;
using Colony.Core.Civs;
using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Net;
using Colony.Core.World;
using Xunit.Abstractions;

namespace Colony.Core.Tests;

/// <summary>Computer-run civilizations: their peoples' data, founding by habitat, growth by rules, pacing, saves, multiplayer.</summary>
public class CivilizationTests(ITestOutputHelper output)
{
    private static GameSettings World(int seed, CivSettings civs, int size = 384) =>
        new(Seed: seed, Width: size, Depth: size, Height: 96, Colonists: 3, Colonies: 1) { Civs = civs };

    /// <summary>One established world, shared by the tests that only look at it.</summary>
    private static readonly Lazy<ColonySim> Established = new(() => World(11, new CivSettings(3, CivDifficulty.Normal, CivHistory.Established)).Create());

    private static float Dist(TilePos a, TilePos b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    private void Describe(ColonySim sim)
    {
        output.WriteLine(sim.StartupReport);
        foreach (var civ in sim.Civs.All)
        {
            output.WriteLine($"{civ.Name} ({civ.People.Race}): folk {civ.FolkCount(sim)}");
            foreach (var s in civ.Sites)
                output.WriteLine($"  {s.Name} day {s.FoundedDay}: rank {s.Rank(sim)}, {s.Halls(sim).Count} halls, {s.Monuments(sim).Count} monuments, folk {s.Folk(sim)}/{s.Capacity(sim)}, industry {s.Industry:0}, {s.RoadCells.Count} road cells");
        }
    }

    [Fact]
    public void EveryRace_HasAPeople_WithRulesItRunsOn_AndLeaningsInRange()
    {
        // Every race a civilization (index = race), and wild folk after them.
        for (int r = 0; r < Catalog.Races.Count; r++) { Assert.Equal(r, Peoples.Of(r).Index); Assert.Equal(r, Peoples.Of(r).Race); Assert.False(Peoples.Of(r).Wild); }
        Assert.All(Peoples.All.Skip(Catalog.Races.Count), p => Assert.True(p.Wild));
        Assert.All(Peoples.All, p => Assert.Same(p, Peoples.ByIndex(p.Index)));
        foreach (var p in Peoples.All)
        {
            Assert.True(CivRules.Known(p.Behaviour));
            Assert.NotNull(CivRules.For(p));
            Assert.Contains(p.Culture, w => w > 0);
            Assert.Equal(Catalog.Races.Count, p.Attitudes.Length);
            Assert.InRange(p.Density.Lo, 0f, p.Density.Hi);
            Assert.NotEmpty(p.Roads);
            Assert.False(string.IsNullOrWhiteSpace(p.CivName(1)));
            Assert.False(string.IsNullOrWhiteSpace(p.SiteName(1, 2)));
        }
        // The two peoples differ in where they like to live: dwarves the heights, aliens the flats and the shore.
        Assert.True(Peoples.Of(0).Height > Peoples.Of(1).Height);
        Assert.True(Peoples.Of(1).Flat > Peoples.Of(0).Flat);
    }

    [Fact]
    public void Settings_RoundTrip_AndOldRecordsHaveNoCivilizations()
    {
        var settings = World(5, new CivSettings(4, CivDifficulty.Hard, CivHistory.Ancient));
        var ms = new MemoryStream();
        settings.Write(new BinaryWriter(ms));
        var back = GameSettings.Read(new BinaryReader(new MemoryStream(ms.ToArray())));
        Assert.Equal(settings, back);
        Assert.Equal(settings.Civs, back.Civs);
        // A record from before civilizations (no civ bytes) reads as none.
        var old = new MemoryStream();
        var w = new BinaryWriter(old);
        w.Write(5); w.Write(64); w.Write(64); w.Write(32); w.Write(3); w.Write(1);
        Procedural.WorldShape.Default.Write(w);
        Assert.False(GameSettings.Read(new BinaryReader(new MemoryStream(old.ToArray())), withCivs: false).Civs.Any);
    }

    [Fact]
    public void Civilizations_AreFactionsNobodyPlays_FoundedApartFromTheColonyAndEachOther()
    {
        var sim = Established.Value;
        Describe(sim);
        Assert.Equal(3, sim.Civs.All.Count);
        var player = sim.Factions[0];
        Assert.False(player.IsCiv);
        float scale = CivRules.GapScale(sim);
        foreach (var civ in sim.Civs.All)
        {
            var f = sim.Factions[civ.Faction];
            Assert.True(f.IsCiv);
            Assert.Equal(civ.Id, f.Civ);
            Assert.Equal(civ.Race, f.Race);
            Assert.True(f.RaceChosen);
            // Led by champions: a few colonists of its own, with no needs, on guard; its folk are counts.
            var champions = sim.Colonists.Where(c => c.Faction == civ.Faction).ToList();
            Assert.Equal(civ.Sites.Sum(s => s.Champions.Count), champions.Count);
            Assert.All(champions, c => { Assert.True(c.NoNeeds); Assert.True(c.Drafted); });
            foreach (var s in civ.Sites)
            {
                Assert.True(Dist(s.Center, player.Landing!.Value) >= Balance.CivColonyGap * scale - 1, $"{s.Name} sits {Dist(s.Center, player.Landing!.Value):0} from the colony");
                foreach (var other in sim.Civs.All)
                    foreach (var o in other.Sites)
                        if (o != s) Assert.True(Dist(s.Center, o.Center) >= Balance.CivSiteGap * scale - 1, $"{s.Name} and {o.Name} too close");
            }
        }
    }

    [Fact]
    public void History_GrowsEachSite_RoundAMonument_WithHallsRoadsAndFolk()
    {
        var sim = Established.Value;
        foreach (var civ in sim.Civs.All)
        {
            var capital = civ.Sites[0];
            var heart = capital.Heart(sim);
            Assert.NotNull(heart);
            Assert.True(heart!.Type.IsCulture);
            Assert.Equal(civ.Faction, heart.Faction);
            var folkSite = sim.Factions[civ.Faction].Folk.SiteOf(heart)!;
            Assert.True(folkSite.Built, "its heart has a station: its sphere reaches out");
            Assert.True(capital.Rank(sim) >= 2, $"{capital.Name}: rank {capital.Rank(sim)} after 60 days");
            Assert.True(capital.Halls(sim).Count >= 2);
            Assert.True(capital.Folk(sim) > 100);
            Assert.NotEmpty(capital.Roads);
            foreach (var r in capital.Roads) Assert.NotEqual(0, sim.World.FloorAt(r)); // paved
            // Its halls stand in its heart's sphere (they grow round it), and its folk have risen past commoners.
            Assert.All(capital.Halls(sim), h => Assert.True(sim.Factions[civ.Faction].Folk.DistrictOf(h)!.InSphere));
            Assert.Contains(capital.Halls(sim), h => sim.Factions[civ.Faction].Folk.DistrictOf(h)!.Tier >= 1);
            // Its monuments bought perks with what they made.
            Assert.Contains(capital.Monuments(sim), m => m.PerkLevels.Sum() > 0);
        }
    }

    [Fact]
    public void Sites_FollowRulesNotBlueprints_SoNoTwoAreLaidOutAlike()
    {
        var sim = Established.Value;
        var shapes = new List<string>();
        foreach (var civ in sim.Civs.All)
            foreach (var s in civ.Sites)
            {
                // The shape: where its halls lie from its centre, how big they are, and its roads.
                var halls = s.Halls(sim).Select(h => $"{h.Cells.Min(c => c.X) - s.Center.X},{h.Cells.Min(c => c.Y) - s.Center.Y},{h.Cells.Count}").OrderBy(x => x);
                shapes.Add($"{string.Join(";", halls)}|{s.RoadCells.Count}|{s.Heart(sim)?.Type.Id}");
            }
        Assert.True(shapes.Count >= 4);
        Assert.Equal(shapes.Count, shapes.Distinct().Count());
        // Each civilization rolled its own temper, and its sites their own character round it.
        Assert.Equal(sim.Civs.All.Count, sim.Civs.All.Select(c => (c.Pride, c.Density, c.Spread)).Distinct().Count());
    }

    [Fact]
    public void Generation_IsDeterministic()
    {
        var settings = World(4, new CivSettings(2, CivDifficulty.Normal, CivHistory.Young), size: 256);
        var a = settings.Create();
        var b = settings.Create();
        Assert.Equal(StateHash.Compute(a), StateHash.Compute(b));
        Assert.Equal(a.Civs.All.SelectMany(c => c.Sites).Select(s => (s.Name, s.Center)), b.Civs.All.SelectMany(c => c.Sites).Select(s => (s.Name, s.Center)));
    }

    [Fact]
    public void Pacing_IsUnhurried_AndTheHeadStartAndDifficultyAreHonoured()
    {
        var fresh = World(7, new CivSettings(2, CivDifficulty.Normal, CivHistory.None)).Create();
        foreach (var civ in fresh.Civs.All)
        {
            Assert.Single(civ.Sites);
            Assert.Equal(1, civ.Sites[0].Rank(fresh)); // just founded: a monument of rank I, a hall
            Assert.True(civ.Sites[0].Halls(fresh).Count <= 1);
        }
        var young = World(7, new CivSettings(2, CivDifficulty.Normal, CivHistory.Young)).Create();
        Describe(young);
        foreach (var civ in young.Civs.All)
        {
            Assert.True(civ.Sites.Count <= 2, $"{civ.Name}: {civ.Sites.Count} sites in 20 days");
            Assert.True(civ.Sites[0].Rank(young) <= 2, $"{civ.Name}: rank {civ.Sites[0].Rank(young)} in 20 days");
        }
        var easy = World(7, new CivSettings(2, CivDifficulty.Easy, CivHistory.Established)).Create();
        var hard = World(7, new CivSettings(2, CivDifficulty.Hard, CivHistory.Established)).Create();
        Describe(hard);
        int Folk(ColonySim s) => s.Civs.All.Sum(c => c.FolkCount(s));
        Assert.True(Folk(hard) > Folk(easy), $"hard {Folk(hard)} vs easy {Folk(easy)}");
        foreach (var civ in hard.Civs.All) Assert.True(civ.Sites.Count <= Balance.CivMaxSites[(int)CivDifficulty.Hard]);
    }

    [Fact]
    public void ACivilization_IsNeverPlayed_ItsCommandsAndClaimsAreRefused()
    {
        var sim = World(9, new CivSettings(1, CivDifficulty.Normal, CivHistory.None), size: 256).Create();
        var civ = sim.Civs.All.Single();
        int rooms = sim.Rooms.All.Count;
        string said = sim.Commands.Execute(new PaintRoom("carpentry", new TilePos(10, 10, 40), new TilePos(14, 14, 40)) { Player = civ.Faction });
        Assert.Contains("computer-run", said);
        Assert.Equal(rooms, sim.Rooms.All.Count);
        Assert.Contains("computer-run", sim.Commands.Execute(new ClaimColony(civ.Faction, "Mallory", "key")));
        Assert.False(sim.Factions[civ.Faction].Claimed);
        // Its news isn't anyone's: nothing is announced to it.
        Assert.DoesNotContain(sim.Events, e => e.Faction == civ.Faction);
    }

    [Fact]
    public void PeacefulCivilizations_ClaimNoLand_OthersPressTheirBorders()
    {
        var peaceful = World(3, new CivSettings(1, CivDifficulty.Peaceful, CivHistory.Young), size: 256).Create();
        var normal = World(3, new CivSettings(1, CivDifficulty.Normal, CivHistory.Young), size: 256).Create();
        var pc = peaceful.Civs.All.Single();
        var nc = normal.Civs.All.Single();
        Assert.Equal(-1, peaceful.Factions[pc.Faction].Folk.Pressure(pc.Sites[0].Center));
        Assert.True(normal.Factions[nc.Faction].Folk.Pressure(nc.Sites[0].Center) >= 0);
        Assert.Equal(nc.Faction, Folk.CultureOwner(normal, nc.Sites[0].Center));
        // A player can't mark rooms out inside a pressing civilization's culture.
        Assert.NotNull(Folk.BorderBlock(normal, 0, nc.Sites[0].Center, nc.Sites[0].Center.Offset(2, 2, 0)));
        Assert.Null(Folk.BorderBlock(peaceful, 0, pc.Sites[0].Center, pc.Sites[0].Center.Offset(2, 2, 0)));
    }

    [Fact]
    public void Opinions_FollowTheirPeoplesAttitudes_ToEachFactionsRaceAsItIsNow()
    {
        var sim = Established.Value;
        foreach (var civ in sim.Civs.All)
        {
            Assert.Equal(100, civ.Opinion(sim, civ.Faction));
            int asDwarves = civ.People.Attitude(0), asAliens = civ.People.Attitude(1);
            int now = civ.Opinion(sim, 0);
            int expected = sim.Factions[0].Race == 0 ? asDwarves : asAliens;
            Assert.InRange(now - expected, -100, 100);
            Assert.Equal(civ.Stance(sim, 0), now switch
            {
                <= Balance.CivHostile => CivStance.Hostile,
                < Balance.CivWary => CivStance.Wary,
                >= Balance.CivFriendly => CivStance.Friendly,
                _ => CivStance.Neutral,
            });
        }
        // A people likes its own kind better than the other side.
        Assert.True(Peoples.Of(0).Attitude(0) > Peoples.Of(0).Attitude(1));
        Assert.True(Peoples.Of(1).Attitude(1) > Peoples.Of(1).Attitude(0));
    }

    [Fact]
    public void Daughters_AreFoundedNearHome_OnceACivilizationHasGrown()
    {
        var sim = Established.Value;
        float scale = CivRules.GapScale(sim);
        Assert.Contains(sim.Civs.All, c => c.Sites.Count > 1);
        foreach (var civ in sim.Civs.All)
            foreach (var s in civ.Sites.Skip(1))
            {
                Assert.True(s.FoundedDay > 0);
                Assert.True(civ.Sites.Where(o => o != s && o.FoundedDay < s.FoundedDay).Min(o => Dist(o.Center, s.Center)) <= Balance.CivDaughterRange * scale + 1);
            }
    }

    [Fact]
    public void LiveDays_KeepGrowing_AndASnapshotPlaysOnIdentically()
    {
        var settings = World(6, new CivSettings(2, CivDifficulty.Hard, CivHistory.Young), size: 256);
        var sim = settings.Create();
        int day = sim.Civs.Day;
        float labour = sim.Civs.All.Sum(c => c.Sites.Sum(s => s.Industry));
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        Assert.Equal(sim.Civs.All.Count, loaded.Civs.All.Count);
        Assert.All(loaded.Civs.All, c => Assert.Same(c, loaded.Factions[c.Faction].Folk.Managed));
        // Across a civilization day (half a game day in) both run it alike.
        for (int i = 0; i < Balance.Day / 2 + 20; i++)
        {
            sim.Step();
            loaded.Step();
            if (i % 400 == 0) Assert.True(StateHash.Compute(sim) == StateHash.Compute(loaded), $"diverged by tick {sim.Tick}");
        }
        Assert.Equal(day + 1, sim.Civs.Day);
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        // More days (run straight): they go on growing, still alike.
        for (int d = 0; d < 10; d++) { sim.Civs.RunDay(sim, live: true); loaded.Civs.RunDay(loaded, live: true); }
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        Assert.True(sim.Civs.All.Sum(c => c.Sites.Sum(s => s.Industry)) > labour);
    }

    [Fact]
    public void Sites_LookLivedIn_FieldsWorkshopsAndYards_ByTheirPeoplesWays()
    {
        var sim = Established.Value;
        int fields = 0, shops = 0, yards = 0;
        foreach (var civ in sim.Civs.All)
            foreach (var site in civ.Sites)
                foreach (var w in site.Works)
                {
                    Assert.True(sim.Civs.Claimed(w.X0, w.Y0, roadsToo: false)); // on the site's own plots
                    switch (w.Kind)
                    {
                        case CivWorkKind.Field:
                            fields++;
                            // Real farm plots of its faction, of a crop its people sow, sown already.
                            Assert.True(civ.People.Crops[Array.IndexOf(Nature.Farms.Crops, (Nature.PlantKind)w.What)] > 0);
                            int plots = 0, sown = 0;
                            for (int y = w.Y0; y <= w.Y1; y++)
                            for (int x = w.X0; x <= w.X1; x++)
                            {
                                var cell = new TilePos(x, y, sim.World.SurfaceLevel(x, y) + 1);
                                if (!sim.Farms.Contains(cell)) continue;
                                plots++;
                                Assert.Equal(civ.Faction, sim.Farms.OwnerOf(cell));
                                if (sim.Flora.TryGet(cell, out var crop) && crop.Kind == (Nature.PlantKind)w.What) sown++;
                            }
                            Assert.True(plots > 0);
                            Assert.True(sown * 2 > plots);
                            break;
                        case CivWorkKind.Workshop:
                            shops++;
                            // A room of its faction, of a trade its people follow, with a built station.
                            var room = sim.Rooms.ById(w.What);
                            Assert.NotNull(room);
                            Assert.Equal(civ.Faction, room!.Faction);
                            Assert.True(civ.People.Trades[Catalog.Workshops.ToList().IndexOf(room.Type)] > 0);
                            Assert.True(room.Count(PartRole.Machine) >= 1);
                            Assert.Contains(room.Id, site.Rooms(sim).Select(r => r.Id));
                            break;
                        case CivWorkKind.Yard:
                            yards++;
                            break;
                    }
                }
        output.WriteLine($"{fields} fields, {shops} workshops, {yards} yards");
        Assert.True(fields > 0 && shops > 0 && yards > 0);
        // The yards show goods of what their site makes, on their own cells; nothing is an item anyone could haul.
        foreach (var site in sim.Civs.All.SelectMany(c => c.Sites))
        {
            var makes = sim.Civs.All[site.Civ].Rules.GoodsOf(sim, site);
            foreach (var g in site.Goods)
            {
                Assert.Contains(site.Works, w => w.Kind == CivWorkKind.Yard && w.Contains(g.Cell.X, g.Cell.Y));
                Assert.Contains(makes, t => t.Index == g.Type);
                Assert.False(sim.Items.TryGet(g.Cell, out _));
            }
        }
    }

    [Fact]
    public void TheirFields_TendThemselves_WithoutOrders_AndSaveAlike()
    {
        var settings = World(6, new CivSettings(2, CivDifficulty.Hard, CivHistory.Young), size: 256);
        var sim = settings.Create();
        var cells = sim.Farms.Cells.Where(c => sim.Factions[sim.Farms.OwnerOf(c)].IsCiv).ToList();
        Assert.NotEmpty(cells);
        // Ripen and reap a field: clear it, and every plot is sown again within a round, with no order placed.
        foreach (var c in cells) sim.Flora.Remove(c, out _);
        for (int i = 0; i < Nature.Farms.GrowInterval * 3; i++) sim.Step();
        Assert.All(cells, c => Assert.False(sim.Designations.Contains(c)));
        Assert.True(cells.Count(c => sim.Flora.TryGet(c, out _)) * 10 >= cells.Count * 9);
        // Ripe crops are reaped a patch at a time (and sown again), never left for orders.
        foreach (var c in cells)
            if (sim.Flora.TryGet(c, out var p)) sim.Flora.Update(p with { Growth = 255 });
        for (int i = 0; i < Nature.Farms.GrowInterval * 10; i++) sim.Step();
        int ripe = cells.Count(c => sim.Flora.TryGet(c, out var p) && p.Growth == 255);
        output.WriteLine($"{cells.Count} plots, {ripe} still ripe after ten rounds");
        Assert.InRange(ripe, 1, cells.Count - 1);
        Assert.All(cells, c => Assert.False(sim.Designations.Contains(c)));
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        Assert.Equal(sim.Civs.All.SelectMany(c => c.Sites).Sum(s => s.Works.Count + s.Goods.Count), loaded.Civs.All.SelectMany(c => c.Sites).Sum(s => s.Works.Count + s.Goods.Count));
        for (int i = 0; i < Balance.Day; i++) { sim.Step(); loaded.Step(); }
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
    }
}
