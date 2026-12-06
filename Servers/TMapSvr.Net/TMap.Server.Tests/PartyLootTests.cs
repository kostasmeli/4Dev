using TMap.Data;
using TMap.Protocol;
using TMap.Server.Map;
using Xunit;

namespace TMap.Server.Tests;

/// <summary>The chief and ordered party loot modes, and the hunter's <c>MIT_AUTHORITY</c> (C++ MonItemTake, TMapSvr.cpp:9196).</summary>
public class PartyLootTests
{
    private const uint Ann = 1, Bob = 2, Cid = 3;
    private const ushort Loot = 300;
    private const byte Chief = 4, Order = 5;

    private sealed record Setup(MapTestHarness H, TemplateStore T, ClientSession A, FakeClientChannel Ca, Character Ann,
        ClientSession B, FakeClientChannel Cb, Character Bob, FakeClientChannel Cc, Monster Mon, Item Item);

    private static async Task<Setup> Open(byte type, bool cid = true)
    {
        var t = new TemplateStore();
        t.Items[Loot] = new ItemTemplate(Loot, 0, new[] { 1f, 0f, 0f, 0f }, Type: 1, Stack: 1);
        var h = new MapTestHarness(t);
        h.Service.ApplyItemIdSeed(1000);
        Character Pc(uint id, string name)
        {
            var ch = new Character { CharId = id, Name = name, Level = 20, Country = 1, MaxHp = 100, Hp = 100, PartyId = 9, PartyType = type, PartyChiefId = Bob };
            ch.Invens.Add(new Inven { InvenId = 0xFF });
            return ch;
        }
        var ann = Pc(Ann, "Ann"); var bob = Pc(Bob, "Bob");
        var (a, ca) = await h.EnterAsync(Ann, 11, 1, x: 100, z: 100, name: "Ann", preSeeded: ann);
        var (b, cb) = await h.EnterAsync(Bob, 12, 2, x: 101, z: 100, name: "Bob", preSeeded: bob);
        var cc = new FakeClientChannel();
        var cidCh = Pc(Cid, "Cid");
        if (cid) (_, cc) = await h.EnterAsync(Cid, 13, 3, x: 100, z: 101, name: "Cid", preSeeded: cidCh);
        foreach (var c in new[] { ann, bob, cidCh }) { c.PartyId = 9; c.PartyType = type; c.PartyChiefId = Bob; }   // entering resets them
        var mon = new Monster { Id = 0x60001, ChartId = 500, Level = 5, MaxHp = 10, Hp = 0, PosX = 100, PosZ = 100, Channel = 1, MapId = 0, Dead = true };
        h.Service.SpawnMonster(mon);
        mon.AddDamage(Ann, 9, 10);
        var item = new Item { ItemSlot = 0, TemplateId = Loot, Count = 1, Template = t.Item(Loot), DlId = 5 };
        item.Ext[Item.IevCompanion] = 7; item.Ext[Item.IevCustomTex] = 8; item.Ext[Item.IevGuild] = 9;
        mon.CorpseInven.Items.Add(item);
        ca.Clear(); cb.Clear(); cc.Clear(); h.World.Clear();
        return new Setup(h, t, a, ca, ann, b, cb, bob, cc, mon, item);
    }

    /// <summary>The C++ CTItem::WrapPacket layout of a plain item, byte for byte (60 bytes with no magic).</summary>
    private static byte[] Blob(byte slot)
    {
        var w = new PacketWriter(0);
        w.WriteInt64(0); w.WriteByte(slot); w.WriteUInt16(Loot); w.WriteByte(0); w.WriteByte(0); w.WriteUInt16(0); w.WriteUInt32(0);
        w.WriteByte(1); w.WriteByte(0); w.WriteUInt32(0); w.WriteUInt32(0); w.WriteByte(0); w.WriteInt64(0); w.WriteByte(0);
        for (int i = 0; i < 4; i++) w.WriteUInt32(0);
        w.WriteUInt32(0); w.WriteByte(0);
        return w.ToArray().AsSpan(PacketHeader.Size).ToArray();
    }

