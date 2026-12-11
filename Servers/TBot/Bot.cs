using TLogin.Protocol;

namespace TBot;

/// <summary>
/// One logged-in bot for a scripted scenario: logs in, enters the map, then a background thread files every
/// packet the server pushes into an inbox the scenario waits on. Unlike <see cref="BotRunner"/>'s walk, nothing
/// is dropped — a reply that lands before the scenario asks for it is still there when it does.
/// </summary>
public sealed class Bot : IDisposable
{
    private const ushort CS_ADDCONNECT_ACK = Msg.CS_MAP + 0x0004, CS_SHUTDOWN_ACK = Msg.CS_MAP + 0x013B,
        CS_DISCONNECT_REQ = Msg.CS_MAP + 0x013C, CS_CHGCHANNEL_REQ = Msg.CS_MAP + 0x013D;

    private readonly BotConfig _cfg;
    private readonly List<byte[]> _inbox = new();
    private readonly object _gate = new();
    private readonly List<Thread> _readers = new();
    private readonly HashSet<BotConnection> _retired = new();
    private BotRunner.LoginResultData _login = null!;
    private BotConnection? _conn;
    private (BotConnection Conn, ushort Port)? _next;      // the second connection of a channel change, until the old one is shut down
    private volatile bool _following, _readied;
    private volatile bool _stopping;

    public string Tag => _cfg.LogTag;
    public uint CharId { get; private set; }
    public CharSpawn Spawn { get; private set; } = null!;
    public bool Closed { get; private set; }
    public int BadPackets => _conn?.BadPackets ?? 0;

    /// <summary>The port of the map server the main connection is on.</summary>
    public ushort Port { get; private set; }

    /// <summary>The channel the bot is on (the one a second connection's <c>CS_CONNECT_REQ</c> carries).</summary>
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
        _conn = new BotConnection(login.WorldHost, login.WorldPort, !_cfg.MapNoCrypt);
        var early = new List<byte[]>();
        Spawn = runner.ConnectAndEnter(_conn, login, early);
        lock (_gate) { _inbox.AddRange(early); Received.AddRange(early); }
        StartReader(_conn);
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
        catch (Exception) when (!_stopping && !IsRetired(conn))
        {
            lock (_gate) { Closed = true; Monitor.PulseAll(_gate); }
        }
        catch (Exception) { }
    }

    private bool IsRetired(BotConnection conn)
    {
        lock (_gate) return _retired.Contains(conn);
    }

    /// <summary>The client's half of a channel change (TClient CSHandler.cpp): <c>CS_ADDCONNECT_ACK</c> opens the second connection and sends
    /// <c>CS_CONNECT_REQ</c> on it; its <c>CS_CONNECT_ACK</c> is answered with <c>CS_CONREADY_REQ</c>; <c>CS_SHUTDOWN_ACK</c> on the old
    /// connection is answered with <c>CS_DISCONNECT_REQ</c> and the old socket is dropped.</summary>
    private void Follow(BotConnection conn, byte[] pkt)
    {
        var r = new PacketReader(pkt);
        if (r.Id == CS_ADDCONNECT_ACK)
        {
            for (byte i = 0, count = r.ReadByte(); i < count; i++)
            {
                uint ip = r.ReadUInt32(); ushort port = r.ReadUInt16(); r.ReadByte();
                string host = $"{ip & 0xFF}.{(ip >> 8) & 0xFF}.{(ip >> 16) & 0xFF}.{(ip >> 24) & 0xFF}";
                var next = new BotConnection(host, port, !_cfg.MapNoCrypt);
                lock (_gate) _next = (next, port);
                StartReader(next);
                next.Send(GamePackets.BuildConnect(Proto.ClientVersion, Channel, _login.UserId, _login.CharId, _login.Key, ip, port));
            }
        }
        else if (r.Id == GameMsg.CS_CONNECT_ACK)
        {
            if (r.ReadByte() != 0) return;
            conn.Send(GamePackets.BuildConReady());
            _readied = true;
        }
        else if (r.Id == CS_SHUTDOWN_ACK)
        {
            conn.Send(new PacketWriter(CS_DISCONNECT_REQ));
            lock (_gate)
            {
                _retired.Add(conn);
                if (_next is { } n) { _conn = n.Conn; Port = n.Port; _next = null; }
            }
            conn.Dispose();
        }
    }

    public void Send(PacketWriter w) => _conn!.Send(w);

    /// <summary>Asks for <paramref name="channel"/> (<c>CS_CHGCHANNEL_REQ</c>) and plays the client's side until the old connection is shut
    /// down; returns the port of the server the bot is on then, or null when the move did not finish within <paramref name="timeoutMs"/>.</summary>
    public ushort? ChangeChannel(byte channel, int timeoutMs = 20000)
    {
        ushort before = Port;
        Channel = channel;
        _readied = false;
        _following = true;
        Send(new PacketWriter(CS_CHGCHANNEL_REQ).WriteByte(channel));
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        try
        {
            while (DateTime.UtcNow < deadline && !Closed)
            {
                if (Port != before && _readied) return Port;
                Thread.Sleep(50);
            }
            return null;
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
        _conn?.Dispose();
        _next?.Conn.Dispose();
        foreach (var t in _readers.ToArray()) t.Join(1000);
    }
}
