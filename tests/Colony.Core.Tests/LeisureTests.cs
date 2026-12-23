using Colony.Core.Agents;
using Colony.Core.Net;
using Colony.Core.Orders;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>Colonists passing the time when there is nothing to do, and talking (<see cref="Talk"/>).</summary>
public class LeisureTests
{
    private static ColonySim FlatSim(int size = 32)
    {
        var w = new VoxelWorld(size, size, 16);
        for (int z = 0; z <= 3; z++)
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
            w.Set(x, y, z, TileType.Stone);
        return new ColonySim(w);
    }

    private static void Run(ColonySim sim, int ticks)
    {
        for (int i = 0; i < ticks; i++) sim.Step();
    }

    [Fact]
    public void WithNothingToDo_AColonistPassesTheTime()
    {
        var sim = FlatSim();
        var c = sim.AddColonist("Idler", new TilePos(16, 16, 4));
        var seen = new HashSet<LeisureKind>();
        bool moved = false;
        var start = c.Position;
        for (int t = 0; t < 4000; t++)
        {
            sim.Step();
            if (c.Leisure != LeisureKind.None) seen.Add(c.Leisure);
            moved |= c.Position != start;
        }
        Assert.NotEmpty(seen); // not just standing about
        Assert.True(moved, "it wandered");
        Assert.True(c.LeisureTicks > 0);
        Assert.True(c.LeisureBonus > 0);
        Assert.Matches("^[a-z]", c.Leisure != LeisureKind.None ? c.Describe() : "idle"); // "watching the clouds", in lower case
    }

    [Fact]
    public void WorkTurningUp_EndsTheLeisure()
    {
        var sim = FlatSim();
        var c = sim.AddColonist("Idler", new TilePos(16, 16, 4));
        for (int t = 0; t < 3000 && c.Task != ColonistTask.Leisure; t++) sim.Step();
        Assert.Equal(ColonistTask.Leisure, c.Task);
        var target = new TilePos(8, 8, 3);
        sim.Designations.Designate(target);
        for (int t = 0; t < 2000 && sim.World.Get(target) != TileType.Air; t++) sim.Step();
        Assert.Equal(TileType.Air, sim.World.Get(target)); // it stopped strolling and dug
    }

    [Fact]
    public void HungerBreaksOffLeisure()
    {
        var sim = FlatSim();
        var c = sim.AddColonist("Idler", new TilePos(16, 16, 4));
        sim.Items.Drop(new TilePos(4, 4, 4), Items.ItemType.Berries, 20);
        for (int t = 0; t < 3000 && c.Task != ColonistTask.Leisure; t++) sim.Step();
        c.Satiety = Needs.Hungry - 1;
        Run(sim, 5);
        Assert.Equal(ColonistTask.Eat, c.Task);
    }

    [Fact]
    public void TwoIdleColonists_Chat_AndComeToThinkSomethingOfEachOther()
    {
        var sim = FlatSim();
        var a = sim.AddColonist("Ama", new TilePos(14, 16, 4));
        var b = sim.AddColonist("Bo", new TilePos(16, 16, 4));
        bool chatted = false;
        for (int t = 0; t < 6000; t++)
        {
            sim.Step();
            if (a.Leisure == LeisureKind.Chat && b.Leisure == LeisureKind.Chat && a.ChatPartner == b.Id && b.ChatPartner == a.Id) chatted = true;
        }
        Assert.True(chatted, "they sat down for a chat");
        Assert.Contains(sim.Talk.Log, u => u.Speaker == a.Id && u.Listener == b.Id);
        Assert.Contains(sim.Talk.Log, u => u.Speaker == b.Id && u.Listener == a.Id);
        Assert.All(sim.Talk.Log, u => Assert.DoesNotContain("{", u.Text)); // every placeholder filled
        Assert.All(sim.Talk.Log, u => Assert.NotEqual(TalkTone.Unknown, u.Tone)); // every line knows what it is (the icons)
        Assert.Contains(sim.Talk.Log, u => u.Tone is not (TalkTone.Greet or TalkTone.Remark)); // a chat, not just words in passing
        Assert.NotEqual(0, a.OpinionOf(b.Id));
        Assert.NotEmpty(sim.Talk.Recent(a.Id, sim.Tick, 5));
    }

