using TMap.Data;
using TMap.Protocol;

namespace TMap.Server.Map;

/// <summary>
/// The chief and ordered party loot modes (<c>PT_CHIEF</c> / <c>PT_ORDER</c>; C++ TMapSvr.cpp:9196–9260, <c>PartyChiefItemTake</c>
/// TMapSvr.cpp:8387, SSHandler.cpp:9918/9979, SSSender.cpp:3436/3600).
/// <list type="bullet">
/// <item><b>Chief:</b> a member taking a public party item gives it to the party chief if he is near; the chief's bags full is
/// his <c>MIT_FULLINVEN</c>.</item>
/// <item><b>Order:</b> with another member near, the item goes to the world (<c>MW_PARTYORDERTAKEITEM_ACK</c>) and waits in
/// <see cref="Monster.PendingItems"/>; the world names the next member in turn (<c>MW_PARTYORDERTAKEITEM_REQ</c>), who answers with
/// <c>MW_ADDITEMRESULT_ACK</c>, which comes back as <c>MW_ADDITEMRESULT_REQ</c> to settle the item.</item>
/// </list>
/// <para>A chief (or lottery winner) whose session here is not main is relayed through the world
/// (<c>MW_ADDITEM_ACK</c> → <c>MW_ADDITEM_REQ</c> on his main, <c>MW_ADDITEMRESULT_ACK</c> back here):
/// the item waits in <see cref="Monster.PendingItems"/> until the result settles it (issue #50).
/// Deliberate deviation: <c>MW_ADDITEMRESULT_REQ</c> settles the pending item before it looks for the player, so a receiver
/// who logged out (or a NOTFOUND answer) cannot strand it. Pending items live on the <see cref="Monster"/> and go with it when it despawns (the C++ <c>delete</c>).</para>
/// </summary>
public sealed partial class MapService
{
    private const byte PtChief = 4, PtOrder = 5;   // PARTY_TYPE (NetCode.h:1960)

    /// <summary>The <c>PT_CHIEF</c> and <c>PT_ORDER</c> branches of C++ <c>MonItemTake</c>: false when the take is neither
    /// (a lone <c>PT_ORDER</c> taker falls through to a free take). The caller ends a handled take with the taker's list + ack.</summary>
    private bool TakePartyLoot(ClientSession s, Character ch, Monster mon, Item item)
    {
        if (mon.KeeperType != OwnerParty || item.OwnerId != 0) return false;
        if (ch.PartyType == PtChief)
        {
            uint chiefId = ch.GetPartyChiefId();
            var chief = new[] { s }.Concat(_state.Neighbors(s))
                .FirstOrDefault(p => p.Char is { } c && c.GetPartyId() == ch.GetPartyId() && c.CharId == chiefId);
            if (chief is not null) PartyChiefItemTake(chief, mon, item);   // none near: C++ gives it to nobody
            return true;
        }
        if (ch.PartyType != PtOrder) return false;
        var members = new List<uint> { ch.CharId };
        members.AddRange(_state.Neighbors(s).Where(p => p.Char is { } c && c.GetPartyId() == ch.GetPartyId()).Select(p => p.CharId));
        if (members.Count < 2) return false;
        SendToWorld(Msg.MW_PARTYORDERTAKEITEM_ACK, s, w =>
        {
            w.WriteUInt16(ch.GetPartyId()); w.WriteByte(_opt.ServerId); w.WriteByte(s.Channel); w.WriteUInt16(ch.MapId);
            w.WriteUInt32(mon.Id); w.WriteUInt16(mon.ChartId); w.WriteByte((byte)members.Count);
            foreach (var id in members) w.WriteUInt32(id);
            WriteMapItem(w, item);
        });
        mon.CorpseInven.Items.Remove(item);
        mon.PendingItems.Add(item);
        return true;
    }

    /// <summary>C++ <c>PartyChiefItemTake</c>: the chief's bags take the item.</summary>
    private void PartyChiefItemTake(ClientSession chiefSession, Monster mon, Item item)
    {
        if (chiefSession.Char is not { } chief) return;
        if (!chiefSession.IsMain)
        {
            // C++ else branch: the chief's main is on another map server — relay via the world (issue #50).
            SendAddItemAck(chief.CharId, chiefSession.Key, chiefSession.Channel, chief.MapId, mon, item);
            mon.CorpseInven.Items.Remove(item);
            mon.PendingItems.Add(item);
            return;
        }
        if (!CanPush(chief, new[] { item })) { SendCS_MONITEMTAKE_ACK(chiefSession, MonItemTakeResult.FullInven); return; }
        mon.CorpseInven.Items.Remove(item);
        GrantMonsterItem(chiefSession, chief, item, 0);
        SendCS_MONITEMTAKE_ACK(chiefSession, MonItemTakeResult.Success);
        SendCS_GETITEM_ACK(chiefSession, item, chief.CharId);
        PartyMonItemTake(chiefSession, chief, item);
    }

