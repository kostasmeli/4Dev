using TWorld.Data;
using TWorld.Protocol;
using TWorld.Server.World;
using Xunit;

namespace TWorld.Server.Tests;

/// <summary>Hiring a mercenary (issue #70) is saved in one SQL transaction before memory changes or the client is told.</summary>
public class TacticsHireTests
{
    private sealed class FakeStore(bool fail) : IGuildTacticsStore
    {
        public GuildTacticsHire? Hire;
        public Task HireTacticsAsync(GuildTacticsHire hire, CancellationToken ct = default)
        {
            Hire = hire;
            return fail ? throw new IOException("injected TGuildTacticsAdd failure") : Task.CompletedTask;
        }
    }

    private static Guild Setup(WorldTestHost host, TcpTestClient client)
    {
        CastleTests.Connect(client);
        CastleTests.EnterChar(client, 30, 11);
        CastleTests.EnterChar(client, 31, 22);
        var chief = host.State.Characters[30]; var merc = host.State.Characters[31];
        chief.Name = "Chief"; merc.Name = "Merc";
        host.State.CharactersByName["Chief"] = chief;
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Answer_SavesHireBeforeChangingState(bool fail)
    {
        await using var host = new WorldTestHost(); using var client = await host.ConnectAsync();
        var guild = Setup(host, client);
        var store = new FakeStore(fail); host.Service.GuildTacticsStore = store;
        client.Send(Answer());

        var r = client.Receive(TimeSpan.FromSeconds(5));
        Assert.Equal(Msg.MW_GUILDTACTICSANSWER_REQ, r.Id);
        r.ReadUInt32(); r.ReadUInt32();
        Assert.Equal(fail ? GuildResult.Fail : GuildResult.Success, (GuildResult)r.ReadByte());
        Assert.Equal(Msg.MW_GUILDTACTICSANSWER_REQ, client.Receive(TimeSpan.FromSeconds(5)).Id);

        // CalcMoney: cooper + silver * 1000 + gold * 1000000, so 20 silver 5 cooper = 20005.
        Assert.Equal(40u, store.Hire!.Point); Assert.Equal(20005L, store.Hire.Money);
        Assert.Equal(60u, store.Hire.PvpUseable);
        Assert.Equal((1u, 30u, 2u), (store.Hire.Gold, store.Hire.Silver, store.Hire.Cooper));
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
}
