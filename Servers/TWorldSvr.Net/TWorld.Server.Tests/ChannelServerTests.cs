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

    [Fact]
    public async Task ClosingACharacterTellsEveryMapItWasOn_AndTheOneItWasMovingTo()
    {
        const uint charId = 9, key = 0xCAFE;
        await using var host = new WorldTestHost();
        using var one = await host.ConnectAsync(); using var two = await host.ConnectAsync();
        Connect(one, 1, 1); Connect(two, 2, 2);
        var add = new PacketWriter(Msg.MW_ADDCHAR_ACK);
        add.WriteUInt32(charId); add.WriteUInt32(key); add.WriteUInt32(0x0100007F); add.WriteUInt16(5816); add.WriteUInt32(charId + 1000);
        one.Send(add);
        Assert.Equal(Msg.MW_ENTERSVR_REQ, one.Receive(TimeSpan.FromSeconds(5)).Id);
        await host.SettleAsync();
        var ch = host.State.Characters[charId];
        ch.Connections[2] = new CharConnection { ServerId = 2, Valid = true };             // a second connection (a main change in progress to server 2) ...
        ch.DeadCons.Add(1);                                                                 // ... and a dead one the world still owes a close
        ch.ChgMainId = 2;
        ch.Logout = true;

        var closed = new PacketWriter(Msg.MW_CLOSECHAR_ACK);
        closed.WriteUInt32(charId); closed.WriteUInt32(key);
        two.Send(closed);                                                                   // the map says the character left
        await host.SettleAsync();

        var invalid = two.Receive(TimeSpan.FromSeconds(5));                                 // C++ CloseChar: MW_INVALIDCHAR_REQ to the server it was changing to ...
        Assert.Equal(Msg.MW_INVALIDCHAR_REQ, invalid.Id);
        Assert.Equal((charId, key, (byte)1), (invalid.ReadUInt32(), invalid.ReadUInt32(), invalid.ReadByte()));
        var delTwo = two.Receive(TimeSpan.FromSeconds(5));                                  // ... MW_DELCHAR_REQ to each connection (not the main: no logout/save flags)
        Assert.Equal(Msg.MW_DELCHAR_REQ, delTwo.Id);
        Assert.Equal((charId, key, (byte)0, (byte)0), (delTwo.ReadUInt32(), delTwo.ReadUInt32(), delTwo.ReadByte(), delTwo.ReadByte()));
        var delOne = one.Receive(TimeSpan.FromSeconds(5));                                  // the dead connection and the live one are server 1, the main: logout and save
        Assert.Equal(Msg.MW_DELCHAR_REQ, delOne.Id);
        Assert.Equal((charId, key, (byte)1, (byte)1), (delOne.ReadUInt32(), delOne.ReadUInt32(), delOne.ReadByte(), delOne.ReadByte()));
        Assert.False(host.State.Characters.ContainsKey(charId));
    }
}
