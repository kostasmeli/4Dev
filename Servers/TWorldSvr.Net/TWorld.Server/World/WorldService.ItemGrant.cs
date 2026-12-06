using TWorld.Data;
using TWorld.Protocol;
using TWorld.Server.Net;

namespace TWorld.Server.World;

/// <summary>
/// GM item grant (custom, docs/development/gm-item-grant.md): the control server asks for one built item to be mailed to a
/// named online character. The world only finds the character and its map; the map validates, builds and mails the item and
/// writes the audit row. The world audits (and answers) only what it rejects itself: the target not online, or without a map.
/// </summary>
public sealed partial class WorldService
{
    public IGmItemGrantStore? GmItemGrantStore { get; set; }

    /// <summary>The item to grant, as it travels on the wire: [wItemID][bCount][bLevel][bGradeEffect][bGem][bRefine]
    /// [6 × bMagic][6 × wValue][strTitle][strMsg]. Not validated here.</summary>
    private sealed record ItemGrantBody(ushort ItemId, byte Count, byte Level, byte GradeEffect, byte Gem, byte Refine,
        byte[] Magic, ushort[] Value, string Title, string Msg)
    {
        public static ItemGrantBody Read(PacketReader r)
        {
            ushort id = r.ReadUInt16();
            byte count = r.ReadByte(), level = r.ReadByte(), glow = r.ReadByte(), gem = r.ReadByte(), refine = r.ReadByte();
            var magic = new byte[6]; var value = new ushort[6];
            for (int i = 0; i < 6; i++) magic[i] = r.ReadByte();
            for (int i = 0; i < 6; i++) value[i] = r.ReadUInt16();
            return new ItemGrantBody(id, count, level, glow, gem, refine, magic, value, r.ReadString(), r.ReadString());
        }

        public void Write(PacketWriter w)
        {
            w.WriteUInt16(ItemId);
            w.WriteByte(Count); w.WriteByte(Level); w.WriteByte(GradeEffect); w.WriteByte(Gem); w.WriteByte(Refine);
            foreach (var m in Magic) w.WriteByte(m);
            foreach (var v in Value) w.WriteUInt16(v);
            w.WriteString(Title); w.WriteString(Msg);
        }
    }

    private async Task<bool> DispatchItemGrantAsync(PacketReader r)
    {
        switch (r.Id)
        {
            case Msg.CT_CMITEMGRANT_REQ: await OnCT_CMITEMGRANT_REQ(r); return true;
            case Msg.MW_CMITEMGRANT_ACK: OnMW_CMITEMGRANT_ACK(r); return true;
        }
        return false;
    }

    /// <summary>Control → world: [strTarget][item][dwManagerID][strOperator]; forwarded to the target's map as
    /// [dwCharID][dwManagerID][strOperator][strTarget][item].</summary>
    private async Task OnCT_CMITEMGRANT_REQ(PacketReader r)
    {
        string target = r.ReadString();
        var item = ItemGrantBody.Read(r);
        uint managerId = r.ReadUInt32();
        string op = r.ReadString();
        if (r.Remaining != 0) return;                         // a malformed or padded packet is dropped, not guessed at

        byte result = (byte)GmItemGrantResult.Target;
        uint charId = 0;
        if (_state.CharactersByName.TryGetValue(target, out var ch))
        {
            charId = ch.CharId;
            result = (byte)GmItemGrantResult.Fail;            // online, but its map is gone
            if (_state.FindMapSvr(ch.MainId) is { } map)
            {
                var w = new PacketWriter(Msg.MW_CMITEMGRANT_REQ);
                w.WriteUInt32(charId); w.WriteUInt32(managerId); w.WriteString(op); w.WriteString(target);
                item.Write(w);
                map.Send(w.ToArray());
                return;
            }
        }
        await AuditItemGrantAsync(op, charId, target, item, result);
        SendItemGrantResult(result, managerId);
    }

    /// <summary>Map → world: [bResult][dwManagerID], relayed to the control tool.</summary>
    private void OnMW_CMITEMGRANT_ACK(PacketReader r)
    {
        byte result = r.ReadByte();
        uint managerId = r.ReadUInt32();
        SendItemGrantResult(result, managerId);
    }

    private void SendItemGrantResult(byte result, uint managerId)
    {
        var w = new PacketWriter(Msg.CT_CMITEMGRANT_ACK);
        w.WriteByte(result); w.WriteUInt32(managerId);
        _state.ControlServer?.Send(w.ToArray());
    }

    private async Task AuditItemGrantAsync(string op, uint charId, string target, ItemGrantBody i, byte result)
    {
        if (GmItemGrantStore is not { } store) return;
        try { await store.LogItemGrantAsync(new GmItemGrantLogRow(op, charId, target, i.ItemId, i.Count, i.Level, i.GradeEffect, i.Gem, i.Refine, i.Magic, i.Value, result)); }
        catch (Exception ex) { _log.LogWarning(ex, "TGmItemGrantLogAdd failed."); }
    }
}
