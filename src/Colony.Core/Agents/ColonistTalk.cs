using Colony.Core.Industry;

namespace Colony.Core.Agents;

/// <summary>
/// A colonist's side of <see cref="Talk"/>: its favourite things (fixed by id and race, one per category in talk.json),
/// when it last spoke and to whom, and what it thinks of the others it has talked with (-100..100: agreeing and laughing
/// together raise it, quarrels lower it). Opinions only steer what they talk about for now.
/// </summary>
public sealed partial class Colonist
{
    /// <summary>The last tick it spoke or was spoken to (a conversation counts to its end).</summary>
    public long LastSpoke { get; private set; } = long.MinValue / 2;
    private const int PartnersKept = 6;
    private readonly int[] _talkedTo = [-1, -1, -1, -1, -1, -1];
    private readonly long[] _talkedAt = new long[PartnersKept];
    private readonly Dictionary<int, int> _opinions = new();

    /// <summary>Its favourite in each category of <see cref="TalkBook.Categories"/>, in its race's words.</summary>
    public string FavoriteIn(ColonySim sim, int category) => TalkBook.Favorite(Id, Race(sim), category);

    /// <summary>Its favourite things: (category, choice) for every category.</summary>
    public IEnumerable<(FavoriteCategory Category, string Choice)> Favorites(ColonySim sim)
    {
        var cats = TalkBook.Categories;
        for (int i = 0; i < cats.Count; i++) yield return (cats[i], FavoriteIn(sim, i));
    }

    /// <summary>What it thinks of another colonist (0 for strangers).</summary>
    public int OpinionOf(int colonist) => _opinions.TryGetValue(colonist, out int v) ? v : 0;

    /// <summary>Every opinion it holds, by colonist id (ascending).</summary>
    public IEnumerable<(int Colonist, int Opinion)> Opinions => _opinions.OrderBy(kv => kv.Key).Select(kv => (kv.Key, kv.Value));

    internal void Regard(int colonist, int delta)
    {
        if (colonist == Id || delta == 0) return;
        int v = Math.Clamp(OpinionOf(colonist) + delta, -100, 100);
        if (v == 0) _opinions.Remove(colonist);
        else _opinions[colonist] = v;
    }

    /// <summary>Whether it spoke with <paramref name="colonist"/> within <paramref name="gap"/> ticks.</summary>
    internal bool TalkedLately(int colonist, long tick, int gap)
    {
        for (int i = 0; i < PartnersKept; i++)
            if (_talkedTo[i] == colonist && tick - _talkedAt[i] < gap) return true;
        return false;
    }

    /// <summary>Notes a word with <paramref name="colonist"/> lasting until <paramref name="until"/>.</summary>
    internal void Spoke(int colonist, long until)
    {
        LastSpoke = Math.Max(LastSpoke, until);
        int slot = 0;
        for (int i = 0; i < PartnersKept; i++)
        {
            if (_talkedTo[i] == colonist) { slot = i; break; }
            if (_talkedAt[i] < _talkedAt[slot]) slot = i; // else the oldest
        }
        _talkedTo[slot] = colonist;
        _talkedAt[slot] = until;
    }

    /// <summary>Able to say something: awake, up, not fighting or swimming under, a colonist (not folk or a machine).</summary>
    internal bool CanTalk(ColonySim sim) =>
        !Dead && !Downed && !NoNeeds && !IsFolk && !IsMachine && !Bound && !HeadUnder && Task is not (ColonistTask.Fight or ColonistTask.Flee) &&
        !(Task == ColonistTask.Sleep && State == ColonistState.Working);

    private void SnapSaveTalk(BinaryWriter w)
    {
        w.Write(LastSpoke);
        for (int i = 0; i < PartnersKept; i++) { w.Write(_talkedTo[i]); w.Write(_talkedAt[i]); }
        w.Write(_opinions.Count);
        foreach (var (id, v) in Opinions) { w.Write(id); w.Write((sbyte)v); }
        w.Write(LeisureTicks);
    }

    private void SnapLoadTalk(BinaryReader r)
    {
        LastSpoke = r.ReadInt64();
        for (int i = 0; i < PartnersKept; i++) { _talkedTo[i] = r.ReadInt32(); _talkedAt[i] = r.ReadInt64(); }
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++) _opinions[r.ReadInt32()] = r.ReadSByte();
        LeisureTicks = r.ReadInt32();
    }

    /// <summary>The talk state folded into the state hash.</summary>
    internal long TalkHash()
    {
        long h = LastSpoke * 31 + LeisureTicks;
        foreach (var (id, v) in Opinions) h = h * 1000003 + id * 211 + v;
        return h;
    }
}
