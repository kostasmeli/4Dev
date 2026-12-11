using System.Text.Json;
using Microsoft.Extensions.Logging;
using TMap.Data;

namespace TMap.Server.Map;

/// <summary>
/// A castle war that a Map restart interrupted resumes (issue #74, migration 075). While a war runs the Map snapshots it into
/// <c>TCastleWar</c> (at its start, every <see cref="CastleWarSnapshotTicks"/> ticks, at a graceful shutdown, and with its end choices at
/// its end); at start <see cref="RestoreCastleWarsAsync"/> rebuilds it with the same score, sides, records and time left, under the same
/// war id, which is also the id of its settlement, so the unchanged settlement path ends it and deletes the snapshot in step 1. A war
/// saved as already over (a crash between its end and its settlement's step 1) is settled at once from the saved end type, winner and
/// recipients.
/// Deliberately not restored: the god balls (they start on their spots, the towers empty: a mounted ball would drain power while the
/// players log back in), bought tower guards, and who was inside the castle.
/// </summary>
public sealed partial class MapService
{
    private const int CastleWarSnapshotTicks = 5;

    /// <summary>The newest snapshot write of each castle (the lane is FIFO: when it is done, every earlier one is).</summary>
    private readonly Dictionary<ushort, Task> _castleWarWrites = new();

    /// <summary>The next war date of each resumed war at its restore, to tell whether the world has moved it since.</summary>
    private readonly Dictionary<Guid, long> _resumedNextDefend = new();

    /// <summary>What the war's end chose (the winner and the recipients are taken from the castle at that moment).</summary>
    private sealed record CastleWarEnd(byte Type, uint Win, List<CastleRewardee> Rewardees, List<uint> StatExpChars);

    /// <summary>A castle war's state as stored in <c>TCastleWar.Payload</c>.</summary>
    private sealed record CastleWarState(uint DefGuild, uint AtkGuild, string DefName, string AtkName, byte DefCountry, ushort DPoint, ushort CPoint,
        uint DefPower, uint AtkPower, ushort DefKill, ushort AtkKill, List<uint> OpenedGates, List<RecordState> Records, CastleWarEnd? End);

    private sealed record RecordState(uint Guild, uint Char, ushort Kills, ushort Deaths, uint[] Gain);

    /// <summary>Waits for every castle war snapshot written so far (tests and shutdown).</summary>
    public Task CastleWarWritesAsync() => Task.WhenAll(_castleWarWrites.Values);

    /// <summary>Graceful shutdown: every running war is saved as it stands, and the writes are awaited.</summary>
    public Task FlushCastleWarsAsync()
    {
        foreach (var c in _castles) SaveCastleWar(c);
        foreach (var t in WarTerritories) SaveTerritoryWar(t);                         // forts, missions, sky garden (MapService.TerritoryResume.cs)
        return CastleWarWritesAsync();
    }

    /// <summary>The timer's share: each running war is saved every few seconds, unless its last write is still on the lane.</summary>
    private void SnapshotCastleWars()
    {
        ExpireTerritoryWars();
        if (_tickSeconds % CastleWarSnapshotTicks != 0) return;
        foreach (var c in _castles)
            if (!_castleWarWrites.TryGetValue(c.Id, out var last) || last.IsCompleted) SaveCastleWar(c);
        SnapshotTerritoryWars();
    }

    /// <summary>Queues the war's snapshot, built now on the actor. A failed write is logged by the lane and never reaches the actor; the
    /// next snapshot replaces it. With <paramref name="end"/> the war ends now: it is saved as already over, with that end's choices.</summary>
    private void SaveCastleWar(Territory c, CastleWarEnd? end = null)
    {
        if (TerritoryOccupationStore is not { } db || c.War is not { EndMs: not 0 } war) return;
        long endUnix = end is null ? UnixNow() + Math.Max(0, war.EndMs - NowMs) / 1000 : UnixNow();
        var z = c.Zone;
        var state = new CastleWarState(c.DefGuildId, c.AtkGuildId, c.DefName, c.AtkName, c.DefCountry, c.DPoint, c.CPoint,
            war.DefPower, war.AtkPower, war.DefKillPoint, war.AtkKillPoint,
            OpenedZoneGates(z),
            c.Records.SelectMany(g => g.Value.Select(r => new RecordState(g.Key, r.Key, r.Value.Kills, r.Value.Deaths, r.Value.Gain))).ToList(), end);
        var row = new CastleWarRow(c.Id, war.Id, endUnix, JsonSerializer.Serialize(state));
        _castleWarWrites[c.Id] = EnqueueDbWrite(() => db.SaveCastleWarAsync(row));
    }

