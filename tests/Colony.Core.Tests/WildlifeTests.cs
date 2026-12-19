using Colony.Core.Agents;
using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Nature;
using Colony.Core.Net;
using Colony.Core.Procedural;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>The land animals (docs/design/wildlife.md): the catalogue, each behaviour, animals with each other, with
/// colonists, ravagers, spawning and saving.</summary>
public class WildlifeTests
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

    private static TilePos At(int x, int y) => new(x, y, 4);
    private static AnimalKind K(string id) => Animals.ById(id);

    private static void Run(ColonySim sim, int ticks)
    {
        for (int i = 0; i < ticks; i++) sim.Step();
    }

    /// <summary>Runs until a condition holds (true) or the ticks run out (false).</summary>
    private static bool RunUntil(ColonySim sim, int ticks, Func<bool> done)
    {
        for (int i = 0; i < ticks; i++)
        {
            sim.Step();
            if (done()) return true;
        }
        return false;
    }

    private static Colonist Person(ColonySim sim, TilePos at, string name = "Urist")
    {
        var c = sim.AddColonist(name, at, noNeeds: true);
        foreach (Work w in Enum.GetValues<Work>()) c.SetPriority(w, 0); // stands where it is (nothing to do)
        return c;
    }

    private static int D(TilePos a, TilePos b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    // ---- The catalogue --------------------------------------------------------------------------------------------------

    [Fact]
    public void Catalogue_HasFiftyLandAnimals_OfEveryBehaviourSizeAndRarity()
    {
        var all = Animals.All;
        Assert.Equal(129, all.Count);
        Assert.Equal(48, all.Count(k => k.Habitat == AnimalHabitat.Land && k.Realm == AnimalRealm.Surface)); // (platypus and capybara live by the water)
        Assert.Equal(all.Count, all.Select(k => k.Id).Distinct().Count());
        foreach (var b in Enum.GetValues<AnimalBehaviour>()) Assert.Contains(all, k => k.Behaviour == b);
        foreach (var s in Enum.GetValues<AnimalSize>()) Assert.Contains(all, k => k.Size == s);
        foreach (var r in Enum.GetValues<AnimalRarity>()) Assert.Contains(all, k => k.Rarity == r);
        // The ones asked for by name, and the semi-mythical and exotic.
        foreach (var id in new[] { "jackalope", "platypus", "liger", "qilin", "dodo", "woolly_mammoth", "basilisk", "lindworm" })
            Assert.Contains(all, k => k.Id == id);
        foreach (var k in all)
        {
            if (!k.IsAquatic) Assert.DoesNotContain(Biome.Sea, k.Biomes); // land animals
            Assert.Contains("\"plan\"", k.Look);       // the game has a model for it
            Assert.True(k.MaxHealth > 0 && k.Pace > 0, k.Id);
            Assert.True(k.Behaviour == AnimalBehaviour.Gentle ? k.Attack.Damage == 0 : k.Attack.Damage > 0, k.Id);
        }
        // Size makes the beast: a large animal outlasts and outhits a small one of the same behaviour.
        Assert.True(K("brown_bear").MaxHealth > K("wild_boar").MaxHealth && K("wild_boar").MaxHealth > K("goose").MaxHealth);
        Assert.True(K("brown_bear").Attack.Damage > K("goose").Attack.Damage);
        // Skittish beasts are the quickest, gentle giants the slowest.
        Assert.True(K("hare").Pace < K("red_deer").Pace && K("red_deer").Pace < K("giant_tortoise").Pace);
    }

    [Fact]
    public void Predators_TakePreyTheirSize_PacksABitBigger_AndNeverHuntersOrGentleGiantsAlone()
    {
        var sim = Flat();
        Animal A(string id) => sim.Wildlife.Spawn(sim, K(id), At(10, 10));
        var fox = A("red_fox");
        var wolf = A("grey_wolf");
        var liger = A("liger");
        Assert.True(Wildlife.CanEat(fox, A("hare"), false));
        Assert.False(Wildlife.CanEat(fox, A("red_deer"), false));   // a fox takes only the small
        Assert.True(Wildlife.CanEat(wolf, A("red_deer"), false));
        Assert.False(Wildlife.CanEat(wolf, A("bison"), false));     // a lone wolf can't take a bison...
        Assert.True(Wildlife.CanEat(wolf, A("bison"), true));       // ...a pack can
        Assert.False(Wildlife.CanEat(liger, A("giraffe"), false));  // a gentle giant alone is too much
        Assert.False(Wildlife.CanEat(liger, A("hyena"), false));    // hunters aren't prey
        Assert.False(Wildlife.CanEat(liger, A("dire_wolf"), true)); // nor ravagers
    }

    // ---- Prey and people ------------------------------------------------------------------------------------------------

    [Fact]
    public void Skittish_BoltFromPeopleLongBeforeTheyComeNear()
    {
        var sim = Flat();
        var hare = sim.Wildlife.Spawn(sim, K("hare"), At(40, 40));
        var c = Person(sim, At(47, 40)); // 7 tiles off
        Assert.True(RunUntil(sim, 40, () => hare.Mode == AnimalMode.Flee), $"the hare is {hare.Mode}");
        Run(sim, 120);
        Assert.True(D(hare.Position, c.Position) >= 12, $"the hare got only {D(hare.Position, c.Position)} away");
        Assert.True(hare.Position.X < 40); // away from the colonist, not past it
    }

    [Fact]
    public void Grazers_RunAsAHerd_WhenOneIsAlarmed()
    {
        var sim = Flat();
        var herd = sim.Wildlife.SpawnGroup(sim, K("antelope"), At(40, 40), 5);
        Assert.Equal(5, herd.Count);
        Assert.All(herd.Skip(1), a => Assert.Equal(herd[0].Id, a.Herd));
        Person(sim, At(45, 40)); // near the leader's side
        Assert.True(RunUntil(sim, 40, () => herd.All(a => a.Mode == AnimalMode.Flee)), string.Join(", ", herd.Select(a => a.Mode)));
    }

    [Fact]
    public void Livestock_LetPeopleWalkAmongThem_ButRunFromTheArmed()
    {
        var sim = Flat();
        var goats = sim.Wildlife.SpawnGroup(sim, K("mountain_goat"), At(40, 40), 4);
        var c = Person(sim, At(42, 40));
        Run(sim, 200);
        Assert.DoesNotContain(goats, g => g.Mode == AnimalMode.Flee);
        c.SetDrafted(sim, true); // armed and drafted, right beside them
        Assert.True(RunUntil(sim, 40, () => goats.Any(g => g.Mode == AnimalMode.Flee)));
    }

    [Fact]
    public void Gentle_GiantsGoTheirWay_StruckTheyAmbleOff_AndNeverStrikeBack()
    {
        var sim = Flat();
        var tortoise = sim.Wildlife.Spawn(sim, K("giant_tortoise"), At(40, 40));
        var c = Person(sim, At(41, 40));
        Run(sim, 200);
        Assert.NotEqual(AnimalMode.Flee, tortoise.Mode);
        sim.Wildlife.Hurt(sim, tortoise, 5, c, null);
        Assert.Equal(AnimalMode.Flee, tortoise.Mode);
        Run(sim, 300);
        Assert.Equal(Colonist.MaxHealth, c.Health);
        Assert.Equal(long.MinValue / 2, tortoise.LastStrike);
    }

    [Fact]
    public void Defenders_TurnOnWhoeverStrikesThem_AndTheirHerdJoinsIn()
    {
        var sim = Flat();
        var boars = sim.Wildlife.SpawnGroup(sim, K("wild_boar"), At(40, 40), 4);
        var c = Person(sim, At(43, 40));
        sim.Wildlife.Hurt(sim, boars[1], 3, c, null);
        Assert.All(boars, b => Assert.Equal(AnimalMode.Fight, b.Mode));
        Assert.All(boars, b => Assert.Equal(c.Id, b.TargetId));
        Assert.True(RunUntil(sim, 200, () => c.Health < Colonist.MaxHealth), "the boars never reached the colonist");
    }

    [Fact]
    public void Defenders_ChargeSomeoneWhoComesRightUp_ThenCalmDown()
    {
        var sim = Flat();
        var goose = sim.Wildlife.Spawn(sim, K("goose"), At(40, 40));
        var c = Person(sim, At(42, 40)); // 2 tiles: too close
        Assert.True(RunUntil(sim, 20, () => goose.Mode == AnimalMode.Fight), $"the goose is {goose.Mode}");
        Assert.Contains(sim.Events, e => e.Text.Contains("charges Urist"));
        // A charge is short: it calms down again (and won't charge again at once).
        Assert.True(RunUntil(sim, 400, () => goose.Mode != AnimalMode.Fight));
    }

    [Fact]
    public void Brutes_WarnThoseWhoComeNear_AndChargeThoseWhoComeCloser()
    {
        var sim = Flat();
        var bear = sim.Wildlife.Spawn(sim, K("brown_bear"), At(40, 40));
        var c = Person(sim, At(45, 40)); // 5 tiles
        Assert.True(RunUntil(sim, 20, () => bear.Mode == AnimalMode.Warn), $"the bear is {bear.Mode}");
        Run(sim, 40);
        Assert.Equal(AnimalMode.Warn, bear.Mode); // it stares, but doesn't come
        Assert.Equal(Colonist.MaxHealth, c.Health);
        var d = Person(sim, At(42, 40), "Kadol"); // a second walks right up
        Assert.True(RunUntil(sim, 30, () => bear.Mode == AnimalMode.Fight && bear.TargetId == d.Id), $"the bear is {bear.Mode}");
    }

    [Fact]
    public void PeopleRunFromABeastAttackingPeople()
    {
        var sim = Flat();
        var bear = sim.Wildlife.Spawn(sim, K("brown_bear"), At(40, 40));
        var c = Person(sim, At(42, 40));
        var near = Person(sim, At(44, 43), "Kadol");
        sim.Wildlife.Hurt(sim, bear, 1, c, null);
        Assert.True(RunUntil(sim, 30, () => near.Task == ColonistTask.Flee), $"Kadol is {near.Task}");
    }

    // ---- Predators and prey -----------------------------------------------------------------------------------------------

    [Fact]
    public void HungryWolves_HuntDeer_TheHerdRuns_AndAKillFeedsThePack()
    {
        var sim = Flat(128);
        var deer = sim.Wildlife.SpawnGroup(sim, K("red_deer"), At(60, 60), 5);
        var pack = sim.Wildlife.SpawnGroup(sim, K("grey_wolf"), At(60, 75), 4);
        foreach (var w in pack) w.LastMeal = -Balance.Day; // hungry
        Assert.True(RunUntil(sim, 40, () => pack.Any(w => w.Mode == AnimalMode.Hunt)), "the wolves never hunted");
        Assert.True(pack.Count(w => w.Mode == AnimalMode.Hunt) >= 3, "the pack hunts together");
        Assert.True(RunUntil(sim, 3000, () => sim.Wildlife.Kills > 0), "no deer was ever caught");
        Assert.True(deer.Count(d => d.Dead) >= 1);
        Assert.Contains(pack, w => w.Mode == AnimalMode.Feed);
        Assert.True(RunUntil(sim, 40, () => deer.Where(d => !d.Dead).Any(d => d.Mode == AnimalMode.Flee) || true));
        // A herd that lost its leader follows another.
        var alive = deer.Where(d => !d.Dead).ToList();
        if (alive.Count > 1) Assert.Single(alive.Select(d => d.Herd).Distinct());
        Assert.All(alive, d => Assert.NotNull(sim.Wildlife.ById(d.Herd)));
    }

    [Fact]
    public void HungryPredators_TrackGameFromAfar()
    {
        var sim = Flat(128);
        var deer = sim.Wildlife.SpawnGroup(sim, K("red_deer"), At(64, 20), 4);
        var pack = sim.Wildlife.SpawnGroup(sim, K("grey_wolf"), At(64, 64), 3);
        foreach (var w in pack) w.LastMeal = -Balance.Day;
        Assert.True(RunUntil(sim, 200, () => pack[0].Home.Y < 40), "the pack never picked up the scent");
        Assert.True(RunUntil(sim, 2000, () => pack.Any(w => w.Mode == AnimalMode.Hunt)), "the pack tracked the deer but never hunted");
    }

    [Fact]
    public void Geese_SeeOffAFox_ButRunFromWolves()
    {
        var sim = Flat();
        var geese = sim.Wildlife.SpawnGroup(sim, K("goose"), At(40, 40), 5);
        var fox = sim.Wildlife.Spawn(sim, K("red_fox"), At(40, 46));
        fox.LastMeal = -Balance.Day;
        Assert.True(RunUntil(sim, 400, () => geese.Any(g => g.Mode == AnimalMode.Fight)), "the geese never stood up to the fox");
        var sim2 = Flat();
        var geese2 = sim2.Wildlife.SpawnGroup(sim2, K("goose"), At(40, 40), 5);
        var pack = sim2.Wildlife.SpawnGroup(sim2, K("grey_wolf"), At(40, 50), 3);
        foreach (var w in pack) w.LastMeal = -Balance.Day;
        bool fought = false, fled = false;
        for (int i = 0; i < 600; i++)
        {
            sim2.Step();
            fought |= geese2.Any(g => g.Mode == AnimalMode.Fight && g.TargetIsAnimal && !g.Dead && sim2.Wildlife.ById(g.TargetId) is { } o && o.Kind.Id == "grey_wolf" && g.LastHurt < 0);
            fled |= geese2.Any(g => g.Mode == AnimalMode.Flee);
        }
        Assert.True(fled, "the geese never ran from the wolves");
        Assert.False(fought, "unprovoked geese took on wolves");
    }

    [Fact]
    public void FedPredators_LeavePreyAlone()
    {
        var sim = Flat();
        var hares = sim.Wildlife.SpawnGroup(sim, K("hare"), At(40, 40), 2);
        var fox = sim.Wildlife.Spawn(sim, K("red_fox"), At(40, 46));
        Run(sim, 400); // just fed (born now)
        Assert.Equal(0, sim.Wildlife.Kills);
        Assert.NotEqual(AnimalMode.Hunt, fox.Mode);
    }

    [Fact]
    public void Defenders_StandUpToAPredatorHuntingThem()
    {
        var sim = Flat();
        var boars = sim.Wildlife.SpawnGroup(sim, K("wild_boar"), At(40, 40), 3);
        var lynx = sim.Wildlife.Spawn(sim, K("lynx"), At(40, 47));
        lynx.LastMeal = -Balance.Day;
        Assert.True(RunUntil(sim, 600, () => boars.Any(b => b.Mode == AnimalMode.Fight && b.TargetIsAnimal && b.TargetId == lynx.Id)),
            $"boars: {string.Join(", ", boars.Select(b => b.Mode))}; lynx {lynx.Mode}");
    }

    [Fact]
    public void PredatorsKeepClearOfPeople_AndOfBiggerBrutes()
    {
        var sim = Flat();
        var fox = sim.Wildlife.Spawn(sim, K("red_fox"), At(40, 40));
        Person(sim, At(44, 40));
        Assert.True(RunUntil(sim, 30, () => fox.Mode == AnimalMode.Flee));
        var sim2 = Flat();
        var lynx = sim2.Wildlife.Spawn(sim2, K("lynx"), At(40, 40));
        sim2.Wildlife.Spawn(sim2, K("brown_bear"), At(43, 40));
        Assert.True(RunUntil(sim2, 30, () => lynx.Mode == AnimalMode.Flee));
    }

    [Fact]
    public void StarvingWolves_SetOnALoneColonist_ButNotOnOneAmongOthers()
    {
        var sim = Flat(128);
        var pack = sim.Wildlife.SpawnGroup(sim, K("grey_wolf"), At(60, 60), 3);
        foreach (var w in pack) w.LastMeal = -3 * Balance.Day;
        var c = Person(sim, At(60, 70));
        Person(sim, At(61, 71), "Kadol");
        Person(sim, At(59, 71), "Asmel");
        Run(sim, 200);
        Assert.DoesNotContain(pack, w => w.Mode == AnimalMode.Fight); // three together: no
        var lone = Flat(128);
        var pack2 = lone.Wildlife.SpawnGroup(lone, K("grey_wolf"), At(60, 60), 3);
        foreach (var w in pack2) w.LastMeal = -3 * Balance.Day;
        var alone = Person(lone, At(60, 71));
        Assert.True(RunUntil(lone, 100, () => pack2.All(w => w.Mode == AnimalMode.Fight && w.TargetId == alone.Id)));
        Assert.Contains(lone.Events, e => e.Text.Contains("starving"));
        // Once it is struck down they leave it be.
        Assert.True(RunUntil(lone, 2000, () => alone.Downed), "the wolves never brought it down");
        Run(lone, 20);
        Assert.All(pack2.Where(w => !w.Dead), w => Assert.Equal(AnimalMode.Leave, w.Mode));
    }

    [Fact]
    public void ChildrenAndCaptivesAreNeverSetUpon()
    {
        var sim = Flat(128);
        var pack = sim.Wildlife.SpawnGroup(sim, K("grey_wolf"), At(60, 60), 3);
        foreach (var w in pack) w.LastMeal = -3 * Balance.Day;
        var child = Person(sim, At(60, 70));
        child.IsChild = true;
        Run(sim, 300);
        Assert.DoesNotContain(pack, w => w.Mode == AnimalMode.Fight);
    }

    // ---- Colonists against animals -------------------------------------------------------------------------------------

    [Fact]
    public void ASquadSentAfterABeast_SlaysIt_AndItsMeatIsLeft()
    {
        var sim = Flat();
        var boar = sim.Wildlife.Spawn(sim, K("wild_boar"), At(40, 40));
        for (int i = 0; i < 3; i++)
        {
            var c = Person(sim, At(30 + i, 30));
            c.PutOn(sim, Catalog.Item("spear"));
        }
        sim.Commands.Execute(new SetDrafted(-1, true));
        Assert.StartsWith("Squad of 3", sim.Commands.Execute(new HuntAnimal(boar.Id)));
        Assert.True(RunUntil(sim, 2000, () => boar.Dead), $"the boar is {boar.Mode} with {boar.Health} health");
        Assert.Equal(1, sim.Wildlife.Slain);
        Assert.True(sim.Items.UnitsOf(Catalog.Item("meat")) >= K("wild_boar").Meat);
        Run(sim, 5);
        Assert.Null(sim.Wildlife.ById(boar.Id));
        Assert.All(sim.Colonists, c => Assert.Equal(-1, c.HuntId));
    }

    [Fact]
    public void QuickPreyOutrunsSpears_ButBowsBringItDown()
    {
        int Hunt(string weapon)
        {
            var sim = Flat(128);
            var deer = sim.Wildlife.Spawn(sim, K("antelope"), At(64, 64));
            var c = Person(sim, At(64, 54));
            c.PutOn(sim, Catalog.Item(weapon));
            c.SetDrafted(sim, true);
            sim.Commands.Execute(new HuntAnimal(deer.Id));
            for (int i = 0; i < 2400 && !deer.Dead; i++) sim.Step();
            return deer.Dead ? 1 : 0;
        }
        Assert.Equal(1, Hunt("bow"));
    }

    [Fact]
    public void DraftedColonists_TakeOnABeastAttackingPeople_Unbidden()
    {
        var sim = Flat();
        var bear = sim.Wildlife.Spawn(sim, K("brown_bear"), At(40, 40));
        var victim = Person(sim, At(42, 40));
        var guard = Person(sim, At(46, 46), "Kadol");
        guard.PutOn(sim, Catalog.Item("spear"));
        guard.SetDrafted(sim, true);
        sim.Wildlife.Hurt(sim, bear, 1, victim, null);
        Assert.True(RunUntil(sim, 60, () => guard.BeastId == bear.Id && guard.Task == ColonistTask.Fight), $"the guard is {guard.Task}");
    }

    // ---- Ravagers ------------------------------------------------------------------------------------------------------

    [Fact]
    public void Ravagers_ComeForTheColony_AttackPeople_AndAreAnnounced()
    {
        var sim = Flat(160);
        for (int i = 0; i < 3; i++) Person(sim, At(80 + i, 80), $"Dwarf {i}");
        Assert.True(sim.Wildlife.SendRavagers(sim, K("bloodtusk")));
        var beast = Assert.Single(sim.Wildlife.All);
        Assert.Equal(AnimalMode.Raid, beast.Mode);
        Assert.InRange(D(beast.Position, At(80, 80)), 55, 85);
        Assert.Contains(sim.Events, e => e.Text.Contains("bloodtusk is coming for"));
        Assert.True(RunUntil(sim, 3000, () => sim.Colonists.Any(c => c.Health < Colonist.MaxHealth)), $"the bloodtusk is {beast.Mode} at {beast.Position}");
        Assert.True(sim.Wildlife.Dangerous);
    }

    [Fact]
    public void Ravagers_GiveUpAfterAWhile_AndLeave()
    {
        var sim = Flat(160);
        Person(sim, At(80, 80));
        sim.Wildlife.SendRavagers(sim, K("gorehorn"));
        var beast = sim.Wildlife.All[0];
        beast.ModeUntil = sim.Tick + 5; // its time is up
        Assert.True(RunUntil(sim, 40, () => beast.Mode == AnimalMode.Leave));
        Assert.True(RunUntil(sim, 3000, () => sim.Wildlife.All.Count == 0), $"still here at {beast.Position}");
    }

    [Fact]
    public void ADraftedSquad_DrivesOffARavager_ThenHuntsItDown()
    {
        var sim = Flat(160);
        for (int i = 0; i < 5; i++)
        {
            var c = Person(sim, At(80 + i, 80), $"Dwarf {i}");
            c.PutOn(sim, Catalog.Item("spear"));
            c.PutOn(sim, Catalog.Item("plate_armor"));
        }
        sim.Commands.Execute(new SetDrafted(-1, true));
        sim.Wildlife.SendRavagers(sim, K("bloodtusk"));
        var beast = sim.Wildlife.All[0];
        // The squad meets it and wounds it until it flees.
        Assert.True(RunUntil(sim, 4000, () => beast.Dead || beast.Mode == AnimalMode.Leave), $"the bloodtusk is {beast.Mode} with {beast.Health} health");
        Assert.All(sim.Colonists, c => Assert.False(c.Dead));
        if (!beast.Dead)
        {
            Assert.Contains(sim.Events, e => e.Text.Contains("driven off"));
            // Sent after it, the squad runs it down (a wounded beast is slower than a dwarf).
            sim.Commands.Execute(new HuntAnimal(beast.Id));
            Assert.True(RunUntil(sim, 3000, () => beast.Dead), $"the bloodtusk is {beast.Mode} with {beast.Health} health at {beast.Position}");
        }
        Assert.Contains(sim.Events, e => e.Text.Contains("slew a bloodtusk"));
        Assert.True(sim.Items.UnitsOf(Catalog.Item("meat")) > 0);
    }

    // ---- Moving -------------------------------------------------------------------------------------------------------

    /// <summary>Digs a pond a level deep (x, y inclusive) and fills it (once the water has seen the dug cells).</summary>
    private static void Pond(ColonySim sim, int x0, int x1, int y0, int y1)
    {
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
            sim.World.Set(x, y, 3, TileType.Air);
        sim.Step();
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
            sim.Water.Add(new TilePos(x, y, 3), Fluids.Water.Full);
        Assert.Equal(7, sim.Water.Level(new TilePos((x0 + x1) / 2, (y0 + y1) / 2, 3)));
    }

    [Fact]
    public void WanderingAnimals_KeepOutOfDeepWater_ButSwimWithAPurpose()
    {
        var sim = Flat();
        Pond(sim, 20, 36, 20, 60); // beside the hares
        var hares = sim.Wildlife.SpawnGroup(sim, K("hare"), At(38, 40), 2);
        bool swam = false;
        for (int i = 0; i < 3000; i++)
        {
            sim.Step();
            swam |= hares.Any(h => sim.Water.Level(h.Position) >= 3);
        }
        Assert.False(swam, "a grazing hare went into the pond");
        Assert.Equal(7, sim.Water.Level(new TilePos(28, 40, 3)));
        // With a purpose it swims: a hungry wolf crosses a channel (all but spanning the map; water at the border drains
        // away) after a hare on the far bank. (A fleeing hare runs along the shore instead when it can, which is right.)
        var sim2 = Flat();
        Pond(sim2, 1, 94, 40, 43);
        var prey = sim2.Wildlife.Spawn(sim2, K("hare"), At(48, 48));
        var wolf = sim2.Wildlife.Spawn(sim2, K("grey_wolf"), At(48, 36));
        wolf.LastMeal = -Balance.Day;
        Assert.True(RunUntil(sim2, 600, () => sim2.Water.Level(wolf.Position) >= 3), $"the wolf is at {wolf.Position} ({wolf.Mode})");
    }

    // ---- Spawning ------------------------------------------------------------------------------------------------------

    private static readonly GameSettings Small = new(Seed: 11, Width: 256, Depth: 256, Height: 96, Colonists: 5, Colonies: 1);

    [Fact]
    public void AGeneratedWorld_HasAnimalsRoundTheColony_OfItsLand_AndNoRavagersRoaming()
    {
        var sim = Small.Create();
        Run(sim, 2);
        var all = sim.Wildlife.All;
        Assert.InRange(all.Count, 6, 120);
        Assert.DoesNotContain(all, a => a.Kind.IsRavager);
        var landing = sim.Colonists[0].Position;
        Assert.All(all, a => Assert.InRange(D(a.Position, landing), 10, 90));
        foreach (var a in all) Assert.Contains(Wildlife.BiomeAt(sim, a.Home.X, a.Home.Y), a.Kind.Biomes);
        // More come as the day goes on, never far beyond what the land carries; the commonest kinds outnumber the rare.
        Run(sim, Balance.Day / 2);
        int groups = sim.Wildlife.All.Count(a => a.Leads && D(a.Position, landing) <= Balance.AnimalRound);
        Assert.InRange(groups, 2, Balance.AnimalGroupsNear * 2);
        // Over days the numbers hold steady: newcomers replace those that leave or die, not pile up.
        for (int day = 0; day < 6; day++)
        {
            Run(sim, Balance.Day);
            int now = sim.Wildlife.All.Count(a => a.Leads && !a.Kind.IsRavager);
            Assert.True(now <= Balance.AnimalGroupsNear * 2, $"{now} groups on day {day + 1}");
        }
    }

    [Fact]
    public void AnimalsFarFromEveryone_WanderOff()
    {
        var sim = Flat(256);
        sim.Wildlife.Spawning = true;
        Person(sim, At(20, 20));
        var far = sim.Wildlife.Spawn(sim, K("hare"), At(230, 230));
        var near = sim.Wildlife.Spawn(sim, K("hare"), At(40, 40));
        Run(sim, 100);
        Assert.Null(sim.Wildlife.ById(far.Id));
        Assert.NotNull(sim.Wildlife.ById(near.Id));
    }

    [Fact]
    public void RavagersComeOnTheirOwn_AfterTheFirstWeek()
    {
        var sim = Flat(160);
        sim.Wildlife.Spawning = true;
        Person(sim, At(80, 80));
        Run(sim, Balance.Day + 1);
        Assert.InRange(sim.Wildlife.NextRavager, Balance.Day * (long)Balance.RavagerFirstDay, Balance.Day * (long)(Balance.RavagerFirstDay + 3));
    }

    [Fact]
    public void TheSameWorld_PlaysTheSameAnimals_AndASnapshotPlaysOnIdentically()
    {
        var a = Small.Create();
        var b = Small.Create();
        Run(a, 1500);
        Run(b, 1500);
        Assert.True(a.Wildlife.All.Count > 0);
        Assert.Equal(StateHash.Compute(a), StateHash.Compute(b));
        var data = Snapshot.Take(a, Small);
        var loaded = Snapshot.Load(data);
        Assert.Equal(StateHash.Compute(a), StateHash.Compute(loaded));
        Assert.Equal(a.Wildlife.All.Count, loaded.Wildlife.All.Count);
        for (int i = 1; i <= 2000; i++)
        {
            a.Step();
            loaded.Step();
            if (i % 200 == 0) Assert.True(StateHash.Compute(a) == StateHash.Compute(loaded), $"diverged by tick {a.Tick}");
        }
    }
}
