using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using TMap.Data;
using TMap.Protocol;
using TMap.Server.Map;
using Xunit;

namespace TMap.Server.Tests;

/// <summary>Issue #64: the cash shop's letters ride the durable operation path. An item that cannot be handed over travels as one
/// SendBack operation (letter and item together, version-6 record), a cash bonus item whose proc is not confirmed comes back by the
/// durable operator letter (never counted as success), and a present's notice is committed to the save queue before the buyer is
/// answered. The SQL side of SendBack is exercised by the QuestEngineCheck scenario; here the map's half is checked with a store that
/// applies the operation to the in-memory mailbox and keeps receipts like the real one.</summary>
public sealed class CashShopPersistenceTests
{
    private const ushort Wing = 400, BonusCard = 403;
    private const byte Bag = 0;
    private const long CabinetDlId = 7777;

    private sealed class Store : ICharacterSaveQueueStore
    {
        public readonly MemorySaveQueueStore Inner = new();
        public bool FailAppend, BlockDrain = true;
        public void Open(string identity) => Inner.Open(identity);
        public void AssertLease() { if (BlockDrain) throw new IOException("Hold background application"); Inner.AssertLease(); }
        public long Boundary => Inner.Boundary;
        public int Count => Inner.Count;
        public long Append(Guid id, string checksum, string payload)
        {
            if (FailAppend) throw new IOException("SQL queue unavailable");
            return Inner.Append(id, checksum, payload);
        }
        public IReadOnlyList<StoredCharacterSave> Read(long boundary) => Inner.Read(boundary);
        public void Acknowledge(long sequence) => Inner.Acknowledge(sequence);
        public void Dispose() => Inner.Dispose();
    }

    /// <summary>All-or-nothing like the SQL transaction: a failed attachment leaves no receipt and no letter.</summary>
    private sealed class Operations(FakePostStore mail) : IPostOperationStore
    {
        public readonly Dictionary<Guid, PostOperationResult> Receipts = new();
        public readonly List<PostOperation> Executed = new();
        public bool FailAttachment;
        public Task VerifyPostOperationSchemaAsync() => Task.CompletedTask;
        public async Task<PostOperationResult> ApplyPostOperationAsync(PostOperation op)
        {
            op.Validate();
            if (Receipts.TryGetValue(op.OperationId, out var done)) return done;
            if (FailAttachment) throw new IOException("attachment rejected, transaction rolled back");
            var m = op.Mail!;
            var (_, id, _) = await mail.SavePostAsync(m.SendId, m.RecvId, m.Target, m.Sender, m.Title, m.Message, 0, m.Type, m.Gold, m.Silver, m.Cooper, m.Time);
            await mail.SavePostItemAsync(m.RecvId, op.Attachment!.Value with { StorageId = id });
            Executed.Add(op);
            return Receipts[op.OperationId] = new(0, id, 0, "", "", "");
        }
    }

    private static MapServerOptions Options()
    {
        var options = new MapServerOptions();
        options.Db.GameConnectionString = "Server=127.0.0.1,1;Database=4DevQuestTest_unreachable;User Id=fixture;Password=unused;Encrypt=False;Connect Timeout=1;ConnectRetryCount=0;Pooling=False";
        return options;
    }

    private sealed class Fixture : IDisposable
    {
        public readonly Store Queue = new();
        public readonly Operations Ops;
        public readonly FakePostStore Mail = new();
        public readonly FakeCashStore Cash = new();
        public readonly FakeClientChannel Client = new();
        public readonly MapService Service;
        public readonly ClientSession Alice;
        public readonly Character Ch;
        public readonly TemplateStore Templates = new();
        private readonly IDisposable _lease;

