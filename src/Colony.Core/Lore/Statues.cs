using Colony.Core.Agents;
using Colony.Core.Industry;
using Colony.Core.Items;
using Colony.Core.World;

namespace Colony.Core.Lore;

/// <summary>What a statue shows. Saved as a byte: add new subjects at the end.</summary>
public enum StatueSubject : byte { Imagined, Colonist, Animal, God, Moment }

/// <summary>How big a statue is: a small one stands about a colonist's height (drawn in the world with its material's
/// generic model), a grand one towers (drawn with its subject's own model, and set in finer glyphs).</summary>
public enum StatueSize : byte { Small, Grand }

/// <summary>The kinds of stuff a statue can be made of: each has its generic model, its characters in a portrait and its
/// lines in a description.</summary>
public enum StatueClass : byte { Stone, Wood, Clay, Glass, Metal, Gem }

/// <summary>What one figure on a statue is: a person (a bust: head and shoulders) or a beast (whole).</summary>
public enum FigureKind : byte { Person, Beast }

/// <summary>
/// One figure on a statue: a person (a face's genes and look, as the portraits make faces: <see cref="Faces.Of(ulong, string, bool)"/>)
/// or a beast (an <see cref="Nature.AnimalKind"/> by index).
/// </summary>
public readonly record struct StatueFigure(FigureKind Kind, ulong Genes, string Look, bool Child, int Beast)
{
    public static StatueFigure Person(ulong genes, string look, bool child = false) => new(FigureKind.Person, genes, look, child, -1);
    public static StatueFigure Of(Nature.AnimalKind kind) => new(FigureKind.Beast, 0, "", false, kind.Index);
    public Face Face => Faces.Of(Genes, Look, Child);
    public Nature.AnimalKind Animal => Nature.Animals.ByIndex(Beast);
}

/// <summary>One stuff a statue can be made of (data/statues.json, materials): the good it costs, its class, its word, its
/// colour (the portrait and the model are tinted with it) and how many units a small or grand one takes.</summary>
public sealed record StatueMaterial(int Index, string Id, StatueClass Class, ItemType Item, string Word, uint Colour, int SmallCost, int GrandCost)
{
    public int Cost(StatueSize size) => size == StatueSize.Grand ? GrandCost : SmallCost;
}

/// <summary>
/// Everything a statue is, decided once when it is carved (or rolled in the dev sandbox) and kept: the facts its portrait
/// draws (material, size, figures, the way the head is turned, the base, whether the base is inscribed) and the facts its
/// description tells (who or what, the maker, when, how well). The description is made from these same facts
/// (<see cref="StatueText.Describe"/>), and adds only what the eye can't check: what the maker meant, what the moment
/// was, the stuff's story. So nothing it says can contradict the picture.
/// </summary>
public sealed class StatueDesign
{
    public int Material { get; init; }
    public StatueSize Size { get; init; }
    public StatueSubject Subject { get; init; }
    /// <summary>The subject: a colonist id, an animal kind index, a god (its index in the pantheon), a chronicle entry id; -1 for none.</summary>
    public int SubjectRef { get; init; } = -1;
    /// <summary>Its name as the maker's colony said it then (a colonist, a god in the maker's race's words, a beast, a
    /// moment's title; for an imagined one, who it is said to be).</summary>
    public string SubjectName { get; init; } = "";
    /// <summary>For a moment: what happened, in a line (the chronicle's). For a god: its realm.</summary>
    public string SubjectText { get; init; } = "";
    /// <summary>For a moment: the names of who it was about, in the order of the figures (the dead stay named).</summary>
    public string[] SubjectNames { get; init; } = [];
    /// <summary>One or two figures, the first the main one (drawn larger).</summary>
    public StatueFigure[] Figures { get; init; } = [];
    /// <summary>The main figure's head: -1 turned to the viewer's left, 0 straight out, 1 to the viewer's right.</summary>
    public int Turn { get; init; }
    /// <summary>The base: 0 a square plinth, 1 a round drum, 2 stepped.</summary>
    public int Base { get; init; }
    /// <summary>A band of writing runs round the base (drawn as a row of marks; what it says is in the description).</summary>
    public bool Inscribed { get; init; }
    /// <summary>0 rough .. 4 masterful: the carver's artistry.</summary>
    public int Quality { get; init; }
    /// <summary>The maker's race: the voice its description is told in.</summary>
    public int Race { get; init; }
    /// <summary>Every roll of its words and the portrait's small choices.</summary>
    public int Seed { get; init; }
    public string Sculptor { get; init; } = "";
    public long Tick { get; init; }
    /// <summary>The gem set into it as a garnish (a <see cref="StatueClass.Gem"/> material's index), or -1 for none.</summary>
    public int Gem { get; init; } = -1;
    /// <summary>Where the gem is set: 0 the eyes, 1 the base.</summary>
    public int GemSetting { get; init; }

