using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Colony.Core.Commands;
using Colony.Core.Procedural;

namespace Colony.Core.Net;

/// <summary>How a networked world is made: every peer generates it from these, so they start identical.</summary>
public sealed record GameSettings(int Seed, int Width, int Depth, int Height, int Colonists, int Colonies)
{
    /// <summary>The world-generation choices (and generator); old saves read as <see cref="WorldShape.Legacy"/>.</summary>
    public WorldShape Shape { get; init; } = WorldShape.Default;

    /// <summary>The computer-run civilizations the world is made with (none for older records).</summary>
    public Civs.CivSettings Civs { get; init; } = Colony.Core.Civs.CivSettings.None;

    /// <summary>Where the first colony lands, chosen on the embark map (null: the generator's own pick, and older records).</summary>
    public (int X, int Y)? Embark { get; init; }

    /// <summary>The world's recipe.</summary>
    public WorldGenSettings World => new(Seed, Width, Depth, Height) { Shape = Shape, Embark = Embark };

    /// <summary>Makes the world. <paramref name="terrain"/>: its terrain if made already (New colony makes it first, for the
    /// embark map: <see cref="Terrain.Generate"/> from <see cref="World"/> without the landing).</summary>
    public ColonySim Create(bool settleWaterInBackground = false, WorldGenProgress? progress = null, bool finishProgress = true, Terrain? terrain = null) =>
        ColonySim.Generate(World, Colonists, settleWaterInBackground, Colonies, progress: progress, finishProgress: finishProgress, civs: Civs, terrain: terrain);

    public void Write(BinaryWriter w)
    {
        w.Write(Seed); w.Write(Width); w.Write(Depth); w.Write(Height); w.Write(Colonists); w.Write(Colonies);
        Shape.Write(w);
        Civs.Write(w);
        w.Write(Embark.HasValue);
        if (Embark is { } e) { w.Write(e.X); w.Write(e.Y); }
    }

    /// <summary>Reads settings; <paramref name="withShape"/> false for records written before world shapes (first generator),
    /// <paramref name="withCivs"/> false for those written before civilizations, <paramref name="withEmbark"/> false for those
    /// written before the embark map.</summary>
    public static GameSettings Read(BinaryReader r, bool withShape = true, bool withCivs = true, bool withEmbark = true)
    {
        var s = new GameSettings(r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
        s = s with { Shape = withShape ? WorldShape.Read(r) : WorldShape.Legacy };
        if (!withShape || !withCivs) return s;
        s = s with { Civs = Colony.Core.Civs.CivSettings.Read(r) };
        return withEmbark && r.ReadBoolean() ? s with { Embark = (r.ReadInt32(), r.ReadInt32()) } : s;
    }
}

internal enum Msg : byte
{
    Hello = 1,   // client -> host: protocol version, player name
    Welcome,     // host -> client: your colony, the settings, the tick, a snapshot of the game
    Command,     // client -> host: a command to apply (the host stamps the client's colony on it)
    Turn,        // host -> client: commands applied (with their ticks) and the tick to run up to
    Hash,        // host -> client: the state hash at a tick (desync check)
    Bye,         // either way: a reason, then the connection closes
    Players,     // host -> client: who is in the game
    Resync,      // client -> host: my world no longer matches yours; send it again
    State,       // host -> client: the tick and a snapshot of the game (a resync), commands after it follow in turns
}

/// <summary>
/// One TCP connection carrying length-prefixed messages (type byte + payload). A background thread reads into
/// <see cref="Inbox"/>; the owner drains it on its own (main) thread, so the sim is only ever touched there.
/// </summary>
internal sealed class Peer : IDisposable
{
    private readonly TcpClient _tcp;
    private readonly NetworkStream _stream;
    private readonly object _writeLock = new();
    public readonly ConcurrentQueue<(Msg Type, byte[] Data)> Inbox = new();
    public volatile bool Closed;
    public string? CloseReason;

