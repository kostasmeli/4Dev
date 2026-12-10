using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace TMap.Data;

/// <summary>One castle war's result, frozen at the war's end under its own id (migration 072, issues #73/#78): the occupation
/// change, the winners' reward letters and the winners who owe stat exp.</summary>
public sealed record CastleSettlement(Guid Id, ushort Castle, byte Type, uint Guild, uint LoseGuild,
    List<OperatorPostIntent> Letters, List<uint> StatExpChars, int StatExp);

/// <summary>What the occupation proc and the letters came to; <see cref="Posts"/> is empty when this call found the settlement
/// already applied (a replay).</summary>
public sealed record CastleSettlementOutcome(int Ret, byte Country, List<OperatorPostResult> Posts);

/// <summary>A settlement that is not finished: not applied yet, stat exp still owed, or not echoed by the World.</summary>
public sealed record CastleSettlementRecord(CastleSettlement Settlement, bool Applied, int Ret, byte Country, bool Acked, List<uint> StatExpPending, string? Unreadable = null);

public interface ICastleSettlementStore : ICastleWarStore
{
    Task VerifyCastleSettlementSchemaAsync();
    /// <summary>Records the settlement, then applies the occupation proc and the letters in one transaction. Idempotent per id.</summary>
    Task<CastleSettlementOutcome> SettleCastleAsync(CastleSettlement settlement);
    /// <summary>Journals the settlement (step 1 alone); a no-op when the id is already there.</summary>
    Task RecordCastleSettlementAsync(CastleSettlement settlement);
    /// <summary>The settlements that still need work; parked ones are left out. A row whose stored letters cannot be read comes back
    /// with <see cref="CastleSettlementRecord.Unreadable"/> set instead of failing the whole read.</summary>
    Task<List<CastleSettlementRecord>> OpenCastleSettlementsAsync();
    Task<int> CountQuarantinedCastleSettlementsAsync();
    /// <summary>Whether the character's stat exp of the settlement is marked applied (the answer to a claim whose result was lost).</summary>
    Task<bool> IsCastleStatExpAppliedAsync(Guid settlementId, uint charId);
    /// <summary>Adds the settlement's stat exp to the stored character and marks it applied, in one transaction (the same for a
    /// character in the game: its memory follows, see the Map). False when it was already applied.</summary>
    Task<bool> ClaimCastleStatExpAsync(Guid settlementId, uint charId);
    /// <summary>Commits the World's echo; true only for the call that set it (false: already echoed).</summary>
    Task<bool> AckCastleSettlementAsync(Guid settlementId);
    /// <summary>Parks a settlement that can never succeed (replay skips it until an operator clears <c>QuarantinedAt</c>).</summary>
    Task QuarantineCastleSettlementAsync(Guid settlementId, string error);
}

/// <summary>The stat exp rule of C++ <c>CTPlayer::IncreaseStatExp</c> (TPlayer.cpp:7808), shared by the Map's in-memory and SQL paths:
/// past the level's need (level x 1200) the stat level and point go up and the exp starts over. A level or point already at 255 stays
/// (the C++ byte wraps to 0, a defect not kept).</summary>
public static class StatExpRule
{
    public static (byte Level, byte Point, uint Exp) Add(byte level, byte point, uint exp, uint inc)
        => level < byte.MaxValue && exp + inc > level * 1200u ? ((byte)(level + 1), (byte)Math.Min(point + 1, byte.MaxValue), 0u) : (level, point, exp + inc);
}

/// <summary>What parks a settlement. Only a cause that repeats on every try does (bad data, a constraint, a THROW of ours); a lost or
/// busy connection, a deadlock, a timeout, an exhausted pool or a blocked save lane all stay open for the next try.</summary>
public static class CastleSettlementErrors
{
    // SQL: 515 null insert, 547 constraint, 2601/2627 duplicate key, 2628/8152 truncation, 245/248/8114 conversion; user THROWs (>= 50000)
    // except 51072, the settlement's own applock timeout.
    public static bool IsPermanent(Exception ex)
        => ex is InvalidDataException or JsonException or SqlException { Number: 515 or 547 or 2601 or 2627 or 2628 or 8152 or 245 or 248 or 8114 }
            or SqlException { Number: >= 50000 and not 51072 }
        || (ex.InnerException is { } inner && IsPermanent(inner));
}