    private static byte[] OrderReq(uint charId, uint key, uint monId, byte[] blob)
    {
        var req = new PacketWriter(Msg.MW_PARTYORDERTAKEITEM_REQ);
        req.WriteUInt32(charId); req.WriteUInt32(key); req.WriteByte(1); req.WriteByte(1); req.WriteUInt16(0);
        req.WriteUInt32(monId); req.WriteUInt16(500); req.WriteRaw(blob);
        return req.ToArray();
    }

    private static byte[] ResultReq(uint charId, uint key, uint monId, byte slot, MonItemTakeResult result)
    {
        var res = new PacketWriter(Msg.MW_ADDITEMRESULT_REQ);
        res.WriteUInt32(charId); res.WriteUInt32(key); res.WriteByte(1); res.WriteUInt16(0); res.WriteUInt32(monId); res.WriteByte(slot);
        res.WriteByte((byte)result);
        return res.ToArray();
    }

    private static byte Take(FakeClientChannel c) => new PacketReader(c.Last(Msg.CS_MONITEMTAKE_ACK)!).ReadByte();

    [Fact]
    public async Task Chief_GetsTheTakersItem()
    {
        var x = await Open(Chief);
        await x.H.Service.DispatchClientAsync(x.A, MapTestHarness.MonItemTakeReq(x.Mon.Id, 0));
        Assert.Contains(x.Bob.FindInven(0xFF)!.Items, i => i.TemplateId == Loot);
        Assert.Empty(x.Ann.FindInven(0xFF)!.Items);
        Assert.Empty(x.Mon.CorpseInven.Items);
        Assert.Equal((byte)MonItemTakeResult.Success, Take(x.Cb));
        Assert.True(x.Cb.Has(Msg.CS_GETITEM_ACK));
        Assert.False(x.Ca.Has(Msg.CS_GETITEM_ACK));
        Assert.True(x.Cc.Has(Msg.CS_PARTYITEMTAKE_ACK));
        Assert.True(x.Ca.Has(Msg.CS_MONITEMLIST_ACK));
    }

    [Fact]
    public async Task Chief_FullBags_FullInven_ItemStays()
    {
        var x = await Open(Chief);
        var bags = x.Bob.FindInven(0xFF)!;
        for (byte i = 0; i < 200 && bags.GetBlankPos() != Proto.InvalidSlot; i++)
            bags.Items.Add(new Item { ItemSlot = bags.GetBlankPos(), TemplateId = Loot, Count = 1, Template = x.T.Item(Loot) });
        await x.H.Service.DispatchClientAsync(x.A, MapTestHarness.MonItemTakeReq(x.Mon.Id, 0));
        Assert.Equal((byte)MonItemTakeResult.FullInven, Take(x.Cb));
        Assert.Contains(x.Item, x.Mon.CorpseInven.Items);
    }

    [Fact]
    public async Task Hunter_NonHunterTake_IsAuthority()
    {
        var x = await Open(2, cid: false);
        x.Mon.AddAggro(Bob, 2, 1, 1, 100);
        await x.H.Service.DispatchClientAsync(x.A, MapTestHarness.MonItemTakeReq(x.Mon.Id, 0));
        Assert.Equal((byte)MonItemTakeResult.Authority, Take(x.Ca));
        Assert.Contains(x.Item, x.Mon.CorpseInven.Items);
    }

