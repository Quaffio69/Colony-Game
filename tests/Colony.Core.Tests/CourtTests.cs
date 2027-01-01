using Colony.Core.Agents;
using Colony.Core.Commands;
using Colony.Core.Industry;
using Colony.Core.Lore;
using Colony.Core.Net;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>
/// Seats that open as the colony grows, courts given to roles, and nobility (docs/design/culture.md, The Council, Courts,
/// Nobility): gates by champions and folk, a seat held fully only from a court, courts that outlive their holders, furnishing set
/// up from the crates, titles kept to the slots, the pyramid, one title at a time, and a noble's sphere of gifts.
/// </summary>
public class CourtTests
{
    private static ColonySim Flat(int colonists, int size = 48)
    {
        var w = new VoxelWorld(size, size, 12);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
            w.Set(x, y, z, TileType.Stone);
        var sim = new ColonySim(w) { NeedsEnabled = false };
        for (int i = 0; i < colonists; i++) sim.AddColonist($"Champion {i}", At(2 + i % 20, 40 + i / 20));
        return sim;
    }

    private static TilePos At(int x, int y) => new(x, y, 4);

    private static List<Colonist> Champions(ColonySim sim) => sim.Colonists.Where(c => Council.CanSit(c, 0)).OrderBy(c => c.Id).ToList();

    private static void Steps(ColonySim sim, int n) { for (int i = 0; i < n; i++) sim.Step(); }

    /// <summary>A court room from (x0, y0) to (x1, y1), followed by the courts.</summary>
    private static Court Court(ColonySim sim, int x0, int y0, int x1, int y1)
    {
        sim.Commands.Execute(new PaintRoom("court", At(x0, y0), At(x1, y1)));
        Steps(sim, Courts.Interval * 2 + 1);
        var room = sim.Rooms.RoomAt(At(x0, y0))!;
        Assert.True(room.Type.IsCourt);
        return sim.Courts.Of(room.Id)!;
    }

    [Fact]
    public void Seats_OpenAsTheColonyGrows()
    {
        var sim = Flat(6);
        var ch = Champions(sim);
        Assert.Null(sim.Council.Closed(sim, 0, Seat.Steward));
        Assert.Null(sim.Council.Closed(sim, 0, Seat.Warden));
        Assert.Contains("12 champions (6 now)", sim.Council.Closed(sim, 0, Seat.Loremaster));
        Assert.Contains("60 folk", sim.Council.Closed(sim, 0, Seat.Hearthkeeper));
        Assert.Contains("and", sim.Council.Closed(sim, 0, Seat.Guildmaster)); // both champions and folk
        Assert.Equal("Seated on the council", sim.Commands.Execute(new Appoint((byte)Seat.Steward, ch[0].Id)));
        Assert.Contains("not open yet", sim.Commands.Execute(new Appoint((byte)Seat.Envoy, ch[1].Id)));
        Assert.Equal(-1, sim.Council.Holder(0, Seat.Envoy));
        for (int i = 0; i < 2; i++) sim.AddColonist($"Newcomer {i}", At(30 + i, 40));
        Assert.Null(sim.Council.Closed(sim, 0, Seat.Envoy)); // eight champions now
        Assert.Equal("Seated on the council", sim.Commands.Execute(new Appoint((byte)Seat.Envoy, ch[1].Id)));
        Assert.Equal(0, Council.Stage(Seat.Steward));
        Assert.Equal(1, Council.Stage(Seat.Loremaster));
        Assert.Equal(2, Council.Stage(Seat.Sovereign));
    }