public sealed partial class GameDatabase : ICastleSettlementStore
{
    public async Task VerifyCastleSettlementSchemaAsync()
    {
        await using var c = await OpenAsync(default);
        await using var cmd = new SqlCommand(@"SELECT TOP(0) SettlementId,Castle,Type,Guild,LoseGuild,Payload,Ret,Country,AppliedAt,WorldAckedAt,QuarantinedAt,LastError FROM dbo.TCastleSettlement;
SELECT TOP(0) SettlementId,CharId,Inc,AppliedAt FROM dbo.TCastleSettlementStatExp;
SELECT TOP(0) Castle,WarId,EndUnix,Payload FROM dbo.TCastleWar;
SELECT TOP(0) WarId,Territory,Ret,Country,Guild,SettledAt FROM dbo.TTerritoryWarSettled", c);
        await cmd.ExecuteNonQueryAsync(); // migrations 072, 075 and 076 are required: no silent fallback to the unjournaled save
    }

    public async Task<CastleSettlementOutcome> SettleCastleAsync(CastleSettlement s)
    {
        await using var c = await OpenAsync(default);
        // Step 1 (own transaction): the record exists before any side effect, so a crash after this is replayed from it.
        await using (var tx = (SqlTransaction)await c.BeginTransactionAsync())
        {
            await RecordCastleSettlementAsync(c, tx, s);
            await tx.CommitAsync();
        }
        // Step 2: the occupation, the letters and the completion mark commit together or not at all.
        await using var apply = (SqlTransaction)await c.BeginTransactionAsync();
        var outcome = await ApplyCastleSettlementAsync(c, apply, s);
        await apply.CommitAsync();
        return outcome;
    }

    /// <summary>Journals the settlement and its stat exp winners; a no-op when the id is already there.</summary>
    public static async Task RecordCastleSettlementAsync(SqlConnection c, SqlTransaction tx, CastleSettlement s)
    {
        await using var insert = new SqlCommand(@"IF NOT EXISTS(SELECT 1 FROM dbo.TCastleSettlement WITH(UPDLOCK,HOLDLOCK) WHERE SettlementId=@id)
BEGIN
    INSERT dbo.TCastleSettlement(SettlementId,Castle,Type,Guild,LoseGuild,Payload) VALUES(@id,@castle,@type,@guild,@lose,@payload);
END", c, tx);
        insert.Parameters.AddRange([SqlProc.In("@id", SqlDbType.UniqueIdentifier, s.Id), SqlProc.In("@castle", SqlDbType.SmallInt, unchecked((short)s.Castle)),
            SqlProc.In("@type", SqlDbType.TinyInt, s.Type), SqlProc.In("@guild", SqlDbType.Int, unchecked((int)s.Guild)),
            SqlProc.In("@lose", SqlDbType.Int, unchecked((int)s.LoseGuild)), SqlProc.In("@payload", SqlDbType.NVarChar, JsonSerializer.Serialize(s.Letters), -1)]);
        int inserted = await insert.ExecuteNonQueryAsync();
        // The war is over: a restart must not resume it (migration 075). After the journal row exists, in the same transaction.
        await using (var over = new SqlCommand("DELETE dbo.TCastleWar WHERE WarId=@id", c, tx))
        {
            over.Parameters.Add(SqlProc.In("@id", SqlDbType.UniqueIdentifier, s.Id));
            await over.ExecuteNonQueryAsync();
        }
        if (inserted <= 0) return;
        foreach (var id in s.StatExpChars.Distinct())
        {
            await using var stat = new SqlCommand("INSERT dbo.TCastleSettlementStatExp(SettlementId,CharId,Inc) VALUES(@id,@char,@inc)", c, tx);
            stat.Parameters.AddRange([SqlProc.In("@id", SqlDbType.UniqueIdentifier, s.Id),
                SqlProc.In("@char", SqlDbType.Int, unchecked((int)id)), SqlProc.In("@inc", SqlDbType.Int, s.StatExp)]);
            await stat.ExecuteNonQueryAsync();
        }
    }

    /// <summary>The occupation proc, the letters and the completion mark inside the caller's transaction; the stored outcome
    /// (no posts) when the settlement was applied before.</summary>
    public static async Task<CastleSettlementOutcome> ApplyCastleSettlementAsync(SqlConnection c, SqlTransaction apply, CastleSettlement s)
    {
        // The lock also serializes native DB item-ID allocation between the .NET mail writers.
        await using (var claim = new SqlCommand(@"DECLARE @r int;
EXEC @r=sys.sp_getapplock @Resource='4Dev.OperatorPost',@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=15000;
IF @r<0 THROW 51072,'Castle settlement lock unavailable',1;", c, apply)) await claim.ExecuteNonQueryAsync();
        string payload;
        await using (var row = new SqlCommand("SELECT Ret,Country,AppliedAt,Payload FROM dbo.TCastleSettlement WITH(UPDLOCK,HOLDLOCK) WHERE SettlementId=@id", c, apply))
        {
            row.Parameters.Add(SqlProc.In("@id", SqlDbType.UniqueIdentifier, s.Id));
            await using var r = await row.ExecuteReaderAsync();
            if (!await r.ReadAsync()) throw new InvalidDataException("Castle settlement record vanished.");
            if (!r.IsDBNull(2)) return new(r.GetIntSafe(0), r.GetByteSafe(1), []);
            payload = r.GetString(3);
        }
        var letters = JsonSerializer.Deserialize<List<OperatorPostIntent>>(payload) ?? [];
        var ret = SqlProc.Ret(); var country = SqlProc.Out("@c0", SqlDbType.TinyInt);
        await SqlProc.ExecAsync(c, "TSaveCastleOccupy", ret, [country, SqlProc.In("@c1", SqlDbType.Int, unchecked((int)s.Guild)),
            SqlProc.In("@c2", SqlDbType.SmallInt, unchecked((short)s.Castle)), SqlProc.In("@c3", SqlDbType.TinyInt, s.Type)], default, apply);
        int result = ret.AsInt();
        byte owner = country.Value is DBNull or null ? (byte)3 : Convert.ToByte(country.Value);
        var posts = new List<OperatorPostResult>();
        if (result == 0)
            foreach (var intent in letters)
            {
                intent.Validate();
                string? receiver;
                await using (var find = new SqlCommand("SELECT szName FROM dbo.TCHARTABLE WITH(HOLDLOCK) WHERE dwCharID=@char", c, apply))
                {
                    find.Parameters.Add(SqlProc.In("@char", SqlDbType.Int, unchecked((int)intent.CharId)));
                    receiver = await find.ExecuteScalarAsync() as string;
                }
                if (receiver is null) continue; // a deleted winner gets no letter (as in OperatorPost)
                uint postId;
                try
                {
                    postId = await InsertPostAsync(c, apply, new(0, intent.CharId, receiver, "Operator", intent.Title, intent.Message, intent.Type,
                        intent.Gold, intent.Silver, intent.Cooper, intent.Time), intent.Items, mintItemIds: true);
                }
                catch (IOException ex) { throw new InvalidDataException("A castle reward letter was rejected: " + ex.Message, ex); }   // the same letter fails again
                posts.Add(new(0, postId, intent.CharId, receiver, true));
            }
        // A refused settlement (no winning guild) changed nothing: it owes nobody a stat exp and has nothing to tell the World.
        await using (var done = new SqlCommand(@"UPDATE dbo.TCastleSettlement SET Ret=@ret,Country=@country,AppliedAt=SYSUTCDATETIME(),
    WorldAckedAt=CASE WHEN @ret=0 THEN NULL ELSE SYSUTCDATETIME() END WHERE SettlementId=@id;
IF @ret<>0 UPDATE dbo.TCastleSettlementStatExp SET AppliedAt=SYSUTCDATETIME() WHERE SettlementId=@id", c, apply))
        {
            done.Parameters.AddRange([SqlProc.In("@id", SqlDbType.UniqueIdentifier, s.Id), SqlProc.In("@ret", SqlDbType.Int, result),
                SqlProc.In("@country", SqlDbType.TinyInt, owner)]);
            await done.ExecuteNonQueryAsync();
        }
        return new(result, owner, posts);
    }

    public async Task RecordCastleSettlementAsync(CastleSettlement s)
    {
        await using var c = await OpenAsync(default);
        await using var tx = (SqlTransaction)await c.BeginTransactionAsync();
        await RecordCastleSettlementAsync(c, tx, s);
        await tx.CommitAsync();
    }

    public async Task<int> CountQuarantinedCastleSettlementsAsync()
    {
        await using var c = await OpenAsync(default);
        await using var cmd = new SqlCommand("SELECT COUNT(*) FROM dbo.TCastleSettlement WHERE QuarantinedAt IS NOT NULL", c);
        return (int)(await cmd.ExecuteScalarAsync() ?? 0);
    }

    public async Task<bool> IsCastleStatExpAppliedAsync(Guid settlementId, uint charId)
    {
        await using var c = await OpenAsync(default);
        await using var cmd = new SqlCommand("SELECT COUNT(*) FROM dbo.TCastleSettlementStatExp WHERE SettlementId=@id AND CharId=@char AND AppliedAt IS NOT NULL", c);
        cmd.Parameters.AddRange([SqlProc.In("@id", SqlDbType.UniqueIdentifier, settlementId), SqlProc.In("@char", SqlDbType.Int, unchecked((int)charId))]);
        return (int)(await cmd.ExecuteScalarAsync() ?? 0) > 0;
    }

    public async Task<List<CastleSettlementRecord>> OpenCastleSettlementsAsync()
    {
        await using var c = await OpenAsync(default);
        var list = new List<CastleSettlementRecord>();
        await using (var cmd = new SqlCommand(@"SELECT s.SettlementId,s.Castle,s.Type,s.Guild,s.LoseGuild,s.Payload,s.AppliedAt,s.Ret,s.Country,s.WorldAckedAt
FROM dbo.TCastleSettlement s WHERE s.QuarantinedAt IS NULL AND (s.AppliedAt IS NULL OR s.WorldAckedAt IS NULL
   OR EXISTS(SELECT 1 FROM dbo.TCastleSettlementStatExp e WHERE e.SettlementId=s.SettlementId AND e.AppliedAt IS NULL)) ORDER BY s.CreatedAt", c))
        {
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
            {
                List<OperatorPostIntent> letters;
                try { letters = JsonSerializer.Deserialize<List<OperatorPostIntent>>(r.GetString(5)) ?? []; }
                catch (JsonException ex)
                {
                    list.Add(new(new(r.GetGuid(0), r.GetUShortSafe(1), r.GetByteSafe(2), r.GetUIntSafe(3), r.GetUIntSafe(4), [], [], 0), false, 0, 0, false, [],
                        "Stored letters do not deserialize: " + ex.Message));
                    continue;
                }
                list.Add(new(new(r.GetGuid(0), r.GetUShortSafe(1), r.GetByteSafe(2), r.GetUIntSafe(3), r.GetUIntSafe(4), letters, [], 0),
                    !r.IsDBNull(6), r.GetIntSafe(7), r.GetByteSafe(8), !r.IsDBNull(9), []));
            }
        }
        for (int i = 0; i < list.Count; i++)
        {
            var rec = list[i];
            await using var stat = new SqlCommand("SELECT CharId,Inc,AppliedAt FROM dbo.TCastleSettlementStatExp WHERE SettlementId=@id ORDER BY CharId", c);
            stat.Parameters.Add(SqlProc.In("@id", SqlDbType.UniqueIdentifier, rec.Settlement.Id));
            await using var r = await stat.ExecuteReaderAsync();
            int inc = 0;
            while (await r.ReadAsync())
            {
                rec.Settlement.StatExpChars.Add(r.GetUIntSafe(0)); inc = r.GetIntSafe(1);
                if (r.IsDBNull(2)) rec.StatExpPending.Add(r.GetUIntSafe(0));
            }
            list[i] = rec with { Settlement = rec.Settlement with { StatExp = inc } };
        }
        return list;
    }

    public async Task<bool> ClaimCastleStatExpAsync(Guid settlementId, uint charId)
    {
        await using var c = await OpenAsync(default);
        await using var tx = (SqlTransaction)await c.BeginTransactionAsync();
        bool claimed = await ClaimCastleStatExpAsync(c, tx, settlementId, charId);
        await tx.CommitAsync();
        return claimed;
    }

    public static async Task<bool> ClaimCastleStatExpAsync(SqlConnection c, SqlTransaction tx, Guid settlementId, uint charId)
    {
        int inc;
        await using (var owed = new SqlCommand("SELECT Inc FROM dbo.TCastleSettlementStatExp WITH(UPDLOCK,HOLDLOCK) WHERE SettlementId=@id AND CharId=@char AND AppliedAt IS NULL", c, tx))
        {
            owed.Parameters.AddRange([SqlProc.In("@id", SqlDbType.UniqueIdentifier, settlementId), SqlProc.In("@char", SqlDbType.Int, unchecked((int)charId))]);
            if (await owed.ExecuteScalarAsync() is not int found) return false;
            inc = found;
        }
        (byte Level, byte Point, uint Exp)? now = null;
        await using (var read = new SqlCommand("SELECT bStatLevel,bStatPoint,dwStatExp FROM dbo.TCHARTABLE WITH(UPDLOCK) WHERE dwCharID=@char AND bDelete=0", c, tx))
        {
            read.Parameters.Add(SqlProc.In("@char", SqlDbType.Int, unchecked((int)charId)));
            await using var r = await read.ExecuteReaderAsync();
            if (await r.ReadAsync()) now = (r.GetByteSafe(0), r.GetByteSafe(1), r.GetUIntSafe(2));
        }
        if (now is { } cur)
        {
            var (level, point, exp) = StatExpRule.Add(cur.Level, cur.Point, cur.Exp, (uint)inc);
            await using var write = new SqlCommand("UPDATE dbo.TCHARTABLE SET bStatLevel=@level,bStatPoint=@point,dwStatExp=@exp WHERE dwCharID=@char", c, tx);
            write.Parameters.AddRange([SqlProc.In("@level", SqlDbType.TinyInt, level), SqlProc.In("@point", SqlDbType.TinyInt, point),
                SqlProc.In("@exp", SqlDbType.Int, unchecked((int)exp)), SqlProc.In("@char", SqlDbType.Int, unchecked((int)charId))]);
            await write.ExecuteNonQueryAsync();
        }
        await using var mark = new SqlCommand("UPDATE dbo.TCastleSettlementStatExp SET AppliedAt=SYSUTCDATETIME() WHERE SettlementId=@id AND CharId=@char", c, tx);
        mark.Parameters.AddRange([SqlProc.In("@id", SqlDbType.UniqueIdentifier, settlementId), SqlProc.In("@char", SqlDbType.Int, unchecked((int)charId))]);
        await mark.ExecuteNonQueryAsync();
        return true;
    }

    public async Task<bool> AckCastleSettlementAsync(Guid settlementId)
    {
        await using var c = await OpenAsync(default);
        await using var cmd = new SqlCommand("UPDATE dbo.TCastleSettlement SET WorldAckedAt=SYSUTCDATETIME() WHERE SettlementId=@id AND WorldAckedAt IS NULL", c);
        cmd.Parameters.Add(SqlProc.In("@id", SqlDbType.UniqueIdentifier, settlementId));
        return await cmd.ExecuteNonQueryAsync() > 0;
    }

    public async Task QuarantineCastleSettlementAsync(Guid settlementId, string error)
    {
        await using var c = await OpenAsync(default);
        await QuarantineAsync(c, settlementId, error);
    }

    private static async Task QuarantineAsync(SqlConnection c, Guid settlementId, string error)
    {
        await using var cmd = new SqlCommand("UPDATE dbo.TCastleSettlement SET QuarantinedAt=SYSUTCDATETIME(),LastError=@error WHERE SettlementId=@id AND QuarantinedAt IS NULL", c);
        cmd.Parameters.AddRange([SqlProc.In("@id", SqlDbType.UniqueIdentifier, settlementId), SqlProc.In("@error", SqlDbType.NVarChar, error, -1)]);
        await cmd.ExecuteNonQueryAsync();
    }
}
