using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using TMap.Data;
using TMap.Protocol;
using TMap.Server.Map;
using Xunit;

namespace TMap.Server.Tests;

/// <summary>A save queue whose drain can be held back and whose append can fail or be observed.</summary>
internal sealed class JournalStore : ICharacterSaveQueueStore
{
    public readonly MemorySaveQueueStore Inner = new();
    public bool FailAppend, BlockDrain;
    public Action? BeforeAppend;
    public void Open(string identity) => Inner.Open(identity);
    public void AssertLease() { if (BlockDrain) throw new IOException("Hold background application"); Inner.AssertLease(); }
    public long Boundary => Inner.Boundary;
    public int Count => Inner.Count;
    public bool IsFencedByOther(uint charId) => Inner.IsFencedByOther(charId);
    public long Append(Guid id, string checksum, string payload, IReadOnlyCollection<uint> chars)
    {
        BeforeAppend?.Invoke();
        if (FailAppend) throw new IOException("SQL queue unavailable");
        return Inner.Append(id, checksum, payload, chars);
    }
    public IReadOnlyList<StoredCharacterSave> Read(long boundary) => Inner.Read(boundary);
    public void Acknowledge(long sequence) => Inner.Acknowledge(sequence);
    public void Dispose() => Inner.Dispose();
}

/// <summary>A map with the journaled auction path: the SQL save queue in memory, the lot procs and the mailbox as fakes
/// (the SQL side is exercised by the QuestEngineCheck auction scenario against a live database). With
/// <c>applyAtOnce</c> the drain runs and the snapshot step succeeds, so the real continuation runs.</summary>
internal sealed class AuctionFixture : IDisposable
{
    public readonly JournalStore Queue = new();
    public readonly FakeAuctionStore Db = new();
    public readonly FakePostStore Mail = new();
    public readonly FakeAuctionOperations Ops;
    public readonly TemplateStore Templates = new() { Topology = MapTestHarness.OneServer() };
    public readonly MapService Service;
    public readonly MapServerOptions Options;
    public readonly MapState State = new();
    private readonly IDisposable _lease;

    public AuctionFixture(bool applyAtOnce = false)
    {
        var options = Options = new MapServerOptions();
        options.Db.GameConnectionString = "Server=127.0.0.1,1;Database=4DevQuestTest_unreachable;User Id=fixture;Password=unused;Encrypt=False;Connect Timeout=1;ConnectRetryCount=0;Pooling=False";
        Ops = new(Db, Mail);
        Service = new(options, State, new FakeWorldSink(), new GameDatabase(options.Db.GameConnectionString), Templates, NullLogger<MapService>.Instance, NullLogger.Instance)
            { SaveQueueStore = Queue, PostOperationStore = Ops, PostStore = Mail, AuctionStore = Db, UnixNow = () => 500 };
        _lease = Service.OpenSaveQueue()!;
        Service.ApplyItemIdSeed(1000000);
        if (applyAtOnce) Release();
    }

    /// <summary>Lets the queue apply: the operation runs against the fakes and the snapshot step succeeds.</summary>
    public void Release() { Queue.BlockDrain = false; Service.SnapshotWriter = _ => Task.CompletedTask; }

    public (ClientSession Session, FakeClientChannel Client, Character Char) Enter(uint charId, uint userId, string name)
    {
        var ch = new Character { CharId = charId, Name = name, DbLoaded = true, Level = 20, Country = 1, MaxHp = 100, Hp = 100, Gold = 1 };   // 1 000 000
        ch.Invens.Add(new Inven { InvenId = 0xFF, SlotCount = 16 });
        var client = new FakeClientChannel();
        var session = new ClientSession(client) { CharId = charId, UserId = userId, Key = charId, Channel = 1, IsMain = true, State = EnterState.InGame, Char = ch };
        State.Register(session);
        Mail.Chars[name] = charId;
        return (session, client, ch);
    }

    public SaveQueueEntry Entry() => JsonSerializer.Deserialize<SaveQueueEntry>(Assert.Single(Queue.Inner.State.Rows.Values).Payload, SqlSaveQueue.Json)!;
    public void Dispose() => _lease.Dispose();
}

