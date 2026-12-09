using System.Text.Json;
using Microsoft.Data.SqlClient;

/// <summary>Issue #62 / migration 069: TAuctionBuyDirect must drop only the bought lot's bidder, and only after its count check.
/// Every row it creates (three characters cloned from an existing one, two lots, two bids) is rolled back.</summary>
internal static class AuctionBuyDirectCheck
{
    private const string Setup = """
        DECLARE @template int = (SELECT TOP 1 dwCharID FROM TCHARTABLE ORDER BY dwCharID);
        DECLARE @cols nvarchar(max) = (SELECT STRING_AGG(QUOTENAME(name), ',') FROM sys.columns
          WHERE object_id = OBJECT_ID('TCHARTABLE') AND name NOT IN ('dwCharID','dwUserID','szName') AND is_computed = 0);
        DECLARE @sql nvarchar(max) = N'SET IDENTITY_INSERT TCHARTABLE ON;' + (SELECT STRING_AGG(CAST(
          N'INSERT TCHARTABLE (dwCharID,dwUserID,szName,' + @cols + N') SELECT ' + v.id + N',' + v.id + N',''' + v.name + N''',' + @cols
          + N' FROM TCHARTABLE WHERE dwCharID=' + CAST(@template AS nvarchar(12)) + N';' AS nvarchar(max)), N'')
          FROM (VALUES (N'990001', N'T62Seller'), (N'990002', N'T62Bidder'), (N'990003', N'T62Buyer')) AS v(id, name))
          + N'SET IDENTITY_INSERT TCHARTABLE OFF;';
        EXEC (@sql);
        DECLARE @a bigint, @b bigint;
        SELECT TOP 1 @a = dlID FROM TITEMTABLE ORDER BY dlID;
        SELECT TOP 1 @b = dlID FROM TITEMTABLE WHERE dlID > @a ORDER BY dlID;
        UPDATE TITEMTABLE SET bCount = 1 WHERE dlID IN (@a, @b);
        SET IDENTITY_INSERT TAUCTIONTABLE ON;
        INSERT TAUCTIONTABLE (dwAuctionID,wNpcID,dwCharID,DateStart,DateEnd,dlDirectPrice,dlStartPrice,dlItemID,bBidCount)
        VALUES (990101, 20789, 990001, GETDATE(), DATEADD(day, 1, GETDATE()), 1000, 100, @a, 1),
               (990102, 20789, 990001, GETDATE(), DATEADD(day, 1, GETDATE()), 1000, 100, @b, 1);
        SET IDENTITY_INSERT TAUCTIONTABLE OFF;
        INSERT TAUCTIONBIDDER VALUES (990101, 990002, 200, GETDATE()), (990102, 990002, 300, GETDATE());
        """;

    public static async Task RunAsync()
    {
        var connection = Environment.GetEnvironmentVariable("QUEST_TEST_DB") ?? throw new InvalidOperationException("QUEST_TEST_DB required");
        await using var db = new SqlConnection(connection);
        await db.OpenAsync();
        var seeds = await IdentitySeeds.CaptureAsync(db, "TCHARTABLE", "TAUCTIONTABLE");
        await using var tx = (SqlTransaction)await db.BeginTransactionAsync();
        static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
        async Task<int> Count(string where)
        {
            await using var q = new SqlCommand($"SELECT COUNT(*) FROM TAUCTIONBIDDER WHERE {where}", db, tx);
            return (int)(await q.ExecuteScalarAsync())!;
        }
        async Task<(int Ret, int Drop, long DropPrice)> Buy(byte count)
        {
            await using var p = new SqlCommand("TAuctionBuyDirect", db, tx) { CommandType = System.Data.CommandType.StoredProcedure };
            p.Parameters.AddWithValue("@wNpcID", (short)20789); p.Parameters.AddWithValue("@dwAuctionID", 990101);
            p.Parameters.AddWithValue("@dwCharID", 990003); p.Parameters.AddWithValue("@bBuyCount", count);
            p.Parameters.AddWithValue("@dlBidPrice", 1000L);
            p.Parameters.Add("@dwSeller", System.Data.SqlDbType.Int).Direction = System.Data.ParameterDirection.Output;
            p.Parameters.Add("@szSeller", System.Data.SqlDbType.VarChar, 50).Direction = System.Data.ParameterDirection.Output;
            var drop = p.Parameters.Add("@dwDropBidder", System.Data.SqlDbType.Int); drop.Direction = System.Data.ParameterDirection.Output;
            p.Parameters.Add("@szDropBidder", System.Data.SqlDbType.VarChar, 50).Direction = System.Data.ParameterDirection.Output;
            var price = p.Parameters.Add("@dlDropBidPrice", System.Data.SqlDbType.BigInt); price.Direction = System.Data.ParameterDirection.Output;
            var ret = p.Parameters.Add("@ret", System.Data.SqlDbType.Int); ret.Direction = System.Data.ParameterDirection.ReturnValue;
            await p.ExecuteNonQueryAsync();
            return ((int)ret.Value, (int)drop.Value, (long)price.Value);
        }
        try
        {
            await using (var setup = new SqlCommand(Setup, db, tx)) await setup.ExecuteNonQueryAsync();

            var rejected = await Buy(5);                                                   // more than the lot holds
            Require(rejected.Ret == 7, $"Oversized buy returned {rejected.Ret}, not 7");
            Require(await Count("dwCharID = 990002") == 2, "A rejected buy removed bidder rows");

            var bought = await Buy(1);
            Require(bought.Ret == 0 && bought.Drop == 990002 && bought.DropPrice == 200, $"Buy result {bought}");
            Require(await Count("dwAuctionID = 990101") == 0, "The bought lot kept its bidder");
            Require(await Count("dwAuctionID = 990102 AND dwCharID = 990002") == 1, "The bidder's bid on another lot was deleted");
            Console.WriteLine(JsonSerializer.Serialize(new { Issue = 62, RejectedBuyKeepsBids = true, OtherLotBidKept = true, RolledBack = true }));
        }
        finally
        {
            await tx.RollbackAsync();
            await seeds.RestoreAsync();
        }
    }
}
