using System.Reflection;
using System.Text.Json;
using Colony.Core.Agents;
using Colony.Core.Industry;

namespace Colony.Core.Lore;

/// <summary>A noble tier's words (<c>data/council.json</c> "nobles"): its name per race, the robe its nobles wear and their red trim.</summary>
public sealed class TierDef
{
    public required int Tier { get; init; }
    public required string Name { get; init; }
    public required string?[] Names { get; init; }
    /// <summary>The robe a noble of the tier wears (0xRRGGBB): deeper purple each tier.</summary>
    public required uint Robe { get; init; }
    /// <summary>Their red adornment: "stripe", "collar" (fur round the collar) or "mantle".</summary>
    public required string Trim { get; init; }
    public string NameIn(int race) => (uint)race < (uint)Names.Length && Names[race] is { } s ? s : Name;
}

/// <summary>A noble title: a role that stays when its holder dies (the player names the next), its tier, and who holds it.</summary>
public sealed class Title
{
    public int Id { get; internal init; }
    public int Faction { get; internal init; }
    /// <summary>1 (the lowest) to <see cref="Nobility.Tiers"/>.</summary>
    public int Tier { get; internal set; } = 1;
    /// <summary>The colonist holding it (-1: vacant).</summary>
    public int Holder { get; internal set; } = -1;
    /// <summary>When its holder took it, or it last rose a tier.</summary>
    public long Since { get; internal set; }
    public bool Held => Holder >= 0;
}

/// <summary>A noble's sphere as it stands (derived): their court's room, its reach, and what it gives each room in it.</summary>
public sealed class NobleSphere
{
    public required Title Title { get; init; }
    public required Room Court { get; init; }
    public required (World.TilePos Lo, World.TilePos Hi) Box { get; init; }
    public required int Reach { get; init; }
    public int[] Gifts { get; } = new int[GiftInfo.Count];
}

/// <summary>
/// Nobility (docs/design/culture.md, Nobility): titles in five tiers, a pyramid. A colony has one tier-1 title for every
/// <see cref="Balance.NobleColonistsPer"/> grown champions and every <see cref="Balance.NobleFolkPer"/> folk (vacant ones made at
/// the day's turn); a title rises a tier (<see cref="Promote"/>) only while its tier holds <see cref="Balance.NoblePromoteNeed"/>
/// held titles for each of the tier above, so a High King stands on Dukes, who stand on Earls... Titles are filled by hand
/// (<see cref="Commands.Ennoble"/>), never by themselves, and nobody holds a title and a seat at once (taking one leaves the
/// other). A noble with a court grand enough for their tier (<see cref="Balance.NobleGrandeur"/>) gives what a monument gives
/// to the rooms in their sphere (<see cref="Spheres"/>): mood, work speed, halls rising, folk staying, and a favour of their
/// best field; a vacant title or a poor court gives nothing.
/// </summary>
public sealed class Nobility
{
    private sealed class Data { public required TierDef[] Tiers; }
    private static readonly Lazy<Data> D = new(Load);
    public static IReadOnlyList<TierDef> TierDefs => D.Value.Tiers;
    public static int Tiers => D.Value.Tiers.Length;
    public static TierDef Def(int tier) => D.Value.Tiers[Math.Clamp(tier, 1, Tiers) - 1];
    public static string TierName(int tier, int race) => Def(tier).NameIn(race);

    private readonly List<Title> _titles = new();
    private int _next = 1;
    /// <summary>Bumped on every change (windows rebuild, colonists' robes).</summary>
    public int Version { get; private set; }

    public IReadOnlyList<Title> All => _titles;
    public IEnumerable<Title> Of(int faction) => _titles.Where(t => t.Faction == faction);
    public Title? Title(int id) => _titles.Find(t => t.Id == id);
    /// <summary>The title a colonist holds, or null.</summary>
    public Title? TitleOf(int colonist) => colonist < 0 ? null : _titles.Find(t => t.Holder == colonist);
    /// <summary>Titles of a tier in a colony (held only, or all).</summary>
    public int Count(int faction, int tier, bool held)
    {
        int n = 0;
        foreach (var t in _titles) if (t.Faction == faction && t.Tier == tier && (!held || t.Held)) n++;
        return n;
    }

