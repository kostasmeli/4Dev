using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using TMap.Data;
using TMap.Protocol;
using TMap.Server.Map;
using Xunit;

namespace TMap.Server.Tests;

/// <summary>Issue #63: send, take and pay are one durable version-5 record (snapshot + item operations + one mail
/// operation) appended before any client response. The SQL side (receipt, procedures, savepoint) is exercised by the
/// QuestEngineCheck post scenarios against a live database; here the map's half is checked with a store that keeps
/// receipts the way the real one does.</summary>
public sealed class PostPersistenceTests
{
    private const ushort Sword = 300;

    private sealed class Store : ICharacterSaveQueueStore
    {
        public readonly MemorySaveQueueStore Inner = new();
        public bool FailAppend, BlockDrain = true;
        public Action? BeforeAppend;
        public void Open(string identity) => Inner.Open(identity);
        public void AssertLease() { if (BlockDrain) throw new IOException("Hold background application"); Inner.AssertLease(); }
        public long Boundary => Inner.Boundary;
        public int Count => Inner.Count;
        public long Append(Guid id, string checksum, string payload)
        {
            BeforeAppend?.Invoke();
            if (FailAppend) throw new IOException("SQL queue unavailable");
            return Inner.Append(id, checksum, payload);
        }
        public IReadOnlyList<StoredCharacterSave> Read(long boundary) => Inner.Read(boundary);
        public void Acknowledge(long sequence) => Inner.Acknowledge(sequence);
        public void Dispose() => Inner.Dispose();
    }

    /// <summary>All-or-nothing like the SQL transaction: a failure leaves no receipt and no mail.</summary>
    private sealed class Operations : IPostOperationStore
    {
        public readonly Dictionary<Guid, PostOperationResult> Receipts = new();
        public readonly List<PostOperation> Executed = new();
        public bool FailAttachment;
        public Task VerifyPostOperationSchemaAsync() => Task.CompletedTask;
        public Task<PostOperationResult> ApplyPostOperationAsync(PostOperation op)
        {
            op.Validate();
            if (Receipts.TryGetValue(op.OperationId, out var done)) return Task.FromResult(done);
            if (op is { Kind: PostOperationKind.Send, Attachment: not null } && FailAttachment)
                return Task.FromException<PostOperationResult>(new IOException("attachment rejected, transaction rolled back"));
            Executed.Add(op);
            return Task.FromResult(Receipts[op.OperationId] = new(0, (uint)(500 + Executed.Count), 0, "", "", ""));
        }
    }

    private sealed class Fixture : IDisposable
    {
        public readonly Store Queue = new();
        public readonly Operations Ops = new();
        public readonly FakeClientChannel Client = new();
        public readonly MapService Service;
        public readonly ClientSession Alice;
        public readonly Character Ch;
        public readonly TemplateStore Templates = new();
        public readonly FakePostStore Mail = new();
        private readonly IDisposable _lease;

        public Fixture(bool loaded = true)
        {
            var options = new MapServerOptions();
            options.Db.GameConnectionString = "Server=127.0.0.1,1;Database=4DevQuestTest_unreachable;User Id=fixture;Password=unused;Encrypt=False;Connect Timeout=1;ConnectRetryCount=0;Pooling=False";
            Templates.Items[Sword] = new(Sword, 0, new float[4], Type: 1, IsSell: 5);
            var state = new MapState();
            Service = new(options, state, new FakeWorldSink(), new GameDatabase(options.Db.GameConnectionString), Templates, NullLogger<MapService>.Instance)
                { SaveQueueStore = Queue, PostOperationStore = Ops, PostStore = Mail, UnixNow = () => 1_000_000 };
            _lease = Service.OpenSaveQueue()!;
            Service.ApplyItemIdSeed(1000000);
            Ch = new Character { CharId = 1, Name = "Alice", DbLoaded = loaded, Hp = 100, MaxHp = 100, Country = 1, AidCountry = 3 };
            Ch.EarnMoney(5000);
            var bag = new Inven { InvenId = 255, SlotCount = 16 };
            bag.Items.Add(new Item { DlId = 101, ItemSlot = 0, TemplateId = Sword, Template = Templates.Items[Sword], Count = 1 });
            Ch.Invens.Add(bag);
            Alice = new ClientSession(Client) { CharId = 1, UserId = 1, Key = 1, Channel = 1, IsMain = true, State = EnterState.InGame, Char = Ch };
            state.Register(Alice);
            Mail.Chars["Alice"] = 1; Mail.Chars["Bob"] = 2;
        }