    public Peer(TcpClient tcp)
    {
        _tcp = tcp;
        _tcp.NoDelay = true;
        _stream = tcp.GetStream();
        var reader = new Thread(ReadLoop) { IsBackground = true, Name = "Colony net reader" };
        reader.Start();
    }

    private void ReadLoop()
    {
        try
        {
            var head = new byte[5];
            while (!Closed)
            {
                _stream.ReadExactly(head);
                int length = BitConverter.ToInt32(head, 1);
                if (length < 0 || length > 256 << 20) throw new InvalidDataException("bad frame length");
                var data = new byte[length];
                _stream.ReadExactly(data);
                Inbox.Enqueue(((Msg)head[0], data));
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidDataException or EndOfStreamException or SocketException)
        {
            CloseReason ??= "connection lost";
            Closed = true;
        }
    }

    public void Send(Msg type, byte[] data)
    {
        if (Closed) return;
        try
        {
            lock (_writeLock)
            {
                Span<byte> head = stackalloc byte[5];
                head[0] = (byte)type;
                BitConverter.TryWriteBytes(head[1..], data.Length);
                _stream.Write(head);
                _stream.Write(data);
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or SocketException)
        {
            CloseReason ??= "connection lost";
            Closed = true;
        }
    }

    public static byte[] Pack(Action<BinaryWriter> write)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        write(w);
        w.Flush();
        return ms.ToArray();
    }

    public void Dispose()
    {
        Closed = true;
        _tcp.Dispose();
    }
}

/// <summary>A player in a networked game.</summary>
public sealed record NetPlayer(int Faction, string Name)
{
    /// <summary>
    /// What the host keeps of a player's key (a random secret each install makes once): a short SHA-256 digest, so the
    /// key itself never travels on to other players or into saves. Empty for no key.
    /// </summary>
    public static string KeyHash(string key) => key.Length == 0 ? ""
        : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key)))[..24];
}

