using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using TMap.Data;
using TMap.Protocol;
using TMap.Server.Map;
using Xunit;

namespace TMap.Server.Tests;

/// <summary>Issue #63: send, take and pay are one durable version-5 record (snapshot + item operations + one mail
/// operation) appended before any client response. The SQL side (receipt, procedures, savepoint) is exercised by the
/// QuestEngineCheck post scenarios against a live database; here the map's half is checked with a store that applies
/// the operation to the in-memory mailbox and keeps receipts the way the real one does. With
/// <c>apply</c> the snapshot step is replaced by a succeeding writer so the real completion runs.</summary>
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

    /// <summary>All-or-nothing like the SQL transaction: a failure leaves no receipt and no mail. Applies the operation to
    /// the fake mailbox with the stored procedures' contracts.</summary>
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
            if (op is { Kind: PostOperationKind.Send, Attachment: not null } && FailAttachment)
                throw new IOException("attachment rejected, transaction rolled back");
            PostOperationResult result;
            if (op.Kind == PostOperationKind.Send)
            {
                var m = op.Mail!;
                var (_, id, _) = await mail.SavePostAsync(m.SendId, m.RecvId, m.Target, m.Sender, m.Title, m.Message, 0, m.Type, m.Gold, m.Silver, m.Cooper, m.Time);
                if (op.Attachment is { } item) await mail.SavePostItemAsync(m.RecvId, item with { StorageId = id });
                result = new(0, id, 0, "", "", "");
            }
            else if (op.Kind == PostOperationKind.Take)
            {
                var letter = mail.Mails.Single(x => x.CharId == op.CharId && x.Id == op.PostId);   // TPostGetItem
                letter.Gold = letter.Silver = letter.Cooper = 0; letter.Items.Clear();
                result = new(0, 0, 0, "", "", "");
            }
            else
            {
                var bill = await mail.PostBillsUpdateAsync(op.PostId, op.CharName, op.BillType);
                if (bill.Result == 0) result = new(0, 0, bill.NewId, bill.Sender, bill.RecvName, bill.Title);
                else
                {
                    var m = op.Mail!;
                    await mail.SavePostAsync(m.SendId, m.RecvId, m.Target, m.Sender, m.Title, m.Message, 0, m.Type, m.Gold, m.Silver, m.Cooper, m.Time);
                    result = new(bill.Result, 0, 0, "", "", "");
                }
            }
            Executed.Add(op);
            return Receipts[op.OperationId] = result;
        }
    }

    private sealed class Fixture : IDisposable
    {
        public readonly Store Queue = new();
        public readonly Operations Ops;
        public readonly FakeClientChannel Client = new(), BobClient = new();
        public readonly MapService Service;
        public readonly ClientSession Alice, Bob;
        public readonly Character Ch, BobCh;
        public readonly TemplateStore Templates = new();
        public readonly FakePostStore Mail = new();
        public readonly CapturingLogger Audit = new();
        private readonly IDisposable _lease;

        public Fixture(bool loaded = true, bool apply = false)
        {
            var options = new MapServerOptions();
            options.Db.GameConnectionString = "Server=127.0.0.1,1;Database=4DevQuestTest_unreachable;User Id=fixture;Password=unused;Encrypt=False;Connect Timeout=1;ConnectRetryCount=0;Pooling=False";
            Templates.Items[Sword] = new(Sword, 0, new float[4], Type: 1, IsSell: 5);
            var state = new MapState();
            Ops = new(Mail);
            Service = new(options, state, new FakeWorldSink(), new GameDatabase(options.Db.GameConnectionString), Templates, NullLogger<MapService>.Instance, Audit)
                { SaveQueueStore = Queue, PostOperationStore = Ops, PostStore = Mail, UnixNow = () => 1_000_000 };
            _lease = Service.OpenSaveQueue()!;
            Service.ApplyItemIdSeed(1000000);
            if (apply) { Queue.BlockDrain = false; Service.SnapshotWriter = _ => Task.CompletedTask; }
            Ch = new Character { CharId = 1, Name = "Alice", DbLoaded = loaded, Hp = 100, MaxHp = 100, Country = 1, AidCountry = 3 };
            Ch.EarnMoney(5000);
            var bag = new Inven { InvenId = 255, SlotCount = 16 };
            bag.Items.Add(new Item { DlId = 101, ItemSlot = 0, TemplateId = Sword, Template = Templates.Items[Sword], Count = 1 });
            Ch.Invens.Add(bag);
            Alice = new ClientSession(Client) { CharId = 1, UserId = 1, Key = 1, Channel = 1, IsMain = true, State = EnterState.InGame, Char = Ch };
            BobCh = new Character { CharId = 2, Name = "Bob", DbLoaded = true, Hp = 100, MaxHp = 100, Country = 1, AidCountry = 3 };
            BobCh.Invens.Add(new Inven { InvenId = 255, SlotCount = 16 });
            Bob = new ClientSession(BobClient) { CharId = 2, UserId = 2, Key = 2, Channel = 1, IsMain = true, State = EnterState.InGame, Char = BobCh };
            state.Register(Alice); state.Register(Bob);
            Mail.Chars["Alice"] = 1; Mail.Chars["Bob"] = 2;
        }

        public Task Send(byte type, uint cooper, byte inven = 0xFC, byte slot = 0xFF)
        {
            var w = new PacketWriter(Msg.CS_POSTSEND_REQ);
            w.WriteString("Bob"); w.WriteString("Gift"); w.WriteString("hello"); w.WriteByte(type);
            w.WriteUInt32(0); w.WriteUInt32(0); w.WriteUInt32(cooper); w.WriteByte(inven); w.WriteByte(slot);
            return Service.DispatchClientAsync(Alice, w.ToArray());
        }

        public Task Request(ushort msg, uint postId, params byte[] extra) => Request(Alice, msg, postId, extra);
        public Task Request(ClientSession who, ushort msg, uint postId, params byte[] extra)
        {
            var w = new PacketWriter(msg); w.WriteUInt32(postId);
            foreach (var b in extra) w.WriteByte(b);
            return Service.DispatchClientAsync(who, w.ToArray());
        }

        /// <summary>Runs what the database layer queued for the batch thread (the real completion).</summary>
        public Task Tick() => Service.OnTimerAsync();

        /// <summary>A letter in Alice's box, open on her screen.</summary>
        public Post OpenLetter(uint id, byte type, uint cooper, bool withItem)
        {
            var mail = new FakePostStore.Mail { Id = id, SendId = 2, CharId = 1, Sender = "Bob", Target = "Alice", Title = "t", Type = type, Cooper = cooper, Time = 1_000_000 };
            var post = new Post { PostId = id, Sender = "Bob", Title = "t", Type = type, Cooper = cooper };
            if (withItem)
            {
                post.Items.Add(new Item { DlId = 900, ItemSlot = 0, TemplateId = Sword, Template = Templates.Items[Sword], Count = 1 });
                mail.Items.Add(new ItemSaveData(900, 2, id, 0, Sword, 1, 1, 0, 0, 0, 0, 0, 0, new byte[6], new ushort[6], new uint[6], 0, 0));
            }
            Mail.Mails.Add(mail);
            Ch.OpenPost = post;
            return post;
        }

        public SaveQueueEntry Entry() => JsonSerializer.Deserialize<SaveQueueEntry>(Assert.Single(Queue.Inner.State.Rows.Values).Payload, SqlSaveQueue.Json)!;
        public byte Result(ClientSession who, FakeClientChannel client, ushort ack) => new PacketReader(client.Last(ack)!).ReadByte();
        public byte Result(ushort ack) => Result(Alice, Client, ack);
        public void Dispose() => _lease.Dispose();
    }

    private static long Total(CharacterSaveSnapshot s) => s.Character.Cooper + 1000L * (s.Character.Silver + 1000L * s.Character.Gold);

    // ================= the record =================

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
        Assert.Empty(entry.Character!.Items!);                                 // the bag no longer holds the item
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
    public async Task ATournamentCharacterTakingOrPayingIsIgnoredSilently()
    {
        using var f = new Fixture(); f.OpenLetter(77, 2, 900, true); f.Ch.TournamentBackup = new MapService.TournamentBackup();
        await f.Request(Msg.CS_POSTGETITEM_REQ, 77); await f.Request(Msg.CS_POSTRETURN_REQ, 77, 1);

        Assert.False(f.Client.Has(Msg.CS_POSTGETITEM_ACK)); Assert.False(f.Client.Has(Msg.CS_POSTRETURN_ACK));
        Assert.Empty(f.Queue.Inner.State.Rows); Assert.Equal(5000, f.Ch.MoneyTotal);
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
        Assert.Equal(1, f.Queue.Count); Assert.Single(f.Mail.Mails);
    }

    [Fact]
    public async Task AFreshMapRecoveringTheSameQueueAppliesTheFrozenOperation()
    {
        PostOperation frozen;
        MemorySaveQueueState state;
        using (var f = new Fixture()) { await f.Send(1, 700, 255, 0); frozen = f.Entry().Post!; state = f.Queue.Inner.State; }

        var options = new MapServerOptions();
        options.Db.GameConnectionString = "Server=127.0.0.1,1;Database=4DevQuestTest_unreachable;User Id=fixture;Password=unused;Encrypt=False;Connect Timeout=1;ConnectRetryCount=0;Pooling=False";
        var ops = new Operations(new FakePostStore());
        var fresh = new MapService(options, new MapState(), new FakeWorldSink(), new GameDatabase(options.Db.GameConnectionString), new TemplateStore(), NullLogger<MapService>.Instance, NullLogger.Instance)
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
        Assert.Empty(f.Mail.Mails);

        f.Ops.FailAttachment = false;
        await Assert.ThrowsAsync<IOException>(() => f.Service.RecoverPendingSavesAsync());
        var op = Assert.Single(f.Ops.Executed);
        Assert.NotNull(op.Mail); Assert.NotNull(op.Attachment);                                          // header and item together
    }

    [Fact]
    public async Task TakeCreditsMoneyAndItemInTheSameRecordAsTheLetterRelease()
    {
        using var f = new Fixture();
        f.OpenLetter(77, 1, cooper: 700, withItem: true);
        f.Queue.BeforeAppend = () => { Assert.False(f.Client.Has(Msg.CS_POSTGETITEM_ACK)); Assert.False(f.Client.Has(Msg.CS_MONEY_ACK)); Assert.False(f.Client.Has(Msg.CS_ADDITEM_ACK)); };
        await f.Request(Msg.CS_POSTGETITEM_REQ, 77);

        var entry = f.Entry(); var op = entry.Post!;
        Assert.Equal((PostOperationKind.Take, 77u, 1u), (op.Kind, op.PostId, op.CharId));
        Assert.Equal(5700, Total(entry.Character!));
        Assert.Equal(2, entry.Character!.Items!.Count);                         // the old item plus the one taken from the letter
        Assert.Equal(0, f.Result(Msg.CS_POSTGETITEM_ACK));
    }

    [Fact]
    public async Task TakeIsAuditedOnlyAfterTheRecordIsAppended()
    {
        using var f = new Fixture();
        f.OpenLetter(77, 1, cooper: 700, withItem: true);
        f.Queue.BeforeAppend = () => Assert.Empty(f.Audit.Entries);            // nothing logged while the record is still being appended
        await f.Request(Msg.CS_POSTGETITEM_REQ, 77);

        var e = f.Audit.Single(AuditEvents.MailTaken).Properties;
        Assert.Equal(f.Entry().Post!.OperationId, e["Operation"]); Assert.Equal(700L, e["Money"]);
        Assert.Equal(new[] { $"{Sword}x1#900" }, (string[])e["Items"]!);
    }

    [Fact]
    public async Task TakeWithAFailedAppendIsNotAudited()
    {
        using var f = new Fixture(); f.Queue.FailAppend = true;
        f.OpenLetter(77, 1, cooper: 700, withItem: true);

        await f.Request(Msg.CS_POSTGETITEM_REQ, 77);

        Assert.Empty(f.Audit.Entries);
    }

    [Fact]
    public async Task PayDeductsTheBillWithTheOperationAndPrerendersTheRefund()
    {
        using var f = new Fixture();
        f.OpenLetter(78, 2, cooper: 900, withItem: true);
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
        f.OpenLetter(79, 2, cooper: 90_000, withItem: true);
        await f.Request(Msg.CS_POSTRETURN_REQ, 79, 1);

        Assert.Equal(3, f.Result(Msg.CS_POSTRETURN_ACK));                      // POST_NEEDMONEY
        Assert.Empty(f.Queue.Inner.State.Rows); Assert.Equal(5000, f.Ch.MoneyTotal);
    }

    // ================= an unapplied record blocks the character's mail (the queue head can be failing) =================

    [Fact]
    public async Task ViewingAndTakingAgainWhileTheRecordIsUnappliedCannotCreditTwice()
    {
        using var f = new Fixture();                                            // the drain is blocked: SQL still holds the full letter
        f.OpenLetter(77, 1, cooper: 700, withItem: true);
        await f.Request(Msg.CS_POSTGETITEM_REQ, 77);
        Assert.Equal(5700, f.Ch.MoneyTotal); f.Client.Clear();

        await f.Request(Msg.CS_POSTVIEW_REQ, 77);                              // would re-read the untouched SQL letter
        Assert.False(f.Client.Has(Msg.CS_POSTVIEW_ACK));
        await f.Request(Msg.CS_POSTGETITEM_REQ, 77);
        Assert.Equal(11, f.Result(Msg.CS_POSTGETITEM_ACK));                     // POST_INTERNAL, refused
        await f.Request(Msg.CS_POSTRETURN_REQ, 77, 1);
        Assert.Equal(11, f.Result(Msg.CS_POSTRETURN_ACK));
        await f.Send(0, 0);
        Assert.Equal(11, f.Result(Msg.CS_POSTSEND_ACK));
        var list = new PacketWriter(Msg.CS_POSTLIST_REQ); list.WriteUInt16(0);
        await f.Service.DispatchClientAsync(f.Alice, list.ToArray());
        await f.Request(Msg.CS_POSTDEL_REQ, 77);
        Assert.False(f.Client.Has(Msg.CS_POSTLIST_ACK)); Assert.False(f.Client.Has(Msg.CS_POSTDEL_ACK));

        Assert.Equal(5700, f.Ch.MoneyTotal); Assert.Equal(1, f.Queue.Count);   // credited once, one record
    }

    [Fact]
    public async Task TheBlockSurvivesDisconnectAndEndsWhenTheRecordApplies()
    {
        using var f = new Fixture();
        f.OpenLetter(77, 1, cooper: 700, withItem: true);
        await f.Request(Msg.CS_POSTGETITEM_REQ, 77);
        f.Service.OnClientDisconnect(f.Alice);                                  // not a way around the block

        await f.Request(Msg.CS_POSTVIEW_REQ, 77);
        Assert.False(f.Client.Has(Msg.CS_POSTVIEW_ACK));

        f.Queue.BlockDrain = false; f.Service.SnapshotWriter = _ => Task.CompletedTask;
        await f.Service.RecoverPendingSavesAsync(); await f.Tick();
        await f.Request(Msg.CS_POSTVIEW_REQ, 77);
        Assert.True(f.Client.Has(Msg.CS_POSTVIEW_ACK));                          // the letter is empty in the store now
    }

    [Fact]
    public async Task APaymentCannotBeJournaledTwiceBeforeTheBillIsSettled()
    {
        using var f = new Fixture();
        f.OpenLetter(78, 2, cooper: 900, withItem: true);
        await f.Request(Msg.CS_POSTRETURN_REQ, 78, 1);
        await f.Request(Msg.CS_POSTRETURN_REQ, 78, 1);

        Assert.Equal(4100, f.Ch.MoneyTotal);                                     // paid once
        Assert.Equal(1, f.Queue.Count);
        Assert.Equal(11, f.Result(Msg.CS_POSTRETURN_ACK));
    }

    // ================= the real completion (a succeeding snapshot step) =================

    [Fact]
    public async Task ALetterIsStoredAndTheReceiverToldAfterTheRecordApplies()
    {
        using var f = new Fixture(apply: true);
        await f.Send(0, 0);
        Assert.False(f.BobClient.Has(Msg.CS_POSTRECV_ACK));                     // not before the apply result exists
        await f.Tick();

        var mail = Assert.Single(f.Mail.Mails);
        Assert.Equal((2u, "Gift"), (mail.CharId, mail.Title)); Assert.Equal(4900, f.Ch.MoneyTotal);
        var r = new PacketReader(f.BobClient.Last(Msg.CS_POSTRECV_ACK)!);
        Assert.Equal(mail.Id, r.ReadUInt32()); r.ReadByte(); r.ReadByte(); Assert.Equal("Alice", r.ReadString());
        Assert.Equal(0, f.Queue.Count);
    }

    [Fact]
    public async Task APackageMovesTheItemIntoTheStoredMail()
    {
        using var f = new Fixture(apply: true);
        await f.Send(1, 0, inven: 255, slot: 0); await f.Tick();

        Assert.Empty(f.Ch.FindInven(255)!.Items); Assert.True(f.Client.Has(Msg.CS_DELITEM_ACK));
        var item = Assert.Single(f.Mail.Mails.Single().Items);
        Assert.Equal((Sword, (byte)2), (item.TemplateId, item.StorageType)); Assert.Equal(4700, f.Ch.MoneyTotal);
    }

    [Fact]
    public async Task ReceiverReadsAndTakesAPackage()
    {
        using var f = new Fixture(apply: true);
        await f.Send(1, 700, inven: 255, slot: 0); await f.Tick();
        uint id = f.Mail.Mails.Single().Id; f.BobClient.Clear();

        var list = new PacketWriter(Msg.CS_POSTLIST_REQ); list.WriteUInt16(0);
        await f.Service.DispatchClientAsync(f.Bob, list.ToArray());
        var lr = new PacketReader(f.BobClient.Last(Msg.CS_POSTLIST_ACK)!);
        Assert.Equal(1, lr.ReadUInt16()); lr.ReadUInt16(); lr.ReadUInt16(); Assert.Equal(1, lr.ReadUInt16()); Assert.Equal(id, lr.ReadUInt32());

        await f.Request(f.Bob, Msg.CS_POSTVIEW_REQ, id);
        Assert.Single(f.BobCh.OpenPost!.Items);
        await f.Request(f.Bob, Msg.CS_POSTGETITEM_REQ, id); await f.Tick();

        Assert.Equal(0, f.Result(f.Bob, f.BobClient, Msg.CS_POSTGETITEM_ACK));
        Assert.Contains(f.BobCh.Invens[0].Items, i => i.TemplateId == Sword); Assert.Equal(700, f.BobCh.MoneyTotal);
        Assert.Empty(f.Mail.Mails.Single().Items);
    }

    [Fact]
    public async Task AnUnpaidBillCannotBeTaken()
    {
        using var f = new Fixture(apply: true);
        f.OpenLetter(78, 2, cooper: 900, withItem: true);
        await f.Request(Msg.CS_POSTGETITEM_REQ, 78); await f.Tick();

        Assert.Equal(PostNotFoundCode, f.Result(Msg.CS_POSTGETITEM_ACK));
        Assert.Empty(f.Queue.Inner.State.Rows); Assert.Equal(5000, f.Ch.MoneyTotal);
        Assert.Single(f.Ch.OpenPost!.Items); Assert.Equal(900u, f.Ch.OpenPost.Cooper);
        Assert.False(f.Client.Has(Msg.CS_MONEY_ACK));
    }

    [Fact]
    public async Task APaidBillAndAnOrdinaryLetterCanStillBeTaken()
    {
        using var f = new Fixture(apply: true);
        f.OpenLetter(78, 2, cooper: 900, withItem: true).Read = 1;              // FinishBill marks a paid bill read
        await f.Request(Msg.CS_POSTGETITEM_REQ, 78); await f.Tick();
        Assert.Equal(0, f.Result(Msg.CS_POSTGETITEM_ACK)); Assert.Equal(5900, f.Ch.MoneyTotal);

        f.OpenLetter(79, 0, cooper: 100, withItem: false); f.Client.Clear();
        await f.Request(Msg.CS_POSTGETITEM_REQ, 79); await f.Tick();
        Assert.Equal(0, f.Result(Msg.CS_POSTGETITEM_ACK)); Assert.Equal(6000, f.Ch.MoneyTotal);
    }

    private const byte PostNotFoundCode = 8;

    [Fact]
    public async Task APaidBillAnswersSuccessAndTellsItsSender()
    {
        using var f = new Fixture(apply: true);
        f.OpenLetter(78, 2, cooper: 900, withItem: true);
        await f.Request(Msg.CS_POSTRETURN_REQ, 78, 1); await f.Tick();

        Assert.Equal(0, f.Result(Msg.CS_POSTRETURN_ACK)); Assert.Equal(4100, f.Ch.MoneyTotal);
        Assert.True(f.BobClient.Has(Msg.CS_POSTRECV_ACK));                      // the payment mail reaches the bill's sender
        Assert.Contains(f.Mail.Mails, m => m.Type == 4 && m.CharId == 2 && m.Cooper == 900);
    }

    [Fact]
    public async Task ABillAnotherPlayerSettledFirstAnswersNotFoundAndIsRefundedByMail()
    {
        using var f = new Fixture(apply: true);
        f.OpenLetter(78, 2, cooper: 900, withItem: true);
        await f.Mail.PostBillsUpdateAsync(78, "Alice", 3);                      // the sender returned it meanwhile
        await f.Request(Msg.CS_POSTRETURN_REQ, 78, 1); await f.Tick();

        Assert.Equal(8, f.Result(Msg.CS_POSTRETURN_ACK));                       // POST_NOTFOUND
        Assert.Contains(f.Mail.Mails, m => m.Title == "Item error" && m.CharId == 1 && m.Cooper == 900);
    }

    [Fact]
    public async Task NoAnswerIsSentWhileTheSnapshotStepFails()
    {
        using var f = new Fixture(); f.Queue.BlockDrain = false;                // the unreachable test database fails the snapshot step
        f.OpenLetter(78, 2, cooper: 900, withItem: true);
        await f.Request(Msg.CS_POSTRETURN_REQ, 78, 1); await f.Tick();

        Assert.Single(f.Ops.Executed); Assert.Equal(1, f.Queue.Count);
        Assert.False(f.Client.Has(Msg.CS_POSTRETURN_ACK)); Assert.False(f.BobClient.Has(Msg.CS_POSTRECV_ACK));
        await f.Request(Msg.CS_POSTGETITEM_REQ, 78);
        Assert.Equal(11, f.Result(Msg.CS_POSTGETITEM_ACK));                      // still blocked: the record is not fully applied
    }

    // ================= bills the sender is waiting on =================

    private static async Task SendBill(Fixture f, byte slot, uint cooper)
    {
        var w = new PacketWriter(Msg.CS_POSTSEND_REQ);
        w.WriteString("Bob"); w.WriteString("Pay me"); w.WriteString("hello"); w.WriteByte(2);
        w.WriteUInt32(0); w.WriteUInt32(0); w.WriteUInt32(cooper); w.WriteByte(255); w.WriteByte(slot);
        await f.Service.DispatchClientAsync(f.Alice, w.ToArray()); await f.Tick();
    }

    [Fact]
    public async Task AnUnpaidBillGoesBackAfterThreeDaysWhileItsSenderIsOnline()
    {
        using var f = new Fixture(apply: true); await SendBill(f, 0, 800);

        f.Service.UnixNow = () => 1_000_000 + 86400 * 3 - 1;
        await f.Service.RunPostBills();
        Assert.DoesNotContain(f.Mail.Mails, m => m.Type == 3);                  // not yet
        f.Service.UnixNow = () => 1_000_000 + 86400 * 3;
        await f.Service.RunPostBills();
        Assert.Contains(f.Mail.Mails, m => m.Type == 3 && m.CharId == 1);       // returned to Alice
    }

    [Fact]
    public async Task TheBillSweepStopsAtTheFirstBillNotYetDue()
    {
        using var f = new Fixture(apply: true);
        f.Ch.FindInven(255)!.Items.Add(new Item { DlId = 102, ItemSlot = 4, TemplateId = Sword, Template = f.Templates.Items[Sword], Count = 1 });
        await SendBill(f, 0, 10);                                               // lower id, due later
        f.Service.UnixNow = () => 900_000;
        await SendBill(f, 4, 10);                                               // higher id, due first

        f.Service.UnixNow = () => 900_000 + 86400 * 3;
        await f.Service.RunPostBills();

        Assert.DoesNotContain(f.Mail.Mails, m => m.Type == 3);                  // C++ breaks at the first one not due (TMapSvr.cpp:6256)
    }

    [Fact]
    public async Task ABillIsForgottenWhenItsSenderLogsOut()
    {
        using var f = new Fixture(apply: true); await SendBill(f, 0, 800);
        f.Service.OnClientDisconnect(f.Alice);

        f.Service.UnixNow = () => 1_000_000 + 86400 * 4;
        await f.Service.RunPostBills();

        Assert.DoesNotContain(f.Mail.Mails, m => m.Type == 3);                  // C++ tracks bills only while the sender is on
    }

    [Fact]
    public async Task AFailureAfterTheAppendLeavesTheMailOperationPendingAndAFailureBeforeDoesNot()
    {
        using var f = new Fixture();
        var page = new HotkeyPage { InvenKey = 7, Save = HotkeyPage.SaveInsert }; f.Ch.HotkeyPages.Add(page);
        f.Queue.BeforeAppend = () => f.Ch.HotkeyPages.Remove(page);              // the snapshot is taken; the checkpoint step after the append throws
        await f.Send(1, 700, 255, 0);

        Assert.Equal(1, f.Queue.Count);                                          // the record is durable
        Assert.True(f.Service.PostOperationPendingForTest(1));                   // so the character stays blocked until it applies

        using var g = new Fixture(); g.Queue.FailAppend = true;
        await g.Send(1, 700, 255, 0);
        Assert.False(g.Service.PostOperationPendingForTest(1));                  // nothing was appended: nothing pending
    }
}
