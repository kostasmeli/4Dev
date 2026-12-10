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
    private const short Castle = 7301, Fort = 7302;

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
            // migration 075 is the given file, 076 (issue #106) sits next to it
            foreach (var (table, file) in new[] { ("TCastleWar", migrationFile), ("TTerritoryWarSettled", Path.Combine(Path.GetDirectoryName(migrationFile)!, "076_territory_war_settled.sql")) })
                if (await Text($"SELECT COUNT(*) FROM sys.tables WHERE name = '{table}'") == "0")
                    foreach (var batch in Regex.Split(await File.ReadAllTextAsync(file), @"^\s*GO\s*$", RegexOptions.Multiline))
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

            // Issue #106: a fort / mission / sky garden war's result, in the transaction of the territory's occupation proc.
            Require(await Text($"SELECT COUNT(*) FROM TCastleWar WHERE Castle={Fort}") == "0", "The test fort already has a war row");
            var fortWar = Guid.NewGuid();
            await GameDatabase.SaveCastleWarAsync(db, tx, new((ushort)Fort, fortWar, 0, "{\"v\":1}"));
            Require(await Text($"SELECT COUNT(*) FROM TCastleWar WHERE Castle={Fort}") == "1", "The fort's snapshot was not written");
            // The shipped save paths, inside this transaction: the proc runs (territory 7302 is no mission, garden or fort: refused, nothing changed)
            // and the war is settled in the same transaction with the proc's answer; a repeat finds the id recorded and returns that answer.
            int missionRet = await GameDatabase.SaveMissionOccupyAsync(db, tx, (ushort)Fort, 1, 0, 1, fortWar);
            Require(missionRet != 0, "The proc accepted a mission that does not exist");
            Require(await Text($"SELECT CAST(Ret AS varchar)+'/'+CAST(Country AS varchar) FROM TTerritoryWarSettled WHERE WarId='{fortWar}'") == $"{missionRet}/1", "The settled war does not keep the proc's answer");
            Require(await GameDatabase.SaveMissionOccupyAsync(db, tx, (ushort)Fort, 1, 0, 2, fortWar) == missionRet, "A settled war's mission result ran its proc again");
            Require(await Text($"SELECT Country FROM TTerritoryWarSettled WHERE WarId='{fortWar}'") == "1", "A repeat changed the recorded answer");
            var skyWar = Guid.NewGuid();
            int skyRet = await GameDatabase.SaveSkyGardenOccupyAsync(db, tx, 1, (ushort)Fort, 1, skyWar);
            Require(skyRet != 0, "The proc accepted a garden that does not exist");
            Require(await GameDatabase.SaveSkyGardenOccupyAsync(db, tx, 2, (ushort)Fort, 1, skyWar) == skyRet, "A settled war's garden result ran its proc again");
            var localWar = Guid.NewGuid();
            var localFirst = await GameDatabase.SaveLocalOccupyAsync(db, tx, (ushort)Fort, 1, 0, 0, localWar);
            Require(await GameDatabase.SaveLocalOccupyAsync(db, tx, (ushort)Fort, 1, 0, 0, localWar) == localFirst, "A settled war's fort result did not return its recorded answer");
            Require(await Text($"SELECT COUNT(*) FROM TTerritoryWarSettled WHERE WarId IN('{skyWar}','{localWar}')") == "2", "The garden and fort saves did not settle their wars");
            var last = await GameDatabase.LoadLastSettledTerritoryWarsAsync(db, tx);
            Require(last.TryGetValue((ushort)Fort, out long at) && Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - at) < 120, "The latest settled time of the territory is wrong");
            Require(await Text($"SELECT COUNT(*) FROM TCastleWar WHERE WarId='{fortWar}'") == "0", "Settling did not delete the war row");
            Require(await Text($"SELECT COUNT(*) FROM TTerritoryWarSettled WHERE WarId='{fortWar}' AND Territory={Fort}") == "1", "Settling did not record the war id");
            await GameDatabase.SettleTerritoryWarAsync(db, tx, fortWar, (ushort)Fort);                // idempotent
            Require(await Text($"SELECT COUNT(*) FROM TTerritoryWarSettled WHERE WarId='{fortWar}'") == "1", "Settling twice recorded the id twice");
            await GameDatabase.SaveCastleWarAsync(db, tx, new((ushort)Fort, fortWar, 0, "{\"v\":2}"));   // a late snapshot
            Require(await Text($"SELECT COUNT(*) FROM TCastleWar WHERE Castle={Fort}") == "0", "A late snapshot revived a settled territory war");
            await GameDatabase.SettleTerritoryWarAsync(db, tx, Guid.Empty, (ushort)Fort);              // a result that ends no war the Map knows of
            Require(await Text($"SELECT COUNT(*) FROM TTerritoryWarSettled WHERE WarId='{Guid.Empty}'") == "0", "An empty war id was recorded");
            var old = Guid.NewGuid();
            await Exec($"INSERT TTerritoryWarSettled(WarId,Territory,SettledAt) VALUES('{old}',{Fort},DATEADD(day,-8,SYSUTCDATETIME()))");
            await GameDatabase.SettleTerritoryWarAsync(db, tx, Guid.NewGuid(), (ushort)Fort);
            Require(await Text($"SELECT COUNT(*) FROM TTerritoryWarSettled WHERE WarId='{old}'") == "0", "A settled id older than 7 days was kept");
            Console.WriteLine(JsonSerializer.Serialize(new { Issue = 74, UpsertCreates = true, UpsertReplaces = true, StepOneDeletes = true, LateSnapshotIsNoOp = true,
                Issue106 = new { ShippedSavesInTransaction = true, SelfGuardReturnsTheRecordedAnswer = true, LastSettled = true, SettleDeletesAndRecords = true, SettleIsIdempotent = true, LateSnapshotIsNoOp = true, OldIdsPruned = true }, RolledBack = true }));
        }
        finally { await tx.RollbackAsync(); }
    }
}
