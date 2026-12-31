using System.Linq;

namespace Colony.Core.Agents;

/// <summary>
/// What a champion has on (docs/design/people.md, Clothes): a level from bare (0) to fully dressed (1) that wears away a
/// little each day and is mended from the colony's clothes (the "dress" need), drawn as garments added stage by stage.
/// </summary>
public static class Dress
{
    /// <summary>The stages, barest first: bare; smallclothes; trousers; a tunic with sleeves; a belt and boots; a cowl,
    /// strap and pouch over it all.</summary>
    public const int Bare = 0, Smallclothes = 1, Trousers = 2, Tunic = 3, Belted = 4, Full = 5, Stages = 6;

    /// <summary>The level each stage starts at (stage k needs at least <c>From[k]</c>).</summary>
    public static readonly float[] From = [0f, 0.1f, 0.25f, 0.45f, 0.65f, 0.85f];

    private static readonly string[] Names = ["bare", "in smallclothes", "in trousers", "in a tunic", "belted and booted", "fully dressed"];

    /// <summary>The stage a level of clothes shows.</summary>
    public static int StageOf(float clothes)
    {
        int s = Bare;
        while (s + 1 < Stages && clothes >= From[s + 1]) s++;
        return s;
    }

    public static string Name(int stage) => Names[System.Math.Clamp(stage, 0, Stages - 1)];

    /// <summary>A day of a champion's clothes: worn by <see cref="Balance.ClothesWear"/>, mended by
    /// <see cref="Balance.ClothesMend"/> times the share of the colony's dress need met that day.</summary>
    internal static void Day(Colonist c, float dressMet)
    {
        int wear = (int)(Balance.ClothesWear * 1000), mend = (int)(Balance.ClothesMend * 1000 * System.Math.Clamp(dressMet, 0f, 1f));
        c.ClothesMil = (ushort)System.Math.Clamp(c.ClothesMil - wear + mend, 0, 1000);
    }

    /// <summary>
    /// Dev (<c>--dress-lineup</c>): the colony's champions set down in a row by the first, each in the next stage of dress,
    /// barest first; with <paramref name="nobles"/>, all fully dressed and the first five given titles of tiers five down to
    /// one (capes and trims). Returns the first cell of the row.
    /// </summary>
    public static World.TilePos StageDemo(ColonySim sim, int faction, bool nobles)
    {
        var row = sim.Colonists.Where(c => c.Faction == faction && !c.IsFolk && !c.IsMachine && !c.IsCaptive).OrderBy(c => c.Id).ToList();
        if (row.Count == 0) return default;
        var from = row[0].Position;
        for (int i = 0; i < row.Count; i++)
        {
            var at = from.Offset(2 * i, 0, 0);
            foreach (int dz in new[] { 0, 1, -1, 2, -2, 3, -3 }) // (on the ground, up or down a step)
                if (Navigation.Movement.IsStandable(sim.World, at.Offset(0, 0, dz))) { row[i].PlaceAt(sim, at.Offset(0, 0, dz)); break; }
            int stage = nobles ? Full : i % Stages;
            row[i].ClothesMil = (ushort)(stage == Full ? 1000 : (From[stage] + From[stage + 1]) * 500);
        }
        if (nobles) sim.Nobility.StageDemo(sim, faction, [5, 4, 3, 2, 1]);
        return from;
    }
}
