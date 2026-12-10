using TMap.Data;

namespace TMap.Server.Tests;

/// <summary>An in-memory territory store with a castle settlement journal that behaves like migration 072's tables: a settlement id is
/// applied once, stat exp is claimed once per character, and the journal outlives the Map service that wrote it.</summary>
internal sealed class HeldTerritoryStore(int result) : ITerritoryOccupationStore
{
    public sealed class JournalRow
    {
        public required CastleSettlement Settlement;
        public bool Applied, Acked, Quarantined;
        public string? Unreadable;
        public int Ret;
        public byte Country;
        public HashSet<uint> StatExpPending = new();
    }

    public readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public readonly Dictionary<Guid, JournalRow> Journal = new();
    public readonly List<uint> Claims = new();
    /// <summary>The stat exp each character's stored row received (the claim adds it in the same transaction as its mark).</summary>
    public readonly Dictionary<uint, int> SqlStatExp = new();
    /// <summary>Throws from <c>SettleCastleAsync</c> (after the journal row exists) while it returns an exception.</summary>
    public Func<CastleSettlement, Exception?>? SettleFault;
    /// <summary>Throws from <c>RecordCastleSettlementAsync</c> (before anything is journaled) while it returns an exception.</summary>
    public Func<Exception?>? RecordFault;
    /// <summary>Throws from <c>AckCastleSettlementAsync</c>; <c>true</c> in the first element commits the ack before throwing (the answer was lost).</summary>
    public Func<(bool Commit, Exception Fault)?>? AckFault;
    /// <summary>Throws after the claim committed (the answer was lost) while it returns true.</summary>
    public Func<bool>? ClaimLosesItsAnswer;
    /// <summary>Called inside a claim after SQL took the exp and before the Map hears of it.</summary>
    public Action<uint>? OnClaim;
    public byte Country = 1;
    public uint Guild = 17;
    public int Calls, Applies;
    public ushort Territory;
    public byte Type;

    private async Task<int> Save(ushort id, byte type)
    {
        Calls++; Territory = id; Type = type; Entered.TrySetResult();
        await Release.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (result < 0) throw new IOException("Injected SQL failure");
        if (FailNextSaves > 0) { FailNextSaves--; throw new IOException("Injected transient SQL failure"); }
        return result;
    }
    /// <summary>The next saves throw (a lost connection) and then work again.</summary>
    public int FailNextSaves;
    /// <summary>The next territory result commits and then throws (its answer was lost).</summary>
    public bool LoseNextAnswer;
    /// <summary>Migration 076's table, with the occupation proc's transaction: a failing save (a negative result) settles nothing; a successful
    /// one records the war id and takes the war's snapshot with it.</summary>
    public readonly HashSet<Guid> Settled = new();
    /// <summary>When each territory's latest war was settled (the real clock unless <see cref="SettledClock"/> says otherwise).</summary>
    public readonly Dictionary<ushort, long> SettledAt = new();
    public Func<long>? SettledClock;
    public Task<Dictionary<ushort, long>> LoadLastSettledTerritoryWarsAsync() => Task.FromResult(new Dictionary<ushort, long>(SettledAt));
    public readonly List<(ushort Territory, byte Type, uint Guild, uint Char, byte Country)> TerritoryResults = new();
    private async Task<int> SaveWar(ushort id, byte type, Guid warId, uint guild = 0, uint ch = 0, byte country = 0)
    {
        if (warId != Guid.Empty && Settled.Contains(warId)) return GameDatabase.TerritoryWarAlreadySettled;   // the transaction's own check
        int result = await Save(id, type);
        TerritoryResults.Add((id, type, guild, ch, country));
        if (warId != Guid.Empty)
        {
            Settled.Add(warId);
            SettledAt[id] = SettledClock?.Invoke() ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            foreach (var w in Wars.Values.Where(w => w.WarId == warId).ToList()) Wars.Remove(w.Castle);
            if (LoseNextAnswer) { LoseNextAnswer = false; throw new IOException("The connection dropped after the commit."); }
        }
        return result;
    }
    public Task<int> SaveMissionOccupyAsync(ushort id, byte type, uint ch, byte country, Guid warId = default, CancellationToken ct = default) => SaveWar(id, type, warId, 0, ch, country);
    public Task<int> SaveSkyGardenOccupyAsync(byte country, ushort id, byte type, Guid warId = default, CancellationToken ct = default) => SaveWar(id, type, warId, 0, 0, country);
    public async Task<(int Ret, byte Country, uint Guild)> SaveLocalOccupyAsync(ushort id, byte type, uint guild, uint ch, Guid warId = default, CancellationToken ct = default)
    {
        bool settled = warId != Guid.Empty && Settled.Contains(warId);
        int ret = await SaveWar(id, type, warId, guild, ch);
        return settled ? (ret, (byte)0, 0u) : (ret, Country, Guild);
    }

