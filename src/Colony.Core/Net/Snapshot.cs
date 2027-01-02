using System.IO.Compression;
using Colony.Core.Procedural;
using Colony.Core.World;

namespace Colony.Core.Net;

/// <summary>Binary helpers for snapshots.</summary>
internal static class SnapIO
{
    /// <summary>Version of the snapshot being read (on this thread): sections added later are skipped in older ones.</summary>
    [ThreadStatic] public static int ReadVersion;
    /// <summary>Reading a snapshot older than <paramref name="version"/> (0, not set: the current one).</summary>
    public static bool Before(int version) => ReadVersion != 0 && ReadVersion < version;

    public static void Write(this BinaryWriter w, TilePos p) { w.Write(p.X); w.Write(p.Y); w.Write(p.Z); }
    public static TilePos ReadPos(this BinaryReader r) => new(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());

    public static void WriteInts(this BinaryWriter w, int[] a)
    {
        w.Write(a.Length);
        w.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(a.AsSpan()));
    }

    public static int[] ReadInts(this BinaryReader r)
    {
        var a = new int[r.ReadInt32()];
        r.BaseStream.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(a.AsSpan()));
        return a;
    }

    public static void WriteShorts(this BinaryWriter w, short[] a)
    {
        w.Write(a.Length);
        w.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(a.AsSpan()));
    }

    public static short[] ReadShorts(this BinaryReader r)
    {
        var a = new short[r.ReadInt32()];
        r.BaseStream.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(a.AsSpan()));
        return a;
    }

    public static void WriteBools(this BinaryWriter w, bool[] a)
    {
        w.Write(a.Length);
        w.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(a.AsSpan()));
    }

    public static bool[] ReadBools(this BinaryReader r)
    {
        var a = new bool[r.ReadInt32()];
        r.BaseStream.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(a.AsSpan()));
        return a;
    }

    public static void WriteFloats(this BinaryWriter w, float[] a)
    {
        w.Write(a.Length);
        foreach (float v in a) w.Write(v);
    }

    public static void ReadFloatsInto(this BinaryReader r, float[] into)
    {
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            float v = r.ReadSingle();
            if (i < into.Length) into[i] = v;
        }
    }

    public static void Section(this BinaryWriter w, string name)
    {
        if (w.BaseStream is SectionMeter meter) meter.Begin(name);
        w.Write(name);
    }

    /// <summary>
    /// Gzip written in pieces compressed side by side: what is written is cut into 4 MB pieces, each compressed as its own
    /// gzip member on a worker, the members written in order (concatenated members are one gzip stream to any reader:
    /// <see cref="GZipStream"/> reads them as one). The bytes come out the same for the same input, whatever the threads do.
    /// A big map's save spent most of its time compressing on one thread.
    /// </summary>
    internal sealed class ParallelGzip(Stream inner) : Stream
    {
        private const int Piece = 4 << 20;
        private readonly Queue<Task<byte[]>> _pending = new();
        private readonly int _inFlight = Math.Max(2, Environment.ProcessorCount);
        private byte[] _buffer = new byte[Piece];
        private int _filled;
        private bool _sent;

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> data)
        {
            while (data.Length > 0)
            {
                int n = Math.Min(data.Length, Piece - _filled);
                data[..n].CopyTo(_buffer.AsSpan(_filled));
                _filled += n;
                data = data[n..];
                if (_filled == Piece) Send();
            }
        }

        public override void WriteByte(byte value)
        {
            _buffer[_filled++] = value;
            if (_filled == Piece) Send();
        }

        private void Send()
        {
            if (_filled == 0) return;
            _sent = true;
            var piece = _buffer;
            int length = _filled;
            _pending.Enqueue(Task.Run(() =>
            {
                using var ms = new MemoryStream(length / 3);
                using (var gz = new GZipStream(ms, CompressionLevel.Fastest, leaveOpen: true)) gz.Write(piece, 0, length);
                return ms.ToArray();
            }));
            _buffer = new byte[Piece];
            _filled = 0;
            while (_pending.Count >= _inFlight) inner.Write(_pending.Dequeue().Result);
        }

        public override void Flush() { }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Send();
                while (_pending.Count > 0) inner.Write(_pending.Dequeue().Result);
                if (!_sent) { using var empty = new GZipStream(inner, CompressionLevel.Fastest, leaveOpen: true); } // (nothing written is still gzip)
                inner.Flush();
            }
            base.Dispose(disposing);
        }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    /// <summary>
    /// Counts what a snapshot writes, section by section (bytes before compression, and time: diagnostics for the bench,
    /// <see cref="Snapshot.LastWriteTimings"/>; nothing written depends on it).
    /// </summary>
    internal sealed class SectionMeter(Stream inner) : Stream
    {
        private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
        private readonly List<(string Name, double Ms, long Bytes)> _done = new();
        private string _name = "start";
        private long _bytes, _from;
        private double _at;

        public void Begin(string name)
        {
            double now = _clock.Elapsed.TotalMilliseconds;
            _done.Add((_name, now - _at, _bytes - _from));
            (_name, _at, _from) = (name, now, _bytes);
        }

        /// <summary>The sections that took longest or wrote most, then the totals.</summary>
        public string Report()
        {
            Begin("end");
            var top = _done.Where(s => s.Ms >= 5 || s.Bytes >= 256 * 1024).OrderByDescending(s => s.Ms)
                .Select(s => $"{s.Name} {s.Ms:0} ms {s.Bytes / 1024} KB");
            return string.Join(", ", top) + $"; all {_clock.ElapsedMilliseconds} ms {_bytes / 1024} KB uncompressed";
        }

        public override void Write(byte[] buffer, int offset, int count) { inner.Write(buffer, offset, count); _bytes += count; }
        public override void Write(ReadOnlySpan<byte> buffer) { inner.Write(buffer); _bytes += buffer.Length; }
        public override void WriteByte(byte value) { inner.WriteByte(value); _bytes++; }
        public override void Flush() => inner.Flush();
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => _bytes;
        public override long Position { get => _bytes; set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
    }

    public static void Section(this BinaryReader r, string name)
    {
        string got = r.ReadString();
        if (got != name) throw new InvalidDataException($"snapshot out of step: expected section '{name}', found '{got}'");
    }

    /// <summary>Rebuilds a dictionary in its current enumeration order, so its order no longer depends on past removals.</summary>
    public static void Compact<TKey, TValue>(this Dictionary<TKey, TValue> d) where TKey : notnull
    {
        var items = d.ToList();
        d.Clear();
        foreach (var (k, v) in items) d.Add(k, v);
    }

    public static void Compact<T>(this HashSet<T> s)
    {
        var items = s.ToList();
        s.Clear();
        foreach (var v in items) s.Add(v);
    }
}