/// <summary>Issue #13: every auction operation is one durable record appended before any client response (version 5 with the
/// character snapshot for register, bid and buy; version 6 without for cancel and end), applied once behind a receipt, with
/// its letters written by the same transaction as the proc. The map's half is checked here against fakes.</summary>
public sealed class AuctionPersistenceTests
{
    private const uint Ann = 1, Bob = 2, Cid = 3;
    private const ushort Npc = 20841, Sword = 100, Potion = 200;
    private static readonly ItemTemplate SwordTpl = new(Sword, 0, new[] { 1f, 0f, 0f, 0f }, Type: 1, DefaultLevel: 10, Stack: 1, IsSell: 1, Code: 0x01_02_03);
    private static readonly ItemTemplate PotionTpl = new(Potion, 0, new[] { 1f, 0f, 0f, 0f }, Type: 7, Stack: 50, IsSell: 1, Code: 0x05_00_01);

    private sealed record World(AuctionFixture F, ClientSession A, FakeClientChannel Ca, Character Ann, ClientSession B, FakeClientChannel Cb, Character Bob)
    {
        public async Task Send(ClientSession who, ushort id, Action<PacketWriter> body) { var w = new PacketWriter(id); body(w); await F.Service.DispatchClientAsync(who, w.ToArray()); }
        public Task Reg(byte slot, long direct, long start, ushort hours = 24) => Send(A, Msg.CS_AUCTIONREG_REQ, w =>
        {
            w.WriteUInt16(Npc); w.WriteUInt16(hours); w.WriteByte(0xFF); w.WriteByte(slot); w.WriteInt64(direct); w.WriteInt64(start); w.WriteUInt32(0);
        });
        public Task Bid(ClientSession who, uint id, long price) => Send(who, Msg.CS_AUCTIONBID_REQ, w => { w.WriteUInt16(Npc); w.WriteUInt32(id); w.WriteInt64(price); });
        public Task Buy(ClientSession who, uint id, byte count) => Send(who, Msg.CS_AUCTIONBUYDIRECT_REQ, w => { w.WriteUInt16(Npc); w.WriteUInt32(id); w.WriteByte(count); });
        public Task Cancel(ClientSession who, uint id) => Send(who, Msg.CS_AUCTIONREGCANCEL_REQ, w => { w.WriteUInt16(Npc); w.WriteUInt32(id); });
        public Task Tick() => F.Service.OnTimerAsync();
        public void Give(byte slot, ItemTemplate tpl, byte count = 1, long dlId = 101)
            => Ann.FindInven(0xFF)!.Items.Add(new Item { ItemSlot = slot, TemplateId = tpl.ItemId, Count = count, Template = tpl, DlId = dlId });
        public static byte Ack(FakeClientChannel c, ushort id) => new PacketReader(c.Last(id)!).ReadByte();
        public static long Total(CharacterSaveSnapshot s) => s.Character.Cooper + 1000L * (s.Character.Silver + 1000L * s.Character.Gold);
    }

    private static World Open(bool applyAtOnce = false)
    {
        var f = new AuctionFixture(applyAtOnce);
        f.Templates.Items[Sword] = SwordTpl; f.Templates.Items[Potion] = PotionTpl;
        f.Templates.SvrMsgs[13] = "Auctioneer"; f.Templates.SvrMsgs[22] = "You won %s."; f.Templates.SvrMsgs[24] = "Your %s is back.";
        f.Service.AddNpc(new Npc { Id = Npc, Type = 10, Country = 1, MapId = 0 });
        var (a, ca, ann) = f.Enter(Ann, 11, "Ann");
        var (b, cb, bob) = f.Enter(Bob, 12, "Bob");
        return new World(f, a, ca, ann, b, cb, bob);
    }

    /// <summary>A lot of Ann's sword that is already on the auction house, as if loaded at start.</summary>
    private static (Auction Lot, uint Id) ListedLot(World w, byte count = 1, ItemTemplate? tpl = null, long direct = 10_000, long start = 1_000)
    {
        tpl ??= SwordTpl;
        const uint id = 700;
        w.F.Service.AddAuctionForTest(new Auction
        {
            Id = id, NpcId = Npc, Seller = Ann, SellerName = "Ann", Direct = direct, Start = start, Bid = start, End = 90_000, Code = tpl.Code,
            Item = new Item { DlId = 5555, TemplateId = tpl.ItemId, Count = count, Template = tpl },
        });
        return (w.F.Service.AuctionForTest(id)!, id);
    }

    // ================= register =================

