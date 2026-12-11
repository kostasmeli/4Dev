using System.Text.Json;
using Microsoft.Extensions.Logging;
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
        public bool FailAppend, BlockDrain = true, AppendThenFail;                        // AppendThenFail: the commit happens, the answer is lost
        public void Open(string identity) => Inner.Open(identity);
        public void AssertLease() { if (BlockDrain) throw new IOException("Hold background application"); Inner.AssertLease(); }
        public long Boundary => Inner.Boundary;
        public int Count => Inner.Count;
        public bool IsFencedByOther(uint charId) => Inner.IsFencedByOther(charId);
        public long Append(Guid id, string checksum, string payload, IReadOnlyCollection<uint> chars)
        {
            if (FailAppend) throw new IOException("SQL queue unavailable");
            long sequence = Inner.Append(id, checksum, payload, chars);
            if (AppendThenFail) { AppendThenFail = false; throw new IOException("SQL answer lost after commit"); }
            return sequence;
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
        public readonly HashSet<long> OwnedElsewhere = new();
        public int BonusResult;                                                            // what TGainCashBonus returns
        public readonly List<(uint CharId, uint Bonus)> Credits = new();
        public Task VerifyPostOperationSchemaAsync() => Task.CompletedTask;
        public async Task<PostOperationResult> ApplyPostOperationAsync(PostOperation op)
        {
            op.Validate();
            if (Receipts.TryGetValue(op.OperationId, out var done)) return done with { Replayed = true };
            if (FailAttachment) throw new IOException("attachment rejected, transaction rolled back");
            if (op.Kind == PostOperationKind.SendBack && OwnedElsewhere.Contains(op.Attachment!.Value.DlId))
            {
                Executed.Add(op);
                return Receipts[op.OperationId] = new(PostOperation.ItemOwnedElsewhere, 0, 0, "", "", "");
            }
            if (op.Kind == PostOperationKind.CashBonus)
            {
                if (BonusResult == 0) Credits.Add((op.CharId, op.Bonus));
                Executed.Add(op);
                return Receipts[op.OperationId] = new(BonusResult, 0, 0, "", "", "");
            }
            var m = op.Mail!;
            var (_, id, _) = await mail.SavePostAsync(m.SendId, m.RecvId, m.Target, m.Sender, m.Title, m.Message, 0, m.Type, m.Gold, m.Silver, m.Cooper, m.Time);
            await mail.SavePostItemAsync(m.RecvId, op.Attachment!.Value with { StorageId = id });
            Executed.Add(op);
            return Receipts[op.OperationId] = new(0, id, 0, "", "", "");
        }
    }

    private sealed class ListLogger : ILogger<MapService>
    {
        public readonly List<(LogLevel Level, string Text)> Lines = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Lines.Add((logLevel, formatter(state, exception)));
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

        public readonly ListLogger Log = new();

        public Fixture(byte bagSlots = 16)
        {
            var options = Options();
            Templates.Items[Wing] = new(Wing, 0, new[] { 1f, 0f, 0f, 0f }, Type: 1, Kind: 1, IsSell: 4);
            Templates.SvrMsgs[6] = "Operator"; Templates.SvrMsgs[9] = "Present from %s"; Templates.SvrMsgs[10] = "%s sent you %s.";
            Templates.Items[BonusCard] = new(BonusCard, 0, new[] { 1f, 0f, 0f, 0f }, Type: 7, Kind: 86, UseValue: 300);
            Ops = new(Mail);
            var state = new MapState();
            Service = new(options, state, new FakeWorldSink(), new GameDatabase(options.Db.GameConnectionString), Templates, Log, NullLogger.Instance)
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
        var fresh = new MapService(options, new MapState(), new FakeWorldSink(), new GameDatabase(options.Db.GameConnectionString), new TemplateStore(), NullLogger<MapService>.Instance, NullLogger.Instance)
            { SaveQueueStore = new MemorySaveQueueStore(state), PostOperationStore = ops, SnapshotWriter = _ => Task.CompletedTask };
        using var lease = fresh.OpenSaveQueue();
        await fresh.RecoverPendingSavesAsync();

        var applied = Assert.Single(ops.Executed);
        Assert.Equal((frozen.OperationId, frozen.Attachment!.Value.DlId), (applied.OperationId, applied.Attachment!.Value.DlId));
    }

    [Fact]
    public async Task AnAppendFailureKeepsTheOperationAndNoSaveCanRewriteTheBagWithoutIt()
    {
        using var f = new Fixture(bagSlots: 1); f.Queue.FailAppend = true;
        await f.TakeOutIntoAFullBag();

        Assert.Empty(f.Queue.Inner.State.Rows); Assert.Empty(f.Mail.Mails);                // never the two-write fallback
        Assert.Equal(0, new PacketReader(f.Client.Last(Msg.CS_CASHITEMGET_ACK)!).ReadByte());
        Assert.Equal(0, f.Queue.Count);

        // Still failing: the full inventory rewrite (which would delete the item's row, it is not in memory) cannot be appended either.
        Assert.Throws<IOException>(() => f.Service.OnClientDisconnect(f.Alice));
        Assert.Empty(f.Queue.Inner.State.Rows);

        // The queue is back: the kept operation is appended BEFORE the snapshot that would have removed the row.
        f.Queue.FailAppend = false;
        f.Service.OnClientDisconnect(f.Alice);
        var rows = f.Entries().ToList();
        int back = rows.FindIndex(e => e.Post is { Kind: PostOperationKind.SendBack });
        int snapshot = rows.FindIndex(e => e.Character is not null);
        Assert.True(back >= 0 && snapshot > back, $"operation at {back}, snapshot at {snapshot}");
        Assert.Equal(CabinetDlId, rows[back].Post!.Attachment!.Value.DlId);
    }

    [Fact]
    public async Task AKeptOperationIsAppendedByThePeriodicTickWithoutAnySave()
    {
        using var f = new Fixture(bagSlots: 1); f.Queue.FailAppend = true;
        await f.TakeOutIntoAFullBag();
        f.Queue.FailAppend = false;
        f.Service.RunPeriodicSaves(1);
        Assert.Contains(f.Entries(), e => e.Post is { Kind: PostOperationKind.SendBack });
    }

    [Fact]
    public async Task TheSlotsInMemoryItemIsUntouchedAndOnlyTheCabinetRowIsMoved()
    {
        using var f = new Fixture(bagSlots: 1);
        await f.TakeOutIntoAFullBag();
        var held = Assert.Single(f.Ch.FindInven(Bag)!.Items);
        Assert.Equal(55, held.DlId);                                                       // the item the player holds keeps its row
        Assert.NotEqual(held.DlId, f.Entry().Post!.Attachment!.Value.DlId);                // the letter moves the cabinet row by its own id
    }

    [Fact]
    public async Task AnItemIdOwnedElsewhereIsARecordedRefusalNotAStuckQueue()
    {
        using var f = new Fixture(bagSlots: 1); f.Ops.OwnedElsewhere.Add(CabinetDlId);
        f.Queue.BlockDrain = false; f.Service.SnapshotWriter = _ => Task.CompletedTask;
        await f.TakeOutIntoAFullBag();
        await f.Tick();

        Assert.Equal(0, f.Queue.Count);                                                    // the head is acknowledged, later saves are not held
        Assert.Empty(f.Mail.Mails); Assert.False(f.Client.Has(Msg.CS_POSTRECV_ACK));
        Assert.Equal(PostOperation.ItemOwnedElsewhere, Assert.Single(f.Ops.Receipts.Values).Result);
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

    private static ItemUseResult UseResult(Fixture f) => (ItemUseResult)new PacketReader(f.Client.Last(Msg.CS_ITEMUSE_ACK)!).ReadByte();

    [Fact]
    public async Task ACashBonusIsOneRecordWithTheSnapshotThatRemovesTheCard()
    {
        using var f = new Fixture(); GiveCard(f, drain: false);
        await f.Service.DispatchClientAsync(f.Alice, UseBonusCard());

        var entry = f.Entry();
        Assert.Equal(5, entry.Version);                                                    // snapshot + the card's removal + the operation, ONE record
        Assert.Equal((PostOperationKind.CashBonus, 300u, 1u), (entry.Post!.Kind, entry.Post.Bonus, entry.Post.CharId));
        Assert.Contains(66L, entry.Deletes!); Assert.DoesNotContain(entry.Character!.Items!, i => i.DlId == 66);
        Assert.Equal(ItemUseResult.Success, UseResult(f));                                 // answered only once durable
        Assert.Empty(f.Ops.Credits);

        f.Queue.BlockDrain = false; f.Service.SnapshotWriter = _ => Task.CompletedTask;
        await f.Service.RecoverPendingSavesAsync();
        Assert.Equal([(1u, 300u)], f.Ops.Credits); Assert.Empty(f.Mail.Mails);
    }

    [Fact]
    public async Task AQuarantinedBonusKeepsTheCardInSqlAndIsNeverCreditedLater()
    {
        using var f = new Fixture(); GiveCard(f, drain: false); f.Queue.FailAppend = true;
        await f.Service.DispatchClientAsync(f.Alice, UseBonusCard());
        Assert.False(f.Ch.DbLoaded); Assert.True(f.Client.Closed);
        Assert.False(f.Client.Has(Msg.CS_ITEMUSE_ACK)); Assert.False(f.Client.Has(Msg.CS_DELITEM_ACK)); Assert.False(f.Client.Has(Msg.CS_UPDATEITEM_ACK));

        f.Queue.FailAppend = false; f.Queue.BlockDrain = false; f.Service.SnapshotWriter = _ => Task.CompletedTask;
        f.Service.RunPeriodicSaves(1_000_000); f.Service.OnClientDisconnect(f.Alice);
        await f.Service.RecoverPendingSavesAsync();
        Assert.Empty(f.Queue.Inner.State.Rows); Assert.Empty(f.Ops.Credits);                // nothing credited, and no snapshot deleted the card
    }

    [Fact]
    public async Task ACrashAfterTheAppendLosesNeitherTheCreditNorTheCardsRemoval()
    {
        MemorySaveQueueState state;
        using (var f = new Fixture()) { GiveCard(f, drain: false); await f.Service.DispatchClientAsync(f.Alice, UseBonusCard()); state = f.Queue.Inner.State; }

        var options = Options();
        var ops = new Operations(new FakePostStore());
        SaveQueueEntry? written = null;
        var fresh = new MapService(options, new MapState(), new FakeWorldSink(), new GameDatabase(options.Db.GameConnectionString), new TemplateStore(), NullLogger<MapService>.Instance, NullLogger.Instance)
            { SaveQueueStore = new MemorySaveQueueStore(state), PostOperationStore = ops, SnapshotWriter = e => { written = e; return Task.CompletedTask; } };
        using var lease = fresh.OpenSaveQueue();
        await fresh.RecoverPendingSavesAsync();

        Assert.Equal([(1u, 300u)], ops.Credits);
        Assert.Contains(66L, written!.Deletes!);                                           // the card's removal is applied in the same record
    }

    [Fact]
    public async Task AReplayedBonusRecordIsCreditedOnce()
    {
        using var f = new Fixture(); GiveCard(f, drain: false);
        await f.Service.DispatchClientAsync(f.Alice, UseBonusCard());
        f.Queue.BlockDrain = false;
        f.Service.SnapshotWriter = _ => throw new IOException("snapshot step failed after the operation");   // applied, NOT acknowledged
        await Assert.ThrowsAsync<IOException>(() => f.Service.RecoverPendingSavesAsync());
        Assert.Equal([(1u, 300u)], f.Ops.Credits); Assert.Equal(1, f.Queue.Count);

        f.Service.SnapshotWriter = _ => Task.CompletedTask;
        await f.Service.RecoverPendingSavesAsync();
        Assert.Equal([(1u, 300u)], f.Ops.Credits); Assert.Single(f.Ops.Executed);           // the receipt answered the second application
    }

    [Fact]
    public async Task ARefusedBonusIsAReceiptWithoutALetter()
    {
        using var f = new Fixture(); GiveCard(f); f.Ops.BonusResult = 1;
        await f.Service.DispatchClientAsync(f.Alice, UseBonusCard());
        await f.Tick();

        Assert.Empty(f.Ops.Credits); Assert.Empty(f.Mail.Mails); Assert.False(f.Client.Has(Msg.CS_POSTRECV_ACK));
        Assert.Equal(1, Assert.Single(f.Ops.Receipts.Values).Result);
        Assert.Contains(f.Log.Lines, l => l.Level == LogLevel.Error && l.Text.Contains("refused"));
    }

    [Fact]
    public async Task ABonusThatCannotBeJournaledIsRefusedBeforeTheCardIsUsedUp()
    {
        using var f = new Fixture(); GiveCard(f, drain: false); f.Ch.DbLoaded = false;
        await f.Service.DispatchClientAsync(f.Alice, UseBonusCard());

        Assert.Equal(ItemUseResult.Full, UseResult(f));
        Assert.Equal(1, f.Ch.FindInven(Bag)!.FindItem(4)!.Count);                           // still there, nothing journaled
        Assert.Empty(f.Queue.Inner.State.Rows);
    }

    [Fact]
    public async Task AStackedCardUsesUpOneAndTheSnapshotCarriesTheReducedCount()
    {
        using var f = new Fixture(); GiveCard(f, drain: false);
        f.Ch.FindInven(Bag)!.FindItem(4)!.Count = 3;
        await f.Service.DispatchClientAsync(f.Alice, UseBonusCard());

        var entry = f.Entry();
        Assert.Equal((byte)2, Assert.Single(entry.Character!.Items!, i => i.DlId == 66).Count);
        Assert.DoesNotContain(66L, entry.Deletes!);
        Assert.True(f.Client.Has(Msg.CS_UPDATEITEM_ACK)); Assert.False(f.Client.Has(Msg.CS_DELITEM_ACK));
        f.Queue.BlockDrain = false; f.Service.SnapshotWriter = _ => Task.CompletedTask;
        await f.Service.RecoverPendingSavesAsync();
        Assert.Equal([(1u, 300u)], f.Ops.Credits);
    }

    [Fact]
    public async Task ANonConsumableCashCardIsStillUsedUpSoItCannotCreditAgain()
    {
        using var f = new Fixture(); GiveCard(f, drain: false);
        f.Templates.Items[BonusCard] = f.Templates.Items[BonusCard] with { Consumable = 0 };   // C++: the proc deletes the row whatever m_bConsumable says
        f.Ch.FindInven(Bag)!.FindItem(4)!.Template = f.Templates.Items[BonusCard];
        await f.Service.DispatchClientAsync(f.Alice, UseBonusCard());

        Assert.Null(f.Ch.FindInven(Bag)!.FindItem(4));
        Assert.Contains(66L, f.Entry().Deletes!);
        f.Queue.BlockDrain = false; f.Service.SnapshotWriter = _ => Task.CompletedTask;
        await f.Service.RecoverPendingSavesAsync();
        Assert.Equal([(1u, 300u)], f.Ops.Credits);
    }

    // ================= kept operations: login, shutdown, once =================

    private static Task Enter(Fixture f)
    {
        var s = new ClientSession(new FakeClientChannel()) { CharId = 1, UserId = 1, Key = 2, Channel = 1, IsMain = true, State = EnterState.Entering };
        var method = typeof(MapService).GetMethod("EnsureCharAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        return (Task)method.Invoke(f.Service, [s])!;
    }

    [Fact]
    public async Task ALoginJournalsAKeptOperationBeforeRecoveryAndTheLoad()
    {
        using var f = new Fixture(bagSlots: 1); f.Queue.FailAppend = true;
        await f.TakeOutIntoAFullBag();                                                     // kept: the queue is down
        var denied = await Assert.ThrowsAsync<IOException>(() => Enter(f));                 // denied at the hook: not the recovery, not the load
        Assert.Equal("SQL queue unavailable", denied.Message);
        Assert.Empty(f.Queue.Inner.State.Rows);

        f.Queue.FailAppend = false;                                                        // the drain stays blocked: recovery is the next step
        var recovery = await Assert.ThrowsAsync<IOException>(() => Enter(f));
        Assert.StartsWith("Character save recovery is incomplete", recovery.Message);                    // recovery was reached, and the load (SqlException) was not
        Assert.Contains(f.Entries(), e => e.Post is { Kind: PostOperationKind.SendBack });  // the record was journaled before it
    }

    [Fact]
    public async Task ShutdownAppendsKeptOperationsAndLogsWhatCannotBeJournaled()
    {
        using var f = new Fixture(bagSlots: 1); f.Queue.FailAppend = true;
        await f.TakeOutIntoAFullBag();
        f.Queue.BlockDrain = false; f.Service.SnapshotWriter = _ => Task.CompletedTask;

        await f.Service.SaveAllCharDataAsync();                                            // does not stop at the first failure
        var critical = Assert.Single(f.Log.Lines, l => l.Level == LogLevel.Critical);
        Assert.Contains("SendBack", critical.Text); Assert.Contains(CabinetDlId.ToString(), critical.Text);   // the serialized operation, for re-journaling

        f.Queue.FailAppend = false;
        await f.Service.SaveAllCharDataAsync();
        Assert.Equal(CabinetDlId, Assert.Single(Assert.Single(f.Mail.Mails).Items).DlId);        // the kept operation was appended and applied
    }

    [Fact]
    public async Task AnOperationAppendedTwiceAfterAnAmbiguousAppendTellsTheReceiverOnce()
    {
        using var f = new Fixture(bagSlots: 1); f.Queue.AppendThenFail = true;
        await f.TakeOutIntoAFullBag();                                                     // committed, but the answer was lost: kept
        f.Service.RunPeriodicSaves(1_000_000);                                             // appended again: two records, one operation id
        Assert.Equal(2, f.Queue.Inner.State.Rows.Count);

        f.Queue.BlockDrain = false; f.Service.SnapshotWriter = _ => Task.CompletedTask;
        await f.Service.RecoverPendingSavesAsync(); await f.Tick();
        Assert.Single(f.Ops.Executed); Assert.Single(f.Mail.Mails);
        Assert.Single(f.Client.WithId(Msg.CS_POSTRECV_ACK));
    }

    private static OperatorPostIntent OnlyIntent(Fixture f)
        => Assert.Single(f.Entries().Select(e => e.OperatorPosts).Single(p => p is not null)!);

    // ================= a present =================

    [Fact]
    public async Task APresentsLetterIsQueuedDurablyBeforeTheBuyerIsAnswered()
    {
        using var f = new Fixture(); f.Cash.Buy = new CashBuyResult(0, 900, 50, 0, 2, "Wing");
        await f.Dispatch(new PacketWriter(Msg.CS_CASHITEMPRESENT_REQ).WriteString("Bob").WriteUInt16(10));

        var intent = OnlyIntent(f);
        Assert.Equal((2u, "Bob", (byte)0), (intent.CharId, intent.Receiver, intent.Type));
        Assert.Equal(MapService.NetString("Present from Alice"), intent.Title);              // BuildNetString(NAME_NULL, title), as the C++
        Assert.Equal(MapService.NetString("Alice sent you Wing."), intent.Message);
        Assert.Equal("Operator", intent.SenderName);                                       // SvrMsg(NAME_OPERATOR)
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

    [Fact]
    public async Task AfterACrashBothCopiesOfAnAmbiguousRecordTellTheReceiverOnce()
    {
        MemorySaveQueueState state;
        using (var f = new Fixture(bagSlots: 1))
        {
            f.Queue.AppendThenFail = true;
            await f.TakeOutIntoAFullBag();                                                 // committed, answer lost: kept
            f.Service.RunPeriodicSaves(1_000_000);                                         // appended again: two records, one operation id
            Assert.Equal(2, f.Queue.Inner.State.Rows.Count); state = f.Queue.Inner.State;
        }                                                                                  // crash: the in-memory bookkeeping is gone

        var options = Options(); var mapState = new MapState(); var client = new FakeClientChannel();
        var ops = new Operations(new FakePostStore());
        var fresh = new MapService(options, mapState, new FakeWorldSink(), new GameDatabase(options.Db.GameConnectionString), new TemplateStore(), NullLogger<MapService>.Instance, NullLogger.Instance)
            { SaveQueueStore = new MemorySaveQueueStore(state), PostOperationStore = ops, SnapshotWriter = _ => Task.CompletedTask };
        mapState.Register(new ClientSession(client) { CharId = 1, UserId = 1, Key = 1, Channel = 1, IsMain = true, State = EnterState.InGame, Char = new Character { CharId = 1, Name = "Alice", DbLoaded = true } });
        using var lease = fresh.OpenSaveQueue();
        await fresh.RecoverPendingSavesAsync(); await fresh.OnTimerAsync();

        Assert.Single(ops.Executed);
        Assert.Single(client.WithId(Msg.CS_POSTRECV_ACK));                                 // the second copy hit the receipt and told nobody
    }
}
