using System.Reflection;
using System.Text.Json;
using Colony.Core.Agents;
using Colony.Core.Civs;
using Colony.Core.Industry;

namespace Colony.Core.Lore;

/// <summary>A custom, one side of a pair (<see cref="Ways"/>): axis <c>a</c>'s sides are <c>1 + 2a</c> and <c>2 + 2a</c>.
/// Saved by number: only append.</summary>
public enum Way : byte
{
    None, Entomb, Burn, Open, Closed, Feast, Fast, Craft, War, Hoard, Give, Written, Spoken,
}

/// <summary>A part of a colony's mood from its ways (<see cref="Ways.MoodParts"/>).</summary>
public enum WayMood : byte { Holiday, Feast, Fast, Closed, Ancestors, Grief, Sore }

/// <summary>A custom's words (<c>data/customs.json</c>): its names, flavour, Chronicle title and holiday, per race.</summary>
public sealed class WayDef
{
    public required Way Way { get; init; }
    public required string Id { get; init; }
    public required int Axis { get; init; }
    public required string Name { get; init; }
    public required string?[] Names { get; init; }
    public required string About { get; init; }
    public required string?[] Abouts { get; init; }
    public required string Title { get; init; }
    public required string?[] Titles { get; init; }
    public required string Holiday { get; init; }
    public required string?[] Holidays { get; init; }
    /// <summary>Its holiday's date: season (0 spring .. 3 winter) and day of the season (from 1).</summary>
    public required int Season { get; init; }
    public required int Day { get; init; }

    private static string In(string?[] by, int race, string plain) => (uint)race < (uint)by.Length && by[race] is { } s ? s : plain;
    public string NameIn(int race) => In(Names, race, Name);
    public string TitleIn(int race) => In(Titles, race, Title);
    public string HolidayIn(int race) => In(Holidays, race, Holiday);
    public string AboutIn(int race) => In(Abouts, race, About);
}

/// <summary>A pair of opposed customs (the dead: entomb or burn).</summary>
public sealed class WayAxis
{
    public required int Index { get; init; }
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required WayDef A { get; init; }
    public required WayDef B { get; init; }
    public WayDef Side(int side) => side == 1 ? A : B;
}

/// <summary>
/// Ways: the customs that make each colony itself (docs/design/culture.md, Ways). Six pairs of opposed customs (the
/// dead, strangers, the table, oaths, wealth, memory); a colony keeps one side of a pair or neither. The player takes a
/// way up with the colony's <b>voices</b> (one at its founding, one more for each great moment of its history and for
/// every four notable ones), and a colony that keeps doing a thing takes to it by itself (each way's <b>lean</b>, moved by
/// deeds: settlers and scholars toward open gates, wars toward closed ones, gifts toward giving freely...). Each way is a
/// small nudge to the rules (see <see cref="Effects"/>), a holiday on the calendar and a Chronicle entry when taken up.
/// The peoples keep ways too, rolled from their leanings (<see cref="PeopleDef.Customs"/>): shared ways warm them to a
/// colony and opposed ones sour them. Ways belong to the colony, never the race: names are the race's words.
/// </summary>
public sealed class Ways
{
    public const int AxisCount = 6;

    private sealed class Data
    {
        public required WayAxis[] Axes;
        public required WayDef[] ByWay; // by (int)Way, [0] unused
    }

    private static readonly Lazy<Data> D = new(Load);

    public static IReadOnlyList<WayAxis> Axes => D.Value.Axes;
    public static WayDef Def(Way w) => D.Value.ByWay[(int)w];
    public static int AxisOf(Way w) => ((int)w - 1) / 2;
    public static Way SideOf(int axis, int side) => side is 1 or 2 ? (Way)(1 + 2 * axis + side - 1) : Way.None;
    /// <summary>The other side of a way's pair.</summary>
    public static Way Opposite(Way w) => w == Way.None ? Way.None : ((int)w & 1) == 1 ? w + 1 : w - 1;