    [Fact]
    public async Task RegisterJournalsFeeBagRowAndLotInOneRecordBeforeAnyResponse()
    {
        var w = Open();
        w.Give(5, SwordTpl);
        w.F.Queue.BeforeAppend = () =>
        {
            Assert.False(w.Ca.Has(Msg.CS_AUCTIONREG_ACK)); Assert.False(w.Ca.Has(Msg.CS_DELITEM_ACK)); Assert.False(w.Ca.Has(Msg.CS_MONEY_ACK));
        };
        w.F.Queue.BlockDrain = true;
        await w.Reg(5, 10_000, 1_000);

        var entry = w.F.Entry();
        Assert.Equal(5, entry.Version);
        var op = entry.Post!; var call = op.Auction!;
        Assert.Equal((PostOperationKind.AuctionReg, Ann, 10_000L, 1_000L), (op.Kind, op.CharId, call.Direct, call.Start));
        Assert.True(call.LotItemId > 1000000); Assert.Equal(call.LotItemId, call.LotItem!.Value.DlId);   // a new row, not the bag's
        Assert.Equal(1_000_000 - 200, World.Total(entry.Character!));
        Assert.Empty(entry.Character!.Items!); Assert.Contains(101L, entry.Deletes!);                  // the bag's row goes in the same record
        var refusal = Assert.Single(call.Letters);
        Assert.Equal((AuctionWhen.Failed, AuctionRecipient.Actor, 200L), (refusal.When, refusal.To, refusal.Money));
        Assert.Equal(call.LotItemId, refusal.Item!.Value.DlId);                                       // the refusal letter carries the lot's own row back
        Assert.Empty(w.F.Ops.Executed);
        Assert.False(w.Ca.Has(Msg.CS_AUCTIONREG_ACK));                                                // the answer follows the applied result
        Assert.True(w.Ca.Has(Msg.CS_MONEY_ACK)); Assert.True(w.Ca.Has(Msg.CS_DELITEM_ACK));
    }

    [Fact]
    public async Task RegisterAnswersAndListsTheLotOnlyAfterTheRecordApplies()
    {
        var w = Open(applyAtOnce: true);
        w.Give(5, SwordTpl);
        await w.Reg(5, 10_000, 1_000);
        Assert.False(w.Ca.Has(Msg.CS_AUCTIONREG_ACK));
        await w.Tick();

        var r = new PacketReader(w.Ca.Last(Msg.CS_AUCTIONREG_ACK)!);
        Assert.Equal((0, 500u), (r.ReadByte(), r.ReadUInt32()));
        Assert.Contains(500u, w.Ann.AuctionReg); Assert.NotNull(w.F.Service.AuctionForTest(500));
        Assert.Equal(w.F.Ops.Executed.Single().Auction!.LotItemId, w.F.Service.AuctionForTest(500)!.Item.DlId);
        Assert.Equal(0, w.F.Queue.Count);
    }

    [Fact]
    public async Task ARefusedRegisterReturnsTheItemAndTheFeeInOneLetter()
    {
        var w = Open(applyAtOnce: true); w.F.Db.RegRet = 6;
        w.Give(5, SwordTpl);
        await w.Reg(5, 10_000, 1_000); await w.Tick();

        Assert.Equal(6, World.Ack(w.Ca, Msg.CS_AUCTIONREG_ACK));
        var mail = Assert.Single(w.F.Mail.Mails);
        Assert.Equal((Ann, 200u), (mail.CharId, mail.Cooper)); Assert.Equal(Sword, Assert.Single(mail.Items).TemplateId);   // header and item together
        Assert.Empty(w.F.Db.Saved); Assert.Null(w.F.Service.AuctionForTest(500));
    }

    // ================= append failure, replay, recovery =================

    [Fact]
    public async Task AppendFailureQuarantinesTheBidderAndLeaksNothing()
    {
        var w = Open(); var (_, id) = ListedLot(w);
        w.F.Queue.FailAppend = true;
        await w.Bid(w.B, id, 2_000);

        Assert.Empty(w.F.Queue.Inner.State.Rows); Assert.False(w.Bob.DbLoaded); Assert.True(w.Cb.Closed);
        Assert.False(w.Cb.Has(Msg.CS_AUCTIONBID_ACK)); Assert.False(w.Cb.Has(Msg.CS_MONEY_ACK));
        Assert.False(w.F.Service.AuctionForTest(id)!.Ending);                                       // the lot is free again
        Assert.Empty(w.F.Ops.Executed);
    }

