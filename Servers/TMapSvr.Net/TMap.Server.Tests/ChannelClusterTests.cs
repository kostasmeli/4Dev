using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using Microsoft.Extensions.Logging.Abstractions;
using TMap.Data;
using TMap.Protocol;
using TMap.Server.Map;
using TMap.Server.Net;
using Xunit;
using WorldCore = TWorld.Server.World;
using WorldNet = TWorld.Server.Net;
using WorldSecurity = TWorld.Server.Security;

namespace TMap.Server.Tests;

/// <summary>The real World service (over TCP, as in production) between two real Map services, one per channel: a character changes
/// channel 1 to 2 through the whole second-server chain, with no scripted World. The maps run without SQL, so the main change is the
/// in-memory variant (<c>bDBLoad = 0</c>); the save-before-reload order is proved in ChannelHandoffTests.</summary>
public class ChannelClusterTests
{
    private sealed class PlainPeers : WorldSecurity.IPeerAuthenticator
    {
        public Task<WorldSecurity.AuthenticatedPeer> AuthenticateAsync(Socket socket, CancellationToken token) =>
            Task.FromResult(new WorldSecurity.AuthenticatedPeer(new NetworkStream(socket, ownsSocket: false), new(WorldSecurity.PeerRole.Map, 0)));
    }

    private sealed class WorldHost : IAsyncDisposable
    {
        private readonly CancellationTokenSource _cts = new(TimeSpan.FromSeconds(60));
        private readonly Task _listen, _batch;
        public readonly WorldCore.WorldState State = new();
        public readonly int Port;

        public WorldHost()
        {
            var service = new WorldCore.WorldService(State, null, NullLogger<WorldCore.WorldService>.Instance, authorizePeer: (_, _) => true);
            var batch = Channel.CreateUnbounded<(WorldNet.PacketConnection Conn, byte[]? Packet)>(new UnboundedChannelOptions { SingleReader = true });
            var probe = new TcpListener(IPAddress.Loopback, 0); probe.Start(); Port = ((IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
            _batch = Task.Run(async () =>
            {
                await foreach (var (conn, packet) in batch.Reader.ReadAllAsync(_cts.Token))
                    if (packet is null) service.OnDisconnect(conn); else await service.DispatchAsync(conn, packet);
            });
            _listen = new WorldNet.PacketServer(NullLogger<WorldNet.PacketServer>.Instance, new PlainPeers()).ListenAsync(Port,
                onPacket: (conn, data) => { batch.Writer.TryWrite((conn, data)); return ValueTask.CompletedTask; },
                onConnected: service.OnConnectedAsync,
                onDisconnected: conn => { batch.Writer.TryWrite((conn, null)); return ValueTask.CompletedTask; },
                token: _cts.Token);
        }

        public async ValueTask DisposeAsync() { _cts.Cancel(); try { await Task.WhenAll(_listen, _batch); } catch { } _cts.Dispose(); }
    }

    private sealed class FakeRoutes : IMapRouteStore
    {
        public Task<MapRoute?> RouteAsync(byte groupId, byte serverId)
            => Task.FromResult<MapRoute?>(new MapRoute(0x0100007F, serverId == 1 ? (ushort)5816 : (ushort)(5817 + serverId)));
    }

    private sealed class AllowAll : IMapEntryStore
    {
        public Task<bool> ValidateAsync(MapEntry entry) => Task.FromResult(true);
        public Task<bool> EnterAsync(MapEntry entry) => Task.FromResult(true);
    }

    /// <summary>One Map service, its TCP link to the world and the single batch task that serialises everything it handles.</summary>
    private sealed class MapNode : IWorldSink, IAsyncDisposable
    {
        private readonly TcpClient _tcp = new();
        private readonly NetworkStream _stream;
        private readonly Channel<Func<Task>> _work = Channel.CreateUnbounded<Func<Task>>(new UnboundedChannelOptions { SingleReader = true });
        private readonly Task _worker, _reader;
        public readonly MapService Service;
        public readonly byte ServerId;
        public readonly List<Exception> Failures = new();
        public bool IsConnected => true;

        public MapNode(int worldPort, byte serverId)
        {
            ServerId = serverId;
            _tcp.Connect(IPAddress.Loopback, worldPort);
            _stream = _tcp.GetStream();
            var templates = new TemplateStore
            {
                Topology = new ChannelTopology(Enumerable.Range(1, 2).SelectMany(server => Enumerable.Range(0, 256)
                    .Select(u => new ChannelUnitRow((byte)server, 0, (ushort)(u % 16 | u / 16 << 8), (byte)server)))),
            };
            Service = new MapService(new MapServerOptions { ServerId = serverId }, new MapState(), this, null, templates,
                NullLogger<MapService>.Instance, NullLogger.Instance, new AllowAll()) { RouteStore = new FakeRoutes() };
            _worker = Task.Run(async () => { await foreach (var job in _work.Reader.ReadAllAsync()) { try { await job(); } catch (Exception ex) { lock (Failures) Failures.Add(ex); } } });
            _reader = Task.Run(ReadWorld);
        }

        public void Send(byte[] packet) { lock (_stream) _stream.Write(packet); }
        public void Send(PacketWriter writer) => Send(writer.ToArray());

        private async Task ReadWorld()
        {
            var framer = new PacketFramer();
            var buffer = new byte[16 * 1024];
            try
            {
                while (true)
                {
                    int n = await _stream.ReadAsync(buffer);
                    if (n == 0) return;
                    framer.Append(buffer.AsSpan(0, n));
                    while (framer.TryReadPacket(out var packet)) _work.Writer.TryWrite(() => Service.DispatchWorldAsync(packet));
                }
            }
            catch (Exception) { /* the test is over */ }
        }

        public Task Run(Func<Task> job)
        {
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _work.Writer.TryWrite(async () => { try { await job(); done.TrySetResult(); } catch (Exception ex) { done.TrySetException(ex); } });
            return done.Task;
        }

        public async ValueTask DisposeAsync()
        {
            _work.Writer.TryComplete(); _tcp.Dispose();
            try { await Task.WhenAll(_worker, _reader).WaitAsync(TimeSpan.FromSeconds(5)); } catch { }
        }
    }

    private static async Task Until(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Never happened: " + what);
            await Task.Delay(20);
        }
    }