    /// <summary>What one colony keeps.</summary>
    private sealed class Kept
    {
        public readonly Way[] Side = new Way[AxisCount];
        /// <summary>Taken up by the player (it holds a voice), not drifted into.</summary>
        public readonly bool[] Chosen = new bool[AxisCount];
        /// <summary>Per axis: deeds toward its first side (+) or second (−), up to ±<see cref="Balance.WayDrift"/>.</summary>
        public readonly int[] Lean = new int[AxisCount];
        public long GriefUntil, SoreUntil;
    }

    private readonly List<Kept> _kept = new();
    /// <summary>Bumped when a way is taken up or forsaken (views).</summary>
    public int Version { get; private set; }

    private Kept? Of(int faction) => (uint)faction < (uint)_kept.Count ? _kept[faction] : null;

    private Kept Ensure(int faction)
    {
        while (_kept.Count <= faction) _kept.Add(new Kept());
        return _kept[faction];
    }

    /// <summary>The side a colony keeps of an axis (<see cref="Way.None"/> for neither).</summary>
    public Way Side(int faction, int axis) => Of(faction)?.Side[axis] ?? Way.None;

    /// <summary>Whether a colony keeps a way: cheap, for the hot paths.</summary>
    public bool Keeps(int faction, Way w) => w != Way.None && Of(faction) is { } k && k.Side[AxisOf(w)] == w;

    /// <summary>Whether the player took the axis's way up (it holds a voice) rather than the colony drifting into it.</summary>
    public bool ChosenOf(int faction, int axis) => Of(faction)?.Chosen[axis] ?? false;

    /// <summary>How far a colony leans toward an axis's first side (+) or second (−), out of <see cref="Balance.WayDrift"/>.</summary>
    public int LeanOf(int faction, int axis) => Of(faction)?.Lean[axis] ?? 0;

    /// <summary>Whether a colony is grieving a death (a mood weight), or sore over a forsaken way, at a tick.</summary>
    public bool Grieving(int faction, long tick) => Of(faction) is { } k && tick < k.GriefUntil;
    public bool Sore(int faction, long tick) => Of(faction) is { } k && tick < k.SoreUntil;

    /// <summary>The voices a colony has: one for its founding (a great moment), one more for each other great moment of its
    /// history, and one for every four notable ones (ways taken up don't count), at least one and at most one a pair.</summary>
    public int Voices(ColonySim sim, int faction)
    {
        int great = 0, notable = 0;
        foreach (var e in sim.Chronicle.Of(faction))
        {
            if (e.Kind == ChronicleKind.Way) continue;
            if (e.Weight >= 3) great++;
            else if (e.Weight == 2) notable++;
        }
        return Math.Clamp(great + notable / Balance.WayNotablePerVoice, 1, AxisCount);
    }

    /// <summary>Voices spent: ways the player took up.</summary>
    public int Spent(int faction)
    {
        int n = 0;
        if (Of(faction) is { } k)
            foreach (bool c in k.Chosen) if (c) n++;
        return n;
    }

    // ---- Taking up and forsaking ----------------------------------------------------------------------------------------

    /// <summary>
    /// The player takes up a way (spending a voice), or forsakes the one kept of an axis (<paramref name="w"/> None with
    /// the axis: the colony is sore for <see cref="Balance.WaySoreDays"/>; a voice spent on it comes back). Changing sides is
    /// forsaking then taking up. Returns what happened, or why not.
    /// </summary>
    internal string Choose(ColonySim sim, int faction, int axis, Way w)
    {
        if ((uint)axis >= AxisCount) return "No such custom";
        if (w != Way.None && AxisOf(w) != axis) return "That way is not of this custom";
        var f = sim.Factions[faction];
        if (f.IsCiv) return "A people keeps its own ways";
        var k = Ensure(faction);
        var had = k.Side[axis];
        if (had == w) return w == Way.None ? $"{f.Name} keeps no way of {Axes[axis].Name.ToLowerInvariant()}" : $"{f.Name} already keeps {Def(w).NameIn(f.Race).ToLowerInvariant()}";
        if (w != Way.None && Voices(sim, faction) - Spent(faction) + (k.Chosen[axis] ? 1 : 0) <= 0)
            return $"{f.Name} has no voice to spare: a great moment of its history gives another (or four notable ones)";
        if (had != Way.None)
        {
            k.Side[axis] = Way.None;
            k.Chosen[axis] = false;
            k.Lean[axis] = 0;
            k.SoreUntil = sim.Tick + (long)Balance.WaySoreDays * Balance.Day;
            Version++;
            if (w == Way.None)
            {
                string msg = $"{f.Name} forsakes {Def(had).NameIn(f.Race).ToLowerInvariant()}. Its people are sore about it";
                sim.Announce(msg, faction, EventKind.Bad);
                return msg;
            }
        }
        TakeUp(sim, faction, w, chosen: true);
        return $"{f.Name} takes up {Def(w).NameIn(f.Race).ToLowerInvariant()}";
    }

