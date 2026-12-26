using Colony.Core.Agents;
using Colony.Core.Industry;
using Colony.Core.Lore;
using Colony.Core.Net;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>Works of the chronicle (<see cref="Works"/>, docs/design/culture.md, The library): witnesses, historians who
/// interview them and write tomes, paintings learned from tomes, songs, a library's note and the scholars it draws.</summary>
public class WorksTests
{
    /// <summary>A flat 96x64 field (ground at level 4), needs off, buildings standing as soon as placed.</summary>
    private static ColonySim Field()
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
        return sim;
    }

    private static void Run(ColonySim sim, int ticks)
    {
        for (int i = 0; i < ticks; i++) sim.Step();
    }

    private static void Days(ColonySim sim, int days)
    {
        for (int d = 0; d < days; d++) Run(sim, Balance.Day - (int)(sim.Tick % Balance.Day) + 1);
    }

    private static Room Paint(ColonySim sim, string kind, int x0, int y0, int x1, int y1, int faction = 0)
    {
        sim.Rooms.Paint(Catalog.CultureById(kind).Room, new TilePos(x0, y0, 4), new TilePos(x1, y1, 4), faction);
        sim.Step();
        return sim.Rooms.RoomAt(new TilePos(x0, y0, 4))!;
    }

    private static void Station(ColonySim sim, string id, int x, int y, int size = 1)
    {
        Assert.NotNull(sim.Rooms.Place(Catalog.Part(id), new TilePos(x, y, 4), false, size));
        sim.Step();
    }

    private static Room Library(ColonySim sim, int faction = 0, int x = 40)
    {
        var lib = Paint(sim, "library", x, 10, x + 7, 17, faction);
        Station(sim, "library.copying_desk", x + 1, 11);
        Station(sim, "library.bookshelf", x + 1, 15);
        return lib;
    }

    [Fact]
    public void AMoment_IsRememberedByThoseNearIt_AndAGreatOneByEveryone()
    {
        var sim = Field();
        var near = sim.AddColonist("Ama", new TilePos(10, 10, 4));
        var close = sim.AddColonist("Bo", new TilePos(20, 10, 4));
        var far = sim.AddColonist("Cid", new TilePos(80, 50, 4));
        Run(sim, 2);
        Assert.Equal(3, sim.Chronicle.All[0].Known.Count); // the founding: great, everyone
        var minor = sim.Chronicle.Record(sim, near, ChronicleKind.Arrival, "The Coming of Ama", "Ama came", 1)!;
        Assert.Equal([near.Id, close.Id], minor.Known);
        Assert.Equal(["Ama", "Bo"], minor.Witnesses);
        Assert.Contains(minor, sim.Chronicle.Memories(close));
        Assert.DoesNotContain(minor, sim.Chronicle.Memories(far)); // nowhere near
        var great = sim.Chronicle.Record(sim, near, ChronicleKind.BeastSlain, "The Slaying of the Basilisk", "Ama slew it", 3)!;
        Assert.Equal(3, great.Known.Count); // word of a great one gets round
        var placeless = sim.Chronicle.Record(sim, 0, ChronicleKind.War, "The War with the Ashkin", "War", 2)!;
        Assert.Equal(3, placeless.Known.Count);
    }

    [Fact]
    public void AMoment_NobodyWroteDown_IsForgottenWithTheLastWhoRemembered()
    {
        var sim = Field();
        var a = sim.AddColonist("Ama", new TilePos(10, 10, 4));
        sim.AddColonist("Bo", new TilePos(80, 50, 4));
        Run(sim, 2);
        var deed = sim.Chronicle.Record(sim, a, ChronicleKind.Arrival, "The Coming of Ama", "Ama came", 1)!;
        Assert.Equal(Keeping.Remembered, sim.Chronicle.KeepingOf(sim, deed));
        sim.QueueDeath(a, "Ama died");
        Run(sim, 1);
        Assert.Equal(Keeping.Forgotten, sim.Chronicle.KeepingOf(sim, deed));
        Assert.Equal(Keeping.Remembered, sim.Chronicle.KeepingOf(sim, sim.Chronicle.All[0])); // Bo remembers the founding
    }

    [Fact]
    public void AHistorian_WritesWhatItRemembers_ThenAsksAWitnessForWhatItDoesnt_AndShelvesTheTomes()
    {
        var sim = Field();
        var lib = Library(sim);
        var scribe = sim.AddColonist("Ilse", new TilePos(43, 13, 4), education: 1);
        scribe.SetPriority(Work.Industry, 1);
        var witness = sim.AddColonist("Brannoc", new TilePos(10, 40, 4));
        witness.SetPriority(Work.Industry, 0); // stands about
        Run(sim, 2);
        var deed = sim.Chronicle.Record(sim, witness, ChronicleKind.BeastSlain, "The Slaying of the Wolf", "Brannoc slew a great wolf", 1)!;
        Assert.False(deed.Knows(scribe.Id)); // far off: the scribe never saw it
        int store = lib.Store;
        for (int i = 0; i < 20000 && sim.Works.CountIn(lib.Id) < 2; i++) sim.Step();
        var tomes = sim.Works.In(lib.Id).ToList();
        Assert.Equal(2, tomes.Count);
        var founding = tomes.Single(t => t.Entry == 0); // the great one first, from its own memory
        Assert.Equal(WorkForm.Tome, founding.Form);
        Assert.Empty(founding.Sources);
        Assert.Equal("Ilse", founding.AuthorName);
        Assert.StartsWith("An Account of the Founding of", founding.Title);
        var wolf = tomes.Single(t => t.Entry == deed.Id);
        Assert.Equal(["Brannoc"], wolf.Sources); // asked the one who was there
        Assert.True(deed.Knows(scribe.Id)); // and remembers it now
        Assert.Equal(Keeping.Written, sim.Chronicle.KeepingOf(sim, deed));
        Assert.True(lib.Store > store, "tomes add to the library's store");
        Assert.Contains(sim.Talk.Log, u => u.Speaker == scribe.Id && u.Listener == witness.Id); // the interview, in the talk log
        Assert.True(scribe.OpinionOf(witness.Id) > 0);
        Assert.Equal(2, sim.Works.By(scribe.Id).Count());
    }

    [Fact]
    public void APainter_LearnsAMomentFromItsTome_AndTheGalleryGrowsGrander()
    {
        var sim = Field();
        var lib = Library(sim);
        var gallery = Paint(sim, "monument", 60, 30, 67, 37);
        Station(sim, "monument.easel", 61, 31);
        Station(sim, "monument.plinth", 61, 35);
        var teller = sim.AddColonist("Brannoc", new TilePos(10, 50, 4));
        teller.SetPriority(Work.Industry, 0);
        Run(sim, 2);
        var deed = sim.Chronicle.Record(sim, teller, ChronicleKind.BeastSlain, "The Slaying of the Wolf", "Brannoc slew a great wolf", 2)!;
        sim.Works.Add(sim, lib, Catalog.CultureById("library").Works!, deed, teller, []);
        var painter = sim.AddColonist("Oda", new TilePos(64, 33, 4), education: 1);
        painter.SetPriority(Work.Industry, 1);
        sim.QueueDeath(teller, "Brannoc died"); // nobody left to ask: only the tome tells it
        sim.Step();
        int grandeur = sim.Works.GrandeurOf(gallery);
        for (int i = 0; i < 20000 && !sim.Works.Has(0, deed.Id, WorkForm.Art); i++) sim.Step();
        var art = sim.Works.About(0, deed.Id).Single(w => w.Form == WorkForm.Art);
        Assert.Equal(gallery.Id, art.Room);
        Assert.Equal(["«An Account of the Slaying of the Wolf»"], art.Sources);
        Assert.Equal("The Slaying of the Wolf, Painted", art.Title);
        Assert.True(sim.Works.GrandeurOf(gallery) > grandeur);
    }

    [Fact]
    public void ANotedLibrary_DrawsScholars_WhoLeaveTheirPeoplesHistory()
    {
        var sim = Field();
        var lib = Library(sim);
        var other = sim.AddFaction("Ironvale");
        var keeper = sim.AddColonist("Ilse", new TilePos(43, 13, 4));
        keeper.SetPriority(Work.Industry, 0);
        sim.AddColonist("Hrolf", new TilePos(80, 50, 4), faction: other.Id);
        Run(sim, 2);
        var def = Catalog.CultureById("library").Works!;
        for (int i = 0; i < 7; i++)
            sim.Works.Add(sim, lib, def, sim.Chronicle.Record(sim, keeper, ChronicleKind.BeastSlain, $"The Slaying of Beast {i}", "slain", 3)!, keeper, []);
        Assert.Equal(63, sim.Works.Note(lib.Id));
        Assert.Equal("Renowned", Works.Standings[Works.Standing(sim.Works.Note(lib.Id))]);
        for (int d = 0; d < 14 && !sim.Works.In(lib.Id).Any(w => w.Foreign); d++) Days(sim, 1);
        var foreign = Assert.Single(sim.Works.In(lib.Id), w => w.Foreign);
        Assert.Equal("Ironvale", foreign.From);
        Assert.Equal($"The Founding of Ironvale", foreign.Title); // the other colony's greatest moment
        Assert.Equal(-1, foreign.Author);
    }

    [Fact]
    public void TheWorks_AndWhoRemembers_SurviveASnapshot()
    {
        var settings = new GameSettings(Seed: 8, Width: 96, Depth: 96, Height: 48, Colonists: 4, Colonies: 1);
        var sim = settings.Create();
        Run(sim, 3);
        var rooms = sim.Rooms;
        var c = sim.Colonists.First(x => !x.IsFolk);
        var deed = sim.Chronicle.Record(sim, c, ChronicleKind.BeastSlain, "The Slaying of the Wolf", "slain", 2)!;
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(sim.Chronicle.All.Select(e => e.Known.Count), loaded.Chronicle.All.Select(e => e.Known.Count));
        Assert.Equal(deed.Witnesses, loaded.Chronicle.All[deed.Id].Witnesses);
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
    }

    [Fact]
    public void Works_RoundTripThroughTheirOwnSave()
    {
        var sim = Field();
        var lib = Library(sim);
        var a = sim.AddColonist("Ama", new TilePos(43, 13, 4));
        Run(sim, 2);
        var deed = sim.Chronicle.Record(sim, a, ChronicleKind.BeastSlain, "The Slaying of the Wolf", "slain", 2)!;
        sim.Works.Add(sim, lib, Catalog.CultureById("library").Works!, deed, a, ["Bo"]);
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true)) sim.Works.SnapSave(w);
        ms.Position = 0;
        var copy = new Works();
        SnapIO.ReadVersion = 61;
        using (var r = new BinaryReader(ms)) copy.SnapLoad(r);
        Assert.Equal(sim.Works.Hash(), copy.Hash());
        var t = Assert.Single(copy.All);
        Assert.Equal((deed.Id, "An Account of the Slaying of the Wolf", "Ama", lib.Id), (t.Entry, t.Title, t.AuthorName, t.Room));
        Assert.Equal(["Bo"], t.Sources);
        Assert.Equal(["Ama"], t.Witnesses);
    }

    [Fact]
    public void EveryKindsWorks_AreNamedPerRace_AndToldInTitles()
    {
        var tome = Catalog.CultureById("library").Works!;
        Assert.Equal(WorkForm.Tome, tome.Form);
        Assert.Equal("library.copying_desk", tome.Make.Id);
        Assert.Equal("library.bookshelf", tome.Keep.Id);
        Assert.Equal("data record", tome.NounIn(1));
        Assert.Equal("The Lay of the Death of Bo", Catalog.CultureById("meadhall").Works!.TitleOf(0, "the Death of Bo"));
        Assert.Equal("The Death of Bo, in Light", Catalog.CultureById("monument").Works!.TitleOf(1, "the Death of Bo"));
    }
}
