using TLogin.Protocol;

namespace TBot;

/// <summary>
/// One logged-in bot for a scripted scenario: logs in, enters the map, then a background thread files every
/// packet the server pushes into an inbox the scenario waits on. Unlike <see cref="BotRunner"/>'s walk, nothing
/// is dropped — a reply that lands before the scenario asks for it is still there when it does.
/// </summary>
public sealed class Bot : IDisposable
{
    private const ushort CS_BEGINTELEPORT_ACK = Msg.CS_MAP + 0x0139, CS_ADDCONNECT_ACK = Msg.CS_MAP + 0x0004,
        CS_SHUTDOWN_ACK = Msg.CS_MAP + 0x013B, CS_DISCONNECT_REQ = Msg.CS_MAP + 0x013C, CS_CHGCHANNEL_REQ = Msg.CS_MAP + 0x013D;

    private readonly BotConfig _cfg;
    private readonly List<byte[]> _inbox = new();
    private readonly object _gate = new();
    private readonly List<Thread> _readers = new();
    private readonly Dictionary<byte, (BotConnection Conn, ushort Port)> _sessions = new();   // by map server id (C++ client: m_mapSession)
    private readonly HashSet<BotConnection> _retired = new();
    private BotRunner.LoginResultData _login = null!;
    private volatile BotConnection? _conn;
    private volatile bool _following;
    private volatile bool _stopping;

    // The state of one channel change (under _gate).
    private byte _requested;
    private byte? _beginChannel, _newServer;
    private bool _readied, _oldClosed;
    private DateTime? _shutdownAt;
    private string? _error;

    public string Tag => _cfg.LogTag;
    public uint CharId { get; private set; }
    public CharSpawn Spawn { get; private set; } = null!;
    public bool Closed { get; private set; }
    public int BadPackets => _conn?.BadPackets ?? 0;

    /// <summary>The port of the map server the main connection is on.</summary>
    public ushort Port { get; private set; }

    /// <summary>The channel the bot is on: the login's, then the one <c>CS_BEGINTELEPORT_ACK</c> names (what a second connection's
    /// <c>CS_CONNECT_REQ</c> carries).</summary>
    public byte Channel { get; private set; }

    /// <summary>Every packet received, in order, for the byte-level report.</summary>
    public List<byte[]> Received { get; } = new();

    /// <summary>The raw bytes behind each reader handed out, for failure reports.</summary>
    public static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PacketReader, byte[]> Raw = new();

    public Bot(BotConfig cfg) { _cfg = cfg; Channel = cfg.Channel; }

    public void Enter()
    {
        var runner = new BotRunner(_cfg);
        var login = runner.RunLogin();
        CharId = login.CharId;
        _login = login;
        Port = login.WorldPort;
        var conn = new BotConnection(login.WorldHost, login.WorldPort, !_cfg.MapNoCrypt);
        var early = new List<byte[]>();
        try { Spawn = runner.ConnectAndEnter(conn, login, early); }
        catch { conn.Dispose(); throw; }   // never leak a half-entered session socket on failure (retries stay clean)
        lock (_gate)
        {
            _inbox.AddRange(early); Received.AddRange(early);
            _sessions[login.ServerId] = (conn, login.WorldPort);
        }
        _conn = conn;
        StartReader(conn);
    }

    private void StartReader(BotConnection conn)
    {
        var reader = new Thread(() => ReadLoop(conn)) { IsBackground = true, Name = $"bot-{Tag}" };
        lock (_gate) _readers.Add(reader);
        reader.Start();
    }

    private void ReadLoop(BotConnection conn)
    {
        try
        {
            while (!_stopping)
            {
                if (conn.TryReceive(TimeSpan.FromMilliseconds(200)) is null) continue;
                var pkt = conn.LastPacket!;
                lock (_gate)
                {
                    _inbox.Add(pkt);
                    Received.Add(pkt);
                    Monitor.PulseAll(_gate);
                }
                if (_following) Follow(conn, pkt);
            }
        }
        catch (Exception) when (!_stopping)
        {
            lock (_gate)
            {
                if (_retired.Remove(conn))                                   // the server hung up on a connection the client let go of
                {
                    _oldClosed = true;
                    foreach (var id in _sessions.Where(kv => kv.Value.Conn == conn).Select(kv => kv.Key).ToList()) _sessions.Remove(id);
                    conn.Dispose();
                }
                else Closed = true;
                Monitor.PulseAll(_gate);
            }
        }
        catch (Exception) { }
    }

