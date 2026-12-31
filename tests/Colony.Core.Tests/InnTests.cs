using Colony.Core.Agents;
using Colony.Core.Civs;
using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Lore;
using Colony.Core.Navigation;
using Colony.Core.Net;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>The inn (<see cref="Inn"/>; docs/design/culture.md, The Inn): the mead hall's performers, instruments and
/// revelry, which need no outsiders, and the doors a colony may open to travellers who tell what they know.</summary>
public class InnTests
{
    /// <summary>A flat field (ground at level 4), no colonists, and a mead hall with a long table and two crates.</summary>
    private static (ColonySim Sim, Room Hall) Field()
    {
        var w = new VoxelWorld(96, 64, 16);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 96; x++)
            w.Set(x, y, z, TileType.Stone);
        var sim = new ColonySim(w);
        sim.Factions[0].Landing = new TilePos(2, 32, 0);
        sim.Rooms.InstantBuild = true;
        sim.Factions[0].Folk.ArrivalsCome = false;
        sim.Rooms.Paint(Catalog.CultureById("meadhall").Room, new TilePos(40, 10, 4), new TilePos(46, 16, 4), 0);
        sim.Step();
        var hall = sim.Rooms.RoomAt(new TilePos(40, 10, 4))!;
        Assert.NotNull(sim.Rooms.Place(Catalog.Part("meadhall.long_table"), new TilePos(41, 11, 4), false));
        Assert.NotNull(sim.Rooms.Place(PartType.InputCrate, new TilePos(45, 15, 4), false));
        Assert.NotNull(sim.Rooms.Place(PartType.InputCrate, new TilePos(45, 13, 4), false));
        sim.Step();
        return (sim, hall);
    }

    /// <summary>A generated world with peoples at peace and a mead hall on level ground near the colony.</summary>
    private static (GameSettings Settings, ColonySim Sim, Room Hall) World(int seed = 31)
    {
        var settings = new GameSettings(Seed: seed, Width: 256, Depth: 256, Height: 96, Colonists: 3, Colonies: 1)
            { Civs = new CivSettings(3, CivDifficulty.Peaceful, CivHistory.Young, Wild: 0) };
        var sim = settings.Create();
        sim.NeedsEnabled = false;
        sim.Rooms.InstantBuild = true;
        var from = sim.Colonists.First(c => c.Faction == 0).Position;
        var w = sim.World;
        int component = sim.Connectivity.ComponentOf(from);
        for (int r = 6; r < 60; r++)
        for (int dy = -r; dy <= r; dy++)
        for (int dx = -r; dx <= r; dx++)
        {
            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
            int x0 = from.X + dx, y0 = from.Y + dy;
            if (x0 < 2 || y0 < 2 || x0 + 5 >= w.Width - 2 || y0 + 5 >= w.Depth - 2) continue;
            int top = w.SurfaceLevel(x0, y0);
            bool flat = true;
            for (int y = y0; y <= y0 + 4 && flat; y++)
            for (int x = x0; x <= x0 + 4 && flat; x++)
                flat = w.SurfaceLevel(x, y) == top && Movement.IsStandable(w, new TilePos(x, y, top + 1)) && sim.Rooms.RoomAt(new TilePos(x, y, top + 1)) is null;
            var a = new TilePos(x0, y0, top + 1);
            if (!flat || sim.Connectivity.ComponentOf(a) != component) continue;
            if (sim.Rooms.Paint(Catalog.CultureById("meadhall").Room, a, new TilePos(x0 + 4, y0 + 4, top + 1), 0) <= 0) continue;
            sim.Step();
            var hall = sim.Rooms.RoomAt(a)!;
            Assert.NotNull(sim.Rooms.Place(Catalog.Part("meadhall.long_table"), a.Offset(1, 1, 0), false));
            Assert.NotNull(sim.Rooms.Place(PartType.InputCrate, a.Offset(4, 4, 0), false));
            sim.Step();
            return (settings, sim, hall);
        }
        throw new Xunit.Sdk.XunitException("no level ground for a mead hall");
    }

    private static Colonist Add(ColonySim sim, string name, int x, int y) => sim.AddColonist(name, new TilePos(x, y, 4), noNeeds: true);

    /// <summary>A colonist whose rolled art is <paramref name="art"/> and who performs (added and dropped until one turns up).</summary>
    private static Colonist WithArt(ColonySim sim, Art art, int x, int y)
    {
        for (int i = 0; i < 400; i++)
        {
            var c = Add(sim, $"Performer {i}", x, y);
            if (Inn.ArtOf(c.Id) == art && Inn.Performs(c)) return c;
            sim.Depart(c);
        }
        throw new Xunit.Sdk.XunitException($"no {art} performer rolled");
    }

    /// <summary>On to the next day's turn and the inn's day (the clock moved without stepping the world).</summary>
    private static void NextDay(ColonySim sim)
    {
        sim.SkipTicks(Balance.Day - sim.Tick % Balance.Day);
        sim.Inn.Tick(sim);
    }

    private static FolkSite Site(ColonySim sim, Room hall) => sim.Factions[hall.Faction].Folk.Sites.First(s => s.Room == hall);

    [Fact]
    public void Instruments_AreThreeGoods_NamedPerRace_MadeInWorkshops()
    {
        Assert.Equal(3, Inn.Instruments.Count);
        var horn = Catalog.Item("horn").Def;
        Assert.Equal("Rune-horn", horn.NameIn(0));
        Assert.Equal("Lumen Pipes", horn.NameIn(1));
        Assert.Equal("Reed Flute", horn.NameIn(2));
        Assert.Equal("Anvil Drum", Catalog.Item("drum").Def.NameIn(0));
        Assert.Equal("Resonance Harp", Catalog.Item("harp").Def.NameIn(1));
        Assert.Equal("Shell Koto", Catalog.Item("harp").Def.NameIn(2));
        foreach (var t in Inn.Instruments) Assert.Contains(Catalog.Recipes, r => r.Output == t);
    }

    [Fact]
    public void Performers_AreRolledFromTheirIds_AboutThreeInFive()
    {
        int performers = 0;
        var arts = new HashSet<Art>();
        for (int id = 0; id < 400; id++)
        {
            Assert.Equal(Inn.ArtOf(id), Inn.ArtOf(id));
            Assert.InRange(Inn.GiftOf(id), 0, 100);
            if (Inn.GiftOf(id) >= Balance.PerformerGift) performers++;
            arts.Add(Inn.ArtOf(id));
        }
        Assert.Equal(6, arts.Count);
        Assert.InRange(performers, 200, 280);
    }


    [Fact]
    public void AShow_TeachesItsArt_ByTheCrowd_AndTheKeeperLearnsHospitality()
    {
        var (sim, hall) = Field();
        var alone = WithArt(sim, Art.Dance, 43, 13);
        var watched = WithArt(sim, Art.Dance, 44, 13);
        var keeper = Add(sim, "Keeper", 41, 11);
        sim.Rooms.SetKeeper(hall, keeper.Id);
        sim.Step(); // (their skills rolled)
        int skill = Inn.SkillOf(Art.Dance);
        Assert.Equal(SkillBook.Dancing, skill);
        float a0 = alone.SkillXp(skill);
        sim.Inn.Perform(sim, alone, hall); // to an empty hall
        float lonely = (alone.SkillXp(skill) - a0) / alone.Aptitude(skill);
        for (int i = 0; i < 4; i++) Add(sim, $"Reveller {i}", 41 + i, 14).StageRevel(hall);
        float w0 = watched.SkillXp(skill), k0 = keeper.SkillXp(SkillBook.Hospitality);
        sim.Inn.Perform(sim, watched, hall);
        float crowded = (watched.SkillXp(skill) - w0) / watched.Aptitude(skill);
        Assert.True(crowded > lonely * 5, $"a full house taught {crowded:0.#}, an empty hall {lonely:0.#}");
        Assert.True(keeper.SkillXp(SkillBook.Hospitality) > k0);
        Assert.True(Inn.Skill(watched) >= Inn.GiftOf(watched.Id) * Balance.PerformGiftShare / 100);
    }
    [Fact]
    public void AShow_RaisesRevelry_CountsPractice_AndATaleTeachesThoseWatching()
    {
        var (sim, hall) = Field();
        var teller = WithArt(sim, Art.Story, 43, 13);
        var listener = Add(sim, "Listener", 44, 12);
        var stranger = Add(sim, "Elsewhere", 10, 50);
        var e = sim.Chronicle.Record(sim, 0, ChronicleKind.Folk, "The Slaying of the Basilisk", "A basilisk was slain at the ford", 3, [teller], null)!;
        e.KnownBy.Clear();
        e.KnownBy.Add(teller.Id);
        listener.StageRevel(hall);
        int skill = Inn.Skill(teller);

        string what = sim.Inn.Perform(sim, teller, hall);

        Assert.Contains("the Slaying of the Basilisk", what);
        Assert.Equal(1, sim.Inn.ShowsOf(teller.Id).Shows);
        Assert.Equal(Balance.ShowRevelry + skill / Balance.ShowRevelrySkill, sim.Inn.Revelry(hall.Id));
        Assert.True(e.Knows(listener.Id)); // legends spread to those watching
        Assert.False(e.Knows(stranger.Id));
        Assert.True(Inn.Skill(teller) >= skill);
    }

    [Fact]
    public void AMusician_PlaysTheHallsInstrument_OrSingsWithoutIt()
    {
        var (sim, hall) = Field();
        var player = WithArt(sim, Art.Music, 43, 13);
        var instrument = Inn.Instruments[Inn.InstrumentOf(player.Id)];
        Assert.StartsWith("singing", sim.Inn.Perform(sim, player, hall));
        sim.Items.Drop(new TilePos(45, 15, 4), instrument, 1);
        Assert.Equal(1, Inn.Stored(sim, hall)[Inn.InstrumentOf(player.Id)]);
        Assert.Contains(instrument.Def.NameIn(0).ToLowerInvariant(), sim.Inn.Perform(sim, player, hall));
    }

    [Fact]
    public void Revelry_CheersTheChampionsInItsSphere_AndFadesEachDay()
    {
        var (sim, hall) = Field();
        var near = Add(sim, "Near", 43, 18);
        var far = Add(sim, "Far", 94, 62);
        Assert.Equal(0, sim.Inn.Mood(sim, near));
        sim.Inn.SetRevelry(hall.Id, 100);
        Assert.Equal((double)Balance.RevelryMood, sim.Inn.Mood(sim, near), 4);
        Assert.Equal(0, sim.Inn.Mood(sim, far));
        NextDay(sim);
        Assert.Equal(100 - (int)MathF.Ceiling(100 * Balance.RevelryDecay), sim.Inn.Revelry(hall.Id));
    }

    [Fact]
    public void Instruments_InTheCrates_AddRevelryEachDay_AndAreAskedFor()
    {
        var (sim, hall) = Field();
        Assert.DoesNotContain(hall.HallWants, w => Inn.Instruments.Contains(w.Item));
        sim.Items.Drop(new TilePos(20, 20, 4), Catalog.Item("drum"), 1); // one anywhere in the colony: the hall asks for it
        for (int i = 0; i < 4; i++) sim.Step();
        Assert.Contains(hall.HallWants, w => w.Item == Catalog.Item("drum"));
        sim.Items.Drop(new TilePos(45, 15, 4), Catalog.Item("drum"), 1);
        NextDay(sim);
        Assert.Equal(Balance.InstrumentRevelry, sim.Inn.Revelry(hall.Id));
    }

    [Fact]
    public void AClosedInn_DrawsNoTravellers_AnOpenOneDoes_AndClosingSeesThemOut()
    {
        var (_, sim, hall) = World();
        Assert.True(Site(sim, hall).Built);
        hall.Store = 200;
        sim.Inn.SetRevelry(hall.Id, 100);
        Assert.False(sim.Inn.IsOpen(hall.Id)); // closed until the colony opens it
        for (int d = 0; d < 20; d++) NextDay(sim);
        Assert.Empty(sim.Inn.VisitorsAt(hall.Id));

        var cell = hall.Cells.First();
        Assert.Contains("open to travellers", sim.Commands.Execute(new SetInnOpen(cell, true)));
        int seen = 0;
        for (int d = 0; d < 20 && seen == 0; d++)
        {
            sim.Inn.SetRevelry(hall.Id, 100);
            NextDay(sim);
            seen = sim.Inn.VisitorsAt(hall.Id).Count();
        }
        Assert.True(seen > 0);
        var v = sim.Inn.VisitorsAt(hall.Id).First();
        Assert.Contains(sim.Civs.All, c => c.Name == v.From && !c.Wild);
        Assert.Contains("closed", sim.Commands.Execute(new SetInnOpen(cell, false)));
        Assert.Empty(sim.Inn.VisitorsAt(hall.Id));
    }

    [Fact]
    public void Travellers_EatFromTheStore_AndTellWhatTheyKnow_RevealingIt()
    {
        var (_, sim, hall) = World();
        sim.Inn.SetOpen(sim, 0, hall, true);
        hall.Store = 300;
        InnVisitor? v = null;
        for (int salt = 0; salt < 60 && v == null; salt++)
        {
            var got = sim.Inn.ArriveNow(sim, 0, hall, salt);
            if (got is { Friendly: true, Social: true } && got.Knows.Any(t => t.At != null)) v = got;
            else if (got != null) sim.Inn.SetOpen(sim, 0, hall, false); // see it out and try another
            sim.Inn.SetOpen(sim, 0, hall, true);
        }
        Assert.NotNull(v);
        int store = hall.Store;
        for (int d = 0; d < 6 && v!.Told == 0; d++)
        {
            sim.Inn.SetRevelry(hall.Id, 100);
            hall.Store = Math.Max(hall.Store, 100);
            store = hall.Store;
            NextDay(sim);
            if (sim.Inn.Visitors.Contains(v)) Assert.True(store - hall.Store >= Balance.VisitorFeasts && (store - hall.Store) % Balance.VisitorFeasts == 0, $"{store} -> {hall.Store}"); // it ate its feast (and any other traveller who came, theirs)
        }
        var told = v!.Knows.FirstOrDefault(t => t.Told);
        Assert.NotNull(told);
        if (told!.At is { } at) Assert.True(sim.Exploration.SeenAt(0, at.X, at.Y));
    }

    /// <summary>A library (copying desk, bookshelf) on level ground in the colony's reach, away from the mead hall.</summary>
    private static Room LibraryNear(ColonySim sim, Room hall)
    {
        var w = sim.World;
        var from = hall.Spot;
        int component = sim.Connectivity.ComponentOf(from);
        for (int r = 8; r < 70; r++)
        for (int dy = -r; dy <= r; dy++)
        for (int dx = -r; dx <= r; dx++)
        {
            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
            int x0 = from.X + dx, y0 = from.Y + dy;
            if (x0 < 2 || y0 < 2 || x0 + 6 >= w.Width - 2 || y0 + 6 >= w.Depth - 2) continue;
            int top = w.SurfaceLevel(x0, y0);
            bool flat = true;
            for (int y = y0; y <= y0 + 5 && flat; y++)
            for (int x = x0; x <= x0 + 5 && flat; x++)
                flat = w.SurfaceLevel(x, y) == top && Movement.IsStandable(w, new TilePos(x, y, top + 1)) && sim.Rooms.RoomAt(new TilePos(x, y, top + 1)) is null;
            var a = new TilePos(x0, y0, top + 1);
            if (!flat || sim.Connectivity.ComponentOf(a) != component) continue;
            if (sim.Rooms.Paint(Catalog.CultureById("library").Room, a, new TilePos(x0 + 5, y0 + 5, top + 1), 0) <= 0) continue;
            sim.Step();
            var lib = sim.Rooms.RoomAt(a)!;
            Assert.NotNull(sim.Rooms.Place(Catalog.Part("library.copying_desk"), a.Offset(1, 1, 0), false));
            Assert.NotNull(sim.Rooms.Place(Catalog.Part("library.bookshelf"), a.Offset(1, 4, 0), false));
            sim.Step();
            return lib;
        }
        throw new Xunit.Sdk.XunitException("no level ground for a library");
    }

    [Fact]
    public void AHistorian_AsksATravellerAtTheInn_AndShelvesAHistoryOfItsPeople()
    {
        var (_, sim, hall) = World();
        var lib = LibraryNear(sim, hall);
        sim.Inn.SetOpen(sim, 0, hall, true);
        hall.Store = 300;
        InnVisitor? v = null;
        for (int salt = 0; salt < 60 && v == null; salt++)
        {
            var got = sim.Inn.ArriveNow(sim, 0, hall, salt);
            if (got != null && Inn.WillTell(got) && sim.Works.HistoriesOf(sim, 0, got.FromFaction).Count > 0) v = got;
            else if (got != null) sim.Inn.SetOpen(sim, 0, hall, false);
            sim.Inn.SetOpen(sim, 0, hall, true);
        }
        Assert.NotNull(v);
        var histories = sim.Works.HistoriesOf(sim, 0, v!.FromFaction);
        Assert.All(histories, h => Assert.StartsWith("The ", h.Title));
        var scribe = sim.AddColonist("Ilse", hall.Spot, education: 1);
        scribe.SetPriority(Work.Industry, 1);
        foreach (var c in sim.Colonists) if (c != scribe) c.SetPriority(Work.Industry, 0);
        int enjoyment = v.Enjoyment;
        bool asked = false;
        ChronicleWork? tome = null;
        for (int i = 0; i < 40000 && tome == null; i++)
        {
            if (sim.Tick % Balance.Day == Balance.Day - 1) { sim.Inn.SetRevelry(hall.Id, 100); hall.Store = 300; }
            sim.Step();
            asked |= scribe.AskingTraveller == v.Id && scribe.State == ColonistState.Working;
            tome = sim.Works.In(lib.Id).FirstOrDefault(w => w.Foreign);
        }
        Assert.True(asked, "the historian sat with the traveller");
        Assert.NotNull(tome);
        Assert.Equal(v.From, tome!.From);
        Assert.Equal(scribe.Id, tome.Author);
        Assert.Contains($"{v.Name} of {v.From}", tome.Sources);
        Assert.Contains(histories, h => h.Key == tome.Key);
        Assert.True(sim.Works.Held(0, tome.Key));
        Assert.DoesNotContain(sim.Works.HistoriesOf(sim, 0, v.FromFaction), h => h.Key == tome.Key); // not told twice
        if (tome.At is { } at) Assert.True(sim.Exploration.SeenAt(0, at.X, at.Y));
        Assert.Contains(sim.Talk.Log, u => u.Speaker == scribe.Id && u.Listener == -1);
        Assert.True(v.Enjoyment > enjoyment || !sim.Inn.Visitors.Contains(v), "glad to be asked");
    }

    [Fact]
    public void ACloseMouthedTraveller_TellsNoHistorian()
    {
        var v = new InnVisitor { Friendly = false, Social = false, Purpose = Purpose.Mercenary };
        Assert.False(Inn.WillTell(v));
        Assert.True(Inn.WillTell(new InnVisitor { Friendly = false, Social = false, Purpose = Purpose.Scholar }));
        Assert.False(Inn.WillTell(new InnVisitor { Friendly = true, Fed = false }));
    }

    [Fact]
    public void TheInn_SurvivesASnapshot()
    {
        var (settings, sim, hall) = World();
        sim.Inn.SetOpen(sim, 0, hall, true);
        sim.Inn.SetRevelry(hall.Id, 55);
        for (int salt = 0; salt < 5; salt++) sim.Inn.ArriveNow(sim, 0, hall, salt);
        var performer = sim.Colonists.First(c => c.Faction == 0);
        sim.Inn.Perform(sim, performer, hall);
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(sim.Inn.Hash(), loaded.Inn.Hash());
        Assert.True(loaded.Inn.IsOpen(hall.Id));
        Assert.Equal(sim.Inn.Revelry(hall.Id), loaded.Inn.Revelry(hall.Id));
        Assert.Equal(sim.Inn.Visitors.Count, loaded.Inn.Visitors.Count);
        Assert.Equal(sim.Inn.Visitors.Select(v => v.Name), loaded.Inn.Visitors.Select(v => v.Name));
        Assert.Equal(1, loaded.Inn.ShowsOf(performer.Id).Shows);
    }

    [Fact]
    public void AtLeisure_ChampionsGoToTheMeadHall_PerformersTakeTheFloor_OthersWatch()
    {
        var (sim, hall) = Field();
        var performer = WithArt(sim, Art.Dance, 30, 30);
        var others = Enumerable.Range(0, 3).Select(i => sim.AddColonist($"Idler {i}", new TilePos(28 + i, 32, 4))).ToList();
        performer.NoNeeds = false;
        foreach (var c in others.Append(performer)) { c.Satiety = 1_000_000; c.Rest = 1_000_000; }
        bool revelled = false;
        for (int t = 0; t < 12000 && !(revelled && sim.Inn.ShowsOf(performer.Id).Shows > 0); t++)
        {
            sim.Step();
            revelled |= others.Any(c => c.Leisure == LeisureKind.Revel && c.InnRoom == hall.Id);
        }
        Assert.True(sim.Inn.ShowsOf(performer.Id).Shows > 0, "the dancer danced at the hall");
        Assert.True(revelled, "someone came to watch");
        Assert.True(sim.Inn.Revelry(hall.Id) > 0);
    }

    [Fact]
    public void OnlyAMeadHall_OfYourOwn_IsAnInn()
    {
        var (sim, hall) = Field();
        Assert.Equal("No mead hall there", sim.Commands.Execute(new SetInnOpen(new TilePos(5, 5, 4), true)));
        Assert.Contains("already closed", sim.Commands.Execute(new SetInnOpen(hall.Cells.First(), false)));
        Assert.Contains("open to travellers", sim.Commands.Execute(new SetInnOpen(hall.Cells.First(), true)));
    }
}
