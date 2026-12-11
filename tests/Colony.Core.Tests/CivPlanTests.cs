using Colony.Core.Civs;
using Xunit;
using Xunit.Abstractions;

namespace Colony.Core.Tests;

public class CivPlanTests(ITestOutputHelper output)
{
    private static readonly string[] Kinds = ["temple", "garden", "guildhall", "meadhall", "warhall", "monument", "library"];

    [Fact]
    public void EveryForm_CoversItsRanksFloor_WithinTheHeartsReserve_Symmetric_AndInOnePiece()
    {
        int limit = Balance.CivCoreRadius - 1;
        foreach (string kind in Kinds)
        foreach (float variant in new[] { 0.1f, 0.9f })
        for (int size = 1; size <= 5; size++)
        {
            var plan = BuildingPlan.For(kind, size, facing: 0, limit, tall: variant, variant: variant);
            output.WriteLine($"{kind} size {size} v{variant}: {plan}\n{plan.Picture()}");
            Assert.True(plan.Count >= BuildingPlan.Need(size), $"{kind} {size}: {plan.Count} < {BuildingPlan.Need(size)}");
            Assert.True(Math.Max(Math.Max(-plan.U0, plan.U1), Math.Max(-plan.V0, plan.V1)) <= limit, $"{kind} {size} reaches past {limit}");
            if (size >= 2) Assert.NotEqual(PlanForm.Block, plan.Form); // every kind keeps its form in the heart's reserve
            for (int u = plan.U0; u <= plan.U1; u++)
            for (int v = plan.V0; v <= plan.V1; v++)
            {
                Assert.Equal(plan.Has(u, v), plan.Has(u, -v));
                Assert.Equal(plan.At(u, v), plan.At(u, -v));
            }
            // One piece (4-way), and its covered (not open) columns too: a building, not scattered sheds.
            Assert.Equal(plan.Count, Flood(plan, open: true));
            Assert.Equal(plan.Count - Opens(plan), Flood(plan, open: false));
        }
    }

    [Fact]
    public void Plans_TurnToFaceTheirStreet_AndShrinkToABlockWhereTheFormWontFit()
    {
        var east = BuildingPlan.For("temple", 4, facing: 0, 7);
        foreach (int facing in new[] { 1, 2, 3 })
        {
            var turned = BuildingPlan.For("temple", 4, facing, 7);
            Assert.Equal(east.Count, turned.Count);
            foreach (var (x, y, cell) in east.Offsets())
            {
                // Turned a quarter at a time: (x, y) -> (-y, x).
                var (tx, ty) = facing switch { 1 => (-y, x), 2 => (-x, -y), _ => (y, -x) };
                Assert.True(turned.Covers(tx, ty, out var c));
                Assert.Equal(cell, c);
            }
        }
        // The front (its door) is the way it faces: the cathedral's towers stand at +x facing east.
        Assert.Contains(east.Offsets(), o => o.Cell.Accent && o.X > 0);
        // In a small plot (4 each way) a size 4 cathedral can't stand: a block that still has the floor.
        var small = BuildingPlan.For("temple", 3, 0, 4);
        Assert.True(small.Count >= BuildingPlan.Need(3));
        Assert.True(small.U1 <= 4 && small.V1 <= 4);
    }

    [Fact]
    public void Forms_HaveTheirFeatures()
    {
        // Courts open to the sky in cloisters and great keeps; towers (lifted, accent) on cathedrals, keeps, rotundas.
        Assert.True(Opens(BuildingPlan.For("garden", 3, 0, 7)) > 0);
        Assert.True(Opens(BuildingPlan.For("warhall", 4, 0, 7)) > 0);
        Assert.Equal(0, Opens(BuildingPlan.For("temple", 5, 0, 7)));
        foreach (string kind in new[] { "temple", "warhall", "monument" })
            Assert.Contains(BuildingPlan.For(kind, 4, 0, 7).Offsets(), o => o.Cell.Accent && o.Cell.Lift >= 2);
        // Varying sizes: each grows with its rank.
        foreach (string kind in Kinds)
            for (int s = 2; s <= 5; s++)
                Assert.True(BuildingPlan.For(kind, s, 0, 7).Count > BuildingPlan.For(kind, s - 1, 0, 7).Count, $"{kind} {s}");
    }

    private static int Opens(BuildingPlan p) => p.Offsets().Count(o => o.Cell.Open);

    private static int Flood(BuildingPlan p, bool open)
    {
        var cells = p.Offsets().Where(o => open || !o.Cell.Open).Select(o => (o.X, o.Y)).ToHashSet();
        if (cells.Count == 0) return 0;
        var seen = new HashSet<(int, int)>();
        var stack = new Stack<(int X, int Y)>();
        stack.Push(cells.First());
        while (stack.Count > 0)
        {
            var c = stack.Pop();
            if (!cells.Contains(c) || !seen.Add(c)) continue;
            stack.Push((c.X + 1, c.Y)); stack.Push((c.X - 1, c.Y)); stack.Push((c.X, c.Y + 1)); stack.Push((c.X, c.Y - 1));
        }
        return seen.Count;
    }
}
