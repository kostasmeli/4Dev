using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace TMap.Data;

/// <summary>Every input of one <c>TSavePost</c> call. Read is always 0: a new mail is unread.</summary>
public sealed record PostMail(uint SendId, uint RecvId, string Target, string Sender, string Title, string Message,
    byte Type, uint Gold, uint Silver, uint Cooper, long Time)
{
    public void Validate()
    {
        if (RecvId == 0 || Target is null || Sender is null || Title is null || Message is null ||
            Target.Length > 50 || Sender.Length > 50 || Title.Length > 256 || Message.Length > 2048 || Time <= 0)
            throw new InvalidDataException("Incomplete mail header.");
    }
}

public enum PostOperationKind : byte { Send = 1, Take = 2, Pay = 3, AuctionReg = 4, AuctionBid = 5, AuctionBuy = 6, AuctionCancel = 7, AuctionEnd = 8, SendBack = 9, CashBonus = 10 }

/// <summary>One immutable mail operation a character triggered, journaled with that character's snapshot BEFORE the
/// client is answered and applied exactly once by <see cref="IPostOperationStore"/>.
/// Send: <see cref="Mail"/> is the new letter, <see cref="Attachment"/> the item copy (dlID already minted, post id
/// filled in by the store). Take: empties the letter <see cref="PostId"/> of <see cref="CharId"/>. Pay: settles the
/// bill <see cref="PostId"/> for <see cref="CharName"/>; <see cref="Mail"/> is the pre-rendered refund mail sent to
/// the payer when the bill can no longer be settled. The auction kinds (issue #13) carry their proc inputs and
/// pre-rendered letters in <see cref="Auction"/>; <see cref="CharId"/> is the acting character (for an end or a cancel,
/// the lot's seller). SendBack (issue #64) mails an item whose row already exists in <c>TITEMTABLE</c> (a cash cabinet item
/// the player could not receive): <see cref="Mail"/> is the letter, <see cref="Attachment"/> the same item (its dlID kept);
/// the row moves into the letter in the same transaction, and no character snapshot is involved. An item whose id another
/// character owns is refused with <see cref="ItemOwnedElsewhere"/> (a receipt, no letter), never thrown: a throw would hold the
/// save queue head forever. CashBonus (issue #64) credits <see cref="Bonus"/> to the character's account (<c>TGainCashBonus</c>) and is
/// journaled WITH the character's snapshot (version 5): the used-up card's removal and the credit are one record, so a quarantined or
/// crashed character can neither keep the card and the credit nor lose both. A refusal (the character row is gone) is a receipt, no letter.</summary>
public sealed record PostOperation(Guid OperationId, PostOperationKind Kind, uint CharId, uint PostId, string CharName,
    byte BillType, PostMail? Mail, ItemSaveData? Attachment, string Hash = "", AuctionCall? Auction = null, uint Bonus = 0)
{
    /// <summary>The <see cref="PostOperationResult.Result"/> of a SendBack whose item id another character owns.</summary>
    public const int ItemOwnedElsewhere = 1;

    public bool IsAuction => Kind is >= PostOperationKind.AuctionReg and <= PostOperationKind.AuctionEnd;

    /// <summary>Only a lot that was cancelled or ended is applied without a character snapshot (nothing of the
    /// character changes: the item and the money travel by letter).</summary>
    public bool NeedsNoSnapshot => Kind is PostOperationKind.AuctionCancel or PostOperationKind.AuctionEnd or PostOperationKind.SendBack;

    /// <summary>Stamps the hash of this operation's content, computed once when it is created. The receipt keeps that
    /// hash, so identity reuse is detected without re-serializing the record with whatever shape later code has.</summary>
    public PostOperation Seal() => this with { Hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(this with { Hash = "" }))) };

    public string Describe() => $"{OperationId} ({Kind}, character {CharId})";

    public void Validate()
    {
        if (OperationId == Guid.Empty || !Enum.IsDefined(Kind) || CharId == 0 || CharName is null || CharName.Length > 50 || Hash?.Length != 64 || !Hash.All(Uri.IsHexDigit))
            throw new InvalidDataException("Incomplete mail operation.");
        Mail?.Validate();
        if (IsAuction)
        {
            if (Mail is not null || Attachment is not null || PostId != 0 || BillType != 0 || Auction is null || CharName.Length == 0)
                throw new InvalidDataException("Auction operation does not match its kind.");
            Auction.Validate(Kind);
            return;
        }
        if (Auction is not null) throw new InvalidDataException("Mail operation carries an auction call.");
        bool ok = Kind switch
        {
            PostOperationKind.Send => Mail is not null && PostId == 0 && BillType == 0,
            PostOperationKind.SendBack => Mail is not null && Attachment is not null && PostId == 0 && BillType == 0 && Bonus == 0,
            PostOperationKind.CashBonus => Mail is null && Attachment is null && PostId == 0 && BillType == 0 && Bonus != 0,
            PostOperationKind.Take => Mail is null && Attachment is null && PostId != 0 && BillType == 0,
            _ => Mail is not null && Attachment is null && PostId != 0 && CharName.Length != 0 && BillType != 0 && Bonus == 0,
        };
        if (!ok) throw new InvalidDataException("Mail operation does not match its kind.");
        if (Attachment is { } item)
        {
            if (Kind is not (PostOperationKind.Send or PostOperationKind.SendBack)) throw new InvalidDataException("Mail attachment must be one complete new item row.");
            ValidateNewMailItem(item);
        }
    }

    public static void ValidateNewMailItem(ItemSaveData item)
    {
        if (item.DlId <= 0 || item.StorageType != 2 || item.StorageId != 0 || item.TemplateId == 0 || item.Count == 0 ||
            item.Magic?.Length != 6 || item.Value?.Length != 6 || item.Ext?.Length != 6)
            throw new InvalidDataException("Mail attachment must be one complete new item row.");
    }
}