/// <summary>
/// The whole game state in one blob: regenerate the terrain from <see cref="GameSettings"/>, then lay back the chunks
/// changed since, the water, plants, items, orders, zones, rooms, blueprints, waterworks, colonies (societies, homes)
/// and colonists. Taking one first <see cref="ColonySim.Settle"/>s the live game (colonists put down what they were
/// doing, rebuildable caches are cleared, containers are compacted), and the live game goes on from exactly the
/// state a loaded copy starts from, so a snapshot loads bit-identical (tested by playing both on). Far faster than
/// replaying a long game, and what a host sends a player who joins.
/// </summary>
public static class Snapshot
{
    private const string Magic = "COLONYSNAP";
    /// <summary>68: the inn (each mead hall open to travellers and its revelry, each champion's shows, what each colony has heard told, the travellers staying and what they know). 67: a god that wants folk (each colony's open demand, when it asks next, folk given and refused, the last offering). 66: faith (the world's pantheon and seed, each champion's god and devotion, each colony's known gods, favoured god, favour, boons and omens, each temple's god). 65: the council (each colony's seats, who holds them and since when, foes its champions felled; every councillor's petition). 64: each colonist's genes (its face). 63: ways (each colony's customs, whether chosen, its leanings, when its grief and soreness end). 62: epithets (each colonist's, and the wounds, falls and foes felled that earn them; who slew whom; a captive's epithet) and each colony's banner. 61: works of the chronicle (tomes, paintings and songs, where each is kept, who made it and from whom; scholars visiting libraries) and who remembers each moment of it. 60: the chronicle (every colony's entries, eras and firsts) and when each colonist joined its colony. 59: crates a workshop keeps itself (a part placed by its room, a room whose crates are placed by hand). 58: flora no longer writes its index order (plants are kept sorted by cell). 57: dormers on roofs. 56: each event's kind, subject and place (the alerts and letters). 55: scouting parties, levies at ease. 54: a charter's upkeep unpaid (a room's flag). 53: folk fields (the farm plots a colony handed to its folk). 52: what each colony has seen (the fog of war). 51: roaming animals (every roaming group, its leg and whether it is out; each animal's group; a raiding pack's strength and toll; each colony's scent). 50: water animals (a semiaquatic animal running for the water). 49: land animals (each animal, its mode, herd, target and timers; the hunted ranges and the next ravager) and a colonist's hunt order. 48: talk and leisure (when each colonist last spoke, to whom lately, its opinions of the others, its time at leisure today). 47: the sky islands found (until visited one is drawn as plain cloud). 46: each civilization's style (how it builds). 45: swimming (each colonist's skill and breath); a civilization names its people by a key (race, wild) that a new race doesn't shift. 44: forests growing back (the saplings growing). 43: harvest limits (each colony's per crop). 42: several recipes a machine (each order, its priority, stock limit and round-robin credit). 41: relics (every relic, its traits, place and story; colonies' commissions; who frost has slowed). 39: captives lie bound until escorted. 38: a colony short of food (its factory work puts food first). 37: captives (a colonist's fate, who it was taken from, when, and whether a levy; the colonists the peoples hold). 36: wars between peoples (each, and a war band's target site). 35: a colonist's pack (its inventory beyond gear and load); ruins (sites razed or abandoned; a war's razing and sites razed; how long a site has stood empty). 34: sites lost and taken (a room taken in war; a site that is a colony's heart held; each war's sites and hearts taken). 33: levies (which colonists are levies, each hall's levy; war bands with levies laying siege; sites' levies, sieges and sacks). 32: war (each war, truce and war band; a colonist's foe, next blow and where it runs to). 31: monuments stand in storeys, and the wildlife section and a colonist's nest order are no longer written. 27: computer-run civilizations (their settings in the header; each civilization, its sites and opinions). 24: monuments as workshops (each cultural site's store, good made in all, perk levels, keeper and festival; upkeep is gone). 23: monuments (each cultural site's rank and name, its upkeep kept; a hall's rise counted in steps). 22: each colony's race (dwarves or aliens; the high bit: chosen). 21: porters (folk who haul: each hall's setting, and which colonists are porters). 18: folk (halls, their tiers and folk on the move). 17: the world-generation choices in the settings (older snapshots rebuild with the first generator). 16: conveyor ends work with their 3x3 (and goods record reserved room). 15: conveyor belts, power per colony. 14: who plays each colony. 13: stockpiles with settings. 12: machines are driven (who drives which). 11: waterfall mist (and time spent in it). 10: dev mode. 9: machines (kind, fuel). 8: unseen cavern cells per chunk. 7: order priorities. 6: blueprints built from another cell (decks, stairs). 5: machine stock limits. 4: trade depots and deals (a seventh work type). 3: storage racks and grass regrowth. Versions 2-4 still
    /// load (without what came later).</summary>
    private const int Version = 94; // 94: the grade of rods each colony has made (Dowsings), each dowsing's grade. 93: engravings keep their place in a composition, and the plans waiting for an engraver. 92: engravings. 91: pump stacks (Pump.Stack). 90: machines named (Machinery labels). 89: homes given to someone (Home.Assigned). 88: the settings carry where the first colony embarked (GameSettings.Embark). 87: consoles' operators (the folk posted, what it shut against a threat and when it last saw one; each colonist's console and hall if it is one). 86: consoles keep no links (they work everything of their colony in reach). 85: consoles (links, switches asked) and net traps (stage, catch); animals caged or kept; barred plain doors; pumps stopped; retracting drawbridges. 84: doors and gates (one entity up to 20x20, of a stuff, shut or open, battered) and drawbridges of lanes, a stuff and hit points. 83: dowsings (asked, waiting with the pull felt, read with their hazes). 82: a court's hoard (treasure brought straight in, no crates) and its spot. 81: what each champion has on (clothes worn away and mended). 80: a people's champion's duty (the cell it works at once at its spot, until when). 79: each colonist's calling (what it has become by the work it has done). 78: courts (rooms given to roles, their furnishing set up, treasure, grandeur) and noble titles (tier, holder); council seats saved with their count (eight now). 77: statues and workshop stations being moved (each move, where it stands or lies, where it goes, a lifted statue or a station taken down with its orders). 76: envoys come in person (a colonist of their people on the map: name, learning, where they came in); events name the other side they concern (Party). 75: statues set with a gem (eyes or base) and turned; a mending rite's patient laid in its circle. 74: the council's duties (the Steward's ledger, the Warden's militia and muster, the Loremaster's commission, envoys haggled with, the folk limit). 73: mending rites; folk and machines save no body (a plain pool). 72: hospitals (beds set up, settings, doctors). 71: statues (carved and planned), a chronicle entry's beast. 70: bodies (wounds, blood, lost parts, scars, constitution) and skills; the medicine work type. 69: plants in bulk as kept (Flora), water blocks packed (Water)