    [Fact]
    public void BusyColonists_OnlyPassAWord()
    {
        var sim = FlatSim();
        var a = sim.AddColonist("Ama", new TilePos(10, 10, 4));
        var b = sim.AddColonist("Bo", new TilePos(11, 10, 4));
        for (int x = 4; x < 28; x++) sim.Designations.Designate(new TilePos(x, 20, 3)); // a trench to dig: both busy
        Run(sim, 600);
        Assert.Contains(sim.Talk.Log, u => u.Speaker == a.Id || u.Speaker == b.Id);
        Assert.True(sim.Talk.Log.Count(u => u.Speaker == a.Id || u.Speaker == b.Id) <= 4, "a word and a reply in passing, not a chat");
        Assert.True(sim.Designations.Count < 24, "and the work went on");
    }

    [Fact]
    public void EveryPoolOfLines_HasATone()
    {
        Assert.NotEmpty(TalkBook.LinePools);
        foreach (var pool in TalkBook.LinePools) Assert.True(Talk.ToneOf(pool) != TalkTone.Unknown, $"talk.json pool '{pool}' has no TalkTone");
        Assert.Equal(TalkTone.Quarrel, Talk.ToneOf("argue_back"));
        Assert.Equal(TalkTone.History, Talk.ToneOf("hist_war"));
        Assert.Equal(TalkTone.Unknown, Talk.ToneOf("no_such_pool"));
    }

    [Fact]
    public void NoTalk_WithNeedsOff()
    {
        var sim = FlatSim();
        sim.NeedsEnabled = false;
        sim.AddColonist("Ama", new TilePos(14, 16, 4));
        sim.AddColonist("Bo", new TilePos(15, 16, 4));
        Run(sim, 2000);
        Assert.Empty(sim.Talk.Log);
        Assert.All(sim.Colonists, c => Assert.Equal(ColonistTask.None, c.Task));
    }

    [Fact]
    public void EveryColonist_HasAFavouriteInEveryCategory_FixedByItsId()
    {
        var sim = FlatSim();
        var a = sim.AddColonist("Ama", new TilePos(14, 16, 4));
        var favs = a.Favorites(sim).ToList();
        Assert.Equal(TalkBook.Categories.Count, favs.Count);
        Assert.True(favs.Count >= 8);
        Assert.All(favs, f => Assert.False(string.IsNullOrWhiteSpace(f.Choice)));
        Assert.Equal(favs, a.Favorites(sim).ToList());
        for (int race = 0; race < Industry.Catalog.Races.Count; race++)
        for (int k = 0; k < TalkBook.Categories.Count; k++)
            Assert.False(string.IsNullOrWhiteSpace(TalkBook.Favorite(a.Id, race, k)));
    }

    [Fact]
    public void Fill_PutsWordsInPlaceholders()
    {
        Assert.Equal("Hey, Bo.", Talk.Fill("hey, {you}.", k => k == "you" ? "Bo" : null));
        Assert.Equal("watching {nothing}", Talk.Fill("watching {nothing}", _ => null, capital: false));
        foreach (var pool in new[] { "greet", "remark", "remark_busy", "pass_reply", "small_open", "fav_open", "argue_push", "news_open", "hist_site",
                     "hist_ruin", "hist_war", "hist_stance_good", "hist_stance_bad", "gossip_doing", "complain_work", "joke", "laugh", "groan", "lore_open" })
            Assert.True(TalkBook.HasLines(pool), pool);
    }

    [Fact]
    public void ASnapshot_MidChat_PlaysOnIdentically()
    {
        var settings = new GameSettings(Seed: 5, Width: 64, Depth: 64, Height: 32, Colonists: 6, Colonies: 1);
        var sim = settings.Create();
        for (int t = 0; t < 3000; t++) sim.Step();
        Assert.Contains(sim.Colonists, c => c.LastSpoke > 0); // they have been talking
        var loaded = Snapshot.Load(Snapshot.Take(sim, settings));
        Assert.Equal(StateHash.Compute(sim), StateHash.Compute(loaded));
        Assert.Equal(sim.Colonists.Sum(c => c.Opinions.Count()), loaded.Colonists.Sum(c => c.Opinions.Count()));
        for (int i = 1; i <= 3000; i++)
        {
            sim.Step();
            loaded.Step();
            if (i % 200 == 0) Assert.True(StateHash.Compute(sim) == StateHash.Compute(loaded), $"diverged by tick {sim.Tick}");
        }
    }
}
