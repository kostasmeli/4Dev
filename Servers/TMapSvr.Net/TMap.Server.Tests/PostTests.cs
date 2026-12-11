using TMap.Data;
using TMap.Protocol;
using TMap.Server.Map;
using Xunit;

namespace TMap.Server.Tests;

/// <summary>An in-memory mailbox with the stored procedures' contracts (TPostCanSend / TSavePost / TPostView /
/// TPostDelete / TPostGetItem / TPostBillsUpdate, as read from the live DB).</summary>
internal sealed class FakePostStore : IPostStore
{
    public sealed class Mail
    {
        public uint Id, SendId, CharId; public string Sender = "", Target = "", Title = "", Message = "";
        public byte Type, Read; public uint Gold, Silver, Cooper; public long Time;
        public List<ItemSaveData> Items = new();
    }

    public readonly Dictionary<string, uint> Chars = new();
    public readonly List<Mail> Mails = new();
    public int FailSave;
    public bool FailItem;
    private uint _next = 100;

    public Task<(int, uint)> PostCanSendAsync(string sender, string target, byte type)
        => Task.FromResult(Chars.TryGetValue(target, out var id)
            ? (type < 3 && Mails.Count(m => m.CharId == id) >= 20 ? 6 : 0, id)
            : (1, 0u));

    public Task<(int, uint, uint)> SavePostAsync(uint sendId, uint recvId, string target, string sender, string title,
        string message, byte read, byte type, uint gold, uint silver, uint cooper, long timeRecv)
    {
        if (FailSave != 0) return Task.FromResult((FailSave, 0u, 0u));
        var m = new Mail { Id = ++_next, SendId = sendId, CharId = recvId, Target = target, Sender = sender, Title = title,
            Message = message, Read = read, Type = type, Gold = gold, Silver = silver, Cooper = cooper, Time = timeRecv };
        Mails.Add(m);
        return Task.FromResult((0, m.Id, recvId));
    }

    public Task SavePostItemAsync(uint recvId, ItemSaveData item)
    {
        if (FailItem) throw new InvalidOperationException("item save failed");
        Mails.Single(m => m.Id == item.StorageId).Items.Add(item);
        return Task.CompletedTask;
    }

    public Task<(ushort, ushort, uint)> PostInfoAsync(uint charId, ushort page)
    {
        var mine = Mails.Where(m => m.CharId == charId).ToList();
        return Task.FromResult(((ushort)mine.Count, (ushort)mine.Count(m => m.Read == 0), mine.Count == 0 ? 0u : mine.Max(m => m.Id)));
    }

    public Task<List<PostListRow>> PostListAsync(uint charId, uint beginId)
        => Task.FromResult(Mails.Where(m => m.CharId == charId && m.Id <= beginId).OrderByDescending(m => m.Id)
            .Select(m => new PostListRow(m.Id, m.Read, m.Type, m.Sender, m.Title, m.Time, (byte)(m.Items.Count > 0 ? 1 : 0))).ToList());

    public Task<PostViewData> PostViewAsync(uint charId, uint postId)
    {
        var m = Mails.FirstOrDefault(x => x.CharId == charId && x.Id == postId);
        return Task.FromResult(m is null
            ? new PostViewData(1, 0, 0, 0, 0, 0, 0, 0, 0, "", "", "", 0)
            : new PostViewData(0, (byte)m.Items.Count, m.SendId, m.Type, m.Read, m.Gold, m.Silver, m.Cooper, m.Time,
                m.Sender, m.Title, m.Message, (byte)(m.Items.Count > 0 ? 1 : 0)));
    }

    public Task<List<FullItemRow>> PostItemsAsync(uint charId, uint postId)
        => Task.FromResult(Mails.Single(m => m.Id == postId).Items.Select(i => new FullItemRow(StoragePost, postId,
            i.ItemSlot, i.TemplateId, i.Level, i.Count, i.GLevel, i.DuraMax, i.DuraCur, i.RefineCur, i.EndTime,
            i.GradeEffect, i.Magic, i.Value, i.Ext, i.Gem, i.MoggItemId, i.DlId)).ToList());

    private const byte StoragePost = 2;

    public Task<int> PostDeleteAsync(uint charId, uint postId)
    {
        var m = Mails.FirstOrDefault(x => x.CharId == charId && x.Id == postId);
        if (m is null) return Task.FromResult(0);
        if (m.Gold + m.Silver + m.Cooper > 0) return Task.FromResult(1);
        if (m.Items.Count > 0) return Task.FromResult(2);
        Mails.Remove(m);
        return Task.FromResult(0);
    }

