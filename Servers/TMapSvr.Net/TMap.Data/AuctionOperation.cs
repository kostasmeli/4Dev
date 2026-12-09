using System.Data;
using Microsoft.Data.SqlClient;

namespace TMap.Data;

/// <summary>Who an auction letter goes to. Actor: the character that acted (the bidder, the buyer, the seller listing).
/// Seller and Other come from what the procedure reports once it ran: Other is the bidder that was outbid or dropped, or
/// at the end the winner.</summary>
public enum AuctionRecipient : byte { Actor = 1, Seller = 2, Other = 3 }

/// <summary>When an auction letter is written, judged on the procedure's outcome inside the operation transaction.</summary>
public enum AuctionWhen : byte { Failed = 1, Done = 2, DoneWithOther = 3, DoneWithoutOther = 4 }

/// <summary>One letter the auctioneer sends, fully rendered when the operation is created. <see cref="MoneyFromProc"/>:
/// the amount is the procedure's price output (a refund of the bid that was beaten, the winning price less tax).
/// <see cref="Item"/> is a complete new row with its dlID already minted.</summary>
public sealed record AuctionLetter(AuctionRecipient To, AuctionWhen When, string Sender, string Title, string Message, byte Type,
    long Money, bool MoneyFromProc, ItemSaveData? Item)
{
    public void Validate()
    {
        if (!Enum.IsDefined(To) || !Enum.IsDefined(When) || Sender is null || Title is null || Message is null || Money < 0 ||
            Sender.Length > 50 || Title.Length > 256 || Message.Length > 2048)
            throw new InvalidDataException("Incomplete auction letter.");
        if (Item is { } item) PostOperation.ValidateNewMailItem(item);
    }
}

/// <summary>The proc inputs of one auction operation and the letters it sends. REG: <see cref="LotItem"/> is the lot's row
/// (the seller's until the proc moves it, dlID = <see cref="LotItemId"/>), <see cref="Direct"/>, <see cref="Start"/>,
/// <see cref="Hours"/>. BID: <see cref="Price"/> is the bid, <see cref="Account"/> the bidder's account (for the map's
/// in-memory lot). BUY: <see cref="Price"/> is the unit price, <see cref="Count"/> the units. CANCEL/END: the lot only.
/// <see cref="LotItemId"/> is the lot's item row, released when the lot is gone.</summary>
public sealed record AuctionCall(ushort NpcId, uint AuctionId, ushort Hours, long Direct, long Start, long Price, byte Count,
    long LotItemId, ItemSaveData? LotItem, uint Account, long Time, List<AuctionLetter> Letters)
{
    public void Validate(PostOperationKind kind)
    {
        bool ok = NpcId != 0 && Time > 0 && Letters is { Count: <= 4 } && LotItemId > 0 && kind switch
        {
            PostOperationKind.AuctionReg => AuctionId == 0 && LotItem is { } lot && lot.DlId == LotItemId && Start > 0 && Direct >= Start,
            PostOperationKind.AuctionBid => AuctionId != 0 && LotItem is null && Price > 0 && Account != 0,
            PostOperationKind.AuctionBuy => AuctionId != 0 && LotItem is null && Price > 0 && Count > 0,
            _ => AuctionId != 0 && LotItem is null,
        };
        if (!ok) throw new InvalidDataException("Auction operation does not match its kind.");
        foreach (var letter in Letters) letter.Validate();
        var minted = Letters.Where(l => l.Item is not null).Select(l => l.Item!.Value.DlId).ToList();
        if (minted.Distinct().Count() != minted.Count || (kind != PostOperationKind.AuctionReg && minted.Contains(LotItemId)))
            throw new InvalidDataException("Auction letters share item identities.");
    }
}

/// <summary>A letter that was written, so the map can tell its receiver.</summary>
public sealed record DeliveredLetter(uint PostId, string Target, string Sender, string Title, byte Type, long Time);

/// <summary>What the procedure reported (neutral names: Other is the dropped bidder, or the winner at the end; Price is the
/// refund owed to Other, or the net price at the end), the receipt's stored outcome, and the letters written.</summary>
public sealed record AuctionOutcome(int Ret, uint AuctionId, long Start, long End, long BidTime, uint Seller, string SellerName,
    uint Other, string OtherName, long Price, List<DeliveredLetter> Delivered);

public sealed partial class GameDatabase
{
    private static (uint Gold, uint Silver, uint Cooper) SplitAuctionMoney(long money)
        => ((uint)(money / 1000 / 1000), (uint)(money / 1000 % 1000), (uint)(money % 1000));   // CalcMoney, MONEY_MULTIPLY

