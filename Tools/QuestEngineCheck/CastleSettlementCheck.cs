using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using TMap.Data;

/// <summary>Issues #73/#78 / migration 072: runs the real castle settlement (journal, <c>TSaveCastleOccupy</c>, reward letters, stat exp
/// claim) through <see cref="GameDatabase"/> inside one transaction that is always rolled back, creating the settlement tables
/// from the migration file inside that transaction when they do not exist yet, so it may point <c>QUEST_TEST_DB</c> at the live
/// <c>TGame_gsp</c>. Checks: the settlement applies the occupation and the letter once; replaying its id runs nothing; the offline
/// winner's stat exp is added once with the level-up rule; a castle taken by no guild is refused and leaves the castle alone.</summary>
internal static class CastleSettlementCheck
{
    private const long Winner = 990721, GuildId = 990072;
    private const short Castle = 7300;

    private const string Setup = """
        DECLARE @template int = (SELECT TOP 1 dwCharID FROM TCHARTABLE ORDER BY dwCharID);
        DECLARE @cols nvarchar(max) = (SELECT STRING_AGG(QUOTENAME(name), ',') FROM sys.columns
          WHERE object_id = OBJECT_ID('TCHARTABLE') AND name NOT IN ('dwCharID','dwUserID','szName') AND is_computed = 0);
        DECLARE @sql nvarchar(max) = N'SET IDENTITY_INSERT TCHARTABLE ON;INSERT TCHARTABLE (dwCharID,dwUserID,szName,' + @cols
          + N') SELECT 990721,990721,''T72Winner'',' + @cols + N' FROM TCHARTABLE WHERE dwCharID=' + CAST(@template AS nvarchar(12))
          + N';SET IDENTITY_INSERT TCHARTABLE OFF;';
        EXEC (@sql);
        UPDATE TCHARTABLE SET bCountry = 1, bDelete = 0, bStatLevel = 1, bStatPoint = 0, dwStatExp = 500 WHERE dwCharID = 990721;
        SET IDENTITY_INSERT TGUILDTABLE ON;
        INSERT TGUILDTABLE (dwID, szName, dwChief, bStatus, timeEstablish) VALUES (990072, 'T72Guild', 990721, 0, GETDATE());
        SET IDENTITY_INSERT TGUILDTABLE OFF;
        INSERT TCASTLETABLE (wCastle, bCountry, dwGuildID, dateWarTime, szHero) VALUES (7300, 0, 0, '2030-01-01', 'OldHero');
        INSERT TCASTLEAPPLICANTTABLE (wCastleID, dwCharID, bCamp) VALUES (7300, 990721, 1);
        """;

