using System.Data;

namespace TWorld.Data;

public interface ICastleStatExpStore
{
    /// <summary>Saves the guild's new stats and marks the castle settlement as paid in one SQL transaction (migration 073).
    /// Returns false, changing nothing, when the settlement was already paid. Throws when SQL fails.</summary>
    Task<bool> ApplyCastleStatExpAsync(Guid settlement, uint guildId, byte skillPoint, byte level, uint exp, CancellationToken ct = default);
}

public sealed partial class GameDatabase : ICastleStatExpStore
{
    public async Task<bool> ApplyCastleStatExpAsync(Guid settlement, uint guildId, byte skillPoint, byte level, uint exp, CancellationToken ct = default)
    {
        await using var c = await OpenAsync(ct);
        var applied = SqlProc.Out("@bApplied", SqlDbType.Bit);
        await SqlProc.ExecAsync(c, "TSaveCastleStatExp", null, new[]
        {
            SqlProc.In("@SettlementId", SqlDbType.UniqueIdentifier, settlement),
            SqlProc.In("@dwGuildID", SqlDbType.Int, unchecked((int)guildId)),
            SqlProc.In("@bSkillPoint", SqlDbType.TinyInt, skillPoint),
            SqlProc.In("@bLevel", SqlDbType.TinyInt, level),
            SqlProc.In("@dwExp", SqlDbType.Int, unchecked((int)exp)),
            applied,
        }, ct);
        return applied.Value is true;
    }
}