    /// <summary>The letters an operation writes for a procedure outcome: the same rule for the SQL store and for test
    /// doubles. A letter whose receiver the procedure did not report is not written.</summary>
    public static List<(AuctionLetter Letter, PostMail Mail)> AuctionLetters(PostOperation op, AuctionOutcome outcome)
    {
        var call = op.Auction!;
        var list = new List<(AuctionLetter, PostMail)>();
        foreach (var letter in call.Letters)
        {
            bool due = letter.When switch
            {
                AuctionWhen.Failed => outcome.Ret != 0,
                AuctionWhen.Done => outcome.Ret == 0,
                AuctionWhen.DoneWithOther => outcome.Ret == 0 && outcome.Other != 0,
                _ => outcome.Ret == 0 && outcome.Other == 0,
            };
            var (id, name) = letter.To switch
            {
                AuctionRecipient.Actor => (op.CharId, op.CharName),
                AuctionRecipient.Seller => (outcome.Seller, outcome.SellerName),
                _ => (outcome.Other, outcome.OtherName),
            };
            if (!due || id == 0) continue;
            var (gold, silver, cooper) = SplitAuctionMoney(letter.MoneyFromProc ? outcome.Price : letter.Money);
            list.Add((letter, new PostMail(0, id, name, letter.Sender, letter.Title, letter.Message, letter.Type, gold, silver, cooper, call.Time)));
        }
        return list;
    }

