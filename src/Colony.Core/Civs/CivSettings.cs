namespace Colony.Core.Civs;

/// <summary>How hard the computer-run civilizations push: how fast they build, grow and spread, and how many sites each may hold.</summary>
public enum CivDifficulty : byte { Peaceful, Easy, Normal, Hard }

/// <summary>How long the civilizations have been growing when the player lands (days of their history run at world generation).</summary>
public enum CivHistory : byte { None, Young, Established, Ancient }

/// <summary>
/// The computer-run civilizations a new world is made with (the New colony menu's Neighbours options): how many, how hard
/// they push, and how much of a head start they had. Part of a world's recipe (<see cref="Net.GameSettings.Civs"/>):
/// saves and multiplayer games carry it. <see cref="None"/> (no civilizations) is what tests, tools and old saves get.
/// </summary>
public sealed record CivSettings(int Count = 0, CivDifficulty Difficulty = CivDifficulty.Normal, CivHistory History = CivHistory.Established, int Wild = 0)
{
    /// <summary>The most civilizations a world holds (factions are capped: players plus these stay under <see cref="Combat.Nest.MaxFactions"/>).</summary>
    public const int MaxCount = 8;

    public static readonly CivSettings None = new();
    /// <summary>What the menu starts on: two civilizations and four wild sites, normal, established.</summary>
    public static readonly CivSettings Default = new(2, Wild: 4);

    /// <summary>The most lone sites of wild folk a world holds.</summary>
    public const int MaxWild = 12;

    public bool Any => Count > 0 || Wild > 0;

    /// <summary>Days of history a setting runs before the player lands.</summary>
    public static int HistoryDays(CivHistory h) => h switch
    {
        CivHistory.None => 0,
        CivHistory.Young => Balance.CivHistoryDays[0],
        CivHistory.Established => Balance.CivHistoryDays[1],
        _ => Balance.CivHistoryDays[2],
    };

    public int Days => HistoryDays(History);

    // The count byte's top bit says a wild-folk count follows (records from before wild folk have it clear).
    public void Write(BinaryWriter w)
    {
        w.Write((byte)(Math.Clamp(Count, 0, MaxCount) | 0x80));
        w.Write((byte)Difficulty);
        w.Write((byte)History);
        w.Write((byte)Math.Clamp(Wild, 0, MaxWild));
    }

    public static CivSettings Read(BinaryReader r)
    {
        int count = r.ReadByte();
        var s = new CivSettings(count & 0x7f, (CivDifficulty)r.ReadByte(), (CivHistory)r.ReadByte());
        return (count & 0x80) != 0 ? s with { Wild = r.ReadByte() } : s;
    }

    /// <summary>Short summary for save lists ("2 civilizations, normal").</summary>
    public string Describe() => !Any ? "no neighbours"
        : string.Join(", ", new[] { Count > 0 ? $"{Count} {(Count == 1 ? "civilization" : "civilizations")}" : "", Wild > 0 ? $"{Wild} wild {(Wild == 1 ? "site" : "sites")}" : "" }.Where(s => s.Length > 0))
          + $", {Difficulty.ToString().ToLowerInvariant()}";
}