    private void TakeUp(ColonySim sim, int faction, Way w, bool chosen)
    {
        var k = Ensure(faction);
        int axis = AxisOf(w);
        k.Side[axis] = w;
        k.Chosen[axis] = chosen;
        Version++;
        var f = sim.Factions[faction];
        var def = Def(w);
        string name = def.NameIn(f.Race);
        string text = chosen
            ? $"{f.Name} took up a custom: {name.ToLowerInvariant()}. {def.AboutIn(f.Race)}"
            : $"{f.Name} has taken to {name.ToLowerInvariant()} of its own accord. {def.AboutIn(f.Race)}";
        sim.Announce(text, faction, EventKind.Good);
        sim.Chronicle.Record(sim, faction, ChronicleKind.Way, def.TitleIn(f.Race), text, chosen ? 2 : 1, [], null);
    }

    // ---- Drift: what the colony keeps doing ---------------------------------------------------------------------------

    /// <summary>
    /// A deed that leans a colony toward a way. Once an axis it keeps no way of leans all the way
    /// (<see cref="Balance.WayDrift"/>), it takes that way up by itself (no voice spent).
    /// </summary>
    internal void Drift(ColonySim sim, int faction, Way toward, int by = 1)
    {
        if (toward == Way.None || by <= 0 || (uint)faction >= (uint)sim.Factions.Count || sim.Factions[faction].IsCiv) return;
        var k = Ensure(faction);
        int axis = AxisOf(toward), sign = ((int)toward & 1) == 1 ? 1 : -1;
        k.Lean[axis] = Math.Clamp(k.Lean[axis] + sign * by, -Balance.WayDrift, Balance.WayDrift);
        if (k.Side[axis] == Way.None && Math.Abs(k.Lean[axis]) >= Balance.WayDrift && Math.Sign(k.Lean[axis]) == sign)
            TakeUp(sim, faction, toward, chosen: false);
    }

    /// <summary>A champion of a colony died: the colony grieves (not at all if it burns its dead, longer if it entombs them).</summary>
    internal void Died(ColonySim sim, Colonist c)
    {
        if (c.IsFolk || c.IsMachine || c.IsCaptive || sim.Factions[c.Faction].IsCiv) return;
        var k = Ensure(c.Faction);
        int days = Keeps(c.Faction, Way.Burn) ? Balance.GriefDaysBurn : Keeps(c.Faction, Way.Entomb) ? Balance.GriefDaysEntomb : Balance.GriefDays;
        k.GriefUntil = Math.Max(k.GriefUntil, sim.Tick + (long)days * Balance.Day);
    }

    /// <summary>A work was set down: tomes lean the colony toward the written word, songs and paintings toward the spoken;
    /// a tome of a death toward entombing the dead.</summary>
    internal void Made(ColonySim sim, int faction, WorkForm form, ChronicleKind of)
    {
        Drift(sim, faction, form == WorkForm.Tome ? Way.Written : Way.Spoken);
        if (form == WorkForm.Tome && of == ChronicleKind.Death) Drift(sim, faction, Way.Entomb, 2);
    }


