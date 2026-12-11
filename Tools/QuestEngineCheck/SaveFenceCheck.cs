using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using TMap.Data;

/// <summary>Issue #16 / migration 077: runs the shipped save-queue append (<see cref="CharacterSaveQueueStore.AppendSql"/>) and the fence
/// query (<see cref="CharacterSaveQueueStore.FencedByOtherSql"/>) inside one transaction that is always rolled back, applying the migration file
/// inside it first (twice: it is idempotent), so <c>QUEST_TEST_DB</c> may be the live <c>TGame_gsp</c>. Checks: one queue record fences each of
/// its characters for its owner only; another owner sees the fence, the owner does not; a replayed append adds no second row; applying a
/// record (deleting its queue row) lifts exactly its own fences.</summary>
internal static class SaveFenceCheck
{
    private const string OwnerA = "4dev-fence-check-A", OwnerB = "4dev-fence-check-B";

    public static async Task RunAsync(string migrationFile)
    {
        var connection = Environment.GetEnvironmentVariable("QUEST_TEST_DB") ?? throw new InvalidOperationException("QUEST_TEST_DB required");
        await using var db = new SqlConnection(connection);
        await db.OpenAsync();
        await using var tx = (SqlTransaction)await db.BeginTransactionAsync();
        static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
        async Task<long> Number(string sql, params (string Name, object Value)[] parameters)
        {
            await using var q = new SqlCommand(sql, db, tx);
            foreach (var (name, value) in parameters) q.Parameters.AddWithValue(name, value);
            return Convert.ToInt64(await q.ExecuteScalarAsync());
        }
        async Task Exec(string sql) { await using var q = new SqlCommand(sql, db, tx); await q.ExecuteNonQueryAsync(); }
        async Task<long> Append(string owner, Guid id, params int[] chars)
        {
            await using var q = new SqlCommand(CharacterSaveQueueStore.AppendSql, db, tx);
            q.Parameters.AddWithValue("@owner", owner);
            q.Parameters.AddWithValue("@id", id);
            q.Parameters.AddWithValue("@hash", new string('A', 64));
            q.Parameters.AddWithValue("@payload", "{}");
            q.Parameters.Add("@chars", SqlDbType.Xml).Value = CharacterSaveQueueStore.CharsXml(chars.Select(c => unchecked((uint)c)));
            return Convert.ToInt64(await q.ExecuteScalarAsync());
        }
        async Task<bool> Fenced(string asOwner, int charId) =>
            await Number(CharacterSaveQueueStore.FencedByOtherSql, ("@owner", asOwner), ("@char", charId)) == 1;
        try
        {
            Require(await Number("SELECT COUNT(*) FROM sys.tables WHERE name = 'TCharacterSaveQueue'") != 0, "Migration 043 is required");
            for (int pass = 0; pass < 2; pass++)                                              // idempotent: the second pass changes nothing
                foreach (var batch in Regex.Split(await File.ReadAllTextAsync(migrationFile), @"^\s*GO\s*$", RegexOptions.Multiline))
                    if (!batch.TrimStart().StartsWith("USE ", StringComparison.OrdinalIgnoreCase) && batch.Trim().Length != 0) await Exec(batch);
            await Exec("SET XACT_ABORT OFF");
            foreach (var owner in new[] { OwnerA, OwnerB })
                await Exec($"IF NOT EXISTS(SELECT 1 FROM dbo.TCharacterSaveOwner WHERE OwnerKey='{owner}') INSERT dbo.TCharacterSaveOwner(OwnerKey,IdentityHash) VALUES('{owner}',REPLICATE('0',64))");

            var first = Guid.NewGuid();
            long s1 = await Append(OwnerA, first, 1001, 1002);
            Require(await Number("SELECT COUNT(*) FROM dbo.TCharacterSaveFence WHERE Sequence=@s", ("@s", s1)) == 2, "The record did not fence both of its characters");
            Require(await Number("SELECT COUNT(*) FROM dbo.TCharacterSaveFence WHERE Sequence=@s AND OwnerKey=@o", ("@s", s1), ("@o", OwnerA)) == 2, "The fence has the wrong owner");
            Require(await Fenced(OwnerB, 1001) && await Fenced(OwnerB, 1002), "Another server does not see the fence");
            Require(!await Fenced(OwnerA, 1001), "A server is fenced by its own queue");
            Require(!await Fenced(OwnerB, 1003), "An unrelated character is fenced");

            Require(await Append(OwnerA, first, 1001, 1002) == s1, "A replayed append got another sequence");
            Require(await Number("SELECT COUNT(*) FROM dbo.TCharacterSaveFence WHERE Sequence=@s", ("@s", s1)) == 2, "A replayed append fenced twice");

            long s2 = await Append(OwnerA, Guid.NewGuid(), 1001);
            Require(await Number("SELECT COUNT(*) FROM dbo.TCharacterSaveFence WHERE CharId=1001") == 2, "A second record of the character did not add its own fence");

            await Exec($"DELETE dbo.TCharacterSaveQueue WHERE Sequence={s1}");                // the record was applied
            Require(await Number("SELECT COUNT(*) FROM dbo.TCharacterSaveFence WHERE Sequence=@s", ("@s", s1)) == 0, "Applying a record did not lift its fences (ON DELETE CASCADE)");
            Require(await Fenced(OwnerB, 1001), "Applying the first record lifted the fence of the second");
            Require(!await Fenced(OwnerB, 1002), "The applied record still fences a character");
            await Exec($"DELETE dbo.TCharacterSaveQueue WHERE Sequence={s2}");
            Require(!await Fenced(OwnerB, 1001), "The character is still fenced with an empty queue");

            Console.WriteLine(JsonSerializer.Serialize(new { Issue = 16, Migration = 77, MigrationIdempotent = true, FencesEachCharacter = true, OnlyForeignOwnersSeeIt = true,
                ReplayAddsNothing = true, ApplyingLiftsExactlyItsOwn = true, RolledBack = true }));
        }
        finally { await tx.RollbackAsync(); }
    }
}
