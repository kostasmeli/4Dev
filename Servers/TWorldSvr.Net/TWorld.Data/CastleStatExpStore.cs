using System.Data;
using Microsoft.Data.SqlClient;

namespace TWorld.Data;

/// <summary>What <see cref="ICastleStatExpStore.ApplyCastleStatExpAsync"/> left in SQL: whether this call paid, and the guild's stored stats afterwards.</summary>
public readonly record struct CastleStatExpResult(bool Paid, byte SkillPoint, byte Level, uint Exp);

public interface ICastleStatExpStore
{
    /// <summary>Saves the guild's new stats and marks the castle settlement as paid in one SQL transaction (migration 073).
    /// When the settlement was already paid nothing changes and the stored stats are returned. Throws when SQL fails.</summary>
    Task<CastleStatExpResult> ApplyCastleStatExpAsync(Guid settlement, uint guildId, byte skillPoint, byte level, uint exp, CancellationToken ct = default);
}

public sealed partial class GameDatabase : ICastleStatExpStore
{
    /// <summary>Start-up: migration 073 is required. No silent fallback to an unrecorded payment.</summary>
    public async Task VerifyCastleStatExpSchemaAsync(CancellationToken ct = default)
    {
        await using var c = await OpenAsync(ct);
        await using var cmd = new SqlCommand("SELECT OBJECT_ID(N'dbo.TCastleStatExpSettlement', N'U'), OBJECT_ID(N'dbo.TSaveCastleStatExp', N'P')", c);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct) || r.IsDBNull(0) || r.IsDBNull(1))
            throw new InvalidOperationException("Migration 073 (TCastleStatExpSettlement, TSaveCastleStatExp) is not applied; apply it before starting the world.");
    }

    public async Task<CastleStatExpResult> ApplyCastleStatExpAsync(Guid settlement, uint guildId, byte skillPoint, byte level, uint exp, CancellationToken ct = default)
    {
        await using var c = await OpenAsync(ct);
        var applied = SqlProc.Out("@bApplied", SqlDbType.Bit);
        var point = SqlProc.Out("@bOutSkillPoint", SqlDbType.TinyInt);
        var lvl = SqlProc.Out("@bOutLevel", SqlDbType.TinyInt);
        var xp = SqlProc.Out("@dwOutExp", SqlDbType.Int);
        await SqlProc.ExecAsync(c, "TSaveCastleStatExp", null, new[]
        {
            SqlProc.In("@SettlementId", SqlDbType.UniqueIdentifier, settlement),
            SqlProc.In("@dwGuildID", SqlDbType.Int, unchecked((int)guildId)),
            SqlProc.In("@bSkillPoint", SqlDbType.TinyInt, skillPoint),
            SqlProc.In("@bLevel", SqlDbType.TinyInt, level),
            SqlProc.In("@dwExp", SqlDbType.Int, unchecked((int)exp)),
            applied, point, lvl, xp,
        }, ct);
        return new CastleStatExpResult(applied.Value is true, point.AsByte(), lvl.AsByte(), xp.AsUInt());
    }
}
