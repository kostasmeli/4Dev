using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using TMap.Data;
using TMap.Protocol;
using TMap.Server;
using TMap.Server.Map;
using Xunit;

namespace TMap.Server.Tests;

/// <summary>GM gift mail is journal-first like every other operator reward (issue #50 follow-up):
/// the ServerPosts intent commits to the SQL save queue before any delivery attempt, the ack means
/// "journaled", and an append failure surfaces as CmGiftFail/GigMailFailed with no gift log.</summary>
public sealed class CmgiftJournalTests
{
    private sealed class GateStore : IOperatorPostStore
    {
        public TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls;
        public Task VerifyOperatorPostSchemaAsync() => Task.CompletedTask;
        public async Task<OperatorPostResult> DeliverOperatorPostAsync(OperatorPostIntent intent)
        {
            Calls++; Entered.TrySetResult();
            await Release.Task.WaitAsync(TimeSpan.FromSeconds(10));
            return new(0, 77, intent.CharId, "Hero", true);
        }
    }

    private sealed class Fixture : IDisposable
    {
        public readonly MemorySaveQueueStore Queue = new();
        public readonly GateStore Posts = new();
        public readonly FakeGmStore Gm = new();
        public readonly MapService S;
        public readonly FakeWorldSink World = new();
        public readonly FakeClientChannel HeroCh = new(), GmCh = new();
        public readonly Character Hero;
        private readonly IDisposable _lease;

        public Fixture()
        {
            var t = new TemplateStore();
            t.Items[200] = new(200, 0, new float[4], Stack: 30, ClassId: uint.MaxValue);
            t.SvrMsgs[6] = "Operator";
            t.QuestItems[301] = new QuestItemRow(301,
                new FullItemRow(0, 0, 0, 200, 7, 1, 3, 120, 110, 4, 0, 2,
                    [1, 2, 0, 0, 0, 0], [101, 102, 0, 0, 0, 0], [11, 12, 13, 14, 15, 16], 5, 201, 0), 2, 0);
            var opt = new MapServerOptions();
            opt.Db.GameConnectionString = "Server=fixture;Database=fixture";
            var state = new MapState();
            S = new(opt, state, World, new GameDatabase(opt.Db.GameConnectionString), t,
                NullLogger<MapService>.Instance, NullLogger.Instance)
            { SaveQueueStore = Queue, OperatorPostStore = Posts, GmStore = Gm };
            _lease = S.OpenSaveQueue()!;
            var hero = new Character { CharId = 1, Name = "Hero", DbLoaded = true, Country = 1, AidCountry = 3, Level = 20, Hp = 100, MaxHp = 100, MapId = 0, PosX = 100, PosZ = 100 };
            Hero = hero;
            hero.Invens.Add(new Inven { InvenId = 255 });
            var s1 = new ClientSession(HeroCh) { CharId = 1, UserId = 10, Key = 11, Channel = 1, IsMain = true, State = EnterState.InGame, Char = hero };
            state.Register(s1); state.EnterWorld(s1);
            var gm = new Character { CharId = 9, Name = "Gina", DbLoaded = true, Country = 1, AidCountry = 3, Level = 20, Hp = 100, MaxHp = 100, MapId = 0, PosX = 101, PosZ = 100 };
            gm.Invens.Add(new Inven { InvenId = 255 });
            var s9 = new ClientSession(GmCh) { CharId = 9, UserId = 38, Key = 19, Channel = 1, IsMain = true, State = EnterState.InGame, Char = gm };
            state.Register(s9); state.EnterWorld(s9);
        }
        public OperatorPostIntent JournalIntent()
        {
            var row = Assert.Single(Queue.State.Rows.Values);
            var entry = JsonSerializer.Deserialize<SaveQueueEntry>(row.Payload, SqlSaveQueue.Json)!;
            return Assert.Single(entry.OperatorPosts!);
        }
        public void Dispose() => _lease.Dispose();
    }

    private static byte[] GiftReq(uint target, byte type, uint value, byte count = 1) =>
        new PacketWriter(Msg.MW_CMGIFT_REQ).WriteUInt32(target).WriteByte(type).WriteUInt32(value).WriteByte(count)
            .WriteString("For you").WriteString("Enjoy").WriteUInt32(9).WriteByte(0).WriteUInt16(42).WriteUInt16(43).WriteByte(0).ToArray();