    /// <summary>A moment of a colony's history leans its ways: a war on it or a monument sacked toward closed gates; a
    /// monument rising, a great work raised or a relic made toward oaths of craft.</summary>
    internal void Chronicled(ColonySim sim, ChronicleEntry e)
    {
        switch (e.Kind)
        {
            case ChronicleKind.War: case ChronicleKind.Sacked: Drift(sim, e.Faction, Way.Closed, 2); break;
            case ChronicleKind.MonumentRank: case ChronicleKind.RelicMade: Drift(sim, e.Faction, Way.Craft, 2); break;
            case ChronicleKind.GreatWork: Drift(sim, e.Faction, Way.Craft, 4); break;
        }
    }
    // ---- What the ways do ---------------------------------------------------------------------------------------------

    /// <summary>A colony's mood today from its ways (added to every colonist's day): a holiday, feasting or fasting, closed
    /// gates, the honoured dead, grief and a forsaken way.</summary>
    public float Mood(ColonySim sim, int faction)
    {
        float m = 0;
        foreach (var p in MoodParts(sim, faction)) m += p.Mood; // (a - b is a + -b exactly: the same sum as ever)
        return m;
    }

    /// <summary>What makes up <see cref="Mood"/>, in the order it is added: each with the way behind it (the holiday's way;
    /// None for grief and a forsaken way). Inspect lists them among a colonist's thoughts.</summary>
    public IEnumerable<(WayMood What, Way Way, float Mood)> MoodParts(ColonySim sim, int faction)
    {
        if (Of(faction) is not { } k) yield break;
        long tick = sim.Tick;
        if (HolidayOn(faction, tick) is var holiday and not Way.None) yield return (WayMood.Holiday, holiday, Balance.HolidayMood);
        if (k.Side[2] == Way.Feast) yield return (WayMood.Feast, Way.Feast, Balance.FeastMood);
        if (k.Side[2] == Way.Fast) yield return (WayMood.Fast, Way.Fast, -Balance.FastMood);
        if (k.Side[1] == Way.Closed) yield return (WayMood.Closed, Way.Closed, Balance.ClosedMood);
        if (k.Side[0] == Way.Entomb) yield return (WayMood.Ancestors, Way.Entomb, Math.Min(Balance.AncestorMoodMax, Balance.AncestorMood * Ancestors(sim, faction)));
        if (tick < k.GriefUntil) yield return (WayMood.Grief, Way.None, -Balance.GriefMood);
        if (tick < k.SoreUntil) yield return (WayMood.Sore, Way.None, -Balance.WaySoreMood);
    }

    /// <summary>The honoured dead who watch over a colony that entombs them: champions whose deaths are set down in a tome.</summary>
    public static int Ancestors(ColonySim sim, int faction)
    {
        int n = 0;
        foreach (var e in sim.Chronicle.Of(faction))
            if (e.Kind == ChronicleKind.Death && sim.Works.Has(faction, e.Id, WorkForm.Tome)) n++;
        return n;
    }

    /// <summary>The way whose holiday falls on a tick's day for a colony, or None.</summary>
    public Way HolidayOn(int faction, long tick)
    {
        if (Of(faction) is not { } k) return Way.None;
        var date = Calendar.Of(tick);
        foreach (var w in k.Side)
            if (w != Way.None && Def(w) is var d && d.Season == date.Season && d.Day == date.Day) return w;
        return Way.None;
    }

