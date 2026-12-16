using Colony.Core;
using Colony.Core.Industry;

/// <summary>
/// How the views draw a race (docs/design/bible.md, the reskin): each race names a <see cref="RaceDef.Look"/> in the tech
/// tree, and every view (colonists, folk, rooms, homes, hamlets, crops, machines) draws by that look, never by the race's
/// number. So any number of races can be drawn: a new one borrows a look by data alone, and a new look is one more entry
/// here plus its shapes and palettes in the views (each falls back to the dwarves' where it has none of its own). Looks
/// the game doesn't know draw as dwarves.
/// </summary>
public static class RaceLooks
{
    /// <summary>The looks the views can draw, in the order their per-look tables (rigs, palettes, sprite rows) keep.</summary>
    public static readonly string[] Ids = ["dwarves", "aliens", "kaijin"];
    public const int Dwarves = 0, Aliens = 1, Kaijin = 2;
    public static int Count => Ids.Length;

    private static int[]? s_byRace;

    /// <summary>The look a race is drawn in (an index into <see cref="Ids"/>).</summary>
    public static int Of(int race)
    {
        var byRace = s_byRace;
        if (byRace is null || byRace.Length != Catalog.Races.Count)
        {
            byRace = new int[Catalog.Races.Count];
            for (int r = 0; r < byRace.Length; r++) byRace[r] = System.Math.Max(0, System.Array.IndexOf(Ids, Catalog.Race(r).Look));
            s_byRace = byRace;
        }
        return (uint)race < (uint)byRace.Length ? byRace[race] : Dwarves;
    }

    /// <summary>The look a colony (or a people's faction) is drawn in.</summary>
    public static int OfFaction(ColonySim sim, int faction) =>
        (uint)faction < (uint)sim.Factions.Count ? Of(sim.Factions[faction].Race) : Dwarves;

    /// <summary>A key that changes when any colony's look does (a colony's side chosen, or switched in dev mode): views
    /// that bake per-look models rebuild on it. Covers any number of colonies.</summary>
    public static long Signature(ColonySim sim)
    {
        long key = sim.Factions.Count;
        foreach (var f in sim.Factions) key = key * 31 + Of(f.Race) + 1;
        return key;
    }
}