/// <summary>
/// The host of a lockstep game: its sim is the reference. Clients connect, each gets its colony (its own again when it
/// comes back, by its key: see <see cref="Seat"/>; else a free one) and a copy of the
/// game as it stands (a snapshot); their commands are applied on the host before its next tick, stamped with
/// their colony. After each frame <see cref="Broadcast"/> streams the newly logged commands and the host's tick, so
/// every client applies the same commands before the same ticks, and a state hash now and then catches desyncs.
/// The host never waits for clients: they trail it by their latency and catch up.
/// </summary>
public sealed class LockstepHost : IDisposable
{
    public const int Protocol = 134; // 134: plain dowsing rods feel caves (within 40) and attuned rods ore too (44); the rods start with a stock limit of one ("keep"). 133: the dowsing rods come a grade at a time (none at the start; dowsing rods from the forge read ore within 16, attuned rods from the alchemist 32 with hollows, a noble of the second tier charters the full 48 and sharper; DevRods; snapshot 94). 132: a stack draws from a pipe by one rule (Waterworks.FeedCell: intake cell, under it, or straight ahead where the intake is rock), may stand on a pipe, and comes down whole when any body is demolished. 131: a run of pipe may end jutting out over open air (Balance.PipeOverhangMax, a spout), and a pump fills the level it pours into just short of its top (Waterworks.PourGap), spilling nothing onto the level above. 130: pipe laid a run at a time (PlacePipeRun), spanning gaps of open air up to Balance.PipeSpanMax. 129: one engrave order laid out as a whole (Engravings.Plan: pillars, bays, a centrepiece, cornice and base on walls; border, corners, field and a medallion on floors; snapshot 93). 128: markets set out their crates in rows of stalls with aisles (MarketLayout.StallSpots). 127: a pipe end pours into the open cell below it (Waterworks.Pour); a stack with its intake in a pipe is fed by it and lifts the water on (chained pumps). 126: engraving (DesignationKind.Engrave: designs cut into stone blocks and rock faces by colonists training Artistry, raising grandeur; snapshot 92). 125: pump stacks (PlacePump: a body a level straight up, intake ahead and a level down, outlet behind the top; snapshot 91). 124: markets set out their own stalls, one a good (Rooms.KeepMarketCrates). 123: machines named (LabelMachine; snapshot 90); consoles work only gates bigger than a cell, drawbridges, pumps and traps. 122: dowsing reaches 48 cells (+1 a level) in three rings and no longer reads ground reachable from the dowser as a hollow. 121: homes given to someone (AssignHome; snapshot 89), nobles wanting homes befitting them, grandeur assessed hourly. 120: a quarter of dug stone leaves a stone; a scarce input goes to the machine making what the colony lacks most (Rooms.Yields); piles fall when the ground under them goes (VoxelWorld.GroundLost). 119: the settings carry the embark spot chosen on the embark map (GameSettings.Embark; snapshot 88). 118: consoles take an operator (SetOperator: a folk posted at it throws what is asked at once, shuts gates and raises drawbridges against foes near, pulls the wrong lever now and then; snapshot 87). 117: consoles work every machine of their colony within reach, no linking (WorkConsole names the machine; LinkMachine and UnlinkMachine gone; snapshot 86). 116: consoles of gears work machinery from afar (LinkMachine, UnlinkMachine, WorkConsole; the operate task), barred plain doors (BarDoor), pumps stopped (SetPump), rectangular and retracting drawbridges, net traps that catch animals and keep them once let out (snapshot 85). 115: a grace of two seasons before a new colonist's unhappy days count toward leaving. 114: doors and gates (PlaceGate, SetGate: shut doors stop walkers, raiders batter them), drawbridges of a width and stuff (PlaceDrawbridge). 113: dowsing rods (Dowse, ReadDowse, CancelDowse: a colonist walks to an underground spot, the reading leaves hazes of lodes and hollows; the Dowsing skill; snapshot 83). 112: stairs face the block they touch; stock limits are the colony's; courts take no crates (haulers bring their furnishing, treasure in a hoard); floors and blocks out over air; beer and glowcap ale; deep and drowned crops; generator 16 (flat fields, sealed shores, long fat ore veins), several ore a lode tile, striking a lode told; coal and magma boilers, pipes from pumps; the draft window (MusterHall: a hall's levy marching with the squad); drawbridges (SetDrawbridge); sacked goods strewn on empty cells (snapshot 82). 111: champions' clothes wear away each day and are mended from the colony's clothes. 110: a people's champions keep a day: work at stations and in fields, patrols, hunting near the site, evenings at monuments and markets, nights at the heart. 109: callings (a champion's calling from the experience it has earned in a field, capped per colony; its work tried first). 108: council seats open as the colony grows and want a court; three late seats (Guildmaster, Marshal, Sovereign; CallToArms); seats and titles filled only by hand; courts (AssignCourt, SetCourt) and noble titles (Ennoble, PromoteTitle) with spheres of gifts. 107: statues and workshop stations are moved whole by haulers (MoveFurniture, CancelMove; the move task). 106: envoys come in person (a colonist of their people walks in from the map's edge, waits about the colony's heart, walks out). 105: statues take a gem garnish (PlaceStatue gem and setting, a second stage set by a builder) and turn (TurnStatue); gem-only statues cost far more; a mending rite's patient is carried to the circle by a hauler before the alchemist works it. 104: council seats name their skills (effect from SeatFloor to SeatCeil by the holder's skill) and unlock duties: the ledger, the muster (SetMilitia), commissions (CommissionWork), haggling (HaggleTribute), the folk limit (SetFolkLimit); seats teach only by their duties. 103: hospitals (beds, assigned doctors, medicine; SetHospital, AssignDoctor); mending rites (a relic spent at an alchemy circle makes a colonist whole; AskRite, CancelRite); folk keep a plain pool of health and heal whole by themselves. 102: statues (the PlaceStatue command, carved by builders who train Artistry; snapshot 71). 101: cave-ins and falls hurt through the body; performance, tavern and new social skills (music, singing, poetry, dancing, storytelling, brewing, hospitality, interviewing, bartering, diplomacy) with their effects. 100: injuries (wounds on body parts, bleeding, festering, tending: the medicine work type) and skills learned by doing (data/skills.json); blows miss and hit harder by skill. 99: news told in each race's voice (data/voice.json), talk lines rewritten. 98: snapshots save water blocks packed and plants in bulk (snapshot 69); settling brings connectivity up to date instead of labelling from scratch. 97: historians ask travellers at the inn for their people's histories (foundings and falls of their towns) and shelve them as tomes. 96: the inn (performers at the mead hall, revelry, instruments, doors open to travellers who tell what they know; the SetInnOpen command). 95: the god of death asks for folk (the AnswerGod command; dread, scorn, a sated god). 94: faith (a pantheon per world, each champion's god and devotion, temples dedicated to known gods, sacrifices, the gods' favour and hidden boons; the Dedicate command). 93: the council (five seats held by champions, gifts, one petition each in their life; the Appoint command; heirs on a death). 92: weddings mostly join a man and a woman (two men or two women now and then: Balance.SameSexMarriageChance), and only a man and a woman have children. 91: faces (each colonist's genes, in snapshots). 90: ways (customs a colony takes up or drifts into, their holidays and nudges; peoples warm to shared ways; the AdoptWay command; grief over deaths). 89: epithets (earned by great deeds, written to the chronicle) and heraldry (a banner per colony and civilization; the SetBanner command). 88: works of the chronicle (historians interview witnesses and write tomes; paintings and songs; scholars drawn by a library's note); moments remembered by those who were there. 87: the chronicle (written as things happen; NameEra; colonists recall it in talk). 86: workshops keep their own crates (free, standing at once; the SetCrates command), roofs for skilled stations, tree farms, fields change crop (SetFarmCrop), faster recipes and building, shorter basic chains. 85: chop and gather orders keep to the layer they were painted on (DesignatePlantsAt, CancelPlantsAt). 84: generator 15, rivers wander and coasts fray. 83: flora kept sorted by cell (regions list their plants in a new order). 82: generator 14, rivers widen with their flow from the first confluence. 81: storeys added on top (stairs carried up, roofs raised), upper floors held up or giving way, dormers. 80: events carry their kind, subject and place. 79: generator 13, ruined keeps on the sky islands with relics in them. 78: fighters spread round their foes; levies drafted and at ease; scouting parties. 77: the PlaceCopy command (the copy tool). 76: wild animals keep clear of buildings, never go through doors or into rooms unbidden. 75: more logs a tree, clay and sand banks (generator 12), guild seats, charter upkeep, cheaper tools. 74: folk fields (farm plots worked by folk; a command and snapshot 53). 73: snapshots carry what each colony has explored (the fog of war)
    /// <summary>Ticks between desync checks (5 s at 1x).</summary>
    public const int HashInterval = 100;

