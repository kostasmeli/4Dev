namespace TMap.Data;

public interface ITerritoryOccupationStore : ICastleSettlementStore
{
    // A non-empty warId (issue #106, migration 076) is the id of the territory war this result ends: the same transaction that runs the proc
    // records the id as settled and deletes the war's snapshot (TCastleWar), so a crash resumes the war or has settled it, never both.
    Task<int> SaveMissionOccupyAsync(ushort localId, byte type, uint charId, byte country, Guid warId = default, CancellationToken ct = default);
    Task<int> SaveSkyGardenOccupyAsync(byte country, ushort id, byte type, Guid warId = default, CancellationToken ct = default);
    Task<(int Ret, byte Country, uint Guild)> SaveLocalOccupyAsync(ushort localId, byte type, uint guildId, uint charId, Guid warId = default, CancellationToken ct = default);
}

public sealed partial class GameDatabase : ITerritoryOccupationStore { }