    /// <summary>Settlers a colony draws, as a share of the usual.</summary>
    public float SettlerRate(int faction) => Keeps(faction, Way.Open) ? Balance.OpenSettlers : Keeps(faction, Way.Closed) ? Balance.ClosedSettlers : 1f;
    /// <summary>The chance of a visiting scholar, as a share of the usual.</summary>
    public float ScholarRate(int faction) => Keeps(faction, Way.Open) ? Balance.OpenScholars : 1f;
    /// <summary>A champion's work speed from its oaths.</summary>
    public float WorkRate(int faction) => Keeps(faction, Way.Craft) ? 1 + Balance.OathBoost : Keeps(faction, Way.War) ? 1 - Balance.OathCost : 1f;
    /// <summary>A champion's blows from its oaths.</summary>
    public float StrikeRate(int faction) => Keeps(faction, Way.War) ? 1 + Balance.OathBoost : Keeps(faction, Way.Craft) ? 1 - Balance.OathCost : 1f;
    /// <summary>What a gift is worth in regard, as a share of the usual.</summary>
    public float GiftRate(int faction) => Keeps(faction, Way.Give) ? Balance.GiveGifts : Keeps(faction, Way.Hoard) ? Balance.HoardGifts : 1f;
    /// <summary>A colony's prices with the peoples: what it pays (lower is better for it) and what it is paid.</summary>
    public (float Ask, float Bid) Prices(int faction) =>
        Keeps(faction, Way.Hoard) ? (1 - Balance.HoardBargain, 1 + Balance.HoardBargain) :
        Keeps(faction, Way.Give) ? (1 + Balance.GiveBargain, 1 - Balance.GiveBargain) : (1f, 1f);
    /// <summary>The time a work of a form takes, as a share of the usual.</summary>
    public float WorkTime(int faction, WorkForm form) =>
        Keeps(faction, Way.Written) ? (form == WorkForm.Tome ? Balance.WordFast : Balance.WordSlow) :
        Keeps(faction, Way.Spoken) ? (form == WorkForm.Tome ? Balance.WordSlow : Balance.WordFast) : 1f;
    /// <summary>How long an interview takes, as a share of the usual.</summary>
    public float InterviewTime(int faction) => Keeps(faction, Way.Spoken) ? Balance.SpokenInterview : 1f;

    /// <summary>What a way does, in words (from <see cref="Balance"/>), for its tooltip.</summary>
    public static string Effects(Way w) => w switch
    {
        Way.Entomb => $"Grief over a death lasts {Balance.GriefDaysEntomb} days (usually {Balance.GriefDays}); each champion whose death is set down in a tome watches over the colony: +{Pct(Balance.AncestorMood)} mood each, up to +{Pct(Balance.AncestorMoodMax)}",
        Way.Burn => $"No grief lingers over a death (usually {Balance.GriefDays} days)",
        Way.Open => $"Settlers ×{Balance.OpenSettlers:0.##}, visiting scholars ×{Balance.OpenScholars:0.##}",
        Way.Closed => $"Settlers ×{Balance.ClosedSettlers:0.##}; +{Pct(Balance.ClosedMood)} mood",
        Way.Feast => $"Colonists eat ×{Balance.FeastEat:0.##}; +{Pct(Balance.FeastMood)} mood",
        Way.Fast => $"Colonists eat ×{Balance.FastEat:0.##}; −{Pct(Balance.FastMood)} mood",
        Way.Craft => $"Champions work +{Pct(Balance.OathBoost)} faster and strike −{Pct(Balance.OathCost)}",
        Way.War => $"Champions strike +{Pct(Balance.OathBoost)} harder and work −{Pct(Balance.OathCost)}",
        Way.Hoard => $"Prices with the peoples {Pct(Balance.HoardBargain)} better both ways; gifts warm them ×{Balance.HoardGifts:0.##}",
        Way.Give => $"Gifts warm the peoples ×{Balance.GiveGifts:0.##} and trade ×{Balance.GiveTrade:0.##}; prices {Pct(Balance.GiveBargain)} worse",
        Way.Written => $"Tomes take ×{Balance.WordFast:0.##} the time, songs and paintings ×{Balance.WordSlow:0.##}",
        Way.Spoken => $"Songs and paintings take ×{Balance.WordFast:0.##} the time, tomes ×{Balance.WordSlow:0.##}; interviews ×{Balance.SpokenInterview:0.##}",
        _ => "",
    };

    /// <summary>What leans a colony toward a way by itself.</summary>
    public static string Leans(Way w) => w switch
    {
        Way.Entomb => "tomes written of the colony's dead",
        Way.Burn => "champions dying in battle",
        Way.Open => "settlers arriving, scholars visiting",
        Way.Closed => "wars against it, its monuments sacked",
        Way.Feast => "a season with full stores",
        Way.Fast => "a season of hunger",
        Way.Craft => "relics made, great works raised, monuments rising in rank",
        Way.War => "foes struck down",
        Way.Hoard => "trade with the peoples",
        Way.Give => "gifts to the peoples",
        Way.Written => "tomes written",
        Way.Spoken => "songs made and paintings painted",
        _ => "",
    };