    /// <summary>A guild was extinct (the world told one of its members to leave it, reason disorganization: the only sender is the
    /// extinction): in a running war its side is dropped, so the guild-0 rule of <see cref="EndCastleWar"/> decides, as the C++ does when
    /// the world's recompute no longer finds the guild. The live <c>TSaveCastleOccupy</c> would give the castle to any id it is given.</summary>
    private void DropGoneWarSide(uint guild)
    {
        if (guild == 0) return;
        foreach (var c in _castles.Where(c => c.War is { EndMs: not 0 } && (c.DefGuildId == guild || c.AtkGuildId == guild)))
        {
            if (c.DefGuildId == guild) (c.DefGuildId, c.DefName) = (0, "");
            if (c.AtkGuildId == guild) (c.AtkGuildId, c.AtkName) = (0, "");
            _log.LogWarning("Guild {Guild} is gone; castle {Castle} drops its side of the running war.", guild, c.Id);
            SaveCastleWar(c);                                                       // a crash resumes the war as it is now
        }
    }

    /// <summary>Start-up, after the territories and switches exist and before the world link or any client: every stored war is
    /// rebuilt as running, with the time left until its saved end (none left: it ends on the first power check, with its saved score).</summary>
    public async Task RestoreCastleWarsAsync()
    {
        if (TerritoryOccupationStore is not { } db) return;
        _settledBeforeStart = await db.LoadLastSettledTerritoryWarsAsync();    // a restart inside a war window that had its result (MapService.TerritoryResume.cs)
        foreach (var row in await db.LoadCastleWarsAsync())
        {
            if (!OwnsTerritory(row.Castle)) continue;                              // the server holding the default channel resumes it alone
            try
            {
                if (_territories.TryGetValue(row.Castle, out var t) && t.Valid && t.Type != LocalType.Castle) RestoreTerritoryWar(t, row);   // MapService.TerritoryResume.cs
                else RestoreCastleWar(row);
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException)
            {
                _log.LogError(ex, "War snapshot of territory {Castle} (war {War}) cannot be restored; the war is not resumed. Its row in TCastleWar stays for an operator.", row.Castle, row.WarId);
            }
        }
    }

    /// <summary>Everything is checked before the castle is touched: an unusable snapshot changes nothing.</summary>
    private static CastleWarState ReadCastleWarState(string payload)
    {
        var s = JsonSerializer.Deserialize<CastleWarState>(payload) ?? throw new InvalidDataException("Empty snapshot.");
        if (s.DefName is null || s.AtkName is null || s.OpenedGates is null || s.Records is null
            || s.Records.Any(r => r is not { Gain: not null }) || s.End is { Rewardees: null } or { StatExpChars: null }
            || s.End?.Rewardees.Any(r => r.Name is null) == true || (s.End is { } e && e.Win != s.DefGuild && e.Win != s.AtkGuild))
            throw new InvalidDataException("The snapshot is incomplete.");
        return s;
    }

    private void RestoreCastleWar(CastleWarRow row)
    {
        if (_castles.FirstOrDefault(x => x.Valid && x.Id == row.Castle) is not { } c)
            throw new InvalidDataException("The castle is not a valid castle of this Map.");
        var state = ReadCastleWarState(row.Payload);
        (c.DefGuildId, c.AtkGuildId, c.DefName, c.AtkName, c.DefCountry, c.DPoint, c.CPoint) =
            (state.DefGuild, state.AtkGuild, state.DefName, state.AtkName, state.DefCountry, state.DPoint, state.CPoint);
        // The week: the world's connect (after this) moves NextDefend onto next week's war when the clock is past the war's start; the echo
        // of this war's result then must not add another one (see HandleCastleEchoAsync).
        _resumedNextDefend[row.WarId] = c.NextDefend;
        _castlePhase = BsBattle;                                                 // the war was running when saved: the world's Peace alarm brings the end news
        BeginCastleWar(c, NowMs + Math.Max(0, row.EndUnix - UnixNow()) * 1000L, state.OpenedGates, row.WarId);
        var war = c.War!;
        (war.DefPower, war.AtkPower, war.DefKillPoint, war.AtkKillPoint) = (state.DefPower, state.AtkPower, state.DefKill, state.AtkKill);
        RestoreRecords(c, state.Records);
        c.Status = BsBattle;
        if (state.End is { } end) FinishCastleWar(c, end.Type, end.Win, end.Rewardees, end.StatExpChars);   // already over: settled from its saved choices
        else if (c.DefGuildId == 0 || c.AtkGuildId == 0) EndCastleWar(c, WinNowar);                         // a side was gone: the guild-0 rule, under this id
        else QueueGodBallCmd(0, GbStartWar, c.Id, 0, "");
        _log.LogInformation("Resumed the war of castle {Castle} (war {War}{Over}): power {Def}/{Atk}, {Left} s left.", c.Id, row.WarId, state.End is null ? "" : ", over",
            war.DefPower, war.AtkPower, Math.Max(0, row.EndUnix - UnixNow()));
    }
}
