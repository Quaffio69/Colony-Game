using System.Runtime.CompilerServices;

namespace Colony.Core.Tests;

/// <summary>Checks that run under every test.</summary>
internal static class TestSetup
{
    [ModuleInitializer]
    internal static void Init()
    {
        Fluids.Water.VerifyPacks = true; // every water block packed is checked against the world's spans as it packs
        World.VoxelWorld.VerifyEvictions = true; // every chunk evicted is checked against what the generator makes of it
    }
}
