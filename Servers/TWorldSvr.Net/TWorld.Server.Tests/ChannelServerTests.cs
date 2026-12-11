using TWorld.Protocol;
using TWorld.Server.World;
using Xunit;

namespace TWorld.Server.Tests;

/// <summary>Issue #16, phase 1: several map servers, one per channel. The once-per-world jobs go to the server holding the default
/// channel, and a second CHECKMAIN while the main server is being replaced drops the character.</summary>
public class ChannelServerTests
{
    private const byte MapType = 4;

    private static void Connect(TcpTestClient client, byte serverId, params byte[] channels)
    {
        var c = new PacketWriter(Msg.MW_CONNECT_ACK);
        c.WriteUInt16((ushort)(MapType << 8 | serverId)); c.WriteByte((byte)channels.Length);
        foreach (var channel in channels) c.WriteByte(channel);
        client.Send(c);
    }

    [Fact]
    public async Task OncePerWorldJobsGoToTheLowestServerHoldingTheDefaultChannel_NeverABattleOrAnotherChannelServer()
    {
        await using var host = new WorldTestHost();
        using var ch2 = await host.ConnectAsync(); using var ch3 = await host.ConnectAsync();
        using var battle = await host.ConnectAsync(); using var ch1 = await host.ConnectAsync();
        Connect(ch2, 2, 2); Connect(ch3, 3, 3);
        Connect(battle, Proto.BowServerId, 1);                                 // a battle server, even announcing channel 1
        await host.SettleAsync();
        Assert.Null(host.State.FindJobMapSvr());

        Connect(ch1, 1, 1);
        await host.SettleAsync();
        Assert.Equal((byte?)1, host.State.FindJobMapSvr()?.ServerId);
    }

    [Fact]
    public async Task ASecondCheckMainDuringAMainChangeDropsTheCharacter()
    {
        const uint charId = 7, key = 0xBEEF;
        await using var host = new WorldTestHost();
        using var map = await host.ConnectAsync();
        Connect(map, 1, 1);
        var add = new PacketWriter(Msg.MW_ADDCHAR_ACK);
        add.WriteUInt32(charId); add.WriteUInt32(key); add.WriteUInt32(0x0100007F); add.WriteUInt16(5816); add.WriteUInt32(charId + 1000);
        map.Send(add);
        Assert.Equal(Msg.MW_ENTERSVR_REQ, map.Receive(TimeSpan.FromSeconds(5)).Id);
        await host.SettleAsync();

        host.State.Characters[charId].Save = false;                               // the new main has not loaded it yet
        var check = new PacketWriter(Msg.MW_CHECKMAIN_ACK);
        check.WriteUInt32(charId); check.WriteUInt32(key);
        map.Send(check);
        await host.SettleAsync();

        Assert.False(host.State.Characters.ContainsKey(charId));
    }
}