    [Fact]
    public void ASeat_IsHeldFully_OnlyFromACourt_AndTheCourtOutlivesItsHolder()
    {
        var sim = Flat(6);
        var ch = Champions(sim);
        sim.Commands.Execute(new Appoint((byte)Seat.Steward, ch[0].Id));
        float full = Council.EffectAt(Council.Skill(ch[0], Seat.Steward), 1);
        Assert.Equal(full * Balance.CourtlessSeat, sim.Council.Effect(sim, 0, Seat.Steward), 0.0001f);
        Assert.Contains("holds no court", sim.Council.Locked(sim, 0, Seat.Steward));
        var court = Court(sim, 4, 4, 13, 11); // 80 cells: 40 grandeur by its size alone
        Assert.True(court.Grandeur >= Balance.CourtSeatGrandeur, $"grandeur {court.Grandeur}");
        Assert.Contains("given to the Steward", sim.Commands.Execute(new AssignCourt(At(5, 5), (byte)RoleKind.Seat, (int)Seat.Steward)));
        full = Council.EffectAt(Council.Skill(ch[0], Seat.Steward), 1); // (they may have learned meanwhile)
        Assert.Equal(full, sim.Council.Effect(sim, 0, Seat.Steward), 0.0001f);
        Assert.Null(sim.Council.Locked(sim, 0, Seat.Steward));
        // The holder dies: the seat stands empty, its court waits for it, and the next Steward holds court there at once.
        sim.QueueDeath(ch[0], "a test");
        sim.Step();
        Assert.Equal(-1, sim.Council.Holder(0, Seat.Steward));
        Assert.Equal(Role.Of(Seat.Steward), court.Role);
        Assert.Contains(sim.Events, e => e.Text.Contains("waits for the next"));
        sim.Commands.Execute(new Appoint((byte)Seat.Steward, ch[1].Id));
        Assert.Null(sim.Council.Locked(sim, 0, Seat.Steward));
        // A court serves one role: giving it to another takes it from the first.
        sim.Commands.Execute(new AssignCourt(At(5, 5), (byte)RoleKind.Seat, (int)Seat.Warden));
        Assert.Null(sim.Courts.For(0, Role.Of(Seat.Steward)));
        Assert.Contains("holds no court", sim.Council.Locked(sim, 0, Seat.Steward));
    }

    [Fact]
    public void ACourt_AsksForFurnishing_SetsItUp_AndGrowsGrander()
    {
        var sim = Flat(2);
        var court = Court(sim, 4, 4, 11, 9);
        var room = sim.Rooms.ById(court.Room)!;
        int bare = court.Grandeur;
        sim.Commands.Execute(new SetCourt(At(5, 5), 2, 0));
        Steps(sim, Courts.Interval + 1);
        var wanted = Courts.Wanted(court, room.Cells.Count);
        Assert.Contains(sim.Courts.Wants(court), n => n.Item.Def.Fixture == "furniture" && n.Count == 2); // a throne and a table
        Steps(sim, Courts.Interval + 1);
        Assert.Empty(room.PartsWithRole(PartRole.Input)); // a court takes no crates
        Assert.Empty(room.InputNeeds());
        // The pieces lie about outside it: haulers carry them straight in and set them up.
        int k = 0;
        foreach (var (item, count) in sim.Courts.Wants(court)) sim.Items.Drop(At(20 + k++, 20), item, count);
        for (int i = 0; i < 40 && sim.Courts.PiecesIn(room.Id).Count() < wanted.Count; i++) Steps(sim, 500);
        var pieces = sim.Courts.PiecesIn(room.Id).ToList();
        Assert.Equal(wanted.Count, pieces.Count);
        Assert.Single(pieces, p => p.Throne);
        Assert.Contains(pieces, p => p.Role == FixtureRole.Table);
        Assert.All(pieces, p => Assert.Contains(p.Cell, room.Cells));
        Assert.True(court.Grandeur > bare, $"{court.Grandeur} after furnishing, {bare} bare");
        Assert.Equal(court.Grandeur, sim.Courts.PartsOf(sim, court).Total);
        Assert.Empty(sim.Courts.Wants(court)); // nothing more wanted
        // Treasure brought in adds to it.
        sim.Commands.Execute(new SetCourt(At(5, 5), 2, 8));
        int before = court.Grandeur;
        var jewels = Catalog.Item("jewellery");
        Assert.Contains(sim.Courts.Wants(court), w => w.Item == jewels && w.Count == 4);
        sim.Items.Drop(At(20, 22), jewels, 4);
        for (int i = 0; i < 40 && court.HoardOf(jewels) < 4; i++) Steps(sim, 500);
        Assert.Equal(4, court.HoardOf(jewels));
        sim.Courts.Day(sim, 0);
        Assert.Equal(before + 8, court.Grandeur);
        // The floor erased: its pieces and its treasure come back as goods.
        sim.Commands.Execute(new EraseRoom(At(4, 4), At(11, 9)));
        Steps(sim, Courts.Interval + 1);
        Assert.Empty(sim.Courts.Pieces);
        Assert.Empty(sim.Courts.All);
        Assert.Equal(4, sim.Items.UnitsOf(jewels));
    }