    private static string Pct(float f) => $"{MathF.Round(f * 100):0}%";

    // ---- The day ------------------------------------------------------------------------------------------------------

    /// <summary>A colony's day (from <see cref="Society"/>, before mood): its holiday is announced; at a season's turn, how
    /// it ate leans it toward feasting or fasting.</summary>
    internal void Day(ColonySim sim, int faction, bool hungry, float foodDays)
    {
        if (sim.Factions[faction].IsCiv) return;
        long tick = sim.Tick;
        var date = Calendar.Of(tick);
        if (HolidayOn(faction, tick) is var w and not Way.None)
        {
            var f = sim.Factions[faction];
            sim.Announce(Voice.Say(sim, "holiday", faction, (int)w, ("holiday", Def(w).HolidayIn(f.Race)), ("colony", f.Name)), faction, EventKind.Good);
        }
        if (date.Day == 1 && tick > 0)
        {
            if (hungry) Drift(sim, faction, Way.Fast);
            else if (foodDays >= Balance.FeastFoodDays) Drift(sim, faction, Way.Feast);
        }
    }

    // ---- The peoples' ways --------------------------------------------------------------------------------------------

    /// <summary>The way a civilization keeps of an axis: rolled from its seed against its people's leanings and a weight of
    /// 1 for neither. A function of the civilization alone: nothing to save.</summary>
    public static Way CivSide(Civilization civ, int axis)
    {
        var a = Axes[axis];
        var lean = civ.People.Customs;
        float wa = lean.TryGetValue(a.A.Id, out var x) ? x : 0, wb = lean.TryGetValue(a.B.Id, out var y) ? y : 0;
        float roll = Procedural.Noise.Hash(civ.Seed, axis, 0x3a75, 7) * (wa + wb + 1);
        return roll < wa ? a.A.Way : roll < wa + wb ? a.B.Way : Way.None;
    }

    /// <summary>How a colony's ways sit with a people's: the ways they share and the ways they hold opposed.</summary>
    public (int Shared, int Opposed) Accord(Civilization civ, int faction)
    {
        if (Of(faction) is not { } k) return (0, 0);
        int shared = 0, opposed = 0;
        for (int a = 0; a < AxisCount; a++)
        {
            var mine = k.Side[a];
            if (mine == Way.None) continue;
            var theirs = CivSide(civ, a);
            if (theirs == mine) shared++;
            else if (theirs != Way.None) opposed++;
        }
        return (shared, opposed);
    }

    /// <summary>What shared and opposed ways add to a people's opinion of a colony.</summary>
    public int Warmth(Civilization civ, int faction)
    {
        var (s, o) = Accord(civ, faction);
        return s * Balance.WayShared - o * Balance.WayOpposed;
    }

    // ---- Dev ----------------------------------------------------------------------------------------------------------

    /// <summary>Dev only (the monuments demo, <c>--ways</c>): a colony takes up a few ways, and leans toward others.</summary>
    public void StageDemo(ColonySim sim, int faction)
    {
        TakeUp(sim, faction, Way.Entomb, chosen: true);
        TakeUp(sim, faction, Way.Feast, chosen: false);
        TakeUp(sim, faction, Way.Craft, chosen: true);
        var k = Ensure(faction);
        k.Lean[1] = Balance.WayDrift / 2;
        k.Lean[5] = -Balance.WayDrift * 3 / 4;
    }