    private readonly ColonySim _sim;
    private readonly GameSettings _settings;
    private readonly TcpListener _listener;
    private readonly List<Client> _clients = new();
    private long _lastHashTick = -1;

    private sealed class Client(Peer peer)
    {
        public readonly Peer Peer = peer;
        public int Faction = -1;
        public string Name = "";
        public int SentLog;      // how much of the command log it has been sent
        public long SentTick = -1;
    }

    public string HostName { get; }
    public int Port { get; }
    public event Action<string>? Message;

    /// <param name="bind">Address to listen on: every interface by default; tests pass loopback so Windows Firewall never asks.</param>
    public LockstepHost(ColonySim sim, GameSettings settings, int port, string hostName = "Host", string hostKey = "", IPAddress? bind = null)
    {
        _sim = sim;
        _settings = settings;
        HostName = hostName;
        _listener = new TcpListener(bind ?? IPAddress.Any, port);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        // The host plays the first colony; recorded like anyone's, so its saves know whose it is.
        string hash = NetPlayer.KeyHash(hostKey);
        if (sim.Factions[0].Player != hostName || sim.Factions[0].PlayerKey != hash) sim.Commands.Execute(new ClaimColony(0, hostName, hash));
    }

    public IReadOnlyList<NetPlayer> Players =>
        new[] { new NetPlayer(0, HostName) }.Concat(_clients.Where(c => c.Faction > 0).Select(c => new NetPlayer(c.Faction, c.Name))).ToList();

