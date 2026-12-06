using Microsoft.Data.SqlClient;
using TMap.Data;
using Xunit;
using Xunit.Abstractions;

namespace TMap.Data.Tests;

/// <summary>
/// Issue #5: the Wolverine mail listener shares the Map's game connection pool, and SQL Server keeps a session's
/// isolation level when a pooled connection is reused. Wolverine's <c>MoveScheduledToReadyQueueAsync</c> runs its
/// <c>WITH (UPDLOCK, READPAST, ROWLOCK)</c> statement without a transaction, so a SERIALIZABLE level left behind by
/// a GameDatabase read made it fail with SQL error 650. DB-gated like <see cref="DataSmokeTests"/> (set <c>TMAP_TEST_GAME</c>).
/// </summary>
public class PooledIsolationTests
{
    private readonly ITestOutputHelper _out;
    public PooledIsolationTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public async Task LoadQuests_DoesNotLeakSerializable_ToTheNextPooledUser()
    {
        var gameCs = Environment.GetEnvironmentVariable("TMAP_TEST_GAME");
        if (string.IsNullOrWhiteSpace(gameCs)) { _out.WriteLine("TMAP_TEST_GAME not set — skipping (asserted nothing)."); return; }

        // A private one-connection pool, so the next Open reuses the session LoadQuests used.
        var cs = new SqlConnectionStringBuilder(gameCs) { MaxPoolSize = 1, ApplicationName = "TMap.Data.Tests.PooledIsolation" }.ConnectionString;
        await new GameDatabase(cs).LoadQuestsAsync(0xFFFFFFF0);

        // Wolverine's pattern: a pooled connection, no transaction, READPAST on a row it can lock.
        await using var c = new SqlConnection(cs);
        await c.OpenAsync();
        await using var level = new SqlCommand("SELECT transaction_isolation_level FROM sys.dm_exec_sessions WHERE session_id = @@SPID", c);
        Assert.Equal((short)2, await level.ExecuteScalarAsync());   // 2 = READ COMMITTED; 4 = a leaked SERIALIZABLE
        await using var cmd = new SqlCommand(
            "CREATE TABLE #q (id int PRIMARY KEY); INSERT #q VALUES (1); SELECT TOP 1 id FROM #q WITH (UPDLOCK, READPAST, ROWLOCK)", c);
        await cmd.ExecuteScalarAsync();   // SqlException 650 when SERIALIZABLE leaked
    }
}