    /// <summary>This design with a gem set into it (eyes or base).</summary>
    public StatueDesign WithGem(int gem, int setting) => new()
    {
        Material = Material, Size = Size, Subject = Subject, SubjectRef = SubjectRef, SubjectName = SubjectName, SubjectText = SubjectText,
        SubjectNames = SubjectNames, Figures = Figures, Turn = Turn, Base = Base, Inscribed = Inscribed, Quality = Quality, Race = Race,
        Seed = Seed, Sculptor = Sculptor, Tick = Tick, Gem = gem, GemSetting = setting & 1,
    };

    public StatueMaterial Stuff => Statues.Materials[Math.Clamp(Material, 0, Statues.Materials.Count - 1)];
    public StatueClass Class => Stuff.Class;
    public string Title => StatueText.Title(this);
    public string Description => StatueText.Describe(this);
    /// <summary>A key for caches: the same key, the same portrait.</summary>
    public string Key
    {
        get
        {
            var sb = new System.Text.StringBuilder($"{Material}:{(int)Size}:{Turn}:{Base}:{(Inscribed ? 1 : 0)}:{Gem}:{GemSetting}");
            foreach (var f in Figures) sb.Append(f.Kind == FigureKind.Beast ? $"|b{f.Beast}" : $"|{f.Look}{f.Genes:x16}{(f.Child ? "c" : "")}");
            return sb.ToString();
        }
    }

    internal void Write(BinaryWriter w)
    {
        w.Write(Material); w.Write((byte)Size); w.Write((byte)Subject); w.Write(SubjectRef); w.Write(SubjectName); w.Write(SubjectText);
        w.Write(SubjectNames.Length);
        foreach (var n in SubjectNames) w.Write(n);
        w.Write(Figures.Length);
        foreach (var f in Figures) { w.Write((byte)f.Kind); w.Write(f.Genes); w.Write(f.Look); w.Write(f.Child); w.Write(f.Beast); }
        w.Write((sbyte)Turn); w.Write((byte)Base); w.Write(Inscribed); w.Write((byte)Quality); w.Write(Race); w.Write(Seed);
        w.Write(Sculptor); w.Write(Tick);
        w.Write((sbyte)Gem); w.Write((byte)GemSetting);
    }

    internal static StatueDesign Read(BinaryReader r)
    {
        int material = r.ReadInt32();
        var size = (StatueSize)r.ReadByte();
        var subject = (StatueSubject)r.ReadByte();
        int subjectRef = r.ReadInt32();
        string name = r.ReadString(), text = r.ReadString();
        var names = new string[Math.Clamp(r.ReadInt32(), 0, 8)];
        for (int i = 0; i < names.Length; i++) names[i] = r.ReadString();
        var figures = new StatueFigure[Math.Clamp(r.ReadInt32(), 0, 4)];
        for (int i = 0; i < figures.Length; i++)
            figures[i] = new StatueFigure((FigureKind)r.ReadByte(), r.ReadUInt64(), r.ReadString(), r.ReadBoolean(), r.ReadInt32());
        var d = new StatueDesign
        {
            Material = material, Size = size, Subject = subject, SubjectRef = subjectRef, SubjectName = name, SubjectText = text, SubjectNames = names,
            Figures = figures, Turn = r.ReadSByte(), Base = r.ReadByte(), Inscribed = r.ReadBoolean(), Quality = r.ReadByte(),
            Race = r.ReadInt32(), Seed = r.ReadInt32(), Sculptor = r.ReadString(), Tick = r.ReadInt64(),
        };
        return Net.SnapIO.Before(75) ? d : d.WithGem(r.ReadSByte(), r.ReadByte());
    }