        public Task Send(byte type, uint cooper, byte inven = 0xFC, byte slot = 0xFF)
        {
            var w = new PacketWriter(Msg.CS_POSTSEND_REQ);
            w.WriteString("Bob"); w.WriteString("Gift"); w.WriteString("hello"); w.WriteByte(type);
            w.WriteUInt32(0); w.WriteUInt32(0); w.WriteUInt32(cooper); w.WriteByte(inven); w.WriteByte(slot);
            return Service.DispatchClientAsync(Alice, w.ToArray());
        }

        public Task Request(ushort msg, uint postId, params byte[] extra)
        {
            var w = new PacketWriter(msg); w.WriteUInt32(postId);
            foreach (var b in extra) w.WriteByte(b);
            return Service.DispatchClientAsync(Alice, w.ToArray());
        }

        public SaveQueueEntry Entry() => JsonSerializer.Deserialize<SaveQueueEntry>(Assert.Single(Queue.Inner.State.Rows.Values).Payload, SqlSaveQueue.Json)!;
        public byte Result(ushort ack) => new PacketReader(Client.Last(ack)!).ReadByte();
        public void Dispose() => _lease.Dispose();
    }

    private static long Total(CharacterSaveSnapshot s) => s.Character.Cooper + 1000L * (s.Character.Silver + 1000L * s.Character.Gold);

    private static Post BillOrParcel(Fixture f, uint id, byte type, uint cooper, bool withItem)
    {
        var post = new Post { PostId = id, Sender = "Bob", Title = "t", Type = type, Cooper = cooper };
        if (withItem) post.Items.Add(new Item { DlId = 900, ItemSlot = 0, TemplateId = Sword, Template = f.Templates.Items[Sword], Count = 1 });
        f.Ch.OpenPost = post;
        return post;
    }

    [Fact]
    public async Task SendCommitsMoneyItemAndMailOperationInOneRecordBeforeAnyResponse()
    {
        using var f = new Fixture();
        f.Queue.BeforeAppend = () =>
        {
            Assert.False(f.Client.Has(Msg.CS_POSTSEND_ACK)); Assert.False(f.Client.Has(Msg.CS_DELITEM_ACK)); Assert.False(f.Client.Has(Msg.CS_MONEY_ACK));
        };
        await f.Send(1 /* package */, cooper: 700, inven: 255, slot: 0);

        var entry = f.Entry();
        Assert.Equal(5, entry.Version);
        var op = entry.Post!;
        Assert.Equal(PostOperationKind.Send, op.Kind);
        Assert.Equal(("Alice", "Bob", "Gift", "hello", (byte)1, 700u), (op.Mail!.Sender, op.Mail.Target, op.Mail.Title, op.Mail.Message, op.Mail.Type, op.Mail.Cooper));
        Assert.Equal(2u, op.Mail.RecvId); Assert.Equal(1_000_000, op.Mail.Time);
        Assert.Equal(Sword, op.Attachment!.Value.TemplateId); Assert.Equal(2, op.Attachment.Value.StorageType); Assert.True(op.Attachment.Value.DlId > 1000000);
        Assert.Equal(5000 - 300 - 700, Total(entry.Character!));
        Assert.Empty(entry.Character!.Items!);                                // the bag no longer holds the item
        Assert.Contains(101L, entry.Deletes!);                                 // its old row goes in the same record
        Assert.Empty(f.Service.PendingItemUpserts); Assert.Empty(f.Service.PendingItemDeletes);
        Assert.Equal(0, f.Result(Msg.CS_POSTSEND_ACK)); Assert.True(f.Client.Has(Msg.CS_DELITEM_ACK)); Assert.True(f.Client.Has(Msg.CS_MONEY_ACK));
        Assert.Empty(f.Ops.Executed); Assert.Empty(f.Mail.Mails);              // nothing ran against the mail store inline
        f.Ch.SetMoneyTotal(0);                                                 // later memory changes cannot reach the frozen record
        Assert.Equal(4000, Total(f.Entry().Character!));
    }

