namespace Colony.Core.Nature;

/// <summary>
/// A group of the land's animals somewhere on the map (docs/design/wildlife.md, Roaming): a kind, a head count and a place,
/// moved a leg at a time a few times a minute. Near a colony's people it comes into being as animals (<see cref="Out"/>), and
/// folds back into a roamer when they wander off; slain ones are gone for good. Ravagers keep away from the colonies until a
/// colony's scent draws them (<see cref="Drawn"/>).
/// </summary>
public sealed class Roamer
{
    public int Id { get; }
    public AnimalKind Kind { get; }
    public int Count { get; internal set; }
    /// <summary>Where it is (a column), and where it was at its last move (<see cref="MovedAt"/>), for drawing it in between.</summary>
    public int X { get; internal set; }
    public int Y { get; internal set; }
    public int FromX { get; internal set; }
    public int FromY { get; internal set; }
    public long MovedAt { get; internal set; }
    /// <summary>Where its leg goes.</summary>
    public int ToX { get; internal set; }
    public int ToY { get; internal set; }
    /// <summary>The colony whose scent it follows (-1: none).</summary>
    public int Drawn { get; internal set; } = -1;
    /// <summary>On the map as animals now (each carries this roamer's id).</summary>
    public bool Out { get; internal set; }
    /// <summary>It may not come out before this (after wandering off: out of sight a while).</summary>
    internal long RestUntil;
    /// <summary>Of its animals out, how many have wandered off back into it so far.</summary>
    internal int Back;

    public Roamer(int id, AnimalKind kind, int count, int x, int y)
    {
        Id = id;
        Kind = kind;
        Count = count;
        X = FromX = ToX = x;
        Y = FromY = ToY = y;
    }

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(Id); w.Write((ushort)Kind.Index); w.Write(Count); w.Write(X); w.Write(Y); w.Write(FromX); w.Write(FromY); w.Write(MovedAt);
        w.Write(ToX); w.Write(ToY); w.Write(Drawn); w.Write(Out); w.Write(RestUntil); w.Write(Back);
    }

    internal static Roamer SnapLoad(BinaryReader r)
    {
        int id = r.ReadInt32();
        var kind = Animals.ByIndex(r.ReadUInt16());
        int count = r.ReadInt32(), x = r.ReadInt32(), y = r.ReadInt32();
        return new Roamer(id, kind, count, x, y)
        {
            FromX = r.ReadInt32(), FromY = r.ReadInt32(), MovedAt = r.ReadInt64(), ToX = r.ReadInt32(), ToY = r.ReadInt32(),
            Drawn = r.ReadInt32(), Out = r.ReadBoolean(), RestUntil = r.ReadInt64(), Back = r.ReadInt32(),
        };
    }

    internal long[] Hash() => [Id, Kind.Index, Count, X, Y, ToX, ToY, Drawn, Out ? 1 : 0, RestUntil, Back];
}