    internal long Hash() =>
        ((((Material * 31L + (int)Size) * 31 + (int)Subject) * 1_000_003 + SubjectRef) * 31 + Turn + 7) * 131 + Base * 17 + Quality * 5 + Seed + Figures.Length * 977L + (Gem + 1) * 7919L + GemSetting * 3;
}

/// <summary>What the player asks a statue to show: a subject kind and which (-1: the carver's choice), or nothing at all
/// (<see cref="Random"/>: any subject, rolled when it is carved).</summary>
public readonly record struct StatueOrder(bool Random, StatueSubject Subject, int Ref)
{
    public static readonly StatueOrder Any = new(true, StatueSubject.Imagined, -1);
}

/// <summary>A statue standing in the world (or, before it is carved, planned there).</summary>
public sealed class Statue
{
    public int Id { get; internal init; }
    public int Faction { get; internal init; }
    public TilePos Cell { get; internal set; }
    /// <summary>0..3, which way it faces (as a blueprint's facing).</summary>
    public int Facing { get; internal set; }
    public StatueDesign Design { get; internal set; } = null!;
}

/// <summary>
/// Statues (docs/design/culture.md, Statues): placed as a blueprint (<see cref="Commands.PlaceStatue"/>) of a material and
/// a size, with a subject asked for or left to chance; haulers bring its stuff, a builder carves it (training Artistry, the
/// carver's skill setting its quality), and on the last stroke its <see cref="StatueDesign"/> is decided: subject, figures,
/// pose, base, inscription. Every choice is a hash of the statue's place, the tick and ids, never of names.
/// </summary>
public sealed class Statues
{
    private readonly List<Statue> _all = new();
    private readonly Dictionary<TilePos, Statue> _byCell = new();
    private readonly Dictionary<TilePos, StatueOrder> _orders = new();
    private int _next;

    public static IReadOnlyList<StatueMaterial> Materials => StatueText.Data.Materials;
    public static StatueMaterial Material(int index) => Materials[Math.Clamp(index, 0, Materials.Count - 1)];
    public static int MaterialIndex(string id)
    {
        for (int i = 0; i < Materials.Count; i++) if (Materials[i].Id == id) return i;
        return -1;
    }

    /// <summary>A blueprint's <see cref="Orders.Blueprint.Material"/>: the stuff and the size in one number.</summary>
    /// <remarks>Bits: 0-7 the stuff, 8 grand, 9-13 the gem garnish + 1 (0: none), 14 where it is set (0 eyes, 1 base), 15 the garnish
    /// stage (a blueprint setting the gem into a statue already carved, its cost the gems).</remarks>
    public static int Code(int material, StatueSize size, int gem = -1, int setting = 0, bool garnish = false) =>
        Math.Clamp(material, 0, Materials.Count - 1) | (size == StatueSize.Grand ? 1 << 8 : 0)
        | (IsGem(gem) ? (gem + 1) << 9 : 0) | (setting & 1) << 14 | (garnish ? 1 << 15 : 0);
    public static (int Material, StatueSize Size) Decode(int code) => (Math.Clamp(code & 255, 0, Materials.Count - 1), (code >> 8 & 1) != 0 ? StatueSize.Grand : StatueSize.Small);
    /// <summary>A code's gem garnish (-1: none), where it is set, and whether the code is the garnish stage.</summary>
    public static (int Gem, int Setting, bool Stage) DecodeGem(int code)
    {
        int gem = (code >> 9 & 31) - 1;
        return (IsGem(gem) ? gem : -1, code >> 14 & 1, (code >> 15 & 1) != 0);
    }
    /// <summary>Whether a material index is a gem (a garnish, or a very dear statue of its own).</summary>
    public static bool IsGem(int material) => (uint)material < (uint)Materials.Count && Materials[material].Class == StatueClass.Gem;
    /// <summary>Cut gems a garnish takes on a statue of this size.</summary>
    public static int GemCount(StatueSize size) => size == StatueSize.Grand ? Balance.StatueGemGrand : Balance.StatueGemSmall;