        public Fixture(byte bagSlots = 16)
        {
            var options = Options();
            Templates.Items[Wing] = new(Wing, 0, new[] { 1f, 0f, 0f, 0f }, Type: 1, Kind: 1, IsSell: 4);
            Templates.Items[BonusCard] = new(BonusCard, 0, new[] { 1f, 0f, 0f, 0f }, Type: 7, Kind: 86, UseValue: 300);
            Ops = new(Mail);
            var state = new MapState();
            Service = new(options, state, new FakeWorldSink(), new GameDatabase(options.Db.GameConnectionString), Templates, NullLogger<MapService>.Instance)
                { SaveQueueStore = Queue, PostOperationStore = Ops, PostStore = Mail, CashStore = Cash, UnixNow = () => 1_000_000 };
            _lease = Service.OpenSaveQueue()!;
            Service.ApplyItemIdSeed(1000000);
            Ch = new Character { CharId = 1, Name = "Alice", DbLoaded = true, Hp = 100, MaxHp = 100, Country = 1, AidCountry = 3, Level = 20 };
            Ch.Invens.Add(new Inven { InvenId = Bag, SlotCount = bagSlots });
            Alice = new ClientSession(Client) { CharId = 1, UserId = 1, Key = 1, Channel = 1, IsMain = true, State = EnterState.InGame, Char = Ch };
            state.Register(Alice);
            Mail.Chars["Alice"] = 1; Mail.Chars["Bob"] = 2;
        }

        public Task Dispatch(PacketWriter w) => Service.DispatchClientAsync(Alice, w.ToArray());
        public Task Tick() => Service.OnTimerAsync();
        public IEnumerable<SaveQueueEntry> Entries() => Queue.Inner.State.Rows.Values.Select(r => JsonSerializer.Deserialize<SaveQueueEntry>(r.Payload, SqlSaveQueue.Json)!);
        public SaveQueueEntry Entry() => JsonSerializer.Deserialize<SaveQueueEntry>(Assert.Single(Queue.Inner.State.Rows.Values).Payload, SqlSaveQueue.Json)!;
        public void Dispose() => _lease.Dispose();

        /// <summary>A take-out that the bag cannot receive: the proc answers, but the slot was taken meanwhile and the one-slot bag is full.</summary>
        public Task TakeOutIntoAFullBag()
        {
            Cash.Get = (0, new FullItemRow(0, Bag, 0, Wing, 0, 1, 0, 0, 0, 0, 0, 0, new byte[6], new ushort[6], new uint[6], 0, 0, CabinetDlId));
            Cash.OnGet = () => Ch.FindInven(Bag)!.Items.Add(new Item { DlId = 55, ItemSlot = 0, TemplateId = Wing, Template = Templates.Items[Wing], Count = 1 });
            return Dispatch(new PacketWriter(Msg.CS_CASHITEMGET_REQ).WriteUInt32(31).WriteByte(Bag).WriteByte(0));
        }
    }

    // ================= an item that cannot be handed over =================

    [Fact]
    public async Task AnItemThatFindsNoRoomTravelsAsOneSendBackOperationNotTwoWrites()
    {
        using var f = new Fixture(bagSlots: 1);
        await f.TakeOutIntoAFullBag();

        var entry = f.Entry();
        Assert.Equal(6, entry.Version);                                                    // no character snapshot
        var op = entry.Post!;
        Assert.Equal(PostOperationKind.SendBack, op.Kind);
        Assert.Equal((1u, "Alice", (byte)1), (op.Mail!.RecvId, op.Mail.Target, op.Mail.Type));
        Assert.Equal((CabinetDlId, Wing, 2), (op.Attachment!.Value.DlId, op.Attachment.Value.TemplateId, (int)op.Attachment.Value.StorageType));
        Assert.Empty(f.Mail.Mails);                                                        // nothing written inline: no header without its item
        Assert.Empty(f.Ops.Executed);
        Assert.Equal(0, new PacketReader(f.Client.Last(Msg.CS_CASHITEMGET_ACK)!).ReadByte());
    }

    [Fact]
    public async Task TheSendBackLetterAndItsItemAreStoredTogetherAndTheReceiverIsTold()
    {
        using var f = new Fixture(bagSlots: 1);
        f.Queue.BlockDrain = false; f.Service.SnapshotWriter = _ => Task.CompletedTask;
        await f.TakeOutIntoAFullBag();
        await f.Tick();

        var mail = Assert.Single(f.Mail.Mails);
        Assert.Equal(CabinetDlId, Assert.Single(mail.Items).DlId);
        Assert.True(f.Client.Has(Msg.CS_POSTRECV_ACK));
        Assert.Equal(0, f.Queue.Count);
    }

