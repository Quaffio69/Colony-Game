using Colony.Core;
using Colony.Core.Net;
using Colony.Core.World;
using Xunit;

namespace Colony.Core.Tests;

/// <summary>What each colony has seen (the fog of war): set round its landing and people, saved, and drawn as a board.</summary>
public class ExplorationTests
{
    private static (GameSettings Settings, ColonySim Sim) Make()
    {
        var settings = new GameSettings(Seed: 5, Width: 320, Depth: 320, Height: 64, Colonists: 3, Colonies: 1);
        return (settings, settings.Create());
    }

    [Fact]
    public void A_new_colony_has_seen_round_its_landing_only()
    {
        var (_, sim) = Make();
        var ex = sim.Exploration;
        Assert.True(ex.Tracks(0));
        var land = sim.Factions[0].Landing!.Value;
        Assert.True(ex.SeenAt(0, land.X, land.Y));
        Assert.True(ex.SeenAt(0, land.X + Exploration.LandingReach - 8, land.Y));
        int far = land.X < sim.World.Width / 2 ? sim.World.Width - 1 : 0;
        Assert.False(ex.SeenAt(0, far, land.Y));
        Assert.InRange(ex.Count(0), 1, ex.CellsX * ex.CellsY - 1);
    }

    [Fact]
    public void Colonists_see_round_where_they_go()
    {
        var (_, sim) = Make();
        for (int i = 0; i < 600; i++) sim.Step();
        foreach (var c in sim.Colonists)
            Assert.True(sim.Exploration.SeenAt(c.Faction, c.Position.X, c.Position.Y));
    }

    [Fact]
    public void Reveal_sees_a_disc_of_cells_once()
    {
        var (_, sim) = Make();
        var ex = sim.Exploration;
        int seen = 0;
        ex.Explored += (f, cx, cy) => seen++;
        var land = sim.Factions[0].Landing!.Value;
        int x = land.X < 160 ? 290 : 30, y = land.Y < 160 ? 290 : 30, back = land.X < 160 ? -1 : 1;
        Assert.False(ex.SeenAt(0, x, y));
        int before = ex.Count(0);
        ex.Reveal(0, x, y, 32);
        Assert.Equal(before + seen, ex.Count(0));
        Assert.True(ex.SeenAt(0, x, y));
        Assert.True(ex.SeenAt(0, x + back * 30, y));
        Assert.False(ex.SeenAt(0, x + back * 70, y));
        int again = seen;
        ex.Reveal(0, x, y, 32);
        Assert.Equal(again, seen); // nothing new
        Assert.True(ex.Seen(5, 0, 0)); // a colony that keeps no record sees everything
    }

    [Fact]
    public void What_was_seen_is_saved()
    {
        var (settings, sim) = Make();
        for (int i = 0; i < 300; i++) sim.Step();
        sim.Exploration.Reveal(0, 10, 300, 40);
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(sim.Exploration.Count(0), loaded.Exploration.Count(0));
        for (int cy = 0; cy < sim.Exploration.CellsY; cy++)
        for (int cx = 0; cx < sim.Exploration.CellsX; cx++)
            Assert.Equal(sim.Exploration.Seen(0, cx, cy), loaded.Exploration.Seen(0, cx, cy));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
    }

