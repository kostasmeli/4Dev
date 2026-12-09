using TWorld.Data;
using TWorld.Protocol;
using TWorld.Server.World;
using Xunit;

namespace TWorld.Server.Tests;

/// <summary>Hiring a mercenary (issue #70) is saved in one SQL transaction before memory changes or the client is told.</summary>
public class TacticsHireTests
{
    /// <summary>Records what the guild looked like when the hire reached SQL: it must still be untouched then.</summary>
    private sealed class FakeStore(Guild guild, bool fail) : IGuildTacticsStore
    {
        public GuildTacticsHire? Hire;
        public (uint Gold, uint Silver, uint Cooper) TreasuryAtCall;
        public uint UseableAtCall;
        public int TacticsAtCall;
        public Task HireTacticsAsync(GuildTacticsHire hire, CancellationToken ct = default)
        {
            Hire = hire;
            TreasuryAtCall = (guild.Gold, guild.Silver, guild.Cooper); UseableAtCall = guild.PvPUseablePoint; TacticsAtCall = guild.Tactics.Count;
            return fail ? throw new IOException("injected TGuildTacticsAdd failure") : Task.CompletedTask;
        }
        public Task SaveGuildPointRewardAsync(uint guildId, uint point, string name, uint total, uint useable, CancellationToken ct = default) => Task.CompletedTask;
        public Task<uint> TacticsDelAsync(uint charId, CancellationToken ct = default) => Task.FromResult(0u);
        public Task WantedDelAsync(uint guildId, CancellationToken ct = default) => Task.CompletedTask;
        public Task TacticsWantedDelAsync(uint id, CancellationToken ct = default) => Task.CompletedTask;
    }

    private static Guild Setup(WorldTestHost host, TcpTestClient client)
    {
        CastleTests.Connect(client);
        CastleTests.EnterChar(client, 30, 11);
        CastleTests.EnterChar(client, 31, 22);
        var chief = host.State.Characters[30]; var merc = host.State.Characters[31];
        chief.Name = "Chief"; merc.Name = "Merc";
        host.State.CharactersByName["Chief"] = chief; host.State.CharactersByName["Merc"] = merc;
        var guild = new Guild
        {
            Id = 10, Chief = 30, Name = "Knights", Country = (byte)Contry.Craxion, LevelChart = new GuildLevel { TacticsCnt = 2 },
            PvPUseablePoint = 100, PvPTotalPoint = 100, PvPMonthPoint = 100, Gold = 1, Silver = 50, Cooper = 7,
        };
        guild.Members[30] = new GuildMember { CharId = 30, OnlineChar = chief };
        host.State.Guilds[10] = guild; chief.Guild = guild;
        return guild;
    }

    private static PacketWriter Answer() => new PacketWriter(Msg.MW_GUILDTACTICSANSWER_ACK).WriteUInt32(31).WriteUInt32(22)
        .WriteByte(Ask.Yes).WriteString("Chief").WriteByte(3).WriteUInt32(40).WriteUInt32(0).WriteUInt32(20).WriteUInt32(5);

    private static List<PacketReader> Drain(TcpTestClient client)
    {
        var list = new List<PacketReader>();
        try { while (true) list.Add(client.Receive(TimeSpan.FromMilliseconds(400))); }
        catch (IOException) { }
        return list;
    }

    private static GuildResult ResultOf(PacketReader r) { r.ReadUInt32(); r.ReadUInt32(); return (GuildResult)r.ReadByte(); }