    [Fact]
    public async Task Order_SendsTheItemToTheWorld_AndSettlesTheAnswers()
    {
        var x = await Open(Order);
        await x.H.Service.DispatchClientAsync(x.A, MapTestHarness.MonItemTakeReq(x.Mon.Id, 0));

        var r = new PacketReader(x.H.World.Last(Msg.MW_PARTYORDERTAKEITEM_ACK)!);
        Assert.Equal((Ann, x.A.Key), (r.ReadUInt32(), r.ReadUInt32()));
        Assert.Equal(9, r.ReadUInt16());                                            // party
        Assert.Equal(x.H.Options.ServerId, r.ReadByte());
        Assert.Equal(1, r.ReadByte());                                              // channel
        Assert.Equal(0, r.ReadUInt16());                                            // map
        Assert.Equal((x.Mon.Id, (ushort)500, (byte)3), (r.ReadUInt32(), r.ReadUInt16(), r.ReadByte()));
        Assert.Equal(new[] { Ann, Bob, Cid }.Order(), new[] { r.ReadUInt32(), r.ReadUInt32(), r.ReadUInt32() }.Order());
        byte[] wireItem = r.ReadRemaining().ToArray();                              // the world forwards it verbatim
        Assert.DoesNotContain(x.Item, x.Mon.CorpseInven.Items);
        Assert.Contains(x.Item, x.Mon.PendingItems);

        // the world names Bob: he gets it and answers the world
        var req = new PacketWriter(Msg.MW_PARTYORDERTAKEITEM_REQ);
        req.WriteUInt32(Bob); req.WriteUInt32(x.B.Key); req.WriteByte(x.H.Options.ServerId); req.WriteByte(1); req.WriteUInt16(0);
        req.WriteUInt32(x.Mon.Id); req.WriteUInt16(500);
        req.WriteRaw(wireItem);
        await x.H.Service.DispatchWorldAsync(req.ToArray());
        var got = Assert.Single(x.Bob.FindInven(0xFF)!.Items);                      // the map layout round-trips
        Assert.Equal((5L, Loot, 7u, 8u, 9u), (got.DlId, got.TemplateId, got.Ext[Item.IevCompanion], got.Ext[Item.IevCustomTex], got.Ext[Item.IevGuild]));
        var ack = new PacketReader(x.H.World.Last(Msg.MW_ADDITEMRESULT_ACK)!);
        Assert.Equal((Bob, x.B.Key), (ack.ReadUInt32(), ack.ReadUInt32()));
        ack.ReadByte(); ack.ReadByte(); ack.ReadUInt16(); ack.ReadUInt32();
        Assert.Equal((byte)0, ack.ReadByte());
        Assert.Equal((byte)MonItemTakeResult.Success, ack.ReadByte());

        // a failed receiver puts the item back on the corpse
        var res = new PacketWriter(Msg.MW_ADDITEMRESULT_REQ);
        res.WriteUInt32(Bob); res.WriteUInt32(x.B.Key); res.WriteByte(1); res.WriteUInt16(0); res.WriteUInt32(x.Mon.Id); res.WriteByte(0);
        res.WriteByte((byte)MonItemTakeResult.FullInven);
        await x.H.Service.DispatchWorldAsync(res.ToArray());
        Assert.Equal((byte)MonItemTakeResult.FullInven, Take(x.Cb));
        Assert.Contains(x.Item, x.Mon.CorpseInven.Items);
        Assert.Empty(x.Mon.PendingItems);
    }

    [Fact]
    public async Task Order_ReceiverGone_AnswersNotFound_AndAnUnknownItemIsNotAnswered()
    {
        var x = await Open(Order, cid: false);
        await x.H.Service.DispatchWorldAsync(OrderReq(Bob, x.B.Key + 1, x.Mon.Id, Blob(0)));   // wrong key
        var ack = new PacketReader(x.H.World.Last(Msg.MW_ADDITEMRESULT_ACK)!);
        ack.ReadUInt32(); ack.ReadUInt32(); ack.ReadByte(); ack.ReadByte(); ack.ReadUInt16(); ack.ReadUInt32(); ack.ReadByte();
        Assert.Equal((byte)MonItemTakeResult.NotFound, ack.ReadByte());

        x.H.World.Clear();
        var bad = Blob(0); bad[9] = 0xFF; bad[10] = 0xFF;                                      // template 0xFFFF: C++ CreateItem gives NULL
        await x.H.Service.DispatchWorldAsync(OrderReq(Bob, x.B.Key, x.Mon.Id, bad));
        Assert.False(x.H.World.Has(Msg.MW_ADDITEMRESULT_ACK));
        Assert.Empty(x.Bob.FindInven(0xFF)!.Items);
    }

    [Fact]
    public async Task Order_OnlyTheTakerNear_IsAFreeTake()   // a guard: the old code took freely too
    {
        var x = await Open(Order, cid: false);
        x.Bob.PartyId = 8;
        await x.H.Service.DispatchClientAsync(x.A, MapTestHarness.MonItemTakeReq(x.Mon.Id, 0));
        Assert.False(x.H.World.Has(Msg.MW_PARTYORDERTAKEITEM_ACK));
        Assert.Contains(x.Ann.FindInven(0xFF)!.Items, i => i.TemplateId == Loot);
        Assert.Equal((byte)MonItemTakeResult.Success, Take(x.Ca));
    }