    /// <summary>Accepts newcomers and applies what clients sent (queued for the host's next tick). Main thread, every frame.</summary>
    public void Poll()
    {
        while (_listener.Pending()) _clients.Add(new Client(new Peer(_listener.AcceptTcpClient())));
        foreach (var c in _clients.ToList())
        {
            while (c.Peer.Inbox.TryDequeue(out var m)) Handle(c, m.Type, m.Data);
            if (c.Peer.Closed)
            {
                _clients.Remove(c);
                c.Peer.Dispose();
                if (c.Faction > 0)
                {
                    Message?.Invoke($"{c.Name} left ({c.Peer.CloseReason})");
                    SendPlayers();
                }
            }
        }
    }

    private void Handle(Client c, Msg type, byte[] data)
    {
        using var r = new BinaryReader(new MemoryStream(data));
        switch (type)
        {
            case Msg.Hello:
                int version = r.ReadInt32();
                c.Name = r.ReadString();
                if (version != Protocol)
                {
                    Refuse(c, $"version mismatch (host {Protocol}, you {version})");
                    return;
                }
                string key = r.BaseStream.Position < r.BaseStream.Length ? r.ReadString() : "";
                string hash = NetPlayer.KeyHash(key);
                if (_sim.Factions.Where((_, i) => IsOnline(i)).Any(o => hash.Length > 0 && o.PlayerKey == hash)) hash = ""; // a second copy on one computer: a player of its own
                var (free, back, why) = Seat(c.Name, hash);
                if (free <= 0)
                {
                    Refuse(c, why);
                    return;
                }
                // Recorded in the game (and its saves) through a command, so every peer agrees on whose colony it is.
                var colony = _sim.Factions[free];
                if (colony.Player != c.Name || colony.PlayerKey != hash) _sim.Commands.Execute(new ClaimColony(free, c.Name, hash));
                // A snapshot of the game as it stands (settling it is a command: guests already here settle before this tick too).
                var state = Snapshot.Take(_sim, _settings);
                c.Faction = free;
                c.SentLog = _sim.Commands.Log.Count;
                c.SentTick = _sim.Tick;
                c.Peer.Send(Msg.Welcome, Peer.Pack(w =>
                {
                    w.Write(free);
                    _settings.Write(w);
                    w.Write(_sim.Tick);
                    var log = state;
                    w.Write(log.Length);
                    w.Write(log);
                }));
                Message?.Invoke(back ? $"{c.Name} is back, playing {colony.Name}" : $"{c.Name} joined as {colony.Name}");
                SendPlayers();
                break;
            case Msg.Resync when c.Faction > 0:
                // A desynced guest gets the game again as it stands, like a joiner; turns go on from here.
                var fresh = Snapshot.Take(_sim, _settings);
                c.SentLog = _sim.Commands.Log.Count;
                c.SentTick = _sim.Tick;
                c.Peer.Send(Msg.State, Peer.Pack(w => { w.Write(_sim.Tick); w.Write(fresh.Length); w.Write(fresh); }));
                Message?.Invoke($"{c.Name}'s world fell out of step: sent them the game again");
                break;
            case Msg.Command when c.Faction > 0:
                var command = CommandCodec.Read(r) with { Player = c.Faction }; // a client acts for its own colony only
                _sim.Commands.Submit(command);
                break;
            case Msg.Bye:
                c.Peer.CloseReason = r.ReadString();
                c.Peer.Closed = true;
                break;
        }
    }