    [Fact]
    public async Task BidJournalsTheMoneyTheBidAndTheRefundLetterTogether()
    {
        var w = Open(); var (lot, id) = ListedLot(w);
        w.F.Queue.BeforeAppend = () => { Assert.False(w.Cb.Has(Msg.CS_AUCTIONBID_ACK)); Assert.False(w.Cb.Has(Msg.CS_MONEY_ACK)); };
        w.F.Queue.BlockDrain = true;
        await w.Bid(w.B, id, 2_000);

        var entry = w.F.Entry(); var call = entry.Post!.Auction!;
        Assert.Equal(5, entry.Version);
        Assert.Equal((PostOperationKind.AuctionBid, Bob, id, 2_000L), (entry.Post.Kind, entry.Post.CharId, call.AuctionId, call.Price));
        Assert.Equal(1_000_000 - 2_000, World.Total(entry.Character!));
        Assert.Equal(new[] { (AuctionWhen.Failed, AuctionRecipient.Actor, 2_000L, false), (AuctionWhen.DoneWithOther, AuctionRecipient.Other, 0L, true) },
            call.Letters.Select(l => (l.When, l.To, l.Money, l.MoneyFromProc)).ToArray());          // the refund of the one outbid is the proc's price
        Assert.True(lot.Ending);                                                                      // busy until the continuation
        Assert.False(w.Cb.Has(Msg.CS_AUCTIONBID_ACK));
        Assert.True(w.Cb.Has(Msg.CS_MONEY_ACK));
    }

    [Fact]
    public async Task ApplyingTheSameRecordTwiceRunsTheOperationOnce()
    {
        var w = Open(); var (_, id) = ListedLot(w); w.F.Db.Bidder = (Cid, "Cid", 1_500);
        await w.Bid(w.B, id, 2_000);
        w.F.Queue.BlockDrain = false;                                                                 // no snapshot writer: the unreachable test database fails that step
        await Assert.ThrowsAsync<IOException>(() => w.F.Service.RecoverPendingSavesAsync());
        await Assert.ThrowsAsync<IOException>(() => w.F.Service.RecoverPendingSavesAsync());

        Assert.Equal(w.F.Entry().Post!.OperationId, Assert.Single(w.F.Ops.Executed).OperationId);
        Assert.Equal(1, w.F.Queue.Count); Assert.Single(w.F.Mail.Mails);                              // one refund letter, however often it replays
    }

    [Fact]
    public async Task AFreshMapRecoveringTheSameQueueAppliesTheFrozenOperation()
    {
        PostOperation frozen; MemorySaveQueueState state;
        using (var w = Open().F)
        {
            var (a, ca, ann) = w.Enter(Ann, 11, "Ann");
            w.Templates.Items[Sword] = SwordTpl;
            ann.FindInven(0xFF)!.Items.Add(new Item { ItemSlot = 5, TemplateId = Sword, Count = 1, Template = SwordTpl, DlId = 101 });
            w.Service.AddNpc(new Npc { Id = Npc, Type = 10, Country = 1 });
            var packet = new PacketWriter(Msg.CS_AUCTIONREG_REQ);
            packet.WriteUInt16(Npc); packet.WriteUInt16(24); packet.WriteByte(0xFF); packet.WriteByte(5); packet.WriteInt64(10_000); packet.WriteInt64(1_000); packet.WriteUInt32(0);
            await w.Service.DispatchClientAsync(a, packet.ToArray());
            frozen = w.Entry().Post!; state = w.Queue.Inner.State;
        }
        var options = new MapServerOptions();
        options.Db.GameConnectionString = "Server=127.0.0.1,1;Database=4DevQuestTest_unreachable;User Id=fixture;Password=unused;Encrypt=False;Connect Timeout=1;ConnectRetryCount=0;Pooling=False";
        var db = new FakeAuctionStore(); var mail = new FakePostStore(); var ops = new FakeAuctionOperations(db, mail);
        var fresh = new MapService(options, new MapState(), new FakeWorldSink(), new GameDatabase(options.Db.GameConnectionString), new TemplateStore { Topology = MapTestHarness.OneServer() }, NullLogger<MapService>.Instance, NullLogger.Instance)
            { SaveQueueStore = new MemorySaveQueueStore(state), PostOperationStore = ops, AuctionStore = db };
        using var lease = fresh.OpenSaveQueue();
        await Assert.ThrowsAsync<IOException>(() => fresh.RecoverPendingSavesAsync());                // the snapshot step of the unreachable database

        var applied = Assert.Single(ops.Executed);
        Assert.Equal(frozen.OperationId, applied.OperationId); Assert.Equal(frozen.Auction!.LotItemId, applied.Auction!.LotItemId);
        Assert.Equal(frozen.Hash, applied.Hash);
    }

    // ================= all or nothing =================

