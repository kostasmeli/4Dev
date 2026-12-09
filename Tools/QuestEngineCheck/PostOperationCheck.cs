using System.Text.Json;
using Microsoft.Data.SqlClient;
using TMap.Data;

/// <summary>Issue #63 / migration 070: runs the real mail procedures through <see cref="GameDatabase"/>'s receipt-guarded
/// operation. Everything happens in one transaction that is always rolled back, including the migration's table when it
/// is not applied yet (argument: the migration file), so it may point <c>QUEST_TEST_DB</c> at the live <c>TGame_gsp</c>.
/// Checks: send stores header + attachment + receipt; replaying an id runs nothing; a reused id with other content is
/// refused; an attachment that cannot be stored leaves no header behind; take empties the letter; a bill is paid once and
/// a second payment is refunded by mail.</summary>
internal static class PostOperationCheck
{
    private const string Setup = """
        DECLARE @template int = (SELECT TOP 1 dwCharID FROM TCHARTABLE ORDER BY dwCharID);
        DECLARE @cols nvarchar(max) = (SELECT STRING_AGG(QUOTENAME(name), ',') FROM sys.columns
          WHERE object_id = OBJECT_ID('TCHARTABLE') AND name NOT IN ('dwCharID','dwUserID','szName') AND is_computed = 0);
        DECLARE @sql nvarchar(max) = N'SET IDENTITY_INSERT TCHARTABLE ON;' + (SELECT STRING_AGG(CAST(
          N'INSERT TCHARTABLE (dwCharID,dwUserID,szName,' + @cols + N') SELECT ' + v.id + N',' + v.id + N',''' + v.name + N''',' + @cols
          + N' FROM TCHARTABLE WHERE dwCharID=' + CAST(@template AS nvarchar(12)) + N';' AS nvarchar(max)), N'')
          FROM (VALUES (N'990631', N'T63Sender'), (N'990632', N'T63Payer')) AS v(id, name))
          + N'SET IDENTITY_INSERT TCHARTABLE OFF;';
        EXEC (@sql);
        """;

    private const long Sender = 990631, Payer = 990632;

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
            if (await Scalar("SELECT COUNT(*) FROM sys.tables WHERE name = 'TPostOperation'") == 0)
                foreach (var batch in System.Text.RegularExpressions.Regex.Split(await File.ReadAllTextAsync(migrationFile), @"^\s*GO\s*$", System.Text.RegularExpressions.RegexOptions.Multiline))
                    if (!batch.TrimStart().StartsWith("USE ", StringComparison.OrdinalIgnoreCase) && batch.Trim().Length != 0) await Exec(batch);
            await Exec("SET XACT_ABORT OFF"); // the migration turns it on for the session; the failure probe needs a savepoint to survive
            await Exec(Setup);
            long itemId = await Scalar("SELECT ISNULL(MAX(dlID), 0) + 1000 FROM TITEMTABLE");
            ushort template = (ushort)await Scalar("SELECT TOP 1 wItemID FROM TITEMCHART ORDER BY wItemID");
            ItemSaveData Item(long id) => new(id, 2, 0, 1, template, 1, 1, 0, 100, 90, 0, 0, 0,
                [1, 2, 3, 4, 5, 6], [11, 12, 13, 14, 15, 16], [21, 22, 23, 24, 25, 26], 0, 0);
            PostMail Mail(string target, uint to, byte type, uint cooper, string title) =>
                new(990631, to, target, "T63Sender", title, "body", type, 0, 0, cooper, 1793376000);
            PostOperation Send(long id, byte type, uint cooper) => new PostOperation(Guid.NewGuid(), PostOperationKind.Send, 990631, 0, "T63Sender", 0,
                Mail("T63Payer", 990632, type, cooper, "Gift"), Item(id)).Seal();
            async Task<PostOperationResult> Apply(PostOperation op) => await GameDatabase.ApplyPostOperationAsync(db, tx, op);

