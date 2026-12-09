using Microsoft.Data.SqlClient;

/// <summary>Explicit-id inserts (IDENTITY_INSERT) raise an identity seed for good: a rollback does not undo it. A check that runs
/// against a live database captures the seeds of every identity table it inserts into and restores them exactly afterwards.</summary>
internal sealed class IdentitySeeds
{
    private readonly SqlConnection _db;
    private readonly Dictionary<string, long> _prior = new();

    private IdentitySeeds(SqlConnection db) => _db = db;

    /// <summary>The last identity value used per table (0 when none was ever used).</summary>
    private static async Task<long> LastAsync(SqlConnection db, string table)
    {
        await using var q = new SqlCommand("SELECT CONVERT(bigint, ISNULL(last_value, 0)) FROM sys.identity_columns WHERE object_id = OBJECT_ID(@t)", db);
        q.Parameters.AddWithValue("@t", table);
        return (long)(await q.ExecuteScalarAsync() ?? throw new InvalidOperationException($"{table} has no identity column"));
    }

    public static async Task<IdentitySeeds> CaptureAsync(SqlConnection db, params string[] tables)
    {
        var seeds = new IdentitySeeds(db);
        foreach (var t in tables) seeds._prior[t] = await LastAsync(db, t);
        return seeds;
    }

    /// <summary>Reseeds every captured table to its prior value and fails if the seed is not exactly back. Call after the rollback.</summary>
    public async Task RestoreAsync()
    {
        foreach (var (table, prior) in _prior)
        {
            await using (var reseed = new SqlCommand($"DBCC CHECKIDENT ('{table}', RESEED, {prior}) WITH NO_INFOMSGS", _db)) await reseed.ExecuteNonQueryAsync();
            var now = await LastAsync(_db, table);
            if (now != prior) throw new InvalidOperationException($"Identity seed of {table} is {now}, not the prior {prior}");
        }
    }
}