    [Fact]
    public async Task AFailedLetterAbortsTheWholeBuyAndTheRecordRetriesItWhole()
    {
        var w = Open(); var (lot, id) = ListedLot(w);
        w.F.Ops.FailLetters = true;
        await w.Buy(w.B, id, 1);
        w.F.Queue.BlockDrain = false;
        await Assert.ThrowsAsync<IOException>(() => w.F.Service.RecoverPendingSavesAsync());
        Assert.Empty(w.F.Ops.Executed); Assert.Empty(w.F.Ops.Receipts); Assert.Equal(1, w.F.Queue.Count);   // no seller money without the buyer's item
        Assert.Empty(w.F.Mail.Mails);

        w.F.Ops.FailLetters = false;
        await Assert.ThrowsAsync<IOException>(() => w.F.Service.RecoverPendingSavesAsync());
        Assert.Single(w.F.Ops.Executed);
        Assert.Equal(2, w.F.Mail.Mails.Count);                                                        // the seller's money and the buyer's item, both
        Assert.True(lot.Ending);                                                                      // still not continued: the snapshot step has not succeeded
    }

    [Fact]
    public async Task BuyingAWholeLotMailsTheBuyerANewItemRow()
    {
        var w = Open(applyAtOnce: true); var (lot, id) = ListedLot(w);
        await w.Buy(w.B, id, 1); await w.Tick();

        var op = Assert.Single(w.F.Ops.Executed); var item = Assert.Single(op.Auction!.Letters, l => l.Item is not null).Item!.Value;
        Assert.NotEqual(5555, item.DlId); Assert.True(item.DlId > 1000000);                           // the lot's row is released by the operation, not moved
        Assert.Equal(0, World.Ack(w.Cb, Msg.CS_AUCTIONBUYDIRECT_ACK));
        Assert.Null(w.F.Service.AuctionForTest(id));
        Assert.Equal(1_000_000 - 10_000, w.Bob.MoneyTotal);
    }

    [Fact]
    public async Task APartialStackBuyMintsAnItemRowOfItsOwn()
    {
        var w = Open(applyAtOnce: true); var (lot, id) = ListedLot(w, 10, PotionTpl, 1_000, 100);
        await w.Buy(w.B, id, 3); await w.Tick();

        var op = Assert.Single(w.F.Ops.Executed);
        var bought = Assert.Single(op.Auction!.Letters, l => l.Item is not null).Item!.Value;
        Assert.Equal(3, bought.Count); Assert.NotEqual(lot.Item.DlId, bought.DlId); Assert.True(bought.DlId > 1000000);
        Assert.Equal(7, lot.Item.Count); Assert.False(lot.Ending);                                    // the rest stays and is free again
        Assert.Equal(1_000_000 - 300, w.Bob.MoneyTotal);
        Assert.Equal(3, w.F.Mail.Mails.Single(m => m.CharId == Bob).Items.Single().Count);
    }

    // ================= one operation per lot =================

    [Fact]
    public async Task ALotWithAnOperationInFlightRefusesEveryOtherOperation()
    {
        var w = Open(); var (lot, id) = ListedLot(w);                                                 // the drain is held: the first operation stays in flight
        await w.Bid(w.B, id, 2_000);
        Assert.True(lot.Ending); Assert.Equal(1, w.F.Queue.Count);

        var (c, cc, cid) = w.F.Enter(Cid, 13, "Cid");
        await w.Bid(c, id, 5_000); await w.Buy(c, id, 1); await w.Cancel(w.A, id);
        Assert.Equal(3, World.Ack(cc, Msg.CS_AUCTIONBID_ACK));                                        // ABR_AUCTIONNOTFOUND
        Assert.Equal(3, World.Ack(cc, Msg.CS_AUCTIONBUYDIRECT_ACK));
        Assert.Equal(8, World.Ack(w.Ca, Msg.CS_AUCTIONREGCANCEL_ACK));                               // AR_INVALIDAUCTION
        Assert.Equal(1, w.F.Queue.Count); Assert.Equal(1_000_000, cid.MoneyTotal);                    // nothing was taken or journaled
        w.F.Service.RunAuctionEnds(); Assert.Equal(1, w.F.Queue.Count);                               // nor does the end start
    }

    [Fact]
    public async Task TheLotIsFreeAgainWhenItsOperationContinues()
    {
        var w = Open(applyAtOnce: true); var (lot, id) = ListedLot(w);
        await w.Bid(w.B, id, 2_000); await w.Tick();

        Assert.False(lot.Ending); Assert.Equal((2_000L, 1, 12u), (lot.Bid, (int)lot.BidCount, lot.BidderUser));
        Assert.Equal(0, World.Ack(w.Cb, Msg.CS_AUCTIONBID_ACK));
        await w.Bid(w.B, id, 5_000); await w.Tick();
        Assert.Equal(8, World.Ack(w.Cb, Msg.CS_AUCTIONBID_ACK));                                      // ABR_DUPLICATE: its own bid is now known
    }

