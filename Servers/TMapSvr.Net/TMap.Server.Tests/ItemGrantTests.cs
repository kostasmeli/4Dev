using TMap.Data;
using TMap.Protocol;
using TMap.Server.Map;
using Xunit;

namespace TMap.Server.Tests;

/// <summary>The GM item grant (MW_CMITEMGRANT_REQ): every legal value is accepted, every illegal one rejected without a mail, the mailed
/// item has the requested fields and the template's durability, and one audit row is written for success and for each failure.</summary>
public class ItemGrantTests
{
    private const uint Bob = 2, Manager = 77;
    private const ushort Weapon = 1000, Potion = 1001, Cloak = 1002, Costume = 1003;
    private const byte KindWeapon = 1, KindPotion = 7, KindBack = 19;   // IkBack = cloak
    private const byte Success = 0, Target = 1, InvalidItem = 2, InvalidValue = 3, MailFailed = 4;

    /// <summary>The fields of one grant; <see cref="Legal"/> is a grant every rule accepts.</summary>
    public sealed record Grant(ushort Item, byte Count, byte Level, byte Glow, byte Gem, byte Refine, byte[] Magic, ushort[] Value)
    {
        public static Grant Legal => new(Weapon, 1, 24, 10, 3, 5, new byte[] { 1, 3, 0, 0, 0, 0 }, new ushort[] { 133, 100, 0, 0, 0, 0 });
    }

    private sealed record Setup(MapTestHarness H, FakeGmStore Db, FakePostStore Post, FakeClientChannel Cb, TemplateStore T);

    private static async Task<Setup> Open()
    {
        var t = new TemplateStore();
        t.Items[Weapon] = new ItemTemplate(Weapon, 5, new[] { 1f, 0f, 0f, 0f }, Type: 1, Kind: KindWeapon, Stack: 1, CanGrade: 1, CanMagic: 1, DuraMax: 500);
        t.Items[Potion] = new ItemTemplate(Potion, 0, new[] { 1f, 0f, 0f, 0f }, Type: 7, Kind: KindPotion, Stack: 50);
        t.Items[Cloak] = new ItemTemplate(Cloak, 0, new[] { 1f, 0f, 0f, 0f }, Type: 2, Kind: KindBack, Stack: 1, CanGrade: 1, CanMagic: 1, DuraMax: 100);
        t.Items[Costume] = new ItemTemplate(Costume, 0, new[] { 1f, 0f, 0f, 0f }, Type: 17, Kind: KindWeapon, Stack: 1, CanGrade: 1, CanMagic: 1, DuraMax: 100);
        // Options 1 and 2 share exclusion group 1; 3 is group 2; 4 is a gem/upgrade-blocking kind (OptionKind); 5 fits only kind 2; 6 fits kind 19.
        void Magic(byte id, uint kinds, byte excl = 0, byte optionKind = 0)
        {
            var m = new MagicTemplate(id, 0, 12, Kind: kinds, ExclIndex: excl, OptionKind: optionKind, RareBound: 133, MaxBound: 100, MinLevel: 1);
            t.Magics[id] = m;
            for (byte k = 1; k < 26; k++)
                if ((kinds & (1u << (k - 1))) != 0)
                {
                    if (!t.MagicsByKind.TryGetValue(k, out var list)) t.MagicsByKind[k] = list = new();
                    list.Add(m);
                }
        }
        Magic(1, 1, excl: 1); Magic(2, 1, excl: 1); Magic(7, 1); Magic(8, 1); Magic(9, 1); Magic(10, 1); Magic(3, 1, excl: 2); Magic(4, 1, optionKind: 1); Magic(5, 2); Magic(6, 1u << (KindBack - 1));
        for (int i = 0; i < 24; i++) t.ItemGradeProb[i] = 100;                  // the live chart: every level below 24 can be upgraded
        var h = new MapTestHarness(t);
        var db = new FakeGmStore(); var post = new FakePostStore();
        h.Service.GmStore = db; h.Service.PostStore = post;
        var (_, cb) = await h.EnterAsync(Bob, 12, 22, name: "Bob", x: 104, z: 100,
            preSeeded: new Character { CharId = Bob, Name = "Bob", Level = 20, Country = 1, MaxHp = 100, Hp = 100 });
        h.World.Clear(); cb.Clear();
        return new Setup(h, db, post, cb, t);
    }