/// <summary>The stored outcome. <see cref="Result"/> is the proc's code (0 success). Send: <see cref="PostId"/> is the
/// new mail. Pay: <see cref="NewId"/>, <see cref="Sender"/>, <see cref="RecvName"/> and <see cref="Title"/> are the
/// bill proc's outputs (the mail that tells the bill's sender about the payment). Auction kinds: <see cref="Auction"/>
/// is the proc's outcome and the letters written (stored as JSON in the receipt). <see cref="Replayed"/>: the receipt already existed,
/// so this application ran nothing (a second copy of an ambiguously appended record, or a record replayed after a crash).</summary>
public readonly record struct PostOperationResult(int Result, uint PostId, uint NewId, string Sender, string RecvName, string Title,
    AuctionOutcome? Auction = null, bool Replayed = false);

public interface IPostOperationStore
{
    Task VerifyPostOperationSchemaAsync();
    /// <summary>Runs the operation in one transaction, behind a receipt row: a second call with the same id returns the
    /// stored result without running anything.</summary>
    Task<PostOperationResult> ApplyPostOperationAsync(PostOperation operation);
}

public sealed partial class GameDatabase : IPostOperationStore
{
    public async Task VerifyPostOperationSchemaAsync()
    {
        await using var c = await OpenAsync(default);
        await using var cmd = new SqlCommand("SELECT TOP(0) OperationId,CharId,Kind,PayloadHash,Result,PostId,NewId,Sender,RecvName,Title,Outcome FROM dbo.TPostOperation", c);
        await cmd.ExecuteNonQueryAsync(); // required schema: no empty fallback on deployment mistakes
        // Migration 071 is one transaction: the column and the kinds the check admits arrive together or not at all.
        await using var kinds = new SqlCommand("SELECT COUNT(*) FROM sys.check_constraints WHERE name=N'CK_TPostOperation_Kind' AND parent_object_id=OBJECT_ID(N'dbo.TPostOperation') AND definition LIKE N'%[[]Kind]=(10)%'", c);
        if (Convert.ToInt32(await kinds.ExecuteScalarAsync()) != 1) throw new InvalidOperationException("TPostOperation does not admit every operation kind: apply migrations 071 and 074.");
    }

    public async Task<PostOperationResult> ApplyPostOperationAsync(PostOperation operation)
    {
        await using var c = await OpenAsync(default);
        await using var tx = (SqlTransaction)await c.BeginTransactionAsync();
        var result = await ApplyPostOperationAsync(c, tx, operation);
        await tx.CommitAsync();
        return result;
    }