    /// <summary>
    /// The colony a player joining with this name and key hash takes: their own if they played one before (the key
    /// decides; a colony recorded with no key, as in a save from before keys, goes by name), else a free one nobody has
    /// played; colonies held for absent players wait for them (the host can free one: <see cref="Free"/>). 0 with the
    /// reason when there is none.
    /// </summary>
    private (int Colony, bool Back, string Why) Seat(string name, string hash)
    {
        var online = _clients.Where(o => o.Faction > 0).Select(o => o.Faction).Append(0).ToHashSet();
        var colonies = _sim.Factions;
        for (int f = 0; f < colonies.Count; f++)
            if (!colonies[f].IsCiv && hash.Length > 0 && colonies[f].PlayerKey == hash && !online.Contains(f)) return (f, true, "");
        // (The same key as a connected player: a second copy of the game on one computer. It joins as a player of its own.)
        for (int f = 1; f < colonies.Count; f++)
            if (!colonies[f].IsCiv && !online.Contains(f) && colonies[f].PlayerKey.Length == 0 && string.Equals(colonies[f].Player, name, StringComparison.OrdinalIgnoreCase))
                return (f, true, "");
        for (int f = 1; f < colonies.Count; f++)
            if (!colonies[f].IsCiv && !online.Contains(f) && !colonies[f].Claimed) return (f, false, ""); // never a computer-run civilization
        var away = Enumerable.Range(1, colonies.Count - 1).Where(f => !colonies[f].IsCiv && !online.Contains(f)).Select(f => colonies[f].Player).ToList();
        return (0, false, away.Count > 0
            ? $"every colony is taken: the others are held for {string.Join(", ", away)} until they come back (or the host frees one)"
            : $"the game is full ({colonies.Count(c => !c.IsCiv)} colonies)");
    }

    /// <summary>Whether a colony's player is connected (the host always is).</summary>
    public bool IsOnline(int colony) => colony == 0 || _clients.Any(c => c.Faction == colony);

    /// <summary>
    /// The host frees a colony held for an absent player: the next newcomer may take it (false while its player is
    /// connected, or for the host's own).
    /// </summary>
    public bool Free(int colony)
    {
        if (colony <= 0 || colony >= _sim.Factions.Count || _sim.Factions[colony].IsCiv || IsOnline(colony)) return false;
        _sim.Commands.Execute(new ClaimColony(colony, "", ""));
        SendPlayers();
        return true;
    }

    private void Refuse(Client c, string reason)
    {
        c.Peer.Send(Msg.Bye, Peer.Pack(w => w.Write(reason)));
        c.Peer.Closed = true;
    }

    private void SendPlayers()
    {
        var players = Players;
        var data = Peer.Pack(w =>
        {
            w.Write(players.Count);
            foreach (var p in players) { w.Write(p.Faction); w.Write(p.Name); }
        });
        foreach (var c in _clients.Where(c => c.Faction > 0)) c.Peer.Send(Msg.Players, data);
    }

    /// <summary>
    /// Sends each client the commands logged since its last turn and the host's tick (call after the frame's ticks;
    /// the host also flushes queued commands here so they apply even while paused). Every <see cref="HashInterval"/>
    /// ticks, a state hash.
    /// </summary>
    public void Broadcast()
    {
        _sim.Commands.Flush();
        var log = _sim.Commands.Log;
        // Hashes go before the turn that reaches their tick: a client must hold a tick's hash before it can step past it,
        // or the check is skipped (a race a fast loopback client could lose).
        foreach (var (tick, hash) in _hashQueue)
        {
            var data = Peer.Pack(w => { w.Write(tick); w.Write(hash); });
            foreach (var c in _clients.Where(c => c.Faction > 0)) c.Peer.Send(Msg.Hash, data);
        }
        _hashQueue.Clear();
        foreach (var c in _clients)
        {
            if (c.Faction <= 0 || (c.SentLog == log.Count && c.SentTick == _sim.Tick)) continue;
            var entries = log.Skip(c.SentLog).ToList();
            c.Peer.Send(Msg.Turn, Peer.Pack(w =>
            {
                w.Write(_sim.Tick);
                var bytes = CommandCodec.EncodeLog(entries);
                w.Write(bytes.Length);
                w.Write(bytes);
            }));
            c.SentLog = log.Count;
            c.SentTick = _sim.Tick;
        }
    }