    /// <summary>The grown champions of a colony (who count toward its titles and seats).</summary>
    public static int Champions(ColonySim sim, int faction)
    {
        int n = 0;
        foreach (var c in sim.Colonists) if (Council.CanSit(c, faction)) n++;
        return n;
    }

    /// <summary>How many tier-1 titles a colony has room for: one per <see cref="Balance.NobleColonistsPer"/> champions, one per <see cref="Balance.NobleFolkPer"/> folk.</summary>
    public static int Slots(ColonySim sim, int faction) =>
        (uint)faction >= (uint)sim.Factions.Count || sim.Factions[faction].IsCiv ? 0
        : Champions(sim, faction) / Balance.NobleColonistsPer + sim.Factions[faction].Folk.Total / Balance.NobleFolkPer;

    /// <summary>A noble's grasp of rule, 0 (untried) to 1 (legendary leadership and speech; leadership counts double).</summary>
    public static float Skill(Colonist? c) =>
        c == null ? 0 : (2f * c.SkillLevel(SkillBook.Leadership) + c.SkillLevel(SkillBook.Speech)) / (3f * SkillBook.MaxLevel);

    /// <summary>How much of a tier's gifts a noble of this skill gives.</summary>
    public static float Factor(float skill) => Balance.NobleFloor + (Balance.NobleCeil - Balance.NobleFloor) * Math.Clamp(skill, 0, 1);

    // ---- Changes ------------------------------------------------------------------------------------------------------

    /// <summary>Something a noble sphere rests on changed (a title, a holder, a court's role or grandeur): the colony's gifts are
    /// worked out again now (on every peer alike).</summary>
    internal void Changed(ColonySim sim, int faction)
    {
        Version++;
        if ((uint)faction < (uint)sim.Factions.Count) sim.Factions[faction].Folk.Relink(sim);
    }

    /// <summary>Keeps a colony's tier-1 titles to its slots: vacant ones made up to them, vacant ones beyond them struck off (those
    /// with no court first). Held titles are never taken away.</summary>
    internal void Keep(ColonySim sim, int faction)
    {
        if ((uint)faction >= (uint)sim.Factions.Count || sim.Factions[faction].IsCiv) return;
        int slots = Slots(sim, faction), have = Count(faction, 1, held: false);
        bool changed = false;
        for (; have < slots; have++)
        {
            _titles.Add(new Title { Id = _next++, Faction = faction, Tier = 1, Since = sim.Tick });
            changed = true;
        }
        while (have > slots)
        {
            var spare = _titles.Where(t => t.Faction == faction && t.Tier == 1 && !t.Held)
                .OrderBy(t => sim.Courts.For(faction, Role.OfTitle(t.Id)) != null).ThenByDescending(t => t.Id).FirstOrDefault();
            if (spare == null) break;
            _titles.Remove(spare);
            sim.Courts.RoleGone(faction, Role.OfTitle(spare.Id));
            have--;
            changed = true;
        }
        if (changed) Changed(sim, faction);
    }

    /// <summary>Null if a colonist may take a title (or the title be left vacant: -1), else why not.</summary>
    public string? EnnobleBlock(ColonySim sim, int faction, int title, int colonist)
    {
        if ((uint)faction >= (uint)sim.Factions.Count || sim.Factions[faction].IsCiv) return "Only a colony ennobles";
        var t = Title(title);
        if (t == null || t.Faction != faction) return "No such title";
        if (colonist < 0) return t.Held ? null : "The title is vacant already";
        var c = sim.Colonists.FirstOrDefault(x => x.Id == colonist);
        if (c == null) return "No such colonist";
        if (!Council.CanSit(c, faction)) return $"{c.Name} cannot hold a title: only the colony's grown, free champions";
        if (t.Holder == colonist) return $"{c.Name} holds it already";
        return null;
    }

