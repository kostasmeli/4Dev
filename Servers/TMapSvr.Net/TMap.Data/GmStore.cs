using System.Data;
using Microsoft.Data.SqlClient;

namespace TMap.Data;

/// <summary>The GM writes the map makes (MapService.Gm.cs).</summary>
public interface IGmStore
{
    /// <summary><c>TCMGiftLog</c> (C++ <c>CSPTCMGiftLog</c>): a gift given (or its error gift), which the world reads back to refuse a
    /// gift that may be taken only so often.</summary>
    Task GiftLogAsync(uint userId, uint charId, ushort giftId, uint gmCharId, ushort errId);

    /// <summary><c>TGmItemGrantLogAdd</c> (migration 068): one audit row per GM item grant attempt, failures included.</summary>
    Task ItemGrantLogAsync(GmItemGrantLogRow row);
}

/// <summary>One GM item grant attempt as logged in <c>TGMITEMGRANTLOG</c>. Magic/Value hold the 6 option slots.</summary>
public sealed record GmItemGrantLogRow(string Operator, uint CharId, string Target, ushort ItemId, byte Count, byte Level,
    byte GradeEffect, byte Gem, byte Refine, byte[] Magic, ushort[] Value, byte Result);

public sealed partial class GameDatabase : IGmStore
{
    public async Task GiftLogAsync(uint userId, uint charId, ushort giftId, uint gmCharId, ushort errId)
    {
        await using var c = await OpenAsync(default);
        await SqlProc.ExecAsync(c, "TCMGiftLog", null, new[]
        {
            SqlProc.In("@u", SqlDbType.Int, unchecked((int)userId)), SqlProc.In("@c", SqlDbType.Int, unchecked((int)charId)),
            SqlProc.In("@g", SqlDbType.SmallInt, unchecked((short)giftId)), SqlProc.In("@gm", SqlDbType.Int, unchecked((int)gmCharId)),
            SqlProc.In("@e", SqlDbType.SmallInt, unchecked((short)errId)),
        }, default);
    }

    public async Task ItemGrantLogAsync(GmItemGrantLogRow row)
    {
        await using var c = await OpenAsync(default);
        var p = new List<SqlParameter>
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
        await SqlProc.ExecAsync(c, "TGmItemGrantLogAdd", null, p.ToArray(), default);
    }
}