    [Fact]
    public void The_fog_draws_unexplored_columns_as_a_board_and_lifts_with_show_all()
    {
        var (_, sim) = Make();
        var world = sim.World;
        var land = sim.Factions[0].Landing!.Value;
        int fx = land.X < world.Width / 2 ? world.Width - 5 : 4, fy = land.Y;
        Assert.False(sim.Exploration.SeenAt(0, fx, fy));
        world.Fog = new FogOfWar(sim, 0);
        var fog = world.Fog;
        int top = fog.BoardTop(fx, fy);
        Assert.InRange(top, 0, world.Height - 1);
        var box = TileBox.CaptureDrawn(world, fx, fy, 0, 1, 1, world.Height);
        for (int z = 0; z < world.Height; z++)
            Assert.Equal(z <= top ? TileInfo.Fog : TileType.Air, box.Get(fx, fy, z));
        Assert.True(world.LooksUnseen(fx, fy, top));
        Assert.False(world.LooksUnseen(fx, fy, top + 1));
        // Explored land draws as it is.
        var near = TileBox.CaptureDrawn(world, land.X, land.Y, 0, 1, 1, world.Height);
        for (int z = 0; z < world.Height; z++) Assert.NotEqual(TileInfo.Fog, near.Get(land.X, land.Y, z));
        // The sim's own reads never see it.
        var seen = TileBox.CaptureSeen(world, fx, fy, 0, 1, 1, world.Height);
        for (int z = 0; z < world.Height; z++) Assert.NotEqual(TileInfo.Fog, seen.Get(fx, fy, z));
        world.SetShowAll(true);
        Assert.False(world.Fogged(fx, fy));
        var shown = TileBox.CaptureDrawn(world, fx, fy, 0, 1, 1, world.Height);
        for (int z = 0; z < world.Height; z++) Assert.NotEqual(TileInfo.Fog, shown.Get(fx, fy, z));
        world.SetShowAll(false);
        world.Fog = null;
    }

    [Fact]
    public void Painting_names_the_ground_just_past_the_edge_and_nothing_further()
    {
        var (_, sim) = Make();
        var fog = new FogOfWar(sim, 0);
        var codes = new byte[fog.BlocksX * fog.BlocksY];
        fog.Paint(codes);
        int clear = 0, hint = 0, unknown = 0;
        foreach (byte c in codes)
            if (c == FogOfWar.Clear) clear++;
            else if (c >= FogOfWar.Hint) hint++;
            else unknown++;
        Assert.True(clear > 0 && hint > 0 && unknown > 0, $"{clear} clear, {hint} hints, {unknown} unknown");
        var land = sim.Factions[0].Landing!.Value;
        Assert.Equal(FogOfWar.Clear, codes[(land.Y >> FogOfWar.BlockShift) * fog.BlocksX + (land.X >> FogOfWar.BlockShift)]);
        int corner = land.X < sim.World.Width / 2 ? fog.BlocksX - 1 : 0;
        Assert.Equal(FogOfWar.Unknown, codes[(land.Y >> FogOfWar.BlockShift) * fog.BlocksX + corner]);
    }

    [Fact]
    public void The_chart_marks_the_sea_and_fresh_water_from_the_terrain()
    {
        var (_, sim) = Make();
        var t = sim.Terrain!;
        var chart = FogOfWar.Chart(t)!.Value;
        Assert.Equal((t.Width + chart.Step - 1) / chart.Step, chart.Width);
        Assert.Equal(chart.Width * chart.Height * 2, chart.Data.Length);
        for (int ty = 0; ty < chart.Height; ty++)
        for (int tx = 0; tx < chart.Width; tx++)
        {
            int x = tx * chart.Step, y = ty * chart.Step, i = y * t.Width + x, o = (ty * chart.Width + tx) * 2;
            if (chart.Data[o] == 255) Assert.True(t.IsSea(i));
            if (chart.Data[o] == 0) Assert.False(t.IsSea(i));
            if (t.Kind[i] == Procedural.SurfaceKind.RiverBed) Assert.True(chart.Data[o + 1] > 0);
        }
        Assert.Null(FogOfWar.Chart(null));
    }

    [Fact]
    public void The_board_steps_in_contours_and_covers_the_ground_under_it()
    {
        var (_, sim) = Make();
        var world = sim.World;
        var fog = new FogOfWar(sim, 0);
        int floor = Math.Max(0, (sim.Terrain?.SeaLevel ?? 0) - 1), land = 0;
        for (int y = 2; y < world.Depth; y += FogOfWar.Cell)
        for (int x = 2; x < world.Width; x += FogOfWar.Cell)
        {
            int top = fog.BoardTop(x, y);
            Assert.True(top >= floor, $"board under the sea at ({x},{y})");
            if (top == world.Height - 1) continue;
            Assert.Equal(0, (top - floor) % FogOfWar.Contour);                                    // a contour step
            Assert.True(Meshing.FarMesher.ColumnTop(world, x, y, out _) <= top, $"ground over the board at ({x},{y})"); // (a read column)
            if (top > floor) land++;
        }
        Assert.True(land > 0, "no land under the board");
    }
}
