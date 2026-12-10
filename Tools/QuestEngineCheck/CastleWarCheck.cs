using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using TMap.Data;

/// <summary>Issue #74 / migration 075: runs the castle war snapshot SQL through <see cref="GameDatabase"/> inside one transaction that is
/// always rolled back, creating <c>TCastleWar</c> from the migration file inside that transaction when it does not exist yet, so it may
/// point <c>QUEST_TEST_DB</c> at the live <c>TGame_gsp</c>. Checks: the upsert creates, then replaces, the castle's row; journaling the
/// war's settlement (step 1) deletes the row in the same transaction; an upsert after the settlement row exists changes nothing.
/// Needs migration 072 (the settlement tables).</summary>
internal static class CastleWarCheck
{
    private const short Castle = 7301;

    public static async Task RunAsync(string migrationFile)
    {
        var connection = Environment.GetEnvironmentVariable("QUEST_TEST_DB") ?? throw new InvalidOperationException("QUEST_TEST_DB required");
        await using var db = new SqlConnection(connection);
        await db.OpenAsync();
        await using var tx = (SqlTransaction)await db.BeginTransactionAsync();
        static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
        async Task<string> Text(string sql)
        {
            await using var q = new SqlCommand(sql, db, tx);
            return Convert.ToString(await q.ExecuteScalarAsync()) ?? "";
        }
        async Task Exec(string sql) { await using var q = new SqlCommand(sql, db, tx); await q.ExecuteNonQueryAsync(); }
        try
        {
            Require(await Text("SELECT COUNT(*) FROM sys.tables WHERE name = 'TCastleSettlement'") != "0", "Migration 072 is required");
            if (await Text("SELECT COUNT(*) FROM sys.tables WHERE name = 'TCastleWar'") == "0")
                foreach (var batch in Regex.Split(await File.ReadAllTextAsync(migrationFile), @"^\s*GO\s*$", RegexOptions.Multiline))
                    if (!batch.TrimStart().StartsWith("USE ", StringComparison.OrdinalIgnoreCase) && batch.Trim().Length != 0) await Exec(batch);
            await Exec("SET XACT_ABORT OFF");
            Require(await Text($"SELECT COUNT(*) FROM TCastleWar WHERE Castle={Castle}") == "0", "The test castle already has a war row");

            var war = Guid.NewGuid();
            await GameDatabase.SaveCastleWarAsync(db, tx, new((ushort)Castle, war, 1_800_000_000, "{\"v\":1}"));
            Require(await Text($"SELECT LOWER(CAST(WarId AS varchar(40)))+'/'+CAST(EndUnix AS varchar)+'/'+Payload FROM TCastleWar WHERE Castle={Castle}") == $"{war}/1800000000/{{\"v\":1}}", "The upsert did not create the row");
            await GameDatabase.SaveCastleWarAsync(db, tx, new((ushort)Castle, war, 1_800_000_500, "{\"v\":2}"));
            Require(await Text($"SELECT COUNT(*) FROM TCastleWar WHERE Castle={Castle}") == "1" &&
                await Text($"SELECT CAST(EndUnix AS varchar)+'/'+Payload FROM TCastleWar WHERE Castle={Castle}") == "1800000500/{\"v\":2}", "The upsert did not replace the row");

            var settlement = new CastleSettlement(war, (ushort)Castle, 1, 0, 0, [], [], 0);
            await GameDatabase.RecordCastleSettlementAsync(db, tx, settlement);                    // step 1
            Require(await Text($"SELECT COUNT(*) FROM TCastleWar WHERE WarId='{war}'") == "0", "Step 1 did not delete the war row");
            Require(await Text($"SELECT COUNT(*) FROM TCastleSettlement WHERE SettlementId='{war}'") == "1", "Step 1 did not journal the settlement");

            await GameDatabase.SaveCastleWarAsync(db, tx, new((ushort)Castle, war, 1_800_001_000, "{\"v\":3}"));   // a late snapshot
            Require(await Text($"SELECT COUNT(*) FROM TCastleWar WHERE Castle={Castle}") == "0", "A late snapshot revived a settled war");

            var next = Guid.NewGuid();                                                              // the castle's next war is unaffected
            await GameDatabase.SaveCastleWarAsync(db, tx, new((ushort)Castle, next, 1_800_002_000, "{\"v\":4}"));
            Require(await Text($"SELECT LOWER(CAST(WarId AS varchar(40))) FROM TCastleWar WHERE Castle={Castle}") == next.ToString(), "The next war's snapshot was refused");
            Console.WriteLine(JsonSerializer.Serialize(new { Issue = 74, UpsertCreates = true, UpsertReplaces = true, StepOneDeletes = true, LateSnapshotIsNoOp = true, RolledBack = true }));
        }
        finally { await tx.RollbackAsync(); }
    }
}
