using System.Text.Json;
using Microsoft.Data.SqlClient;
using TMap.Data;

/// <summary>Issue #64 / migration 074: runs the SendBack operation (a cash item's row moves into an operator letter) through
/// <see cref="GameDatabase"/>'s receipt-guarded operation. One transaction, always rolled back, including migration 074's
/// check constraint when it is not applied yet (argument: the migration file), so it may point <c>QUEST_TEST_DB</c> at the live
/// <c>TGame_gsp</c>. Checks: the letter, the item under it (same dlID, the old row gone) and the receipt appear together; a
/// replay runs nothing; an item that cannot move (its id owned by another character) leaves no header behind.</summary>
internal static class CashItemBackCheck
{
    private const string Setup = """
        DECLARE @template int = (SELECT TOP 1 dwCharID FROM TCHARTABLE ORDER BY dwCharID);
        DECLARE @cols nvarchar(max) = (SELECT STRING_AGG(QUOTENAME(name), ',') FROM sys.columns
          WHERE object_id = OBJECT_ID('TCHARTABLE') AND name NOT IN ('dwCharID','dwUserID','szName') AND is_computed = 0);
        DECLARE @sql nvarchar(max) = N'SET IDENTITY_INSERT TCHARTABLE ON;' + (SELECT STRING_AGG(CAST(
          N'INSERT TCHARTABLE (dwCharID,dwUserID,szName,' + @cols + N') SELECT ' + v.id + N',' + v.id + N',''' + v.name + N''',' + @cols
          + N' FROM TCHARTABLE WHERE dwCharID=' + CAST(@template AS nvarchar(12)) + N';' AS nvarchar(max)), N'')
          FROM (VALUES (N'990641', N'T64Owner'), (N'990642', N'T64Other')) AS v(id, name))
          + N'SET IDENTITY_INSERT TCHARTABLE OFF;';
        EXEC (@sql);
        """;

    public static async Task RunAsync(string migrationFile)
    {
        var connection = Environment.GetEnvironmentVariable("QUEST_TEST_DB") ?? throw new InvalidOperationException("QUEST_TEST_DB required");
        await using var db = new SqlConnection(connection);
        await db.OpenAsync();
        var seeds = await IdentitySeeds.CaptureAsync(db, "TCHARTABLE", "TPOSTTABLE");
        await using var tx = (SqlTransaction)await db.BeginTransactionAsync();
        static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
        async Task<long> Scalar(string sql)
        {
            await using var q = new SqlCommand(sql, db, tx);
            return Convert.ToInt64(await q.ExecuteScalarAsync());
        }
        async Task Exec(string sql) { await using var q = new SqlCommand(sql, db, tx); await q.ExecuteNonQueryAsync(); }
        try
        {
            if (await Scalar("SELECT COUNT(*) FROM sys.check_constraints WHERE name = 'CK_TPostOperation_Kind' AND definition LIKE '%[[]Kind]=(9)%'") == 0)
                foreach (var batch in System.Text.RegularExpressions.Regex.Split(await File.ReadAllTextAsync(migrationFile), @"^\s*GO\s*$", System.Text.RegularExpressions.RegexOptions.Multiline))
                    if (!batch.TrimStart().StartsWith("USE ", StringComparison.OrdinalIgnoreCase) && batch.Trim().Length != 0) await Exec(batch);
            await Exec("SET XACT_ABORT OFF"); // the migration turns it on for the session; the failure probe needs a savepoint to survive
            await Exec(Setup);
            long itemId = await Scalar("SELECT ISNULL(MAX(dlID), 0) + 1000 FROM TITEMTABLE");
            ushort template = (ushort)await Scalar("SELECT TOP 1 wItemID FROM TITEMCHART ORDER BY wItemID");
            ItemSaveData Item(long id) => new(id, 2, 0, 0, template, 1, 1, 0, 100, 90, 0, 0, 0,
                [1, 2, 3, 4, 5, 6], [11, 12, 13, 14, 15, 16], [21, 22, 23, 24, 25, 26], 0, 0);
            PostMail Mail(string target, uint to, string title) => new(0, to, target, "Operator", title, "body", 1, 0, 0, 0, 1793376000);
            async Task<PostOperationResult> Apply(PostOperation op) => await GameDatabase.ApplyPostOperationAsync(db, tx, op);

            // the item's row exists (a letter holds it for the owner): it stands in for the row the cabinet proc left in a bag slot
            await Apply(new PostOperation(Guid.NewGuid(), PostOperationKind.Send, 990641, 0, "T64Owner", 0, Mail("T64Owner", 990641, "Seed") with { SendId = 990642 }, Item(itemId)).Seal());
            Require(await Scalar($"SELECT COUNT(*) FROM TITEMTABLE WHERE dlID={itemId} AND dwOwnerID=990641") == 1, "Seed row missing");

            PostOperation Back(long id, string title) => new PostOperation(Guid.NewGuid(), PostOperationKind.SendBack, 990641, 0, "T64Owner", 0,
                Mail("T64Owner", 990641, title), Item(id)).Seal();
            var back = Back(itemId, "Back");
            var done = await Apply(back);
            Require(done.Result == 0 && done.PostId != 0, $"SendBack result {done}");
            Require(await Scalar($"SELECT COUNT(*) FROM TPOSTTABLE WHERE dwPostID={done.PostId} AND dwCharID=990641 AND bContain=1") == 1, "Letter missing");
            Require(await Scalar($"SELECT COUNT(*) FROM TITEMTABLE WHERE dlID={itemId}") == 1, "The row was duplicated or lost");
            Require(await Scalar($"SELECT COUNT(*) FROM TITEMTABLE WHERE dlID={itemId} AND dwOwnerID=990641 AND bStorageType=2 AND dwStorageID={done.PostId}") == 1, "The item is not under the new letter");
            Require(await Scalar($"SELECT COUNT(*) FROM TPostOperation WHERE OperationId='{back.OperationId}' AND Kind=9 AND PostId={done.PostId}") == 1, "Receipt missing");
            Require(await Apply(back) == done, "Replay returned another result");
            Require(await Scalar("SELECT COUNT(*) FROM TPOSTTABLE WHERE dwCharID=990641 AND szTitle='Back'") == 1, "Replay created a second letter");

            // an item another character owns cannot move: nothing of the letter stays behind
            long other = itemId + 1;
            await Apply(new PostOperation(Guid.NewGuid(), PostOperationKind.Send, 990642, 0, "T64Other", 0, Mail("T64Other", 990642, "Seed2") with { SendId = 990641 }, Item(other)).Seal());
            long letters = await Scalar("SELECT COUNT(*) FROM TPOSTTABLE WHERE dwCharID=990641");
            tx.Save("probe");
            bool aborted = false;
            try { await Apply(Back(other, "Stolen")); } catch (SqlException) { aborted = true; }
            tx.Rollback("probe");
            Require(aborted, "An item of another character was moved");
            Require(await Scalar("SELECT COUNT(*) FROM TPOSTTABLE WHERE dwCharID=990641") == letters, "A failed move left a header");
            Require(await Scalar($"SELECT COUNT(*) FROM TITEMTABLE WHERE dlID={other} AND dwOwnerID=990642") == 1, "The other character's item changed");
            Console.WriteLine(JsonSerializer.Serialize(new { Issue = 64, SendBackMovesRowIntoLetter = true, ReplayIdempotent = true, ForeignItemLeavesNoHeader = true, RolledBack = true }));
        }
        finally
        {
            await tx.RollbackAsync();
            await seeds.RestoreAsync();
        }
    }
}