    [Fact]
    public void Titles_KeepToTheSlots_AndAreFilledOnlyByHand_OneAtATime()
    {
        var sim = Flat(13);
        var ch = Champions(sim);
        sim.Nobility.Day(sim, 0);
        var titles = sim.Nobility.Of(0).ToList();
        Assert.Equal(2, titles.Count); // 13 champions: two tier-1 titles
        Assert.All(titles, t => Assert.False(t.Held));
        // A councillor ennobled leaves their seat; a noble seated leaves their title.
        sim.Commands.Execute(new Appoint((byte)Seat.Warden, ch[0].Id));
        Assert.Contains("is made", sim.Commands.Execute(new Ennoble(titles[0].Id, ch[0].Id)));
        Assert.Equal(-1, sim.Council.Holder(0, Seat.Warden));
        Assert.Equal(ch[0].Id, titles[0].Holder);
        sim.Commands.Execute(new Appoint((byte)Seat.Warden, ch[0].Id));
        Assert.False(titles[0].Held);
        // Moving between titles leaves the first.
        sim.Commands.Execute(new Ennoble(titles[0].Id, ch[1].Id));
        sim.Commands.Execute(new Ennoble(titles[1].Id, ch[1].Id));
        Assert.False(titles[0].Held);
        Assert.Same(titles[1], sim.Nobility.TitleOf(ch[1].Id));
        // A noble dies: the title stands vacant until someone is named.
        sim.QueueDeath(ch[1], "a test");
        sim.Step();
        Assert.False(titles[1].Held);
        Assert.Contains(sim.Events, e => e.Text.Contains("stands vacant"));
        // Fewer champions: a vacant title beyond the slots is struck off, a held one stays.
        sim.Commands.Execute(new Ennoble(titles[0].Id, ch[2].Id));
        foreach (var c in ch.Skip(4).Take(6)) sim.QueueDeath(c, "a test");
        sim.Step();
        sim.Nobility.Day(sim, 0);
        Assert.Single(sim.Nobility.Of(0));
        Assert.True(sim.Nobility.Of(0).Single().Held);
    }

    [Fact]
    public void ATitleRises_OnlyOnAPyramid()
    {
        var sim = Flat(30);
        var ch = Champions(sim);
        sim.Nobility.Day(sim, 0);
        var tier1 = sim.Nobility.Of(0).ToList();
        Assert.Equal(5, tier1.Count);
        Assert.Contains("Name a holder", sim.Nobility.PromoteBlock(sim, tier1[0].Id));
        for (int i = 0; i < 2; i++) sim.Commands.Execute(new Ennoble(tier1[i].Id, ch[i].Id));
        Assert.Contains("must stand on 3", sim.Commands.Execute(new PromoteTitle(tier1[0].Id)));
        sim.Commands.Execute(new Ennoble(tier1[2].Id, ch[2].Id));
        Assert.Contains("rises from Reeve to Thane", sim.Commands.Execute(new PromoteTitle(tier1[0].Id)));
        Assert.Equal(2, tier1[0].Tier);
        Assert.Equal(ch[0].Id, tier1[0].Holder);
        Assert.Equal(5, sim.Nobility.Count(0, 1, held: false)); // the freed tier-1 slot made again
        // A second Thane needs six held Reeves beneath.
        sim.Commands.Execute(new Ennoble(tier1[3].Id, ch[3].Id));
        Assert.Contains("must stand on 6", sim.Commands.Execute(new PromoteTitle(tier1[1].Id)));
        Assert.Equal("Thane", Nobility.TierName(2, 0));
        Assert.Equal("Commander", Nobility.TierName(2, 1));
        Assert.Equal("Reef-Lord", Nobility.TierName(2, 2));
        Assert.Equal(5, Nobility.Tiers);
    }

