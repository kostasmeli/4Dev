using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TMap.Data;
using TMap.Protocol;
using TMap.Server.Map;
using Xunit;

namespace TMap.Server.Tests;

/// <summary>A map server of the cluster in SQL mode: its own save queue (one owner key per server) over the fence table every server
/// shares, the map servers 1..3 owning channels 1..3, and fakes for the world link, the entry check and the route lookup.</summary>
internal sealed class ChannelNode : IDisposable
{
    private const string Unreachable = "Server=127.0.0.1,1;Database=4DevQuestTest_unreachable;User Id=fixture;Password=unused;Encrypt=False;Connect Timeout=1;ConnectRetryCount=0;Pooling=False";

    public readonly byte ServerId;
    public readonly MapService Service;
    public readonly MapState State = new();
    public readonly FakeWorldSink World = new();
    public readonly MemorySaveQueueState Queue = new();
    public readonly CapturingLogger Log = new();
    public readonly Dictionary<byte, MapRoute> Routes = new();
    private readonly IDisposable _lease;

    private sealed class AllowAll : IMapEntryStore
    {
        public Task<bool> ValidateAsync(MapEntry entry) => Task.FromResult(true);
        public Task<bool> EnterAsync(MapEntry entry) => Task.FromResult(true);
    }

    private sealed class FakeRoutes(Dictionary<byte, MapRoute> routes) : IMapRouteStore
    {
        public Task<MapRoute?> RouteAsync(byte groupId, byte serverId) => Task.FromResult(routes.TryGetValue(serverId, out var r) ? r : (MapRoute?)null);
    }

    private sealed class Typed<T>(ILogger inner) : ILogger<T>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => inner.Log(logLevel, eventId, state, exception, formatter);
    }

    public ChannelNode(byte serverId, MemoryFenceBoard board)
    {
        ServerId = serverId;
        var options = new MapServerOptions { ServerId = serverId };
        options.Db.GameConnectionString = Unreachable;
        var templates = new TemplateStore
        {
            Topology = new ChannelTopology(Enumerable.Range(1, 3).SelectMany(server => Enumerable.Range(0, 256)
                .Select(u => new ChannelUnitRow((byte)server, 0, (ushort)(u % 16 | u / 16 << 8), (byte)server)))),
        };
        Queue.Owner = $"1-{serverId}";
        Service = new(options, State, World, new GameDatabase(Unreachable), templates, new Typed<MapService>(Log), NullLogger.Instance, new AllowAll())
            { SaveQueueStore = new MemorySaveQueueStore(Queue, board), RouteStore = new FakeRoutes(Routes) };
        _lease = Service.OpenSaveQueue()!;
        Service.ApplyItemIdSeed(1_000_000);
    }

    /// <summary>A character live and main on this server, in its channel.</summary>
    public (ClientSession Session, FakeClientChannel Client, Character Char) Enter(uint charId, uint key)
    {
        var ch = new Character { CharId = charId, Name = "Hero" + charId, DbLoaded = true, Level = 20, Country = 1, MaxHp = 100, Hp = 100, MapId = 0, PosX = 100, PosZ = 100 };
        ch.Invens.Add(new Inven { InvenId = 0xFF, SlotCount = 16 });
        var client = new FakeClientChannel();
        var session = new ClientSession(client) { CharId = charId, UserId = charId + 1000, Key = key, Channel = ServerId, IsMain = true, State = EnterState.Granted, Char = ch, EntryValidated = true };
        State.Register(session);
        return (session, client, ch);
    }

    public void Dispose() => _lease.Dispose();
}

/// <summary>Issue #16, phase 1: the handshake and the main change between two channel servers, and the save fence that keeps the
/// character's row from being read while the old server still has a write of it queued.</summary>
public class ChannelHandoffTests
{
    private const uint Char = 5, Key = 555;

    private static byte[] Position(ushort id, uint charId, uint key, byte channel, Action<PacketWriter>? tail = null)
    {
        var w = new PacketWriter(id).WriteUInt32(charId).WriteUInt32(key).WriteByte(channel).WriteUInt16(0).WriteFloat(100).WriteFloat(4).WriteFloat(100);
        tail?.Invoke(w);
        return w.ToArray();
    }

