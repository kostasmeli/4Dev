using System.Data;
using Microsoft.Data.SqlClient;

namespace TMap.Data;

/// <summary>A running war's snapshot (migration 075, issue #74; forts, missions and the sky garden since #106): the id its settlement will
/// carry, the absolute end (Unix seconds, 0 when unknown) and the state the Map rebuilds the war from. <see cref="Castle"/> is the territory
/// id of any war type: the table and these names are kept from #74 because an applied table is never renamed.</summary>
public sealed record CastleWarRow(ushort Castle, Guid WarId, long EndUnix, string Payload);

public interface ICastleWarStore
{
    /// <summary>Replaces the castle's snapshot; a no-op when a settlement with that war id exists (a late snapshot never revives a settled war).</summary>
    Task SaveCastleWarAsync(CastleWarRow war);
    Task<List<CastleWarRow>> LoadCastleWarsAsync();
    /// <summary>When each territory's latest settled war (migration 076) was settled, in Unix seconds: a restart inside a war window must not
    /// start a second war there.</summary>
    Task<Dictionary<ushort, long>> LoadLastSettledTerritoryWarsAsync();
}

public sealed partial class GameDatabase : ICastleWarStore
{
    public async Task SaveCastleWarAsync(CastleWarRow war)
    {
        await using var c = await OpenAsync(default);
        await using var tx = (SqlTransaction)await c.BeginTransactionAsync();
        await SaveCastleWarAsync(c, tx, war);
        await tx.CommitAsync();
    }

    /// <summary>The upsert inside the caller's transaction: nothing when the war's settlement is journaled already.</summary>
    public static async Task SaveCastleWarAsync(SqlConnection c, SqlTransaction tx, CastleWarRow war)
    {
        await using var cmd = new SqlCommand(@"IF NOT EXISTS(SELECT 1 FROM dbo.TCastleSettlement WITH(UPDLOCK,HOLDLOCK) WHERE SettlementId=@id)
   AND NOT EXISTS(SELECT 1 FROM dbo.TTerritoryWarSettled WITH(UPDLOCK,HOLDLOCK) WHERE WarId=@id)
BEGIN
    UPDATE dbo.TCastleWar WITH(UPDLOCK,HOLDLOCK) SET WarId=@id,EndUnix=@end,Payload=@payload,UpdatedAt=SYSUTCDATETIME() WHERE Castle=@castle;
    IF @@ROWCOUNT=0 INSERT dbo.TCastleWar(Castle,WarId,EndUnix,Payload) VALUES(@castle,@id,@end,@payload);
END", c, tx);
        cmd.Parameters.AddRange([SqlProc.In("@castle", SqlDbType.SmallInt, unchecked((short)war.Castle)), SqlProc.In("@id", SqlDbType.UniqueIdentifier, war.WarId),
            SqlProc.In("@end", SqlDbType.BigInt, war.EndUnix), SqlProc.In("@payload", SqlDbType.NVarChar, war.Payload, -1)]);
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>A fort, mission or sky garden war ends (issue #106, migration 076), inside the transaction of the territory's occupation proc:
    /// the war id is recorded as settled and the war's snapshot goes, so a late snapshot cannot revive it. Nothing for an empty id (a result
    /// that ends no war the Map knows of). Settled ids older than 7 days are dropped on the way.</summary>
    public static async Task SettleTerritoryWarAsync(SqlConnection c, SqlTransaction tx, Guid warId, ushort territory, CancellationToken ct = default)
    {
        if (warId == Guid.Empty) return;
        await using var cmd = new SqlCommand(@"IF NOT EXISTS(SELECT 1 FROM dbo.TTerritoryWarSettled WITH(UPDLOCK,HOLDLOCK) WHERE WarId=@id)
    INSERT dbo.TTerritoryWarSettled(WarId,Territory) VALUES(@id,@territory);
DELETE dbo.TCastleWar WHERE WarId=@id;
DELETE dbo.TTerritoryWarSettled WHERE SettledAt<DATEADD(day,-7,SYSUTCDATETIME());", c, tx);
        cmd.Parameters.AddRange([SqlProc.In("@id", SqlDbType.UniqueIdentifier, warId), SqlProc.In("@territory", SqlDbType.SmallInt, unchecked((short)territory))]);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>What a territory occupation save returns instead of running its proc when the war's result is recorded already (a repeat of a
    /// result that committed with its answer lost): not a success, so nothing is published twice.</summary>
    public const int TerritoryWarAlreadySettled = 1;

    public static async Task<bool> IsTerritoryWarSettledAsync(SqlConnection c, SqlTransaction tx, Guid warId, CancellationToken ct = default)
    {
        if (warId == Guid.Empty) return false;
        await using var cmd = new SqlCommand("SELECT COUNT(*) FROM dbo.TTerritoryWarSettled WITH(UPDLOCK,HOLDLOCK) WHERE WarId=@id", c, tx);
        cmd.Parameters.Add(SqlProc.In("@id", SqlDbType.UniqueIdentifier, warId));
        return (int)(await cmd.ExecuteScalarAsync(ct) ?? 0) > 0;
    }

    public async Task<Dictionary<ushort, long>> LoadLastSettledTerritoryWarsAsync()
    {
        await using var c = await OpenAsync(default);
        return await LoadLastSettledTerritoryWarsAsync(c, null);
    }

    public static async Task<Dictionary<ushort, long>> LoadLastSettledTerritoryWarsAsync(SqlConnection c, SqlTransaction? tx)
    {
        await using var cmd = new SqlCommand("SELECT Territory,DATEDIFF_BIG(second,'1970-01-01',MAX(SettledAt)) FROM dbo.TTerritoryWarSettled GROUP BY Territory", c, tx);
        await using var r = await cmd.ExecuteReaderAsync();
        var map = new Dictionary<ushort, long>();
        while (await r.ReadAsync()) map[r.GetUShortSafe(0)] = r.GetInt64(1);
        return map;
    }

    public async Task<List<CastleWarRow>> LoadCastleWarsAsync()
    {
        await using var c = await OpenAsync(default);
        await using var cmd = new SqlCommand("SELECT Castle,WarId,EndUnix,Payload FROM dbo.TCastleWar ORDER BY Castle", c);
        await using var r = await cmd.ExecuteReaderAsync();
        var list = new List<CastleWarRow>();
        while (await r.ReadAsync()) list.Add(new(r.GetUShortSafe(0), r.GetGuid(1), r.GetInt64(2), r.GetString(3)));
        return list;
    }
}