    public Task PostGetItemAsync(uint charId, uint postId)
    {
        var m = Mails.Single(x => x.CharId == charId && x.Id == postId);
        m.Gold = m.Silver = m.Cooper = 0;
        m.Items.Clear();
        return Task.CompletedTask;
    }

    /// <summary>TPostBillsUpdate as the live proc does it: a return (3) turns the bill itself round to its sender —
    /// same id, items re-owned; a payment (4) mails the money to the sender and leaves the items in the bill for
    /// the payer to take. The name must match the receiver, unless empty (the system's expiry).</summary>
    public Task<PostBillResult> PostBillsUpdateAsync(uint postId, string charName, byte type)
    {
        var m = Mails.FirstOrDefault(x => x.Id == postId && x.Read == 0);
        if (m is null || (charName != "" && m.Target != charName)) return Task.FromResult(new PostBillResult(8, 0, "", "", ""));
        string sender = m.Sender, recver = m.Target;
        if (type == 3)
        {
            (m.CharId, m.SendId) = (m.SendId, m.CharId);
            (m.Sender, m.Target) = (recver, sender);
            m.Type = 3; m.Gold = m.Silver = m.Cooper = 0;
            return Task.FromResult(new PostBillResult(0, m.Id, recver, sender, m.Title));
        }
        var paid = new Mail { Id = ++_next, CharId = m.SendId, SendId = m.CharId, Sender = recver, Target = sender,
            Title = m.Title, Type = type, Gold = m.Gold, Silver = m.Silver, Cooper = m.Cooper, Time = m.Time };
        Mails.Add(paid);
        m.Gold = m.Silver = m.Cooper = 0; m.Read = 1;
        return Task.FromResult(new PostBillResult(0, paid.Id, recver, sender, m.Title));
    }

    public Task<List<(uint, long)>> PendingBillsAsync(uint sendId)
        => Task.FromResult(Mails.Where(m => m.SendId == sendId && m.Type == 2 && m.Read == 0).Select(m => (m.Id, m.Time)).ToList());
}

/// <summary>Mail, the map's half: C++ OnCS_POST*_REQ and their DM_POST* database steps.</summary>
public class PostTests
{
    private const ushort Sword = 7001;

    private static async Task<(MapTestHarness h, FakePostStore db, ClientSession s1, FakeClientChannel c1, Character a,
        ClientSession s2, FakeClientChannel c2, Character b)> Setup()
    {
        var t = new TemplateStore();
        t.Items[Sword] = new ItemTemplate(Sword, 0, new float[4], Type: 1, IsSell: 5 /* ITEMTRADE_DEAL | ITEMTRADE_CABINET */);
        var h = new MapTestHarness(t);
        var db = new FakePostStore();
        h.Service.PostStore = db;
        h.Service.UnixNow = () => 1_000_000;
        var a = new Character { CharId = 1, Name = "Alice", MaxHp = 100, Hp = 100 };
        var bag = new Inven { InvenId = 0 };
        bag.Items.Add(new Item { ItemSlot = 3, TemplateId = Sword, Template = t.Items[Sword], Count = 1 });
        a.Invens.Add(bag);
        var (s1, c1) = await h.EnterAsync(1, 1, 1, name: "Alice", preSeeded: a);
        var b = new Character { CharId = 2, Name = "Bob", MaxHp = 100, Hp = 100 };
        b.Invens.Add(new Inven { InvenId = 0 });
        var (s2, c2) = await h.EnterAsync(2, 2, 2, name: "Bob", preSeeded: b);
        a.Name = "Alice"; b.Name = "Bob";
        a.Gold = 0; a.Silver = 5; a.Cooper = 0;                       // 5000 copper
        db.Chars["Alice"] = 1; db.Chars["Bob"] = 2;
        c1.Clear(); c2.Clear();
        return (h, db, s1, c1, a, s2, c2, b);
    }

