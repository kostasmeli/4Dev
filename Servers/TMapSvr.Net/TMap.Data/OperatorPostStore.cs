using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace TMap.Data;

// Newly created server rewards only. Existing inventory items use their own transfer contracts.
public sealed record OperatorPostIntent(Guid OperationId, uint CharId, string Receiver, string Title,
    string Message, byte Type, uint Gold, uint Silver, uint Cooper, long Time, List<ItemSaveData> Items,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Sender = null)
{
    /// <summary>The sender's name when the letter does not name one (the payload of an intent without a sender stays byte-identical).</summary>
    public const string DefaultSender = "Operator";
    public string SenderName => Sender ?? DefaultSender;

    public void Validate()
    {
        if (OperationId == Guid.Empty || CharId == 0 || Receiver is null || Title is null || Message is null ||
            Receiver.Length > 50 || (Sender?.Length ?? 0) > 50 || Title.Length > 256 || Message.Length > 2048 || Time <= 0 || Items is null || Items.Count > 256)
            throw new InvalidDataException("Incomplete server reward mail.");
        for (int i = 0; i < Items.Count; i++)
        {
            var item = Items[i];
            if (item.DlId != 0 || item.StorageType != 2 || item.StorageId != 0 || item.ItemSlot != i ||
                item.TemplateId == 0 || item.Count == 0 || item.Magic?.Length != 6 || item.Value?.Length != 6 || item.Ext?.Length != 6)
                throw new InvalidDataException("Server reward mail must contain complete new-item snapshots in distinct slots.");
        }
    }
}

public readonly record struct OperatorPostResult(int Result, uint PostId, uint CharId, string Receiver, bool Created);
public interface IOperatorPostStore
{
    Task VerifyOperatorPostSchemaAsync();
    Task<OperatorPostResult> DeliverOperatorPostAsync(OperatorPostIntent intent);
}

public sealed partial class GameDatabase : IOperatorPostStore
{
    public async Task VerifyOperatorPostSchemaAsync()
    {
        await using var c = await OpenAsync(default);
        await using var cmd = new SqlCommand("SELECT TOP(0) OperationId,CharId,Payload,Result,PostId,ReceiverName FROM dbo.TOperatorPostOperation", c);
        await cmd.ExecuteNonQueryAsync(); // required schema: no empty fallback on deployment mistakes
    }

    public async Task<OperatorPostResult> DeliverOperatorPostAsync(OperatorPostIntent intent)
        => await DeliverOperatorPostAsync(intent, null);

    public async Task<OperatorPostResult> DeliverOperatorPostAsync(OperatorPostIntent intent,
        Func<SqlConnection, SqlTransaction, OperatorPostResult, Task>? onCommittedMail)
    {
        intent.Validate();
        string payload = JsonSerializer.Serialize(intent);
        await using var c = await OpenAsync(default);
        await using var tx = (SqlTransaction)await c.BeginTransactionAsync();
        // Same operation can be replayed after commit/connection loss or by another queue owner.
        // A global transaction lock also serializes native DB item-ID allocation between .NET mail writers.
        await using (var claim = new SqlCommand(@"
DECLARE @r int;
EXEC @r=sys.sp_getapplock @Resource='4Dev.OperatorPost',@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=15000;
IF @r<0 THROW 51045,'Server reward mail lock unavailable',1;", c, tx)) await claim.ExecuteNonQueryAsync();
        await using (var existing = new SqlCommand(@"SELECT CharId,Payload,Result,PostId,ReceiverName
FROM dbo.TOperatorPostOperation WITH(UPDLOCK,HOLDLOCK) WHERE OperationId=@id", c, tx))
        {
            existing.Parameters.Add(SqlProc.In("@id", SqlDbType.UniqueIdentifier, intent.OperationId));
            await using var r = await existing.ExecuteReaderAsync();
            if (await r.ReadAsync())
            {
                if (r.GetUIntSafe(0) != intent.CharId || r.GetString(1) != payload)
                    throw new InvalidDataException("Server reward mail identity reused with different content.");
                return new(r.GetInt32(2), r.GetUIntSafe(3), intent.CharId, r.GetString(4), false);
            }
        }

        string? receiver;
        await using (var find = new SqlCommand("SELECT szName FROM dbo.TCHARTABLE WITH(HOLDLOCK) WHERE dwCharID=@char", c, tx))
        {
            find.Parameters.Add(SqlProc.In("@char", SqlDbType.Int, unchecked((int)intent.CharId)));
            receiver = await find.ExecuteScalarAsync() as string;
        }
        uint postId = 0;
        int result = receiver is null ? 1 : 0; // a deleted recipient is a durable rejection, not an orphan mail or blocked queue
        if (result == 0)
            postId = await InsertPostAsync(c, tx, new(0, intent.CharId, receiver!, intent.SenderName, intent.Title, intent.Message, intent.Type,
                intent.Gold, intent.Silver, intent.Cooper, intent.Time), intent.Items, mintItemIds: true);
        await using (var receipt = new SqlCommand(@"INSERT dbo.TOperatorPostOperation(OperationId,CharId,Payload,Result,PostId,ReceiverName)
VALUES(@id,@char,@payload,@result,@post,@name)", c, tx))
        {
            receipt.Parameters.AddRange([SqlProc.In("@id", SqlDbType.UniqueIdentifier, intent.OperationId),
                SqlProc.In("@char", SqlDbType.Int, unchecked((int)intent.CharId)), SqlProc.In("@payload", SqlDbType.NVarChar, payload, -1),
                SqlProc.In("@result", SqlDbType.Int, result), SqlProc.In("@post", SqlDbType.Int, unchecked((int)postId)),
                SqlProc.In("@name", SqlDbType.VarChar, receiver ?? "", 50)]);
            await receipt.ExecuteNonQueryAsync();
        }
        if (result == 0 && onCommittedMail is not null)
            await onCommittedMail(c, tx, new(result, postId, intent.CharId, receiver!, true));
        await tx.CommitAsync();
        return new(result, postId, intent.CharId, receiver ?? "", result == 0);
    }
}