    /// <summary>C++ <c>SendMW_ADDITEM_ACK</c> (SSSender.cpp:3411): ask the world to grant the item on the
    /// receiver's main server. Both C++ callers send inventory 0 / <c>INVALID_SLOT</c> (auto-place).</summary>
    private void SendAddItemAck(uint charId, uint key, byte channel, ushort mapId, Monster mon, Item item)
    {
        var w = new PacketWriter(Msg.MW_ADDITEM_ACK);
        w.WriteUInt32(charId); w.WriteUInt32(key); w.WriteByte(_opt.ServerId); w.WriteByte(channel);
        w.WriteUInt16(mapId); w.WriteUInt32(mon.Id); w.WriteByte(0); w.WriteByte(Proto.InvalidSlot);
        WriteMapItem(w, item);
        _world.Send(w);
    }

    /// <summary>C++ <c>OnMW_ADDITEM_REQ</c> (SSHandler.cpp:9831): grant a relayed loot item on the receiver's
    /// main and answer the world; the origin server settles its pending item from the result.</summary>
    private void OnMW_ADDITEM_REQ(PacketReader r)
    {
        uint charId = r.ReadUInt32(), key = r.ReadUInt32();
        byte serverId = r.ReadByte(), channel = r.ReadByte();
        ushort mapId = r.ReadUInt16();
        uint monId = r.ReadUInt32();
        r.ReadByte(); r.ReadByte();   // bInven/bSlot: both C++ callers send 0/INVALID_SLOT (auto-place)
        var item = ReadMapItem(r);
        byte wantSlot = item?.ItemSlot ?? Proto.InvalidSlot;
        void Answer(MonItemTakeResult result)
        {
            var w = new PacketWriter(Msg.MW_ADDITEMRESULT_ACK);
            w.WriteUInt32(charId); w.WriteUInt32(key); w.WriteByte(serverId); w.WriteByte(channel); w.WriteUInt16(mapId);
            w.WriteUInt32(monId); w.WriteByte(wantSlot); w.WriteByte((byte)result);
            _world.Send(w);
        }
        if (FindPlayer(charId, key) is not { IsMain: true, Char: { } ch } s || item is null) { Answer(MonItemTakeResult.NotFound); return; }
        if (!CanPush(ch, new[] { item })) { Answer(MonItemTakeResult.FullInven); return; }
        GrantMonsterItem(s, ch, item, monId);
        if (ch.GetPartyId() != 0) PartyMonItemTake(s, ch, item);
        Answer(MonItemTakeResult.Success);
    }

    /// <summary>C++ <c>OnMW_PARTYORDERTAKEITEM_REQ</c> (SSHandler.cpp:9979): this member is next in turn for the item.</summary>
    private void OnMW_PARTYORDERTAKEITEM_REQ(PacketReader r)
    {
        uint charId = r.ReadUInt32(), key = r.ReadUInt32();
        byte serverId = r.ReadByte(), channel = r.ReadByte();
        ushort mapId = r.ReadUInt16();
        uint monId = r.ReadUInt32();
        r.ReadUInt16();   // wTempMonID (the UDP log only)
        if (ReadMapItem(r) is not { } item) return;   // C++ CreateItem gave NULL: no answer
        byte wantSlot = item.ItemSlot;   // capture before granting: PushTItem reassigns the slot (C++ logItem copy)
        void Answer(MonItemTakeResult result)
        {
            var w = new PacketWriter(Msg.MW_ADDITEMRESULT_ACK);
            w.WriteUInt32(charId); w.WriteUInt32(key); w.WriteByte(serverId); w.WriteByte(channel); w.WriteUInt16(mapId);
            w.WriteUInt32(monId); w.WriteByte(wantSlot); w.WriteByte((byte)result);
            _world.Send(w);
        }
        if (FindPlayer(charId, key) is not { IsMain: true, Char: { } ch } s) { Answer(MonItemTakeResult.NotFound); return; }
        if (!CanPush(ch, new[] { item })) { Answer(MonItemTakeResult.FullInven); return; }
        GrantMonsterItem(s, ch, item, monId);
        PartyMonItemTake(s, ch, item);
        Answer(MonItemTakeResult.Success);
    }