    private static byte[] Payload(byte[] packet) => packet.AsSpan(PacketHeader.Size).ToArray();

    [Fact]
    public async Task TheOldMainSavesEverythingBeforeItReleases()
    {
        var board = new MemoryFenceBoard();
        using var a = new ChannelNode(1, board);
        var (s, client, _) = a.Enter(Char, Key);
        bool ackSentBeforeTheSave = true;
        int saves = 0;
        a.Service.SnapshotWriter = e => { saves++; ackSentBeforeTheSave = a.World.Has(Msg.MW_RELEASEMAIN_ACK); return Task.CompletedTask; };

        await a.Service.DispatchWorldAsync(Position(Msg.MW_RELEASEMAIN_REQ, Char, Key, 1));

        Assert.False(s.IsMain);
        Assert.Equal(1, saves);                                                           // the character's snapshot, applied
        Assert.False(ackSentBeforeTheSave);                                               // ... before the world heard anything
        var ack = new PacketReader(Assert.Single(a.World.WithId(Msg.MW_RELEASEMAIN_ACK)));
        Assert.Equal((1, Char, Key), ((int)ack.ReadByte(), ack.ReadUInt32(), ack.ReadUInt32()));   // bDBLoad: the new main reads SQL
        Assert.Empty(a.Queue.Rows);                                                       // nothing left that a stale row could be read behind
        Assert.Empty(board.Rows);
        Assert.False(client.Closed);
    }

    [Fact]
    public async Task AFailedSaveClosesTheSessionAndSendsNoAck_TheCharacterStaysFenced()
    {
        var board = new MemoryFenceBoard();
        using var a = new ChannelNode(1, board);
        var (s, client, _) = a.Enter(Char, Key);
        a.Service.SnapshotWriter = _ => throw new IOException("SQL unavailable");

        await a.Service.DispatchWorldAsync(Position(Msg.MW_RELEASEMAIN_REQ, Char, Key, 1));

        Assert.False(s.IsMain);
        Assert.False(a.World.Has(Msg.MW_RELEASEMAIN_ACK));
        Assert.True(client.Closed);
        Assert.Single(a.Queue.Rows);                                                      // the snapshot is still queued ...
        Assert.Equal([(a.Queue.Owner, a.Queue.Rows.Keys.Single(), Char)], board.Rows);    // ... and the character fenced
    }

    [Fact]
    public async Task AnotherServerRefusesToLoadACharacterTheFirstOneStillHasQueued()
    {
        var board = new MemoryFenceBoard();
        using var a = new ChannelNode(1, board);
        using var b = new ChannelNode(2, board);
        a.Enter(Char, Key);
        a.Service.SnapshotWriter = _ => throw new IOException("SQL unavailable");
        await a.Service.DispatchWorldAsync(Position(Msg.MW_RELEASEMAIN_REQ, Char, Key, 1));

        var client = new FakeClientChannel();
        await b.Service.DispatchClientAsync(new ClientSession(client), MapTestHarness.ConnectReq(Char, Char + 1000, Key, channel: 2));

        var denied = new PacketReader(Assert.Single(client.WithId(Msg.CS_CONNECT_ACK)));
        Assert.Equal((byte)ConnectResult.Internal, denied.ReadByte());
        Assert.True(client.Closed);
        Assert.False(b.World.Has(Msg.MW_ADDCHAR_ACK));
        Assert.Contains(b.Log.Entries, e => e.Exception?.Message.Contains("queued on another Map server") == true);   // refused by the fence, not by SQL being unreachable
        Assert.True(b.Service.IsFencedByOther(Char));

        a.Service.SnapshotWriter = _ => Task.CompletedTask;                              // the old server's write goes through
        await a.Service.RecoverPendingSavesAsync();
        Assert.False(b.Service.IsFencedByOther(Char));
    }

