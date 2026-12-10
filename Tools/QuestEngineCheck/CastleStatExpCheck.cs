using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;

/// <summary>Issue #92 / migration 073: runs TSaveCastleStatExp in one transaction that is always rolled back, including the
/// migration's table when it is not applied yet (argument: the migration file), so QUEST_TEST_DB may be the live TGame_gsp.
/// Checks: the first call stores the stats and the marker; replaying the id changes nothing, even with other values; the replay returns the stored stats (a commit whose answer was lost); a new id
/// for the same guild pays again. TGUILDSTATSTABLE has no identity column, so there is no seed to restore.</summary>
internal static class CastleStatExpCheck
{
    private const int Guild = 990921;

    public static async Task RunAsync(string migrationFile)
    {
        var connection = Environment.GetEnvironmentVariable("QUEST_TEST_DB") ?? throw new InvalidOperationException("QUEST_TEST_DB required");
        await using var db = new SqlConnection(connection);
        await db.OpenAsync();
        await using var tx = (SqlTransaction)await db.BeginTransactionAsync();
        static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
        async Task Exec(string sql) { await using var q = new SqlCommand(sql, db, tx); await q.ExecuteNonQueryAsync(); }
        async Task<long> Scalar(string sql)
        {
            await using var q = new SqlCommand(sql, db, tx);
            return Convert.ToInt64(await q.ExecuteScalarAsync());
        }
        async Task<(bool Paid, int Point, int Level, int Exp)> Apply(Guid id, byte point, byte level, int exp)
        {
            await using var q = new SqlCommand("dbo.TSaveCastleStatExp", db, tx) { CommandType = CommandType.StoredProcedure };
            q.Parameters.AddWithValue("@SettlementId", id);
            q.Parameters.AddWithValue("@dwGuildID", Guild);
            q.Parameters.AddWithValue("@bSkillPoint", point);
            q.Parameters.AddWithValue("@bLevel", level);
            q.Parameters.AddWithValue("@dwExp", exp);
            var applied = new SqlParameter("@bApplied", SqlDbType.Bit) { Direction = ParameterDirection.Output };
            var op = new SqlParameter("@bOutSkillPoint", SqlDbType.TinyInt) { Direction = ParameterDirection.Output };
            var ol = new SqlParameter("@bOutLevel", SqlDbType.TinyInt) { Direction = ParameterDirection.Output };
            var oe = new SqlParameter("@dwOutExp", SqlDbType.Int) { Direction = ParameterDirection.Output };
            q.Parameters.Add(applied); q.Parameters.Add(op); q.Parameters.Add(ol); q.Parameters.Add(oe);
            await q.ExecuteNonQueryAsync();
            return ((bool)applied.Value, Convert.ToInt32(op.Value), Convert.ToInt32(ol.Value), Convert.ToInt32(oe.Value));
        }
        try
        {
            if (await Scalar("SELECT COUNT(*) FROM sys.procedures WHERE name = 'TSaveCastleStatExp'") == 0)
                foreach (var batch in System.Text.RegularExpressions.Regex.Split(await File.ReadAllTextAsync(migrationFile), @"^\s*GO\s*$", System.Text.RegularExpressions.RegexOptions.Multiline))
                    if (!batch.TrimStart().StartsWith("USE ", StringComparison.OrdinalIgnoreCase) && batch.Trim().Length != 0) await Exec(batch);
            Require(await Scalar($"SELECT COUNT(*) FROM TGUILDSTATSTABLE WHERE dwGuildID={Guild}") == 0, "Probe guild already has stats");
            var first = Guid.NewGuid();
            Require(await Apply(first, 1, 2, 2000) == (true, 1, 2, 2000), "First payment not applied or not echoed back");
            Require(await Scalar($"SELECT COUNT(*) FROM TGUILDSTATSTABLE WHERE dwGuildID={Guild} AND bSkillPoint=1 AND bLevel=2 AND dwExp=2000") == 1, "Stats not stored");
            Require(await Scalar($"SELECT COUNT(*) FROM TCastleStatExpSettlement WHERE SettlementId='{first}' AND GuildId={Guild}") == 1, "Marker missing");
            Require(await Apply(first, 9, 9, 9999) == (false, 1, 2, 2000), "Replay applied, or did not return the stored stats");
            Require(await Scalar($"SELECT COUNT(*) FROM TGUILDSTATSTABLE WHERE dwGuildID={Guild} AND bSkillPoint=1 AND bLevel=2 AND dwExp=2000") == 1, "Replay changed the stats");
            Require((await Apply(Guid.NewGuid(), 1, 2, 4000)).Paid, "A new settlement was refused");
            Require(await Scalar($"SELECT dwExp FROM TGUILDSTATSTABLE WHERE dwGuildID={Guild}") == 4000, "Second settlement not stored");
            Console.WriteLine(JsonSerializer.Serialize(new { Issue = 92, PaidWithMarker = true, ReplayNoOp = true, NewIdPays = true, RolledBack = true }));
        }
        finally { await tx.RollbackAsync(); }
    }
}
