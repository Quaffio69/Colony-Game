using Colony.Core.Agents;
using Colony.Core.Combat;
using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Net;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>Health, gear and drafting.</summary>
public class CombatTests
{
    private static ColonySim Flat(int size = 96)
    {
        var w = new VoxelWorld(size, size, 12);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
            w.Set(x, y, z, TileType.Stone);
        return new ColonySim(w) { NeedsEnabled = false };
    }

    private static void Run(ColonySim sim, int ticks)
    {
        for (int i = 0; i < ticks; i++) sim.Step();
    }

    private static TilePos At(int x, int y) => new(x, y, 4);

    [Fact]
    public void Gear_ComesFromTheCatalog_AndEachWeaponHasItsStrength()
    {
        var spear = Gear.Of(Catalog.Item("spear"));
        var bow = Gear.Of(Catalog.Item("bow"));
        var axe = Gear.Of(Catalog.Item("war_axe"));
        var sword = Gear.Of(Catalog.Item("sword"));
        Assert.Equal(2, spear.Reach);           // strikes first
        Assert.True(spear.Pierce > sword.Pierce); // gets through armour
        Assert.True(bow.Ranged);
        Assert.Equal(3, axe.Cleave);            // crowds
        Assert.True(sword.Cooldown < spear.Cooldown && sword.Cooldown < axe.Cooldown); // quick
        Assert.True(Catalog.Item("war_axe").Def.TwoHanded && Catalog.Item("bow").Def.TwoHanded && !Catalog.Item("sword").Def.TwoHanded);
        Assert.True(Gear.Score(Catalog.Item("plate_armor")) > Gear.Score(Catalog.Item("padded_jerkin")));
        // Bare hands hit softer than any weapon.
        Assert.True(Gear.Fists.Damage < spear.Damage);
    }

    [Fact]
    public void Armour_TakesOffEveryHit_ShieldsBlockSome()
    {
        Assert.Equal(3, Gear.Resolve(3, 0, 0, 0, 0.9f, 0.9f));
        Assert.Equal(1, Gear.Resolve(3, 0, 2, 0, 0.9f, 0.9f));     // light armour
        Assert.Equal(0, Gear.Resolve(3, 0, 4, 0, 0.9f, 0.9f));     // plate shrugs it off...
        Assert.Equal(1, Gear.Resolve(3, 0, 4, 0, 0.9f, 0.1f));     // ...mostly
        Assert.Equal(1, Gear.Resolve(3, 2, 4, 0, 0.9f, 0.9f));     // partly pierced
        Assert.Equal(3, Gear.Resolve(3, 4, 4, 0, 0.9f, 0.9f));     // pierced
        Assert.Equal(0, Gear.Resolve(30, 0, 0, 40, 0.2f, 0.9f));   // blocked outright
        Assert.Equal(30, Gear.Resolve(30, 0, 0, 40, 0.5f, 0.9f));
    }

    [Fact]
    public void Bows_NeedAClearLine()
    {
        var sim = Flat(24);
        Assert.True(Gear.LineOfSight(sim.World, At(2, 5), At(10, 5)));
        sim.World.Set(6, 5, 4, TileType.Stone);
        Assert.False(Gear.LineOfSight(sim.World, At(2, 5), At(10, 5)));
        Assert.True(Gear.InReach(At(2, 5), At(10, 5), 9));
        Assert.False(Gear.InReach(At(2, 5), At(4, 5), 1));
        Assert.True(Gear.InReach(At(2, 5), At(4, 6), 2));
    }

    [Fact]
    public void AColonistStruckDown_LiesThere_ThenRecovers()
    {
        bool recovered = false;
        for (int seed = 0; seed < 6 && !recovered; seed++)
        {
            var sim = Flat(32);
            var c = sim.AddColonist("Unlucky", At(10 + seed, 10));
            c.TakeHit(sim, Colonist.MaxHealth, "a falling rock");
            Assert.True(c.Downed);
            Assert.Contains(sim.Events, e => e.Kind == EventKind.Downed && e.Text.Contains("falling rock"));
            for (int i = 0; i < 4 * Balance.Day && c.Downed; i++) sim.Step(); // (untended: a day or more)
            if (sim.Colonists.Contains(c))
            {
                Assert.False(c.Downed);
                Assert.True(c.Health >= Colonist.StandUpHealth);
                recovered = true;
            }
            else Assert.Contains(sim.Events, e => e.Kind == EventKind.Death);
        }
        Assert.True(recovered);
    }