    [Fact]
    public void ANoble_WithAGrandEnoughCourt_GivesGiftsInTheirSphere()
    {
        var sim = Flat(6);
        var ch = Champions(sim);
        sim.Nobility.Day(sim, 0);
        var title = sim.Nobility.Of(0).Single();
        var court = Court(sim, 4, 4, 13, 11);
        var room = sim.Rooms.ById(court.Room)!;
        sim.Commands.Execute(new AssignCourt(At(5, 5), (byte)RoleKind.Title, title.Id));
        Assert.Empty(sim.Nobility.Spheres(sim, 0)); // vacant: nothing
        sim.Commands.Execute(new Ennoble(title.Id, ch[0].Id));
        Assert.True(court.Grandeur >= Balance.NobleGrandeur[0]);
        var sphere = Assert.Single(sim.Nobility.Spheres(sim, 0));
        Assert.True(sphere.Reach >= Balance.NobleReach[0]);
        Assert.True(room.Gift(Gift.Mood) > 0 && room.Gift(Gift.WorkSpeed) > 0, "the court's own room lies in its sphere");
        // A workshop nearby shares in it; one far away doesn't.
        sim.Commands.Execute(new PaintRoom("carpentry", At(16, 4), At(19, 7)));
        Steps(sim, 2);
        var near = sim.Rooms.RoomAt(At(16, 4))!;
        Assert.True(near.Gift(Gift.WorkSpeed) > 0);
        // Promoted past what the court can bear: the sphere closes.
        title.Tier = 2;
        sim.Nobility.Changed(sim, 0);
        Assert.Empty(sim.Nobility.Spheres(sim, 0));
        Assert.Equal(0, near.Gift(Gift.WorkSpeed));
    }

    [Fact]
    public void CourtsAndTitles_SurviveASnapshot()
    {
        var settings = new GameSettings(Seed: 8, Width: 96, Depth: 96, Height: 48, Colonists: 13, Colonies: 1);
        var sim = settings.Create();
        for (int i = 0; i < 3; i++) sim.Step();
        var ch = Champions(sim);
        sim.Nobility.Day(sim, 0);
        var title = sim.Nobility.Of(0).First();
        sim.Commands.Execute(new Ennoble(title.Id, ch[0].Id));
        var land = sim.Factions[0].Landing!.Value;
        var spot = sim.Colonists.First().Position;
        sim.Commands.Execute(new PaintRoom("court", spot.Offset(-2, -2, 0), spot.Offset(2, 2, 0)));
        Steps(sim, Courts.Interval * 2 + 1);
        if (sim.Courts.All.FirstOrDefault() is { } court)
        {
            sim.Commands.Execute(new AssignCourt(sim.Rooms.ById(court.Room)!.Cells.First(), (byte)RoleKind.Title, title.Id));
            sim.Commands.Execute(new SetCourt(sim.Rooms.ById(court.Room)!.Cells.First(), 1, 4));
        }
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        Assert.Equal(sim.Courts.Hash(), loaded.Courts.Hash());
        Assert.Equal(sim.Nobility.Hash(), loaded.Nobility.Hash());
        Assert.Equal(ch[0].Id, loaded.Nobility.Title(title.Id)!.Holder);
        for (int i = 0; i < 60; i++) { sim.Step(); loaded.Step(); }
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        _ = land;
    }

    [Fact]
    public void LaidFloors_RaiseACourtsGrandeur_WithinTheHour()
    {
        // A playtest laid floors and saw no grandeur come of them: it was assessed only at the day's turn.
        var sim = Flat(2);
        var court = Court(sim, 10, 10, 15, 14);
        Steps(sim, Balance.GrandeurAssessTicks);
        int before = court.Grandeur;
        var room = sim.Rooms.ById(court.Room)!;
        foreach (var c in room.Cells) sim.World.SetFloor(c, 3); // tiled
        Steps(sim, Balance.GrandeurAssessTicks);
        Assert.True(court.Grandeur >= before + room.Cells.Count * 3 / 3, $"{before} -> {court.Grandeur}");
    }
}
