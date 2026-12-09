using System.Text.Json;
using Microsoft.Data.SqlClient;
using TWorld.Data;

/// <summary>Issue #70: GuildDatabase.HireTacticsAsync saves the guild's payment and the contract in one transaction. The hire
/// opens its own connection, so the scenario uses a scratch guild that is committed and always deleted afterwards (a guild
/// created inside this check's own transaction would be invisible to it). The good hire proves the real procs run inside
/// the transaction; the second hire's end time overflows TGuildTacticsAdd's smalldatetime after money and points were
/// written, and must leave the guild untouched with no contract.</summary>
internal static class GuildTacticsHireCheck
{
    private const uint GuildId = 990070, CharId = 990071;

    public static async Task RunAsync()
    {
        var connection = Environment.GetEnvironmentVariable("QUEST_TEST_DB") ?? throw new InvalidOperationException("QUEST_TEST_DB required");
        await using var db = new SqlConnection(connection);
        await db.OpenAsync();
        static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
        async Task<int> Scalar(string sql)
        {
            await using var q = new SqlCommand(sql, db);
            return Convert.ToInt32(await q.ExecuteScalarAsync());
        }
        async Task Exec(string sql) { await using var q = new SqlCommand(sql, db); await q.ExecuteNonQueryAsync(); }
        async Task Cleanup()
            => await Exec($"DELETE TGUILDTACTICSTABLE WHERE dwCharID = {CharId}; DELETE TGUILDTABLE WHERE dwID = {GuildId}");
        async Task Seed() => await Exec($"""
            SET IDENTITY_INSERT TGUILDTABLE ON;
            INSERT TGUILDTABLE (dwID, szName, dwChief, bStatus, timeEstablish, dwGold, dwSilver, dwCooper, dwPvPUseablePoint)
            VALUES ({GuildId}, 'T70Guild', {CharId}, 0, GETDATE(), 5, 500, 70, 100);
            SET IDENTITY_INSERT TGUILDTABLE OFF;
            """);
        var store = new GuildDatabase(connection);
        var seeds = await IdentitySeeds.CaptureAsync(db, "TGUILDTABLE");
        try
        {
            await Cleanup();
            await Seed();
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            await store.HireTacticsAsync(new GuildTacticsHire(GuildId, 0, 5, 480, 65, 100, 60, 100, CharId, 40, 20005, 3, now + 86400, false));
            Require(await Scalar($"SELECT dwSilver FROM TGUILDTABLE WHERE dwID = {GuildId}") == 480
                && await Scalar($"SELECT dwPvPUseablePoint FROM TGUILDTABLE WHERE dwID = {GuildId}") == 60
                && await Scalar($"SELECT COUNT(*) FROM TGUILDTACTICSTABLE WHERE dwCharID = {CharId}") == 1, "A good hire was not saved whole");

            await Cleanup();
            await Seed();
            bool threw = false;
            try { await store.HireTacticsAsync(new GuildTacticsHire(GuildId, 0, 5, 480, 65, 100, 60, 100, CharId, 40, 20005, 3, 4102444800, false)); }
            catch (SqlException) { threw = true; }
            Require(threw, "The hire with an out-of-range end time did not fail");
            Require(await Scalar($"SELECT dwSilver FROM TGUILDTABLE WHERE dwID = {GuildId}") == 500
                && await Scalar($"SELECT dwCooper FROM TGUILDTABLE WHERE dwID = {GuildId}") == 70
                && await Scalar($"SELECT dwPvPUseablePoint FROM TGUILDTABLE WHERE dwID = {GuildId}") == 100, "The failed hire left the guild's money or points changed");
            Require(await Scalar($"SELECT COUNT(*) FROM TGUILDTACTICSTABLE WHERE dwCharID = {CharId}") == 0, "The failed hire left a contract");
            Console.WriteLine(JsonSerializer.Serialize(new { Issue = 70, GoodHireSavedWhole = true, FailedHireRolledBack = true, ScratchGuildDeleted = true }));
        }
        finally
        {
            await Cleanup();
            await seeds.RestoreAsync();
        }
    }
}
