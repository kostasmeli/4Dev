using TMap.Data;
using TMap.Protocol;
using TMap.Server.Map;
using Xunit;

namespace TMap.Server.Tests;

/// <summary>The operator audit trail (category <c>Audit</c>): one structured event per completed transfer, nothing for a refused one.</summary>
public class AuditTests
{
    private const byte Back = 0xFF, Drop = 0xFC;
    private const ushort Goods = 300, ShopItem = 200, NpcId = 500;

    private static TemplateStore Store()
    {
        var t = new TemplateStore();
        t.Items[Goods] = new ItemTemplate(Goods, 0, new float[4], Stack: 99, IsSell: 1, ClassId: uint.MaxValue);
        t.Items[ShopItem] = new ItemTemplate(ShopItem, 0, new float[4], DefaultLevel: 5, Stack: 10, Price: 2.0f, IsSell: 2);
        t.LevelMoney[5] = 100;
        return t;
    }

    private static Character Hero(uint id, string name)
    {
        var ch = new Character { CharId = id, Name = name, Level = 5, Country = 1, MaxHp = 100, Hp = 100 };
        ch.Invens.Add(new Inven { InvenId = Back, SlotCount = 30 });
        return ch;
    }

    private static Item Goodie(TemplateStore t, byte slot, byte count = 1, ushort id = Goods)
        => new() { ItemSlot = slot, TemplateId = id, Count = count, Template = t.Items[id], DlId = 4242 + slot };

    private static async Task<(MapTestHarness H, ClientSession S, Character Ch)> Enter(TemplateStore t, Character ch)
    {
        var h = new MapTestHarness(t);
        var (s, c) = await h.EnterAsync(ch.CharId, ch.CharId, ch.CharId, name: ch.Name, x: 100, z: 100, preSeeded: ch);
        s.Char!.Country = 1; s.Char.AidCountry = 0;
        c.Clear();
        return (h, s, ch);
    }

    // ---- deal ----

    private static async Task<(MapTestHarness H, ClientSession A, ClientSession B)> DealReady(TemplateStore t, Character alice, Character bob)
    {
        var h = new MapTestHarness(t);
        var (a, _) = await h.EnterAsync(1, 1, 1, name: "Alice", x: 100, z: 100, preSeeded: alice);
        var (b, _) = await h.EnterAsync(2, 2, 2, name: "Bob", x: 100, z: 100, preSeeded: bob);
        await h.Service.DispatchClientAsync(a, MapTestHarness.DealAskReq("Bob"));
        await h.Service.DispatchClientAsync(b, MapTestHarness.DealRlyReq(0, "Alice"));
        await h.Service.DispatchClientAsync(a, MapTestHarness.DealAddReq(0, 0, 0, (Back, 0)));
        await h.Service.DispatchClientAsync(b, MapTestHarness.DealAddReq(0, 5, 0));
        return (h, a, b);
    }

    [Fact]
    public async Task Deal_Completed_LogsBothSides()
    {
        var t = Store();
        var alice = Hero(1, "Alice"); alice.FindInven(Back)!.Items.Add(Goodie(t, 0));
        var bob = Hero(2, "Bob"); bob.EarnMoney(5000);
        var (h, a, b) = await DealReady(t, alice, bob);

        await h.Service.DispatchClientAsync(a, MapTestHarness.DealReq(1));
        Assert.Empty(h.Audit.Entries);                                                     // armed only
        await h.Service.DispatchClientAsync(b, MapTestHarness.DealReq(1));

        // Side A is whoever confirmed second (Bob); the event describes both sides either way.
        var e = h.Audit.Single(AuditEvents.DealCompleted).Properties;
        Assert.Equal(2u, e["CharA"]); Assert.Equal("Bob", e["CharAName"]); Assert.Equal(5000L, e["MoneyA"]);
        Assert.Empty((string[])e["ItemsA"]!);
        Assert.Equal(1u, e["CharB"]); Assert.Equal("Alice", e["CharBName"]); Assert.Equal(0L, e["MoneyB"]);
        Assert.Equal(new[] { $"{Goods}x1#4242" }, (string[])e["ItemsB"]!);
    }

    [Fact]
    public async Task Deal_Cancelled_LogsNothing()
    {
        var t = Store();
        var alice = Hero(1, "Alice"); alice.FindInven(Back)!.Items.Add(Goodie(t, 0));
        var bob = Hero(2, "Bob"); bob.EarnMoney(5000);
        var (h, a, b) = await DealReady(t, alice, bob);
        await h.Service.DispatchClientAsync(a, MapTestHarness.DealReq(1));

        await h.Service.DispatchClientAsync(b, MapTestHarness.DealReq(0));                 // back out

        Assert.Empty(h.Audit.Entries);
    }

    // ---- NPC store ----

    private static Npc Shop(TemplateStore t)
    {
        var npc = new Npc { Id = NpcId, Type = 2, Country = 3, MapId = 0 };
        npc.Items[ShopItem] = t.Item(ShopItem)!;
        return npc;
    }