    /// <summary>The same, inside a caller-owned transaction (the caller commits).</summary>
    public static async Task<PostOperationResult> ApplyPostOperationAsync(SqlConnection c, SqlTransaction tx, PostOperation op)
    {
        op.Validate();
        await using (var existing = new SqlCommand(@"SELECT CharId,PayloadHash,Result,PostId,NewId,Sender,RecvName,Title,Outcome
FROM dbo.TPostOperation WITH(UPDLOCK,HOLDLOCK) WHERE OperationId=@id", c, tx))
        {
            existing.Parameters.Add(SqlProc.In("@id", SqlDbType.UniqueIdentifier, op.OperationId));
            await using var r = await existing.ExecuteReaderAsync();
            if (await r.ReadAsync())
            {
                if (r.GetUIntSafe(0) != op.CharId || r.GetString(1) != op.Hash)
                    throw new InvalidDataException($"Mail operation {op.Describe()} reuses an operation id with different content (receipt hash {r.GetString(1)}, record hash {op.Hash}).");
                return new(r.GetInt32(2), r.GetUIntSafe(3), r.GetUIntSafe(4), r.GetStringSafe(5), r.GetStringSafe(6), r.GetStringSafe(7),
                    r.IsDBNull(8) ? null : JsonSerializer.Deserialize<AuctionOutcome>(r.GetString(8)), Replayed: true);
            }
        }

        PostOperationResult result = new(0, 0, 0, "", "", "");
        switch (op.Kind)
        {
            case PostOperationKind.Send:
                result = new(0, await InsertPostAsync(c, tx, op.Mail!, op.Attachment is { } attached ? new[] { attached } : Array.Empty<ItemSaveData>(), mintItemIds: false), 0, "", "", "");
                break;
            case PostOperationKind.SendBack:
                // The item's row is still in the bag/cabinet slot the proc gave it (or already gone): move it into the letter, all or
                // nothing. An id another character owns is a durable refusal, not an exception that would hold the queue head.
                long owner;
                await using (var find = new SqlCommand("SELECT ISNULL(MAX(CAST(dwOwnerID AS bigint)), -1) FROM dbo.TITEMTABLE WITH(UPDLOCK,HOLDLOCK) WHERE dlID=@id", c, tx))
                {
                    find.Parameters.Add(SqlProc.In("@id", SqlDbType.BigInt, op.Attachment!.Value.DlId));
                    owner = Convert.ToInt64(await find.ExecuteScalarAsync());
                }
                if (owner != -1 && owner != op.CharId) { result = new(PostOperation.ItemOwnedElsewhere, 0, 0, "", "", ""); break; }
                await using (var move = new SqlCommand("DELETE FROM dbo.TITEMTABLE WHERE dlID=@id AND dwOwnerID=@char", c, tx))
                {
                    move.Parameters.AddRange([SqlProc.In("@id", SqlDbType.BigInt, op.Attachment!.Value.DlId), SqlProc.In("@char", SqlDbType.Int, unchecked((int)op.CharId))]);
                    await move.ExecuteNonQueryAsync();
                }
                result = new(0, await InsertPostAsync(c, tx, op.Mail!, [op.Attachment!.Value], mintItemIds: false), 0, "", "", "");
                break;
            case PostOperationKind.CashBonus:
                // TGame_gsp.TGainCashBonus EXECs TGlobal_gsp's proc on this server: one local transaction with the receipt (and the
                // snapshot that removes the card). A refusal undoes the proc and is stored as a receipt; slot 0xFF skips the proc's row delete.
                tx.Save("bonus");
                var bonusRet = SqlProc.Ret();
                await SqlProc.ExecAsync(c, "TGainCashBonus", bonusRet, [
                    SqlProc.In("@dwCharID", SqlDbType.Int, unchecked((int)op.CharId)), SqlProc.In("@bInven", SqlDbType.TinyInt, (byte)0xFF),
                    SqlProc.In("@bItemID", SqlDbType.TinyInt, (byte)0xFF), SqlProc.In("@dwBonus", SqlDbType.Int, unchecked((int)op.Bonus))], default, tx);
                if (bonusRet.AsInt() == 0) break;
                tx.Rollback("bonus");
                result = new(bonusRet.AsInt(), 0, 0, "", "", "");
                break;
            case PostOperationKind.Take:
                await SqlProc.ExecAsync(c, "TPostGetItem", null, [
                    SqlProc.In("@p0", SqlDbType.Int, unchecked((int)op.CharId)), SqlProc.In("@p1", SqlDbType.Int, unchecked((int)op.PostId))], default, tx);
                break;
            case PostOperationKind.Pay:
                // A bill someone else settled first fails here: undo the proc and hand the payment back by mail,
                // in the same transaction as the payer's snapshot, so the money is never in neither place.
                tx.Save("bill");
                var ret = SqlProc.Ret(); var newId = SqlProc.Out("@p0", SqlDbType.Int); var sender = SqlProc.Out("@p1", SqlDbType.VarChar, 50);
                var recver = SqlProc.Out("@p2", SqlDbType.VarChar, 50); var title = SqlProc.Out("@p3", SqlDbType.VarChar, 256);
                await SqlProc.ExecAsync(c, "TPostBillsUpdate", ret, [newId, sender, recver, title,
                    SqlProc.In("@p4", SqlDbType.Int, unchecked((int)op.PostId)), SqlProc.In("@p5", SqlDbType.VarChar, op.CharName, 50),
                    SqlProc.In("@p6", SqlDbType.TinyInt, op.BillType)], default, tx);
                if (ret.AsInt() == 0) result = new(0, 0, newId.AsUInt(), sender.AsString(), recver.AsString(), title.AsString());
                else
                {
                    tx.Rollback("bill");
                    await InsertPostAsync(c, tx, op.Mail!, [], mintItemIds: false);
                    result = new(ret.AsInt(), 0, 0, "", "", "");
                }
                break;
            default:
                var outcome = await RunAuctionOperationAsync(c, tx, op);
                result = new(outcome.Ret, 0, 0, "", "", "", outcome);
                break;
        }
        await using var receipt = new SqlCommand(@"INSERT dbo.TPostOperation(OperationId,CharId,Kind,PayloadHash,Result,PostId,NewId,Sender,RecvName,Title,Outcome)
VALUES(@id,@char,@kind,@hash,@result,@post,@new,@sender,@recv,@title,@outcome)", c, tx);
        receipt.Parameters.AddRange([SqlProc.In("@id", SqlDbType.UniqueIdentifier, op.OperationId),
            SqlProc.In("@char", SqlDbType.Int, unchecked((int)op.CharId)), SqlProc.In("@kind", SqlDbType.TinyInt, (byte)op.Kind),
            SqlProc.In("@hash", SqlDbType.Char, op.Hash, 64), SqlProc.In("@result", SqlDbType.Int, result.Result),
            SqlProc.In("@post", SqlDbType.Int, unchecked((int)result.PostId)), SqlProc.In("@new", SqlDbType.Int, unchecked((int)result.NewId)),
            SqlProc.In("@sender", SqlDbType.VarChar, result.Sender, 50), SqlProc.In("@recv", SqlDbType.VarChar, result.RecvName, 50),
            SqlProc.In("@title", SqlDbType.VarChar, result.Title, 256),
            SqlProc.In("@outcome", SqlDbType.NVarChar, result.Auction is null ? null : JsonSerializer.Serialize(result.Auction), -1)]);
        await receipt.ExecuteNonQueryAsync();
        return result;
    }

    /// <summary>The header + attachment insert every native mail writer shares (operator rewards, player mail). The
    /// items get this mail's id as storage id; their owner is the recipient. All-or-nothing inside the caller's
    /// transaction. <paramref name="mintItemIds"/>: take ids from <c>TGenerateDBItemID</c> (the caller holds the
    /// lock that serializes it) instead of using the rows' own, already-minted, dlIDs.</summary>
    internal static async Task<uint> InsertPostAsync(SqlConnection c, SqlTransaction tx, PostMail mail,
        IReadOnlyList<ItemSaveData> items, bool mintItemIds)
    {
        var ret = SqlProc.Ret(); var post = SqlProc.Out("@make", SqlDbType.Int); var recv = SqlProc.Out("@recv", SqlDbType.Int);
        await SqlProc.ExecAsync(c, "TSavePost", ret, new[]
        {
            post, recv, SqlProc.In("@sendId", SqlDbType.Int, unchecked((int)mail.SendId)), SqlProc.In("@char", SqlDbType.Int, unchecked((int)mail.RecvId)),
            SqlProc.In("@target", SqlDbType.VarChar, mail.Target, 50), SqlProc.In("@sender", SqlDbType.VarChar, mail.Sender, 50),
            SqlProc.In("@title", SqlDbType.VarChar, mail.Title, 256), SqlProc.In("@body", SqlDbType.VarChar, mail.Message, 2048),
            SqlProc.In("@read", SqlDbType.TinyInt, (byte)0), SqlProc.In("@type", SqlDbType.TinyInt, mail.Type),
            SqlProc.In("@gold", SqlDbType.Int, unchecked((int)mail.Gold)), SqlProc.In("@silver", SqlDbType.Int, unchecked((int)mail.Silver)),
            SqlProc.In("@cooper", SqlDbType.Int, unchecked((int)mail.Cooper)), SqlProc.In("@time", SqlDbType.SmallDateTime, FromTime64(mail.Time))
        }, default, tx);
        uint postId = post.AsUInt();
        if (ret.AsInt() != 0 || postId == 0 || recv.AsUInt() != mail.RecvId)
            throw new IOException("Native mail header was rejected.");
        foreach (var row in items)
        {
            long itemId = row.DlId;
            if (mintItemIds)
            {
                var id = SqlProc.Out("@id", SqlDbType.BigInt);
                await SqlProc.ExecAsync(c, "TGenerateDBItemID", null, [id], default, tx);
                itemId = Convert.ToInt64(id.Value);
            }
            await using (var check = new SqlCommand(@"IF @id<=0 OR EXISTS(SELECT 1 FROM dbo.TITEMTABLE WITH(UPDLOCK,HOLDLOCK) WHERE dlID=@id)
THROW 51045,'Mail attachment item ID is invalid or already owned',1;", c, tx))
            {
                check.Parameters.Add(SqlProc.In("@id", SqlDbType.BigInt, itemId)); await check.ExecuteNonQueryAsync();
            }
            var item = row with { DlId = itemId, StorageId = postId };
            var itemRet = SqlProc.Ret();
            await SqlProc.ExecAsync(c, "TSaveItemDirect", itemRet, ItemArgs(unchecked((int)mail.RecvId), item), default, tx);
            if (itemRet.AsInt() != 0) throw new IOException("Native mail attachment was rejected.");
            await using var verify = new SqlCommand(@"IF NOT EXISTS(SELECT 1 FROM dbo.TITEMTABLE WHERE dlID=@id AND dwOwnerID=@char
AND bStorageType=2 AND dwStorageID=@post AND bItemID=@slot AND wItemID=@item AND bCount=@count)
THROW 51045,'Mail attachment was not stored',1;", c, tx);
            verify.Parameters.AddRange([
                SqlProc.In("@id", SqlDbType.BigInt, itemId), SqlProc.In("@char", SqlDbType.Int, unchecked((int)mail.RecvId)),
                SqlProc.In("@post", SqlDbType.Int, unchecked((int)postId)), SqlProc.In("@slot", SqlDbType.TinyInt, item.ItemSlot),
                SqlProc.In("@item", SqlDbType.SmallInt, unchecked((short)item.TemplateId)), SqlProc.In("@count", SqlDbType.TinyInt, item.Count)]);
            await verify.ExecuteNonQueryAsync();
        }
        await using var contain = new SqlCommand(@"UPDATE dbo.TPOSTTABLE SET bContain=@contain WHERE dwPostID=@post AND dwCharID=@char;
IF @@ROWCOUNT<>1 THROW 51045,'Mail header was not stored',1;", c, tx);
        contain.Parameters.AddRange([SqlProc.In("@contain", SqlDbType.TinyInt, items.Count == 0 ? (byte)0 : (byte)1),
            SqlProc.In("@post", SqlDbType.Int, unchecked((int)postId)), SqlProc.In("@char", SqlDbType.Int, unchecked((int)mail.RecvId))]);
        await contain.ExecuteNonQueryAsync();
        return postId;
    }
}
