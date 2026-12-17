using Colony.Core.Civs;
using Colony.Core.Industry;
using Colony.Core.Net;
using Colony.Core.World;
using Xunit.Abstractions;

namespace Colony.Core.Tests;

/// <summary>Each people's own architecture (<see cref="CivStyle"/>): the sky people's hovering platforms and ring
/// streets, the reef people's pagodas and torii, the halls of the dwarves as before.</summary>
public class CivStyleTests(ITestOutputHelper output)
{
    private static readonly Lazy<ColonySim> Three = new(() =>
    {
        var s = new GameSettings(Seed: 11, Width: 384, Depth: 384, Height: 128, Colonists: 3, Colonies: 1)
            { Civs = new CivSettings(4, CivDifficulty.Normal, CivHistory.Established) };
        return s.Create();
    });

    [Fact]
    public void EachPeople_BuildsInItsOwnStyle()
    {
        Assert.Equal(CivStyle.Halls, Colony.Core.Civs.Peoples.All.First(p => p.Race == 0 && !p.Wild).Style);
        Assert.Equal(CivStyle.Sky, Colony.Core.Civs.Peoples.All.First(p => p.Race == 1 && !p.Wild).Style);
        Assert.Equal(CivStyle.Reef, Colony.Core.Civs.Peoples.All.First(p => p.Race == 2 && !p.Wild).Style);
        Assert.Equal(PlanForm.Cathedral, BuildingPlan.FormOf("temple", CivStyle.Halls));
        Assert.Equal(PlanForm.Disc, BuildingPlan.FormOf("temple", CivStyle.Sky));
        Assert.Equal(PlanForm.Pagoda, BuildingPlan.FormOf("temple", CivStyle.Reef));
        Assert.Equal(PlanForm.Cloister, BuildingPlan.FormOf("garden", CivStyle.Reef));
    }

    [Theory]
    [InlineData("temple")]
    [InlineData("garden")]
    [InlineData("library")]
    public void ASkyBuilding_IsRound_ItsDrumHighest(string kind)
    {
        for (int size = 1; size <= 5; size++)
        {
            var plan = BuildingPlan.For(kind, size, 0, 9, style: CivStyle.Sky);
            output.WriteLine($"{kind} {size}: {plan}\n{plan.Picture()}");
            Assert.Equal(PlanForm.Disc, plan.Form);
            Assert.True(plan.Count >= BuildingPlan.Need(size));
            var offsets = plan.Offsets();
            int r2 = offsets.Max(o => o.X * o.X + o.Y * o.Y);
            int r = (int)MathF.Ceiling(MathF.Sqrt(r2));
            // Round: no corners of its bounding square, and the same reach every way.
            Assert.DoesNotContain(offsets, o => Math.Abs(o.X) == r && Math.Abs(o.Y) == r);
            Assert.Equal(offsets.Max(o => o.X), offsets.Max(o => o.Y));
            Assert.Equal(offsets.Max(o => o.X), -offsets.Min(o => o.X));
            var middle = offsets.First(o => o.X == 0 && o.Y == 0).Cell;
            Assert.True(middle.Accent);
            Assert.True(offsets.All(o => o.Cell.Lift <= middle.Lift), "the drum stands highest");
        }
        if (kind == "garden") Assert.Contains(BuildingPlan.For(kind, 3, 0, 9, style: CivStyle.Sky).Offsets(), o => o.Cell.Open); // its court a ring
    }

    [Fact]
    public void AReefBuilding_IsAPagoda_EachTierInRisingOverTheOneOutside()
    {
        var plan = BuildingPlan.For("temple", 4, 0, 9, style: CivStyle.Reef);
        output.WriteLine(plan.Picture());
        Assert.Equal(PlanForm.Pagoda, plan.Form);
        var offsets = plan.Offsets();
        int b = offsets.Max(o => Math.Max(Math.Abs(o.X), Math.Abs(o.Y)));
        int LiftAt(int ring) => offsets.Where(o => Math.Max(Math.Abs(o.X), Math.Abs(o.Y)) == ring && !(Math.Abs(o.X) == b && Math.Abs(o.Y) == b)).Max(o => o.Cell.Lift);
        for (int ring = 1; ring <= b; ring++) Assert.True(LiftAt(ring - 1) >= LiftAt(ring), $"ring {ring - 1} under ring {ring}");
        Assert.True(LiftAt(0) >= LiftAt(b) + 2, "a tower of tiers");
        Assert.Contains(offsets, o => Math.Abs(o.X) == b && Math.Abs(o.Y) == b && o.Cell.Accent); // its corner posts
    }

    [Fact]
    public void ARingStreet_RunsRoundItsCircle_CellByNeighbouringCell()
    {
        foreach (int radius in new[] { 9, 16, 23 })
        {
            var ring = CivRules.RingCells(radius);
            Assert.True(ring.Length >= 6 * radius);
            for (int i = 0; i < ring.Length; i++)
            {
                var (x, y) = ring[i];
                var (nx, ny) = ring[(i + 1) % ring.Length];
                Assert.True(Math.Abs(nx - x) <= 1 && Math.Abs(ny - y) <= 1, $"r{radius}: {x},{y} then {nx},{ny}");
                Assert.InRange(MathF.Sqrt(x * x + y * y), radius - 0.5f, radius + 0.5f);
            }
        }
    }