    [Fact]
    public async Task AFailedAttachmentLeavesNoHeaderAndTheRecordRetriesWhole()
    {
        using var f = new Fixture(bagSlots: 1); f.Ops.FailAttachment = true;
        await f.TakeOutIntoAFullBag();
        f.Queue.BlockDrain = false;
        await Assert.ThrowsAsync<IOException>(() => f.Service.RecoverPendingSavesAsync());
        Assert.Empty(f.Mail.Mails); Assert.Empty(f.Ops.Receipts); Assert.Equal(1, f.Queue.Count);

        f.Ops.FailAttachment = false; f.Service.SnapshotWriter = _ => Task.CompletedTask;
        await f.Service.RecoverPendingSavesAsync();
        Assert.Equal(CabinetDlId, Assert.Single(Assert.Single(f.Mail.Mails).Items).DlId);
    }

    [Fact]
    public async Task ReplayingTheRecordRunsTheOperationOnce()
    {
        using var f = new Fixture(bagSlots: 1);
        await f.TakeOutIntoAFullBag();
        f.Queue.BlockDrain = false;
        // The snapshot step fails after the operation: the record stays queued and replays.
        f.Service.SnapshotWriter = _ => throw new IOException("snapshot step failed after the operation");
        await Assert.ThrowsAsync<IOException>(() => f.Service.RecoverPendingSavesAsync());
        f.Service.SnapshotWriter = _ => Task.CompletedTask;
        await f.Service.RecoverPendingSavesAsync();
        await f.Service.RecoverPendingSavesAsync();

        Assert.Single(f.Ops.Executed); Assert.Single(f.Mail.Mails);
    }

    [Fact]
    public async Task AFreshMapRecoveringTheQueueAppliesTheFrozenSendBack()
    {
        PostOperation frozen; MemorySaveQueueState state;
        using (var f = new Fixture(bagSlots: 1)) { await f.TakeOutIntoAFullBag(); frozen = f.Entry().Post!; state = f.Queue.Inner.State; }

        var options = Options();
        var ops = new Operations(new FakePostStore());
        var fresh = new MapService(options, new MapState(), new FakeWorldSink(), new GameDatabase(options.Db.GameConnectionString), new TemplateStore(), NullLogger<MapService>.Instance)
            { SaveQueueStore = new MemorySaveQueueStore(state), PostOperationStore = ops, SnapshotWriter = _ => Task.CompletedTask };
        using var lease = fresh.OpenSaveQueue();
        await fresh.RecoverPendingSavesAsync();

        var applied = Assert.Single(ops.Executed);
        Assert.Equal((frozen.OperationId, frozen.Attachment!.Value.DlId), (applied.OperationId, applied.Attachment!.Value.DlId));
    }

    [Fact]
    public async Task AnAppendFailureLeavesTheItemsRowAndAnswersTheTakeOut()
    {
        using var f = new Fixture(bagSlots: 1); f.Queue.FailAppend = true;
        await f.TakeOutIntoAFullBag();

        Assert.Empty(f.Queue.Inner.State.Rows); Assert.Empty(f.Mail.Mails);                // never the two-write fallback
        Assert.Equal(0, new PacketReader(f.Client.Last(Msg.CS_CASHITEMGET_ACK)!).ReadByte());
    }

    [Fact]
    public void ASendBackWithoutItsItemIsRejected()
    {
        var mail = new PostMail(0, 1, "Alice", "Operator", "t", "b", 1, 0, 0, 0, 1_000_000);
        var op = new PostOperation(Guid.NewGuid(), PostOperationKind.SendBack, 1, 0, "Alice", 0, mail, null).Seal();
        Assert.Throws<InvalidDataException>(op.Validate);
        Assert.False(op.IsAuction); Assert.True(op.NeedsNoSnapshot);
    }

    // ================= a cash bonus item =================