    [Fact]
    public async Task ACharacterChangesChannelThroughTheRealWorld_TheNewServerBecomesItsOnlyMain()
    {
        const uint charId = 7, userId = 70, key = 0xBEEF;
        await using var world = new WorldHost();
        await using var one = new MapNode(world.Port, 1);
        await using var two = new MapNode(world.Port, 2);
        await one.Run(() => one.Service.OnWorldConnectedAsync().AsTask());
        await two.Run(() => two.Service.OnWorldConnectedAsync().AsTask());

        // The character logs in on channel 1 (the first-login chain, driven by the world).
        var oldClient = new FakeClientChannel();
        var oldSession = new ClientSession(oldClient);
        await one.Run(() => one.Service.DispatchClientAsync(oldSession, MapTestHarness.ConnectReq(charId, userId, key, channel: 1)));
        await Until(() => oldSession.State == EnterState.Granted && oldSession.IsMain, "the login on server 1");
        await one.Run(() => one.Service.DispatchClientAsync(oldSession, MapTestHarness.ConReady()));
        Assert.Equal(EnterState.InGame, oldSession.State);

        // It asks for channel 2: the old server tells the client where to connect.
        await one.Run(() => one.Service.DispatchClientAsync(oldSession, new PacketWriter(Msg.CS_CHGCHANNEL_REQ).WriteByte(2).ToArray()));
        await Until(() => oldClient.Has(Msg.CS_ADDCONNECT_ACK), "CS_ADDCONNECT_ACK");
        var add = new PacketReader(oldClient.Last(Msg.CS_ADDCONNECT_ACK)!);
        Assert.Equal(1, add.ReadByte());
        uint ip = add.ReadUInt32(); ushort port = add.ReadUInt16(); byte server = add.ReadByte();
        Assert.Equal((0x0100007Fu, (ushort)5819, (byte)2), (ip, port, server));

        // The client connects to server 2 with the address it was given; the world joins the character there and hands the main over.
        var newClient = new FakeClientChannel();
        var newSession = new ClientSession(newClient);
        await two.Run(() => two.Service.DispatchClientAsync(newSession, MapTestHarness.ConnectReq(charId, userId, key, channel: 2, ip: ip, port: port)));
        await Until(() => newSession.State == EnterState.Granted && newSession.IsMain, "server 2 becoming main");
        await Until(() => oldClient.Has(Msg.CS_SHUTDOWN_ACK), "the world closing the old connection");

        Assert.False(oldSession.IsMain);                                                  // exactly one main
        Assert.Equal((byte)2, newSession.Channel);
        await two.Run(() => two.Service.DispatchClientAsync(newSession, MapTestHarness.ConReady()));
        Assert.Equal(EnterState.InGame, newSession.State);
        Assert.Equal((byte)2, newSession.Grid!.Channel);
        Assert.Equal(2, world.State.Characters[charId].MainId);
        Assert.Equal([(byte)2], world.State.Characters[charId].Connections.Keys.ToArray());

        // The client answers CS_SHUTDOWN_ACK with CS_DISCONNECT_REQ although the old session never finished loading: it must be taken in and
        // the session gone from the registry (else the next visit to channel 1 or a relog meets CN_ALREADYEXIST).
        await one.Run(() => one.Service.DispatchClientAsync(oldSession, new PacketWriter(Msg.CS_DISCONNECT_REQ).ToArray()));
        Assert.True(oldClient.Closed);
        Assert.Null(one.Service.State.FindByChar(charId));
        await one.Run(() => one.Service.OnClientDisconnectAsync(oldSession));      // the socket teardown that follows: not the character leaving the world
        await Task.Delay(300);
        Assert.True(world.State.Characters.ContainsKey(charId));
        Assert.True(newSession.IsMain);

        // And back to channel 1 through the same chain, onto a server that had the character before.
        await two.Run(() => two.Service.DispatchClientAsync(newSession, new PacketWriter(Msg.CS_CHGCHANNEL_REQ).WriteByte(1).ToArray()));
        await Until(() => newClient.Has(Msg.CS_ADDCONNECT_ACK), "CS_ADDCONNECT_ACK back to server 1");
        var back = new PacketReader(newClient.Last(Msg.CS_ADDCONNECT_ACK)!);
        back.ReadByte();
        uint backIp = back.ReadUInt32(); ushort backPort = back.ReadUInt16();
        Assert.Equal(((ushort)5816, (byte)1), (backPort, back.ReadByte()));
        var thirdClient = new FakeClientChannel();
        var thirdSession = new ClientSession(thirdClient);
        await one.Run(() => one.Service.DispatchClientAsync(thirdSession, MapTestHarness.ConnectReq(charId, userId, key, channel: 1, ip: backIp, port: backPort)));
        await Until(() => thirdSession.State == EnterState.Granted && thirdSession.IsMain, "server 1 becoming main again");
        await Until(() => newClient.Has(Msg.CS_SHUTDOWN_ACK), "the world closing the connection to server 2");
        Assert.False(thirdClient.Has(Msg.CS_CONNECT_ACK) && new PacketReader(thirdClient.Last(Msg.CS_CONNECT_ACK)!).ReadByte() == (byte)ConnectResult.AlreadyExist);
        Assert.False(newSession.IsMain);
        Assert.Equal(1, world.State.Characters[charId].MainId);
        lock (one.Failures) lock (two.Failures) Assert.Empty(one.Failures.Concat(two.Failures));
    }