    [Fact]
    public void Drafted_FetchTheBestGear()
    {
        var sim = Flat(32);
        var c = sim.AddColonist("Recruit", At(10, 10));
        sim.Items.Drop(At(14, 10), Catalog.Item("sword"), 1);
        sim.Items.Drop(At(14, 12), Catalog.Item("war_axe"), 1);
        sim.Items.Drop(At(12, 14), Catalog.Item("plate_armor"), 1);
        sim.Items.Drop(At(12, 16), Catalog.Item("padded_jerkin"), 1);
        sim.Items.Drop(At(16, 14), Catalog.Item("iron_shield"), 1);
        sim.Commands.Execute(new SetDrafted(c.Id, true));
        Run(sim, 900);
        Assert.Equal(Catalog.Item("war_axe"), c.Weapon); // the better weapon for a crowd
        Assert.Equal(Catalog.Item("plate_armor"), c.Armour);
        Assert.Null(c.Shield);                            // no shield with a two-handed axe
        Assert.Equal(1, sim.Items.Totals()[Catalog.Item("sword").Index]); // the lesser pieces are left lying about
        Assert.Equal(ColonistTask.Rally, c.Task);
        // Sent somewhere, it marches there; stood down, it goes back to work keeping its gear.
        sim.Commands.Execute(new SquadMove(At(25, 25)));
        Run(sim, 400);
        Assert.Equal(At(25, 25), c.Position);
        sim.Commands.Execute(new SetDrafted(c.Id, false));
        Run(sim, 5);
        Assert.NotEqual(ColonistTask.Rally, c.Task);
        Assert.Equal(Catalog.Item("war_axe"), c.Weapon);
    }

    [Fact]
    public void Death_DropsGear_AndLeavesTheFamily()
    {
        var sim = Flat(32);
        var a = sim.AddColonist("A", At(10, 10));
        var b = sim.AddColonist("B", At(11, 10));
        a.Spouse = b;
        b.Spouse = a;
        a.PutOn(sim, Catalog.Item("spear"));
        sim.QueueDeath(a, "A has died");
        sim.Step();
        Assert.DoesNotContain(a, sim.Colonists);
        Assert.Null(b.Spouse);
        Assert.Equal(1, sim.Deaths);
        Assert.True(sim.Items.Totals()[Catalog.Item("spear").Index] == 1);
    }

    [Fact]
    public void Commands_OnlyDraftYourOwnColonists()
    {
        var sim = Flat(32);
        sim.AddFaction("Ironvale");
        var theirs = sim.AddColonist("Theirs", At(5, 5), faction: 1);
        Assert.Contains("another colony", sim.Commands.Execute(new SetDrafted(theirs.Id, true)));
        Assert.False(theirs.Drafted);
        sim.Commands.Execute(new SetDrafted(-1, true) { Player = 1 });
        Assert.True(theirs.Drafted);
    }

    /// <summary>A generated world with a fight on: the snapshot loads mid-battle and plays on identically.</summary>
    /// <summary>A generated world with a squad drafted and marching: the snapshot loads and plays on identically.</summary>
    [Fact]
    public void ASnapshotWithASquadOut_PlaysOnIdentically()
    {
        var settings = new GameSettings(Seed: 3, Width: 96, Depth: 96, Height: 48, Colonists: 6, Colonies: 1);
        var sim = settings.Create();
        var home = sim.Colonists[0].Position;
        TilePos? site = null;
        for (int r = 14; r < 30 && site is null; r++)
        {
            var p = new TilePos(home.X + r, home.Y, sim.World.SurfaceLevel(home.X + r, home.Y) + 1);
            if (Navigation.Movement.IsStandable(sim.World, p) && sim.Connectivity.Connected(p, home)) site = p;
        }
        Assert.NotNull(site);
        foreach (var c in sim.Colonists.Take(3)) c.PutOn(sim, Catalog.Item("spear"));
        sim.Commands.Execute(new SetDrafted(-1, true));
        sim.Commands.Execute(new SquadMove(site!.Value));
        Run(sim, 60);

        var copy = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(copy));
        for (int i = 1; i <= 1000; i++)
        {
            sim.Step();
            copy.Step();
            if (i % 100 == 0) Assert.True(StateHash.Compute(sim) == StateHash.Compute(copy), $"apart at tick {sim.Tick}");
        }
    }
}