    [Fact]
    public async Task MagicGift_JournaledBeforeDelivery_PreservesItemFields()
    {
        using var f = new Fixture();
        var dispatch = f.S.DispatchWorldAsync(GiftReq(1, 2, 301, count: 3));
        await f.Posts.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, f.Queue.Count);
        var intent = f.JournalIntent();
        var item = Assert.Single(intent.Items);
        Assert.Equal((0L, (byte)2, 0u, (byte)0, (ushort)200, (byte)7, (byte)3, (byte)3, 120u, 110u, (byte)4, (byte)2, (byte)5, (ushort)201),
            (item.DlId, item.StorageType, item.StorageId, item.ItemSlot, item.TemplateId, item.Level, item.Count,
                item.GLevel, item.DuraMax, item.DuraCur, item.RefineCur, item.GradeEffect, item.Gem, item.MoggItemId));
        Assert.True(item.EndTime > 0);
        Assert.Equal((byte)1, item.Magic[0]); Assert.Equal((ushort)101, item.Value[0]); Assert.Equal(11u, item.Ext[0]);
        Assert.EndsWith("For you", intent.Title); Assert.Equal("For you".Length + 8, intent.Title.Length);
        Assert.EndsWith("Enjoy", intent.Message); Assert.Equal("Enjoy".Length + 8, intent.Message.Length);
        Assert.Equal("Operator", intent.Sender);
        Assert.Equal(0, new PacketReader(f.GmCh.Last(Msg.CS_CMGIFT_ACK)!).ReadByte());   // success ack already sent
        Assert.Empty(f.Gm.Logs);                                                          // gift log waits behind the gated drain

        f.Posts.Release.TrySetResult();
        await dispatch;
        Assert.True(await f.Gm.Written.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal((10u, 1u, (ushort)42, 9u, (ushort)0), Assert.Single(f.Gm.Logs));
        Assert.Equal(1, f.Posts.Calls);
        await f.S.RecoverPendingSavesAsync();
        Assert.Equal(0, f.Queue.Count);
    }

    [Fact]
    public async Task AppendFailure_CmgiftAckFail_NoGiftLog()
    {
        using var f = new Fixture();
        f.Queue.FailAppend = true;
        await f.S.DispatchWorldAsync(GiftReq(1, 1, 200));
        Assert.Equal(5, new PacketReader(f.GmCh.Last(Msg.CS_CMGIFT_ACK)!).ReadByte());   // CMGIFT_FAIL
        Assert.Empty(f.Gm.Logs);
        Assert.Equal(0, f.Posts.Calls);
        Assert.Equal(0, f.Queue.Count);
    }

    [Fact]
    public async Task MoneyGift_JournaledEmptyItemsWithSplit()
    {
        using var f = new Fixture();
        var dispatch = f.S.DispatchWorldAsync(GiftReq(1, 3, 1234567));
        await f.Posts.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var intent = f.JournalIntent();
        Assert.Empty(intent.Items);
        Assert.Equal((1u, 234u, 567u), (intent.Gold, intent.Silver, intent.Cooper));
        Assert.Equal(0, new PacketReader(f.GmCh.Last(Msg.CS_CMGIFT_ACK)!).ReadByte());
        f.Posts.Release.TrySetResult();
        await dispatch;
        Assert.True(await f.Gm.Written.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Single(f.Gm.Logs);
    }

    private static byte[] GrantReq()
    {
        var w = new PacketWriter(Msg.MW_CMITEMGRANT_REQ).WriteUInt32(1).WriteUInt32(77).WriteString("gm1").WriteString("Hero")
            .WriteUInt16(200).WriteByte(1).WriteByte(0).WriteByte(0).WriteByte(0).WriteByte(0);
        for (int i = 0; i < 6; i++) w.WriteByte(0);
        for (int i = 0; i < 6; i++) w.WriteUInt16(0);
        return w.WriteString("Hi").WriteString("Enjoy").ToArray();
    }

    [Fact]
    public async Task ItemGrant_JournaledAckSuccessBeforeDelivery()
    {
        using var f = new Fixture();
        var dispatch = f.S.DispatchWorldAsync(GrantReq());
        await f.Posts.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, f.Queue.Count);
        var ack = new PacketReader(f.World.Last(Msg.MW_CMITEMGRANT_ACK)!);
        Assert.Equal((byte)0, ack.ReadByte()); Assert.Equal(77u, ack.ReadUInt32());   // GigSuccess before delivery completes
        f.Posts.Release.TrySetResult();
        await dispatch;
        Assert.True(await f.Gm.Written.WaitAsync(TimeSpan.FromSeconds(5)));
        var row = Assert.Single(f.Gm.Grants);
        Assert.Equal((byte)0, row.Result);
        Assert.Equal(1, f.Posts.Calls);
    }

