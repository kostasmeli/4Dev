using System.Text.Json;
using Microsoft.Data.SqlClient;
using TMap.Data;

/// <summary>Issue #64 / migration 074: runs the SendBack operation (a cash item's row moves into an operator letter) and the CashBonus
/// operation (TGainCashBonus + receipt in one transaction, the item returned by letter on a refusal) through
/// <see cref="GameDatabase"/>'s receipt-guarded operation. One transaction, always rolled back, including migration 074's
/// check constraint when it is not applied yet (argument: the migration file), so it may point <c>QUEST_TEST_DB</c> at the live
/// <c>TGame_gsp</c>. Checks: the letter, the item under it (same dlID, the old row gone) and the receipt appear together; a
/// replay runs nothing; an item whose id another character owns is a recorded refusal (receipt, no letter, no exception); an item whose row
/// is already gone is recreated under the letter; a bonus credits TCASHTESTTABLE once and a refused one (no such character) is a receipt, no letter.</summary>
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
            if (await Scalar("SELECT COUNT(*) FROM sys.check_constraints WHERE name = 'CK_TPostOperation_Kind' AND definition LIKE '%[[]Kind]=(10)%'") == 0)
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

            async Task<bool> Replay(PostOperation op, PostOperationResult first) { var again = await Apply(op); return again.Replayed && again with { Replayed = false } == first; }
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
            Require(await Replay(back, done), "Replay returned another result");
            Require(await Scalar("SELECT COUNT(*) FROM TPOSTTABLE WHERE dwCharID=990641 AND szTitle='Back'") == 1, "Replay created a second letter");

            // an item another character owns is a recorded refusal: no exception (it would hold the queue head), no letter, nothing moved
            long other = itemId + 1;
            await Apply(new PostOperation(Guid.NewGuid(), PostOperationKind.Send, 990642, 0, "T64Other", 0, Mail("T64Other", 990642, "Seed2") with { SendId = 990641 }, Item(other)).Seal());
            long letters = await Scalar("SELECT COUNT(*) FROM TPOSTTABLE WHERE dwCharID=990641");
            var stolen = Back(other, "Stolen");
            var refused = await Apply(stolen);
            Require(refused.Result == PostOperation.ItemOwnedElsewhere && refused.PostId == 0, $"Foreign item result {refused}");
            Require(await Scalar($"SELECT COUNT(*) FROM TPostOperation WHERE OperationId='{stolen.OperationId}' AND Result={PostOperation.ItemOwnedElsewhere}") == 1, "Refusal receipt missing");
            Require(await Scalar("SELECT COUNT(*) FROM TPOSTTABLE WHERE dwCharID=990641") == letters, "A refused move wrote a letter");
            Require(await Scalar($"SELECT COUNT(*) FROM TITEMTABLE WHERE dlID={other} AND dwOwnerID=990642") == 1, "The other character's item changed");
            Require(await Replay(stolen, refused), "Refusal replay returned another result");

            // the row is already gone: the letter recreates the item
            long gone = itemId + 2;
            var recreated = await Apply(Back(gone, "Gone"));
            Require(recreated.Result == 0 && await Scalar($"SELECT COUNT(*) FROM TITEMTABLE WHERE dlID={gone} AND dwOwnerID=990641 AND bStorageType=2 AND dwStorageID={recreated.PostId}") == 1, "A missing row was not recreated");

            // a cash bonus: credited once with its receipt; a refusal (no such character) undoes it and returns the item by letter
            PostOperation Bonus(uint who) => new PostOperation(Guid.NewGuid(), PostOperationKind.CashBonus, who, 0, "T64Owner", 0, null, null, Bonus: 300).Seal();
            long before = await Scalar("SELECT ISNULL(SUM(CAST(dwBonus AS bigint)), 0) FROM TGLOBAL_GSP.dbo.TCASHTESTTABLE WHERE dwUserID=990641");
            var credit = Bonus(990641);
            var credited = await Apply(credit);
            Require(credited.Result == 0 && credited.PostId == 0, $"Bonus result {credited}");
            Require(await Scalar("SELECT ISNULL(SUM(CAST(dwBonus AS bigint)), 0) FROM TGLOBAL_GSP.dbo.TCASHTESTTABLE WHERE dwUserID=990641") == before + 300, "The bonus was not credited");
            Require(await Replay(credit, credited), "Bonus replay returned another result");
            Require(await Scalar("SELECT ISNULL(SUM(CAST(dwBonus AS bigint)), 0) FROM TGLOBAL_GSP.dbo.TCASHTESTTABLE WHERE dwUserID=990641") == before + 300, "A replay credited twice");
            var noChar = Bonus(990649);                                                        // no TCHARTABLE row: the proc refuses
            long posts = await Scalar("SELECT COUNT(*) FROM TPOSTTABLE");
            var refusedBonus = await Apply(noChar);
            Require(refusedBonus.Result != 0 && refusedBonus.PostId == 0, $"Refused bonus result {refusedBonus}");
            Require(await Scalar($"SELECT COUNT(*) FROM TPostOperation WHERE OperationId='{noChar.OperationId}' AND Kind=10 AND Result={refusedBonus.Result}") == 1, "Refusal receipt missing");
            Require(await Scalar("SELECT COUNT(*) FROM TPOSTTABLE") == posts, "A refused bonus wrote a letter");
            Require(await Replay(noChar, refusedBonus), "Refused bonus replay returned another result");
            Console.WriteLine(JsonSerializer.Serialize(new { Issue = 64, SendBackMovesRowIntoLetter = true, ReplayIdempotent = true, ForeignItemIsARecordedRefusal = true, GoneRowRecreated = true, BonusCreditedOnceWithReceipt = true, RefusedBonusIsAReceiptWithoutLetter = true, RolledBack = true }));
        }
        finally
        {
            await tx.RollbackAsync();
            await seeds.RestoreAsync();
        }
    }
}