    [Fact]
    public void TheSkyPeople_HangTheirHallsInTheAir_WithALiftDown_AndRingTheirHeart()
    {
        var sim = Three.Value;
        var sky = sim.Civs.All.Where(c => c.Style == CivStyle.Sky).ToList();
        Assert.NotEmpty(sky);
        int raised = 0, grounded = 0, ringCells = 0, roadCells = 0;
        foreach (var civ in sky)
            foreach (var site in civ.Sites)
            {
                foreach (var room in site.Rooms(sim))
                {
                    if (room.Type.IsCulture || room.Cells.Count == 0) continue;
                    int floor = room.Cells.Min(c => c.Z);
                    var any = room.Cells.First();
                    if (floor - (sim.World.SurfaceLevel(any.X, any.Y) + 1) < CivRules.PlatformLift) { grounded++; continue; }
                    raised++;
                    // Nothing holds it up but its lift: a stair from the ground to its floor, the air under the rest.
                    var lift = room.Cells.FirstOrDefault(c => sim.World.Get(c) == TileType.DownStair);
                    Assert.True(lift != default, $"{room.Type.Id} at {any} has no lift");
                    for (int z = floor - 1; z > sim.World.SurfaceLevel(lift.X, lift.Y); z--)
                        Assert.True(TileInfo.IsStair(sim.World.Get(lift with { Z = z })), $"the lift at {lift} breaks at {z}");
                    int open = room.Cells.Count(c => sim.World.Get(c with { Z = floor - 1 }) == TileType.Air);
                    Assert.True(open * 2 > room.Cells.Count, "it hangs over air");
                    // The way up from the street.
                    var foot = lift with { Z = sim.World.SurfaceLevel(lift.X, lift.Y) + 1 };
                    Assert.Equal(TileType.UpStair, sim.World.Get(foot));
                }
                foreach (var c in site.RoadCells)
                {
                    roadCells++;
                    float d = MathF.Sqrt((c.X - site.Center.X) * (c.X - site.Center.X) + (c.Y - site.Center.Y) * (c.Y - site.Center.Y));
                    for (int k = 0; k < 8; k++)
                        if (MathF.Abs(d - CivRules.RingRadius(k)) <= 1.5f) { ringCells++; break; }
                }
            }
        output.WriteLine($"{raised} raised, {grounded} on the ground; {ringCells} of {roadCells} street cells on a ring");
        Assert.True(raised > grounded, "most of their halls and workshops hang in the air");
        Assert.True(ringCells * 2 > roadCells, "their streets run round rings");
    }

    [Fact]
    public void TheReefPeople_RaisePagodas_AndGateTheirStreets()
    {
        var sim = Three.Value;
        var reef = sim.Civs.All.Where(c => c.Style == CivStyle.Reef).ToList();
        Assert.NotEmpty(reef);
        int pagodas = 0, gates = 0;
        foreach (var civ in reef)
            foreach (var site in civ.Sites)
            {
                foreach (var room in site.Monuments(sim))
                    if (civ.Rules.PlanOf(sim, civ, site, room, out _) is { Form: PlanForm.Pagoda }) pagodas++;
                // A torii: a post walled round on all four sides beside a street, a lintel roofed over the street.
                for (int k = 0; k < site.RoadCells.Count; k++)
                {
                    if (!site.RoadPaved[k]) continue;
                    var c = site.RoadCells[k];
                    if (sim.World.RoofAt(c with { Z = c.Z + 2 }) != 0 && sim.World.Get(c with { Z = c.Z + 2 }) == TileType.Air
                        && sim.Rooms.RoomAt(c) is null && Walled(sim, c.Offset(1, 0, 0)) | Walled(sim, c.Offset(0, 1, 0))) gates++;
                }
            }
        output.WriteLine($"{pagodas} pagodas, {gates} torii");
        Assert.True(pagodas > 0);
        Assert.True(gates > 0);
    }

    private static bool Walled(ColonySim sim, TilePos p) =>
        sim.World.EdgeBetween(p, p.Offset(1, 0, 0)) != 0 && sim.World.EdgeBetween(p, p.Offset(-1, 0, 0)) != 0
        && sim.World.EdgeBetween(p, p.Offset(0, 1, 0)) != 0 && sim.World.EdgeBetween(p, p.Offset(0, -1, 0)) != 0;

    [Fact]
    public void TheDwarves_KeepTheirHalls_DugIntoTheRock()
    {
        var sim = Three.Value;
        foreach (var civ in sim.Civs.All.Where(c => c.Style == CivStyle.Halls && !c.Wild))
            foreach (var site in civ.Sites)
                foreach (var room in site.Monuments(sim))
                    Assert.NotEqual(PlanForm.Disc, civ.Rules.PlanOf(sim, civ, site, room, out _)?.Form ?? PlanForm.Block);
    }
}
