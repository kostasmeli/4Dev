namespace TMap.Data;

/// <summary>One row of the C++ <c>CTBLSvrTopoAll</c> join (<c>TSVRCHART</c> x <c>TCHANNELCHART</c>): the map server that
/// owns a map unit for a logical channel.</summary>
public readonly record struct ChannelUnitRow(byte ServerId, ushort MapId, ushort UnitId, byte Channel);

/// <summary>
/// Which map server owns which (map, unit, channel) — C++ <c>m_mapSvrTopo</c> plus the <c>CTBLChannelChart</c> filter
/// <c>WHERE bServerID = me</c> (TMapSvr.cpp:2454-2492). A unit is a 1024 x 1024 square of a map (<c>UNIT_SIZE</c>,
/// NetCode.h); its id is <c>MAKEWORD(x / 1024, z / 1024)</c>. Empty in DB-free mode, where the single server owns everything.
/// </summary>
public sealed class ChannelTopology
{
    /// <summary>C++ <c>UNIT_SIZE</c> (NetCode.h).</summary>
    public const int UnitSize = 1024;

    private readonly Dictionary<(ushort Map, ushort Unit, byte Channel), byte> _owner = new();
    private readonly HashSet<(byte Server, ushort Map, byte Channel)> _hosted = new();
    private readonly Dictionary<byte, byte[]> _channels = new();

    public ChannelTopology(IEnumerable<ChannelUnitRow> rows)
    {
        foreach (var row in rows)
        {
            _owner.TryAdd((row.MapId, row.UnitId, row.Channel), row.ServerId);   // the first row wins, as in the C++ load
            _hosted.Add((row.ServerId, row.MapId, row.Channel));
        }
        foreach (var group in _hosted.GroupBy(h => h.Server))
            _channels[group.Key] = group.Select(h => h.Channel).Distinct().Order().ToArray();
    }

    public bool IsEmpty => _owner.Count == 0;

    /// <summary>C++ <c>MAKEWORD(BYTE(x / UNIT_SIZE), BYTE(z / UNIT_SIZE))</c> (CTMap::GetUnitPlayer).</summary>
    public static ushort UnitOf(float x, float z) => (ushort)((byte)(int)(x / UnitSize) | (byte)(int)(z / UnitSize) << 8);

    /// <summary>The server owning the cell at (x, z) of <paramref name="mapId"/> in <paramref name="channel"/>, or null.</summary>
    public byte? ServerFor(ushort mapId, float x, float z, byte channel)
        => _owner.TryGetValue((mapId, UnitOf(x, z), channel), out var server) ? server : null;

    /// <summary>The logical channels <paramref name="serverId"/> hosts, ascending; empty when it hosts none.</summary>
    public IReadOnlyList<byte> ChannelsOf(byte serverId) => _channels.TryGetValue(serverId, out var c) ? c : Array.Empty<byte>();

    public bool HostsMap(byte serverId, ushort mapId) => _channels.TryGetValue(serverId, out var c) && c.Any(ch => _hosted.Contains((serverId, mapId, ch)));

    public bool Hosts(byte serverId, ushort mapId, byte channel) => _hosted.Contains((serverId, mapId, channel));
}
