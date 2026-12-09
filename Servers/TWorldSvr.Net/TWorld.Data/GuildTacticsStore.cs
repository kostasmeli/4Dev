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

    // What a contract's end and an ad's expiry write (tests hold these to widen the race of issue #79).
    Task SaveGuildPointRewardAsync(uint guildId, uint point, string name, uint total, uint useable, CancellationToken ct = default);
    Task<uint> TacticsDelAsync(uint charId, CancellationToken ct = default);
    Task WantedDelAsync(uint guildId, CancellationToken ct = default);
    Task TacticsWantedDelAsync(uint id, CancellationToken ct = default);
}

public sealed partial class GuildDatabase : IGuildTacticsStore { }