    [Fact]
    public async Task StoreBuy_Success_LogsGoldSpent()
    {
        var t = Store();
        var (h, s, ch) = await Enter(t, Hero(1, "Buyer"));
        ch.SetMoneyTotal(1000);
        h.Service.AddNpc(Shop(t));

        await h.Service.DispatchClientAsync(s, MapTestHarness.ItemBuyReq(NpcId, ShopItem, count: 2));

        var e = h.Audit.Single(AuditEvents.StoreBought);
        Assert.Equal(1u, e.Properties["CharId"]); Assert.Equal($"{ShopItem}x2#0", e.Properties["Item"]);
        Assert.Equal((ushort)NpcId, e.Properties["Npc"]); Assert.Equal(400u, e.Properties["Gold"]);
    }

    [Fact]
    public async Task StoreBuy_NotEnoughMoney_LogsNothing()
    {
        var t = Store();
        var (h, s, ch) = await Enter(t, Hero(1, "Buyer"));
        ch.SetMoneyTotal(1);
        h.Service.AddNpc(Shop(t));

        await h.Service.DispatchClientAsync(s, MapTestHarness.ItemBuyReq(NpcId, ShopItem, count: 2));

        Assert.Empty(h.Audit.Entries);
    }

    [Fact]
    public async Task StoreSell_Success_Logs_AndCantSellDoesNot()
    {
        var t = Store();
        t.Items[201] = new ItemTemplate(201, 0, new float[4], DefaultLevel: 5, Stack: 10, Price: 2.0f, IsSell: 0);
        var ch = Hero(1, "Seller");
        ch.FindInven(Back)!.Items.Add(Goodie(t, 3, 4, ShopItem));
        ch.FindInven(Back)!.Items.Add(Goodie(t, 4, 1, 201));
        var (h, s, _) = await Enter(t, ch);

        await h.Service.DispatchClientAsync(s, MapTestHarness.ItemSellReq(Back, 4, count: 1));   // not sellable
        Assert.Empty(h.Audit.Entries);
        await h.Service.DispatchClientAsync(s, MapTestHarness.ItemSellReq(Back, 3, count: 2));

        var e = h.Audit.Single(AuditEvents.StoreSold);
        Assert.Equal($"{ShopItem}x2#{4242 + 3}", e.Properties["Item"]); Assert.Equal(1u, e.Properties["CharId"]);
    }

    // ---- destroy / pickup ----

    [Fact]
    public async Task ItemDestroy_Logs_AndAMissingItemDoesNot()
    {
        var t = Store();
        var ch = Hero(1, "Dropper");
        ch.FindInven(Back)!.Items.Add(Goodie(t, 0, 5));
        var (h, s, _) = await Enter(t, ch);

        await h.Service.DispatchClientAsync(s, MapTestHarness.MoveItemReq(Back, 9, Drop, 0, 1));   // empty slot
        Assert.Empty(h.Audit.Entries);
        await h.Service.DispatchClientAsync(s, MapTestHarness.MoveItemReq(Back, 0, Drop, 0, 5));

        var e = h.Audit.Single(AuditEvents.ItemDestroyed);
        Assert.Equal($"{Goods}x5#4242", e.Properties["Item"]);
    }

    [Fact]
    public async Task ItemDestroy_SpanningStacks_ReportsTheConsumedCountWithoutAUid()
    {
        var t = Store();
        var ch = Hero(1, "Dropper");
        ch.FindInven(Back)!.Items.Add(Goodie(t, 0, 5));
        ch.FindInven(Back)!.Items.Add(Goodie(t, 1, 5));
        var (h, s, _) = await Enter(t, ch);

        await h.Service.DispatchClientAsync(s, MapTestHarness.MoveItemReq(Back, 0, Drop, 0, 8));   // not the whole slot: consumed across both

        Assert.Equal($"{Goods}x8#0", h.Audit.Single(AuditEvents.ItemDestroyed).Properties["Item"]);
    }

    private static async Task<(MapTestHarness H, ClientSession S, Monster Mon)> Corpse(Character ch, TemplateStore t)
    {
        var (h, s, _) = await Enter(t, ch);
        var mon = new Monster { Id = 0x30001, ChartId = 500, Level = 5, MaxHp = 100, Hp = 0, Dead = true, PosX = 100, PosZ = 100, Channel = 1, MapId = 0, Country = 3 };
        h.Service.SpawnMonster(mon);
        return (h, s, mon);
    }

    [Fact]
    public async Task Pickup_Logs_AndAMissingCorpseItemDoesNot()
    {
        var t = Store();
        var (h, s, mon) = await Corpse(Hero(1, "Looter"), t);
        mon.CorpseInven.Items.Add(Goodie(t, 0, 3));

        await h.Service.DispatchClientAsync(s, MapTestHarness.MonItemTakeReq(mon.Id, 7));          // no such slot
        Assert.Empty(h.Audit.Entries);
        await h.Service.DispatchClientAsync(s, MapTestHarness.MonItemTakeReq(mon.Id, 0));

        var e = h.Audit.Single(AuditEvents.ItemPickedUp);
        Assert.Equal($"{Goods}x3#4242", e.Properties["Item"]); Assert.Equal(1u, e.Properties["CharId"]);
    }