    public static async Task RunAsync(string migrationFile)
    {
        var connection = Environment.GetEnvironmentVariable("QUEST_TEST_DB") ?? throw new InvalidOperationException("QUEST_TEST_DB required");
        await using var db = new SqlConnection(connection);
        await db.OpenAsync();
        var seeds = await IdentitySeeds.CaptureAsync(db, "TCHARTABLE", "TGUILDTABLE", "TPOSTTABLE");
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
            // step 1 also deletes the war's snapshot row, so migration 075 (next to the given file) is part of the schema under test
            foreach (var (table, file) in new[] { ("TCastleSettlement", migrationFile), ("TCastleWar", Path.Combine(Path.GetDirectoryName(migrationFile)!, "075_castle_war_state.sql")) })
                if (await Text($"SELECT COUNT(*) FROM sys.tables WHERE name = '{table}'") == "0")
                    foreach (var batch in Regex.Split(await File.ReadAllTextAsync(file), @"^\s*GO\s*$", RegexOptions.Multiline))
                        if (!batch.TrimStart().StartsWith("USE ", StringComparison.OrdinalIgnoreCase) && batch.Trim().Length != 0) await Exec(batch);
            await Exec("SET XACT_ABORT OFF");
            await Exec(Setup);
            ushort template = ushort.Parse(await Text("SELECT TOP 1 wItemID FROM TITEMCHART ORDER BY wItemID"));
            var letter = new OperatorPostIntent(Guid.NewGuid(), (uint)Winner, "T72Winner", "Castle reward", "", 2, 0, 500, 0, 1793376000,
                [new ItemSaveData(0, 2, 0, 0, template, 1, 5, 0, 100, 90, 0, 0, 0, [1, 2, 3, 4, 5, 6], [11, 12, 13, 14, 15, 16], [21, 22, 23, 24, 25, 26], 0, 0)]);
            var s = new CastleSettlement(Guid.NewGuid(), (ushort)Castle, 1, (uint)GuildId, 0, [letter], [(uint)Winner], 1000);

            await GameDatabase.RecordCastleSettlementAsync(db, tx, s);
            Require(await Text($"SELECT COUNT(*) FROM TCastleSettlement WHERE SettlementId='{s.Id}' AND AppliedAt IS NULL") == "1" &&
                await Text($"SELECT COUNT(*) FROM TCastleSettlementStatExp WHERE SettlementId='{s.Id}' AND AppliedAt IS NULL") == "1", "The settlement was not journaled before its side effects");
            Require(await Text($"SELECT dwGuildID FROM TCASTLETABLE WHERE wCastle={Castle}") == "0", "Journaling changed the castle");

            var applied = await GameDatabase.ApplyCastleSettlementAsync(db, tx, s);
            Require(applied.Ret == 0 && applied.Country == 1 && applied.Posts.Count == 1, $"Apply result {applied}");
            Require(await Text($"SELECT dwGuildID FROM TCASTLETABLE WHERE wCastle={Castle}") == GuildId.ToString() &&
                await Text($"SELECT CONVERT(varchar(10), dateWarTime, 120) FROM TCASTLETABLE WHERE wCastle={Castle}") == "2030-01-08", "Occupation not applied once");
            Require(await Text($"SELECT COUNT(*) FROM TCASTLEAPPLICANTTABLE WHERE wCastleID={Castle}") == "0", "Applicants not wiped");
            Require(await Text($"SELECT COUNT(*) FROM TPOSTTABLE WHERE dwCharID={Winner} AND dwSilver=500 AND bContain=1") == "1" &&
                await Text($"SELECT COUNT(*) FROM TITEMTABLE WHERE dwOwnerID={Winner} AND bStorageType=2 AND dwStorageID={applied.Posts[0].PostId} AND bCount=5") == "1", "Reward letter missing");

            var replay = await GameDatabase.ApplyCastleSettlementAsync(db, tx, s);                 // the same id again: a crash-after-commit replay
            Require(replay.Ret == 0 && replay.Posts.Count == 0, $"Replay result {replay}");
            Require(await Text($"SELECT CONVERT(varchar(10), dateWarTime, 120) FROM TCASTLETABLE WHERE wCastle={Castle}") == "2030-01-08" &&
                await Text($"SELECT COUNT(*) FROM TPOSTTABLE WHERE dwCharID={Winner}") == "1", "Replay moved the war again or mailed twice");

            Require(await GameDatabase.ClaimCastleStatExpAsync(db, tx, s.Id, (uint)Winner), "Stat exp claim refused");
            Require(await Text($"SELECT CAST(bStatLevel AS varchar)+'/'+CAST(bStatPoint AS varchar)+'/'+CAST(dwStatExp AS varchar) FROM TCHARTABLE WHERE dwCharID={Winner}") == "2/1/0",
                "Stat exp level-up rule not applied");
            Require(!await GameDatabase.ClaimCastleStatExpAsync(db, tx, s.Id, (uint)Winner), "Stat exp claimed twice");
            Require(await Text($"SELECT CAST(bStatLevel AS varchar)+'/'+CAST(dwStatExp AS varchar) FROM TCHARTABLE WHERE dwCharID={Winner}") == "2/0", "A second claim changed the character");
            await Exec($"UPDATE TCastleSettlement SET WorldAckedAt = SYSUTCDATETIME() WHERE SettlementId = '{s.Id}'");

            // a stat level already at 255 stays (the C++ byte wrapped to 0)
            var capped = new CastleSettlement(Guid.NewGuid(), (ushort)Castle, 0, (uint)GuildId, 0, [], [(uint)Winner], 1000);
            await GameDatabase.RecordCastleSettlementAsync(db, tx, capped);
            await Exec($"UPDATE TCHARTABLE SET bStatLevel = 255, bStatPoint = 255, dwStatExp = 400000 WHERE dwCharID = {Winner}");
            Require(await GameDatabase.ClaimCastleStatExpAsync(db, tx, capped.Id, (uint)Winner), "Capped claim refused");
            Require(await Text($"SELECT CAST(bStatLevel AS varchar)+'/'+CAST(bStatPoint AS varchar)+'/'+CAST(dwStatExp AS varchar) FROM TCHARTABLE WHERE dwCharID={Winner}") == "255/255/401000",
                "The stat level wrapped at 255");

            var refused = new CastleSettlement(Guid.NewGuid(), (ushort)Castle, 1, 0, 0, [], [(uint)Winner], 1000);
            await GameDatabase.RecordCastleSettlementAsync(db, tx, refused);
            var no = await GameDatabase.ApplyCastleSettlementAsync(db, tx, refused);
            Require(no.Ret != 0 && no.Posts.Count == 0, $"Guildless result {no}");
            Require(await Text($"SELECT dwGuildID FROM TCASTLETABLE WHERE wCastle={Castle}") == GuildId.ToString() &&
                await Text($"SELECT COUNT(*) FROM TCastleSettlementStatExp WHERE SettlementId='{refused.Id}' AND AppliedAt IS NULL") == "0", "A refused settlement changed the castle or owes stat exp");
            Console.WriteLine(JsonSerializer.Serialize(new { Issues = new[] { 73, 78 }, JournaledFirst = true, OccupationOnce = true, LetterOnce = true, ReplayIsNoOp = true, StatExpOnce = true, RefusedKeepsOwner = true, RolledBack = true }));
        }
        finally
        {
            await tx.RollbackAsync();
            await seeds.RestoreAsync();
        }
    }
}
