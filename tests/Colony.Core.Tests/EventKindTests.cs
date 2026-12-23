using Colony.Core.Net;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>Events carry their kind, who they are about and where (the game's alerts and letters read these).</summary>
public class EventKindTests
{
    private static ColonySim Flat(int size = 32)
    {
        var w = new VoxelWorld(size, size, 12);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
            w.Set(x, y, z, TileType.Stone);
        return new ColonySim(w) { NeedsEnabled = false };
    }

    [Fact]
    public void AColonistStruckDown_IsADownedEvent_AboutThem_WhereTheyLie()
    {
        var sim = Flat();
        var c = sim.AddColonist("Unlucky", new TilePos(10, 12, 4));
        c.TakeHit(sim, Agents.Colonist.MaxHealth, "a falling rock");
        var e = sim.Events.Last(e => e.Text.Contains("struck down"));
        Assert.Equal(EventKind.Downed, e.Kind);
        Assert.Equal(c.Id, e.Subject);
        Assert.Equal(c.Position, e.At);
        Assert.Equal(c.Faction, e.Faction);
    }

    [Fact]
    public void PlainNews_HasNoKindSubjectOrPlace()
    {
        var sim = Flat();
        sim.Announce("Word comes of nothing much");
        var e = sim.Events[^1];
        Assert.Equal(EventKind.News, e.Kind);
        Assert.Equal(-1, e.Subject);
        Assert.Null(e.At);
    }

    [Fact]
    public void EventKinds_SurviveASnapshot()
    {
        var settings = new GameSettings(Seed: 3, Width: 96, Depth: 96, Height: 48, Colonists: 2, Colonies: 1);
        var sim = settings.Create();
        var c = sim.Colonists[0];
        sim.Announce("A raid!", 0, EventKind.Raid, at: new TilePos(5, 6, 7));
        sim.Announce("Someone did something good", c, EventKind.Good);
        sim.Announce("Plain news");
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        var a = sim.Events.TakeLast(3).ToList();
        var b = loaded.Events.TakeLast(3).ToList();
        Assert.Equal(a, b);
        Assert.Equal(EventKind.Raid, b[0].Kind);
        Assert.Equal(new TilePos(5, 6, 7), b[0].At);
        Assert.Equal(c.Id, b[1].Subject);
        Assert.Null(b[2].At);
    }
}