    /// <summary>Every statue standing, in the order carved.</summary>
    public IReadOnlyList<Statue> All => _all;
    public int Count => _all.Count;
    /// <summary>Bumped whenever a statue is carved or goes (views redraw).</summary>
    public int Version { get; private set; }
    public Statue? At(TilePos cell) => _byCell.GetValueOrDefault(cell);
    public bool Occupied(TilePos cell) => _byCell.ContainsKey(cell);
    /// <summary>What a planned statue in a cell was asked to show (the carver's choice where none was).</summary>
    public StatueOrder OrderAt(TilePos cell) => _orders.TryGetValue(cell, out var o) ? o : StatueOrder.Any;

    internal void Plan(TilePos cell, StatueOrder order)
    {
        if (order.Random) _orders.Remove(cell);
        else _orders[cell] = order;
    }

    internal void Unplan(TilePos cell) => _orders.Remove(cell);

    /// <summary>A statue blueprint was finished: its design is decided now, by its carver (null: nobody's hand, as dev mode).</summary>
    internal Statue? Carve(ColonySim sim, Orders.Blueprint bp, Colonist? carver)
    {
        var (material, size) = Decode(bp.Material);
        var (gem, setting, stage) = DecodeGem(bp.Material);
        if (stage)
        {
            // The garnish: the gems set into the statue already standing.
            if (!_byCell.TryGetValue(bp.Cell, out var standing) || gem < 0)
            {
                if (gem >= 0) sim.Items.Drop(bp.Cell, Materials[gem].Item, GemCount(size)); // its statue went meanwhile
                return null;
            }
            standing.Design = standing.Design.WithGem(gem, setting);
            Version++;
            return standing;
        }
        int seed = (int)(Procedural.Noise.Hash(bp.Cell.X, bp.Cell.Y, bp.Cell.Z * 7919 + (int)(sim.Tick % 1_000_003), 0x5747) * int.MaxValue);
        var design = Design(sim, bp.Faction, material, size, OrderAt(bp.Cell), seed, carver);
        _orders.Remove(bp.Cell);
        var s = new Statue { Id = _next++, Faction = bp.Faction, Cell = bp.Cell, Facing = bp.Facing, Design = design };
        if (_byCell.TryGetValue(bp.Cell, out var old)) _all.Remove(old);
        _all.Add(s);
        _byCell[bp.Cell] = s;
        Version++;
        if (carver != null && (uint)bp.Faction < (uint)sim.Factions.Count)
            sim.Announce(Voice.Say(sim, "statue_carved", bp.Faction, s.Id, ("name", carver.Name), ("title", design.Title)), bp.Faction, EventKind.Good, carver.Id, bp.Cell);
        // A gem asked for: set once the carving stands, its gems brought as a second blueprint.
        if (gem >= 0) sim.Constructions.PlaceGarnish(bp.Cell, Code(material, size, gem, setting, garnish: true), bp.Facing, bp.Faction);
        return s;
    }

    /// <summary>Turns a statue standing in a cell a quarter (by 1) or back (by -1). False if none stands there.</summary>
    internal bool Turn(TilePos cell, int by)
    {
        if (!_byCell.TryGetValue(cell, out var s)) return false;
        s.Facing = (s.Facing + by % 4 + 4) & 3;
        Version++;
        return true;
    }