    /// <summary>Gives a title to a colonist (who leaves any seat or other title they held: one title at a time), or leaves it vacant.</summary>
    internal string Ennoble(ColonySim sim, int faction, int title, int colonist)
    {
        var t = Title(title)!;
        var f = sim.Factions[faction];
        string name = TierName(t.Tier, f.Race);
        if (colonist < 0)
        {
            var was = sim.Colonists.FirstOrDefault(c => c.Id == t.Holder);
            t.Holder = -1;
            Changed(sim, faction);
            return $"{was?.Name ?? "The holder"} is no longer {name}";
        }
        var c = sim.Colonists.First(x => x.Id == colonist);
        string? left = null;
        if (TitleOf(colonist) is { } old && old != t) { old.Holder = -1; left = TierName(old.Tier, f.Race); }
        if (sim.Council.SeatOf(faction, colonist) is { } seat) { left = Council.Def(seat).NameIn(f.Race); sim.Council.Vacate(sim, faction, seat); }
        t.Holder = colonist;
        t.Since = sim.Tick;
        Changed(sim, faction);
        string text = $"{c.Name} is made {name} of {f.Name}{(left != null ? $", leaving the {left}" : "")}";
        sim.Announce(text, faction, EventKind.Good, c.Id, c.Position);
        sim.Chronicle.Record(sim, faction, ChronicleKind.Council, $"{c.Name} Made {name}", text + ".", t.Tier >= 3 ? 2 : 1, [c], c.Position);
        return text;
    }

    /// <summary>A colonist taking a seat leaves the title they held.</summary>
    internal void Vacate(ColonySim sim, int faction, int colonist)
    {
        if (TitleOf(colonist) is not { } t || t.Faction != faction) return;
        t.Holder = -1;
        Changed(sim, faction);
    }

    /// <summary>Null if a title may rise a tier now, else why not.</summary>
    public string? PromoteBlock(ColonySim sim, int title)
    {
        var t = Title(title);
        if (t == null) return "No such title";
        int race = sim.Factions[t.Faction].Race;
        if (t.Tier >= Tiers) return $"{TierName(t.Tier, race)} is the highest title";
        if (!t.Held) return "Name a holder first: only a held title rises";
        int below = Count(t.Faction, t.Tier, held: true), above = Count(t.Faction, t.Tier + 1, held: false);
        int need = Balance.NoblePromoteNeed * (above + 1);
        if (below < need) return $"A {TierName(t.Tier + 1, race)} must stand on {need} held {TierName(t.Tier, race)} titles ({below} now)";
        return null;
    }

    internal string Promote(ColonySim sim, int title)
    {
        var t = Title(title)!;
        var f = sim.Factions[t.Faction];
        string was = TierName(t.Tier, f.Race);
        t.Tier++;
        t.Since = sim.Tick;
        string now = TierName(t.Tier, f.Race);
        var c = sim.Colonists.FirstOrDefault(x => x.Id == t.Holder);
        string text = $"{c?.Name ?? "The " + was} rises from {was} to {now} of {f.Name}";
        int grandeur = sim.Courts.GrandeurFor(t.Faction, Role.OfTitle(t.Id));
        if (grandeur < Balance.NobleGrandeur[t.Tier - 1]) text += $": their court must reach {Balance.NobleGrandeur[t.Tier - 1]} grandeur for a {now}'s sphere";
        sim.Announce(text, t.Faction, EventKind.Good, c?.Id ?? -1, c?.Position);
        sim.Chronicle.Record(sim, t.Faction, ChronicleKind.Council, $"{c?.Name ?? "A Noble"} Rises to {now}", text + ".", t.Tier >= 3 ? 2 : 1, c == null ? [] : [c], c?.Position);
        Keep(sim, t.Faction); // a tier-1 slot freed
        Changed(sim, t.Faction);
        return text;
    }