    /// <summary>C++ <c>OnMW_ADDITEMRESULT_REQ</c> (SSHandler.cpp:9918): the answer for a pending item — given to the receiver, or
    /// back on the corpse.</summary>
    private void OnMW_ADDITEMRESULT_REQ(PacketReader r)
    {
        uint charId = r.ReadUInt32(), key = r.ReadUInt32();
        r.ReadByte(); r.ReadUInt16();   // bChannel, wMapID (the monster id is global here)
        uint monId = r.ReadUInt32();
        byte itemId = r.ReadByte(), result = r.ReadByte();
        var s = FindPlayer(charId, key) is { State: EnterState.InGame } p ? p : null;
        if (s is not null) SendCS_MONITEMTAKE_ACK(s, (MonItemTakeResult)result);
        if (_state.FindMonster(monId) is not { } mon || mon.PendingItems.Find(i => i.ItemSlot == itemId) is not { } item) return;
        mon.PendingItems.Remove(item);
        if (!mon.Dead) return;
        if (result != (byte)MonItemTakeResult.Success)
        {
            mon.CorpseInven.Items.Add(item);
            ReviewMonItemList(mon);
        }
        else if (s is not null)
        {
            SendCS_GETITEM_ACK(s, item, charId);
            SendCS_MONITEMLIST_ACK(s, mon, update: 1);
        }
    }

    /// <summary>An item in the map servers' layout (C++ <c>CTItem::WrapPacket</c> / <c>CTMapSvrModule::CreateItem</c>): the world's
    /// layout plus <c>IEV_COMPANION</c> after the mogg id and <c>IEV_CUSTOMTEX</c> after <c>IEV_GUILD</c>.</summary>
    private Item? ReadMapItem(PacketReader r)
    {
        var it = new Item { DlId = r.ReadInt64(), ItemSlot = r.ReadByte(), TemplateId = r.ReadUInt16(), Level = r.ReadByte(), Gem = r.ReadByte(),
            MoggItemId = r.ReadUInt16() };
        it.Ext[Item.IevCompanion] = r.ReadUInt32();
        it.Count = r.ReadByte(); it.GLevel = r.ReadByte(); it.DuraMax = r.ReadUInt32(); it.DuraCur = r.ReadUInt32();
        it.RefineCur = r.ReadByte(); it.EndTime = r.ReadInt64(); it.GradeEffect = r.ReadByte();
        for (int e = Item.IevEld; e <= Item.IevGuild; e++) it.Ext[e] = r.ReadUInt32();
        it.Ext[Item.IevCustomTex] = r.ReadUInt32();
        byte n = r.ReadByte();
        var ids = new byte[n]; var values = new ushort[n];
        for (int i = 0; i < n; i++) { ids[i] = r.ReadByte(); values[i] = r.ReadUInt16(); }
        if (it.DlId == 0 && _itemIdReady) it.DlId = GenItemId();
        if (_templates.Item(it.TemplateId) is not { } tpl) return null;   // C++ CreateItem: no template, no item
        it.Template = tpl;
        Item.AddPersistedMagic(it, ids, values, _templates);
        LinkItemAttr(it);
        return it;
    }

    private static void WriteMapItem(PacketWriter w, Item it)
    {
        w.WriteInt64(it.DlId); w.WriteByte(it.ItemSlot); w.WriteUInt16(it.TemplateId); w.WriteByte(it.Level); w.WriteByte(it.Gem);
        w.WriteUInt16(it.MoggItemId); w.WriteUInt32(it.Ext[Item.IevCompanion]); w.WriteByte(it.Count); w.WriteByte(it.GLevel);
        w.WriteUInt32(it.DuraMax); w.WriteUInt32(it.DuraCur); w.WriteByte(it.RefineCur); w.WriteInt64(it.EndTime); w.WriteByte(it.GradeEffect);
        for (int e = Item.IevEld; e <= Item.IevGuild; e++) w.WriteUInt32(it.Ext[e]);
        w.WriteUInt32(it.Ext[Item.IevCustomTex]);
        w.WriteByte((byte)it.Magic.Count);
        foreach (var m in it.Magic) { w.WriteByte(m.Id); w.WriteUInt16(m.Value); }
    }
}