    /// <summary>Lifts a statue off its plinth whole, to be carried somewhere else (<see cref="Orders.Relocations"/>): it keeps its
    /// id and design. Null if none stands there.</summary>
    internal Statue? Lift(TilePos cell)
    {
        if (!_byCell.Remove(cell, out var s)) return null;
        _all.Remove(s);
        Version++;
        return s;
    }

    /// <summary>Sets a lifted statue down in a cell, facing 0..3 (kept in the order carved, by id). False if one stands there.</summary>
    internal bool Put(Statue s, TilePos cell, int facing)
    {
        if (_byCell.ContainsKey(cell)) return false;
        s.Cell = cell;
        s.Facing = facing & 3;
        int at = _all.FindIndex(x => x.Id > s.Id);
        _all.Insert(at < 0 ? _all.Count : at, s);
        _byCell[cell] = s;
        Version++;
        return true;
    }

    /// <summary>Its stuff given back when a statue is broken up (half of it, and half its gems).</summary>
    internal static void DropRemains(ColonySim sim, Statue s, TilePos at)
    {
        var stuff = s.Design.Stuff;
        sim.Items.Drop(at, stuff.Item, Math.Max(1, stuff.Cost(s.Design.Size) / 2));
        if (s.Design.Gem >= 0) sim.Items.Drop(at, Materials[s.Design.Gem].Item, Math.Max(1, GemCount(s.Design.Size) / 2));
    }

    internal static void WriteStatue(BinaryWriter w, Statue s)
    {
        w.Write(s.Id); w.Write(s.Faction); Net.SnapIO.Write(w, s.Cell); w.Write((byte)s.Facing);
        s.Design.Write(w);
    }

    internal static Statue ReadStatue(BinaryReader r)
    {
        int id = r.ReadInt32(), faction = r.ReadInt32();
        var cell = Net.SnapIO.ReadPos(r);
        int facing = r.ReadByte();
        return new Statue { Id = id, Faction = faction, Cell = cell, Facing = facing, Design = StatueDesign.Read(r) };
    }

    /// <summary>Takes a statue down (its stuff, half of it, left where it stood). False if none stands there.</summary>
    internal bool Remove(ColonySim sim, TilePos cell)
    {
        if (!_byCell.Remove(cell, out var s)) return false;
        _all.Remove(s);
        Version++;
        DropRemains(sim, s, cell);
        return true;
    }

    // ---- Deciding a design --------------------------------------------------------------------------------------

    private static int Roll(int seed, int salt, int n) =>
        n <= 1 ? 0 : Math.Clamp((int)(Procedural.Noise.Hash(seed, salt, n, 0x57A7) * n), 0, n - 1);

