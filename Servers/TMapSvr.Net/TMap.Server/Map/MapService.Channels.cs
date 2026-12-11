using TMap.Data;
using TMap.Protocol;

namespace TMap.Server.Map;

/// <summary>
/// Channels and map ownership. Several map servers run side by side, one per channel: <c>TSVRCHART</c> x
/// <c>TCHANNELCHART</c> say which server owns which map unit in which channel (C++ <c>CTBLChannelChart</c> /
/// <c>m_mapSvrTopo</c>, TMapSvr.cpp:2454-2492), loaded into <see cref="TemplateStore.Topology"/>. This server hosts the
/// channels the topology gives it; with no topology (DB-free) it hosts every map it has data for in the default channel.
/// </summary>
public sealed partial class MapService
{
    private const byte ChcNoChannel = 2; // TCHGCHANNEL_RESULT, NetCode.h

    private static readonly byte[] DefaultChannels = { DefaultChannel };

    private ChannelTopology Topology => _templates.Topology;

    /// <summary>The channels this server hosts, announced in <c>MW_CONNECT_ACK</c>.</summary>
    private IReadOnlyList<byte> HostedChannels => Topology.IsEmpty ? DefaultChannels : Topology.ChannelsOf(_opt.ServerId);

    private bool HostsChannel(byte channel) => HostedChannels.Contains(channel);

    /// <summary>Whether this server runs <paramref name="mapId"/> in <paramref name="channel"/>.</summary>
    private bool HostsMapChannel(ushort mapId, byte channel)
        => Topology.IsEmpty ? channel == DefaultChannel : Topology.Hosts(_opt.ServerId, mapId, channel);

    /// <summary>Whether this server runs <paramref name="mapId"/> in the default channel. The wars, the auctions, the
    /// arenas and every other once-per-world job belong to that server alone (C++ <c>FindTMap(DEFAULT_CHANNEL, ...)</c>,
    /// TMapSvr.cpp:494-529, 3647), so two channel servers never settle a war or pay an auction twice.</summary>
    private bool OwnsDefaultChannel(ushort mapId) => HostsMapChannel(mapId, DefaultChannel);

    /// <summary>Whether this server runs the war and the settlement of territory <paramref name="territoryId"/>: it holds the default
    /// channel of the territory's map (C++ <c>pCastle->m_bValid</c>, TMapSvr.cpp:494).</summary>
    private bool OwnsTerritory(ushort territoryId)
        => _templates.BattleZones.TryGetValue(territoryId, out var zone) && OwnsDefaultChannel(zone.MapId);

    /// <summary>C++ <c>TGetServerID</c>: the server owning the cell at (x, z) of <paramref name="mapId"/> in
    /// <paramref name="channel"/>, or <see cref="InvalidServerId"/>.</summary>
    private byte ServerFor(ushort mapId, float x, float z, byte channel)
        => Topology.IsEmpty
            ? channel == DefaultChannel && OwnsMap(mapId) ? _opt.ServerId : InvalidServerId
            : Topology.ServerFor(mapId, x, z, channel) ?? InvalidServerId;

    /// <summary>C++ <c>IsMainCell</c> (TMapSvr.cpp:12254): this server owns the cell, so it may be the character's main.</summary>
    private bool IsMainCell(byte channel, ushort mapId, float x, float z) => ServerFor(mapId, x, z, channel) == _opt.ServerId;

    /// <summary>Whether this server hosts <paramref name="mapId"/> in any channel. With no topology and no charts loaded
    /// (DB-free) it hosts every map.</summary>
    private bool OwnsMap(ushort mapId)
        => Topology.IsEmpty
            ? _templates.SpawnPositions.Count == 0 || _templates.SpawnPositions.Values.Any(p => p.MapId == mapId)
            : Topology.HostsMap(_opt.ServerId, mapId);

    /// <summary>CSHandler.cpp OnCS_CHGCHANNEL_REQ. The channel's grid lives on the server that owns the cell, so a change
    /// is the ordinary world-coordinated teleport to the same map and position in the new channel: the world asks
    /// <see cref="ServerFor"/> (<c>MW_STARTTELEPORT_REQ</c>) and moves the client to that server when it is another one. The native
    /// acknowledgement-only branch is for a shared physical map, which this port does not model (commit 949d26c).</summary>
    private void OnCS_CHGCHANNEL_REQ(ClientSession s, PacketReader r)
    {
        if (s.State != EnterState.InGame || !s.IsMain || s.Grid is null || s.Char is not { } ch
            || s.TeleportPending) return;

        byte channel = r.ReadByte();
        if (channel == s.Channel) return;

        // Reject before changing any state or sending a loading-screen packet. A channel nobody owns at this position,
        // and the battle servers (entered through their queues, never by a channel change), have no destination.
        byte owner = ServerFor(ch.MapId, ch.PosX, ch.PosZ, channel);
        if (!_worldReady || owner == InvalidServerId || owner is Proto.BowServerId or Proto.BrServerId
            || IsSmallMeetingRoom(ch.MapId) || ch.ArenaId != 0)
        {
            s.Send(new PacketWriter(Msg.CS_CHGCHANNEL_ACK).WriteByte(ChcNoChannel).WriteByte(s.Channel));
            return;
        }

        Teleport(s, ch, channel, ch.MapId, ch.PosX, ch.PosY, ch.PosZ);
    }
}
