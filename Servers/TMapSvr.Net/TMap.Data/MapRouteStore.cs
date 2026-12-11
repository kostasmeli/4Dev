using System.Buffers.Binary;
using System.Data;
using System.Net;
using Microsoft.Data.SqlClient;

namespace TMap.Data;

/// <summary>Where a map server listens: <see cref="Ip"/> is the C++ <c>inet_addr</c> value (the four octets in wire order, so the
/// client reads them as its <c>sin_addr.s_addr</c>) and <see cref="Port"/> the host-order port, as <c>CS_ADDCONNECT_ACK</c> carries them.</summary>
public readonly record struct MapRoute(uint Ip, ushort Port);

public interface IMapRouteStore
{
    /// <summary>C++ <c>CSPRoute</c> (<c>TRoute</c>): the address of a map server of the group, or null when it is not in <c>TSERVER</c>.</summary>
    Task<MapRoute?> RouteAsync(byte groupId, byte serverId);
}

public sealed partial class GameDatabase : IMapRouteStore
{
    /// <summary>SVRGRP_MAPSVR (CTProtocol.h).</summary>
    private const byte MapServerType = 4;

    public async Task<MapRoute?> RouteAsync(byte groupId, byte serverId)
    {
        if (string.IsNullOrWhiteSpace(_globalCs)) return null;
        await using var c = new SqlConnection(_globalCs);
        await c.OpenAsync();
        var ret = SqlProc.Ret();
        var ip = SqlProc.Out("@szIPAddr", SqlDbType.VarChar, 50);
        var port = SqlProc.Out("@wPort", SqlDbType.SmallInt);
        await SqlProc.ExecAsync(c, "TRoute", ret, new[]
        {
            SqlProc.In("@bGroupID", SqlDbType.TinyInt, groupId),
            SqlProc.In("@bServerID", SqlDbType.TinyInt, serverId),
            SqlProc.In("@bType", SqlDbType.TinyInt, MapServerType),
            ip, port,
        }, default);
        if (ret.AsInt() != 0 || !IPAddress.TryParse(ip.AsString(), out var address) || address.GetAddressBytes() is not { Length: 4 } octets) return null;
        return new MapRoute(BinaryPrimitives.ReadUInt32LittleEndian(octets), unchecked((ushort)port.AsInt()));
    }
}