    // ---- Snapshot -----------------------------------------------------------------------------------------------------

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(_kept.Count);
        foreach (var k in _kept)
        {
            for (int a = 0; a < AxisCount; a++) { w.Write((byte)k.Side[a]); w.Write(k.Chosen[a]); w.Write(k.Lean[a]); }
            w.Write(k.GriefUntil); w.Write(k.SoreUntil);
        }
    }

    internal void SnapLoad(BinaryReader r)
    {
        _kept.Clear();
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            var k = new Kept();
            for (int a = 0; a < AxisCount; a++) { k.Side[a] = (Way)r.ReadByte(); k.Chosen[a] = r.ReadBoolean(); k.Lean[a] = r.ReadInt32(); }
            k.GriefUntil = r.ReadInt64(); k.SoreUntil = r.ReadInt64();
            _kept.Add(k);
        }
        Version++;
    }

    internal long Hash()
    {
        long h = _kept.Count;
        foreach (var k in _kept)
        {
            for (int a = 0; a < AxisCount; a++) h = h * 31 + (long)k.Side[a] * 7 + (k.Chosen[a] ? 3 : 0) + k.Lean[a] * 131L;
            h = h * 31 + k.GriefUntil * 17 + k.SoreUntil;
        }
        return h;
    }

    // ---- Data ---------------------------------------------------------------------------------------------------------

    private static InvalidDataException Bad(string message) => new($"customs.json: {message}");

    private static readonly string[] AxisIds = ["dead", "gates", "table", "oaths", "wealth", "word"];
    private static readonly string[] SideIds = ["entomb", "burn", "open", "closed", "feast", "fast", "craft", "war", "hoard", "give", "written", "spoken"];

    private static Data Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("customs.json")
                           ?? throw new InvalidDataException("customs.json is not embedded in Colony.Core");
        using var doc = JsonDocument.Parse(stream);
        var races = Catalog.Races;
        string?[] PerRace(JsonElement e, string suffix)
        {
            var by = new string?[races.Count];
            for (int r = 0; r < races.Count; r++) by[r] = e.TryGetProperty(races[r].Id + suffix, out var v) ? v.GetString() : null;
            return by;
        }
        var axes = new WayAxis[AxisCount];
        var byWay = new WayDef[1 + 2 * AxisCount];
        foreach (var ax in doc.RootElement.GetProperty("axes").EnumerateArray())
        {
            string id = ax.GetProperty("id").GetString()!;
            int index = Array.IndexOf(AxisIds, id);
            if (index < 0) throw Bad($"unknown custom '{id}' (the game knows {string.Join(", ", AxisIds)})");
            if (axes[index] is not null) throw Bad($"custom '{id}' twice");
            var sides = ax.GetProperty("sides").EnumerateArray().ToArray();
            if (sides.Length != 2) throw Bad($"custom '{id}' needs two sides");
            var defs = new WayDef[2];
            for (int s = 0; s < 2; s++)
            {
                var e = sides[s];
                string sid = e.GetProperty("id").GetString()!;
                if (sid != SideIds[2 * index + s]) throw Bad($"custom '{id}': side {s + 1} must be '{SideIds[2 * index + s]}'");
                var date = e.GetProperty("date").EnumerateArray().Select(d => d.GetInt32()).ToArray();
                if (date.Length != 2 || date[0] is < 0 or > 3 || date[1] < 1 || date[1] > Balance.SeasonDays) throw Bad($"way '{sid}': date is [season 0-3, day 1-{Balance.SeasonDays}]");
                var way = SideOf(index, s + 1);
                defs[s] = byWay[(int)way] = new WayDef
                {
                    Way = way, Id = sid, Axis = index, Name = e.GetProperty("name").GetString()!, Names = PerRace(e, ""),
                    About = e.GetProperty("about").GetString()!, Abouts = PerRace(e, "_about"), Title = e.GetProperty("title").GetString()!, Titles = PerRace(e, "_title"),
                    Holiday = e.GetProperty("holiday").GetString()!, Holidays = PerRace(e, "_holiday"), Season = date[0], Day = date[1],
                };
            }
            axes[index] = new WayAxis { Index = index, Id = id, Name = ax.GetProperty("name").GetString()!, A = defs[0], B = defs[1] };
        }
        for (int a = 0; a < AxisCount; a++)
            if (axes[a] is null) throw Bad($"custom '{AxisIds[a]}' is missing");
        foreach (var p in Peoples.All)
            foreach (var key in p.Customs.Keys)
                if (Array.IndexOf(SideIds, key) < 0) throw new InvalidDataException($"peoples.json: {Catalog.Race(p.Race).Id} {p.Kind} customs: unknown way '{key}'");
        return new Data { Axes = axes, ByWay = byWay };
    }
}
