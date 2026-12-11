using Microsoft.Extensions.Logging;
using TMap.Data;
using TMap.Protocol;

namespace TMap.Server.Map;

/// <summary>
/// The second-server variant of the connect chain: a character moving to another channel keeps its client socket on the old server
/// until the new one is its main. The world drives it (C++ SSHandler.cpp):
/// <list type="number">
/// <item><c>MW_ROUTELIST_REQ</c> → <c>MW_ROUTE_ACK</c> with the new server's address (<c>TRoute</c>), then <c>MW_ADDCONNECT_REQ</c>, which
/// this (old main) server relays as <c>CS_ADDCONNECT_ACK</c>: the client opens the second connection;</item>
/// <item>the new server joins the character (<c>CONNECT</c> → <c>ENTERCHAR</c> → <c>CHECKMAIN</c>) and the world asks the old main to
/// <c>MW_RELEASEMAIN_REQ</c>;</item>
/// <item>the old main stops being main, makes its last state durable and only then answers <c>MW_RELEASEMAIN_ACK</c> (<c>bDBLoad = 1</c>,
/// the owner's choice over the in-memory copy); the new server reads the character back from SQL (<c>MW_ENTERSVR_REQ</c>,
/// MapService.Enter.cs) and <c>MW_CONRESULT_REQ</c> makes it main.</item>
/// </list>
/// </summary>
public sealed partial class MapService
{
    /// <summary>The address of another map server of this group (C++ <c>CSPRoute</c>); the SQL <c>TRoute</c> proc.</summary>
    public IMapRouteStore? RouteStore { get; set; }

    /// <summary>C++ <c>OnMW_MAPSVRLIST_REQ</c> (SSHandler.cpp:6292): the servers of the cell the character now stands on. A channel
    /// is whole on one server here, so there are no neighbours; a character not on a cell this server owns is dropped.</summary>
    private void OnMW_MAPSVRLIST_REQ(PacketReader r)
    {
        uint charId = r.ReadUInt32(), key = r.ReadUInt32();
        byte channel = r.ReadByte();
        ushort mapId = r.ReadUInt16();
        float x = r.ReadFloat(); r.ReadFloat(); float z = r.ReadFloat();
        if (FindPlayer(charId, key) is not { Char: { } ch } s) return;

        if (channel != s.Channel || mapId != ch.MapId || !IsMainCell(channel, mapId, x, z))
        {
            _log.LogWarning("MAPSVRLIST for char {Char}: channel {Channel} map {Map} is not a cell of server {Server}.", charId, channel, mapId, _opt.ServerId);
            Deny(s, HostsChannel(channel) ? ConnectResult.Internal : ConnectResult.NoChannel);
            return;
        }
        var w = new PacketWriter(Msg.MW_MAPSVRLIST_ACK);
        w.WriteUInt32(charId); w.WriteUInt32(key); w.WriteByte(0);
        _world.Send(w);
    }

    /// <summary>C++ <c>OnMW_ROUTELIST_REQ</c> + <c>OnDM_ROUTE_REQ/ACK</c>: the address of each server the world wants a connection to.</summary>
    private async Task OnMW_ROUTELIST_REQ(PacketReader r)
    {
        uint charId = r.ReadUInt32(), key = r.ReadUInt32();
        byte count = r.ReadByte();
        var servers = new byte[count];
        for (int i = 0; i < count; i++) servers[i] = r.ReadByte();
        if (FindPlayer(charId, key) is not { } s) return;

        var w = new PacketWriter(Msg.MW_ROUTE_ACK);
        w.WriteUInt32(charId); w.WriteUInt32(key); w.WriteByte(count);
        foreach (byte server in servers)
        {
            MapRoute? route = null;
            try { route = RouteStore is null ? null : await RouteStore.RouteAsync(_opt.GroupId, server); }
            catch (Exception ex) { _log.LogWarning(ex, "Route of map server {Server} unavailable.", server); }
            if (route is not { } found)
            {
                _log.LogError("Map server {Server} has no route (TSERVER); char {Char} cannot connect to it.", server, charId);
                Deny(s, ConnectResult.Internal);
                return;
            }
            w.WriteUInt32(found.Ip); w.WriteUInt16(found.Port); w.WriteByte(server);
        }
        _world.Send(w);
    }