    private static async Task<byte> Send(Setup x, Grant g, uint charId = Bob, string title = "Hello", string msg = "Enjoy")
    {
        var w = new PacketWriter(Msg.MW_CMITEMGRANT_REQ).WriteUInt32(charId).WriteUInt32(Manager).WriteString("gm1").WriteString("Bob")
            .WriteUInt16(g.Item).WriteByte(g.Count).WriteByte(g.Level).WriteByte(g.Glow).WriteByte(g.Gem).WriteByte(g.Refine);
        foreach (var m in g.Magic) w.WriteByte(m);
        foreach (var v in g.Value) w.WriteUInt16(v);
        w.WriteString(title).WriteString(msg);
        await x.H.Service.DispatchWorldAsync(w.ToArray());
        Assert.True(await x.Db.Written.WaitAsync(TimeSpan.FromSeconds(5)));   // the audit write runs on the DB lane
        var ack = new PacketReader(x.H.World.Last(Msg.MW_CMITEMGRANT_ACK)!);
        byte result = ack.ReadByte();
        Assert.Equal(Manager, ack.ReadUInt32());
        var row = Assert.Single(x.Db.Grants);                                // one audit row per attempt, whatever the result
        Assert.Equal((result, "gm1", "Bob", g.Item), (row.Result, row.Operator, row.Target, row.ItemId));
        Assert.Equal(g.Magic, row.Magic);
        Assert.Equal(g.Value, row.Value);
        Assert.Equal((g.Count, g.Level, g.Glow, g.Gem, g.Refine), (row.Count, row.Level, row.GradeEffect, row.Gem, row.Refine));
        return result;
    }

    [Fact]
    public async Task ALegalGrant_IsMailedWithTheRequestedFields_AndTheTemplatesDurability()
    {
        var x = await Open();
        Assert.Equal(Success, await Send(x, Grant.Legal));

        var mail = Assert.Single(x.Post.Mails);
        Assert.Equal((Bob, (byte)1), (mail.CharId, mail.Type));                              // PostPackage
        Assert.EndsWith("Hello", mail.Title);                                               // (NetString prefixes a length)
        var item = Assert.Single(mail.Items);
        Assert.Equal((Weapon, (byte)24, (byte)10, (byte)3, (byte)5, (byte)1), (item.TemplateId, item.Level, item.GradeEffect, item.Gem, item.RefineCur, item.Count));
        Assert.Equal((500u, 500u), (item.DuraMax, item.DuraCur));
        Assert.Equal(new byte[] { 1, 3 }, item.Magic.Where(m => m != 0).ToArray());
        Assert.Equal(new ushort[] { 133, 100 }, item.Value.Where(v => v != 0).ToArray());
        var row = Assert.Single(x.Db.Grants);
        Assert.Equal((Bob, (byte)24, (byte)10, (byte)3, (byte)5), (row.CharId, row.Level, row.GradeEffect, row.Gem, row.Refine));
    }

    [Fact]
    public async Task AnEmptyTitle_FallsBackToTheDefault()
    {
        var x = await Open();
        Assert.Equal(Success, await Send(x, Grant.Legal, title: ""));
        Assert.EndsWith("GM delivery", Assert.Single(x.Post.Mails).Title);
    }

    public static IEnumerable<object[]> Legal() => new (string, Func<Grant, Grant>)[]
    {
        ("max stack", g => g with { Item = Potion, Level = 0, Glow = 0, Gem = 0, Refine = 0, Magic = new byte[6], Value = new ushort[6], Count = 50 }),
        ("no options", g => g with { Magic = new byte[6], Value = new ushort[6] }),
        ("gem 5", g => g with { Gem = 5 }),
        ("glow at level 17", g => g with { Level = 17, Glow = 39 }),
        ("glow on a costume below 17", g => g with { Item = Costume, Level = 0, Glow = 3, Gem = 0, Refine = 0 }),
        ("six options", g => g with { Magic = new byte[] { 1, 3, 7, 8, 9, 10 }, Value = new ushort[] { 1, 2, 3, 4, 5, 6 } }),
        ("an option that blocks upgrades, at level 0", g => g with { Level = 0, Glow = 0, Gem = 0, Magic = new byte[] { 4, 0, 0, 0, 0, 0 }, Value = new ushort[] { 1, 0, 0, 0, 0, 0 } }),
        ("value at the bound", g => g with { Value = new ushort[] { 133, 100, 0, 0, 0, 0 } }),
        ("cloak option, no glow", g => g with { Item = Cloak, Level = 0, Glow = 0, Gem = 0, Refine = 0, Magic = new byte[] { 6, 0, 0, 0, 0, 0 }, Value = new ushort[] { 5, 0, 0, 0, 0, 0 } }),
    }.Select(c => new object[] { c.Item1, c.Item2 });

    [Theory, MemberData(nameof(Legal))]
    public async Task ALegalCase_IsAccepted(string name, Func<Grant, Grant> change)
    {
        var x = await Open();
        Assert.True(Success == await Send(x, change(Grant.Legal)), name);
        Assert.Single(x.Post.Mails);
    }