    // ================= cancel and end carry no character snapshot =================

    [Fact]
    public async Task CancelIsAVersionSixRecordWithoutASnapshotAndSendsTheLetters()
    {
        var w = Open(); var (lot, id) = ListedLot(w);
        w.F.Db.Bidder = (Bob, "Bob", 3_000);
        await w.Cancel(w.A, id);

        var entry = w.F.Entry();
        Assert.Equal(6, entry.Version); Assert.Null(entry.Character); Assert.Null(entry.Upserts);
        Assert.Equal((PostOperationKind.AuctionCancel, Ann), (entry.Post!.Kind, entry.Post.CharId));
        Assert.True(lot.Ending); Assert.False(w.Ca.Has(Msg.CS_AUCTIONREGCANCEL_ACK));

        w.F.Release();
        await w.F.Service.RecoverPendingSavesAsync(); await w.Tick();
        Assert.Equal(0, World.Ack(w.Ca, Msg.CS_AUCTIONREGCANCEL_ACK));
        Assert.Single(w.F.Mail.Mails.Single(m => m.CharId == Ann).Items);
        Assert.Equal(3u, w.F.Mail.Mails.Single(m => m.CharId == Bob).Silver);
        Assert.Null(w.F.Service.AuctionForTest(id));
    }

    [Fact]
    public async Task EndNeedsNoOnlineSellerAndRetriesWhenTheDatabaseClockIsNotThere()
    {
        var w = Open(applyAtOnce: true); var (lot, id) = ListedLot(w);
        w.F.Service.OnClientDisconnect(w.A);                                                          // the seller is gone
        w.F.Service.UnixNow = () => 90_000;
        w.F.Db.End = new AuctionEndResult(2, 0, 0, "", "", 0);
        w.F.Service.RunAuctionEnds(); await w.F.Service.RecoverPendingSavesAsync(); await w.Tick();
        Assert.False(lot.Ending); Assert.Equal(90_060, lot.RetryAt); Assert.Empty(w.F.Mail.Mails);   // refused by the proc: no letter, tried again later

        w.F.Service.UnixNow = () => 90_061;
        w.F.Db.End = new AuctionEndResult(0, Bob, Ann, "Bob", "Ann", 9_700);
        w.F.Service.RunAuctionEnds(); await w.F.Service.RecoverPendingSavesAsync(); await w.Tick();
        Assert.Null(w.F.Service.AuctionForTest(id));
        var paid = w.F.Mail.Mails.Single(m => m.CharId == Ann);
        Assert.Equal(9_700u, paid.Silver * 1000 + paid.Cooper);
        Assert.Single(w.F.Mail.Mails.Single(m => m.CharId == Bob).Items);
    }

    // ================= integrity checks (review of the first version) =================

    [Theory]
    [InlineData(80_000_000_000L, 1_000L, false)]   // 3% of the direct price does not fit the procs' INT tax (SQL error 8115)
    [InlineData(5_000L, -10L, false)]              // a negative start price is not a valid operation
    [InlineData(-5L, -10L, false)]
    [InlineData(9_000_000_000L, 8_000_000_000L, true)]   // a stack: units x start price is taxed on a buy
    public async Task RegisterRefusesPricesTheProcsCannotTax(long direct, long start, bool stack)
    {
        var w = Open(); w.Ann.EarnMoney(5_000_000_000L);
        if (stack) w.Give(5, PotionTpl, 10); else w.Give(5, SwordTpl);
        long money = w.Ann.MoneyTotal;
        await w.Reg(5, direct, start);

        Assert.Equal(4, World.Ack(w.Ca, Msg.CS_AUCTIONREG_ACK));                 // AR_INVALIDPRICE, nothing journaled, nobody kicked
        Assert.Equal(0, w.F.Queue.Count); Assert.False(w.Ca.Closed); Assert.True(w.Ann.DbLoaded);
        Assert.Equal(money, w.Ann.MoneyTotal); Assert.Single(w.Ann.FindInven(0xFF)!.Items);
    }