    [Fact]
    public async Task AnInvalidCharFromTheWorldEndsTheCharacterThere_AsTheCppDoes()
    {
        const uint charId = 8, userId = 80, key = 0xF00D;
        await using var world = new WorldHost();
        await using var one = new MapNode(world.Port, 1);
        await using var two = new MapNode(world.Port, 2);
        await one.Run(() => one.Service.OnWorldConnectedAsync().AsTask());
        await two.Run(() => two.Service.OnWorldConnectedAsync().AsTask());
        var client = new FakeClientChannel();
        var session = new ClientSession(client);
        await one.Run(() => one.Service.DispatchClientAsync(session, MapTestHarness.ConnectReq(charId, userId, key, channel: 1)));
        await Until(() => session.State == EnterState.Granted && session.IsMain, "the login on server 1");
        Assert.True(world.State.Characters.ContainsKey(charId));

        // Server 2 reports an ENTERSVR_ACK for a character it is not the main of: the world answers MW_INVALIDCHAR_REQ and does not close the character itself.
        var strayClient = new FakeClientChannel();
        var stray = new ClientSession(strayClient) { CharId = charId, UserId = userId, Key = key, Channel = 2, State = EnterState.Entering, Char = new Character { CharId = charId }, EntryValidated = true };
        two.Service.State.Register(stray);
        var ack = new PacketWriter(Msg.MW_ENTERSVR_ACK).WriteUInt32(charId).WriteUInt32(key).WriteString("Stray").WriteByte(20).WriteByte(0).WriteByte(0).WriteByte(0)
            .WriteByte(0).WriteByte(0).WriteByte(0).WriteByte(0).WriteByte(1).WriteByte(3).WriteUInt32(0).WriteByte(2).WriteUInt16(0)
            .WriteFloat(1).WriteFloat(0).WriteFloat(1).WriteByte(0).WriteByte(1).WriteByte(0).WriteUInt16(0).WriteUInt32(0).WriteUInt32(0);
        two.Send(ack);
        await Until(() => strayClient.Has(Msg.CS_INVALIDCHAR_ACK) && strayClient.Closed, "the world's MW_INVALIDCHAR_REQ reaching server 2");
        await two.Run(() => two.Service.OnClientDisconnectAsync(stray));                  // the socket teardown reports it, the C++ way
        await Until(() => !world.State.Characters.ContainsKey(charId), "the world ending the character");
    }
}