    /// <summary>The proc under a savepoint inside the operation transaction: a refused call leaves nothing of the proc
    /// (the lot row saved for REG included) and only the failure letters; a done one releases the lot's item row once
    /// its lot is gone and writes the done letters.</summary>
    private static async Task<AuctionOutcome> RunAuctionOperationAsync(SqlConnection c, SqlTransaction tx, PostOperation op)
    {
        var call = op.Auction!;
        tx.Save("auction");
        var outcome = op.Kind switch
        {
            PostOperationKind.AuctionReg => await AuctionRegAsync(c, tx, op, call),
            PostOperationKind.AuctionBid => await AuctionBidAsync(c, tx, op, call),
            PostOperationKind.AuctionBuy => await AuctionBuyAsync(c, tx, op, call),
            PostOperationKind.AuctionCancel => await AuctionCancelAsync(c, tx, op, call),
            _ => await AuctionEndAsync(c, tx, call),
        };
        if (outcome.Ret != 0) tx.Rollback("auction");
        else if (op.Kind is PostOperationKind.AuctionBuy or PostOperationKind.AuctionCancel or PostOperationKind.AuctionEnd)
        {
            await using var release = new SqlCommand(@"DELETE dbo.TITEMTABLE WHERE dlID=@lot AND bOwnerType=2
AND NOT EXISTS(SELECT 1 FROM dbo.TAUCTIONTABLE WHERE dlItemID=@lot)", c, tx);
            release.Parameters.Add(SqlProc.In("@lot", SqlDbType.BigInt, call.LotItemId));
            await release.ExecuteNonQueryAsync();
        }
        var delivered = new List<DeliveredLetter>();
        foreach (var (letter, mail) in AuctionLetters(op, outcome))
        {
            uint postId = await InsertPostAsync(c, tx, mail, letter.Item is { } item ? [item] : [], mintItemIds: false);
            delivered.Add(new(postId, mail.Target, mail.Sender, mail.Title, mail.Type, mail.Time));
        }
        return outcome with { Delivered = delivered };
    }

    private static AuctionOutcome Outcome(int ret) => new(ret, 0, 0, 0, 0, 0, "", 0, "", 0, []);

    private static async Task<AuctionOutcome> AuctionRegAsync(SqlConnection c, SqlTransaction tx, PostOperation op, AuctionCall call)
    {
        var row = call.LotItem!.Value;
        await SqlProc.ExecAsync(c, "TSaveItemDirect", null, ItemArgs(unchecked((int)op.CharId), row), default, tx);
        var ret = SqlProc.Ret();
        var id = SqlProc.Out("@p6", SqlDbType.Int);
        var ds = SqlProc.Out("@p7", SqlDbType.SmallDateTime);
        var de = SqlProc.Out("@p8", SqlDbType.SmallDateTime);
        await SqlProc.ExecAsync(c, "TAuctionReg", ret, [
            SqlProc.In("@p0", SqlDbType.SmallInt, unchecked((short)call.NpcId)), SqlProc.In("@p1", SqlDbType.SmallInt, unchecked((short)call.Hours)),
            SqlProc.In("@p2", SqlDbType.Int, unchecked((int)op.CharId)), SqlProc.In("@p3", SqlDbType.BigInt, call.Direct),
            SqlProc.In("@p4", SqlDbType.BigInt, call.Start), SqlProc.In("@p5", SqlDbType.BigInt, call.LotItemId), id, ds, de], default, tx);
        return Outcome(ret.AsInt()) with { AuctionId = UInt(id), Start = Secs(ds), End = Secs(de) };
    }

    private static async Task<AuctionOutcome> AuctionBidAsync(SqlConnection c, SqlTransaction tx, PostOperation op, AuctionCall call)
    {
        var ret = SqlProc.Ret();
        var dropPrice = SqlProc.Out("@p4", SqlDbType.BigInt);
        var dropBidder = SqlProc.Out("@p5", SqlDbType.Int);
        var dropName = SqlProc.Out("@p6", SqlDbType.VarChar, 50);
        var time = SqlProc.Out("@p7", SqlDbType.SmallDateTime);
        await SqlProc.ExecAsync(c, "TAuctionBid", ret, [
            SqlProc.In("@p0", SqlDbType.SmallInt, unchecked((short)call.NpcId)), SqlProc.In("@p1", SqlDbType.Int, unchecked((int)call.AuctionId)),
            SqlProc.In("@p2", SqlDbType.Int, unchecked((int)op.CharId)), SqlProc.In("@p3", SqlDbType.BigInt, call.Price),
            dropPrice, dropBidder, dropName, time], default, tx);
        return Outcome(ret.AsInt()) with { AuctionId = call.AuctionId, BidTime = Secs(time), Other = UInt(dropBidder), OtherName = Str(dropName), Price = Long(dropPrice) };
    }

    private static async Task<AuctionOutcome> AuctionBuyAsync(SqlConnection c, SqlTransaction tx, PostOperation op, AuctionCall call)
    {
        var ret = SqlProc.Ret();
        var seller = SqlProc.Out("@p5", SqlDbType.Int);
        var sellerName = SqlProc.Out("@p6", SqlDbType.VarChar, 50);
        var dropBidder = SqlProc.Out("@p7", SqlDbType.Int);
        var dropName = SqlProc.Out("@p8", SqlDbType.VarChar, 50);
        var dropPrice = SqlProc.Out("@p9", SqlDbType.BigInt);
        await SqlProc.ExecAsync(c, "TAuctionBuyDirect", ret, [
            SqlProc.In("@p0", SqlDbType.SmallInt, unchecked((short)call.NpcId)), SqlProc.In("@p1", SqlDbType.Int, unchecked((int)call.AuctionId)),
            SqlProc.In("@p2", SqlDbType.Int, unchecked((int)op.CharId)), SqlProc.In("@p3", SqlDbType.TinyInt, call.Count),
            SqlProc.In("@p4", SqlDbType.BigInt, call.Price), seller, sellerName, dropBidder, dropName, dropPrice], default, tx);
        return Outcome(ret.AsInt()) with { AuctionId = call.AuctionId, Seller = UInt(seller), SellerName = Str(sellerName),
            Other = UInt(dropBidder), OtherName = Str(dropName), Price = Long(dropPrice) };
    }

    private static async Task<AuctionOutcome> AuctionCancelAsync(SqlConnection c, SqlTransaction tx, PostOperation op, AuctionCall call)
    {
        var ret = SqlProc.Ret();
        var seller = SqlProc.Out("@p2", SqlDbType.VarChar, 50);
        var bidder = SqlProc.Out("@p3", SqlDbType.VarChar, 50);
        var bidderId = SqlProc.Out("@p4", SqlDbType.Int);
        var price = SqlProc.Out("@p5", SqlDbType.BigInt);
        await SqlProc.ExecAsync(c, "TAuctionRegCancel", ret, [
            SqlProc.In("@p0", SqlDbType.SmallInt, unchecked((short)call.NpcId)), SqlProc.In("@p1", SqlDbType.Int, unchecked((int)call.AuctionId)),
            seller, bidder, bidderId, price], default, tx);
        // The proc reports the seller by name only; its id is the operation's character (the lot's seller).
        return Outcome(ret.AsInt()) with { AuctionId = call.AuctionId, Seller = op.CharId, SellerName = Str(seller), Other = UInt(bidderId), OtherName = Str(bidder), Price = Long(price) };
    }

    private static async Task<AuctionOutcome> AuctionEndAsync(SqlConnection c, SqlTransaction tx, AuctionCall call)
    {
        var ret = SqlProc.Ret();
        var buyer = SqlProc.Out("@p2", SqlDbType.Int);
        var seller = SqlProc.Out("@p3", SqlDbType.Int);
        var buyerName = SqlProc.Out("@p4", SqlDbType.VarChar, 50);
        var sellerName = SqlProc.Out("@p5", SqlDbType.VarChar, 50);
        var price = SqlProc.Out("@p6", SqlDbType.BigInt);
        await SqlProc.ExecAsync(c, "TAuctionEnd", ret, [
            SqlProc.In("@p0", SqlDbType.SmallInt, unchecked((short)call.NpcId)), SqlProc.In("@p1", SqlDbType.Int, unchecked((int)call.AuctionId)),
            buyer, seller, buyerName, sellerName, price], default, tx);
        return Outcome(ret.AsInt()) with { AuctionId = call.AuctionId, Seller = UInt(seller), SellerName = Str(sellerName),
            Other = UInt(buyer), OtherName = Str(buyerName), Price = Long(price) };
    }
}