    private static void AssertHireSavedBeforeStateChanged(FakeStore store)
    {
        // CalcMoney: cooper + silver * 1000 + gold * 1000000, so 20 silver 5 cooper = 20005.
        Assert.Equal(40u, store.Hire!.Point); Assert.Equal(20005L, store.Hire.Money);
        Assert.Equal(60u, store.Hire.PvpUseable);
        Assert.Equal((1u, 30u, 2u), (store.Hire.Gold, store.Hire.Silver, store.Hire.Cooper));
        Assert.Equal((1u, 50u, 7u), store.TreasuryAtCall);
        Assert.Equal(100u, store.UseableAtCall);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Answer_SavesHireBeforeChangingState(bool fail)
    {
        await using var host = new WorldTestHost(); using var client = await host.ConnectAsync();
        var guild = Setup(host, client);
        var store = new FakeStore(guild, fail); host.Service.GuildTacticsStore = store;
        client.Send(Answer());

        var r = client.Receive(TimeSpan.FromSeconds(5));
        Assert.Equal(Msg.MW_GUILDTACTICSANSWER_REQ, r.Id);
        Assert.Equal(fail ? GuildResult.Fail : GuildResult.Success, ResultOf(r));
        Assert.Equal(Msg.MW_GUILDTACTICSANSWER_REQ, client.Receive(TimeSpan.FromSeconds(5)).Id);

        AssertHireSavedBeforeStateChanged(store);
        Assert.Equal(0, store.TacticsAtCall);
        if (fail)
        {
            Assert.Equal((1u, 50u, 7u), (guild.Gold, guild.Silver, guild.Cooper));
            Assert.Equal(100u, guild.PvPUseablePoint);
            Assert.Empty(guild.Tactics);
            Assert.False(host.State.CharTactics.ContainsKey(31));
        }
        else
        {
            Assert.Equal((1u, 30u, 2u), (guild.Gold, guild.Silver, guild.Cooper));
            Assert.Equal(60u, guild.PvPUseablePoint);
            Assert.True(guild.Tactics.ContainsKey(31));
            Assert.Equal(10u, host.State.CharTactics[31]);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RenewedContract_OldOneStaysOnFailure_AndIsPaidOutAndReplacedOnSuccess(bool fail)
    {
        await using var host = new WorldTestHost(); using var client = await host.ConnectAsync();
        var guild = Setup(host, client);
        var old = new TacticsMember { CharId = 31, Name = "Merc", Level = 20, RewardPoint = 5, RewardMoney = 100, Day = 1, EndTime = 1000, OnlineChar = host.State.Characters[31] };
        guild.Tactics[31] = old; host.State.CharTactics[31] = 10;
        host.State.Expired.Add(new ExpiredBuf((byte)ExpiredType.GuildTactics, 1000, 10, 31));
        var store = new FakeStore(guild, fail); host.Service.GuildTacticsStore = store;
        client.Send(Answer());

        var ids = Drain(client);
        var answer = ids.First(p => p.Id == Msg.MW_GUILDTACTICSANSWER_REQ);
        Assert.Equal(fail ? GuildResult.Fail : GuildResult.Success, ResultOf(answer));
        Assert.Equal(1, store.TacticsAtCall);                 // the old contract was still there when the hire was saved
        Assert.Equal((1u, 50u, 7u), store.TreasuryAtCall);
        Assert.Equal(1000 + 3 * 86400L, store.Hire!.EndTime);  // a renewal keeps the old end and adds the days
        var expiry = host.State.Expired.Where(e => e.Type == (byte)ExpiredType.GuildTactics && e.Value2 == 31).ToList();
        Assert.Single(expiry);
        if (fail)
        {
            Assert.Same(old, guild.Tactics[31]);
            Assert.Equal(10u, host.State.CharTactics[31]);
            Assert.Equal(1000L, expiry[0].TimeExpired);
            Assert.DoesNotContain(ids, p => p.Id == Msg.MW_GUILDTACTICSKICKOUT_REQ || p.Id == Msg.MW_WORLDPOSTSEND_REQ);
        }
        else
        {
            Assert.NotSame(old, guild.Tactics[31]);
            Assert.Equal(1000 + 3 * 86400L, guild.Tactics[31].EndTime);
            Assert.Equal(1000 + 3 * 86400L, expiry[0].TimeExpired);
            // Only the row delete is skipped on a renewal: the old contract is still paid out (mail) and the mercenary told.
            Assert.Contains(ids, p => p.Id == Msg.MW_WORLDPOSTSEND_REQ);
            Assert.Contains(ids, p => p.Id == Msg.MW_GUILDTACTICSKICKOUT_REQ);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task VolunteerApplication_SavesHireBeforeChangingState_AndTheChiefHearsAFailure(bool fail)
    {
        await using var host = new WorldTestHost(); using var client = await host.ConnectAsync();
        var guild = Setup(host, client);
        var ad = new GuildTacticsWanted { Id = 1, GuildId = 10, Point = 40, Silver = 20, Cooper = 5, Day = 3, Name = "Knights" };
        var app = new GuildTacticsWantedApp { CharId = 31, WantedGuildId = 10, WantedId = 1, Point = 40, Silver = 20, Cooper = 5, Day = 3, Level = 20, Name = "Merc" };
        ad.Apps[31] = app; host.State.TacticsWanted[1] = ad;
        var store = new FakeStore(guild, fail); host.Service.GuildTacticsStore = store;
        client.Send(new PacketWriter(Msg.MW_GUILDTACTICSREPLY_ACK).WriteUInt32(30).WriteUInt32(11).WriteUInt32(31).WriteByte(1));

        var replies = Drain(client).Where(p => p.Id == Msg.MW_GUILDTACTICSREPLY_REQ).ToList();
        Assert.NotEmpty(replies);
        var results = new List<(uint Char, GuildResult Result)>();
        foreach (var p in replies) { uint c = p.ReadUInt32(); p.ReadUInt32(); results.Add((c, (GuildResult)p.ReadByte())); }
        AssertHireSavedBeforeStateChanged(store);
        Assert.Equal(0, store.TacticsAtCall);
        if (fail)
        {
            Assert.Equal((30u, GuildResult.Fail), results[0]);   // the chief is told it failed; the mercenary is not told of a hire
            Assert.DoesNotContain(results, x => x.Result == GuildResult.Success);
            Assert.Equal((1u, 50u, 7u), (guild.Gold, guild.Silver, guild.Cooper));
            Assert.Equal(100u, guild.PvPUseablePoint);
            Assert.Empty(guild.Tactics);
            Assert.Same(app, ad.Apps[31]);
        }
        else
        {
            Assert.Contains(results, x => x.Char == 30 && x.Result == GuildResult.Success);
            Assert.Equal((1u, 30u, 2u), (guild.Gold, guild.Silver, guild.Cooper));
            Assert.Equal(60u, guild.PvPUseablePoint);
            Assert.True(guild.Tactics.ContainsKey(31));
            Assert.False(ad.Apps.ContainsKey(31));
        }
    }
}