    /// <summary>The client's half of a channel change (TClient CSHandler.cpp). <c>CS_BEGINTELEPORT_ACK</c> names the channel;
    /// <c>CS_ADDCONNECT_ACK</c> opens a connection to each server not yet connected (C++ <c>IsExistingMapSession</c>) and sends
    /// <c>CS_CONNECT_REQ</c> on it; <c>CS_CONNECT_ACK</c> is answered with <c>CS_CONREADY_REQ</c> on the connection of each server id it
    /// lists; <c>CS_SHUTDOWN_ACK</c> is answered with <c>CS_DISCONNECT_REQ</c>, and the server closes that connection.</summary>
    private void Follow(BotConnection conn, byte[] pkt)
    {
        var r = new PacketReader(pkt);
        if (r.Id == CS_BEGINTELEPORT_ACK)
        {
            lock (_gate) { _beginChannel = r.ReadByte(); Channel = _beginChannel.Value; }
        }
        else if (r.Id == CS_ADDCONNECT_ACK)
        {
            for (byte i = 0, count = r.ReadByte(); i < count; i++)
            {
                uint ip = r.ReadUInt32(); ushort port = r.ReadUInt16(); byte server = r.ReadByte();
                lock (_gate)
                {
                    if (_sessions.ContainsKey(server)) continue;
                    if (_beginChannel != _requested)
                    {
                        _error = $"CS_ADDCONNECT_ACK came with channel {(_beginChannel is null ? "none" : _beginChannel)} from CS_BEGINTELEPORT_ACK, asked for {_requested}";
                        return;
                    }
                }
                string host = $"{ip & 0xFF}.{(ip >> 8) & 0xFF}.{(ip >> 16) & 0xFF}.{(ip >> 24) & 0xFF}";
                BotConnection next;
                try { next = new BotConnection(host, port, !_cfg.MapNoCrypt); }
                catch (Exception ex) { lock (_gate) _error = $"no connection to server {server} at {host}:{port}: {ex.Message}"; return; }
                lock (_gate) { _sessions[server] = (next, port); _newServer = server; }
                StartReader(next);
                next.Send(GamePackets.BuildConnect(Proto.ClientVersion, Channel, _login.UserId, _login.CharId, _login.Key, ip, port));
            }
        }
        else if (r.Id == GameMsg.CS_CONNECT_ACK)
        {
            byte result = r.ReadByte();
            if (result != 0) { lock (_gate) _error = $"CS_CONNECT_ACK result {result}"; return; }
            var ids = new List<byte>();
            for (byte i = 0, count = r.ReadByte(); i < count; i++) ids.Add(r.ReadByte());
            foreach (byte id in ids)
            {
                BotConnection? target;
                lock (_gate) target = _sessions.TryGetValue(id, out var s) ? s.Conn : null;
                if (target is null) { lock (_gate) _error = $"CS_CONNECT_ACK lists server {id}, which the bot has no connection to"; return; }
                target.Send(GamePackets.BuildConReady());
            }
            lock (_gate)
            {
                if (_newServer is { } added && ids.Contains(added)) _readied = true;
                else _error = $"CS_CONNECT_ACK lists servers [{string.Join(",", ids)}], not the new server {(_newServer is null ? "(none connected)" : _newServer)}";
            }
        }
        else if (r.Id == CS_SHUTDOWN_ACK)
        {
            conn.Send(new PacketWriter(CS_DISCONNECT_REQ));
            lock (_gate)
            {
                _retired.Add(conn);
                _shutdownAt = DateTime.UtcNow;
                if (_newServer is { } added && _sessions.TryGetValue(added, out var next)) { _conn = next.Conn; Port = next.Port; }
            }
        }
    }

    public void Send(PacketWriter w) => _conn!.Send(w);

    /// <summary>Asks for <paramref name="channel"/> (<c>CS_CHGCHANNEL_REQ</c>) and plays the client's side until the new server is ready and
    /// the old server has hung up; null when that happened, else what went wrong. Afterwards <see cref="Port"/> is the new server's.</summary>
    public string? ChangeChannel(byte channel, int timeoutMs = 20000, int closeTimeoutMs = 5000)
    {
        lock (_gate)
        {
            _requested = channel; _beginChannel = null; _newServer = null;
            _readied = _oldClosed = false; _shutdownAt = null; _error = null;
        }
        _following = true;
        try
        {
            Send(new PacketWriter(CS_CHGCHANNEL_REQ).WriteByte(channel));
            var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (true)
            {
                lock (_gate)
                {
                    if (_error is not null) return _error;
                    if (Closed) return "the main connection closed";
                    if (_readied && _oldClosed) return null;
                    if (_shutdownAt is { } at && !_oldClosed && DateTime.UtcNow - at > TimeSpan.FromMilliseconds(closeTimeoutMs))
                        return $"the server did not close the old connection within {closeTimeoutMs} ms of CS_SHUTDOWN_ACK";
                    if (DateTime.UtcNow > deadline)
                        return $"timed out: channel from CS_BEGINTELEPORT_ACK {(_beginChannel is null ? "none" : _beginChannel)}, ready {_readied}, CS_SHUTDOWN_ACK {_shutdownAt is not null}, old connection closed {_oldClosed}";
                }
                Thread.Sleep(50);
            }
        }
        finally { _following = false; }
    }

    /// <summary>Takes the first packet with this id (and matching <paramref name="match"/>) from the inbox,
    /// waiting up to <paramref name="timeoutMs"/>; null on timeout.</summary>
    public PacketReader? TryWait(ushort id, Func<PacketReader, bool>? match = null, int timeoutMs = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        lock (_gate)
        {
            while (true)
            {
                for (int i = 0; i < _inbox.Count; i++)
                {
                    if (PacketHeader.ReadId(_inbox[i]) != id) continue;
                    if (match is not null && !match(new PacketReader(_inbox[i]))) continue;
                    var pkt = _inbox[i];
                    _inbox.RemoveAt(i);
                    var reader = new PacketReader(pkt);
                    Raw.AddOrUpdate(reader, pkt);
                    return reader;
                }
                var left = deadline - DateTime.UtcNow;
                if (left <= TimeSpan.Zero || Closed) return null;
                Monitor.Wait(_gate, left);
            }
        }
    }

    /// <summary>Drops every queued packet with this id (e.g. stale replies before a fresh request).</summary>
    public void Discard(ushort id)
    {
        lock (_gate) _inbox.RemoveAll(p => PacketHeader.ReadId(p) == id);
    }

    public void Dispose()
    {
        _stopping = true;
        Thread[] readers;
        lock (_gate)
        {
            foreach (var s in _sessions.Values) s.Conn.Dispose();
            readers = _readers.ToArray();
        }
        foreach (var t in readers) t.Join(1000);
    }
}
