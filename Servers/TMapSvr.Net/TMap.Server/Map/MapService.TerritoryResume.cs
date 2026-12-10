using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using TMap.Data;

namespace TMap.Server.Map;

/// <summary>
/// A fort, mission or sky garden war that a Map restart interrupted resumes like a castle war (issue #106, on the design of #74 /
/// MapService.CastleResume.cs, migrations 075 and 076): the same <c>TCastleWar</c> row per territory, snapshotted at the war's start,
/// every <see cref="CastleWarSnapshotTicks"/> ticks, at a graceful shutdown and with the end's choices at its end, and rebuilt by
/// <see cref="RestoreCastleWarsAsync"/> under the same war id before the world link or any client. The war id is minted when the world's
/// Battle status arrives and is also the id its result is recorded under: the territory's occupation proc, the war's id in
/// <c>TTerritoryWarSettled</c> and the deletion of the snapshot commit in one transaction (<c>GameDatabase.SettleTerritoryWarAsync</c>), so
/// a crash leaves the war to resume or already settled, never both, and a late snapshot of a settled war is a no-op.
/// <para>What is saved: a fort's gates opened (their keepers stay dead), whether its boss is out with its health and each guild's damage,
/// the war's records and kills; a sky garden's three points and opened gates; a mission has no state besides the war itself. The end
/// (which type, which guild or country, who killed) is saved before the result is queued: a crash in between resumes the war already over
/// and settles it from the saved choices. The war's end time comes from the world's Battle messages (the seconds left); a war whose time
/// ran out during the downtime is settled as a peace on the first tick, and the world's own Peace or Normal does it when that comes first.</para>
/// <para>Not saved, as for a castle: the other monsters of the area (those killed come back), and who stands where. A war's end that the
/// World has not been told of when the Map dies is not repeated: the SQL result is the part that is exactly once (the occupation, the
/// week, the owner), the news and the points that follow the world's echo are lost, as in the C++.</para>
/// </summary>
public sealed partial class MapService
{
    /// <summary>What a territory war's end chose, saved before the result is queued: the result type, a fort's guild and the killer of a
    /// fort's boss or a mission's gatekeeper, the country of a mission or sky garden result.</summary>
    private sealed record TerritoryWarEnd(byte Type, uint Guild, uint Char, byte Country);

    /// <summary>A fort's, mission's or sky garden's war as stored in <c>TCastleWar.Payload</c>.</summary>
    private sealed record TerritoryWarState(bool GateOpened, List<uint> OpenedGates, List<RecordState> Records, Dictionary<uint, int> Kills,
        Dictionary<uint, uint>? BossDamage, uint BossHp, byte LeftOwner, byte MiddleOwner, byte RightOwner, TerritoryWarEnd? End);

    /// <summary>The fort's next war date at its restore, to tell whether the world's connect has moved it since (as for a castle).</summary>
    private readonly Dictionary<ushort, long> _resumedFortNextDefend = new();

    /// <summary>The wars this run rebuilt from a snapshot and that are not over: only these end on their own saved time.</summary>
    private readonly HashSet<Guid> _resumedWars = new();

    /// <summary>What each territory's last successful snapshot said (war id, end, payload), so an unchanged war is not written again every
    /// five seconds. Set on the DB lane after the write, so a failed one is tried again.</summary>
    private readonly ConcurrentDictionary<ushort, string> _warSnapshotsOnSql = new();

    private IEnumerable<Territory> WarTerritories => _occupations.Concat(_missions).Concat(_skyGardens);

    /// <summary>The world's Battle status reached a fort, mission or sky garden whose war was not running: its id is minted, its end set
    /// from the seconds the world gave, and the first snapshot queued.</summary>
    private void BeginTerritoryWar(Territory t, uint second)
    {
        t.WarId = Guid.NewGuid();
        t.WarEndUnix = second == 0 ? 0 : UnixNow() + second;
        SaveTerritoryWar(t);
    }

    /// <summary>The world repeats its Battle status with the seconds left (the end alarms): the war's end follows.</summary>
    private void RefreshWarEnd(Territory t, byte status, uint second)
    {
        if (status == BsBattle && second != 0 && t.WarId != Guid.Empty) t.WarEndUnix = UnixNow() + second;
    }