    [Fact]
    public async Task Login_SendsTheUnreadMailNotice_AfterTheCompanionList()
    {
        var h = new MapTestHarness(new TemplateStore());
        var db = new FakePostStore();
        db.Mails.Add(new FakePostStore.Mail { Id = 1, CharId = 2, Read = 1 });
        db.Mails.Add(new FakePostStore.Mail { Id = 2, CharId = 2, Read = 0 });
        db.Mails.Add(new FakePostStore.Mail { Id = 3, CharId = 2, Read = 0 });
        h.Service.PostStore = db;
        var (s, c) = await h.EnterAsync(2, 2, 2, name: "Bob", preSeeded: new Character { CharId = 2, Name = "Bob" });

        var r = new PacketReader(c.Last(Msg.CS_POSTINFO_ACK)!);
        Assert.Equal(((ushort)3, (ushort)2), (r.ReadUInt16(), r.ReadUInt16()));
        Assert.Equal(0, r.Remaining);
        Assert.Equal(((ushort)3, (ushort)2), (s.Char!.PostTotal, s.Char.PostNotRead));
        var order = c.Sent.Select(p => new PacketReader(p).Id).ToList();
        Assert.True(order.IndexOf(Msg.CS_COMPANIONLIST_ACK) >= 0 && order.IndexOf(Msg.CS_COMPANIONLIST_ACK) < order.IndexOf(Msg.CS_POSTINFO_ACK));
        Assert.True(order.IndexOf(Msg.CS_POSTINFO_ACK) < order.IndexOf(Msg.CS_PROTECTEDLIST_ACK));
    }

    [Fact]
    public async Task Login_WithNoMail_SendsZeroCounts_AndATutorialRunNone()
    {
        var h = new MapTestHarness(new TemplateStore());
        var db = new FakePostStore();
        db.Mails.Add(new FakePostStore.Mail { Id = 1, CharId = 3, Read = 0 });
        h.Service.PostStore = db;
        var (_, c) = await h.EnterAsync(2, 2, 2, name: "Bob", preSeeded: new Character { CharId = 2, Name = "Bob" });
        var r = new PacketReader(c.Last(Msg.CS_POSTINFO_ACK)!);
        Assert.Equal(((ushort)0, (ushort)0), (r.ReadUInt16(), r.ReadUInt16()));

        var (_, c3) = await h.EnterAsync(3, 3, 3, name: "Cy", preSeeded: new Character { CharId = 3, Name = "Cy", StartAct = 1, MapId = 2010 });
        var t = new PacketReader(c3.Last(Msg.CS_POSTINFO_ACK)!);
        Assert.Equal(((ushort)0, (ushort)0), (t.ReadUInt16(), t.ReadUInt16()));

        // start act 2 is only ProtectTutorial: its mail is counted
        db.Mails.Add(new FakePostStore.Mail { Id = 2, CharId = 4, Read = 0 });
        var (_, c4) = await h.EnterAsync(4, 4, 4, name: "Di", preSeeded: new Character { CharId = 4, Name = "Di", StartAct = 2 });
        var u = new PacketReader(c4.Last(Msg.CS_POSTINFO_ACK)!);
        Assert.Equal(((ushort)1, (ushort)1), (u.ReadUInt16(), u.ReadUInt16()));
    }

    [Fact]
    public async Task AMainChange_CountsTheMailAgain_AndTheWorldsCharInfoTellsTheClient()
    {
        var h = new MapTestHarness(new TemplateStore());
        await h.Service.OnWorldConnectedAsync();
        var db = new FakePostStore();
        h.Service.PostStore = db;
        var (s, c) = await h.EnterAsync(2, 2, 2, name: "Bob", preSeeded: new Character { CharId = 2, Name = "Bob" });
        db.Mails.Add(new FakePostStore.Mail { Id = 9, CharId = 2, Read = 0 });   // arrived while it was on another channel

        await h.Service.DispatchWorldAsync(MapTestHarness.EnterSvrReq(2, 2, dbLoad: 1));
        c.Clear();
        await h.Service.DispatchWorldAsync(MapTestHarness.CharInfoReq(2, 2));

        var r = new PacketReader(c.Last(Msg.CS_POSTINFO_ACK)!);
        Assert.Equal(((ushort)1, (ushort)1), (r.ReadUInt16(), r.ReadUInt16()));
    }

    private static byte[] Send(string to, string title, byte type, uint cooper = 0, byte inven = 0xFC, byte slot = 0xFF)
    {
        var w = new PacketWriter(Msg.CS_POSTSEND_REQ);
        w.WriteString(to); w.WriteString(title); w.WriteString("hello"); w.WriteByte(type);
        w.WriteUInt32(0); w.WriteUInt32(0); w.WriteUInt32(cooper); w.WriteByte(inven); w.WriteByte(slot);
        return w.ToArray();
    }

    private static byte[] Id(ushort msg, uint postId, params byte[] extra)
    {
        var w = new PacketWriter(msg);
        w.WriteUInt32(postId);
        foreach (var b in extra) w.WriteByte(b);
        return w.ToArray();
    }