    /// <summary>Where the last load or take spent its time (ms), for the bench.</summary>
    public static string LastTimings { get; internal set; } = "";

    /// <summary>Where the last write spent its time and bytes, section by section (bytes before compression), for the bench.</summary>
    public static string LastWriteTimings { get; private set; } = "";

    /// <summary>
    /// Settles the game (as a command, logged and, online, applied by every peer) and writes its state (gzip). The live
    /// game continues from the settled state.
    /// </summary>
    public static byte[] Take(ColonySim sim, GameSettings settings)
    {
        Settle(sim);
        return Write(sim, settings);
    }

    /// <summary>The first half of <see cref="Take"/>: settles the game (it changes the sim: on the thread that steps it).</summary>
    public static void Settle(ColonySim sim) =>
        sim.Commands.Execute(new Commands.SettleGame()); // a command: online, every peer settles before this tick too

    /// <summary>
    /// The second half of <see cref="Take"/>: writes a game just settled. It only reads the sim, so it may run on another
    /// thread while nothing steps or changes it (the game shows the autosave's progress meanwhile); <paramref name="progress"/>
    /// hears how far it has got (0 to 1, roughly by time).
    /// </summary>
    public static byte[] Write(ColonySim sim, GameSettings settings, Action<float>? progress = null)
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            w.Write(Magic);
            w.Write(Version);
            settings.Write(w);
        }
        var gz = new SnapIO.ParallelGzip(ms); // (one gzip stream to a reader)
        var meter = new SnapIO.SectionMeter(gz);
        using (var w = new BinaryWriter(meter))
            sim.SnapSave(w, progress);
        LastWriteTimings = meter.Report();
        progress?.Invoke(1f);
        return ms.ToArray();
    }

    public static GameSettings ReadSettings(byte[] data)
    {
        using var r = new BinaryReader(new MemoryStream(data));
        try { return Header(r); }
        finally { SnapIO.ReadVersion = 0; } // (a header read: nothing after it reads by the version)
    }

    private static GameSettings Header(BinaryReader r)
    {
        if (r.ReadString() != Magic) throw new InvalidDataException("not a Colony snapshot");
        int version = r.ReadInt32();
        if (version is < 2 or > Version) throw new InvalidDataException($"snapshot version {version} (this game reads 2..{Version})");
        SnapIO.ReadVersion = version;
        return GameSettings.Read(r, withShape: version >= 17, withCivs: version >= 27, withEmbark: version >= 88);
    }

    /// <summary>Rebuilds the game a snapshot holds. Off the main thread is fine (nothing else touches the new sim).</summary>
    public static ColonySim Load(byte[] data, Action<float>? progress = null)
    {
        var ms = new MemoryStream(data);
        GameSettings settings;
        using (var r = new BinaryReader(ms, System.Text.Encoding.UTF8, leaveOpen: true)) settings = Header(r);
        progress?.Invoke(0.05f);
        var genClock = System.Diagnostics.Stopwatch.StartNew();
        var generated = WorldGenerator.GenerateWithTerrain(settings.World);
        generated.Terrain.DropScratch();
        long genMs = genClock.ElapsedMilliseconds;
        progress?.Invoke(0.6f);
        using var gz = new GZipStream(ms, CompressionMode.Decompress);
        using var body = new BinaryReader(gz);
        ColonySim sim;
        try { sim = ColonySim.SnapLoad(body, generated.World, generated.Terrain); }
        finally { SnapIO.ReadVersion = 0; } // (read by the version on this thread only while loading)
        LastTimings = $"terrain {genMs}, " + LastTimings;
        progress?.Invoke(1f);
        return sim;
    }
}