    /// <summary>A noble died: their title stands vacant (its court waits) until the player names another.</summary>
    internal void Died(ColonySim sim, Colonist c)
    {
        if (TitleOf(c.Id) is not { } t) return;
        t.Holder = -1;
        Changed(sim, t.Faction);
        string name = TierName(t.Tier, sim.Factions[t.Faction].Race);
        sim.Announce($"The title of {name} stands vacant: {c.Name} is dead. Name the next {name} in the Council window", t.Faction, EventKind.Bad);
    }

    /// <summary>The day's turn: holders who can no longer hold a title (taken captive, gone) lose it; tier-1 titles kept to the slots;
    /// a noble who held court in their court today learns from it.</summary>
    internal void Day(ColonySim sim, int faction)
    {
        foreach (var t in _titles)
        {
            if (t.Faction != faction || !t.Held) continue;
            var c = sim.Colonists.FirstOrDefault(x => x.Id == t.Holder);
            if (c != null && Council.CanSit(c, faction)) continue;
            t.Holder = -1;
            sim.Announce($"The title of {TierName(t.Tier, sim.Factions[faction].Race)} stands vacant: {c?.Name ?? "its holder"} can no longer hold it", faction, EventKind.Bad);
            Changed(sim, faction);
        }
        Keep(sim, faction);
    }

    // ---- Spheres ------------------------------------------------------------------------------------------------------

    /// <summary>The gift a noble's favour gives, by the field of their best skill.</summary>
    public static Gift Favour(Colonist c)
    {
        int best = 0, bestLevel = -1;
        for (int s = 0; s < SkillBook.Count; s++)
            if (s != SkillBook.Leadership && s != SkillBook.Speech && c.SkillLevel(s) > bestLevel) { best = s; bestLevel = c.SkillLevel(s); }
        return SkillBook.Def(best).Group switch
        {
            "labour" => Gift.Porters,
            "crafts" => Gift.WorkSpeed,
            "learning" => Gift.Schooling,
            "care" => Gift.Leaving,
            "combat" => Gift.Valor,
            "social" => Gift.Arrivals,
            _ => Gift.Mood, // performance, tavern
        };
    }

    /// <summary>
    /// What a colony's nobles reach and give now: each held title whose court is at least as grand as its tier asks, its sphere
    /// its tier's reach widened a tile for every <see cref="Balance.GrandeurPerTile"/> over the need (at most
    /// <see cref="Balance.GrandeurReachMax"/>) and by a Sovereign's decree; its gifts its tier's, times how well its holder rules
    /// (<see cref="Factor"/>). Derived (worked out by <see cref="Folk"/> when it links).
    /// </summary>
    public List<NobleSphere> Spheres(ColonySim sim, int faction)
    {
        var list = new List<NobleSphere>();
        foreach (var t in _titles)
        {
            if (t.Faction != faction || !t.Held || sim.Courts.For(faction, Role.OfTitle(t.Id)) is not { } court) continue;
            int need = Balance.NobleGrandeur[t.Tier - 1];
            if (court.Grandeur < need || sim.Rooms.ById(court.Room) is not { } room) continue;
            var c = sim.Colonists.FirstOrDefault(x => x.Id == t.Holder);
            if (c == null) continue;
            int reach = Balance.NobleReach[t.Tier - 1] + Math.Min(Balance.GrandeurReachMax, (court.Grandeur - need) / Balance.GrandeurPerTile)
                        + (int)MathF.Round(Balance.SovereignReach * sim.Council.Decree(sim, faction));
            var s = new NobleSphere { Title = t, Court = room, Box = Folk.Box(room), Reach = reach };
            float k = Factor(Skill(c));
            int i = t.Tier - 1;
            int Scale(int v) => Math.Max(1, (int)MathF.Round(v * k));
            s.Gifts[(int)Gift.Mood] += Scale(Balance.NobleMood[i]);
            s.Gifts[(int)Gift.WorkSpeed] += Scale(Balance.NobleWork[i]);
            s.Gifts[(int)Gift.TierRise] += Scale(Balance.NobleRise[i]);
            s.Gifts[(int)Gift.Leaving] += Scale(Balance.NobleLeaving[i]);
            var favour = Favour(c);
            s.Gifts[(int)favour] += Scale(favour switch { Gift.Mood => Balance.NobleMood[i], Gift.Leaving => Balance.NobleLeaving[i], _ => Balance.NobleWork[i] });
            list.Add(s);
        }
        return list;
    }

