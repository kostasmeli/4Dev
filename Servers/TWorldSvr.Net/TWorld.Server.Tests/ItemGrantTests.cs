using TWorld.Data;
using TWorld.Protocol;
using Xunit;

namespace TWorld.Server.Tests;

/// <summary>GM item grant (CT_CMITEMGRANT): the world finds the online target and forwards to its map, or audits and answers
/// "not online" itself. The item itself is validated on the map.</summary>
public class ItemGrantTests
{
    private sealed class FakeGrantStore : IGmItemGrantStore
    {
        public List<GmItemGrantLogRow> Rows { get; } = new();
        public Task LogItemGrantAsync(GmItemGrantLogRow row, CancellationToken ct = default) { Rows.Add(row); return Task.CompletedTask; }
    }

    private static PacketWriter Request(string target, uint managerId, string op)
    {
        var w = new PacketWriter(Msg.CT_CMITEMGRANT_REQ);
        w.WriteString(target);
        w.WriteUInt16(5001); w.WriteByte(1); w.WriteByte(24); w.WriteByte(10); w.WriteByte(2); w.WriteByte(3);
        foreach (byte m in new byte[] { 1, 2, 0, 0, 0, 0 }) w.WriteByte(m);
        foreach (ushort v in new ushort[] { 40, 50, 0, 0, 0, 0 }) w.WriteUInt16(v);
        w.WriteString("GM delivery"); w.WriteString("Enjoy");
        w.WriteUInt32(managerId); w.WriteString(op);
        return w;
    }

    [Fact]
    public async Task OfflineTarget_IsAuditedAndAnsweredWithTarget()
    {
        await using var host = new WorldTestHost();
        var store = new FakeGrantStore();
        host.Service.GmItemGrantStore = store;
        using var ctrl = await host.ConnectAsync();
        ControlDbTests.RegisterControl(ctrl);
        await host.SettleAsync();

        ctrl.Send(Request("Nobody", 77, "gm1"));

        var ack = ctrl.Receive(TimeSpan.FromSeconds(5));
        Assert.Equal(Msg.CT_CMITEMGRANT_ACK, ack.Id);
        Assert.Equal((byte)GmItemGrantResult.Target, ack.ReadByte());
        Assert.Equal(77u, ack.ReadUInt32());
        var row = Assert.Single(store.Rows);
        Assert.Equal(("gm1", 0u, "Nobody", (ushort)5001, (byte)24, (byte)10, (byte)GmItemGrantResult.Target),
            (row.Operator, row.CharId, row.Target, row.ItemId, row.Level, row.GradeEffect, row.Result));
        Assert.Equal(new byte[] { 1, 2, 0, 0, 0, 0 }, row.Magic);
        Assert.Equal(new ushort[] { 40, 50, 0, 0, 0, 0 }, row.Value);
    }

    [Fact]
    public async Task APaddedRequest_IsDropped()
    {
        await using var host = new WorldTestHost();
        var store = new FakeGrantStore();
        host.Service.GmItemGrantStore = store;
        using var ctrl = await host.ConnectAsync();
        ControlDbTests.RegisterControl(ctrl);
        await host.SettleAsync();

        ctrl.Send(Request("Nobody", 77, "gm1").WriteUInt32(5));
        await host.SettleAsync();
        Assert.Empty(store.Rows);
        Assert.Throws<IOException>(() => ctrl.Receive(TimeSpan.FromMilliseconds(150)));
    }

    [Fact]
    public async Task OnlineTargetWhoseMapIsGone_IsAuditedWithItsCharId_AndAnsweredWithFail()
    {
        await using var host = new WorldTestHost();
        var store = new FakeGrantStore();
        host.Service.GmItemGrantStore = store;
        using var map = await host.ConnectAsync();
        ControlDbTests.ConnectMap(map);
        ControlDbTests.EnterChar(map, 80, 0x80);
        var target = host.State.Characters[80];
        target.Name = "Tgt"; host.State.CharactersByName["Tgt"] = target;
        target.MainId = 0xFF;                                     // no map server holds it any more
        using var ctrl = await host.ConnectAsync();
        ControlDbTests.RegisterControl(ctrl);
        await host.SettleAsync();

        ctrl.Send(Request("Tgt", 77, "gm1"));

        var ack = ctrl.Receive(TimeSpan.FromSeconds(5));
        Assert.Equal(((byte)GmItemGrantResult.Fail, 77u), (ack.ReadByte(), ack.ReadUInt32()));
        var row = Assert.Single(store.Rows);
        Assert.Equal((80u, (byte)GmItemGrantResult.Fail), (row.CharId, row.Result));
    }

    [Fact]
    public async Task OnlineTarget_IsForwardedToItsMap_AndTheMapsResultRelayedBack()
    {
        await using var host = new WorldTestHost();
        var store = new FakeGrantStore();
        host.Service.GmItemGrantStore = store;
        using var map = await host.ConnectAsync();
        ControlDbTests.ConnectMap(map);
        ControlDbTests.EnterChar(map, 80, 0x80);
        var target = host.State.Characters[80];
        target.Name = "Tgt"; host.State.CharactersByName["Tgt"] = target;
        using var ctrl = await host.ConnectAsync();
        ControlDbTests.RegisterControl(ctrl);
        await host.SettleAsync();

        ctrl.Send(Request("Tgt", 77, "gm1"));

        var req = map.Receive(TimeSpan.FromSeconds(5));
        Assert.Equal(Msg.MW_CMITEMGRANT_REQ, req.Id);
        Assert.Equal((80u, 77u, "gm1", "Tgt"), (req.ReadUInt32(), req.ReadUInt32(), req.ReadString(), req.ReadString()));
        Assert.Equal((ushort)5001, req.ReadUInt16());
        Assert.Empty(store.Rows);                                  // the map audits what it handles

        var back = new PacketWriter(Msg.MW_CMITEMGRANT_ACK); back.WriteByte((byte)GmItemGrantResult.InvalidItem); back.WriteUInt32(77);
        map.Send(back);
        var ack = ctrl.Receive(TimeSpan.FromSeconds(5));
        Assert.Equal(Msg.CT_CMITEMGRANT_ACK, ack.Id);
        Assert.Equal(((byte)GmItemGrantResult.InvalidItem, 77u), (ack.ReadByte(), ack.ReadUInt32()));
    }
}