    [Fact]
    public async Task Order_Success_SettlesThePendingItem_EvenWithoutThePlayer()
    {
        var x = await Open(Order);
        await x.H.Service.DispatchClientAsync(x.A, MapTestHarness.MonItemTakeReq(x.Mon.Id, 0));
        x.Ca.Clear(); x.Cb.Clear();
        await x.H.Service.DispatchWorldAsync(ResultReq(Bob, x.B.Key, x.Mon.Id, 0, MonItemTakeResult.Success));
        Assert.Empty(x.Mon.PendingItems);
        Assert.DoesNotContain(x.Item, x.Mon.CorpseInven.Items);
        Assert.True(x.Cb.Has(Msg.CS_GETITEM_ACK));
        Assert.Equal((byte)MonItemTakeResult.Success, Take(x.Cb));

        // the receiver logged out: the pending item is still settled, back on the corpse for a failure
        var y = await Open(Order);
        await y.H.Service.DispatchClientAsync(y.A, MapTestHarness.MonItemTakeReq(y.Mon.Id, 0));
        await y.H.Service.DispatchWorldAsync(ResultReq(Bob, y.B.Key + 1, y.Mon.Id, 0, MonItemTakeResult.NotFound));
        Assert.Empty(y.Mon.PendingItems);
        Assert.Contains(y.Item, y.Mon.CorpseInven.Items);
    }

    [Fact]
    public async Task MapItemCodec_FollowsTheCppLayout()
    {
        var x = await Open(Order);
        x.Item.ItemSlot = 3;
        await x.H.Service.DispatchClientAsync(x.A, MapTestHarness.MonItemTakeReq(x.Mon.Id, 3));
        var r = new PacketReader(x.H.World.Last(Msg.MW_PARTYORDERTAKEITEM_ACK)!);
        r.ReadUInt32(); r.ReadUInt32(); r.ReadUInt16(); r.ReadByte(); r.ReadByte(); r.ReadUInt16(); r.ReadUInt32(); r.ReadUInt16();
        int n = r.ReadByte(); for (int i = 0; i < n; i++) r.ReadUInt32();
        var blob = r.ReadRemaining().ToArray();
        Assert.Equal(60, blob.Length);              // no magic
        Assert.Equal(3, blob[8]);                   // bItemID right after the int64 dlID
        Assert.Equal(7, blob[8 + 1 + 2 + 1 + 1 + 2]);   // IEV_COMPANION after wMoggItemID
        Assert.Equal(8, blob[55]);                  // IEV_CUSTOMTEX after IEV_GUILD (9), just before the magic count
        Assert.Equal(9, blob[51]);
        Assert.Equal(0, blob[59]);
    }

    [Fact]
    public async Task Chief_TakeAll_GivesTheItemToTheChief()
    {
        var x = await Open(Chief);
        await x.H.Service.DispatchClientAsync(x.A, new PacketWriter(Msg.CS_MONITEMTAKEALL_REQ).WriteUInt32(x.Mon.Id).ToArray());
        Assert.Contains(x.Bob.FindInven(0xFF)!.Items, i => i.TemplateId == Loot);
        Assert.Empty(x.Ann.FindInven(0xFF)!.Items);
        Assert.Single(x.Ca.WithId(Msg.CS_MONITEMLIST_ACK));
        Assert.Single(x.Ca.WithId(Msg.CS_MONITEMTAKE_ACK));
    }

    [Fact]
    public async Task Hunter_TheTopHateMemberCanTake()
    {
        var x = await Open(2, cid: false);
        x.Mon.AddAggro(Bob, 2, 1, 1, 100);
        await x.H.Service.DispatchClientAsync(x.B, MapTestHarness.MonItemTakeReq(x.Mon.Id, 0));
        Assert.Equal((byte)MonItemTakeResult.Success, Take(x.Cb));
        Assert.Contains(x.Bob.FindInven(0xFF)!.Items, i => i.TemplateId == Loot);
    }
}