    public static IEnumerable<object[]> Illegal() => new (string, Func<Grant, Grant>, byte)[]
    {
        ("unknown item", g => g with { Item = 9999 }, InvalidItem),
        ("count 0", g => g with { Count = 0 }, InvalidValue),
        ("count 2 on a non-stackable item", g => g with { Count = 2 }, InvalidValue),
        ("count above the stack", g => g with { Item = Potion, Level = 0, Glow = 0, Gem = 0, Refine = 0, Magic = new byte[6], Value = new ushort[6], Count = 51 }, InvalidValue),
        ("level 25", g => g with { Level = 25 }, InvalidValue),
        ("level on an item that cannot be graded", g => g with { Item = Potion, Glow = 0, Gem = 0, Refine = 0, Magic = new byte[6], Value = new ushort[6] }, InvalidItem),
        ("gem 6", g => g with { Gem = 6 }, InvalidValue),
        ("refine above the template's", g => g with { Refine = 6 }, InvalidValue),
        ("glow 40", g => g with { Glow = 40 }, InvalidValue),
        ("glow below level 17", g => g with { Level = 16 }, InvalidValue),
        ("glow on a cloak", g => g with { Item = Cloak, Gem = 0, Refine = 0, Magic = new byte[] { 6, 0, 0, 0, 0, 0 }, Value = new ushort[] { 5, 0, 0, 0, 0, 0 } }, InvalidItem),
        ("options on an item that takes none", g => g with { Item = Potion, Level = 0, Glow = 0, Gem = 0, Refine = 0, Count = 1 }, InvalidItem),
        ("unknown option", g => g with { Magic = new byte[] { 99, 0, 0, 0, 0, 0 }, Value = new ushort[] { 5, 0, 0, 0, 0, 0 } }, InvalidValue),
        ("option for another item kind", g => g with { Magic = new byte[] { 5, 0, 0, 0, 0, 0 }, Value = new ushort[] { 5, 0, 0, 0, 0, 0 } }, InvalidItem),
        ("value 0", g => g with { Value = new ushort[] { 0, 100, 0, 0, 0, 0 } }, InvalidValue),
        ("value above the bound", g => g with { Value = new ushort[] { 134, 100, 0, 0, 0, 0 } }, InvalidValue),
        ("duplicate option", g => g with { Magic = new byte[] { 1, 1, 0, 0, 0, 0 } }, InvalidValue),
        ("two options of one exclusion group", g => g with { Magic = new byte[] { 1, 2, 0, 0, 0, 0 } }, InvalidValue),
        ("a value in an empty slot", g => g with { Value = new ushort[] { 133, 100, 7, 0, 0, 0 } }, InvalidValue),
        ("an upgrade-blocking option on an upgraded item", g => g with { Magic = new byte[] { 4, 0, 0, 0, 0, 0 }, Value = new ushort[] { 1, 0, 0, 0, 0, 0 } }, InvalidValue),
    }.Select(c => new object[] { c.Item1, c.Item2, c.Item3 });

    [Theory, MemberData(nameof(Illegal))]
    public async Task AnIllegalCase_IsRejected_WithoutAMail_AndAudited(string name, Func<Grant, Grant> change, byte expected)
    {
        var x = await Open();
        Assert.True(expected == await Send(x, change(Grant.Legal)), name);
        Assert.Empty(x.Post.Mails);
    }

    [Fact]
    public async Task ALevelWhoseLowerStepHasNoGradeChance_IsRejected()
    {
        var x = await Open();
        x.T.ItemGradeProb[4] = 0;
        Assert.Equal(InvalidValue, await Send(x, Grant.Legal with { Level = 5, Glow = 0 }));
        Assert.Empty(x.Post.Mails);
    }

    [Theory]
    [InlineData(249, 0)] [InlineData(0, 2041)]
    public async Task ATooLongMailText_IsRejected(int title, int msg)
    {
        var x = await Open();
        Assert.Equal(InvalidValue, await Send(x, Grant.Legal, title: new string('t', title == 0 ? 5 : title), msg: new string('m', msg == 0 ? 5 : msg)));
        Assert.Empty(x.Post.Mails);
    }

    [Fact]
    public async Task TheLongestMailText_IsAccepted()
    {
        var x = await Open();
        Assert.Equal(Success, await Send(x, Grant.Legal, title: new string('t', 248), msg: new string('m', 2040)));
    }

    [Fact]
    public async Task AFailedItemSave_RemovesTheLetter_AndIsAnsweredWithMailFailed()
    {
        var x = await Open();
        x.Post.FailItem = true;
        Assert.Equal(MailFailed, await Send(x, Grant.Legal));
        Assert.Empty(x.Post.Mails);                                            // no empty package letter is left behind
        Assert.False(x.Cb.Has(Msg.CS_POSTRECV_ACK));
    }

    [Fact]
    public async Task ATargetNotHere_IsAnsweredWithTarget_AndAudited()
    {
        var x = await Open();
        Assert.Equal(Target, await Send(x, Grant.Legal, charId: 99));
        Assert.Empty(x.Post.Mails);
        Assert.Equal(99u, x.Db.Grants[0].CharId);
    }

    [Fact]
    public async Task AFailedMail_IsAnsweredWithMailFailed_AndAudited()
    {
        var x = await Open();
        x.Post.FailSave = 1;
        Assert.Equal(MailFailed, await Send(x, Grant.Legal));
        Assert.Empty(x.Post.Mails);
    }
}