    /// <summary>The war's result is about to be saved: the end is snapshotted first (the lane is FIFO, so it is on SQL before the result's
    /// transaction), then the war is over for the Map and no snapshot follows. Returns the war id for the result's transaction (empty when no
    /// war runs: a peace the Map never saw the war of). A resumed, already ended war was saved as over, so it is not saved again.</summary>
    private Guid EndTerritoryWar(Territory t, TerritoryWarEnd end, bool alreadySaved)
    {
        var id = t.WarId;
        if (id == Guid.Empty) return id;
        if (!alreadySaved) SaveTerritoryWar(t, end);
        t.WarId = Guid.Empty;
        t.WarEndUnix = 0;
        _resumedWars.Remove(id);
        return id;
    }

    private IEnumerable<Monster> LiveMonsters(ushort spawnId)
        => _spawns.Where(p => p.Def.Spawn.Id == spawnId && p.Channel == DefaultChannel).SelectMany(p => p.Slots).Select(s => s.Live).OfType<Monster>().Where(m => m.Hp > 0);

    /// <summary>The zone's gate switches that are open now (a gatekeeper's death opens its gate).</summary>
    private List<uint> OpenedZoneGates(BattleZone z)
        => new[] { z.LSwitchId, z.RSwitchId, z.CSwitchId }.Where(id => id != 0 && _state.FindSwitch(DefaultChannel, z.MapId, id) is { Opened: true }).Distinct().ToList();

    /// <summary>Queues the war's snapshot, built now on the actor (nothing when it equals the last one written). With
    /// <paramref name="end"/> the war ends now: it is saved as already over, with that end's choices.</summary>
    private void SaveTerritoryWar(Territory t, TerritoryWarEnd? end = null)
    {
        if (TerritoryOccupationStore is not { } db || t.WarId == Guid.Empty) return;
        var boss = t.Type == LocalType.Occupation && t.GateOpened ? LiveMonsters(t.Zone.BossSpawnId).FirstOrDefault() : null;
        var state = new TerritoryWarState(t.GateOpened, OpenedZoneGates(t.Zone),
            t.Records.SelectMany(g => g.Value.Select(r => new RecordState(g.Key, r.Key, r.Value.Kills, r.Value.Deaths, r.Value.Gain))).ToList(),
            new(t.Kills), boss is null ? null : new(boss.GuildDamage), boss?.Hp ?? 0, t.LeftOwner, t.MiddleOwner, t.RightOwner, end);
        var row = new CastleWarRow(t.Id, t.WarId, t.WarEndUnix, JsonSerializer.Serialize(state));
        string key = $"{row.WarId}|{row.EndUnix}|{row.Payload}";
        if (_warSnapshotsOnSql.TryGetValue(t.Id, out var last) && last == key) return;
        _castleWarWrites[t.Id] = EnqueueDbWrite(async () =>
        {
            await db.SaveCastleWarAsync(row);
            _warSnapshotsOnSql[t.Id] = key;
        });
    }

    /// <summary>The timer's share: the fort, mission and sky garden wars saved every few seconds, unless the last write is still on the lane.</summary>
    private void SnapshotTerritoryWars()
    {
        foreach (var t in WarTerritories.Where(t => t.WarId != Guid.Empty))
            if (!_castleWarWrites.TryGetValue(t.Id, out var last) || last.IsCompleted) SaveTerritoryWar(t);
    }

    /// <summary>The timer's share: a resumed war whose saved end has passed is over (the world told the Map nothing while it was down, and a sky
    /// garden's connect says nothing about its status): settled as a peace would.</summary>
    private void ExpireResumedTerritoryWars()
    {
        if (_resumedWars.Count == 0) return;
        foreach (var t in WarTerritories.Where(t => _resumedWars.Contains(t.WarId) && t.WarEndUnix != 0 && UnixNow() >= t.WarEndUnix).ToList())
        {
            _log.LogInformation("The resumed war {War} of territory {Territory} ran out while the Map was down; settled as a peace.", t.WarId, t.Id);
            t.Status = BsPeace;
            switch (t.Type)
            {
                case LocalType.Occupation: FortPhase(t, BsPeace, 0); break;
                case LocalType.Mission: MissionPhase(t, BsPeace, 0); t.Occupied = false; break;
                default: t.CanBattle = false; SkyGardenPhase(t, BsPeace, false, 0); break;
            }
        }
    }