    [Fact]
    public async Task AppendFailureQuarantinesTheSenderAndLeaksNothing()
    {
        using var f = new Fixture(); f.Queue.FailAppend = true;
        await f.Send(1, 700, 255, 0);

        Assert.Empty(f.Queue.Inner.State.Rows); Assert.False(f.Ch.DbLoaded); Assert.True(f.Client.Closed);
        Assert.False(f.Client.Has(Msg.CS_POSTSEND_ACK)); Assert.False(f.Client.Has(Msg.CS_DELITEM_ACK)); Assert.False(f.Client.Has(Msg.CS_MONEY_ACK));
        Assert.Empty(f.Service.PendingItemUpserts); Assert.Empty(f.Service.PendingItemDeletes);
        f.Service.OnClientDisconnect(f.Alice); f.Service.FlushItemDirect();
        Assert.Empty(f.Queue.Inner.State.Rows); Assert.Empty(f.Ops.Executed);
    }

    [Fact]
    public async Task ACharacterThatCannotBeJournaledIsRefusedBeforeAnythingChanges()
    {
        using var f = new Fixture(loaded: false);
        await f.Send(1, 700, 255, 0);

        Assert.Equal(11, f.Result(Msg.CS_POSTSEND_ACK));                       // POST_INTERNAL
        Assert.Empty(f.Queue.Inner.State.Rows); Assert.Equal(5000, f.Ch.MoneyTotal); Assert.Single(f.Ch.FindInven(255)!.Items);
    }

    [Fact]
    public async Task ApplyingTheSameRecordTwiceRunsTheOperationOnce()
    {
        using var f = new Fixture(); await f.Send(1, 700, 255, 0);
        f.Queue.BlockDrain = false;
        // The unreachable test database fails the snapshot step after the operation: the record stays queued and replays.
        await Assert.ThrowsAsync<IOException>(() => f.Service.RecoverPendingSavesAsync());
        await Assert.ThrowsAsync<IOException>(() => f.Service.RecoverPendingSavesAsync());

        var op = Assert.Single(f.Ops.Executed);
        Assert.Equal(f.Entry().Post!.OperationId, op.OperationId);
        Assert.Equal(1, f.Queue.Count);
    }

    [Fact]
    public async Task AFreshMapRecoveringTheSameQueueAppliesTheFrozenOperation()
    {
        PostOperation frozen;
        MemorySaveQueueState state;
        using (var f = new Fixture()) { await f.Send(1, 700, 255, 0); frozen = f.Entry().Post!; state = f.Queue.Inner.State; }

        var options = new MapServerOptions();
        options.Db.GameConnectionString = "Server=127.0.0.1,1;Database=4DevQuestTest_unreachable;User Id=fixture;Password=unused;Encrypt=False;Connect Timeout=1;ConnectRetryCount=0;Pooling=False";
        var ops = new Operations();
        var fresh = new MapService(options, new MapState(), new FakeWorldSink(), new GameDatabase(options.Db.GameConnectionString), new TemplateStore(), NullLogger<MapService>.Instance)
            { SaveQueueStore = new MemorySaveQueueStore(state), PostOperationStore = ops };
        using var lease = fresh.OpenSaveQueue();
        await Assert.ThrowsAsync<IOException>(() => fresh.RecoverPendingSavesAsync());

        var applied = Assert.Single(ops.Executed);
        Assert.Equal(frozen.OperationId, applied.OperationId); Assert.Equal(frozen.Attachment!.Value.DlId, applied.Attachment!.Value.DlId);
        Assert.Equal("Bob", applied.Mail!.Target);
    }

