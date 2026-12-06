using System.Data;

namespace TWorld.Data;

/// <summary>One GM item grant attempt as logged in <c>TGMITEMGRANTLOG</c> (migration 068). Magic/Value hold the 6 option slots.</summary>
public sealed record GmItemGrantLogRow(string Operator, uint CharId, string Target, ushort ItemId, byte Count, byte Level,
    byte GradeEffect, byte Gem, byte Refine, byte[] Magic, ushort[] Value, byte Result);

public interface IGmItemGrantStore
{
    Task LogItemGrantAsync(GmItemGrantLogRow row, CancellationToken ct = default);
}

public sealed partial class GameDatabase : IGmItemGrantStore
{
    /// <summary>TGmItemGrantLogAdd — one audit row per grant attempt the world rejects itself.</summary>
    public async Task LogItemGrantAsync(GmItemGrantLogRow row, CancellationToken ct = default)
    {
        await using var c = await OpenAsync(ct);
        var p = new List<Microsoft.Data.SqlClient.SqlParameter>
        {
            SqlProc.In("@szOperator", SqlDbType.NVarChar, row.Operator, 64),
            SqlProc.In("@dwCharID", SqlDbType.Int, unchecked((int)row.CharId)),
            SqlProc.In("@szTarget", SqlDbType.NVarChar, row.Target, 64),
            SqlProc.In("@wItemID", SqlDbType.Int, (int)row.ItemId),
            SqlProc.In("@bCount", SqlDbType.TinyInt, row.Count),
            SqlProc.In("@bLevel", SqlDbType.TinyInt, row.Level),
            SqlProc.In("@bGradeEffect", SqlDbType.TinyInt, row.GradeEffect),
            SqlProc.In("@bGem", SqlDbType.TinyInt, row.Gem),
            SqlProc.In("@bRefine", SqlDbType.TinyInt, row.Refine),
        };
        for (int i = 0; i < 6; i++) p.Add(SqlProc.In($"@bMagic{i + 1}", SqlDbType.TinyInt, row.Magic[i]));
        for (int i = 0; i < 6; i++) p.Add(SqlProc.In($"@wValue{i + 1}", SqlDbType.Int, (int)row.Value[i]));
        p.Add(SqlProc.In("@bResult", SqlDbType.TinyInt, row.Result));
        await SqlProc.ExecAsync(c, "TGmItemGrantLogAdd", null, p.ToArray(), ct);
    }
}