    private readonly List<(long Tick, ulong Hash)> _hashQueue = new();

    /// <summary>Call after every host tick: takes the state hash on the check ticks (before that tick's commands apply).</summary>
    public void AfterTick()
    {
        if (_sim.Tick % HashInterval != 0 || _sim.Tick == _lastHashTick || _clients.Count == 0) return;
        _lastHashTick = _sim.Tick;
        _hashQueue.Add((_sim.Tick, StateHash.Compute(_sim)));
    }

    public void Dispose()
    {
        foreach (var c in _clients)
        {
            c.Peer.Send(Msg.Bye, Peer.Pack(w => w.Write("the host closed the game")));
            c.Peer.Dispose();
        }
        _listener.Stop();
    }
}

/// <summary>
/// A client of a lockstep game. <see cref="Connect"/> joins and receives the game so far; <see cref="BuildWorld"/>
/// loads it. Then each frame: <see cref="Poll"/>, and
/// <see cref="Advance"/> runs ticks no further than the host has confirmed, applying each command before the same tick
/// the host did. Its own commands go to the host (<see cref="Send"/>) and come back in a turn like everyone else's.
/// </summary>
public sealed class LockstepClient : IDisposable
{
    private readonly Peer _peer;
    private readonly Queue<LoggedCommand> _pending = new();
    private readonly Dictionary<long, ulong> _hashes = new();

    public int Faction { get; }
    public GameSettings Settings { get; }
    /// <summary>The host's tick when this client joined (the replay runs to it).</summary>
    public long JoinTick { get; }
    private readonly byte[] _joinState;
    /// <summary>How far the host has confirmed: the sim may run up to here.</summary>
    public long ConfirmedTick { get; private set; }
    public IReadOnlyList<NetPlayer> Players { get; private set; } = [];
    public bool Connected => !_peer.Closed;
    public string? CloseReason => _peer.CloseReason;
    /// <summary>Set when the sim's state hash disagreed with the host's: the tick it happened. The sim stops there and
    /// the host is asked for the game again (<see cref="ResyncReady"/>, then <see cref="TakeResync"/>).</summary>
    public long? DesyncTick { get; private set; }
    public event Action<string>? Message;
    /// <summary>The host's fresh snapshot after a desync has arrived: load it with <see cref="TakeResync"/>.</summary>
    public bool ResyncReady => _resync != null;
    /// <summary>How many times this client has been sent the game again.</summary>
    public int Resyncs { get; private set; }
    private byte[]? _resync;

    private LockstepClient(Peer peer, int faction, GameSettings settings, long tick, byte[] state)
    {
        _peer = peer;
        Faction = faction;
        Settings = settings;
        JoinTick = ConfirmedTick = tick;
        _joinState = state;
    }

    /// <summary>Connects, says hello and waits for the welcome (or a refusal, thrown as an exception with the host's reason).</summary>
    public static LockstepClient Connect(string host, int port, string name, int timeoutMs = 10000, string key = "")
    {
        var tcp = new TcpClient();
        if (!tcp.ConnectAsync(host, port).Wait(timeoutMs)) throw new TimeoutException($"no answer from {host}:{port}");
        var peer = new Peer(tcp);
        peer.Send(Msg.Hello, Peer.Pack(w => { w.Write(LockstepHost.Protocol); w.Write(name); w.Write(key); }));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var early = new List<(Msg, byte[])>();
        while (clock.ElapsedMilliseconds < timeoutMs)
        {
            if (peer.Inbox.TryDequeue(out var m))
            {
                using var r = new BinaryReader(new MemoryStream(m.Data));
                if (m.Type == Msg.Bye) { peer.Dispose(); throw new InvalidOperationException(r.ReadString()); }
                if (m.Type != Msg.Welcome) { early.Add(m); continue; }
                int faction = r.ReadInt32();
                var settings = GameSettings.Read(r);
                long tick = r.ReadInt64();
                var state = r.ReadBytes(r.ReadInt32());
                var client = new LockstepClient(peer, faction, settings, tick, state);
                foreach (var e in early) peer.Inbox.Enqueue(e); // anything that raced ahead of the welcome
                return client;
            }
            if (peer.Closed) throw new IOException(peer.CloseReason ?? "connection lost");
            Thread.Sleep(5);
        }
        peer.Dispose();
        throw new TimeoutException("the host didn't welcome us in time");
    }

