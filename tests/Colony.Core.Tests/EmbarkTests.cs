using Colony.Core.Net;
using Colony.Core.Procedural;

namespace Colony.Core.Tests;

/// <summary>New colony's world making: seas checked against the Seas option, stopping a world, and the embark map.</summary>
public class EmbarkTests
{
    private static GameSettings Settings(int seed, Oceans oceans = Oceans.Seas, int size = 256) =>
        new(seed, size, size, 96, 3, 1) { Shape = WorldShape.Default with { Oceans = oceans } };

    [Fact]
    public void SeaFit_KeepsASeedWhoseSeasFitTheOption_AndItsLandformMakesTheSameTerrain()
    {
        foreach (var oceans in new[] { Oceans.Coasts, Oceans.Seas, Oceans.Islands })
        {
            var asked = Settings(41, oceans).World;
            var rejected = new List<int>();
            var fit = SeaFit.Pick(asked, rejected: (seed, _, _) => rejected.Add(seed));
            var band = SeaFit.Band(asked.Shape)!.Value;
            Assert.Equal(rejected.Count, fit.Rejected);
            if (fit.Rejected < SeaFit.Tries - 1) Assert.Equal(0f, SeaFit.Miss(band, fit.SeaShare));
            Assert.Equal(fit.SeaShare, Landform.Build(fit.Settings).SeaShare); // the seed kept is all it takes to make it again
            Assert.Equal(fit.Rejected == 0 ? asked.Seed : SeaFit.SeedAfter(asked.Seed, fit.Rejected), fit.Settings.Seed);
        }

        // The landform built for the check makes the same terrain as one built afresh.
        var s = Settings(41).World;
        var picked = SeaFit.Pick(s);
        var reused = Terrain.Generate(picked.Settings, landform: picked.Landform);
        var fresh = Terrain.Generate(picked.Settings);
        Assert.Equal(fresh.SpawnX, reused.SpawnX);
        for (int i = 0; i < fresh.Width * fresh.Depth; i += 37) Assert.Equal(fresh.Surface[i], reused.Surface[i]);
    }

    [Fact]
    public void SeaFit_LeavesWorldsWithoutSeaAlone()
    {
        var none = Settings(7, Oceans.None).World;
        var fit = SeaFit.Pick(none, tries: 3);
        Assert.Equal(none.Seed, fit.Settings.Seed);
        Assert.Equal(0, fit.Rejected);
        Assert.Null(SeaFit.Band(WorldShape.Legacy with { Oceans = Oceans.Islands }));
    }

    [Fact]
    public void ACancelledWorld_StopsAtTheNextStep()
    {
        var progress = new WorldGenProgress();
        progress.Cancel();
        var e = Record.Exception(() => Settings(3).Create(progress: progress));
        Assert.True(e is OperationCanceledException || e is AggregateException a && a.Flatten().InnerExceptions.All(x => x is OperationCanceledException), e?.ToString());
    }

    [Fact]
    public void TheColony_LandsWhereThePlayerEmbarked_AndTheWorldIsTheSameAsMadeInOneGo()
    {
        var plain = Settings(11);
        var terrain = Terrain.Generate(plain.World);
        // Pick a spot away from the generator's own, as a player would on the map.
        (int X, int Y)? spot = null;
        for (int k = 0; k < 64 && spot == null; k++)
        {
            int x = 24 + (int)(Noise.Hash(k, 1, 2, 3) * (terrain.Width - 48)), y = 24 + (int)(Noise.Hash(k, 2, 2, 3) * (terrain.Depth - 48));
            if (Math.Abs(x - terrain.SpawnX) + Math.Abs(y - terrain.SpawnY) < 60) continue;
            spot = terrain.LandingNear(x, y, 24);
        }
        Assert.NotNull(spot);
        Assert.False(string.IsNullOrEmpty(terrain.DescribeLanding(spot.Value.X, spot.Value.Y)));
        var embarked = plain with { Embark = spot };

        // Made the way New colony does (the terrain first, for the map) and all at once (a load, another player): the same.
        var a = embarked.Create(terrain: terrain);
        var b = embarked.Create();
        Assert.Equal(StateHash.Compute(a), StateHash.Compute(b));
        var landing = a.Factions[0].Landing!.Value;
        Assert.Equal(spot.Value, (landing.X, landing.Y));
        Assert.All(a.Colonists, c => Assert.True(Math.Abs(c.Position.X - spot.Value.X) + Math.Abs(c.Position.Y - spot.Value.Y) < 40));
        Assert.Equal(terrain.SuggestedLanding, (Terrain.Generate(plain.World).SpawnX, Terrain.Generate(plain.World).SpawnY));

        // The spot is part of the recipe: saved and read back.
        var ms = new MemoryStream();
        embarked.Write(new BinaryWriter(ms));
        Assert.Equal(embarked, GameSettings.Read(new BinaryReader(new MemoryStream(ms.ToArray()))));
        Assert.Throws<ArgumentException>(() => Settings(12).Create(terrain: terrain)); // another recipe's terrain
    }

    [Fact]
    public void LandingNear_FindsNoLandingOutAtSea()
    {
        var t = Terrain.Generate(Settings(41, Oceans.Islands).World);
        for (int y = 8; y < t.Depth - 8; y += 8)
        for (int x = 8; x < t.Width - 8; x += 8)
        {
            if (!t.IsSea(y * t.Width + x)) continue;
            bool open = true;
            for (int dy = -12; dy <= 12 && open; dy += 2)
            for (int dx = -12; dx <= 12 && open; dx += 2)
            {
                int qx = Math.Clamp(x + dx, 0, t.Width - 1), qy = Math.Clamp(y + dy, 0, t.Depth - 1);
                open = t.IsSea(qy * t.Width + qx);
            }
            if (!open) continue;
            Assert.Null(t.LandingNear(x, y, 10));
            return;
        }
    }
}