    public Task VerifyCastleSettlementSchemaAsync() => Task.CompletedTask;

    /// <summary>Migration 075's table: one snapshot per castle; the upsert is a no-op for a war that has a settlement and journaling the
    /// settlement deletes the war's row (the same transaction in SQL).</summary>
    public readonly Dictionary<ushort, CastleWarRow> Wars = new();
    public int WarWrites;
    public bool FailWarWrites;
    public Task SaveCastleWarAsync(CastleWarRow war)
    {
        WarWrites++;
        if (FailWarWrites) throw new IOException("Injected snapshot failure");
        if (!Journal.ContainsKey(war.WarId) && !Settled.Contains(war.WarId)) Wars[war.Castle] = war;
        return Task.CompletedTask;
    }
    public Task<List<CastleWarRow>> LoadCastleWarsAsync() => Task.FromResult(Wars.Values.OrderBy(w => w.Castle).ToList());

    public Task RecordCastleSettlementAsync(CastleSettlement s)
    {
        if (RecordFault?.Invoke() is { } fault) throw fault;
        foreach (var w in Wars.Values.Where(w => w.WarId == s.Id).ToList()) Wars.Remove(w.Castle);
        Journal.TryAdd(s.Id, new() { Settlement = s, StatExpPending = s.StatExpChars.ToHashSet() });
        return Task.CompletedTask;
    }

    public Task<int> CountQuarantinedCastleSettlementsAsync() => Task.FromResult(Journal.Values.Count(r => r.Quarantined));

    public Task<bool> IsCastleStatExpAppliedAsync(Guid settlementId, uint charId) => Task.FromResult(!Journal[settlementId].StatExpPending.Contains(charId));

    public async Task<CastleSettlementOutcome> SettleCastleAsync(CastleSettlement s)
    {
        if (!Journal.TryGetValue(s.Id, out var row))
            Journal[s.Id] = row = new() { Settlement = s, StatExpPending = s.StatExpChars.ToHashSet() };   // recorded before any side effect
        foreach (var w in Wars.Values.Where(w => w.WarId == s.Id).ToList()) Wars.Remove(w.Castle);
        if (row.Applied) return new(row.Ret, row.Country, []);
        if (SettleFault?.Invoke(s) is { } fault) throw fault;
        int ret = await Save(s.Castle, s.Type);
        (row.Applied, row.Ret, row.Country) = (true, ret, Country);
        Applies++;
        if (ret != 0) { row.Acked = true; row.StatExpPending.Clear(); return new(ret, Country, []); }
        return new(0, Country, s.Letters.Select((l, i) => new OperatorPostResult(0, (uint)(100 + i), l.CharId, l.Receiver, true)).ToList());
    }

    public Task<List<CastleSettlementRecord>> OpenCastleSettlementsAsync() => Task.FromResult(Journal.Values
        .Where(r => !r.Quarantined && (!r.Applied || !r.Acked || r.StatExpPending.Count != 0))
        .Select(r => new CastleSettlementRecord(r.Settlement, r.Applied, r.Ret, r.Country, r.Acked, r.StatExpPending.Order().ToList(), r.Unreadable)).ToList());

    public Task<bool> ClaimCastleStatExpAsync(Guid settlementId, uint charId)
    {
        var row = Journal[settlementId];
        bool claimed = row.StatExpPending.Remove(charId);
        if (claimed)
        {
            Claims.Add(charId); SqlStatExp[charId] = SqlStatExp.GetValueOrDefault(charId) + row.Settlement.StatExp;
            OnClaim?.Invoke(charId);
            if (ClaimLosesItsAnswer?.Invoke() == true) throw new IOException("The connection dropped after the commit.");
        }
        return Task.FromResult(claimed);
    }

    public Task<bool> AckCastleSettlementAsync(Guid settlementId)
    {
        bool first = !Journal[settlementId].Acked;
        if (AckFault?.Invoke() is var (commit, fault))
        {
            if (commit) Journal[settlementId].Acked = true;
            throw fault;
        }
        Journal[settlementId].Acked = true;
        return Task.FromResult(first);
    }

    public Task QuarantineCastleSettlementAsync(Guid settlementId, string error) { Journal[settlementId].Quarantined = true; return Task.CompletedTask; }
}
