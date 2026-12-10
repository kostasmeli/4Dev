using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using TMap.Data;

/// <summary>Issue #13 / migration 071: runs the real auction procedures through <see cref="GameDatabase"/>'s receipt-guarded
/// operation. Everything happens in one transaction that is always rolled back, including the two migrations' schema when
/// they are not applied yet (arguments: the 070 and the 071 file), so it may point <c>QUEST_TEST_DB</c> at the live
/// <c>TGame_gsp</c>; the identity seeds it advanced are restored. Checks: register moves the lot's row to the NPC and
/// stores the receipt with its outcome; a replay runs nothing; a refused register (no such seller) leaves no lot row and
/// only the failure letter with the item; a bid refunds the bidder it beat by letter in the same transaction and a refused
/// bid (the same account) writes only its refund; a partial buy leaves the lot with fewer units and mails a new item row;
/// buying the rest releases the lot's row; an end and a cancel mail the item back and release the lot's row.</summary>
internal static class AuctionOperationCheck
{
    private const string Setup = """
        DECLARE @template int = (SELECT TOP 1 dwCharID FROM TCHARTABLE ORDER BY dwCharID);
        DECLARE @cols nvarchar(max) = (SELECT STRING_AGG(QUOTENAME(name), ',') FROM sys.columns
          WHERE object_id = OBJECT_ID('TCHARTABLE') AND name NOT IN ('dwCharID','dwUserID','szName') AND is_computed = 0);
        DECLARE @sql nvarchar(max) = N'SET IDENTITY_INSERT TCHARTABLE ON;' + (SELECT STRING_AGG(CAST(
          N'INSERT TCHARTABLE (dwCharID,dwUserID,szName,' + @cols + N') SELECT ' + v.id + N',' + v.id + N',''' + v.name + N''',' + @cols
          + N' FROM TCHARTABLE WHERE dwCharID=' + CAST(@template AS nvarchar(12)) + N';' AS nvarchar(max)), N'')
          FROM (VALUES (N'990641', N'T13Seller'), (N'990642', N'T13Buyer'), (N'990643', N'T13Other')) AS v(id, name))
          + N'SET IDENTITY_INSERT TCHARTABLE OFF;';
        EXEC (@sql);
        """;

    private const uint Seller = 990641, Buyer = 990642, Other = 990643;
    private const ushort Npc = 20841;