    /// <summary>
    /// A statue's design: the subject asked for (or one chosen by the roll: a colonist of the colony, a moment of its
    /// history, a god it knows, a beast, or a face from the carver's head), its figures, its pose and base, its quality
    /// (the carver's artistry; with no carver, rolled). Deterministic in its arguments. Used by carving and by the dev
    /// sandbox (which passes its own seed).
    /// </summary>
    public static StatueDesign Design(ColonySim sim, int faction, int material, StatueSize size, StatueOrder order, int seed, Colonist? carver, int raceOverride = -1)
    {
        int race = raceOverride >= 0 ? Math.Min(raceOverride, Catalog.Races.Count - 1) : (uint)faction < (uint)sim.Factions.Count ? sim.Factions[faction].Race : 0; // (the dev sandbox tries each race's carvers)
        string look = Catalog.Race(race).Look;
        var subject = order.Subject;
        int which = order.Ref;
        if (order.Random)
        {
            // What there is to carve, weighted: the colony's own people and history first.
            var options = new List<(StatueSubject, int)>();
            if (Living(sim, faction).Any()) options.Add((StatueSubject.Colonist, 5));
            if (sim.Chronicle.Of(faction).Any()) options.Add((StatueSubject.Moment, 4));
            if (sim.Faith.Pantheon.Count > 0) options.Add((StatueSubject.God, 2));
            options.Add((StatueSubject.Animal, 2));
            options.Add((StatueSubject.Imagined, 2));
            int total = options.Sum(o => o.Item2), roll = Roll(seed, 1, total);
            foreach (var (s, w) in options)
            {
                if (roll < w) { subject = s; break; }
                roll -= w;
            }
            which = -1;
        }
        int turn = Roll(seed, 2, 3) - 1, plinth = Roll(seed, 3, 3);
        int quality = carver != null ? Math.Clamp(carver.SkillLevel(SkillBook.Artistry) / 4, 0, 4) : Roll(seed, 4, 5);
        string sculptor = carver?.Name ?? "";
        StatueDesign Make(StatueSubject s, int @ref, string name, string text, StatueFigure[] figures, bool inscribed, string[]? names = null) => new()
        {
            Material = Math.Clamp(material, 0, Materials.Count - 1), Size = size, Subject = s, SubjectRef = @ref, SubjectName = name,
            SubjectText = text, SubjectNames = names ?? [], Figures = figures, Turn = turn, Base = plinth, Inscribed = inscribed, Quality = quality, Race = race,
            Seed = seed, Sculptor = sculptor, Tick = sim.Tick,
        };
        bool inscribe = Roll(seed, 5, 3) > 0;
        switch (subject)
        {
            case StatueSubject.Colonist:
            {
                var people = Living(sim, faction).ToList();
                var c = people.FirstOrDefault(x => x.Id == which) ?? (people.Count > 0 ? people[Roll(seed, 6, people.Count)] : null);
                if (c == null) goto default;
                return Make(subject, c.Id, c.Name, "", [StatueFigure.Person(c.Genes, Catalog.Race(Faces.RaceOf(sim, c)).Look, c.IsChild)], inscribe);
            }
            case StatueSubject.God:
            {
                int n = sim.Faith.Pantheon.Count;
                if (n == 0) goto default;
                int god = (uint)which < (uint)n ? which : Roll(seed, 7, n);
                var def = sim.Faith.God(god);
                // Every race carves the gods in its own likeness: a god's face is its own, in the carver's race's look.
                return Make(subject, god, def.NameIn(race), def.RealmIn(race), [StatueFigure.Person(Faces.Mix(god + 1, (int)def.Domain, 0x60D), look)], true);
            }
            case StatueSubject.Animal:
            {
                var all = Nature.Animals.All;
                var kind = (uint)which < (uint)all.Count ? all[which] : all[Roll(seed, 8, all.Count)];
                return Make(subject, kind.Index, kind.Name, "", [StatueFigure.Of(kind)], inscribe && Roll(seed, 9, 2) == 0);
            }
            case StatueSubject.Moment:
            {
                var entries = sim.Chronicle.Of(faction).ToList();
                var e = entries.FirstOrDefault(x => x.Id == which) ?? (entries.Count > 0 ? Greatest(entries, seed) : null);
                if (e == null) goto default;
                var (figures, names) = MomentFigures(sim, e, look, seed);
                return Make(subject, e.Id, e.Title, e.Text, figures, true, names);
            }
            default:
            {
                // From the carver's head: mostly a face nobody wore, now and then a beast out of a dream.
                if (Roll(seed, 10, 5) == 0)
                {
                    var all = Nature.Animals.All;
                    var kind = all[Roll(seed, 11, all.Count)];
                    return Make(StatueSubject.Imagined, -1, "", "", [StatueFigure.Of(kind)], inscribe);
                }
                return Make(StatueSubject.Imagined, -1, "", "", [StatueFigure.Person(Faces.Mix(seed, 0x1A6, faction), look)], inscribe);
            }
        }
    }

