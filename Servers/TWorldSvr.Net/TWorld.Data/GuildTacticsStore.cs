namespace TWorld.Data;

/// <summary>Everything one mercenary hire writes: the guild's treasury and PvP points after paying, the contract, and
/// whether the mercenary's own castle-war sign-up is dropped with it.</summary>
public sealed record GuildTacticsHire(
    uint GuildId, uint Exp, uint Gold, uint Silver, uint Cooper, uint PvpTotal, uint PvpUseable, uint PvpMonth,
    uint CharId, uint Point, long Money, byte Day, long EndTime, bool ClearCastleApplicant);

public interface IGuildTacticsStore
{
    /// <summary>Saves a hire all or nothing: it throws, with nothing written, if any part fails.</summary>
    Task HireTacticsAsync(GuildTacticsHire hire, CancellationToken ct = default);
}

public sealed partial class GuildDatabase : IGuildTacticsStore { }
