using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using TMap.Data;
using TMap.Protocol;
using TMap.Server.Map;
using Xunit;

namespace TMap.Server.Tests;

public sealed class StorePersistenceTests
{
    private sealed class Store : ICharacterSaveQueueStore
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
            long seq = Inner.Append(id, checksum, payload, chars); BlockDrain = true; return seq;
        }
        public IReadOnlyList<StoredCharacterSave> Read(long boundary) => Inner.Read(boundary);
        public void Acknowledge(long sequence) => Inner.Acknowledge(sequence);
        public void Dispose() => Inner.Dispose();
    }

    private sealed class Fixture : IDisposable
    {
        public readonly Store Queue = new();
        public readonly FakeClientChannel AClient = new(), BClient = new(), CClient = new();
        public readonly MapService Service;
        public readonly ClientSession A, B, C;
        private readonly IDisposable Lease;
        public Fixture(bool seeded = true, bool loaded = true, byte stack = 1, bool bLoaded = true)
        {
            var options = new TMap.Server.MapServerOptions();
            options.Db.GameConnectionString = "Server=127.0.0.1,1;Database=4DevQuestTest_unreachable;User Id=fixture;Password=unused;Encrypt=False;Connect Timeout=1;ConnectRetryCount=0;Pooling=False";
            var state = new MapState(); var templates = new TemplateStore();
            templates.Items[300] = new(300, 0, new float[4], Stack: 99, IsSell: 1);
            templates.Items[301] = new(301, 0, new float[4], IsSell: 1);
            Service = new(options, state, new FakeWorldSink(), new GameDatabase(options.Db.GameConnectionString), templates, NullLogger<MapService>.Instance, NullLogger.Instance);
            Service.SaveQueueStore = Queue; Lease = Service.OpenSaveQueue()!;
            if (seeded) Service.ApplyItemIdSeed(1000000);
            ClientSession Player(uint id, string name, FakeClientChannel client, ushort itemId, bool dbLoaded, byte count)
            {
                var ch = new Character { CharId = id, Name = name, DbLoaded = dbLoaded, Hp = 100, MaxHp = 100, Country = 1, AidCountry = 3 };
                ch.EarnMoney(id * 100);
                var bag = new Inven { InvenId = 255, SlotCount = 16 };
                bag.Items.Add(new Item { DlId = 100 + id, TemplateId = itemId, Template = templates.Items[itemId], Count = count }); ch.Invens.Add(bag);
                var session = new ClientSession(client) { CharId = id, UserId = id, Key = id, Channel = 1, IsMain = true, State = EnterState.InGame, Char = ch };
                state.Register(session); state.EnterWorld(session); return session;
            }
            A = Player(1, "Alice", AClient, 300, loaded, stack); B = Player(2, "Bob", BClient, 301, bLoaded, 1); C = Player(3, "Cara", CClient, 301, true, 1);
        }
        public async Task Offer(byte count = 1)
        {
            await Service.DispatchClientAsync(A, MapTestHarness.StoreOpenReq("Shop", (0, 0, 50, 0, 255, 0, count)));
            AClient.Clear(); BClient.Clear(); CClient.Clear();
        }
        public Task Confirm() => Service.DispatchClientAsync(B, MapTestHarness.StoreItemBuyReq("Alice", 0, 1));
        public SaveQueueEntry Entry() => JsonSerializer.Deserialize<SaveQueueEntry>(Assert.Single(Queue.Inner.State.Rows.Values).Payload, SqlSaveQueue.Json)!;
        public void Dispose() => Lease.Dispose();
    }

    [Fact]
    public async Task PurchaseCommitsBothCharactersAndDirectOperationsInOneRecordBeforeAnyResponse()
    {
        using var f = new Fixture(); await f.Offer();
        f.Queue.BeforeAppend = () =>
        {
            foreach (var c in new[] { f.AClient, f.BClient, f.CClient }) Assert.Empty(c.Sent);
        };
        await f.Confirm();
        var entry = f.Entry(); Assert.Equal(4, entry.Version); Assert.Null(entry.Character);
        var a = Assert.Single(entry.Exchange!, s => s.Character.CharId == 1);
        var b = Assert.Single(entry.Exchange!, s => s.Character.CharId == 2);
        Assert.Equal(150u, a.Character.Cooper); Assert.Equal(150u, b.Character.Cooper);   // 100 + 50, 200 - 50
        Assert.Empty(a.Items!); Assert.Contains(b.Items!, i => i.TemplateId == 300); Assert.Equal(2, b.Items!.Count);
        Assert.Contains(101L, entry.Deletes!); Assert.Single(entry.Upserts!);
        Assert.Empty(f.Service.PendingItemUpserts); Assert.Empty(f.Service.PendingItemDeletes);
        Assert.Equal(0, new PacketReader(Assert.Single(f.BClient.WithId(Msg.CS_STOREITEMBUY_ACK))).ReadByte());
        Assert.True(f.BClient.Has(Msg.CS_MONEY_ACK)); Assert.True(f.AClient.Has(Msg.CS_STOREITEMSELL_ACK));
        foreach (var c in new[] { f.AClient, f.BClient, f.CClient }) Assert.Single(c.WithId(Msg.CS_STORECLOSE_ACK));
        Assert.True(f.BClient.Sent.FindIndex(p => PacketHeader.ReadId(p) == Msg.CS_STORECLOSE_ACK) < f.BClient.Sent.FindIndex(p => PacketHeader.ReadId(p) == Msg.CS_STOREITEMBUY_ACK));   // C++ order: close, then buy ack
          // the neighbour hears the auto-close only after the append
        await Assert.ThrowsAsync<IOException>(() => f.Service.RecoverPendingSavesAsync()); // queued record denies fresh admission
    }

    [Fact]
    public async Task EnqueueFailureQuarantinesBothPlayersAndPublishesNothing()
    {
        using var f = new Fixture(); await f.Offer(); f.Queue.FailAppend = true;
        await f.Confirm();
        Assert.Empty(f.Queue.Inner.State.Rows); Assert.False(f.A.Char!.DbLoaded); Assert.False(f.B.Char!.DbLoaded);
        Assert.True(f.AClient.Closed); Assert.True(f.BClient.Closed);
        Assert.Empty(f.AClient.Sent); Assert.Empty(f.BClient.Sent); Assert.Empty(f.CClient.Sent);
        Assert.Empty(f.Service.PendingItemUpserts); Assert.Empty(f.Service.PendingItemDeletes);
        f.Service.OnClientDisconnect(f.A); f.Service.OnClientDisconnect(f.B); f.Service.FlushItemDirect();
        Assert.Empty(f.Queue.Inner.State.Rows);
    }

    [Fact]
    public async Task PartialStackPurchaseJournalsBuyerRowSellerRemainderAndKeepsStoreOpen()
    {
        using var f = new Fixture(stack: 5); await f.Offer(2);
        f.Queue.BeforeAppend = () => { foreach (var c in new[] { f.AClient, f.BClient, f.CClient }) Assert.Empty(c.Sent); };
        await f.Confirm();
        var entry = f.Entry();
        Assert.Equal(2, entry.Upserts!.Count); Assert.Empty(entry.Deletes!);
        var a = Assert.Single(entry.Exchange!, s => s.Character.CharId == 1);
        var b = Assert.Single(entry.Exchange!, s => s.Character.CharId == 2);
        Assert.Equal(4, Assert.Single(a.Items!).Count);
        var bought = Assert.Single(b.Items!, i => i.TemplateId == 300);
        Assert.Equal(1, bought.Count); Assert.True(bought.DlId >= 1000000);   // fresh row from the item-ID seed
        Assert.Contains(entry.Upserts, u => u.CharId == 1 && u.Item.Count == 4);
        Assert.Contains(entry.Upserts, u => u.CharId == 2 && u.Item.DlId == bought.DlId);
        Assert.True(f.A.Store.IsOpen); Assert.False(f.CClient.Has(Msg.CS_STORECLOSE_ACK));
        Assert.True(f.BClient.Has(Msg.CS_STOREITEMLIST_ACK));
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public async Task MissingInventorySeedOrCompleteCharacterStateRejectsBeforeMutation(bool seeded, bool loaded, bool bLoaded)
    {
        using var f = new Fixture(seeded, loaded, bLoaded: bLoaded);
        await f.Offer(); await f.Confirm();
        Assert.Empty(f.Queue.Inner.State.Rows);
        Assert.Equal(100, f.A.Char!.MoneyTotal); Assert.Equal(200, f.B.Char!.MoneyTotal);
        Assert.Equal(300, Assert.Single(f.A.Char.FindInven(255)!.Items).TemplateId);
        Assert.Equal(301, Assert.Single(f.B.Char.FindInven(255)!.Items).TemplateId);
        Assert.Equal((byte)StoreResult.Fail, new PacketReader(Assert.Single(f.BClient.WithId(Msg.CS_STOREITEMBUY_ACK))).ReadByte());
    }
}