    /// <summary>The colony's living champions (not folk, machines or captives): who can sit for a statue.</summary>
    public static IEnumerable<Colonist> Living(ColonySim sim, int faction) =>
        sim.Colonists.Where(c => c.Faction == faction && !c.Dead && !c.IsFolk && !c.IsMachine && !c.IsCaptive);

    /// <summary>Left to chance, a moment is picked among the colony's greatest (weighted by greatness).</summary>
    private static ChronicleEntry Greatest(List<ChronicleEntry> entries, int seed)
    {
        int total = entries.Sum(e => e.Weight * e.Weight), roll = Roll(seed, 12, total);
        foreach (var e in entries)
        {
            if (roll < e.Weight * e.Weight) return e;
            roll -= e.Weight * e.Weight;
        }
        return entries[^1];
    }

    /// <summary>
    /// The figures a moment is carved with: who it was about (a face from life where they still live; else one carved from
    /// the telling, rolled from the moment and who), and the beast where one was slain, or a second person; a moment about
    /// nobody (a war declared, a founding) gets one figure of the people.
    /// </summary>
    private static (StatueFigure[], string[]) MomentFigures(ColonySim sim, ChronicleEntry e, string look, int seed)
    {
        var figures = new List<StatueFigure>();
        var names = new List<string>();
        for (int i = 0; i < e.Subjects.Length; i++)
        {
            if (figures.Count >= 2) break;
            int id = e.Subjects[i];
            var c = sim.Colonists.FirstOrDefault(x => x.Id == id);
            names.Add(i < e.Names.Length ? e.Names[i] : c?.Name ?? "");
            figures.Add(c != null
                ? StatueFigure.Person(c.Genes, Catalog.Race(Faces.RaceOf(sim, c)).Look, c.IsChild)
                : StatueFigure.Person(Faces.Mix(e.Id, id, 0x7E1), look));
            if (e.Beast >= 0) break; // the beast takes the second place
        }
        if (figures.Count == 0) figures.Add(StatueFigure.Person(Faces.Mix(e.Id, seed, 0x7E2), look));
        if (e.Beast >= 0 && figures.Count < 2) figures.Add(StatueFigure.Of(Nature.Animals.ByIndex(e.Beast)));
        return (figures.ToArray(), names.ToArray());
    }

    // ---- Snapshot and hash ------------------------------------------------------------------------------------

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(_next);
        w.Write(_all.Count);
        foreach (var s in _all) WriteStatue(w, s);
        var orders = _orders.ToList();
        orders.Sort((a, b) => a.Key.Z != b.Key.Z ? a.Key.Z.CompareTo(b.Key.Z) : a.Key.Y != b.Key.Y ? a.Key.Y.CompareTo(b.Key.Y) : a.Key.X.CompareTo(b.Key.X));
        w.Write(orders.Count);
        foreach (var (cell, o) in orders) { Net.SnapIO.Write(w, cell); w.Write((byte)o.Subject); w.Write(o.Ref); }
    }

    internal void SnapLoad(BinaryReader r)
    {
        _all.Clear(); _byCell.Clear(); _orders.Clear();
        _next = r.ReadInt32();
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            var s = ReadStatue(r);
            _all.Add(s);
            _byCell[s.Cell] = s;
        }
        int o = r.ReadInt32();
        for (int i = 0; i < o; i++)
        {
            var cell = Net.SnapIO.ReadPos(r);
            _orders[cell] = new StatueOrder(false, (StatueSubject)r.ReadByte(), r.ReadInt32());
        }
        Version++;
    }

    internal long Hash()
    {
        long h = _next * 31L + _all.Count;
        foreach (var s in _all) h = h * 1_000_003 + s.Id * 7 + s.Faction + s.Cell.X * 131L + s.Cell.Y * 8191L + s.Cell.Z + s.Facing * 37 + s.Design.Hash();
        h = h * 17 + _orders.Count;
        return h;
    }
}
