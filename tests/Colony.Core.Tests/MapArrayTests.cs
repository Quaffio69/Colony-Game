using Colony.Core.Net;
using Colony.Core.World;

namespace Colony.Core.Tests;

/// <summary>
/// Big maps keep the terrain's column maps in files mapped into memory (MapArray): the same values, read and written as
/// arrays, the same world.
/// </summary>
public class MapArrayTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMapArray_ReadsAndWritesAsAnArray(bool onDisk)
    {
        using var a = new MapArray<short>(100_003, onDisk);
        Assert.Equal(onDisk, a.OnDisk);
        Assert.Equal(100_003, a.Length);
        Assert.False(a.AsSpan().ContainsAnyExcept((short)0)); // new: all zeros
        for (int i = 0; i < a.Length; i++) a[i] = (short)(i * 7);
        a[5] += 3;
        long sum = 0;
        foreach (short v in a) sum += v;
        long expected = 3;
        for (int i = 0; i < a.Length; i++) expected += (short)(i * 7);
        Assert.Equal(expected, sum);
        Assert.Equal((short)38, a[5]);
        Assert.Equal(a.ToArray(), a.AsSpan().ToArray());
        Assert.Equal((short)(99 * 7), a.AsSpan(99, 2)[0]);
        Assert.Throws<IndexOutOfRangeException>(() => a[a.Length]);
        Assert.Throws<IndexOutOfRangeException>(() => a[-1]);
    }

    [Fact]
    public void ANearlyFullDisk_KeepsTheValuesInMemory()
    {
        Assert.True(MapArrays.Room(1 << 20, 0));
        Assert.False(MapArrays.Room(1 << 20, long.MaxValue / 2)); // no disk has that much to spare
    }

    [Fact]
    public void AWorldWhoseTerrainIsOnDisk_IsTheSameWorld()
    {
        var gs = new GameSettings(4321, 192, 192, 96, 5, 1);
        long was = MapArrays.DiskFrom;
        ColonySim onDisk;
        try
        {
            MapArrays.DiskFrom = 0; // every column map in a file
            onDisk = ColonySim.Generate(gs.World, gs.Colonists);
        }
        finally { MapArrays.DiskFrom = was; }
        var inMemory = ColonySim.Generate(gs.World, gs.Colonists);
        Assert.True(onDisk.Terrain!.Surface.OnDisk);
        Assert.False(inMemory.Terrain!.Surface.OnDisk);
        Assert.True(onDisk.Terrain.Surface.AsSpan().SequenceEqual(inMemory.Terrain.Surface.AsSpan()));
        Assert.True(onDisk.Terrain.Water.AsSpan().SequenceEqual(inMemory.Terrain.Water.AsSpan()));
        Assert.True(onDisk.Terrain.Kind.AsSpan().SequenceEqual(inMemory.Terrain.Kind.AsSpan()));
        Assert.True(onDisk.Terrain.WaterDistance.AsSpan().SequenceEqual(inMemory.Terrain.WaterDistance.AsSpan()));
        for (int t = 0; t < 200; t++)
        {
            onDisk.Step();
            inMemory.Step();
        }
        Assert.Equal(StateHash.Compute(inMemory), StateHash.Compute(onDisk));
        Assert.Equal(Snapshot.Take(inMemory, gs), Snapshot.Take(onDisk, gs));
    }
}
