using TWorld.Data;
using TWorld.Protocol;
using TWorld.Server.World;
using Xunit;

namespace TWorld.Server.Tests;

/// <summary>Issue #92: the guild stat exp of a castle settlement is paid once per id, durably. The fake store behaves like
/// migration 073's TSaveCastleStatExp: the marker and the stats are written together or not at all.</summary>
public class CastleStatExpSettlementTests
{
    private sealed class FakeStore : ICastleStatExpStore
    {
        public readonly HashSet<Guid> Paid = [];
        public (byte Point, byte Level, uint Exp)? Stats;
        public bool Fail;
        public Task<bool> ApplyCastleStatExpAsync(Guid settlement, uint guildId, byte skillPoint, byte level, uint exp, CancellationToken ct = default)
        {
            if (Fail) throw new IOException("injected SQL failure");
            if (!Paid.Add(settlement)) return Task.FromResult(false);
            Stats = (skillPoint, level, exp);
            return Task.FromResult(true);
        }
    }

    private static WorldTestHost Host(FakeStore store, uint savedExp)
    {
        var host = new WorldTestHost();
        host.Service.CastleStatExpStore = store;
        host.State.Guilds[5] = new Guild { Id = 5, Name = "Knights", Country = (byte)Contry.Craxion, StatLevel = 5, StatExp = savedExp };
        return host;
    }

    private static void SendOccupy(TcpTestClient client, Guid settlement)
    {
        var occ = new PacketWriter(Msg.MW_CASTLEOCCUPY_ACK);
        occ.WriteByte(1); occ.WriteUInt16(200); occ.WriteUInt32(5); occ.WriteByte((byte)Contry.Craxion); occ.WriteUInt32(0); occ.WriteRaw(settlement.ToByteArray());
        client.Send(occ);
    }

    [Fact]
    public async Task ResentResultAfterWorldRestart_PaysOnce()
    {
        var store = new FakeStore(); var settlement = Guid.NewGuid();
        await using (var first = Host(store, 0))
        {
            using var client = await first.ConnectAsync(); CastleTests.Connect(client);
            SendOccupy(client, settlement);
            Assert.Equal(Msg.MW_CASTLEOCCUPY_REQ, client.Receive(TimeSpan.FromSeconds(5)).Id);
            Assert.Equal(Proto.CastleOccupyStatExp, first.State.Guilds[5].StatExp);
        }
        // World restarted before the map's echo: the guild is reloaded from SQL (already paid), the map resends the id.
        await using var second = Host(store, store.Stats!.Value.Exp);
        using var again = await second.ConnectAsync(); CastleTests.Connect(again);
        SendOccupy(again, settlement);
        Assert.Equal(Msg.MW_CASTLEOCCUPY_REQ, again.Receive(TimeSpan.FromSeconds(5)).Id);   // still echoed so the map can mark it
        Assert.Equal(Proto.CastleOccupyStatExp, second.State.Guilds[5].StatExp);
        Assert.Single(store.Paid);
    }

    [Fact]
    public async Task FailedSqlWrite_PaysNothingInMemory_IsNotEchoed_AndPaysOnTheResend()
    {
        var store = new FakeStore { Fail = true }; var settlement = Guid.NewGuid();
        await using var host = Host(store, 100);
        using var client = await host.ConnectAsync(); CastleTests.Connect(client);
        SendOccupy(client, settlement);
        client.Send(new PacketWriter(Msg.MW_ENDWAR_ACK).WriteUInt16(999));                    // barrier: the loop survived the failure
        Assert.Equal(Msg.MW_ENDWAR_REQ, client.Receive(TimeSpan.FromSeconds(5)).Id);          // no CASTLEOCCUPY_REQ before it
        Assert.Equal(100u, host.State.Guilds[5].StatExp);
        Assert.Empty(store.Paid);

        store.Fail = false;                                                                    // the map resends on reconnect
        SendOccupy(client, settlement);
        Assert.Equal(Msg.MW_CASTLEOCCUPY_REQ, client.Receive(TimeSpan.FromSeconds(5)).Id);
        Assert.Equal(100u + Proto.CastleOccupyStatExp, host.State.Guilds[5].StatExp);
        Assert.Equal(host.State.Guilds[5].StatExp, store.Stats!.Value.Exp);
    }

    [Fact]
    public async Task DuplicateWithinOneRun_PaysOnce()
    {
        var store = new FakeStore(); var settlement = Guid.NewGuid();
        await using var host = Host(store, 0);
        using var client = await host.ConnectAsync(); CastleTests.Connect(client);
        for (int i = 0; i < 2; i++)
        {
            SendOccupy(client, settlement);
            Assert.Equal(Msg.MW_CASTLEOCCUPY_REQ, client.Receive(TimeSpan.FromSeconds(5)).Id);
        }
        Assert.Equal(Proto.CastleOccupyStatExp, host.State.Guilds[5].StatExp);
        Assert.Single(store.Paid);
    }
}
