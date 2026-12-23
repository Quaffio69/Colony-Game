using Colony.Core.Agents;
using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Net;
using Colony.Core.World;
using Xunit.Abstractions;

namespace Colony.Core.Tests;

/// <summary>Levies sent out scouting (Agents.Scouting): across unseen land and home again.</summary>
public class ScoutingTests(ITestOutputHelper output)
{
    private const int Size = 288;

    /// <summary>A flat field with a hall in the middle raising <paramref name="levies"/> levies (out and at ease).</summary>
    private static (ColonySim Sim, FolkDistrict Hall) Field(int levies)
    {
        var w = new VoxelWorld(Size, Size, 8);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < Size; y++)
        for (int x = 0; x < Size; x++)
            w.Set(x, y, z, TileType.Stone);
        var sim = new ColonySim(w) { NeedsEnabled = false };
        sim.Factions[0].Landing = new TilePos(144, 144, 4);
        sim.Factions[0].Folk.ArrivalsCome = false;
        sim.Rooms.Paint(Catalog.Hall, new TilePos(140, 140, 4), new TilePos(149, 149, 4));
        sim.Step();
        var d = sim.Factions[0].Folk.DistrictOf(sim.Rooms.RoomAt(new TilePos(140, 140, 4))!)!;
        d.Units = 40 * Folk.Unit;
        d.PorterSetting = 0;
        sim.Commands.Execute(new SetLevy(new TilePos(141, 141, 4), levies));
        for (int i = 0; i < 2 * Balance.PorterRoundTicks; i++) sim.Step();
        return (sim, d);
    }

    private static List<Colonist> Levies(ColonySim sim) => sim.Colonists.Where(c => c.IsLevy && c.Faction == 0).ToList();

    [Fact]
    public void AScoutingParty_MapsUnseenLand_AndComesHome()
    {
        var (sim, hall) = Field(4);
        Assert.Equal(4, Levies(sim).Count);
        int seen = sim.Exploration.Count(0);
        int cells = sim.Exploration.CellsX * sim.Exploration.CellsY;
        Assert.True(seen < cells / 2, $"{seen} of {cells} seen before scouting");
        Assert.Contains("sets out", sim.Commands.Execute(new SendScouts(3)));
        var party = Assert.Single(sim.Scouting.Parties);
        Assert.Equal(3, party.Members.Count);
        var scouts = party.Members.Select(id => sim.Colonists.First(c => c.Id == id)).ToList();
        Assert.All(scouts, s => Assert.False(s.AtEase));
        // A squad order doesn't take scouts away from their party, nor can they be drafted by hand.
        sim.Commands.Execute(new SetDrafted(-1, true));
        sim.Commands.Execute(new SquadMove(new TilePos(20, 20, 4)));
        Assert.Contains("scouting", sim.Commands.Execute(new SetDrafted(scouts[0].Id, false)));
        int far = 0;
        for (int i = 0; i < 4 * Balance.Day && sim.Scouting.Parties.Count > 0; i++)
        {
            sim.Step();
            if (i % 50 == 0) far = Math.Max(far, scouts.Max(s => Math.Max(Math.Abs(s.Position.X - 144), Math.Abs(s.Position.Y - 144))));
        }
        int after = sim.Exploration.Count(0);
        output.WriteLine($"seen {seen} -> {after} of {cells}; furthest out {far}; tick {sim.Tick}; legs {party.Legs}");
        Assert.Empty(sim.Scouting.Parties); // home and disbanded
        Assert.True(after >= seen + cells / 5, $"mapped only {after - seen} cells");
        Assert.True(far > 100, $"never went further than {far} tiles");
        Assert.All(scouts, s => Assert.True(s.AtEase && s.Rally is { } r && sim.Rooms.RoomAt(r) == hall.Room));
        Assert.Contains(sim.Events, e => e.Text.Contains("scouts are home"));
    }

    [Fact]
    public void Recalled_TheScoutsTurnHome()
    {
        var (sim, _) = Field(2);
        sim.Commands.Execute(new SendScouts(2));
        for (int i = 0; i < 600; i++) sim.Step();
        var party = Assert.Single(sim.Scouting.Parties);
        Assert.False(party.Homeward);
        Assert.Contains("called home", sim.Commands.Execute(new RecallScouts(-1)));
        Assert.True(party.Homeward);
        for (int i = 0; i < Balance.Day && sim.Scouting.Parties.Count > 0; i++) sim.Step();
        Assert.Empty(sim.Scouting.Parties);
        Assert.All(Levies(sim), l => Assert.True(l.AtEase));
    }

    [Fact]
    public void WithNoLevies_NobodyScouts()
    {
        var (sim, _) = Field(0);
        Assert.Contains("No levies", sim.Commands.Execute(new SendScouts(3)));
        Assert.Empty(sim.Scouting.Parties);
    }

    [Fact]
    public void ASnapshotWithScoutsOut_PlaysOnIdentically()
    {
        var (sim, _) = Field(3);
        sim.Commands.Execute(new SendScouts(3));
        for (int i = 0; i < 300; i++) sim.Step();
        var settings = new GameSettings(Seed: 1, Width: Size, Depth: Size, Height: 8, Colonists: 0, Colonies: 1);
        var copy = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(copy));
        Assert.Single(copy.Scouting.Parties);
        for (int i = 1; i <= 1200; i++)
        {
            sim.Step();
            copy.Step();
            if (i % 100 == 0) Assert.True(StateHash.Compute(sim) == StateHash.Compute(copy), $"apart at tick {sim.Tick}");
        }
    }
}
