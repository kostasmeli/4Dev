using TMap.Data;
using TMap.Protocol;
using TMap.Server.Map;
using Xunit;

namespace TMap.Server.Tests;

/// <summary>Fort, mission and sky garden wars resume after a Map restart (issue #106, migrations 075 and 076), the equivalents of the castle
/// set in CastleTests: the war comes back with its state and id, a later alarm starts nothing fresh, the result is saved once under the war
/// id, a war that ran out during the downtime is settled, a crash before or after the result's transaction, a second restart, a graceful
/// shutdown, an unusable snapshot.</summary>
public class TerritoryWarResumeTests
{
    private const ushort Fort = 1, FortMap = 0, Mission = 101, MissionMap = 700, Sky = 200, SkyMap = 2100, MonId = 500, AttrId = 900;
    private const ushort Boss = 25001, GateR = 25002, GateL = 25003, Guard = 25019;
    private const uint SwL = 9, SwR = 10;
    private const ushort MGateD = 30123, MGateC = 30130, MGrunt = 30124;
    private const ushort SGateL = 32391, SGateR = 32392, SGateC = 32393, SMid = 32388, SRight = 32389, SLeft = 32390;
    private const ushort SValDef = 32396, SValAtk = 32397, SDerDef = 32394, SDerAtk = 32395;
    private const uint SSwL = 501, SSwR = 502, SSwC = 500;
    private const byte D = 0, C = 1, N = 3, CampDefend = 1, CampAttack = 2, Battle = 1, Peace = 4, Normal = 0;
    private const uint Guild = 77;
    private const long WarSeconds = 3600;

