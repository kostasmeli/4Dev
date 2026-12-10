using System.Text.Json;
using Microsoft.Extensions.Logging;
using TMap.Data;

namespace TMap.Server.Map;

/// <summary>
/// A castle war that a Map restart interrupted resumes (issue #74, migration 075). While a war runs the Map snapshots it into
/// <c>TCastleWar</c> (at its start, every <see cref="CastleWarSnapshotTicks"/> ticks, and with its final score at its end); at start
/// <see cref="RestoreCastleWarsAsync"/> rebuilds it with the same score, sides, records and time left, under the same war id, which is
/// also the id of its settlement, so the unchanged settlement path ends it and deletes the snapshot in step 1.
/// Deliberately not restored: the god balls (they start on their spots, the towers empty: a mounted ball would drain power while the
/// players log back in), bought tower guards, and who was inside the castle.
/// </summary>
public sealed partial class MapService
{
    private const int CastleWarSnapshotTicks = 5;

    /// <summary>The newest snapshot write of each castle (the lane is FIFO: when it is done, every earlier one is).</summary>
    private readonly Dictionary<ushort, Task> _castleWarWrites = new();

    /// <summary>A castle war's state as stored in <c>TCastleWar.Payload</c>.</summary>
    private sealed record CastleWarState(uint DefGuild, uint AtkGuild, string DefName, string AtkName, byte DefCountry, ushort DPoint, ushort CPoint,
        uint DefPower, uint AtkPower, ushort DefKill, ushort AtkKill, List<uint> OpenedGates, List<RecordState> Records);

    private sealed record RecordState(uint Guild, uint Char, ushort Kills, ushort Deaths, uint[] Gain);

    /// <summary>Waits for every castle war snapshot written so far (tests and shutdown).</summary>
    public Task CastleWarWritesAsync() => Task.WhenAll(_castleWarWrites.Values);

    /// <summary>The timer's share: each running war is saved every few seconds, unless its last write is still on the lane.</summary>
    private void SnapshotCastleWars()
    {
        if (_tickSeconds % CastleWarSnapshotTicks != 0) return;
        foreach (var c in _castles)
            if (c.War is { EndMs: not 0 } && (!_castleWarWrites.TryGetValue(c.Id, out var last) || last.IsCompleted)) SaveCastleWar(c, final: false);
    }

    /// <summary>Queues the war's snapshot, built now on the actor. A failed write is logged by the lane and never reaches the actor; the
    /// next snapshot replaces it. <paramref name="final"/>: the war ends now, so it is saved as already over (resumed, it ends at once).</summary>
    private void SaveCastleWar(Territory c, bool final)
    {
        if (TerritoryOccupationStore is not { } db || c.War is not { EndMs: not 0 } war || c.DefGuildId == 0 || c.AtkGuildId == 0) return;   // no war to resume
        long endUnix = final ? UnixNow() : UnixNow() + Math.Max(0, war.EndMs - NowMs) / 1000;
        var z = c.Zone;
        var state = new CastleWarState(c.DefGuildId, c.AtkGuildId, c.DefName, c.AtkName, c.DefCountry, c.DPoint, c.CPoint,
            war.DefPower, war.AtkPower, war.DefKillPoint, war.AtkKillPoint,
            new[] { z.LSwitchId, z.RSwitchId, z.CSwitchId }.Where(id => id != 0 && _state.FindSwitch(DefaultChannel, z.MapId, id) is { Opened: true }).ToList(),
            c.Records.SelectMany(g => g.Value.Select(r => new RecordState(g.Key, r.Key, r.Value.Kills, r.Value.Deaths, r.Value.Gain))).ToList());
        var row = new CastleWarRow(c.Id, war.Id, endUnix, JsonSerializer.Serialize(state));
        _castleWarWrites[c.Id] = EnqueueDbWrite(() => db.SaveCastleWarAsync(row));
    }

    /// <summary>Start-up, after the territories and switches exist and before the world link or any client: every stored war is
    /// rebuilt as running, with the time left until its saved end (none left: it ends on the first power check, with its saved score).</summary>
    public async Task RestoreCastleWarsAsync()
    {
        if (TerritoryOccupationStore is not { } db) return;
        foreach (var row in await db.LoadCastleWarsAsync())
        {
            try { RestoreCastleWar(row); }
            catch (Exception ex) when (ex is JsonException or InvalidDataException)
            {
                _log.LogError(ex, "Castle war snapshot of castle {Castle} (war {War}) cannot be restored; the war is not resumed. Its row in TCastleWar stays for an operator.", row.Castle, row.WarId);
            }
        }
    }

    private void RestoreCastleWar(CastleWarRow row)
    {
        if (_castles.FirstOrDefault(x => x.Valid && x.Id == row.Castle) is not { } c)
            throw new InvalidDataException("The castle is not a valid castle of this Map.");
        var state = JsonSerializer.Deserialize<CastleWarState>(row.Payload) ?? throw new InvalidDataException("Empty snapshot.");
        (c.DefGuildId, c.AtkGuildId, c.DefName, c.AtkName, c.DefCountry, c.DPoint, c.CPoint) =
            (state.DefGuild, state.AtkGuild, state.DefName, state.AtkName, state.DefCountry, state.DPoint, state.CPoint);
        BeginCastleWar(c, NowMs + Math.Max(0, row.EndUnix - UnixNow()) * 1000L, state.OpenedGates);
        var war = c.War!;
        (war.Id, war.DefPower, war.AtkPower, war.DefKillPoint, war.AtkKillPoint) = (row.WarId, state.DefPower, state.AtkPower, state.DefKill, state.AtkKill);
        foreach (var r in state.Records)
        {
            if (!c.Records.TryGetValue(r.Guild, out var byChar)) c.Records[r.Guild] = byChar = new();
            var rec = byChar[r.Char] = new EntryRecord(r.Char) { Kills = r.Kills, Deaths = r.Deaths };
            Array.Copy(r.Gain, rec.Gain, Math.Min(r.Gain.Length, rec.Gain.Length));
        }
        c.Status = BsBattle;
        _castlePhase = BsBattle;                                                 // the world's next Battle alarm is then a plain alarm
        // The week: the world's connect (after this) already put NextDefend on next week's war, so the echo of this war's result must not
        // add another one, as for a replayed settlement. The previous owner is the current owner.
        _replayedSettlements[row.WarId] = c.Guild;
        _log.LogInformation("Resumed the war of castle {Castle} (war {War}): power {Def}/{Atk}, {Left} s left.", c.Id, row.WarId, war.DefPower, war.AtkPower, Math.Max(0, row.EndUnix - UnixNow()));
    }
}