    [Fact]
    public async Task OnlyTheWorldsConResultMakesAServerMain_AndTheOldMainStopsSavingTheMomentItReleases()
    {
        var board = new MemoryFenceBoard();
        using var a = new ChannelNode(1, board);
        using var b = new ChannelNode(2, board);
        var (old, _, _) = a.Enter(Char, Key);
        a.Service.SnapshotWriter = _ => Task.CompletedTask;
        var joining = new ClientSession(new FakeClientChannel()) { CharId = Char, UserId = Char + 1000, Key = Key, Channel = 2, State = EnterState.Entering, Char = new Character { CharId = Char }, EntryValidated = true };
        b.State.Register(joining);

        await b.Service.DispatchWorldAsync(Position(Msg.MW_CHECKMAIN_REQ, Char, Key, 1));          // a cell of server 1: not this server's
        Assert.False(b.World.Has(Msg.MW_CHECKMAIN_ACK));
        await b.Service.DispatchWorldAsync(Position(Msg.MW_CHECKMAIN_REQ, Char, Key, 2));
        Assert.True(b.World.Has(Msg.MW_CHECKMAIN_ACK));
        Assert.False(joining.IsMain);                                                    // answering does not make it main

        await a.Service.DispatchWorldAsync(Position(Msg.MW_RELEASEMAIN_REQ, Char, Key, 1));
        Assert.False(old.IsMain);
        Assert.False(joining.IsMain);                                                    // between the two: nobody is main, nobody saves
        a.World.Clear();
        await a.Service.DispatchWorldAsync(Position(Msg.MW_RELEASEMAIN_REQ, Char, Key, 1));       // a repeated release is not acknowledged twice
        Assert.False(a.World.Has(Msg.MW_RELEASEMAIN_ACK));
        await a.Service.OnClientDisconnectAsync(old);                                    // and the old server's close writes nothing over the new main's row
        Assert.Empty(a.Queue.Rows);

        var conResult = new PacketWriter(Msg.MW_CONRESULT_REQ).WriteUInt32(Char).WriteUInt32(Key).WriteByte((byte)ConnectResult.Success).WriteByte(0).ToArray();
        await b.Service.DispatchWorldAsync(conResult);
        Assert.True(joining.IsMain);
    }

    [Fact]
    public void EveryCharacterARecordWritesIsFenced_BothSidesOfAnExchangeAndTheOwnersOfDirectItems()
    {
        static ItemSaveData Item(long id) => new(id, 0, 255, 2, 200, 7, 3, 4, 500, 450, 6, 0, 8, [1, 2, 3, 4, 5, 6], [101, 102, 103, 104, 105, 106], [11, 12, 13, 14, 15, 16], 9, 201);
        static CharacterSaveSnapshot Snapshot(uint id) => new(MapService.BuildCharSave(new Character { CharId = id }), [], [new(255, 0, 0, 0)], [Item(id)], [], [], [], 255, 0, []);

        Assert.Equal([1u, 2u, 3u], SaveQueueEntry.PlayerExchange([Snapshot(1), Snapshot(2)], [new(3, Item(30))], []).FencedCharacters().Order());
        Assert.Equal([4u], SaveQueueEntry.Full(Snapshot(4)).FencedCharacters());
        Assert.Equal([7u, 8u], SaveQueueEntry.Direct([new(7, Item(70)), new(8, Item(80)), new(7, Item(71))], []).FencedCharacters().Order());
    }

    [Fact]
    public async Task TheRouteAnswerCarriesTheAddressAsTheClientReadsIt_AndTheWorldsAddConnectIsRelayedByteForByte()
    {
        var board = new MemoryFenceBoard();
        using var a = new ChannelNode(1, board);
        var (_, client, _) = a.Enter(Char, Key);
        a.Routes[2] = new MapRoute(0x0100007F, 5819);                                    // inet_addr("127.0.0.1"); TSERVER port of map server 2

        await a.Service.DispatchWorldAsync(new PacketWriter(Msg.MW_ROUTELIST_REQ).WriteUInt32(Char).WriteUInt32(Key).WriteByte(1).WriteByte(2).ToArray());

        var route = Payload(Assert.Single(a.World.WithId(Msg.MW_ROUTE_ACK)));
        Assert.Equal([5, 0, 0, 0, 0x2B, 0x02, 0, 0, 1, 0x7F, 0, 0, 1, 0xBB, 0x16, 2], route);   // char, key, count 1, [7F 00 00 01 | 5819 LE | server 2]

        var add = new PacketWriter(Msg.MW_ADDCONNECT_REQ).WriteUInt32(Char).WriteUInt32(Key).WriteByte(1)
            .WriteUInt32(0x0100007F).WriteUInt16(5819).WriteByte(2).ToArray();
        await a.Service.DispatchWorldAsync(add);
        Assert.Equal([1, 0x7F, 0, 0, 1, 0xBB, 0x16, 2], Payload(Assert.Single(client.WithId(Msg.CS_ADDCONNECT_ACK))));   // count, s_addr, sin_port, server id
    }

