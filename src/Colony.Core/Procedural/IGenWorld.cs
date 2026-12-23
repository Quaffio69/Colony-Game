using Colony.Core.World;

namespace Colony.Core.Procedural;

/// <summary>
/// Where world generation's tile passes write: the world itself, or a single chunk generated again on its own
/// (<see cref="WorldGenerator.RegenerateChunk"/>). The passes read and write only their own chunk column.
/// </summary>
internal interface IGenWorld
{
    int Width { get; }
    int Depth { get; }
    int Height { get; }
    Geology? Geology { get; }
    SkyIslands? Sky { get; }
    TileType Get(int x, int y, int z);
    void SetForGeneration(int x, int y, int z, TileType type);
    void SetUnseenForGeneration(int x, int y, int z);
    Chunk? GetChunk(int cx, int cy, int cz);
}