    private static byte[] UseBonusCard() => MapTestHarness.ItemUseReq(BonusCard, Bag, 4);

    private static void GiveCard(Fixture f, bool drain = true)
    {
        if (drain) { f.Queue.BlockDrain = false; f.Service.SnapshotWriter = _ => Task.CompletedTask; }
        f.Ch.FindInven(Bag)!.Items.Add(new Item { DlId = 66, ItemSlot = 4, TemplateId = BonusCard, Template = f.Templates.Items[BonusCard], Count = 1 });
    }

    private static OperatorPostIntent OnlyIntent(Fixture f)
        => Assert.Single(f.Entries().Select(e => e.OperatorPosts).Where(p => p is not null).Single()!);

    [Fact]
    public async Task ACashCallThatFailedWithoutAnswerIsNotSuccessAndTheItemComesBackByLetter()
    {
        using var f = new Fixture(); GiveCard(f);
        f.Cash.GainHandler = () => throw new IOException("connection lost");               // the lane swallows it: the call has no answer
        await f.Service.DispatchClientAsync(f.Alice, UseBonusCard());

        var intent = OnlyIntent(f);
        Assert.Equal((1u, (ushort)BonusCard, (byte)1), (intent.CharId, intent.Items.Single().TemplateId, intent.Items.Single().Count));
    }

    [Fact]
    public async Task AStuckSaveQueueNeverRunsTheProcAndTheItemIsNotLost()
    {
        using var f = new Fixture(); GiveCard(f, drain: false);                           // the lane cannot drain: the proc never runs
        await f.Service.DispatchClientAsync(f.Alice, UseBonusCard());

        Assert.DoesNotContain(f.Cash.Log, l => l.StartsWith("bonus "));
        Assert.Equal(BonusCard, OnlyIntent(f).Items.Single().TemplateId);
    }

    [Fact]
    public async Task AFailedProcAnswerReturnsTheItemAndAConfirmedOneDoesNot()
    {
        using var f = new Fixture(); GiveCard(f); f.Cash.Gain = null;
        await f.Service.DispatchClientAsync(f.Alice, UseBonusCard());
        Assert.Equal(BonusCard, OnlyIntent(f).Items.Single().TemplateId);

        using var g = new Fixture(); GiveCard(g); g.Cash.Gain = 0;
        await g.Service.DispatchClientAsync(g.Alice, UseBonusCard());
        Assert.DoesNotContain(g.Entries(), e => e.OperatorPosts is not null);
        Assert.Contains("bonus 255 255 300", g.Cash.Log);
    }

    // ================= a present =================

    [Fact]
    public async Task APresentsLetterIsQueuedDurablyBeforeTheBuyerIsAnswered()
    {
        using var f = new Fixture(); f.Cash.Buy = new CashBuyResult(0, 900, 50, 0, 2, "Wing");
        await f.Dispatch(new PacketWriter(Msg.CS_CASHITEMPRESENT_REQ).WriteString("Bob").WriteUInt16(10));

        var intent = OnlyIntent(f);
        Assert.Equal((2u, "Bob", (byte)0), (intent.CharId, intent.Receiver, intent.Type));
        Assert.Empty(intent.Items); Assert.Empty(f.Mail.Mails);                             // not the fire-and-forget write
        Assert.Equal(0, new PacketReader(f.Client.Last(Msg.CS_CASHITEMBUY_ACK)!).ReadByte());
    }

    [Fact]
    public async Task APresentStillAnswersSuccessWhenItsLetterCannotBeQueued()
    {
        using var f = new Fixture(); f.Cash.Buy = new CashBuyResult(0, 900, 50, 0, 2, "Wing"); f.Queue.FailAppend = true;
        await f.Dispatch(new PacketWriter(Msg.CS_CASHITEMPRESENT_REQ).WriteString("Bob").WriteUInt16(10));

        var r = new PacketReader(f.Client.Last(Msg.CS_CASHITEMBUY_ACK)!);
        Assert.Equal((0, 900u), (r.ReadByte(), r.ReadUInt32()));                            // the present is in the cabinet already
    }
}