    private static byte Result(FakeClientChannel c, ushort ack) => new PacketReader(c.Last(ack)!).ReadByte();

    /// <summary>A mail from Alice to Bob already in the store (sending is a journaled operation: PostPersistenceTests).</summary>
    private static uint Seed(FakePostStore db, string title, byte type, uint cooper, bool item = false)
    {
        var mail = new FakePostStore.Mail { Id = 500 + (uint)db.Mails.Count, SendId = 1, CharId = 2, Sender = "Alice", Target = "Bob", Title = title, Type = type, Cooper = cooper, Time = 1_000_000 };
        if (item) mail.Items.Add(new ItemSaveData(900, 2, mail.Id, 0, Sword, 1, 1, 0, 0, 0, 0, 0, 0, new byte[6], new ushort[6], new uint[6], 0, 0));
        db.Mails.Add(mail);
        return mail.Id;
    }

    // ================= send =================

    [Theory]
    [InlineData("Nobody", "Hi", 1)]    // POST_NORECEIVER
    [InlineData("Alice", "Hi", 14)]    // POST_SAMEACCOUNT
    [InlineData("Bob", "", 5)]         // POST_NOTITLE
    public async Task TheSendGates(string to, string title, byte expected)
    {
        var (h, db, s1, c1, a, _, _, _) = await Setup();

        await h.Service.DispatchClientAsync(s1, Send(to, title, 0));

        Assert.Equal(expected, Result(c1, Msg.CS_POSTSEND_ACK));
        Assert.Empty(db.Mails);
        Assert.Equal(5000, a.MoneyTotal);
    }

    [Fact]
    public async Task NotEnoughForThePostage_Refuses()
    {
        var (h, db, s1, c1, a, _, _, _) = await Setup();
        a.Silver = 0; a.Cooper = 50;

        await h.Service.DispatchClientAsync(s1, Send("Bob", "Hi", 0));

        Assert.Equal(3, Result(c1, Msg.CS_POSTSEND_ACK));            // POST_NEEDMONEY
        Assert.Empty(db.Mails);
    }

    [Fact]
    public async Task ABillWithoutAnItem_Refuses()
    {
        var (h, db, s1, c1, _, _, _, _) = await Setup();

        await h.Service.DispatchClientAsync(s1, Send("Bob", "Pay me", 2 /* POST_BILLS */, cooper: 500));

        Assert.Equal(4, Result(c1, Msg.CS_POSTSEND_ACK));            // POST_NEEDITEM
    }

    // ===== read, take, delete =================

    [Fact]
    public async Task TakingFromAMailThatIsNotOpen_IsNotFound()
    {
        var (h, _, _, _, _, s2, c2, _) = await Setup();

        await h.Service.DispatchClientAsync(s2, Id(Msg.CS_POSTGETITEM_REQ, 999));

        Assert.Equal(8, Result(c2, Msg.CS_POSTGETITEM_ACK));          // POST_NOTFOUND
    }

    [Fact]
    public async Task AMailStillHoldingMoney_CannotBeDeleted()
    {
        var (h, db, _, _, _, s2, c2, _) = await Setup();
        uint id = Seed(db, "Cash", 0, cooper: 700);

        await h.Service.DispatchClientAsync(s2, Id(Msg.CS_POSTDEL_REQ, id));

        Assert.Equal(0u, new PacketReader(c2.Last(Msg.CS_POSTDEL_ACK)!).ReadUInt32());   // refused ⇒ id 0
        Assert.Single(db.Mails);
    }

    // ================= bills =================

    [Fact]
    public async Task ReturningABill_SendsTheItemBack()
    {
        var (h, db, _, _, _, s2, c2, _) = await Setup();
        uint id = Seed(db, "Pay me", 2, cooper: 800, item: true);
        await h.Service.DispatchClientAsync(s2, Id(Msg.CS_POSTVIEW_REQ, id));

        await h.Service.DispatchClientAsync(s2, Id(Msg.CS_POSTRETURN_REQ, id, 0 /* return */));

        Assert.Equal(id, new PacketReader(c2.Last(Msg.CS_POSTDEL_ACK)!).ReadUInt32());
        var back = db.Mails.Single(m => m.Id == id);                   // the same mail, turned round
        Assert.Equal(3, back.Type);                                    // POST_RETURN
        Assert.Equal(1u, back.CharId);                                 // now Alice's
        Assert.Single(back.Items);
    }
}