    [Fact]
    public async Task AFailedAttachmentAbortsTheWholeSendAndTheRecordRetriesItWhole()
    {
        using var f = new Fixture(); f.Ops.FailAttachment = true; await f.Send(1, 700, 255, 0);
        f.Queue.BlockDrain = false;
        await Assert.ThrowsAsync<IOException>(() => f.Service.RecoverPendingSavesAsync());
        Assert.Empty(f.Ops.Executed); Assert.Empty(f.Ops.Receipts); Assert.Equal(1, f.Queue.Count);   // no header without its item

        f.Ops.FailAttachment = false;
        await Assert.ThrowsAsync<IOException>(() => f.Service.RecoverPendingSavesAsync());
        var op = Assert.Single(f.Ops.Executed);
        Assert.NotNull(op.Mail); Assert.NotNull(op.Attachment);                                          // header and item together
    }

    [Fact]
    public async Task TakeCreditsMoneyAndItemInTheSameRecordAsTheLetterRelease()
    {
        using var f = new Fixture();
        BillOrParcel(f, 77, 1, cooper: 700, withItem: true);
        f.Queue.BeforeAppend = () => { Assert.False(f.Client.Has(Msg.CS_POSTGETITEM_ACK)); Assert.False(f.Client.Has(Msg.CS_MONEY_ACK)); Assert.False(f.Client.Has(Msg.CS_ADDITEM_ACK)); };
        await f.Request(Msg.CS_POSTGETITEM_REQ, 77);

        var entry = f.Entry(); var op = entry.Post!;
        Assert.Equal((PostOperationKind.Take, 77u, 1u), (op.Kind, op.PostId, op.CharId));
        Assert.Equal(5700, Total(entry.Character!));
        Assert.Equal(2, entry.Character!.Items!.Count);                          // the old item plus the one taken from the letter
        Assert.Equal(0, f.Result(Msg.CS_POSTGETITEM_ACK));
    }

    [Fact]
    public async Task PayDeductsTheBillWithTheOperationAndPrerendersTheRefund()
    {
        using var f = new Fixture();
        BillOrParcel(f, 78, 2, cooper: 900, withItem: true);
        f.Queue.BeforeAppend = () => { Assert.False(f.Client.Has(Msg.CS_MONEY_ACK)); Assert.False(f.Client.Has(Msg.CS_POSTRETURN_ACK)); };
        await f.Request(Msg.CS_POSTRETURN_REQ, 78, 1);

        var entry = f.Entry(); var op = entry.Post!;
        Assert.Equal((PostOperationKind.Pay, 78u, (byte)4, "Alice"), (op.Kind, op.PostId, op.BillType, op.CharName));
        Assert.Equal(4100, Total(entry.Character!));
        Assert.Equal(("Item error", "Your payment has been returned.", 900u, 1u), (op.Mail!.Title, op.Mail.Message, op.Mail.Cooper, op.Mail.RecvId));
        Assert.True(f.Client.Has(Msg.CS_MONEY_ACK));
        Assert.False(f.Client.Has(Msg.CS_POSTRETURN_ACK));                      // the answer follows the applied result
    }

    [Fact]
    public async Task PayWithoutEnoughMoneyChangesNothing()
    {
        using var f = new Fixture();
        BillOrParcel(f, 79, 2, cooper: 90_000, withItem: true);
        await f.Request(Msg.CS_POSTRETURN_REQ, 79, 1);

        Assert.Equal(3, f.Result(Msg.CS_POSTRETURN_ACK));                      // POST_NEEDMONEY
        Assert.Empty(f.Queue.Inner.State.Rows); Assert.Equal(5000, f.Ch.MoneyTotal);
    }
}
