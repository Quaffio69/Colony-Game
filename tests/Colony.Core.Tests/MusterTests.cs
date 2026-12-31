using Colony.Core.Agents;
using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Net;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>The draft window (G, docs/design/combat.md): a hall's levy raised and sent with the squad in one go.</summary>
public class MusterTests
{
    private static (ColonySim Sim, FolkDistrict Hall) Field()
    {
        var w = new VoxelWorld(64, 64, 8);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 64; x++)
            w.Set(x, y, z, TileType.Stone);
        var sim = new ColonySim(w) { NeedsEnabled = false };
        sim.Factions[0].Landing = new TilePos(30, 30, 4);
        sim.Factions[0].Folk.ArrivalsCome = false;
        sim.Rooms.Paint(Catalog.Hall, new TilePos(26, 26, 4), new TilePos(35, 35, 4));
        sim.Step();
        var d = sim.Factions[0].Folk.DistrictOf(sim.Rooms.RoomAt(new TilePos(26, 26, 4))!)!;
        d.Units = 40 * Folk.Unit;
        d.PorterSetting = 0;
        return (sim, d);
    }

    private static List<Colonist> Levies(ColonySim sim) => sim.Colonists.Where(c => c.IsLevy && c.Faction == 0).ToList();

    [Fact]
    public void AHallMustered_RaisesItsShare_AndTheyMarchWithTheSquad()
    {
        var (sim, hall) = Field();
        sim.Commands.Execute(new MusterHall(new TilePos(27, 27, 4), -2, true));
        Assert.Equal(40 / Balance.FolkPerLevy, hall.LevySetting);
        Assert.True(hall.Squad);
        for (int i = 0; i < 4 * Balance.PorterRoundTicks; i++) sim.Step();
        var levies = Levies(sim);
        Assert.Equal(hall.LevySetting, levies.Count);
        Assert.All(levies, l => Assert.True(l.InSquad, $"{l.Name} is at ease, not in the squad"));

        // A snapshot keeps the hall marching with the squad.
        var loaded = Snapshot.Load(Snapshot.Take(sim, new GameSettings(1, 64, 64, 8, 0, 1)));
        Assert.True(loaded.Factions[0].Folk.Districts[0].Squad);
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));

        // Stood down: at ease at the hall, and new ones step out at ease.
        sim.Commands.Execute(new MusterHall(new TilePos(-1, -1, -1), 8, false));
        Assert.Equal(8, hall.LevySetting);
        for (int i = 0; i < 4 * Balance.PorterRoundTicks; i++) sim.Step();
        levies = Levies(sim);
        Assert.Equal(8, levies.Count);
        Assert.All(levies, l => Assert.False(l.InSquad));

        // Draft all takes the halls along too.
        sim.Commands.Execute(new SetDrafted(-1, true));
        Assert.True(hall.Squad);
        Assert.All(Levies(sim), l => Assert.True(l.InSquad));
    }
}
