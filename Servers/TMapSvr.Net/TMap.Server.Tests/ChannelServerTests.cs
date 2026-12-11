using TMap.Data;
using TMap.Protocol;
using TMap.Server.Map;
using Xunit;

namespace TMap.Server.Tests;

/// <summary>Issue #16, phase 1: one map server per channel. The topology (TSVRCHART x TCHANNELCHART), the channel change across
/// servers and the once-per-world jobs, which only the server holding the default channel may run.</summary>
public class ChannelServerTests
{
    private const ushort Map = 0, CastleMap = 801, Castle = 4, Zone = 4;
    private const byte NoServer = 0xFF;

    private static readonly ushort[] Maps = { Map, CastleMap };

    /// <summary>Servers 1, 2 and 3 own channels 1, 2 and 3 of every map; the battle-royale server 50 owns channel 50.</summary>
    private static readonly (byte Server, ushort Map, byte Channel)[] Cells = Maps.SelectMany(m => new (byte, ushort, byte)[]
        { (1, m, 1), (2, m, 2), (3, m, 3), (50, m, 50) }).ToArray();

    private static TemplateStore Store()
    {
        var t = new TemplateStore();
        t.BattleZones[Zone] = new BattleZone(Zone, "Castle", CastleMap, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        t.Territories.Add(new TerritoryRow(LocalType.Castle, Castle, 0, 2640, "Knights", 0, 1_900_000_000, "", 0));
        t.Arenas.Add(new ArenaRow(1, 3, 1000, 17000, 17001));
        t.SpawnPositions[17000] = new SpawnPosRow(17000, Map, 100, 0, 100, 0);
        t.SpawnPositions[17001] = new SpawnPosRow(17001, Map, 130, 0, 100, 0);
        return t;
    }

    private static MapTestHarness Server(byte id, TemplateStore? templates = null)
    {
        var h = new MapTestHarness(templates);
        h.Options.ServerId = id;
        h.SetTopology(Cells);
        return h;
    }

    private static PacketWriter Position(ushort message, ClientSession s, byte channel)
    {
        var ch = s.Char!;
        return new PacketWriter(message).WriteUInt32(s.CharId).WriteUInt32(s.Key).WriteByte(channel)
            .WriteUInt16(ch.MapId).WriteFloat(ch.PosX).WriteFloat(ch.PosY).WriteFloat(ch.PosZ);
    }

    private static byte[] ChangeChannel(byte channel) => new PacketWriter(Msg.CS_CHGCHANNEL_REQ).WriteByte(channel).ToArray();

    [Fact]
    public void TheTopologyNamesTheOwnerOfAUnitPerChannel_TheFirstRowWins()
    {
        var topology = new ChannelTopology([
            new ChannelUnitRow(2, 7, 0x0103, 1), new ChannelUnitRow(3, 7, 0x0103, 1),   // two rows for one unit: the first wins
            new ChannelUnitRow(3, 7, 0x0103, 2), new ChannelUnitRow(3, 8, 0, 3)]);
        Assert.Equal((byte?)2, topology.ServerFor(7, 3 * 1024 + 5, 1 * 1024 + 9, 1));          // MAKEWORD(x / 1024, z / 1024) = 0x0103
        Assert.Equal((byte?)3, topology.ServerFor(7, 3 * 1024, 1 * 1024, 2));
        Assert.Null(topology.ServerFor(7, 0, 0, 1));                                      // no row for that unit
        Assert.Null(topology.ServerFor(7, 3 * 1024, 1 * 1024, 9));                        // nobody owns channel 9
        Assert.Equal([1], topology.ChannelsOf(2));
        Assert.Equal([1, 2, 3], topology.ChannelsOf(3));
        Assert.True(topology.HostsMap(3, 8));
        Assert.False(topology.HostsMap(2, 8));
        Assert.Empty(topology.ChannelsOf(9));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task ServerAnnouncesTheChannelsTheTopologyGivesIt(byte server)
    {
        var h = Server(server);
        await h.Service.OnWorldConnectedAsync();
        var r = new PacketReader(h.World.Last(Msg.MW_CONNECT_ACK)!);
        Assert.Equal(Proto.MakeServerId(server, SvrType.Map), r.ReadUInt16());
        Assert.Equal(1, r.ReadByte());
        Assert.Equal(server, r.ReadByte());
        Assert.Equal(0, r.Remaining);
    }

    private static async Task<(MapTestHarness h, ClientSession s, FakeClientChannel c)> Enter(byte server = 1)
    {
        var h = Server(server);
        await h.Service.OnWorldConnectedAsync();
        var (s, c) = await h.EnterAsync(1, 10, 123, x: 100, y: 4, z: 100, channel: server, preSeeded: new Character { CharId = 1, Name = "Hero", Hp = 70, MaxHp = 100, Mp = 80, MaxMp = 100 });
        c.Clear(); h.World.Clear();
        return (h, s, c);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task AChannelChangeToAnotherServerNamesThatServerToTheWorld(byte channel)
    {
        var (h, s, _) = await Enter();
        await h.Service.DispatchClientAsync(s, ChangeChannel(channel));
        Assert.Equal(Msg.MW_BEGINTELEPORT_ACK, new PacketReader(Assert.Single(h.World.Sent)).Id);
        h.World.Clear();

        await h.Service.DispatchWorldAsync(Position(Msg.MW_STARTTELEPORT_REQ, s, channel).ToArray());

        var r = new PacketReader(Assert.Single(h.World.WithId(Msg.MW_TELEPORT_ACK)));
        Assert.Equal((1u, s.Key, channel), (r.ReadUInt32(), r.ReadUInt32(), r.ReadByte()));
        Assert.Null(s.Grid);                                                              // it left this server's grid
    }

    [Fact]
    public async Task AChannelNobodyOwnsHasNoDestination_AndTheBattleServersAreNotReachedByAChannelChange()
    {
        var (h, s, c) = await Enter();
        foreach (byte channel in new byte[] { 9, 50 })                                    // no owner / the battle-royale server
        {
            c.Clear();
            await h.Service.DispatchClientAsync(s, ChangeChannel(channel));
            var reply = new PacketReader(Assert.Single(c.WithId(Msg.CS_CHGCHANNEL_ACK)));
            Assert.Equal((2, 1), (reply.ReadByte(), reply.ReadByte()));                   // CHC_NOCHANNEL, the old channel
            Assert.Empty(h.World.Sent);
        }

        await h.Service.DispatchWorldAsync(Position(Msg.MW_STARTTELEPORT_REQ, s, 9).ToArray());   // a world that asks anyway
        var ack = new PacketReader(Assert.Single(h.World.WithId(Msg.MW_TELEPORT_ACK)));
        ack.ReadUInt32(); ack.ReadUInt32();
        Assert.Equal(NoServer, ack.ReadByte());
    }

    [Fact]
    public async Task OnlyTheServerOfTheCellIsMainForIt()
    {
        var (h, s, _) = await Enter();
        await h.Service.DispatchWorldAsync(MapTestHarness.CheckMainReq(1, s.Key, 2, 0, 100, 4, 100));
        Assert.Empty(h.World.WithId(Msg.MW_CHECKMAIN_ACK));                                // channel 2 is server 2's
        await h.Service.DispatchWorldAsync(Position(Msg.MW_CONLIST_REQ, s, 2).ToArray());
        var none = new PacketReader(h.World.Last(Msg.MW_CONLIST_ACK)!);
        none.ReadUInt32(); none.ReadUInt32();
        Assert.Equal(0, none.ReadByte());
    }

    [Fact]
    public void TheWarsBelongToTheServerOfTheDefaultChannelAlone()
    {
        foreach (var (server, valid) in new[] { ((byte)1, true), ((byte)2, false), ((byte)3, false) })
        {
            var h = Server(server, Store());
            h.Service.InitTerritories();
            Assert.Equal(valid, h.Service.Territories[Castle].Valid);
        }
    }

    [Fact]
    public async Task ACastleSettlementIsReplayedByTheDefaultChannelServerOnly()
    {
        var settlement = new CastleSettlement(Guid.NewGuid(), Castle, 0, 2640, 0, [], [], 0);
        foreach (var (server, replays) in new[] { ((byte)1, true), ((byte)2, false), ((byte)3, false) })
        {
            var store = new HeldTerritoryStore(0);
            store.Journal[settlement.Id] = new() { Settlement = settlement, Applied = true, Ret = 0, Country = 0 };
            var h = Server(server, Store());
            h.Service.InitTerritories();
            h.Service.TerritoryOccupationStore = store;

            await h.Service.ReplayCastleSettlementsAsync();

            Assert.Equal(replays, h.World.Has(Msg.MW_CASTLEOCCUPY_ACK));                  // the world is told once, by the owner
            Assert.Equal(0, store.Applies);
        }
    }

    [Fact]
    public async Task AuctionsAreLoadedAndEndedByTheDefaultChannelServerOnly()
    {
        foreach (var (server, loads) in new[] { ((byte)1, 1), ((byte)2, 0) })
        {
            var h = Server(server, Store());
            var db = new FakeAuctionStore();
            h.Service.AuctionStore = db;
            await h.Service.LoadAuctionsAsync();
            Assert.Equal(loads, db.Loads);
        }
    }

    [Fact]
    public void ArenasExistOnTheDefaultChannelServerOnly()
    {
        foreach (var (server, arenas) in new[] { ((byte)1, 1), ((byte)2, 0) })
        {
            var h = Server(server, Store());
            h.Service.InitNpcs();
            Assert.Equal(arenas, h.Service.ArenaCount);
        }
    }

    [Fact]
    public void EachServerBuildsTheSpawnsOfItsOwnChannelOnly()
    {
        var t = new TemplateStore();
        t.MonsterSpawns.Add(new MonsterSpawnDef(new MonSpawnRow(9, 0, 0, 0, 0, 0, 0, 1, 0, 100, 0, 0, 0), new()));
        foreach (byte server in new byte[] { 1, 2 })
        {
            var h = Server(server, t);
            h.Service.InitMonsterSpawns();
            Assert.Equal(server, h.Service.SpawnChannels.Single());
        }
    }

    [Fact]
    public void AServerWithADatabaseAndAnEmptyTopologyOwnsNothingAndRefusesToStart()
    {
        var options = new MapServerOptions { ServerId = 2 };
        options.Db.GameConnectionString = "Server=127.0.0.1,1;Database=4DevQuestTest_unreachable;User Id=fixture;Password=unused;Encrypt=False;Connect Timeout=1;ConnectRetryCount=0;Pooling=False";
        var service = new MapService(options, new MapState(), new FakeWorldSink(), new GameDatabase(options.Db.GameConnectionString), Store(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<MapService>.Instance, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
        service.InitTerritories();
        Assert.False(service.Territories[Castle].Valid);                                  // not a second host of the wars after a failed topology read
        Assert.Throws<InvalidOperationException>(service.VerifyTopology);

        new MapTestHarness().Service.VerifyTopology();                                    // without a database the single-server defaults stand
    }

    [Fact]
    public async Task AnEndedLotIsOnlyEndedByTheDefaultChannelServer()
    {
        // The cluster's topology: server 1 owns channel 1, server 2 owns channel 2. The same lot, the same clock; only the server's id differs.
        var cluster = new ChannelTopology([new ChannelUnitRow(1, 0, 0, 1), new ChannelUnitRow(2, 0, 0, 2)]);
        foreach (var (server, appended) in new[] { ((byte)2, 0L), ((byte)1, 1L) })
        {
            using var f = new AuctionFixture(applyAtOnce: true);
            f.Options.ServerId = server;
            f.Templates.Topology = cluster;
            f.Service.AddAuctionForTest(new Auction { Id = 9, NpcId = 1, Seller = 1, SellerName = "Ann", Direct = 700, Start = 100, Bid = 100, End = 100, BidCount = 0,
                Item = new Item { DlId = 5555, TemplateId = 200, Count = 1 } });
            f.Service.RunAuctionEnds();
            await f.Service.RecoverPendingSavesAsync();                                   // the DB lane has run everything queued before this
            Assert.Equal(appended, f.Queue.Inner.State.Sequence);
        }
    }
}
