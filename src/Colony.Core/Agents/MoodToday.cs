namespace Colony.Core.Agents;

/// <summary>
/// A colonist's mood for a day, term by term (<see cref="Society.Today"/>): its home, its belly, the colony's living standard,
/// its likes met, waterfall mist, leisure, the sites round its home, its relics, the colony's ways, the hearth's god (a
/// hidden boon), dread of a strange god and the mead hall's revelry. <see cref="Sum"/> is the day's mood, added in the
/// order the sim always added it (so it is bit for bit the same).
/// </summary>
public readonly record struct MoodToday(float Home, float Food, float Standard, float Likes, float Mist, float Leisure,
    float Sites, float Relics, float Ways, float Hearth, float Dread, float Revelry)
{
    /// <summary>The day's mood, 0..1.</summary>
    public float Sum => Math.Clamp(Home + Food + Standard + Likes + Mist + Leisure + Sites + Relics + (Ways + Hearth) + Dread + Revelry, 0, 1);
}