    public static async Task RunAsync(string migration070, string migration071)
    {
        var connection = Environment.GetEnvironmentVariable("QUEST_TEST_DB") ?? throw new InvalidOperationException("QUEST_TEST_DB required");
        await using var db = new SqlConnection(connection);
        await db.OpenAsync();
        var seeds = await IdentitySeeds.CaptureAsync(db, "TCHARTABLE", "TPOSTTABLE", "TAUCTIONTABLE");
        await using var tx = (SqlTransaction)await db.BeginTransactionAsync();
        static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
        async Task<long> Scalar(string sql)
        {
            await using var q = new SqlCommand(sql, db, tx);
            return Convert.ToInt64(await q.ExecuteScalarAsync());
        }
        async Task Exec(string sql) { await using var q = new SqlCommand(sql, db, tx); await q.ExecuteNonQueryAsync(); }
        async Task Migrate(string file)
        {
            foreach (var batch in Regex.Split(await File.ReadAllTextAsync(file), @"^\s*GO\s*$", RegexOptions.Multiline))
                if (!batch.TrimStart().StartsWith("USE ", StringComparison.OrdinalIgnoreCase) && batch.Trim().Length != 0) await Exec(batch);
        }
        try
        {
            if (await Scalar("SELECT COUNT(*) FROM sys.tables WHERE name = 'TPostOperation'") == 0) await Migrate(migration070);
            if (await Scalar("SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('TPostOperation') AND name = 'Outcome'") == 0) await Migrate(migration071);
            Require(await Scalar("SELECT COUNT(*) FROM sys.check_constraints WHERE name=N'CK_TPostOperation_Kind' AND parent_object_id=OBJECT_ID(N'dbo.TPostOperation') AND definition LIKE N'%[[]Kind]=(8)%'") == 1,
                "The Kind check does not match the startup check's pattern for kind 8");
            await Exec("SET XACT_ABORT OFF"); // the migrations turn it on for the session; the refusal probes need a savepoint to survive
            await Exec(Setup);
            long next = await Scalar("SELECT ISNULL(MAX(dlID), 0) + 1000 FROM TITEMTABLE");
            ushort template = (ushort)await Scalar("SELECT TOP 1 wItemID FROM TITEMCHART ORDER BY wItemID");
            ItemSaveData Row(long id, byte storage, byte count = 1) => new(id, storage, 0, 1, template, 1, count, 0, 100, 90, 0, 0, 0,
                [1, 2, 3, 4, 5, 6], [11, 12, 13, 14, 15, 16], [21, 22, 23, 24, 25, 26], 0, 0);
            AuctionLetter Letter(AuctionRecipient to, AuctionWhen when, string title, long money = 0, bool fromProc = false, long? item = null) =>
                new(to, when, "Auctioneer", title, "body", 0, money, fromProc, item is null ? null : Row(item.Value, 2));
            PostOperation Op(PostOperationKind kind, uint actor, string name, AuctionCall call) =>
                new PostOperation(Guid.NewGuid(), kind, actor, 0, name, 0, null, null, Auction: call).Seal();
            AuctionCall Call(uint auction = 0, ushort hours = 24, long direct = 0, long start = 0, long price = 0, byte count = 0, long lot = 0,
                ItemSaveData? row = null, params AuctionLetter[] letters) => new(Npc, auction, hours, direct, start, price, count, lot, row, 1, 1793376000, [.. letters]);
            async Task<PostOperationResult> Apply(PostOperation op) => await GameDatabase.ApplyPostOperationAsync(db, tx, op);
            async Task<long> Mails(string title, uint to) => await Scalar($"SELECT COUNT(*) FROM TPOSTTABLE WHERE szTitle='{title}' AND dwCharID={to}");
            async Task<AuctionOutcome> Reg(long id, byte count, ushort hours, long direct, long start)
            {
                var done = await Apply(Op(PostOperationKind.AuctionReg, Seller, "T13Seller", Call(0, hours, direct, start, 0, 0, id, Row(id, 0, count),
                    Letter(AuctionRecipient.Actor, AuctionWhen.Failed, "regfail", 200, item: id))));
                Require(done.Auction is { Ret: 0, AuctionId: not 0 }, $"Register result {done}");
                return done.Auction!;
            }

            long lot1 = next++;
            var regOp = Op(PostOperationKind.AuctionReg, Seller, "T13Seller", Call(0, 24, 10_000, 1_000, 0, 0, lot1, Row(lot1, 0),
                Letter(AuctionRecipient.Actor, AuctionWhen.Failed, "regfail", 200, item: lot1)));
            var reg = await Apply(regOp);
            Require(reg.Auction is { Ret: 0, AuctionId: not 0 } && reg.Result == 0, $"Register result {reg}");
            uint id1 = reg.Auction!.AuctionId;
            Require(await Scalar($"SELECT COUNT(*) FROM TITEMTABLE WHERE dlID={lot1} AND bOwnerType=2 AND dwOwnerID={Npc}") == 1, "The lot's item row is not the NPC's");
            Require(await Scalar($"SELECT COUNT(*) FROM TAUCTIONTABLE WHERE dwAuctionID={id1} AND dwCharID={Seller} AND dlItemID={lot1}") == 1, "Lot missing");
            Require(await Scalar($"SELECT COUNT(*) FROM TPostOperation WHERE OperationId='{regOp.OperationId}' AND Kind=4 AND Outcome IS NOT NULL") == 1, "Receipt or outcome missing");
            Require(await Mails("regfail", Seller) == 0, "A successful register wrote its refusal letter");
            Require(JsonSerializer.Serialize(await Apply(regOp)) == JsonSerializer.Serialize(reg), "Replay returned another result");
            Require(await Scalar($"SELECT COUNT(*) FROM TAUCTIONTABLE WHERE dwCharID={Seller}") == 1, "Replay created a second lot");
            bool reused = false;
            try { await Apply((regOp with { Auction = regOp.Auction! with { Start = 1_001 } }).Seal()); } catch (InvalidDataException) { reused = true; }
            Require(reused, "A reused operation id with other content was accepted");

            // a refused register (no such seller): the proc and the lot row it saved are undone, the letter brings the item back
            long bad = next++;
            var refusedReg = await Apply(Op(PostOperationKind.AuctionReg, 990649, "T13Nobody", Call(0, 24, 10_000, 1_000, 0, 0, bad, Row(bad, 0),
                Letter(AuctionRecipient.Actor, AuctionWhen.Failed, "regfail", 200, item: bad))));
            Require(refusedReg.Result == 3, $"Refused register returned {refusedReg.Result}, not 3");
            Require(await Scalar("SELECT COUNT(*) FROM TAUCTIONTABLE WHERE dwCharID=990649") == 0, "A refused register left a lot");
            Require(await Scalar($"SELECT COUNT(*) FROM TITEMTABLE WHERE dlID={bad} AND bStorageType=2 AND dwOwnerID=990649") == 1, "The item did not come back with the letter");
            Require(await Mails("regfail", 990649) == 1, "The refusal letter is missing");

            // bids: the first has nobody to refund, the second refunds the first (the proc's price) in the same transaction
            PostOperation Bid(uint who, string name, long price, uint auction, long row) => Op(PostOperationKind.AuctionBid, who, name, Call(auction, 0, 0, 0, price, 0, row, null,
                Letter(AuctionRecipient.Actor, AuctionWhen.Failed, "bidfail", price),
                Letter(AuctionRecipient.Other, AuctionWhen.DoneWithOther, "outbid", 0, true)));
            Require((await Apply(Bid(Buyer, "T13Buyer", 2_000, id1, lot1))).Result == 0 && await Mails("outbid", Buyer) == 0, "First bid failed or refunded nobody");
            var second = await Apply(Bid(Other, "T13Other", 3_000, id1, lot1));
            Require(second.Result == 0 && second.Auction!.Other == Buyer && second.Auction.Price == 2_000, $"Second bid {second}");
            Require(await Scalar($"SELECT COUNT(*) FROM TPOSTTABLE WHERE szTitle='outbid' AND dwCharID={Buyer} AND dwSilver=2 AND dwCooper=0") == 1, "The outbid refund is missing");
            var duplicate = await Apply(Bid(Other, "T13Other", 9_000, id1, lot1));
            Require(duplicate.Result == 8, $"The same account's bid returned {duplicate.Result}, not 8");
            Require(await Mails("bidfail", Other) == 1 && await Scalar($"SELECT bBidCount FROM TAUCTIONTABLE WHERE dwAuctionID={id1}") == 2, "A refused bid changed the lot or lacked its refund");

            // a partial buy leaves the lot with fewer units and mails a new item row; the rest releases the lot's row
            long stack = next++;
            var lot2 = await Reg(stack, 5, 24, 1_000, 100);
            PostOperation Buy(byte count, long boughtId) => Op(PostOperationKind.AuctionBuy, Buyer, "T13Buyer", Call(lot2.AuctionId, 0, 0, 0, 100, count, stack, null,
                Letter(AuctionRecipient.Actor, AuctionWhen.Failed, "buyfail", 100L * count),
                Letter(AuctionRecipient.Seller, AuctionWhen.Done, "sellerpaid", 100L * count - 3 * count),
                new(AuctionRecipient.Actor, AuctionWhen.Done, "Auctioneer", "bought", "body", 0, 0, false, Row(boughtId, 2, count)),
                Letter(AuctionRecipient.Other, AuctionWhen.DoneWithOther, "dropwin", 0, true)));
            long boughtA = next++, boughtB = next++;
            Require((await Apply(Buy(2, boughtA))).Result == 0, "Partial buy failed");
            Require(await Scalar($"SELECT bCount FROM TITEMTABLE WHERE dlID={stack}") == 3 && await Scalar($"SELECT COUNT(*) FROM TAUCTIONTABLE WHERE dwAuctionID={lot2.AuctionId}") == 1, "The lot did not keep three units");
            Require(await Scalar($"SELECT COUNT(*) FROM TITEMTABLE WHERE dlID={boughtA} AND dwOwnerID={Buyer} AND bStorageType=2 AND bCount=2") == 1, "The bought units are not a new row in the buyer's letter");
            Require(await Mails("sellerpaid", Seller) == 1, "The seller's proceeds letter is missing");
            Require((await Apply(Buy(3, boughtB))).Result == 0, "Buying the rest failed");
            Require(await Scalar($"SELECT COUNT(*) FROM TAUCTIONTABLE WHERE dwAuctionID={lot2.AuctionId}") == 0 && await Scalar($"SELECT COUNT(*) FROM TITEMTABLE WHERE dlID={stack}") == 0,
                "The lot or its item row outlived the last unit");

            // cancel: the item goes back to the seller by letter and the lot's row is released
            long cancelRow = next++, cancelMail = next++;
            var lot3 = await Reg(cancelRow, 1, 24, 10_000, 1_000);
            var cancelled = await Apply(Op(PostOperationKind.AuctionCancel, Seller, "T13Seller", Call(lot3.AuctionId, 0, 0, 0, 0, 0, cancelRow, null,
                Letter(AuctionRecipient.Seller, AuctionWhen.Done, "cancelled", 0, false, cancelMail),
                Letter(AuctionRecipient.Other, AuctionWhen.DoneWithOther, "canceldrop", 0, true))));
            Require(cancelled.Result == 0, $"Cancel result {cancelled}");
            Require(await Scalar($"SELECT COUNT(*) FROM TITEMTABLE WHERE dlID={cancelMail} AND dwOwnerID={Seller} AND bStorageType=2") == 1, "The cancelled item is not in the seller's letter");
            Require(await Scalar($"SELECT COUNT(*) FROM TITEMTABLE WHERE dlID={cancelRow}") == 0 && await Scalar($"SELECT COUNT(*) FROM TAUCTIONTABLE WHERE dwAuctionID={lot3.AuctionId}") == 0, "Cancel left the lot");

            // end: refused before its time (no letter), then (a lot ending now) the winner gets the item and the seller the price less 3%
            long early = next++;
            var lot4 = await Reg(early, 1, 24, 10_000, 1_000);
            PostOperation End(AuctionOutcome lot, long rowId, long winnerRow) => Op(PostOperationKind.AuctionEnd, Seller, "T13Seller", Call(lot.AuctionId, 0, 0, 0, 0, 0, rowId, null,
                Letter(AuctionRecipient.Seller, AuctionWhen.DoneWithoutOther, "unsold", 0, false, winnerRow + 100_000),
                Letter(AuctionRecipient.Seller, AuctionWhen.DoneWithOther, "endpaid", 0, true),
                Letter(AuctionRecipient.Other, AuctionWhen.DoneWithOther, "endwin", 0, false, winnerRow)));
            var tooEarly = await Apply(End(lot4, early, next++));
            Require(tooEarly.Result == 2 && await Scalar($"SELECT COUNT(*) FROM TAUCTIONTABLE WHERE dwAuctionID={lot4.AuctionId}") == 1 && await Mails("endpaid", Seller) == 0,
                $"An end before its time returned {tooEarly.Result}");
            long endRow = next++, winnerRow = next++;
            var lot5 = await Reg(endRow, 1, 0, 10_000, 1_000);
            Require((await Apply(Bid(Buyer, "T13Buyer", 2_000, lot5.AuctionId, endRow))).Result == 0, "Bid on the ending lot failed");
            var ended = await Apply(End(lot5, endRow, winnerRow));
            Require(ended.Result == 0 && ended.Auction!.Other == Buyer && ended.Auction.Price == 1_940, $"End result {ended}");
            Require(await Scalar($"SELECT COUNT(*) FROM TPOSTTABLE WHERE szTitle='endpaid' AND dwCharID={Seller} AND dwSilver=1 AND dwCooper=940") == 1, "The seller's price letter is wrong");
            Require(await Scalar($"SELECT COUNT(*) FROM TITEMTABLE WHERE dlID={winnerRow} AND dwOwnerID={Buyer} AND bStorageType=2") == 1 && await Mails("unsold", Seller) == 0, "The winner's item is wrong");
            Require(await Scalar($"SELECT COUNT(*) FROM TITEMTABLE WHERE dlID={endRow}") == 0, "The end left the lot's row");

            // replay of the same record (buy, cancel, end) runs nothing: same result, no second letter
            long replayRow = next++, replayMail = next++;
            var lot6 = await Reg(replayRow, 1, 24, 10_000, 1_000);
            var cancelOp = Op(PostOperationKind.AuctionCancel, Seller, "T13Seller", Call(lot6.AuctionId, 0, 0, 0, 0, 0, replayRow, null,
                Letter(AuctionRecipient.Seller, AuctionWhen.Done, "replaycancel", 0, false, replayMail)));
            var cancel1 = await Apply(cancelOp);
            Require(cancel1.Result == 0 && await Mails("replaycancel", Seller) == 1, "Cancel for the replay probe failed");
            Require(JsonSerializer.Serialize(await Apply(cancelOp)) == JsonSerializer.Serialize(cancel1) && await Mails("replaycancel", Seller) == 1, "A replayed cancel ran again");
            long replayStack = next++, replayBought = next++;
            var lot7 = await Reg(replayStack, 5, 24, 1_000, 100);
            var buyOp = Op(PostOperationKind.AuctionBuy, Buyer, "T13Buyer", Call(lot7.AuctionId, 0, 0, 0, 100, 2, replayStack, null,
                Letter(AuctionRecipient.Seller, AuctionWhen.Done, "replaybuy", 194),
                new(AuctionRecipient.Actor, AuctionWhen.Done, "Auctioneer", "replaybought", "body", 0, 0, false, Row(replayBought, 2, 2))));
            var buy1 = await Apply(buyOp);
            Require(buy1.Result == 0, "Buy for the replay probe failed");
            Require(JsonSerializer.Serialize(await Apply(buyOp)) == JsonSerializer.Serialize(buy1) && await Mails("replaybuy", Seller) == 1
                && await Scalar($"SELECT bCount FROM TITEMTABLE WHERE dlID={replayStack}") == 3, "A replayed buy ran again");

            // refused cancel (the lot is gone: 3, no letter), refused buy (more units than the lot holds: 7, the failure letter) and an end of a lot that is gone (1)
            var goneCancel = await Apply(Op(PostOperationKind.AuctionCancel, Seller, "T13Seller", Call(lot3.AuctionId, 0, 0, 0, 0, 0, cancelRow, null,
                Letter(AuctionRecipient.Seller, AuctionWhen.Done, "gonecancel", 0, false, next++))));
            Require(goneCancel.Result == 3 && await Mails("gonecancel", Seller) == 0, $"Cancel of a gone lot returned {goneCancel.Result}");
            var tooMany = await Apply(Op(PostOperationKind.AuctionBuy, Buyer, "T13Buyer", Call(lot7.AuctionId, 0, 0, 0, 100, 9, replayStack, null,
                Letter(AuctionRecipient.Actor, AuctionWhen.Failed, "toomany", 900),
                Letter(AuctionRecipient.Seller, AuctionWhen.Done, "toomanypaid", 100))));
            Require(tooMany.Result == 7 && await Mails("toomany", Buyer) == 1 && await Mails("toomanypaid", Seller) == 0
                && await Scalar($"SELECT bCount FROM TITEMTABLE WHERE dlID={replayStack}") == 3, $"Buy of too many units returned {tooMany.Result}");
            var goneEnd = await Apply(End(lot5, endRow, next++));
            Require(goneEnd.Result == 1, $"End of a gone lot returned {goneEnd.Result}, not 1");

            // the 3% tax is an INT in TAuctionReg: a direct price of 80 000 000 000 raises SQL error 8115 inside the proc, which the Map must never journal
            long huge = next++;
            tx.Save("overflow");
            int overflowError = 0;
            try
            {
                await Apply(Op(PostOperationKind.AuctionReg, Seller, "T13Seller", Call(0, 24, 80_000_000_000, 1_000, 0, 0, huge, Row(huge, 0),
                    Letter(AuctionRecipient.Actor, AuctionWhen.Failed, "hugefail", 1_600_000_000, item: huge))));
            }
            catch (SqlException ex) { overflowError = ex.Number; Console.WriteLine($"overflow reproduction: SqlException {ex.Number}: {ex.Message}"); }
            tx.Rollback("overflow");
            Require(overflowError == 8115, $"The overflowing register raised {overflowError}, not 8115");
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                Issue = 13, RegisterAtomicWithReceipt = true, ReplayIdempotent = true, RefusedRegisterUndoneItemReturned = true, BidRefundsInTransaction = true,
                RefusedBidRefunded = true, PartialBuyNewRow = true, WholeBuyReleasesLot = true, CancelAndEndRelease = true, EndBeforeTimeRefused = true, ReplaysRunNothing = true, RefusedCancelBuyEnd = true, TaxOverflowError = overflowError, RolledBack = true,
            }));
        }
        finally
        {
            await tx.RollbackAsync();
            await seeds.RestoreAsync();
        }
    }
}