    [Fact]
    public async Task MeritGift_AppendFailure_DoesNotGrant_AndRetryGrantsOnce()
    {
        using var f = new Fixture();
        f.Queue.FailAppend = true;
        await f.S.DispatchWorldAsync(GiftReq(1, 4, 25));
        Assert.Equal(5, new PacketReader(f.GmCh.Last(Msg.CS_CMGIFT_ACK)!).ReadByte());
        Assert.Equal(0u, f.Hero.PvpUseablePoint);
        Assert.Empty(f.Gm.Logs);

        f.Queue.FailAppend = false;
        var dispatch = f.S.DispatchWorldAsync(GiftReq(1, 4, 25));
        await f.Posts.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(25u, f.Hero.PvpUseablePoint);   // granted once, after journaling
        Assert.Equal(0, new PacketReader(f.GmCh.Last(Msg.CS_CMGIFT_ACK)!).ReadByte());
        f.Posts.Release.TrySetResult();
        await dispatch;
        Assert.True(await f.Gm.Written.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Single(f.Gm.Logs);
        Assert.Equal(25u, f.Hero.PvpUseablePoint);
    }

    [Fact]
    public async Task MissingOperatorStore_CmgiftAckFail_NoGiftLog()
    {
        using var f = new Fixture();
        f.S.OperatorPostStore = null;
        await f.S.DispatchWorldAsync(GiftReq(1, 1, 200));
        Assert.Equal(5, new PacketReader(f.GmCh.Last(Msg.CS_CMGIFT_ACK)!).ReadByte());
        Assert.Empty(f.Gm.Logs);
        Assert.Equal(0, f.Queue.Count);
    }

    [Fact]
    public async Task ErrPostGift_SwapsLoggedIds_OnJournaledSuccess()
    {
        using var f = new Fixture();
        var req = new PacketWriter(Msg.MW_CMGIFT_REQ).WriteUInt32(1).WriteByte(1).WriteUInt32(200).WriteByte(1)
            .WriteString("For you").WriteString("Enjoy").WriteUInt32(9).WriteByte(0).WriteUInt16(42).WriteUInt16(43).WriteByte(4).ToArray();
        var dispatch = f.S.DispatchWorldAsync(req);
        await f.Posts.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(4, new PacketReader(f.GmCh.Last(Msg.CS_CMGIFT_ACK)!).ReadByte());   // CMGIFT_ERRPOST preserved
        f.Posts.Release.TrySetResult();
        await dispatch;
        Assert.True(await f.Gm.Written.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal((10u, 1u, (ushort)43, 9u, (ushort)42), Assert.Single(f.Gm.Logs));
    }

    [Fact]
    public async Task ItemGrant_AppendFailure_GigMailFailedWithAuditRow()
    {
        using var f = new Fixture();
        f.Queue.FailAppend = true;
        await f.S.DispatchWorldAsync(GrantReq());
        var ack = new PacketReader(f.World.Last(Msg.MW_CMITEMGRANT_ACK)!);
        Assert.Equal((byte)4, ack.ReadByte()); Assert.Equal(77u, ack.ReadUInt32());   // GigMailFailed
        Assert.True(await f.Gm.Written.WaitAsync(TimeSpan.FromSeconds(5)));
        var row = Assert.Single(f.Gm.Grants);
        Assert.Equal((byte)4, row.Result);
        Assert.Equal(0, f.Posts.Calls);
    }
}