    /// <summary>Everything is checked before the territory is touched: an unusable snapshot changes nothing.</summary>
    private static TerritoryWarState ReadTerritoryWarState(string payload)
    {
        var s = JsonSerializer.Deserialize<TerritoryWarState>(payload) ?? throw new InvalidDataException("Empty snapshot.");
        if (s.OpenedGates is null || s.Records is null || s.Kills is null || s.Records.Any(r => r is not { Gain: not null })
            || new[] { s.LeftOwner, s.MiddleOwner, s.RightOwner }.Any(o => o > CampAttack))
            throw new InvalidDataException("The snapshot is incomplete.");
        return s;
    }

    private void RestoreTerritoryWar(Territory t, CastleWarRow row)
    {
        var state = ReadTerritoryWarState(row.Payload);
        t.WarId = row.WarId;
        t.WarEndUnix = row.EndUnix;
        t.Status = BsBattle;
        (t.LeftOwner, t.MiddleOwner, t.RightOwner) = (state.LeftOwner, state.MiddleOwner, state.RightOwner);
        _resumedWars.Add(row.WarId);
        // The world's connect shows the status and the news follow its alarms; a Battle the Map already is in starts nothing.
        switch (t.Type)
        {
            case LocalType.Occupation: _localPhase = BsBattle; _resumedFortNextDefend[t.Id] = t.NextDefend; break;
            case LocalType.Mission: _missionPhase = BsBattle; break;
            default: _skyPhase = BsBattle; break;
        }
        if (state.End is { } end) ResumeEndedTerritoryWar(t, end);
        else ResumeRunningTerritoryWar(t, state);
        _log.LogInformation("Resumed the war of {Kind} {Territory} (war {War}{Over}), {Left} s left.", t.Type, t.Id, row.WarId, state.End is null ? "" : ", over",
            row.EndUnix == 0 ? "unknown" : Math.Max(0, row.EndUnix - UnixNow()).ToString());
    }

    private void ResumeRunningTerritoryWar(Territory t, TerritoryWarState state)
    {
        switch (t.Type)
        {
            case LocalType.Occupation:
                BeginFortWar(t, state.OpenedGates);
                t.GateOpened = state.GateOpened;
                if (state.GateOpened)
                {
                    AddWarSpawn(t.Zone.BossSpawnId, suspend: true);
                    if (LiveMonsters(t.Zone.BossSpawnId).FirstOrDefault() is { } boss)
                    {
                        foreach (var (guild, damage) in state.BossDamage ?? []) boss.GuildDamage[guild] = damage;
                        if (state.BossHp != 0) boss.Hp = Math.Min(state.BossHp, boss.MaxHp);
                    }
                }
                RestoreRecords(t, state.Records);
                foreach (var (ch, kills) in state.Kills) t.Kills[ch] = kills;
                break;
            case LocalType.Mission:
                BeginMissionWar(t);
                break;
            default:
                t.CanBattle = true;
                BeginSkyGardenWar(t, state.OpenedGates);
                break;
        }
    }

    /// <summary>A war saved as over (a crash between its end and its result's transaction): the war is not rebuilt, only settled, from the
    /// saved choices and as the live end left the territory (a capture of a fort or the war's status after it).</summary>
    private void ResumeEndedTerritoryWar(Territory t, TerritoryWarEnd end)
    {
        bool taken = end.Type == OccupyAccept;
        t.Occupied = taken;
        t.CanBattle = taken || t.Type == LocalType.Mission;
        if (t.Type != LocalType.Occupation || !taken) t.Status = BsPeace;
        switch (t.Type)
        {
            case LocalType.Occupation: LocalOccupy(t, end.Type, end.Guild, end.Char, resumed: true); break;
            case LocalType.Mission: MissionOccupy(t, end.Type, end.Country, end.Char, resumed: true); break;
            default: SkyGardenOccupy(t, end.Type, end.Country, resumed: true); break;
        }
    }

    private void RestoreRecords(Territory t, IEnumerable<RecordState> records)
    {
        foreach (var r in records)
        {
            if (!t.Records.TryGetValue(r.Guild, out var byChar)) t.Records[r.Guild] = byChar = new();
            var rec = byChar[r.Char] = new EntryRecord(r.Char) { Kills = r.Kills, Deaths = r.Deaths };
            Array.Copy(r.Gain, rec.Gain, Math.Min(r.Gain.Length, rec.Gain.Length));
        }
    }
}
