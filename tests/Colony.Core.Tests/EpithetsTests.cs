using Colony.Core.Agents;
using Colony.Core.Commands;
using Colony.Core.Lore;
using Colony.Core.Net;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>Epithets (<see cref="Epithets"/>) and heraldry (<see cref="Heraldry"/>): docs/design/culture.md, section 2.</summary>
public class EpithetsTests
{
    private static ColonySim Field()
    {
        var w = new VoxelWorld(64, 64, 16);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 64; x++)
            w.Set(x, y, z, TileType.Stone);
        var sim = new ColonySim(w);
        sim.Factions[0].Landing = new TilePos(2, 32, 0);
        sim.Factions[0].Folk.ArrivalsCome = false;
        return sim;
    }

    private static void Run(ColonySim sim, int ticks)
    {
        for (int i = 0; i < ticks; i++) sim.Step();
    }

    private static void StandUp(ColonySim sim, Colonist c)
    {
        for (int i = 0; i < 4000 && c.Downed; i++) sim.Step();
        Assert.False(c.Downed);
    }

    [Fact]
    public void BlowsTakenAndLived_MakeTheIronclad_AndOnlyThen()
    {
        var sim = Field();
        var c = sim.AddColonist("Brannoc Tallow", new TilePos(10, 10, 4));
        c.NoNeeds = true;
        Run(sim, 2);
        c.Constitution = Constitution.Average; // (no outlier: blows of 25 never fell it)
        for (int i = 0; i < 8; i++)
        {
            for (int k = 0; k < 4; k++)
            {
                c.TakeHit(sim, 25, "a test", doom: -1, type: DamageType.Stab);
                Assert.False(c.Downed);
                if (i < 7 || k < 3) Assert.Equal("", c.Epithet); // short of 800: a bruising life, not a legend
                c.Health = Colonist.MaxHealth;
            }
        }
        Assert.Equal("ironclad", c.Epithet);
        Assert.Equal("the Ironclad", Epithets.Of(sim, c));
        Assert.Equal("Brannoc Tallow the Ironclad", Epithets.Called(sim, c));
        var naming = sim.Chronicle.All.Last();
        Assert.Equal(ChronicleKind.Epithet, naming.Kind);
        Assert.Equal("The Naming of Brannoc Tallow the Ironclad", naming.Title);
        Assert.Equal(2, naming.Weight);
    }

    [Fact]
    public void FallingAndRising_MakeTheThriceFallen_ThenTheDeathless()
    {
        var sim = Field();
        var c = sim.AddColonist("Ama", new TilePos(10, 10, 4));
        c.NoNeeds = true;
        Run(sim, 2);
        for (int fall = 1; fall <= 6; fall++)
        {
            c.TakeHit(sim, 500, "a test", doom: -1);
            Assert.True(c.Downed);
            StandUp(sim, c);
            Assert.Equal(fall, c.Falls);
            Assert.Equal(fall switch { < 3 => "", < 6 => "thrice_fallen", _ => "deathless" }, c.Epithet);
        }
    }

    [Fact]
    public void AGreaterDeed_ReplacesALesserName_NeverTheOtherWay()
    {
        var sim = Field();
        var c = sim.AddColonist("Ama", new TilePos(10, 10, 4));
        Run(sim, 2);
        Assert.True(sim.Epithets.Grant(sim, c, "chronicler")); // rank 1
        Assert.True(sim.Epithets.Grant(sim, c, "unbroken")); // rank 2 replaces it
        Assert.False(sim.Epithets.Grant(sim, c, "slayer")); // another rank 2 doesn't
        Assert.True(sim.Epithets.Grant(sim, c, "hammerer")); // rank 3
        Assert.False(sim.Epithets.Grant(sim, c, "golden_voice"));
        Assert.Equal("hammerer", c.Epithet);
        Assert.Equal(3, sim.Chronicle.All.Count(e => e.Kind == ChronicleKind.Epithet));
    }

    [Fact]
    public void Epithets_AreSaidInTheColonysWords()
    {
        var sim = Field();
        var c = sim.AddColonist("Ama", new TilePos(10, 10, 4));
        Run(sim, 2);
        sim.Epithets.Grant(sim, c, "hammerer");
        Assert.Equal("the Hammerer", Epithets.Of(sim, c));
        sim.SetRace(sim.Factions[0], 1);
        Assert.Equal("the Fabricator", Epithets.Of(sim, c));
        sim.SetRace(sim.Factions[0], 2);
        Assert.Equal("the Pearlwright", Epithets.Of(sim, c));
        foreach (var d in Epithets.All)
            for (int race = 0; race < 3; race++) Assert.False(string.IsNullOrWhiteSpace(d.NameIn(race, "")));
        var bane = Epithets.Def("bane")!;
        var ravager = Nature.Animals.All.First(k => k.IsRavager);
        Assert.EndsWith("-Bane", bane.NameIn(0, ravager.Id));
        Assert.DoesNotContain(" ", bane.NameIn(0, ravager.Id));
    }

    [Fact]
    public void Killing_MakesKinslayers_AndAvengers()
    {
        var sim = Field();
        var foes = sim.AddFaction("The Ashkin", new TilePos(60, 32, 0));
        var friend = sim.AddColonist("Ama", new TilePos(10, 10, 4));
        var avenger = sim.AddColonist("Bo", new TilePos(11, 10, 4));
        var killer = sim.AddColonist("Cid", new TilePos(12, 10, 4), faction: foes.Id);
        foreach (var c in new[] { friend, avenger, killer }) c.NoNeeds = true;
        Run(sim, 2);
        avenger.Regard(friend.Id, 40);
        friend.TakeHit(sim, 500, killer.Name, killer.Id, killer.Faction, doom: 100000); // dies of it
        Assert.Equal("kinslayer", killer.Epithet); // a champion of its own race
        Run(sim, 1);
        Assert.True(friend.Dead);
        killer.TakeHit(sim, 500, avenger.Name, avenger.Id, avenger.Faction, doom: 100000);
        Assert.Equal("avenger", avenger.Epithet);
        Assert.Equal(1, avenger.Felled);
    }

    [Fact]
    public void StrikingDownMany_MakesTheSlayer()
    {
        var sim = Field();
        var foes = sim.AddFaction("The Ashkin", new TilePos(60, 32, 0));
        var hero = sim.AddColonist("Bo", new TilePos(11, 10, 4));
        hero.NoNeeds = true;
        Run(sim, 2);
        for (int i = 0; i < Balance.SlayerFelled; i++)
        {
            Assert.Equal("", hero.Epithet);
            var foe = sim.AddColonist($"Cid {i}", new TilePos(12 + i, 12, 4), faction: foes.Id);
            foe.TakeHit(sim, 500, hero.Name, hero.Id, hero.Faction, doom: -1);
        }
        Assert.Equal("slayer", hero.Epithet);
        Assert.Equal("the Slayer", Epithets.Of(sim, hero));
    }

    [Fact]
    public void Epithets_AndTheirCounts_SurviveASnapshot()
    {
        var settings = new GameSettings(Seed: 8, Width: 96, Depth: 96, Height: 48, Colonists: 4, Colonies: 1);
        var sim = settings.Create();
        Run(sim, 3);
        var c = sim.Colonists.First(x => !x.IsFolk);
        c.TakeHit(sim, 30, "a test", doom: -1);
        sim.Epithets.Grant(sim, c, "bane", Nature.Animals.All.First(k => k.IsRavager).Id);
        sim.Factions[0].Banner = new Banner(1, 5, 6, 2, 7);
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        var copy = loaded.Colonists.First(x => x.Id == c.Id);
        Assert.Equal((c.Epithet, c.EpithetArg, c.Wounds), (copy.Epithet, copy.EpithetArg, copy.Wounds));
        Assert.Equal(sim.Factions[0].Banner, loaded.Factions[0].Banner);
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
    }

    // ---- Heraldry -------------------------------------------------------------------------------------------------------

    [Fact]
    public void RolledBanners_AreValid_MetalOnColour_AndDiffer()
    {
        var seen = new HashSet<Banner>();
        for (int f = 0; f < 40; f++)
        {
            var b = Heraldry.Roll(1234, f);
            Assert.True(Heraldry.Valid(b));
            if (b.Division != 0) Assert.NotEqual(Heraldry.Tinctures[b.Field].Metal, Heraldry.Tinctures[b.Second].Metal);
            Assert.NotEqual(Heraldry.Tinctures[b.Field].Metal, Heraldry.Tinctures[b.Ink].Metal);
            seen.Add(b);
        }
        Assert.True(seen.Count > 30);
        Assert.Equal(Heraldry.Roll(1234, 3), Heraldry.Roll(1234, 3)); // a hash, not a dice roll
    }

    [Fact]
    public void ABanner_IsPaintedAndBlazoned_InItsRacesCharges()
    {
        var b = new Banner(Field: 0, Division: 1, Second: 6, Charge: 0, Ink: 3); // per pale red and gold, a black charge
        Assert.Equal("Per pale red and gold, an anvil black", Heraldry.Blazon(b, 0));
        Assert.Equal("Per pale red and gold, a star black", Heraldry.Blazon(b, 1));
        Assert.Equal("Per pale red and gold, a wave black", Heraldry.Blazon(b, 2));
        Assert.Equal(-1, Heraldry.Paint(b, 0, 0.02f, 0.98f)); // the corner below the curve is off the shield
        Assert.Equal(0, Heraldry.Paint(b, 0, 0.05f, 0.05f)); // the dexter chief: the field
        Assert.Equal(6, Heraldry.Paint(b, 0, 0.95f, 0.05f)); // the sinister side: the second
        bool inked = false;
        for (float v = 0; v < 1; v += 0.02f)
        for (float u = 0; u < 1; u += 0.02f)
            inked |= Heraldry.Paint(b, 0, u, v) == 3;
        Assert.True(inked);
        Assert.Equal(Heraldry.ChargeCount, Enumerable.Range(0, Heraldry.ChargeCount).Select(i => Heraldry.ChargeOf(1, i).Name).Distinct().Count());
        for (int d = 0; d < Heraldry.DivisionCount; d++)
            Assert.DoesNotContain("{", Heraldry.Blazon(b with { Division = (byte)d }, 0));
    }

    [Fact]
    public void SetBanner_ChangesTheIssuersBanner_AndRefusesNonsense()
    {
        var sim = Field();
        var b = new Banner(2, 8, 7, 4, 6);
        Assert.Contains("flies a new banner", new SetBanner(b).Apply(sim));
        Assert.Equal(b, sim.Factions[0].Banner);
        Assert.Equal("No such banner", new SetBanner(b with { Charge = 200 }).Apply(sim));
        Assert.Equal(b, sim.Factions[0].Banner);
    }
}
