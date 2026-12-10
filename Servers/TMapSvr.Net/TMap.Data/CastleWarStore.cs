using System.Data;
using Microsoft.Data.SqlClient;

namespace TMap.Data;

/// <summary>A running castle war's snapshot (migration 075, issue #74): the id its settlement will carry, the absolute end (Unix
/// seconds) and the state the Map rebuilds the war from.</summary>
public sealed record CastleWarRow(ushort Castle, Guid WarId, long EndUnix, string Payload);

public interface ICastleWarStore
{
    /// <summary>Replaces the castle's snapshot; a no-op when a settlement with that war id exists (a late snapshot never revives a settled war).</summary>
    Task SaveCastleWarAsync(CastleWarRow war);
    Task<List<CastleWarRow>> LoadCastleWarsAsync();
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
BEGIN
    UPDATE dbo.TCastleWar WITH(UPDLOCK,HOLDLOCK) SET WarId=@id,EndUnix=@end,Payload=@payload,UpdatedAt=SYSUTCDATETIME() WHERE Castle=@castle;
    IF @@ROWCOUNT=0 INSERT dbo.TCastleWar(Castle,WarId,EndUnix,Payload) VALUES(@castle,@id,@end,@payload);
END", c, tx);
        cmd.Parameters.AddRange([SqlProc.In("@castle", SqlDbType.SmallInt, unchecked((short)war.Castle)), SqlProc.In("@id", SqlDbType.UniqueIdentifier, war.WarId),
            SqlProc.In("@end", SqlDbType.BigInt, war.EndUnix), SqlProc.In("@payload", SqlDbType.NVarChar, war.Payload, -1)]);
        await cmd.ExecuteNonQueryAsync();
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
