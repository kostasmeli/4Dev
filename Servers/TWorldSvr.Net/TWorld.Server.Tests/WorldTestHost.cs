using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TWorld.Data;
using TWorld.Server.Net;
using TWorld.Server.World;
using TWorld.Server.Security;

namespace TWorld.Server.Tests;

/// <summary>
/// Spins up a real <see cref="PacketServer"/> + <see cref="WorldService"/> + batch task on an ephemeral
/// port for end-to-end tests, with an optional hook to seed <see cref="WorldState"/> first. No DB.
/// </summary>
public sealed class WorldTestHost : IAsyncDisposable
{
    private readonly CancellationTokenSource _cts = new(TimeSpan.FromSeconds(20));
    private readonly Task _listen;
    private readonly Task _batch;
    private readonly List<TcpTestClient> _clients = [];
    private int _dispatched;

    public WorldState State { get; }
    public WorldService Service { get; }
    public int Port { get; }

    public WorldTestHost(Action<WorldState>? seed = null, IPeerAuthenticator? authenticator = null,
        bool enforceAuthorization = false, GuildDatabase? guildDb = null, ILogger<WorldService>? log = null)
    {
        State = new WorldState();
        seed?.Invoke(State);

        var service = new WorldService(State, guildDb, log ?? NullLogger<WorldService>.Instance,
            authorizePeer: enforceAuthorization ? null : (_, _) => true);
        Service = service;
        var server = new PacketServer(NullLogger<PacketServer>.Instance, authenticator ?? new TestPeerAuthenticator());
        var batch = Channel.CreateUnbounded<(PacketConnection Conn, byte[]? Packet)>(new UnboundedChannelOptions { SingleReader = true });

        Port = FreeTcpPort();

        _batch = Task.Run(async () =>
        {
            await foreach (var item in batch.Reader.ReadAllAsync(_cts.Token))
            {
                if (item.Packet is null) service.OnDisconnect(item.Conn);
                else
                {
                    try { await service.DispatchAsync(item.Conn, item.Packet); }
                    finally { Interlocked.Increment(ref _dispatched); }
                }
            }
        });

        _listen = server.ListenAsync(
            Port,
            onPacket: (conn, data) => { batch.Writer.TryWrite((conn, data)); return ValueTask.CompletedTask; },
            onConnected: service.OnConnectedAsync,
            onDisconnected: conn => { batch.Writer.TryWrite((conn, null)); return ValueTask.CompletedTask; },
            token: _cts.Token);
    }

    public async Task<TcpTestClient> ConnectAsync(PeerTlsClientOptions? tls = null)
    {
        for (int attempt = 0; attempt < 50; attempt++)
        {
            try
            {
                var client = new TcpTestClient("127.0.0.1", Port, tls);
                lock (_clients) _clients.Add(client);
                return client;
            }
            catch (SocketException) { await Task.Delay(50, _cts.Token); }
        }
        throw new TimeoutException("Server did not start listening.");
    }

    /// <summary>Completes once the server has handled every packet the clients from <see cref="ConnectAsync"/> have sent so far
    /// (a deterministic barrier instead of a fixed sleep, which races the server under load).</summary>
    public async Task SettleAsync()
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (true)
        {
            int sent;
            lock (_clients) sent = _clients.Sum(c => c.SentPackets);
            if (Volatile.Read(ref _dispatched) >= sent) return;
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Server handled {_dispatched} of {sent} sent packets.");
            await Task.Delay(1, _cts.Token);
        }
    }

    private static int FreeTcpPort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        try { await Task.WhenAll(_listen, _batch); } catch { }
        _cts.Dispose();
    }
}