    /// <summary>C++ <c>OnMW_ADDCONNECT_REQ</c> (SSHandler.cpp:6779): the world's route answer, passed to the client, which then opens its
    /// connection to each server. The bytes are exactly what the client reads (<c>CS_ADDCONNECT_ACK</c>, Client CSHandler.cpp:202):
    /// the count, then per server the address (<c>s_addr</c>), the port (host order, as it passes the value straight on) and the server id.</summary>
    private void OnMW_ADDCONNECT_REQ(PacketReader r)
    {
        uint charId = r.ReadUInt32(), key = r.ReadUInt32();
        byte count = r.ReadByte();
        if (FindPlayer(charId, key) is not { } s) return;
        var w = new PacketWriter(Msg.CS_ADDCONNECT_ACK);
        w.WriteByte(count);
        for (int i = 0; i < count; i++) { w.WriteUInt32(r.ReadUInt32()); w.WriteUInt16(r.ReadUInt16()); w.WriteByte(r.ReadByte()); }
        s.Send(w);
    }

    /// <summary>C++ <c>OnMW_RELEASEMAIN_REQ</c> (SSHandler.cpp:6823): another server is to become the character's main. This one stops being
    /// main FIRST, so nothing it still hears can be saved or applied as a main, then makes everything it holds durable (kept operations,
    /// pending item changes, the full snapshot) and waits until the save queue is empty. Only then does the world hear <c>MW_RELEASEMAIN_ACK</c>
    /// and let the new main read the character from SQL. A failed save closes the session and sends no acknowledgement: the character is not
    /// handed over, and the fence of what is still queued (migration 077) keeps any other server from reading a stale row.</summary>
    private async Task OnMW_RELEASEMAIN_REQ(PacketReader r)
    {
        uint charId = r.ReadUInt32(), key = r.ReadUInt32();
        byte channel = r.ReadByte();
        ushort mapId = r.ReadUInt16();
        float x = r.ReadFloat(), y = r.ReadFloat(), z = r.ReadFloat();
        if (FindPlayer(charId, key) is not { Char: { } ch } s) return;

        if (channel != s.Channel || mapId != ch.MapId) { s.Conn.Close(); return; }
        if (!s.IsMain) return;

        ch.PosX = x; ch.PosY = y; ch.PosZ = z;                   // C++ takes the world's position (SSHandler.cpp:6861-6875)
        s.IsMain = false;
        try
        {
            AppendKeptOperations(charId);
            FlushItemDirect();
            await QueueCharacterSave(s, releasing: true);
            await RecoverPendingSavesAsync();
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Char {Char} could not be saved for the main change; it is not handed over and its session is closed.", charId);
            s.Conn.Close();
            return;
        }

        var w = new PacketWriter(Msg.MW_RELEASEMAIN_ACK);
        w.WriteBool(_gameDb is not null);                    // bDBLoad: the new main reads what was just saved
        w.WriteUInt32(charId); w.WriteUInt32(key);
        _world.Send(w);
        EraseBill(charId, 0);                                // C++ SendSM_POSTBILLERASE_REQ(id, 0): the bills of the old main are its own
    }

    /// <summary>C++ <c>SendCS_CONNECT_ACK(result)</c> + <c>CloseSession</c>: the routing cannot go on.</summary>
    private void Deny(ClientSession s, ConnectResult result)
    {
        SendCS_CONNECT_ACK(s, result, null);
        s.Conn.Close();
    }

    /// <summary>The fields only the world knows (guild, party, tactics, title, mode, riding, chat ban). A character read back from SQL for a
    /// main change takes them from the object the world already filled in on this connection.</summary>
    private static void CopyWorldFields(Character from, Character to)
    {
        to.GuildId = from.GuildId; to.Fame = from.Fame; to.FameColor = from.FameColor; to.GuildName = from.GuildName;
        to.GuildDuty = from.GuildDuty; to.GuildPeer = from.GuildPeer; to.Castle = from.Castle; to.Camp = from.Camp;
        to.TacticsId = from.TacticsId; to.TacticsName = from.TacticsName;
        to.PartyId = from.PartyId; to.PartyType = from.PartyType; to.PartyChiefId = from.PartyChiefId; to.CommanderId = from.CommanderId;
        to.AidCountry = from.AidCountry; to.Mode = from.Mode; to.Riding = from.Riding; to.ChatBanTime = from.ChatBanTime; to.TitleId = from.TitleId;
    }
}