    [Fact]
    public async Task ARouteThatDoesNotExistDeniesTheCharacterInsteadOfStallingItsLoadingScreen()
    {
        var board = new MemoryFenceBoard();
        using var a = new ChannelNode(1, board);
        var (_, client, _) = a.Enter(Char, Key);

        await a.Service.DispatchWorldAsync(new PacketWriter(Msg.MW_ROUTELIST_REQ).WriteUInt32(Char).WriteUInt32(Key).WriteByte(1).WriteByte(9).ToArray());

        Assert.False(a.World.Has(Msg.MW_ROUTE_ACK));
        Assert.Equal((byte)ConnectResult.Internal, new PacketReader(Assert.Single(client.WithId(Msg.CS_CONNECT_ACK))).ReadByte());
        Assert.True(client.Closed);
    }

    [Fact]
    public async Task TheNewMainsServerListHasNoNeighbours_AndACharacterOnAForeignCellIsDropped()
    {
        var board = new MemoryFenceBoard();
        using var b = new ChannelNode(2, board);
        var (_, client, _) = b.Enter(Char, Key);

        await b.Service.DispatchWorldAsync(Position(Msg.MW_MAPSVRLIST_REQ, Char, Key, 2));
        Assert.Equal([5, 0, 0, 0, 0x2B, 0x02, 0, 0, 0], Payload(Assert.Single(b.World.WithId(Msg.MW_MAPSVRLIST_ACK))));

        b.World.Clear();
        await b.Service.DispatchWorldAsync(Position(Msg.MW_MAPSVRLIST_REQ, Char, Key, 1));          // the world's idea of the channel disagrees
        Assert.False(b.World.Has(Msg.MW_MAPSVRLIST_ACK));
        Assert.True(client.Closed);
    }

    [Fact]
    public async Task ClosingAConnectionAtTheWorldsRequestDoesNotEndTheCharacterInTheWorld()
    {
        var board = new MemoryFenceBoard();
        using var a = new ChannelNode(1, board);
        var (s, client, _) = a.Enter(Char, Key);
        await a.Service.OnWorldConnectedAsync();
        a.World.Clear();

        await a.Service.DispatchWorldAsync(new PacketWriter(Msg.MW_CLOSECHAR_REQ).WriteUInt32(Char).WriteUInt32(Key).ToArray());
        Assert.True(client.Has(Msg.CS_SHUTDOWN_ACK));                                    // the client hangs up
        await a.Service.OnClientDisconnectAsync(s);
        Assert.False(a.World.Has(Msg.MW_CLOSECHAR_ACK));                                 // which is not the character leaving the world
    }

    [Fact]
    public async Task AMainChangeReadsTheCharacterAgain_KeepingWhatOnlyTheWorldKnows()
    {
        var h = new MapTestHarness();
        await h.Service.OnWorldConnectedAsync();
        var (s, _) = await h.EnterAsync(1, 10, 123, preSeeded: new Character { CharId = 1, Name = "Hero", Hp = 70, MaxHp = 100 });
        var first = s.Char!;
        first.GuildId = 77; first.PartyId = 9;                                           // the world's fields, the connection already joined by the world

        await h.Service.DispatchWorldAsync(MapTestHarness.EnterSvrReq(1, 123, dbLoad: 0));         // an in-memory change keeps the copy
        Assert.Same(first, s.Char);

        await h.Service.DispatchWorldAsync(MapTestHarness.EnterSvrReq(1, 123, dbLoad: 1));         // the old main released it: read it again
        Assert.NotSame(first, s.Char);
        Assert.Equal((77u, (ushort)9), (s.Char!.GuildId, s.Char.PartyId));
    }
}