    private static TemplateStore Store()
    {
        var t = new TemplateStore { Rate1st = 1.0f };
        t.Classes[0] = new StatSeed(1, 1, 1, 1, 1, 1);
        t.Races[0] = new StatSeed(1, 1, 1, 1, 1, 1);
        t.Formulas[5] = new FormulaRow(10, 0f, 0f);
        t.MonsterTemplates[MonId] = new MonsterTemplate(MonId, 5, AttrId);
        t.MonAttrs[TemplateStore.MonAttrKey(AttrId, 5)] = new MonAttrRow(AttrId, 5, 10, 50, 0);
        void Spawn(ushort id, ushort map, ushort local, byte country, byte ev, uint delay = 30_000)
            => t.MonsterSpawns.Add(new MonsterSpawnDef(new MonSpawnRow(id, map, 100, 0, 100, 0, country, 1, 0, 100, 0, delay, ev, LocalId: local),
                new List<MapMonRow> { new(id, MonId, 0, 0, 100) }));
        // the fort
        foreach (var (id, ev) in new[] { (Boss, (byte)1), (GateR, (byte)1), (GateL, (byte)1), (Guard, (byte)0) }) Spawn(id, FortMap, Fort, N, ev, ev == 0 ? 0u : 30_000u);
        t.BattleZones[Fort] = new BattleZone(Fort, "Moswood", FortMap, 0, Boss, GateL, GateR, GateR, SwL, SwR, SwR, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        t.Territories.Add(new TerritoryRow(LocalType.Occupation, Fort, D, 0, "", 0, 0, "", 0));
        foreach (var sw in new[] { SwL, SwR }) t.Switches.Add(new SwitchDef(sw, FortMap, 100, 0, 100, 1, 0, 0, 0));
        t.LocalPvPoints[(Fort, 2, 5)] = (50, 0);                                    // ENTRY: the records are paid at the echo
        // the mission
        foreach (var (id, country) in new[] { (MGateD, D), (MGateC, C), (MGrunt, D) }) Spawn(id, MissionMap, Mission, country, 2);
        t.BattleZones[Mission] = new BattleZone(Mission, "Yesod", MissionMap, 0, 0, MGateD, MGateC, 0, 0, 0, 0, 0, 0, 1, 806, 807, 15, 0, 0, 0, 0, 0, 0, 0);
        t.Territories.Add(new TerritoryRow(LocalType.Mission, Mission, N, 0, "", 0, 0, "", 0));
        // the sky garden
        foreach (var (id, country, ev) in new[]
        {
            (SGateL, N, (byte)2), (SGateR, N, (byte)2), (SGateC, N, (byte)1), (SMid, N, (byte)1), (SRight, N, (byte)1), (SLeft, N, (byte)1),
            (SValDef, D, (byte)1), (SValAtk, D, (byte)2), (SDerDef, C, (byte)1), (SDerAtk, C, (byte)2),
        })
            Spawn(id, SkyMap, Sky, country, ev);
        t.BattleZones[Sky] = new BattleZone(Sky, "Avalon", SkyMap, 0, 0, SGateL, SGateR, SGateC, (ushort)SSwL, (ushort)SSwR, (ushort)SSwC, 0, 0, 1, 0, 0, 0,
            SValDef, SValAtk, SDerDef, SDerAtk, SMid, SRight, SLeft);
        t.Territories.Add(new TerritoryRow(LocalType.SkyGarden, Sky, D, 0, "", 0, 0, "", 0));
        foreach (var sw in new[] { SSwL, SSwR, SSwC }) t.Switches.Add(new SwitchDef(sw, SkyMap, 100, 0, 100, 1, 0, 0, 0));
        return t;
    }

    private static byte[] World(ushort id, Action<PacketWriter> body) { var w = new PacketWriter(id); body(w); return w.ToArray(); }
    private static byte[] LocalEnable(byte status, uint second = 0, uint start = 0) => World(Msg.MW_LOCALENABLE_REQ, w =>
    { w.WriteByte(status); w.WriteUInt32(second); w.WriteUInt32(start); w.WriteByte(0); w.WriteUInt32(0); });
    private static byte[] MissionEnable(byte status, uint second = 0, uint start = 72000) => World(Msg.MW_MISSIONENABLE_REQ, w => { w.WriteByte(status); w.WriteUInt32(start); w.WriteUInt32(second); });
    private static byte[] SkyEnable(byte status, uint second = 0, uint start = 77400) => World(Msg.MW_SKYGARDENENABLE_REQ, w => { w.WriteByte(status); w.WriteUInt32(second); w.WriteByte(7); w.WriteUInt32(start); });
    /// <summary>The seconds of the UTC day a war window started <paramref name="ago"/> seconds before <paramref name="clock"/> (as the world sends its start).</summary>
    private static uint StartedAgo(long clock, long ago) => Math.Max(1u, (uint)((clock - ago) % 86400));   // the world sends seconds of the UTC day
    private const byte SkyHello = 8;

    private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    private static async Task Ticks(MapTestHarness h, int n) { for (int i = 0; i < n; i++) await h.Service.OnTimerAsync(); }
    private static Monster? Live(MapTestHarness h, ushort spawnId) => h.State.FindMonster(Monster.MakeId(spawnId, 1, 0));

    private static async Task Kill(MapTestHarness h, ClientSession s, Monster mon)
    {
        for (int i = 0; i < 20 && mon.Hp > 0; i++) await h.CastAndHitAsync(s, MapTestHarness.DefendReq(s.CharId, mon.Id));
    }

    private static void Boot(MapTestHarness h)
    {
        h.Service.InitMonsterSpawns();
        h.Service.InitTerritories();
        h.Service.InitSwitches();
    }

    /// <summary>The first life of the Map: one Craxion player of guild 77 standing on the map of <paramref name="map"/>.</summary>
    private static async Task<(MapTestHarness H, ClientSession A, HeldTerritoryStore Store)> FirstLife(ushort map, HeldTerritoryStore? store = null)
    {
        store ??= new HeldTerritoryStore(0);
        store.Release.TrySetResult();
        var h = new MapTestHarness(Store());
        Boot(h);
        h.Service.TerritoryOccupationStore = store;
        await h.Service.OnTimerAsync();
        var (a, ca) = await h.EnterAsync(1, 1, 1, x: 100, z: 100, name: "Ann", preSeeded: new Character { CharId = 1, Name = "Ann", Level = 10, MaxHp = 100, Hp = 100, MapId = map });
        a.Char!.MapId = map; a.Char.Country = C; a.Char.AidCountry = N; a.Char.GuildId = Guild;
        if (map == FortMap) a.Char.LocalId = Fort;
        h.Service.CombatRng = new Random(1);
        ca.Clear(); h.World.Clear();
        return (h, a, store);
    }

    /// <summary>The Map is started again on the same store, <paramref name="later"/> seconds on, and restores its wars.</summary>
    private static Task<MapTestHarness> Restart(HeldTerritoryStore store, long later) => RestartAt(store, Now() + later);

    private static long Midnight() => Now() - Now() % 86400;

    /// <summary>The restart on an absolute Unix clock.</summary>
    private static async Task<MapTestHarness> RestartAt(HeldTerritoryStore store, long at)
    {
        var h = new MapTestHarness(Store());
        h.Service.TerritoryOccupationStore = store;
        h.Service.UnixNow = () => at;
        Boot(h);
        await h.Service.RestoreCastleWarsAsync();
        return h;
    }

    private static async Task Settled(MapTestHarness h) { await h.Service.OnTimerAsync(); await h.Service.CastleWarWritesAsync(); }

    // ================================ forts ================================

    /// <summary>A fort's war a few seconds old: gate L's keeper dead, the boss out with damage and less health, a record and kills.</summary>
    private static async Task<(MapTestHarness H, ClientSession A, HeldTerritoryStore Store)> RunningFort(HeldTerritoryStore? store = null)
    {
        var (h, a, s) = await FirstLife(FortMap, store);
        await h.Service.DispatchWorldAsync(LocalEnable(Battle, (uint)WarSeconds));
        await h.Service.CastleWarWritesAsync();
        await Kill(h, a, Live(h, GateL)!);                                              // gate L opens, the boss comes out
        await Ticks(h, 5);                                                              // the boss heals and its damage fades while the ticks run
        var boss = Live(h, Boss)!;
        boss.GuildDamage[Guild] = 40; boss.Hp = boss.MaxHp - 7;
        var f = h.Service.Territories[Fort];
        f.Records[Guild] = new() { [1] = new EntryRecord(1) { Kills = 2, Deaths = 1 } };
        f.Kills[1] = 3;
        await h.Service.FlushCastleWarsAsync();                                         // the snapshot of exactly this state
        return (h, a, s);
    }

    [Fact]
    public async Task AFortWarARestartInterruptedResumesWithItsGatesBossRecordsAndKills()
    {
        var (first, _, store) = await RunningFort();
        var row = Assert.Single(store.Wars).Value;
        Assert.Equal(first.Service.Territories[Fort].WarId, row.WarId);

        var h = await Restart(store, later: 600);
        var f = h.Service.Territories[Fort];
        Assert.Equal((Battle, row.WarId), (f.Status, f.WarId));
        Assert.True(f.CanBattle);
        Assert.True(f.GateOpened);
        Assert.True(h.State.FindSwitch(1, FortMap, SwL)!.Opened);                          // the fallen keeper's gate stays open
        Assert.False(h.State.FindSwitch(1, FortMap, SwR)!.Opened);
        Assert.Null(Live(h, GateL));                                                       // and its keeper is not brought back
        Assert.NotNull(Live(h, GateR));
        var boss = Live(h, Boss)!;
        Assert.Equal(40u, boss.GuildDamage[Guild]);
        Assert.Equal(boss.MaxHp - 7, boss.Hp);
        var rec = f.Records[Guild][1];
        Assert.Equal(((ushort)2, (ushort)1, 3), (rec.Kills, rec.Deaths, f.Kills[1]));
        Assert.InRange(f.WarEndUnix - (Now() + 600), 2990, 3000);                          // the end the first life was told, on the absolute clock
    }

    [Fact]
    public async Task TheWorldsBattleStatusAfterTheRestartDoesNotStartAFreshFortWar()
    {
        var (_, _, store) = await RunningFort();
        var h = await Restart(store, later: 600);
        var id = h.Service.Territories[Fort].WarId;
        await h.Service.DispatchWorldAsync(LocalEnable(Battle));                           // the connect's status, no seconds
        await h.Service.DispatchWorldAsync(LocalEnable(Battle, 1800));                     // and a later end alarm
        var f = h.Service.Territories[Fort];
        Assert.Equal(id, f.WarId);
        Assert.NotNull(Live(h, Boss));                                                     // not sent back to its gates
        Assert.Equal(40u, Live(h, Boss)!.GuildDamage[Guild]);
        Assert.Null(Live(h, GateL));
        Assert.Equal(Guild, f.Records.Keys.Single());
        Assert.InRange(f.WarEndUnix - (Now() + 600), 1790, 1800);                          // but the alarm moved its end
    }

    [Fact]
    public async Task APeaceStatusEndsTheResumedFortWarOnce_UnderTheWarsId()
    {
        var (_, _, store) = await RunningFort();
        var id = store.Wars[Fort].WarId;
        var h = await Restart(store, later: 600);
        await h.Service.DispatchWorldAsync(LocalEnable(Peace));
        await h.Service.OnTimerAsync();
        await h.Service.DispatchWorldAsync(LocalEnable(Peace));
        await h.Service.OnTimerAsync();
        var result = Assert.Single(store.TerritoryResults);
        Assert.Equal((Fort, (byte)0), (result.Territory, result.Type));                    // held: nobody took it
        Assert.Contains(id, store.Settled);
        Assert.Empty(store.Wars);                                                          // the same transaction took the snapshot
        Assert.Equal(Guid.Empty, h.Service.Territories[Fort].WarId);
    }

    [Fact]
    public async Task AFortWarWhoseTimeRanOutDuringTheDowntimeIsSettledOnTheFirstTick()
    {
        var (_, _, store) = await RunningFort();
        var id = store.Wars[Fort].WarId;
        var h = await Restart(store, later: WarSeconds + 100);
        Assert.Empty(store.TerritoryResults);
        await Settled(h);
        var result = Assert.Single(store.TerritoryResults);
        Assert.Equal((Fort, (byte)0), (result.Territory, result.Type));
        Assert.Contains(id, store.Settled);
        Assert.Equal((Peace, false), (h.Service.Territories[Fort].Status, h.Service.Territories[Fort].CanBattle));
    }

    [Fact]
    public async Task ANormalStatusAfterTheDowntimeSettlesTheResumedFortWarFirst()
    {
        var (_, _, store) = await RunningFort();
        var id = store.Wars[Fort].WarId;
        var h = await Restart(store, later: 5000);                                         // the world went through its Peace without the Map
        await h.Service.DispatchWorldAsync(LocalEnable(Normal));
        await h.Service.OnTimerAsync();
        Assert.Contains(id, store.Settled);
        Assert.Single(store.TerritoryResults);
        Assert.Equal(Normal, h.Service.Territories[Fort].Status);
    }

    [Fact]
    public async Task ACrashBeforeTheFortResultsTransactionEndsTheWarUnderTheSameIdFromItsSavedEnd()
    {
        var store = new HeldTerritoryStore(-1);                                            // the proc's transaction fails: nothing is settled
        var (first, a, _) = await RunningFort(store);
        var id = first.Service.Territories[Fort].WarId;
        await Kill(first, a, Live(first, Boss)!);                                          // the boss falls: the end is saved, then the result fails
        await first.Service.CastleWarWritesAsync();
        Assert.Empty(store.Settled);
        Assert.Equal(id, store.Wars[Fort].WarId);                                          // the war's row is still there, saved as over

        var ok = new HeldTerritoryStore(0);
        ok.Release.TrySetResult();
        foreach (var w in store.Wars.Values) ok.Wars[w.Castle] = w;
        var h = await Restart(ok, later: 5);
        await Settled(h);
        var result = Assert.Single(ok.TerritoryResults);
        Assert.Equal((Fort, (byte)1, Guild, 1u), (result.Territory, result.Type, result.Guild, result.Char));   // taken by the guild that did the damage, by its killer
        Assert.Contains(id, ok.Settled);
        Assert.Empty(ok.Wars);
    }

    [Fact]
    public async Task ACrashAfterTheFortResultsTransactionDoesNotRestoreTheWar()
    {
        var (first, a, store) = await RunningFort();
        await Kill(first, a, Live(first, Boss)!);
        await first.Service.OnTimerAsync();
        Assert.Single(store.TerritoryResults);
        Assert.Empty(store.Wars);

        var h = await Restart(store, later: 5);
        var f = h.Service.Territories[Fort];
        Assert.Equal(Guid.Empty, f.WarId);
        Assert.NotEqual(Battle, f.Status);
        await h.Service.DispatchWorldAsync(LocalEnable(Battle, 0, StartedAgo(Now() + 5, 3600)));   // the world's hello: the window is still on
        Assert.Equal((Guid.Empty, Battle, true), (f.WarId, f.Status, f.Occupied));          // the fort stays taken: no fresh war
        Assert.All(new[] { GateL, GateR, Boss }, id => Assert.Null(Live(h, id)));
        await Settled(h);
        await h.Service.DispatchWorldAsync(LocalEnable(Peace));                            // and its peace does not hold it again
        await Settled(h);
        Assert.Single(store.TerritoryResults);                                             // nothing is settled a second time
    }

    [Fact]
    public async Task AFortWindowThatHadNoResultStartsItsWarAtTheHello()
    {
        var (first, _, store) = await RunningFort();
        await first.Service.DispatchWorldAsync(LocalEnable(Peace));
        await first.Service.OnTimerAsync();                                                // yesterday's result: the war ended at its peace
        Assert.Single(store.TerritoryResults);
        store.SettledAt[Fort] = Now() - 7200;
        var h = await Restart(store, later: 5);
        await h.Service.DispatchWorldAsync(LocalEnable(Battle, 0, StartedAgo(Now() + 5, 3600)));
        var f = h.Service.Territories[Fort];
        Assert.NotEqual(Guid.Empty, f.WarId);
        Assert.NotNull(Live(h, GateL));
    }

    [Fact]
    public async Task AFortWarSavedAsOverPaysItsRecordsAndKillsAndTheHelloReadsAsAStart()
    {
        var store = new HeldTerritoryStore(-1);
        var (first, a, _) = await RunningFort(store);
        await Kill(first, a, Live(first, Boss)!);                                          // the boss falls, the result fails, the row is saved as over
        await first.Service.CastleWarWritesAsync();
        var ok = new HeldTerritoryStore(0) { Guild = Guild };
        ok.Release.TrySetResult();
        foreach (var w in store.Wars.Values) ok.Wars[w.Castle] = w;
        var h = new MapTestHarness(Store());                                               // the restart by hand: Ann is in the fort when the war is restored
        h.Service.TerritoryOccupationStore = ok;
        long at = Now() + 5;
        h.Service.UnixNow = () => at;
        Boot(h);
        var (b, cb) = await h.EnterAsync(1, 1, 1, x: 100, z: 100, name: "Ann", preSeeded: new Character { CharId = 1, Name = "Ann", Level = 10, MaxHp = 100, Hp = 100, MapId = FortMap });
        b.Char!.Country = C; b.Char.AidCountry = N; b.Char.GuildId = Guild; b.Char.LocalId = Fort;
        await h.Service.RestoreCastleWarsAsync();
        cb.Clear(); h.World.Clear();
        await Settled(h);
        Assert.Single(ok.TerritoryResults);
        Assert.True(h.World.Has(Msg.MW_LOCALOCCUPY_ACK), "result not published");
        Assert.Equal((byte)1, b.Char.Persist.StatLevel);
        Assert.Equal(500u, b.Char.Persist.StatExp);                                        // the saved kills (3 x 10) took the first step; 500 is the capture's half
        await h.Service.DispatchWorldAsync(World(Msg.MW_LOCALOCCUPY_REQ, w => { w.WriteByte(1); w.WriteUInt16(Fort); w.WriteByte(C); w.WriteUInt32(Guild); w.WriteString("Wolves"); }));
        var record = new PacketReader(h.World.Last(Msg.MW_LOCALRECORD_ACK)!);             // the saved records are paid at the echo
        record.ReadUInt32(); record.ReadUInt32();
        Assert.Equal(1, record.ReadUInt16());
        record.ReadUInt32(); record.ReadUInt16();
        Assert.Equal(1u, record.ReadUInt32());
        await h.Service.DispatchWorldAsync(LocalEnable(Battle));                           // the hello after a capture the Map did not see start
        Assert.Equal((byte)2, new PacketReader(cb.Last(Msg.CS_SYSTEMMSG_ACK)!).ReadByte());   // is the news of a start, as after any result
    }

    [Fact]
    public async Task ALateFortSnapshotAfterTheResultIsNotWritten()
    {
        var (first, a, store) = await RunningFort();
        var id = first.Service.Territories[Fort].WarId;
        await Kill(first, a, Live(first, Boss)!);
        await first.Service.OnTimerAsync();
        Assert.Contains(id, store.Settled);
        await store.SaveCastleWarAsync(new CastleWarRow(Fort, id, 0, "{}"));              // what a snapshot queued before the end would do
        Assert.Empty(store.Wars);
        await Ticks(first, 10);
        await first.Service.CastleWarWritesAsync();
        Assert.Empty(store.Wars);                                                          // and the ended war is not snapshotted again
    }

    [Fact]
    public async Task ASecondRestartResumesTheFortWarWithItsEndAndState()
    {
        var (_, _, store) = await RunningFort();
        var end = store.Wars[Fort].EndUnix;
        var second = await Restart(store, later: 600);
        await Ticks(second, 5);
        await second.Service.CastleWarWritesAsync();
        Assert.Equal(end, store.Wars[Fort].EndUnix);
        var third = await Restart(store, later: 900);
        var f = third.Service.Territories[Fort];
        Assert.Equal((store.Wars[Fort].WarId, end), (f.WarId, f.WarEndUnix));
        Assert.True(Live(third, Boss)!.GuildDamage[Guild] > 0);                           // faded a little while the second life ticked
    }

    [Fact]
    public async Task AGracefulShutdownSavesTheFortWarAsItStands()
    {
        var (h, _, store) = await FirstLife(FortMap);
        await h.Service.DispatchWorldAsync(LocalEnable(Battle, (uint)WarSeconds));
        await h.Service.CastleWarWritesAsync();
        h.Service.Territories[Fort].Kills[9] = 4;                                          // after the start's snapshot, before the next tick's
        await h.Service.FlushCastleWarsAsync();
        var back = await Restart(store, later: 5);
        Assert.Equal(4, back.Service.Territories[Fort].Kills[9]);
    }

    [Fact]
    public async Task AnUnchangedFortWarIsNotWrittenEveryFiveSeconds()
    {
        var (h, _, store) = await FirstLife(FortMap);
        await h.Service.DispatchWorldAsync(LocalEnable(Battle, (uint)WarSeconds));
        await h.Service.CastleWarWritesAsync();
        int writes = store.WarWrites;
        await Ticks(h, 20);
        await h.Service.CastleWarWritesAsync();
        Assert.Equal(writes, store.WarWrites);
        h.Service.Territories[Fort].Kills[9] = 1;
        await Ticks(h, 5);
        await h.Service.CastleWarWritesAsync();
        Assert.Equal(writes + 1, store.WarWrites);
    }

    [Fact]
    public async Task AFortSnapshotThatCannotBeReadChangesNothing()
    {
        var store = new HeldTerritoryStore(0);
        store.Wars[Fort] = new CastleWarRow(Fort, Guid.NewGuid(), 0, "{\"GateOpened\":true}");   // no gates, records or kills
        var h = await Restart(store, later: 5);
        var f = h.Service.Territories[Fort];
        Assert.Equal((Guid.Empty, Normal), (f.WarId, f.Status));
        Assert.False(f.GateOpened);
        Assert.Single(store.Wars);                                                         // left for an operator
    }

    [Fact]
    public async Task AFortResultIsSavedWithItsWarIdWhenTheBossFalls()
    {
        var (h, a, store) = await FirstLife(FortMap);
        await h.Service.DispatchWorldAsync(LocalEnable(Battle, (uint)WarSeconds));
        var id = h.Service.Territories[Fort].WarId;
        await Kill(h, a, Live(h, GateL)!);
        await Kill(h, a, Live(h, Boss)!);
        await h.Service.OnTimerAsync();
        Assert.Contains(id, store.Settled);
        Assert.Equal(Guid.Empty, h.Service.Territories[Fort].WarId);
    }

    // ================================ missions ================================

    private static async Task<(MapTestHarness H, ClientSession A, HeldTerritoryStore Store)> RunningMission(HeldTerritoryStore? store = null)
    {
        var (h, a, s) = await FirstLife(MissionMap, store);
        await h.Service.DispatchWorldAsync(MissionEnable(Battle, (uint)WarSeconds));
        await Ticks(h, 5);
        await h.Service.CastleWarWritesAsync();
        return (h, a, s);
    }

    [Fact]
    public async Task AMissionWarARestartInterruptedResumes()
    {
        var (first, _, store) = await RunningMission();
        var row = Assert.Single(store.Wars).Value;
        Assert.Equal(first.Service.Territories[Mission].WarId, row.WarId);

        var h = await Restart(store, later: 600);
        var m = h.Service.Territories[Mission];
        Assert.Equal((Battle, row.WarId), (m.Status, m.WarId));
        Assert.NotNull(Live(h, MGateD));                                                   // its spawns are out, suspended
        Assert.NotNull(Live(h, MGateC));
        var grunt = Live(h, MGrunt)!;
        grunt.Hp = 0;                                                                      // a dead one stays dead until the war ends
        h.Service.RunMonsterRegen(10_000_000);
        Assert.True(Live(h, MGrunt) is null or { Hp: 0 });
    }

    [Fact]
    public async Task TheWorldsMissionStatusAfterTheRestartDoesNotStartAFreshWar()
    {
        var (_, _, store) = await RunningMission();
        var h = await Restart(store, later: 600);
        var id = h.Service.Territories[Mission].WarId;
        await h.Service.DispatchWorldAsync(MissionEnable(Battle));
        await h.Service.DispatchWorldAsync(MissionEnable(Battle, 1800));
        Assert.Equal(id, h.Service.Territories[Mission].WarId);
        Assert.Empty(store.TerritoryResults);
    }

    [Fact]
    public async Task APeaceStatusEndsTheResumedMissionWarOnce_UnderTheWarsId()
    {
        var (_, _, store) = await RunningMission();
        var id = store.Wars[Mission].WarId;
        var h = await Restart(store, later: 600);
        await h.Service.DispatchWorldAsync(MissionEnable(Peace));
        await h.Service.OnTimerAsync();
        await h.Service.DispatchWorldAsync(MissionEnable(Peace));
        await h.Service.OnTimerAsync();
        var result = Assert.Single(store.TerritoryResults);
        Assert.Equal((Mission, (byte)0, N), (result.Territory, result.Type, result.Country));   // nobody took it
        Assert.Contains(id, store.Settled);
        Assert.Empty(store.Wars);
    }

    [Fact]
    public async Task AMissionWarWhoseTimeRanOutDuringTheDowntimeIsSettledOnTheFirstTick()
    {
        var (_, _, store) = await RunningMission();
        var id = store.Wars[Mission].WarId;
        var h = await Restart(store, later: WarSeconds + 100);
        Assert.Empty(store.TerritoryResults);
        await Settled(h);
        Assert.Single(store.TerritoryResults);
        Assert.Contains(id, store.Settled);
    }

    [Fact]
    public async Task ANormalStatusAfterTheDowntimeSettlesTheResumedMissionWarFirst()
    {
        var (_, _, store) = await RunningMission();
        var id = store.Wars[Mission].WarId;
        var h = await Restart(store, later: 5000);
        await h.Service.DispatchWorldAsync(MissionEnable(Normal));
        await h.Service.OnTimerAsync();
        Assert.Contains(id, store.Settled);
        Assert.Single(store.TerritoryResults);
    }

    [Fact]
    public async Task ACrashBeforeTheMissionResultsTransactionEndsTheWarUnderTheSameIdFromItsSavedEnd()
    {
        var store = new HeldTerritoryStore(-1);
        var (first, a, _) = await RunningMission(store);
        var id = first.Service.Territories[Mission].WarId;
        await Kill(first, a, Live(first, MGateD)!);                                        // Defugel's gatekeeper falls: Craxion takes the area
        await first.Service.CastleWarWritesAsync();
        Assert.Empty(store.Settled);
        Assert.Equal(id, store.Wars[Mission].WarId);

        var ok = new HeldTerritoryStore(0);
        ok.Release.TrySetResult();
        foreach (var w in store.Wars.Values) ok.Wars[w.Castle] = w;
        var h = await Restart(ok, later: 5);
        await Settled(h);
        var result = Assert.Single(ok.TerritoryResults);
        Assert.Equal((Mission, (byte)1, C, 1u), (result.Territory, result.Type, result.Country, result.Char));
        Assert.Contains(id, ok.Settled);
        Assert.Empty(ok.Wars);
        h.World.Clear();
        await h.Service.DispatchWorldAsync(MissionEnable(Peace));                           // the world's peace later adds no second result
        await h.Service.OnTimerAsync();
        Assert.Single(ok.TerritoryResults);
    }

    [Fact]
    public async Task ACrashAfterTheMissionResultsTransactionDoesNotRestoreTheWar()
    {
        var (first, a, store) = await RunningMission();
        await Kill(first, a, Live(first, MGateD)!);
        await first.Service.OnTimerAsync();
        Assert.Single(store.TerritoryResults);
        Assert.Empty(store.Wars);
        var h = await Restart(store, later: 5);
        var m = h.Service.Territories[Mission];
        Assert.Equal(Guid.Empty, m.WarId);
        Assert.NotEqual(Battle, m.Status);
        await h.Service.DispatchWorldAsync(MissionEnable(Battle, 0, StartedAgo(Now() + 5, 3600)));   // the world's hello: the window is still on
        Assert.Equal((Guid.Empty, Peace, true), (m.WarId, m.Status, m.Occupied));                   // the area stays taken: no fresh war
        Assert.All(new[] { MGateD, MGateC, MGrunt }, id => Assert.Null(Live(h, id)));
        await h.Service.DispatchWorldAsync(MissionEnable(Peace));
        await Settled(h);
        Assert.Single(store.TerritoryResults);                                                       // and no nobody-took-it result overwrites the capture
    }

    [Fact]
    public async Task AMissionWindowThatHadNoResultStartsItsWarAtTheHello()
    {
        var (first, _, store) = await RunningMission();
        await first.Service.DispatchWorldAsync(MissionEnable(Peace));
        await first.Service.OnTimerAsync();
        store.SettledAt[Mission] = Now() - 7200;
        var h = await Restart(store, later: 5);
        await h.Service.DispatchWorldAsync(MissionEnable(Battle, 0, StartedAgo(Now() + 5, 3600)));
        Assert.NotEqual(Guid.Empty, h.Service.Territories[Mission].WarId);
        Assert.NotNull(Live(h, MGateD));
    }

    [Fact]
    public async Task ASecondRestartResumesTheMissionWarWithItsEnd()
    {
        var (_, _, store) = await RunningMission();
        var end = store.Wars[Mission].EndUnix;
        var second = await Restart(store, later: 600);
        await Ticks(second, 5);
        await second.Service.CastleWarWritesAsync();
        var third = await Restart(store, later: 900);
        var m = third.Service.Territories[Mission];
        Assert.Equal((store.Wars[Mission].WarId, end), (m.WarId, m.WarEndUnix));
    }

    [Fact]
    public async Task AGracefulShutdownSavesTheMissionWarAndALateSnapshotIsRefused()
    {
        var (h, _, store) = await FirstLife(MissionMap);
        await h.Service.DispatchWorldAsync(MissionEnable(Battle, (uint)WarSeconds));
        var id = h.Service.Territories[Mission].WarId;
        await h.Service.FlushCastleWarsAsync();
        Assert.Equal(id, store.Wars[Mission].WarId);
        store.Settled.Add(id);
        store.Wars.Clear();
        await store.SaveCastleWarAsync(new CastleWarRow(Mission, id, 0, "{}"));
        Assert.Empty(store.Wars);
    }

    // ================================ the sky garden ================================

    /// <summary>A garden war a few seconds old: gate C's keeper dead, the left point taken by the attackers.</summary>
    private static async Task<(MapTestHarness H, ClientSession A, HeldTerritoryStore Store)> RunningSky(HeldTerritoryStore? store = null)
    {
        var (h, a, s) = await FirstLife(SkyMap, store);
        await h.Service.DispatchWorldAsync(SkyEnable(Battle, (uint)WarSeconds));
        await h.Service.CastleWarWritesAsync();
        await Kill(h, a, Live(h, SGateC)!);                                                 // gate C opens
        await Kill(h, a, Live(h, SLeft)!);                                                  // the left point turns over
        await Ticks(h, 5);
        await h.Service.CastleWarWritesAsync();
        return (h, a, s);
    }

    [Fact]
    public async Task ASkyGardenWarARestartInterruptedResumesWithItsPointsAndGates()
    {
        var (first, _, store) = await RunningSky();
        var g1 = first.Service.Territories[Sky];
        Assert.Equal(CampAttack, g1.LeftOwner);
        var row = Assert.Single(store.Wars).Value;

        var h = await Restart(store, later: 600);
        var g = h.Service.Territories[Sky];
        Assert.Equal((Battle, row.WarId, true), (g.Status, g.WarId, g.CanBattle));
        Assert.Equal((CampAttack, CampDefend, CampDefend), (g.LeftOwner, g.MiddleOwner, g.RightOwner));
        Assert.True(h.State.FindSwitch(1, SkyMap, SSwC)!.Opened);
        Assert.Null(Live(h, SGateC));                                                       // the fallen keeper stays down
        Assert.NotNull(Live(h, SGateL));
        Assert.Equal(C, Live(h, SLeft)!.Country);                                           // the guardian of the taken point fights for the attackers
        Assert.Equal(D, Live(h, SMid)!.Country);
    }

    [Fact]
    public async Task TheWorldsHelloAfterTheRestartAndALaterAlarmDoNotStartAFreshGardenWar()
    {
        var (_, _, store) = await RunningSky();
        var h = await Restart(store, later: 600);
        var id = h.Service.Territories[Sky].WarId;
        await h.Service.DispatchWorldAsync(SkyEnable(SkyHello));                            // the connect says nothing about the war
        await h.Service.DispatchWorldAsync(SkyEnable(Battle, 1800));
        var g = h.Service.Territories[Sky];
        Assert.Equal((id, Battle, CampAttack), (g.WarId, g.Status, g.LeftOwner));
        Assert.Empty(store.TerritoryResults);
    }

    [Fact]
    public async Task APeaceStatusEndsTheResumedGardenWarOnce_ByItsSavedPoints_UnderTheWarsId()
    {
        var (_, _, store) = await RunningSky();
        var id = store.Wars[Sky].WarId;
        var h = await Restart(store, later: 600);
        await h.Service.DispatchWorldAsync(SkyEnable(Peace));
        await h.Service.OnTimerAsync();
        await h.Service.DispatchWorldAsync(SkyEnable(Peace));
        await h.Service.OnTimerAsync();
        var result = Assert.Single(store.TerritoryResults);
        Assert.Equal((Sky, (byte)1, D), (result.Territory, result.Type, result.Country));   // the defenders keep two points of three
        Assert.Contains(id, store.Settled);
        Assert.Empty(store.Wars);
    }

    [Fact]
    public async Task AGardenWarWhoseTimeRanOutDuringTheDowntimeIsSettledOnTheFirstTickWithItsSavedPoints()
    {
        var (_, _, store) = await RunningSky();
        var id = store.Wars[Sky].WarId;
        var h = await Restart(store, later: WarSeconds + 100);
        await h.Service.DispatchWorldAsync(SkyEnable(SkyHello));                            // the connect cannot tell
        Assert.Empty(store.TerritoryResults);
        await Settled(h);
        var result = Assert.Single(store.TerritoryResults);
        Assert.Equal((Sky, D), (result.Territory, result.Country));
        Assert.Contains(id, store.Settled);
        Assert.False(h.Service.Territories[Sky].CanBattle);
    }

    [Fact]
    public async Task ANormalStatusAfterTheDowntimeSettlesTheResumedGardenWarFirst()
    {
        var (_, _, store) = await RunningSky();
        var id = store.Wars[Sky].WarId;
        var h = await Restart(store, later: 5000);
        await h.Service.DispatchWorldAsync(SkyEnable(Normal));
        await h.Service.OnTimerAsync();
        Assert.Contains(id, store.Settled);
        Assert.Single(store.TerritoryResults);
    }

    [Fact]
    public async Task ACrashBeforeTheGardenResultsTransactionEndsTheWarUnderTheSameIdFromItsSavedEnd()
    {
        var store = new HeldTerritoryStore(-1);
        var (first, a, _) = await RunningSky(store);
        var id = first.Service.Territories[Sky].WarId;
        await Kill(first, a, Live(first, SDerAtk)!);                                        // a boss of Craxion falls: Defugel wins
        await first.Service.CastleWarWritesAsync();
        Assert.Empty(store.Settled);
        Assert.Equal(id, store.Wars[Sky].WarId);

        var ok = new HeldTerritoryStore(0);
        ok.Release.TrySetResult();
        foreach (var w in store.Wars.Values) ok.Wars[w.Castle] = w;
        var h = await Restart(ok, later: 5);
        await Settled(h);
        var result = Assert.Single(ok.TerritoryResults);
        Assert.Equal((Sky, (byte)1, D), (result.Territory, result.Type, result.Country));
        Assert.Contains(id, ok.Settled);
        await h.Service.DispatchWorldAsync(SkyEnable(Peace));
        await h.Service.OnTimerAsync();
        Assert.Single(ok.TerritoryResults);                                                 // the later peace adds no second result
    }

    [Fact]
    public async Task ACrashAfterTheGardenResultsTransactionDoesNotRestoreTheWar()
    {
        var (first, a, store) = await RunningSky();
        await Kill(first, a, Live(first, SDerAtk)!);
        await first.Service.OnTimerAsync();
        Assert.Single(store.TerritoryResults);
        Assert.Empty(store.Wars);
        var h = await Restart(store, later: 5);
        var g = h.Service.Territories[Sky];
        Assert.Equal(Guid.Empty, g.WarId);
        Assert.NotEqual(Battle, g.Status);
        uint start = StartedAgo(Now() + 5, 3600);
        await h.Service.DispatchWorldAsync(SkyEnable(SkyHello, 0, start));                          // the world's hello, then its next alarm of the same window
        await h.Service.DispatchWorldAsync(SkyEnable(Battle, 1800, start));
        Assert.Equal((Guid.Empty, Peace, true), (g.WarId, g.Status, g.Occupied));                   // the garden stays won: no fresh war
        Assert.All(new[] { SGateL, SGateC, SMid, SDerAtk }, id => Assert.Null(Live(h, id)));
    }

    [Fact]
    public async Task AGardenWindowThatHadNoResultStartsItsWarAtTheAlarm()
    {
        var (first, _, store) = await RunningSky();
        await first.Service.DispatchWorldAsync(SkyEnable(Peace));
        await first.Service.OnTimerAsync();
        store.SettledAt[Sky] = Now() - 7200;
        var h = await Restart(store, later: 5);
        uint start = StartedAgo(Now() + 5, 3600);
        await h.Service.DispatchWorldAsync(SkyEnable(SkyHello, 0, start));
        await h.Service.DispatchWorldAsync(SkyEnable(Battle, 1800, start));
        Assert.NotEqual(Guid.Empty, h.Service.Territories[Sky].WarId);
        Assert.NotNull(Live(h, SGateL));
    }

    [Fact]
    public async Task ASecondRestartResumesTheGardenWarWithItsPointsAndEnd()
    {
        var (_, _, store) = await RunningSky();
        var end = store.Wars[Sky].EndUnix;
        var second = await Restart(store, later: 600);
        await Ticks(second, 5);
        await second.Service.CastleWarWritesAsync();
        var third = await Restart(store, later: 900);
        var g = third.Service.Territories[Sky];
        Assert.Equal((store.Wars[Sky].WarId, end, CampAttack), (g.WarId, g.WarEndUnix, g.LeftOwner));
    }

    [Fact]
    public async Task AGracefulShutdownSavesTheGardenWarAsItStands()
    {
        var (h, _, store) = await FirstLife(SkyMap);
        await h.Service.DispatchWorldAsync(SkyEnable(Battle, (uint)WarSeconds));
        await h.Service.CastleWarWritesAsync();
        h.Service.Territories[Sky].RightOwner = CampAttack;
        await h.Service.FlushCastleWarsAsync();
        var back = await Restart(store, later: 5);
        Assert.Equal(CampAttack, back.Service.Territories[Sky].RightOwner);
    }

    // ================================ a failed result, a missed peace ================================

    [Fact]
    public async Task AResultThatFailedOnceIsTriedOnceMoreOnTheNextTick_AndItsRowStaysInTheMeantime()
    {
        var store = new HeldTerritoryStore(0) { FailNextSaves = 1 };
        var (first, a, _) = await RunningMission(store);
        var id = first.Service.Territories[Mission].WarId;
        await Kill(first, a, Live(first, MGateD)!);                                         // the capture's first try fails
        await first.Service.CastleWarWritesAsync();
        Assert.Empty(store.Settled);
        Assert.Equal(id, store.Wars[Mission].WarId);                                        // saved as over: a restart settles it
        await first.Service.OnTimerAsync();                                                 // the next tick queues it again
        var result = Assert.Single(store.TerritoryResults);
        Assert.Contains(id, store.Settled);
        Assert.Equal((Mission, (byte)1, C), (result.Territory, result.Type, result.Country));
        Assert.True(first.World.Has(Msg.MW_MISSIONOCCUPY_ACK));                             // and published once it worked
    }

    [Fact]
    public async Task AResultThatFailedTwiceIsNotTriedAgainWhileTheMapRuns_ItsRowStaysForTheNextStart()
    {
        var store = new HeldTerritoryStore(0) { FailNextSaves = 2 };
        var (first, a, _) = await RunningMission(store);
        var id = first.Service.Territories[Mission].WarId;
        await Kill(first, a, Live(first, MGateD)!);
        await Ticks(first, 3);
        Assert.Equal(2, store.Calls);                                                       // the first try and the one retry
        Assert.Empty(store.Settled);
        Assert.Equal(id, store.Wars[Mission].WarId);
        var h = await Restart(store, later: 5);                                             // the next start settles it from the saved end
        await Settled(h);
        Assert.Contains(id, store.Settled);
    }

    [Fact]
    public async Task AResultThatCommittedWithItsAnswerLostIsPublishedOnceByTheRetry_WithoutRunningTheProcAgain()
    {
        var store = new HeldTerritoryStore(0) { LoseNextAnswer = true };
        var (first, a, _) = await RunningFort(store);
        var id = first.Service.Territories[Fort].WarId;
        first.World.Clear();
        await Kill(first, a, Live(first, Boss)!);
        Assert.False(first.World.Has(Msg.MW_LOCALOCCUPY_ACK));                              // the answer was lost: nothing published yet
        await Ticks(first, 3);
        Assert.Contains(id, store.Settled);
        Assert.Single(store.TerritoryResults);                                              // the retry found the id recorded and ran nothing...
        Assert.Single(first.World.WithId(Msg.MW_LOCALOCCUPY_ACK));                          // ...and the committed result went out, once
        var ack = new PacketReader(first.World.Last(Msg.MW_LOCALOCCUPY_ACK)!);
        Assert.Equal(((byte)1, Fort, store.Country, store.Guild), (ack.ReadByte(), ack.ReadUInt16(), ack.ReadByte(), ack.ReadUInt32()));
    }

    [Fact]
    public async Task AMissionResultThatCommittedWithItsAnswerLostIsPublishedOnceByTheRetry()
    {
        var store = new HeldTerritoryStore(0) { LoseNextAnswer = true };
        var (first, a, _) = await RunningMission(store);
        first.World.Clear();
        await Kill(first, a, Live(first, MGateD)!);
        await Ticks(first, 3);
        Assert.Single(store.TerritoryResults);
        Assert.Single(first.World.WithId(Msg.MW_MISSIONOCCUPY_ACK));
    }

    [Theory]
    [InlineData(FortMap)]
    [InlineData(MissionMap)]
    [InlineData(SkyMap)]
    public async Task AWarPastItsEndAndTheGraceWithNoPeaceFromTheWorldIsSettledByTheMapItself(ushort map)
    {
        var (h, _, store) = await FirstLife(map);
        await h.Service.DispatchWorldAsync(map == FortMap ? LocalEnable(Battle, 100) : map == MissionMap ? MissionEnable(Battle, 100) : SkyEnable(Battle, 100));
        var id = h.Service.Territories[map == FortMap ? Fort : map == MissionMap ? Mission : Sky].WarId;
        long at = Now();
        h.Service.UnixNow = () => at + 100 + MapService.WarEndGraceSeconds - 10;           // not yet
        await h.Service.OnTimerAsync();
        Assert.Empty(store.TerritoryResults);
        h.Service.UnixNow = () => at + 100 + MapService.WarEndGraceSeconds + 10;
        await Settled(h);
        Assert.Contains(id, store.Settled);
        Assert.Single(store.TerritoryResults);
    }

    [Fact]
    public async Task AnEndAlarmThatMovedTheEndPostponesTheMapsOwnExpiry()
    {
        var (h, _, store) = await FirstLife(FortMap);
        long at = Now();
        h.Service.UnixNow = () => at;
        await h.Service.DispatchWorldAsync(LocalEnable(Battle, 100));
        h.Service.UnixNow = () => at + 90;
        await h.Service.DispatchWorldAsync(LocalEnable(Battle, 500));                      // the end alarm: 500 s left at +90
        h.Service.UnixNow = () => at + 100 + MapService.WarEndGraceSeconds + 10;            // past the first end and its grace
        await h.Service.OnTimerAsync();
        Assert.Empty(store.TerritoryResults);                                              // but not past the moved one
        h.Service.UnixNow = () => at + 90 + 500 + MapService.WarEndGraceSeconds + 10;
        await Settled(h);
        Assert.Single(store.TerritoryResults);
    }

    // ================================ the window of a result, on the world's UTC clock ================================

    private static HeldTerritoryStore SettledAt(ushort territory, long at)
    {
        var store = new HeldTerritoryStore(0);
        store.Release.TrySetResult();
        store.SettledAt[territory] = at;
        return store;
    }

    [Fact]
    public async Task AWindowThatBeganBeforeMidnightIsTheOneTheResultWasIn()
    {
        long clock = Midnight() + 86400 + 600;                                             // 00:10 UTC
        const uint start = 84600;                                                          // the window began at 23:30 UTC the evening before
        var h = await RestartAt(SettledAt(Fort, clock - 1500), clock);                     // settled at 23:45
        await h.Service.DispatchWorldAsync(LocalEnable(Battle, 0, start));
        var f = h.Service.Territories[Fort];
        Assert.Equal((Guid.Empty, true), (f.WarId, f.Occupied));                           // blocked
        var late = await RestartAt(SettledAt(Fort, clock - 3000), clock);                  // settled at 23:20, before the window
        await late.Service.DispatchWorldAsync(LocalEnable(Battle, 0, start));
        Assert.NotEqual(Guid.Empty, late.Service.Territories[Fort].WarId);
    }

    [Fact]
    public async Task TheWindowIsReadOnTheWorldsUtcClock_NotTheMapsLocalOne()
    {
        long clock = Midnight() + 12 * 3600;                                               // noon UTC
        var h = await RestartAt(SettledAt(Fort, clock - 1200), clock);                     // settled 20 minutes ago
        await h.Service.DispatchWorldAsync(LocalEnable(Battle, 0, 11 * 3600 + 1800));      // the window began at 11:30 UTC: the result was in it
        Assert.Equal(Guid.Empty, h.Service.Territories[Fort].WarId);
        var before = await RestartAt(SettledAt(Fort, clock - 5400), clock);                // settled at 10:30, an hour before the window
        await before.Service.DispatchWorldAsync(LocalEnable(Battle, 0, 11 * 3600 + 1800));
        Assert.NotEqual(Guid.Empty, before.Service.Territories[Fort].WarId);               // so a new war starts, whatever the Map's local zone is
    }

    [Fact]
    public async Task AnOperatorsWarBeforeTodaysWindowAfterAnOvernightRestartIsNotBlocked()
    {
        long clock = Midnight() + 8 * 3600;                                                // 08:00 UTC
        var h = await RestartAt(SettledAt(Fort, clock - 10 * 3600), clock);                // yesterday's window ended with a result at 22:00
        await h.Service.DispatchWorldAsync(LocalEnable(Normal, 0, 75600));                 // the hello: Normal, today's window is at 21:00
        await h.Service.DispatchWorldAsync(LocalEnable(Battle, 600));                      // an operator forces a war now
        Assert.NotEqual(Guid.Empty, h.Service.Territories[Fort].WarId);
        Assert.NotNull(Live(h, GateL));
    }

    [Fact]
    public async Task TheNextDaysWindowAfterABlockedOneStartsItsWar()
    {
        long clock = Midnight() + 20 * 3600;                                               // 20:00 UTC
        var h = await RestartAt(SettledAt(Fort, clock - 1200), clock);
        uint start = StartedAgo(clock, 3600);
        await h.Service.DispatchWorldAsync(LocalEnable(Battle, 0, start));
        Assert.Equal(Guid.Empty, h.Service.Territories[Fort].WarId);
        await h.Service.DispatchWorldAsync(LocalEnable(Peace));
        await h.Service.DispatchWorldAsync(LocalEnable(Normal));
        h.Service.UnixNow = () => clock + 86400;                                           // tomorrow, the same hour
        await h.Service.DispatchWorldAsync(LocalEnable(Battle, 3600, start));
        Assert.NotEqual(Guid.Empty, h.Service.Territories[Fort].WarId);
    }

    [Fact]
    public async Task AWindowStartASmallClockSkewAheadIsStillTodaysWindow()
    {
        long clock = Midnight() + 12 * 3600;
        var h = await RestartAt(SettledAt(Fort, clock - 1200), clock);
        await h.Service.DispatchWorldAsync(LocalEnable(Battle, 0, (uint)((clock + 100) % 86400)));   // the world's clock is 100 s ahead of the Map's
        Assert.NotEqual(Guid.Empty, h.Service.Territories[Fort].WarId);                    // an earlier result is not this window's
    }

    [Fact]
    public async Task ABlockedSkyGardenKeepsItsPointsAndAnnouncesNoStart()
    {
        long clock = Midnight() + 20 * 3600;
        var h = await RestartAt(SettledAt(Sky, clock - 1200), clock);
        var (b, cb) = await h.EnterAsync(1, 1, 1, x: 100, z: 100, name: "Ann", preSeeded: new Character { CharId = 1, Name = "Ann", Level = 10, MaxHp = 100, Hp = 100, MapId = FortMap });
        cb.Clear();
        var g = h.Service.Territories[Sky];
        g.LeftOwner = CampAttack;                                                          // as a saved war left it
        uint start = StartedAgo(clock, 3600);
        await h.Service.DispatchWorldAsync(SkyEnable(SkyHello, 0, start));
        cb.Clear();
        await h.Service.DispatchWorldAsync(SkyEnable(Battle, 1800, start));
        Assert.Equal((Guid.Empty, Peace, CampAttack), (g.WarId, g.Status, g.LeftOwner));    // blocked, points untouched
        Assert.False(cb.Has(Msg.CS_SYSTEMMSG_ACK));                                        // and no "the war starts" news
    }

    [Fact]
    public async Task ABlockedFortAndMissionAnnounceNoStart_AWarThatStartsDoes()
    {
        long clock = Midnight() + 20 * 3600;
        uint start = StartedAgo(clock, 3600);
        var h = await RestartAt(SettledAt(Fort, clock - 1200), clock);
        var (_, cb) = await h.EnterAsync(1, 1, 1, x: 100, z: 100, name: "Ann", preSeeded: new Character { CharId = 1, Name = "Ann", Level = 10, MaxHp = 100, Hp = 100, MapId = FortMap });
        cb.Clear();
        await h.Service.DispatchWorldAsync(LocalEnable(Battle, 0, start));
        Assert.False(cb.Has(Msg.CS_SYSTEMMSG_ACK));
        var m = await RestartAt(SettledAt(Mission, clock - 1200), clock);
        var (_, cm) = await m.EnterAsync(1, 1, 1, x: 100, z: 100, name: "Ann", preSeeded: new Character { CharId = 1, Name = "Ann", Level = 10, MaxHp = 100, Hp = 100, MapId = MissionMap });
        cm.Clear();
        await m.Service.DispatchWorldAsync(MissionEnable(Battle, 0, start));
        Assert.False(cm.Has(Msg.CS_SYSTEMMSG_ACK));
        var fresh = await RestartAt(SettledAt(Fort, clock - 7200), clock);                 // a result before the window: the war starts and is announced
        var (_, cf) = await fresh.EnterAsync(1, 1, 1, x: 100, z: 100, name: "Ann", preSeeded: new Character { CharId = 1, Name = "Ann", Level = 10, MaxHp = 100, Hp = 100, MapId = FortMap });
        cf.Clear();
        await fresh.Service.DispatchWorldAsync(LocalEnable(Battle, 0, start));
        Assert.True(cf.Has(Msg.CS_SYSTEMMSG_ACK));
    }
}