    // ---- mail and auctions: the journaled operation's continuation is the single completion point ----

    private static (MapService Service, CapturingLogger Audit) Bare()
    {
        var h = new MapTestHarness(Store());
        return (h.Service, h.Audit);
    }

    private static ItemSaveData Saved(long uid, byte count = 2)
        => new(uid, 0, 0, 0, Goods, 0, count, 0, 0, 0, 0, 0, 0, [], [], new uint[6], 0, 0);

    private static PostOperation MailOp(ItemSaveData? attachment)
        => new PostOperation(Guid.NewGuid(), PostOperationKind.Send, 1, 0, "Sender", 0,
            new(1, 2, "Target", "Sender", "Title", "Body", 0, 1, 2, 3, 1000), attachment).Seal();

    [Fact]
    public void MailSend_Completed_Logs()
    {
        var (svc, audit) = Bare();

        var op = MailOp(Saved(777));
        svc.CompleteForTest(op, new PostOperationResult(0, 55, 0, "", "", ""));

        var e = audit.Single(AuditEvents.MailSent);
        Assert.Equal(op.OperationId, e.Properties["Operation"]);
        Assert.Equal("Target", e.Properties["Target"]); Assert.Equal(55u, e.Properties["Post"]);
        Assert.Equal(1_002_003L, e.Properties["Money"]); Assert.Equal($"{Goods}x2#777", e.Properties["Item"]);
    }

    [Fact]
    public void MailSendBack_ByTheSystem_LogsNothing()
    {
        var (svc, audit) = Bare();
        var op = new PostOperation(Guid.NewGuid(), PostOperationKind.SendBack, 1, 0, "Sender", 0,
            new(1, 2, "Target", "Sender", "Title", "Body", 0, 0, 0, 0, 1000), null).Seal();

        svc.CompleteForTest(op, new PostOperationResult(0, 55, 0, "", "", ""));

        Assert.Empty(audit.Entries);
    }

    private static PostOperation AuctionOp(PostOperationKind kind, AuctionCall call) => new PostOperation(Guid.NewGuid(), kind, 1, 0, "Seller", 0, null, null, Auction: call).Seal();

    private static AuctionCall Call(PostOperationKind kind, long price = 0, byte count = 0) => new(
        9, kind == PostOperationKind.AuctionReg ? 0u : 70u, 24, 5000, 1000, price, count, 888, kind == PostOperationKind.AuctionReg ? Saved(888) : null,
        kind == PostOperationKind.AuctionBid ? 11u : 0u, 1000, []);

    private static AuctionOutcome Outcome(int ret, string other = "", long price = 0)
        => new(ret, 70, 1000, 2000, 1000, 1, "Seller", 0, other, price, []);

    [Fact]
    public void Auction_Register_Bid_Buy_Settle_AreLogged()
    {
        var (svc, audit) = Bare();
        void Run(PostOperationKind kind, AuctionCall call, AuctionOutcome o)
            => svc.CompleteForTest(AuctionOp(kind, call), new PostOperationResult(0, 0, 0, "", "", "", o));

        Run(PostOperationKind.AuctionReg, Call(PostOperationKind.AuctionReg), Outcome(0));
        Run(PostOperationKind.AuctionBid, Call(PostOperationKind.AuctionBid, 2500), Outcome(0, "Outbid"));
        Run(PostOperationKind.AuctionBuy, Call(PostOperationKind.AuctionBuy, 1000, 3), Outcome(0));
        Run(PostOperationKind.AuctionEnd, Call(PostOperationKind.AuctionEnd), Outcome(0, "Winner", 2500));

        Assert.Equal($"{Goods}x2#888", audit.Single(AuditEvents.AuctionRegistered).Properties["Item"]);
        var bid = audit.Single(AuditEvents.AuctionBid).Properties;
        Assert.Equal(2500L, bid["Bid"]); Assert.Equal("Outbid", bid["Outbid"]);
        var buy = audit.Single(AuditEvents.AuctionBought).Properties;
        Assert.Equal(3000L, buy["Total"]); Assert.Equal(888L, buy["ItemUid"]);
        var end = audit.Single(AuditEvents.AuctionSettled).Properties;
        Assert.Equal("Winner", end["Buyer"]); Assert.Equal(2500L, end["Price"]);
    }

    [Fact]
    public void Auction_RefusedByTheProc_LogsNothing()
    {
        var (svc, audit) = Bare();

        svc.CompleteForTest(AuctionOp(PostOperationKind.AuctionBid, Call(PostOperationKind.AuctionBid, 2500)),
            new PostOperationResult(0, 0, 0, "", "", "", Outcome(3)));
        svc.CompleteForTest(AuctionOp(PostOperationKind.AuctionEnd, Call(PostOperationKind.AuctionEnd)),
            new PostOperationResult(0, 0, 0, "", "", "", Outcome(2)));

        Assert.Empty(audit.Entries);
    }
}
