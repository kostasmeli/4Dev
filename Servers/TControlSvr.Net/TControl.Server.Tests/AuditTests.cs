using TControl.Protocol;
using Xunit;
using Peer = TControl.Server.Tests.HappyCompatibilityTests.Peer;

namespace TControl.Server.Tests;

/// <summary>The GM audit trail (category <c>Audit</c>): an authorized relayed command is recorded with its operator; a refused one is not.</summary>
public class AuditTests
{
    [Fact]
    public async Task AuthorizedGmCommands_AreAuditedWithTheOperator()
    {
        await using var host = new ControlHarness();
        await using var map = await Peer.Connect(host, 1, Proto.SVRGRP_MAPSVR);
        await using var world = await Peer.Connect(host, 1, Proto.SVRGRP_WORLDSVR);
        using var client = await host.ConnectAsync(); ControlHarness.Login(client);
        string op = host.Service.State.Managers.Single().StrId;

        client.Send(new PacketWriter(Msg.CT_ANNOUNCEMENT_REQ).WriteUInt32(0).WriteString("Maintenance"));
        map.Read(Msg.CT_ANNOUNCEMENT_ACK);
        client.Send(new PacketWriter(Msg.CT_USERKICKOUT_REQ).WriteString("badguy"));
        map.Read(Msg.CT_USERKICKOUT_ACK);
        client.Send(new PacketWriter(Msg.CT_USERMOVE_REQ).WriteByte(1).WriteByte(1).WriteUInt16(7)
            .WriteFloat(1).WriteFloat(2).WriteFloat(3).WriteUInt16(1).WriteString("Alice"));
        world.Read(Msg.CT_USERMOVE_ACK);

        var say = host.Audit.Single(AuditEvents.Announcement).Properties;
        Assert.Equal(op, say["Operator"]); Assert.Equal("Maintenance", say["Message"]);
        var kick = host.Audit.Single(AuditEvents.Kick).Properties;
        Assert.Equal(op, kick["Operator"]); Assert.Equal("badguy", kick["Target"]);
        var move = host.Audit.Single(AuditEvents.Move).Properties;
        Assert.Equal("Alice", move["Target"]); Assert.Equal((ushort)7, move["Map"]);
    }

    [Fact]
    public async Task RefusedOrUnroutedGmCommands_AreNotAudited()
    {
        await using var host = new ControlHarness();
        using var anonymous = await host.ConnectAsync();
        anonymous.Send(new PacketWriter(Msg.CT_USERKICKOUT_REQ).WriteString("badguy"));
        Assert.Equal(Msg.CT_AUTHORITY_ACK, PacketHeader.ReadId(anonymous.Receive(ControlHarness.Timeout)));

        using var operatorClient = await host.ConnectAsync(); ControlHarness.Login(operatorClient);
        operatorClient.Send(new PacketWriter(Msg.CT_USERKICKOUT_REQ).WriteString("badguy"));   // no map server connected
        operatorClient.Send(new PacketWriter(Msg.CT_USERMOVE_REQ).WriteByte(1).WriteByte(1).WriteUInt16(7)
            .WriteFloat(1).WriteFloat(2).WriteFloat(3).WriteUInt16(1).WriteString("Alice"));    // no world server connected
        operatorClient.Send(new PacketWriter(Msg.CT_ANNOUNCEMENT_REQ).WriteUInt32(0).WriteString("nobody listens"));
        // A reply to a later request proves the earlier ones were dispatched, in order, on the batch task.
        operatorClient.Send(new PacketWriter(Msg.CT_SERVICEAUTOSTART_REQ).WriteByte(1));
        operatorClient.ReceiveUntil(Msg.CT_SERVICEAUTOSTART_ACK, ControlHarness.Timeout);

        Assert.Empty(host.Audit.Entries);
    }
}