    /// <summary>The host's game as it stood when we joined, from its snapshot.</summary>
    public ColonySim BuildWorld()
    {
        var sim = Snapshot.Load(_joinState);
        return sim;
    }

    public void Send(Command command) => _peer.Send(Msg.Command, Peer.Pack(w => CommandCodec.Write(w, command with { Player = Faction })));

    /// <summary>Takes in what the host sent. Main thread, every frame.</summary>
    public void Poll()
    {
        while (_peer.Inbox.TryDequeue(out var m))
        {
            using var r = new BinaryReader(new MemoryStream(m.Data));
            switch (m.Type)
            {
                case Msg.Turn:
                    long to = r.ReadInt64();
                    foreach (var e in CommandCodec.DecodeLog(r.ReadBytes(r.ReadInt32()))) _pending.Enqueue(e);
                    ConfirmedTick = Math.Max(ConfirmedTick, to);
                    break;
                case Msg.Hash:
                    _hashes[r.ReadInt64()] = r.ReadUInt64();
                    break;
                case Msg.State:
                    // Everything sent before this is in the snapshot: drop it and go on from the host's tick.
                    long at = r.ReadInt64();
                    _resync = r.ReadBytes(r.ReadInt32());
                    _pending.Clear();
                    _hashes.Clear();
                    ConfirmedTick = at;
                    break;
                case Msg.Players:
                    int n = r.ReadInt32();
                    var list = new List<NetPlayer>();
                    for (int i = 0; i < n; i++) list.Add(new NetPlayer(r.ReadInt32(), r.ReadString()));
                    Players = list;
                    break;
                case Msg.Bye:
                    _peer.CloseReason = r.ReadString();
                    _peer.Closed = true;
                    Message?.Invoke($"Disconnected: {_peer.CloseReason}");
                    break;
            }
        }
    }

    /// <summary>
    /// Runs up to <paramref name="maxTicks"/> ticks, never past <see cref="ConfirmedTick"/>, applying each pending
    /// command before the tick it was applied before on the host. Returns how many ticks ran.
    /// </summary>
    public int Advance(ColonySim sim, int maxTicks)
    {
        int ran = 0;
        if (DesyncTick != null) return 0; // out of step: wait for the host's snapshot rather than play on a wrong world
        while (true)
        {
            while (_pending.TryPeek(out var e) && e.Tick <= sim.Tick)
            {
                _pending.Dequeue();
                sim.Commands.Execute(e.Command);
            }
            if (ran >= maxTicks || sim.Tick >= ConfirmedTick) break;
            sim.Step();
            ran++;
            if (_hashes.Remove(sim.Tick, out ulong expected) && DesyncTick is null && StateHash.Compute(sim) != expected)
            {
                DesyncTick = sim.Tick;
                Message?.Invoke($"Desync at tick {sim.Tick}: this world no longer matches the host's; reloading it from the host");
                _peer.Send(Msg.Resync, []);
                break;
            }
        }
        return ran;
    }

    /// <summary>Builds the world from the host's snapshot sent after a desync (the game then swaps to it) and resumes.</summary>
    public ColonySim TakeResync()
    {
        var data = _resync ?? throw new InvalidOperationException("no snapshot from the host yet");
        var sim = Snapshot.Load(data);
        _resync = null;
        DesyncTick = null;
        Resyncs++;
        return sim;
    }

    /// <summary>Ticks the host has confirmed that this sim hasn't run yet.</summary>
    public long Behind(ColonySim sim) => ConfirmedTick - sim.Tick;

    public void Dispose()
    {
        _peer.Send(Msg.Bye, Peer.Pack(w => w.Write("left the game")));
        _peer.Dispose();
    }
}