            // send: header, attachment under it, receipt; a replay runs nothing
            var send = Send(itemId, 1, 700);
            var sent = await Apply(send);
            Require(sent.Result == 0 && sent.PostId != 0, $"Send result {sent}");
            Require(await Scalar($"SELECT COUNT(*) FROM TPOSTTABLE WHERE dwPostID={sent.PostId} AND dwCharID=990632 AND dwCooper=700 AND bContain=1") == 1, "Mail header missing");
            Require(await Scalar($"SELECT COUNT(*) FROM TITEMTABLE WHERE dlID={itemId} AND dwOwnerID=990632 AND bStorageType=2 AND dwStorageID={sent.PostId}") == 1, "Attachment missing");
            var replay = await Apply(send);
            Require(replay == sent, "Replay returned another result");
            Require(await Scalar("SELECT COUNT(*) FROM TPOSTTABLE WHERE dwCharID=990632") == 1, "Replay created a second mail");
            Require(await Scalar($"SELECT COUNT(*) FROM TPostOperation WHERE OperationId='{send.OperationId}' AND Result=0 AND PostId={sent.PostId}") == 1, "Receipt missing");
            bool refused = false;
            try { await Apply((send with { Mail = Mail("T63Payer", 990632, 1, 701, "Gift") }).Seal()); } catch (InvalidDataException) { refused = true; }
            Require(refused, "A reused operation id with other content was accepted");

            // an attachment that cannot be stored (id already owned) leaves no header behind
            tx.Save("probe");
            bool aborted = false;
            try { await Apply(Send(itemId, 1, 5)); } catch (SqlException) { aborted = true; }
            tx.Rollback("probe");
            Require(aborted, "A duplicate attachment id was accepted");
            Require(await Scalar("SELECT COUNT(*) FROM TPOSTTABLE WHERE dwCharID=990632") == 1, "A failed attachment left a header");

            // take empties the letter
            var take = new PostOperation(Guid.NewGuid(), PostOperationKind.Take, 990632, sent.PostId, "T63Payer", 0, null, null).Seal();
            Require((await Apply(take)).Result == 0, "Take failed");
            Require(await Scalar($"SELECT COUNT(*) FROM TPOSTTABLE WHERE dwPostID={sent.PostId} AND dwCooper=0") == 1, "Take left the money");
            Require(await Scalar($"SELECT COUNT(*) FROM TITEMTABLE WHERE dlID={itemId}") == 0, "Take left the item");

            // a bill is paid once; the second payment is refunded by mail in the same transaction
            var bill = await Apply(Send(itemId + 1, 2, 900));
            PostOperation Pay() => new PostOperation(Guid.NewGuid(), PostOperationKind.Pay, 990632, bill.PostId, "T63Payer", 4,
                Mail("T63Payer", 990632, 1, 900, "Item error") with { SendId = 0, Sender = "Operator" }, null).Seal();
            var paid = await Apply(Pay());
            Require(paid.Result == 0 && paid.NewId != 0, $"Pay result {paid}");
            Require(await Scalar($"SELECT COUNT(*) FROM TPOSTTABLE WHERE dwPostID={paid.NewId} AND dwCharID=990631 AND dwCooper=900") == 1, "Payment mail missing");
            long mails = await Scalar("SELECT COUNT(*) FROM TPOSTTABLE WHERE dwCharID=990632");
            var again = await Apply(Pay());
            Require(again.Result == 8, $"Second payment returned {again.Result}, not 8");
            Require(await Scalar("SELECT COUNT(*) FROM TPOSTTABLE WHERE dwCharID=990632 AND szTitle='Item error' AND dwCooper=900") == 1, "Refund mail missing");
            Require(await Scalar("SELECT COUNT(*) FROM TPOSTTABLE WHERE dwCharID=990632") == mails + 1, "The failed payment changed other mail");
            Console.WriteLine(JsonSerializer.Serialize(new { Issue = 63, SendAtomic = true, ReplayIdempotent = true, FailedAttachmentLeavesNoHeader = true, TakeEmptiesLetter = true, BillPaidOnceThenRefunded = true, RolledBack = true }));
        }
        finally
        {
            await tx.RollbackAsync();
            await seeds.RestoreAsync();
        }
    }
}