    [Fact]
    public async Task WithoutAnItemIdSeedCancelAndEndMintNothingAndJournalNothing()
    {
        var w = Open(); var (lot, id) = ListedLot(w);
        w.F.Service.ApplyItemIdSeed(0);                                          // the seed failed: ids would restart at 1
        await w.Cancel(w.A, id);
        Assert.Equal(1, World.Ack(w.Ca, Msg.CS_AUCTIONREGCANCEL_ACK));           // AR_FAIL
        w.F.Service.UnixNow = () => 90_000; w.F.Service.RunAuctionEnds();

        Assert.Equal(0, w.F.Queue.Count); Assert.False(lot.Ending);
    }

    private static MapService Recovered(MemorySaveQueueState state, FakeAuctionOperations ops, FakeAuctionStore db, FakePostStore mail, out IDisposable lease)
    {
        var options = new MapServerOptions();
        options.Db.GameConnectionString = "Server=127.0.0.1,1;Database=4DevQuestTest_unreachable;User Id=fixture;Password=unused;Encrypt=False;Connect Timeout=1;ConnectRetryCount=0;Pooling=False";
        var templates = new TemplateStore { Topology = MapTestHarness.OneServer() }; templates.Items[Potion] = PotionTpl; templates.Items[Sword] = SwordTpl;
        var fresh = new MapService(options, new MapState(), new FakeWorldSink(), new GameDatabase(options.Db.GameConnectionString), templates, NullLogger<MapService>.Instance, NullLogger.Instance)
            { SaveQueueStore = new MemorySaveQueueStore(state), PostOperationStore = ops, PostStore = mail, AuctionStore = db, SnapshotWriter = _ => Task.CompletedTask };
        lease = fresh.OpenSaveQueue()!;
        return fresh;
    }

    [Fact]
    public async Task ARecoveredBuyDoesNotShrinkTheLotSqlLoadedAfterwards()
    {
        var w = Open(); var (_, id) = ListedLot(w, 10, PotionTpl, 1_000, 100);
        await w.Buy(w.B, id, 3); w.F.Dispose();
        var db = new FakeAuctionStore(); var mail = new FakePostStore(); var ops = new FakeAuctionOperations(db, mail);
        var fresh = Recovered(w.F.Queue.Inner.State, ops, db, mail, out var lease);
        using (lease)
        {
            await fresh.RecoverPendingSavesAsync();                                  // SQL now holds 7 units; the continuation is queued for the next tick
            fresh.AddAuctionForTest(new Auction { Id = id, NpcId = Npc, Seller = Ann, SellerName = "Ann", Direct = 700, Start = 100, Bid = 100, End = 90_000, BidCount = 0,
                Item = new Item { DlId = 5555, TemplateId = Potion, Count = 7, Template = PotionTpl } });   // as LoadAuctionsAsync does
            await fresh.OnTimerAsync();

            var lot = fresh.AuctionForTest(id)!;
            Assert.Equal((7, 700L), ((int)lot.Item.Count, lot.Direct));
            Assert.Single(ops.Executed);
        }
    }

    [Fact]
    public async Task ARecoveredBidDoesNotCountTwiceOnTheLotSqlLoadedAfterwards()
    {
        var w = Open(); var (_, id) = ListedLot(w);
        await w.Bid(w.B, id, 2_000); w.F.Dispose();
        var db = new FakeAuctionStore(); var mail = new FakePostStore(); var ops = new FakeAuctionOperations(db, mail);
        var fresh = Recovered(w.F.Queue.Inner.State, ops, db, mail, out var lease);
        using (lease)
        {
            await fresh.RecoverPendingSavesAsync();
            fresh.AddAuctionForTest(new Auction { Id = id, NpcId = Npc, Seller = Ann, SellerName = "Ann", Direct = 10_000, Start = 1_000, Bid = 2_000, BidCount = 1, BidderUser = 12,
                End = 90_000, Item = new Item { DlId = 5555, TemplateId = Sword, Count = 1, Template = SwordTpl } });
            await fresh.OnTimerAsync();

            Assert.Equal((2_000L, 1), (fresh.AuctionForTest(id)!.Bid, (int)fresh.AuctionForTest(id)!.BidCount));
        }
    }

