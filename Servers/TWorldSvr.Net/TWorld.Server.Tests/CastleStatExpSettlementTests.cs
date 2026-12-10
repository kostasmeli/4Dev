using TWorld.Data;
using TWorld.Protocol;
using TWorld.Server.World;
using Xunit;

namespace TWorld.Server.Tests;

/// <summary>Issue #92: the guild stat exp of a castle settlement is paid once per id, durably.</summary>
public class CastleStatExpSettlementTests
{
    private enum Failure { None, BeforeCommit, AfterCommit }

    /// <summary>Models migration 073's proc and TGUILDSTATSTABLE: the marker and the stored stats change together or not at all.</summary>
    private sealed class FakeStore : ICastleStatExpStore
    {
        public readonly HashSet<Guid> Paid = [];
        public (byte Point, byte Level, uint Exp) Stored = (0, 5, 0);
        public Failure Fail;
        public Task<CastleStatExpResult> ApplyCastleStatExpAsync(Guid settlement, uint guildId, byte skillPoint, byte level, uint exp, CancellationToken ct = default)
        {
            if (Fail == Failure.BeforeCommit) throw new IOException("injected SQL failure");
            bool paid = Paid.Add(settlement);
            if (paid) Stored = (skillPoint, level, exp);
            if (Fail == Failure.AfterCommit) throw new IOException("injected timeout after the commit");
            return Task.FromResult(new CastleStatExpResult(paid, Stored.Point, Stored.Level, Stored.Exp));
        }
    }

    /// <summary>A World start: the guild is loaded from what the store holds, as WorldWorker loads TGUILDSTATSTABLE.</summary>
    private static WorldTestHost Host(FakeStore store)
    {
        var host = new WorldTestHost();
        host.Service.CastleStatExpStore = store;
        host.State.Guilds[5] = new Guild { Id = 5, Name = "Knights", Country = (byte)Contry.Craxion, StatPoint = store.Stored.Point, StatLevel = store.Stored.Level, StatExp = store.Stored.Exp };
        return host;
    }

    private static void SendOccupy(TcpTestClient client, Guid settlement)
    {
        var occ = new PacketWriter(Msg.MW_CASTLEOCCUPY_ACK);
        occ.WriteByte(1); occ.WriteUInt16(200); occ.WriteUInt32(5); occ.WriteByte((byte)Contry.Craxion); occ.WriteUInt32(0); occ.WriteRaw(settlement.ToByteArray());
        client.Send(occ);
    }

    /// <summary>Reads until <paramref name="id"/> arrives; the timer also sends unrelated packets (nation balance).</summary>
    private static void ReceiveUntil(TcpTestClient client, ushort id, ushort forbidden = 0)
    {
        for (int i = 0; i < 20; i++)
        {
            ushort got = client.Receive(TimeSpan.FromSeconds(5)).Id;
            Assert.NotEqual(forbidden, got);
            if (got == id) return;
        }
        Assert.Fail($"Message {id} never arrived");
    }

    /// <summary>Proves the loop handled everything so far and no CASTLEOCCUPY_REQ was sent.</summary>
    private static void AssertNothingBroadcast(TcpTestClient client)
    {
        client.Send(new PacketWriter(Msg.MW_ENDWAR_ACK).WriteUInt16(999));
        ReceiveUntil(client, Msg.MW_ENDWAR_REQ, forbidden: Msg.MW_CASTLEOCCUPY_REQ);
    }

    [Fact]
    public async Task ResentResultAfterWorldRestart_PaysOnce()
    {
        var store = new FakeStore(); var settlement = Guid.NewGuid();
        await using (var first = Host(store))
        {
            using var client = await first.ConnectAsync(); CastleTests.Connect(client);
            SendOccupy(client, settlement);
            Assert.Equal(Msg.MW_CASTLEOCCUPY_REQ, client.Receive(TimeSpan.FromSeconds(5)).Id);
            Assert.Equal(Proto.CastleOccupyStatExp, first.State.Guilds[5].StatExp);
        }
        // World restarted before the map's echo: the guild is reloaded from SQL (already paid), the map resends the id.
        await using var second = Host(store);
        Assert.Equal(Proto.CastleOccupyStatExp, second.State.Guilds[5].StatExp);
        using var again = await second.ConnectAsync(); CastleTests.Connect(again);
        SendOccupy(again, settlement);
        Assert.Equal(Msg.MW_CASTLEOCCUPY_REQ, again.Receive(TimeSpan.FromSeconds(5)).Id);   // still echoed so the map can mark it
        Assert.Equal(Proto.CastleOccupyStatExp, second.State.Guilds[5].StatExp);
        Assert.Single(store.Paid);
    }

    [Fact]
    public async Task FailedSqlWrite_PaysNothingInMemory_IsNotBroadcast_AndTheTimerRetriesUntilSqlIsBack()
    {
        var store = new FakeStore { Fail = Failure.BeforeCommit };
        await using var host = Host(store);
        using var client = await host.ConnectAsync(); CastleTests.Connect(client);
        SendOccupy(client, Guid.NewGuid());
        AssertNothingBroadcast(client);
        Assert.Equal(0u, host.State.Guilds[5].StatExp);
        Assert.Empty(store.Paid);

        await host.Service.OnTimerAsync();                                                     // still failing: still nothing
        Assert.Equal(0u, host.State.Guilds[5].StatExp);

        store.Fail = Failure.None;                                                             // SQL is back; no map resend needed
        await host.Service.OnTimerAsync();
        ReceiveUntil(client, Msg.MW_CASTLEOCCUPY_REQ);
        Assert.Equal(Proto.CastleOccupyStatExp, host.State.Guilds[5].StatExp);
        Assert.Equal(Proto.CastleOccupyStatExp, store.Stored.Exp);
        await host.Service.OnTimerAsync();                                                     // paid and broadcast once, not again
        AssertNothingBroadcast(client);
    }

    [Fact]
    public async Task CommitWhoseAnswerWasLost_TakesTheStoredStatsOverOnTheRetry()
    {
        var store = new FakeStore { Fail = Failure.AfterCommit };
        await using var host = Host(store);
        using var client = await host.ConnectAsync(); CastleTests.Connect(client);
        SendOccupy(client, Guid.NewGuid());
        AssertNothingBroadcast(client);
        Assert.Equal(0u, host.State.Guilds[5].StatExp);                                        // SQL has it, memory does not yet
        Assert.Equal(Proto.CastleOccupyStatExp, store.Stored.Exp);

        store.Fail = Failure.None;
        await host.Service.OnTimerAsync();                                                     // the proc answers "already paid" with the stored stats
        ReceiveUntil(client, Msg.MW_CASTLEOCCUPY_REQ);
        Assert.Equal(store.Stored.Exp, host.State.Guilds[5].StatExp);                          // else the next absolute save would erase the payment
        Assert.Single(store.Paid);
    }

    [Fact]
    public async Task DuplicateWithinOneRun_PaysOnce()
    {
        var store = new FakeStore(); var settlement = Guid.NewGuid();
        await using var host = Host(store);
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