    // ---- Dev ----------------------------------------------------------------------------------------------------------

    /// <summary>Dev (<c>--courts</c>): a small pyramid of titles held by the colony's free champions (those on no seat): a tier-3
    /// noble, a tier-2, and tier-1 titles under them, one left vacant (or the tiers given, all held: <c>--dress-lineup=nobles</c>).
    /// Returns what it did.</summary>
    public string StageDemo(ColonySim sim, int faction, int[]? tiers = null)
    {
        var free = sim.Colonists.Where(c => Council.CanSit(c, faction) && sim.Council.SeatOf(faction, c.Id) is null && TitleOf(c.Id) is null)
            .OrderByDescending(c => Skill(c)).ThenBy(c => c.Id).ToList();
        int held = tiers?.Length ?? 5;
        tiers ??= [3, 2, 1, 1, 1, 1];
        int i = 0;
        foreach (int tier in tiers)
        {
            var t = new Title { Id = _next++, Faction = faction, Tier = tier, Since = sim.Tick - Balance.Day * (10 + i) };
            _titles.Add(t);
            if (i < free.Count && i < held) t.Holder = free[i].Id;
            i++;
        }
        Changed(sim, faction);
        return $"{tiers.Length} titles made, {Math.Min(free.Count, held)} held";
    }

    // ---- Snapshot -----------------------------------------------------------------------------------------------------

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(_next);
        w.Write(_titles.Count);
        foreach (var t in _titles) { w.Write(t.Id); w.Write(t.Faction); w.Write((byte)t.Tier); w.Write(t.Holder); w.Write(t.Since); }
    }

    internal void SnapLoad(BinaryReader r)
    {
        _titles.Clear();
        _next = r.ReadInt32();
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            var t = new Title { Id = r.ReadInt32(), Faction = r.ReadInt32() };
            t.Tier = r.ReadByte(); t.Holder = r.ReadInt32(); t.Since = r.ReadInt64();
            _titles.Add(t);
        }
        Version++;
    }

    internal long Hash()
    {
        long h = _next;
        foreach (var t in _titles) h = h * 1000003 + t.Id * 31L + t.Faction * 7 + t.Tier * 3 + t.Holder * 131L + t.Since;
        return h;
    }

    // ---- Data ---------------------------------------------------------------------------------------------------------

    private static Data Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("council.json")
                           ?? throw new InvalidDataException("council.json is not embedded in Colony.Core");
        using var doc = JsonDocument.Parse(stream);
        var races = Catalog.Races;
        var tiers = new List<TierDef>();
        foreach (var e in doc.RootElement.GetProperty("nobles").GetProperty("tiers").EnumerateArray())
        {
            var names = new string?[races.Count];
            for (int r = 0; r < races.Count; r++) names[r] = e.TryGetProperty(races[r].Id, out var v) ? v.GetString() : null;
            string robe = e.GetProperty("robe").GetString()!.TrimStart('#');
            string trim = e.GetProperty("trim").GetString()!;
            if (trim is not ("stripe" or "collar" or "mantle")) throw new InvalidDataException($"council.json: noble trim '{trim}' (stripe, collar or mantle)");
            tiers.Add(new TierDef { Tier = tiers.Count + 1, Name = e.GetProperty("name").GetString()!, Names = names, Robe = Convert.ToUInt32(robe, 16), Trim = trim });
        }
        if (tiers.Count != Balance.NobleGrandeur.Length || tiers.Count != Balance.NobleReach.Length)
            throw new InvalidDataException($"council.json: {tiers.Count} noble tiers, but Balance.cs sets grandeur and reach for {Balance.NobleGrandeur.Length}");
        return new Data { Tiers = tiers.ToArray() };
    }
}