    [Fact]
    public async Task ALotGoneInSqlIsDroppedWhenItsEndIsRefusedAsGone()
    {
        var w = Open(applyAtOnce: true); var (lot, id) = ListedLot(w);
        w.F.Service.UnixNow = () => 90_000;
        w.F.Db.End = new AuctionEndResult(1, 0, 0, "", "", 0);                   // TAuctionEnd RETURN 1: no such lot
        w.F.Service.RunAuctionEnds(); await w.F.Service.RecoverPendingSavesAsync(); await w.Tick();

        Assert.Null(w.F.Service.AuctionForTest(id)); Assert.Equal(1, w.F.Db.EndCalls);
        w.F.Service.UnixNow = () => 99_999; w.F.Service.RunAuctionEnds(); await w.F.Service.RecoverPendingSavesAsync();
        Assert.Equal(1, w.F.Db.EndCalls);                                        // no endless retry, no further records
    }

    [Fact]
    public async Task AFailureAfterTheAppendKeepsTheLotBusyAndThePlayerBlocked()
    {
        var w = Open(); var (lot, id) = ListedLot(w);
        var page = new HotkeyPage { InvenKey = 7, Save = HotkeyPage.SaveInsert }; w.Bob.HotkeyPages.Add(page);
        w.F.Queue.BeforeAppend = () => w.Bob.HotkeyPages.Remove(page);           // the snapshot is already taken; the checkpoint step after the append throws
        await w.Bid(w.B, id, 2_000);                                              // the dispatcher logs the failure

        Assert.Equal(1, w.F.Queue.Count);                                        // the record is durable
        Assert.True(lot.Ending);                                                 // so the lot stays busy until its continuation
        Assert.False(w.Bob.DbLoaded);
    }

    // ================= second review =================

    [Fact]
    public async Task AReplayedContinuationCannotTouchALotANewerOperationHolds()
    {
        var w = Open(applyAtOnce: true); var (lot, id) = ListedLot(w);
        await w.Bid(w.B, id, 2_000); await w.Tick();
        var first = w.F.Ops.Executed.Single(); var result = w.F.Ops.Receipts[first.OperationId];
        Assert.Equal(1, (int)lot.BidCount);

        var (c, _, _) = w.F.Enter(Cid, 13, "Cid");
        w.F.Queue.BlockDrain = true;                                             // the newer operation stays in flight
        await w.Bid(c, id, 5_000);
        var newer = lot.BusyOp; Assert.NotNull(newer); Assert.NotEqual(first.OperationId, newer);

        w.F.Service.CompleteForTest(first, result);                              // a drain re-applied the old record and queued its continuation again

        Assert.Equal(1, (int)lot.BidCount); Assert.Equal(2_000L, lot.Bid);       // not counted twice
        Assert.Equal(newer, lot.BusyOp);                                         // and the newer operation still owns the lot
    }

    [Fact]
    public async Task ABidWhoseTaxOverflowsIsRefusedAndABuyAboveTheCapIsFailed()
    {
        var w = Open(); w.Bob.EarnMoney(200_000_000_000L);
        var (_, bidLot) = ListedLot(w, direct: 200_000_000_000L, start: 1_000);
        await w.Bid(w.B, bidLot, 80_000_000_000L);
        Assert.Equal(5, World.Ack(w.Cb, Msg.CS_AUCTIONBID_ACK));                 // ABR_LOWPRICE
        Assert.Equal(0, w.F.Queue.Count); Assert.False(w.F.Service.AuctionForTest(bidLot)!.Ending);

        w.F.Service.AddAuctionForTest(new Auction { Id = 701, NpcId = Npc, Seller = Ann, SellerName = "Ann", Direct = 9_000_000_000L, Start = 8_000_000_000L, Bid = 8_000_000_000L,
            End = 90_000, Item = new Item { DlId = 5556, TemplateId = Potion, Count = 10, Template = PotionTpl } });
        await w.Buy(w.B, 701, 10);                                               // 10 units x 8e9 start price: the tax does not fit
        Assert.Equal(1, World.Ack(w.Cb, Msg.CS_AUCTIONBUYDIRECT_ACK));           // ABR_FAIL
        Assert.Equal(0, w.F.Queue.Count);
    }

    [Theory]
    [InlineData(71_582_788_266L, true)]    // 3% is 2 147 483 647.98: truncates to the INT maximum
    [InlineData(71_582_788_267L, false)]   // 3% is 2 147 483 648.01
    public async Task TheTaxCapIsExactlyWhereTheIntOverflows(long direct, bool accepted)
    {
        var w = Open(); w.Ann.EarnMoney(5_000_000_000L); w.Give(5, SwordTpl);
        await w.Reg(5, direct, 1_000);

        if (accepted) Assert.Equal(1, w.F.Queue.Count); else { Assert.Equal(4, World.Ack(w.Ca, Msg.CS_AUCTIONREG_ACK)); Assert.Equal(0, w.F.Queue.Count); }
    }
}
