using TMap.Data;
using TMap.Protocol;
using TMap.Server.Map;
using Xunit;

namespace TMap.Server.Tests;

/// <summary>Territory battles, batch E: the castles — sign-up, the war and its power race, the god balls and towers, the end, the
/// result.</summary>
public class CastleTests
{
    /// <summary>Issue #71: a result the world never echoed is resent on reconnect; the connected path sends it once.</summary>
    [Fact]
    public async Task CastleResultIsResentOnReconnectUntilTheWorldEchoesIt()
    {
        var (h, _, _, _, _) = await Setup();
        await h.Service.DispatchWorldAsync(CastleEnable(1));
        War(h).DefPower = War(h).AtkPower + 1;
        h.World.IsConnected = false;
        await h.Service.DispatchWorldAsync(CastleEnable(4));
        Assert.False(h.World.Has(Msg.MW_CASTLEOCCUPY_ACK));                            // the world was down at the end: nothing went out
        h.World.IsConnected = true;
        await h.Service.OnWorldConnectedAsync();
        Assert.Single(h.World.WithId(Msg.MW_CASTLEOCCUPY_ACK));                        // one resend on reconnect
        h.World.Clear(); await h.Service.OnWorldConnectedAsync();
        Assert.Single(h.World.WithId(Msg.MW_CASTLEOCCUPY_ACK));                        // still unechoed: sent again
        await h.Service.DispatchWorldAsync(Echo(h.World.Last(Msg.MW_CASTLEOCCUPY_ACK)!));
        h.World.Clear(); await h.Service.OnWorldConnectedAsync();
        Assert.False(h.World.Has(Msg.MW_CASTLEOCCUPY_ACK));                            // echoed: nothing pending
    }

    /// <summary>Issue #72: the recipients are those on the map when the war ends, not when the SQL save returns.</summary>
    [Fact]
    public async Task CastleRewardGoesToTheWinnersAtWarEnd_NotToThoseOnTheMapAfterTheSave()
    {
        var (h, a, _, _, _) = await Setup();
        var post = new FakePostStore(); h.Service.PostStore = post;
        var store = new HeldTerritoryStore(0); h.Service.TerritoryOccupationStore = store;
        await h.Service.DispatchWorldAsync(CastleEnable(1));
        War(h).DefPower = War(h).AtkPower + 1;
        var finish = h.Service.DispatchWorldAsync(CastleEnable(4));
        await store.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await h.Service.OnClientDisconnectAsync(a);                                            // the winning chief logs out while the save waits
        var (c, _) = await h.EnterAsync(3, 3, 3, x: 102, z: 100, name: "Cy", preSeeded: new Character { CharId = 3, Name = "Cy", Level = 19, MaxHp = 100, Hp = 100 });
        (c.Char!.MapId, c.Char.GuildId, c.Char.Castle, c.Char.Country) = (Map, DefGuild, Castle, D);   // a winner's guildmate who arrives after the end
        store.Release.TrySetResult();
        await finish;
        var mail = Assert.Single(post.Mails);
        Assert.Equal(1u, mail.CharId);
        Assert.EndsWith("Castle reward", mail.Title);                                          // the net string's length prefix aside
    }

    [Fact]
    public async Task CastleStatExpGoesToTheSnapshottedWinnersOnline_NotToALateArrival()
    {
        var (h, a, _, _, _) = await Setup();
        a.Char!.LocalId = Castle; a.Char.Persist.StatLevel = 1;
        var store = new HeldTerritoryStore(0); h.Service.TerritoryOccupationStore = store;
        await h.Service.DispatchWorldAsync(CastleEnable(1));
        War(h).DefPower = War(h).AtkPower + 1;
        var finish = h.Service.DispatchWorldAsync(CastleEnable(4));
        await store.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var (c, _) = await h.EnterAsync(3, 3, 3, x: 102, z: 100, name: "Cy", preSeeded: new Character { CharId = 3, Name = "Cy", Level = 19, MaxHp = 100, Hp = 100 });
        (c.Char!.MapId, c.Char.GuildId, c.Char.Castle, c.Char.Country, c.Char.LocalId) = (Map, DefGuild, Castle, D, Castle);
        c.Char.Persist.StatLevel = 1;
        store.Release.TrySetResult();
        await finish;
        Assert.Equal(1000u, a.Char.Persist.StatExp);                                           // CastleOccupyStatExp / 2
        Assert.Equal(0u, c.Char.Persist.StatExp);
    }

    [Fact]
    public async Task CastleResultWhileConnectedIsSentOnceAndClearedByTheEcho()
    {
        var (h, _, _, _, _) = await Setup();
        await h.Service.DispatchWorldAsync(CastleEnable(1));
        War(h).DefPower = War(h).AtkPower + 1;
        await h.Service.DispatchWorldAsync(CastleEnable(4));
        Assert.Single(h.World.WithId(Msg.MW_CASTLEOCCUPY_ACK));
        await h.Service.DispatchWorldAsync(Echo(h.World.Last(Msg.MW_CASTLEOCCUPY_ACK)!));
        h.World.Clear(); await h.Service.OnWorldConnectedAsync();
        Assert.False(h.World.Has(Msg.MW_CASTLEOCCUPY_ACK));
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(-1)]
    public async Task CastleStatRewardWaitsForSqlConfirmation(int result)
    {
        var (h, a, _, _, _) = await Setup();
        a.Char!.LocalId = Castle;
        a.Char.Persist.StatLevel = 1;
        var store = new HeldTerritoryStore(result); h.Service.TerritoryOccupationStore = store;
        await h.Service.DispatchWorldAsync(CastleEnable(1));
        War(h).DefPower = War(h).AtkPower + 1; // this fixture's winning chief is the defender
        var finish = h.Service.DispatchWorldAsync(CastleEnable(4));
        await store.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            Assert.Null(h.World.Last(Msg.MW_CASTLEOCCUPY_ACK));
            Assert.Equal(0u, a.Char.Persist.StatExp);
        }
        finally { store.Release.TrySetResult(); }
        await finish;
        Assert.Equal(result < 0 ? 2 : 1, store.Calls); Assert.Equal(Castle, store.Territory);   // a failure that may not repeat is tried once more
        Assert.Equal(result == 0, h.World.Last(Msg.MW_CASTLEOCCUPY_ACK) is not null);
        Assert.Equal(result == 0 ? 1000u : 0u, a.Char.Persist.StatExp);
        Assert.Equal(result == 0, h.World.Last(Msg.MW_GUILDINFO_ACK) is not null);
        if (result == 0)
        {
            var guildInfo = new PacketReader(h.World.Last(Msg.MW_GUILDINFO_ACK)!);
            Assert.Equal(a.CharId, guildInfo.ReadUInt32()); Assert.Equal(a.Key, guildInfo.ReadUInt32());
            Assert.Equal(0, guildInfo.Remaining);
        }
    }

    /// <summary>The world's <c>MW_CASTLEOCCUPY_REQ</c> for a map's <c>MW_CASTLEOCCUPY_ACK</c>: the same result and settlement id.</summary>
    private static byte[] Echo(byte[] ack)
    {
        var r = new PacketReader(ack);
        byte type = r.ReadByte(); ushort castle = r.ReadUInt16(); uint guild = r.ReadUInt32(); byte country = r.ReadByte(); r.ReadUInt32();
        var id = r.ReadBytes(16);
        return World(Msg.MW_CASTLEOCCUPY_REQ, w => { w.WriteByte(type); w.WriteUInt16(castle); w.WriteUInt32(guild); w.WriteByte(country); w.WriteString("Blue"); w.WriteRaw(id); });
    }

    private static Guid SettlementOf(byte[] ack)
    {
        var r = new PacketReader(ack);
        r.ReadByte(); r.ReadUInt16(); r.ReadUInt32(); r.ReadByte(); r.ReadUInt32();
        return new Guid(r.ReadBytes(16));
    }

    private static readonly CastleSettlement Open = new(Guid.Parse("11111111-2222-3333-4444-555555555555"), Castle, 0, DefGuild, AtkGuild, [], [1], 1000);

    /// <summary>Issue #73: the settlement is journaled under its id before the SQL save runs, with its recipients frozen.</summary>
    [Fact]
    public async Task CastleSettlementIsJournaledBeforeTheSaveWithItsLettersAndStatExpWinners()
    {
        var (h, a, _, _, _) = await Setup();
        a.Char!.LocalId = Castle;
        var store = new HeldTerritoryStore(0); h.Service.TerritoryOccupationStore = store;
        await h.Service.DispatchWorldAsync(CastleEnable(1));
        War(h).DefPower = War(h).AtkPower + 1;
        var finish = h.Service.DispatchWorldAsync(CastleEnable(4));
        await store.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var row = Assert.Single(store.Journal.Values);
        Assert.False(row.Applied);                                                              // recorded, no side effect yet
        Assert.Equal((Castle, DefGuild, AtkGuild), (row.Settlement.Castle, row.Settlement.Guild, row.Settlement.LoseGuild));
        Assert.Equal([a.CharId], row.Settlement.StatExpChars);
        Assert.Equal([a.CharId], row.Settlement.Letters.Select(l => l.CharId));                // the chief's letter (the fixture has no chief item: the consolation)
        store.Release.TrySetResult();
        await finish;
        Assert.True(row.Applied);
    }

    /// <summary>Issue #78: a winner who logged out before the save callback still gets the stat exp, once, through SQL.</summary>
    [Fact]
    public async Task CastleStatExpOfAWinnerWhoLoggedOutIsAppliedInSqlOnce()
    {
        var (h, a, _, _, _) = await Setup();
        a.Char!.LocalId = Castle; a.Char.Persist.StatLevel = 1;
        var store = new HeldTerritoryStore(0); h.Service.TerritoryOccupationStore = store;
        await h.Service.DispatchWorldAsync(CastleEnable(1));
        War(h).DefPower = War(h).AtkPower + 1;
        var finish = h.Service.DispatchWorldAsync(CastleEnable(4));
        await store.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await h.Service.OnClientDisconnectAsync(a);
        store.Release.TrySetResult();
        await finish;
        Assert.Equal([a.CharId], store.Claims);
        Assert.Equal(1000, store.SqlStatExp[a.CharId]);                                         // in SQL
        Assert.Equal(0u, a.Char.Persist.StatExp);                                               // the logged-out object is untouched
        await h.Service.ReplayCastleSettlementsAsync();
        Assert.Single(store.Claims);                                                            // never twice
    }

    /// <summary>An online winner gets it in memory once; a replay does not add it again.</summary>
    [Fact]
    public async Task CastleStatExpOfAnOnlineWinnerIsNotDoubledByAReplay()
    {
        var (h, a, _, _, _) = await Setup();
        a.Char!.LocalId = Castle; a.Char.Persist.StatLevel = 1;
        var store = new HeldTerritoryStore(0); h.Service.TerritoryOccupationStore = store;
        await h.Service.DispatchWorldAsync(CastleEnable(1));
        War(h).DefPower = War(h).AtkPower + 1;
        var finish = h.Service.DispatchWorldAsync(CastleEnable(4));
        await store.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        store.Release.TrySetResult();
        await finish;
        Assert.Equal([a.CharId], store.Claims);
        Assert.Equal(1000, store.SqlStatExp[a.CharId]);                                         // committed with the claim, before memory changed
        Assert.Equal(1000u, a.Char.Persist.StatExp);
        await h.Service.ReplayCastleSettlementsAsync();
        Assert.Equal(1000u, a.Char.Persist.StatExp);
        Assert.Single(store.Claims);
    }

    /// <summary>Issue #73: a crash after the SQL commit but before the callback. The restarted map finishes from the journal: the
    /// proc is not run again, the owed stat exp is given in SQL, the world is told (and only the first echo moves the next war).</summary>
    [Fact]
    public async Task ARestartedMapFinishesACommittedSettlementFromItsJournal()
    {
        var store = new HeldTerritoryStore(0); store.Release.TrySetResult();
        store.Journal[Open.Id] = new() { Settlement = Open, Applied = true, Ret = 0, Country = D, StatExpPending = [1] };   // committed; the callback never ran
        var (h, a, _, _, _) = await Setup();
        await h.Service.OnClientDisconnectAsync(a);                                             // the winner is not on this run
        h.Service.TerritoryOccupationStore = store;
        long week = h.Service.Territories[Castle].NextDefend;
        await h.Service.ReplayCastleSettlementsAsync();
        Assert.Equal(0, store.Applies);                                                         // not applied a second time
        Assert.Equal([1u], store.Claims);                                                       // the winner was offline at the restart
        Assert.Equal(1000, store.SqlStatExp[1]);
        var ack = Assert.Single(h.World.WithId(Msg.MW_CASTLEOCCUPY_ACK));
        Assert.Equal(Open.Id, SettlementOf(ack));
        await h.Service.DispatchWorldAsync(Echo(ack));
        Assert.Equal(week, h.Service.Territories[Castle].NextDefend);                           // loaded with its week already added
        Assert.True(store.Journal[Open.Id].Acked);
        await h.Service.DispatchWorldAsync(Echo(ack));                                          // a resent result broadcast again
        Assert.Equal(week, h.Service.Territories[Castle].NextDefend);
    }

    /// <summary>A settlement recorded but not yet applied is applied once by the replay.</summary>
    [Fact]
    public async Task ARestartedMapAppliesARecordedSettlementOnce()
    {
        var store = new HeldTerritoryStore(0); store.Release.TrySetResult();
        store.Journal[Open.Id] = new() { Settlement = Open, StatExpPending = [1] };
        var (h, _, _, _, _) = await Setup();
        h.Service.TerritoryOccupationStore = store;
        await h.Service.ReplayCastleSettlementsAsync();
        Assert.Equal(1, store.Applies);
        Assert.Single(h.World.WithId(Msg.MW_CASTLEOCCUPY_ACK));
    }

    /// <summary>A live echo moves the next war a week once, even if the world broadcasts the same settlement twice.</summary>
    [Fact]
    public async Task ARepeatedEchoOfTheSameSettlementMovesTheNextWarOnce()
    {
        var (h, _, _, _, _) = await Setup();
        await h.Service.DispatchWorldAsync(CastleEnable(1));
        War(h).DefPower = War(h).AtkPower + 1;
        await h.Service.DispatchWorldAsync(CastleEnable(4));
        var ack = h.World.Last(Msg.MW_CASTLEOCCUPY_ACK)!;
        long week = h.Service.Territories[Castle].NextDefend;
        await h.Service.DispatchWorldAsync(Echo(ack));
        Assert.Equal(week + 7 * 86400, h.Service.Territories[Castle].NextDefend);
        await h.Service.DispatchWorldAsync(Echo(ack));
        Assert.Equal(week + 7 * 86400, h.Service.Territories[Castle].NextDefend);
    }

    private static List<(uint Owner, uint Point, byte Evt, bool Gain)> Gains(MapTestHarness h) => h.World.WithId(Msg.MW_GAINPVPPOINT_ACK).Select(p =>
    {
        var r = new PacketReader(p);
        r.ReadByte(); uint owner = r.ReadUInt32(), point = r.ReadUInt32(); byte evt = r.ReadByte(); r.ReadByte();
        return (owner, point, evt, r.ReadByte() != 0);
    }).ToList();

    /// <summary>Issue #73 review H1: a settlement whose replay can never succeed is parked, and the Map still starts and finishes the rest.</summary>
    [Fact]
    public async Task AReplayThatCanNeverSucceedIsParkedAndDoesNotStopTheStart()
    {
        var store = new HeldTerritoryStore(0); store.Release.TrySetResult();
        var bad = Open with { Id = Guid.NewGuid() };
        store.Journal[bad.Id] = new() { Settlement = bad, StatExpPending = [1] };
        store.Journal[Open.Id] = new() { Settlement = Open, StatExpPending = [1] };
        store.SettleFault = x => x.Id == bad.Id ? new InvalidDataException("Incomplete server reward mail.") : null;
        var (h, _, _, _, _) = await Setup();
        h.Service.TerritoryOccupationStore = store;
        await h.Service.ReplayCastleSettlementsAsync();                                         // must not throw
        Assert.True(store.Journal[bad.Id].Quarantined);
        Assert.True(store.Journal[Open.Id].Applied);                                            // the other one was still finished
        Assert.DoesNotContain(await store.OpenCastleSettlementsAsync(), r => r.Settlement.Id == bad.Id);   // a parked row is not replayed again
    }

    [Fact]
    public async Task ATransientReplayFailureIsRetriedOnceThenLeftOpenNotParked()
    {
        var store = new HeldTerritoryStore(0); store.Release.TrySetResult();
        store.Journal[Open.Id] = new() { Settlement = Open, StatExpPending = [1] };
        int attempts = 0;
        store.SettleFault = _ => ++attempts == 1 ? new TimeoutException("deadlock victim") : null;
        var (h, _, _, _, _) = await Setup();
        h.Service.TerritoryOccupationStore = store;
        await h.Service.ReplayCastleSettlementsAsync();
        Assert.Equal(1, store.Applies);                                                         // the retry succeeded

        var again = Open with { Id = Guid.NewGuid() };
        store.Journal[again.Id] = new() { Settlement = again, StatExpPending = [1] };
        store.SettleFault = _ => new TimeoutException("still locked");
        await h.Service.ReplayCastleSettlementsAsync();                                         // twice transient: no throw
        Assert.False(store.Journal[again.Id].Quarantined);
        Assert.False(store.Journal[again.Id].Applied);                                          // open for the next start
    }

    /// <summary>Issue #73 review H2: a replayed defence is a defence (the held guild gets the DEFEND points, nobody loses a WIN).</summary>
    [Fact]
    public async Task AReplayedDefenceGivesDefendPointsNotWinPoints()
    {
        var store = new HeldTerritoryStore(0); store.Release.TrySetResult();
        store.Journal[Open.Id] = new() { Settlement = Open, Applied = true, Country = D };   // type 0: DefGuild held against AtkGuild
        var (h, _, _, _, _) = await Setup();
        h.Service.TerritoryOccupationStore = store;
        await h.Service.ReplayCastleSettlementsAsync();
        var ack = h.World.Last(Msg.MW_CASTLEOCCUPY_ACK)!;
        h.World.Clear();
        await h.Service.DispatchWorldAsync(Echo(ack));
        var gains = Gains(h);
        Assert.Contains((DefGuild, 500u, (byte)7, true), gains);                               // PVPE_DEFEND
        Assert.DoesNotContain(gains, g => g.Evt == 6);                                         // no PVPE_WIN
    }

    /// <summary>Issue #73 review H3: an online winner's stat exp is in SQL when the claim commits, so a crash before the next save loses nothing.</summary>
    [Fact]
    public async Task AnOnlineWinnersStatExpSurvivesACrashAfterTheClaim()
    {
        var (h, a, _, _, _) = await Setup();
        a.Char!.LocalId = Castle; a.Char.Persist.StatLevel = 1;
        var store = new HeldTerritoryStore(0); h.Service.TerritoryOccupationStore = store;
        await h.Service.DispatchWorldAsync(CastleEnable(1));
        War(h).DefPower = War(h).AtkPower + 1;
        var finish = h.Service.DispatchWorldAsync(CastleEnable(4));
        await store.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        uint? memoryAtClaim = null;
        store.OnClaim = _ => memoryAtClaim = a.Char.Persist.StatExp;
        store.Release.TrySetResult();
        await finish;
        Assert.Equal(0u, memoryAtClaim);                                                        // SQL took the exp first, memory followed
        Assert.Equal(1000u, a.Char.Persist.StatExp);
        // the process dies here: memory (and its not yet written snapshot) is gone; a fresh service replays the journal
        var restarted = new MapTestHarness(Store());
        restarted.Service.TerritoryOccupationStore = store;
        await restarted.Service.ReplayCastleSettlementsAsync();
        Assert.Equal(1000, store.SqlStatExp[a.CharId]);                                         // there exactly once
        Assert.Single(store.Claims);
    }

    /// <summary>Issue #73 re-review M-b: an echo the journal already holds (an earlier try committed but lost its answer) still acts, once per run.</summary>
    [Fact]
    public async Task AnAlreadyAckedEchoStillActsOncePerRun()
    {
        var store = new HeldTerritoryStore(0); store.Release.TrySetResult();
        store.Journal[Open.Id] = new() { Settlement = Open, Applied = true, Country = D, StatExpPending = [] };
        var (h, _, _, _, _) = await Setup();
        h.Service.TerritoryOccupationStore = store;
        await h.Service.ReplayCastleSettlementsAsync();
        var ack = h.World.Last(Msg.MW_CASTLEOCCUPY_ACK)!;
        store.Journal[Open.Id].Acked = true;                                                    // committed by a try whose answer never came
        h.World.Clear();
        await h.Service.DispatchWorldAsync(Echo(ack));
        Assert.Contains((DefGuild, 500u, (byte)7, true), Gains(h));                             // acted
        h.World.Clear();
        await h.Service.DispatchWorldAsync(Echo(ack));
        Assert.Empty(Gains(h));                                                                 // but only once
    }

    /// <summary>Issue #73 re-review M-b: a failed ack write does not throw out of the handler; the effects wait and the timer retries.</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task AFailedAckWriteIsRetriedOnTheTimerAndTheEffectsFollowOnce(bool committedBeforeFailing)
    {
        var store = new HeldTerritoryStore(0); store.Release.TrySetResult();
        store.Journal[Open.Id] = new() { Settlement = Open, Applied = true, Country = D, StatExpPending = [] };
        var (h, _, _, _, _) = await Setup();
        h.Service.TerritoryOccupationStore = store;
        await h.Service.ReplayCastleSettlementsAsync();
        var ack = h.World.Last(Msg.MW_CASTLEOCCUPY_ACK)!;
        int failures = 1;
        store.AckFault = () => failures-- > 0 ? (committedBeforeFailing, new IOException("connection dropped")) : null;
        h.World.Clear();
        await h.Service.DispatchWorldAsync(Echo(ack));                                          // must not throw
        Assert.Equal(Owner, h.Service.Territories[Castle].Guild);                               // the effects wait for the commit
        Assert.Empty(Gains(h));
        await h.Service.OnTimerAsync();                                                         // the retry
        Assert.Equal(DefGuild, h.Service.Territories[Castle].Guild);
        Assert.Contains((DefGuild, 500u, (byte)7, true), Gains(h));
        Assert.True(store.Journal[Open.Id].Acked);
        h.World.Clear();
        await h.Service.OnTimerAsync();
        Assert.Empty(Gains(h));                                                                 // not again
    }

    /// <summary>Issue #73 re-review M-a: a claim that committed but lost its answer still reaches the online winner's memory.</summary>
    [Fact]
    public async Task AStatExpClaimWhoseAnswerWasLostIsStillAppliedInMemory()
    {
        var (h, a, _, _, _) = await Setup();
        a.Char!.LocalId = Castle; a.Char.Persist.StatLevel = 1;
        var store = new HeldTerritoryStore(0); store.Release.TrySetResult(); h.Service.TerritoryOccupationStore = store;
        store.ClaimLosesItsAnswer = () => true;
        await h.Service.DispatchWorldAsync(CastleEnable(1));
        War(h).DefPower = War(h).AtkPower + 1;
        await h.Service.DispatchWorldAsync(CastleEnable(4));
        Assert.Equal(1000, store.SqlStatExp[a.CharId]);
        Assert.Equal(1000u, a.Char.Persist.StatExp);                                            // memory has it, so the next save keeps it
    }

    /// <summary>Issue #73 re-review M-d: a failed journal write is kept in memory and retried; the settlement then completes.</summary>
    [Fact]
    public async Task AFailedJournalWriteIsRetriedOnTheTimer()
    {
        var (h, _, _, _, _) = await Setup();
        var store = new HeldTerritoryStore(0); store.Release.TrySetResult(); h.Service.TerritoryOccupationStore = store;
        int failures = 1;
        store.RecordFault = () => failures-- > 0 ? new IOException("connection dropped") : null;
        await h.Service.DispatchWorldAsync(CastleEnable(1));
        War(h).DefPower = War(h).AtkPower + 1;
        await h.Service.DispatchWorldAsync(CastleEnable(4));
        Assert.Empty(store.Journal);                                                            // step 1 failed: nothing journaled, nothing applied
        Assert.False(h.World.Has(Msg.MW_CASTLEOCCUPY_ACK));
        await h.Service.OnTimerAsync();
        var row = Assert.Single(store.Journal.Values);
        Assert.True(row.Applied);
        Assert.True(h.World.Has(Msg.MW_CASTLEOCCUPY_ACK));
    }

    /// <summary>Issue #73 re-review M-c: only an error that repeats parks a row; a blocked lane or a busy server leaves it open.</summary>
    [Fact]
    public void OnlyARepeatingErrorIsPermanent()
    {
        Assert.True(CastleSettlementErrors.IsPermanent(new InvalidDataException("bad")));
        Assert.True(CastleSettlementErrors.IsPermanent(new IOException("wrapper", new InvalidDataException("bad letter"))));
        Assert.True(CastleSettlementErrors.IsPermanent(new System.Text.Json.JsonException("bad json")));
        Assert.False(CastleSettlementErrors.IsPermanent(new IOException("Earlier SQL recovery blocked the territory save.")));
        Assert.False(CastleSettlementErrors.IsPermanent(new TimeoutException()));
        Assert.False(CastleSettlementErrors.IsPermanent(new IOException("pool exhausted", new InvalidOperationException("timeout expired"))));
    }

    /// <summary>Issue #73 re-review L-a: a row whose letters cannot be read parks like any permanent failure.</summary>
    [Fact]
    public async Task ARowWithUnreadableLettersIsParked()
    {
        var store = new HeldTerritoryStore(0); store.Release.TrySetResult();
        store.Journal[Open.Id] = new() { Settlement = Open, Unreadable = "Stored letters do not deserialize" };
        var (h, _, _, _, _) = await Setup();
        h.Service.TerritoryOccupationStore = store;
        await h.Service.ReplayCastleSettlementsAsync();
        Assert.True(store.Journal[Open.Id].Quarantined);
    }

    /// <summary>Issue #73 review M1: the live echo commits its ack (once) before acting.</summary>
    [Fact]
    public async Task TheLiveEchoCommitsItsAck()
    {
        var (h, _, _, _, _) = await Setup();
        var store = new HeldTerritoryStore(0); store.Release.TrySetResult(); h.Service.TerritoryOccupationStore = store;
        await h.Service.DispatchWorldAsync(CastleEnable(1));
        War(h).DefPower = War(h).AtkPower + 1;
        await h.Service.DispatchWorldAsync(CastleEnable(4));
        var row = Assert.Single(store.Journal.Values);
        Assert.False(row.Acked);
        await h.Service.DispatchWorldAsync(Echo(h.World.Last(Msg.MW_CASTLEOCCUPY_ACK)!));
        Assert.True(row.Acked);
    }

    /// <summary>Issue #73 review M4: two open settlements of one castle are both resent and both echoed.</summary>
    [Fact]
    public async Task TwoOpenSettlementsOfOneCastleKeepTheirOwnResend()
    {
        var store = new HeldTerritoryStore(0); store.Release.TrySetResult();
        var second = Open with { Id = Guid.NewGuid() };
        store.Journal[Open.Id] = new() { Settlement = Open, Applied = true, Country = D };
        store.Journal[second.Id] = new() { Settlement = second, Applied = true, Country = D };
        var (h, _, _, _, _) = await Setup();
        h.Service.TerritoryOccupationStore = store;
        await h.Service.ReplayCastleSettlementsAsync();
        h.World.Clear();
        await h.Service.OnWorldConnectedAsync();
        var acks = h.World.WithId(Msg.MW_CASTLEOCCUPY_ACK).ToList();
        Assert.Equal(2, acks.Count);
        foreach (var ack in acks) await h.Service.DispatchWorldAsync(Echo(ack));
        Assert.True(store.Journal[Open.Id].Acked && store.Journal[second.Id].Acked);
    }

    /// <summary>Issue #73 review M3: an echo without a settlement id (an older world) is refused with an error, not thrown on.</summary>
    [Fact]
    public async Task AnEchoWithoutASettlementIdIsDroppedNotThrownOn()
    {
        var (h, _, _, _, _) = await Setup();
        await h.Service.DispatchWorldAsync(CastleEnable(1));
        War(h).DefPower = War(h).AtkPower + 1;
        await h.Service.DispatchWorldAsync(CastleEnable(4));
        long week = h.Service.Territories[Castle].NextDefend;
        await h.Service.DispatchWorldAsync(World(Msg.MW_CASTLEOCCUPY_REQ, w => { w.WriteByte(1); w.WriteUInt16(Castle); w.WriteUInt32(DefGuild); w.WriteByte(D); w.WriteString("Blue"); }));
        Assert.Equal(week, h.Service.Territories[Castle].NextDefend);
        h.World.Clear(); await h.Service.OnWorldConnectedAsync();
        Assert.False(h.World.Has(Msg.MW_CASTLEOCCUPY_ACK));                                     // the unmatched result is not resent forever
    }

    /// <summary>Issue #73 review L5: production order, the journal is replayed before the territories are loaded.</summary>
    [Fact]
    public async Task ReplayBeforeTheTerritoriesAreLoadedStillQueuesTheResultAndTheLaterEchoKeepsTheWeek()
    {
        var store = new HeldTerritoryStore(0); store.Release.TrySetResult();
        store.Journal[Open.Id] = new() { Settlement = Open, Applied = true, Country = D, StatExpPending = [1] };
        var h = new MapTestHarness(Store());                                                    // no InitTerritories yet
        h.Service.TerritoryOccupationStore = store;
        await h.Service.ReplayCastleSettlementsAsync();
        var ack = Assert.Single(h.World.WithId(Msg.MW_CASTLEOCCUPY_ACK));
        Assert.Equal([1u], store.Claims);
        h.Service.InitTerritories();
        long week = h.Service.Territories[Castle].NextDefend;
        await h.Service.DispatchWorldAsync(Echo(ack));
        Assert.Equal(week, h.Service.Territories[Castle].NextDefend);
        Assert.True(store.Journal[Open.Id].Acked);
    }

    /// <summary>Issue #73 review L1: the stat level stops at 255 (the C++ byte wrapped to 0); below it the rule is unchanged.</summary>
    [Fact]
    public void StatExpAtTheTopLevelDoesNotWrap()
    {
        Assert.Equal(((byte)255, (byte)255, 6000u), StatExpRule.Add(255, 255, 5000, 1000));
        Assert.Equal(((byte)2, (byte)1, 0u), StatExpRule.Add(1, 0, 500, 1000));
        Assert.Equal(((byte)3, (byte)0, 1500u), StatExpRule.Add(3, 0, 500, 1000));
    }

    // ================================ resuming a war after a restart (issue #74, migration 075) ================================

    private const ushort Castle2 = 5, Map2 = 802;
    private const uint DefGuild2 = 30, AtkGuild2 = 40;

    /// <summary>The first castle's chart plus a second castle on its own map, with its own gatekeepers, towers and ball spots.</summary>
    private static TemplateStore TwoCastles()
    {
        var t = Store();
        foreach (ushort id in new ushort[] { 29940, 29941, 29942 })
            t.MonsterSpawns.Add(new MonsterSpawnDef(new MonSpawnRow(id, Map2, 100, 0, 100, 0, N, 1, 0, 100, 0, 30_000, 1, LocalId: Castle2),
                new List<MapMonRow> { new(id, MonId, 0, 0, 100) }));
        t.BattleZones[Castle2] = new BattleZone(Castle2, "Hesed", Map2, 0, 0, 29940, 29941, 29942, 295, 301, 302, 0, 0, 0, 0, 0, 0,
            0, 0, 0, 0, 0, 0, 0);
        t.Territories.Add(new TerritoryRow(LocalType.Castle, Castle2, C, 0, "", 0, 0, "", 0));
        for (ushort i = 5; i <= 8; i++) t.GodTowers.Add(new GodTowerRow(i, Map2, 100 + i, 0, 100));
        t.GodBallSpots.Add(new GodBallSpotRow(5, CampDefend, Map2, 100, 0, 100));
        t.GodBallSpots.Add(new GodBallSpotRow(6, CampDefend, Map2, 101, 0, 100));
        t.GodBallSpots.Add(new GodBallSpotRow(7, CampAttack, Map2, 102, 0, 100));
        t.GodBallSpots.Add(new GodBallSpotRow(8, CampAttack, Map2, 103, 0, 100));
        return t;
    }

    private static byte[] Sides2() => World(Msg.MW_CASTLEGUILDCHG_REQ, w =>
    {
        w.WriteUInt16(Castle2); w.WriteUInt32(DefGuild2); w.WriteString("Gold"); w.WriteUInt32(AtkGuild2); w.WriteString("Green");
        w.WriteInt64(DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 86400);
    });

    private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    /// <summary>A war running for a few seconds with a score, kills and a record, its snapshot written (the first Map's life).</summary>
    private static async Task<(MapTestHarness H, HeldTerritoryStore Store)> RunningWar(HeldTerritoryStore? store = null, TemplateStore? chart = null)
    {
        store ??= new HeldTerritoryStore(0);
        store.Release.TrySetResult();
        var (h, _, _, _, _) = await Setup(chart: chart);
        foreach (var m in h.State.AllInGame()) m.Char!.LocalId = Castle;
        h.Service.TerritoryOccupationStore = store;
        await h.Service.DispatchWorldAsync(CastleEnable(1));
        await h.Service.CastleWarWritesAsync();                                                  // the snapshot of the first second is on SQL, so the fifth is not skipped
        War(h).DefPower = 2300; War(h).AtkPower = 2100; War(h).DefKillPoint = 3; War(h).AtkKillPoint = 1;
        h.Service.Territories[Castle].Records[DefGuild] = new() { [1] = new EntryRecord(1) { Kills = 2, Deaths = 1 } };
        await Ticks(h, 5);                                                                       // the snapshot of the fifth second
        await h.Service.CastleWarWritesAsync();
        return (h, store);
    }

    /// <summary>The Map is started again on the same store, <paramref name="later"/> seconds on, and restores its wars.</summary>
    private static async Task<MapTestHarness> Restart(HeldTerritoryStore store, long later, TemplateStore? chart = null)
    {
        var h = new MapTestHarness(chart ?? Store());
        h.Service.TerritoryOccupationStore = store;
        long at = Now() + later;
        h.Service.UnixNow = () => at;
        h.Service.InitTerritories();
        h.Service.InitSwitches();
        await h.Service.RestoreCastleWarsAsync();
        return h;
    }

    [Fact]
    public async Task AWarARestartInterruptedResumesWithItsScoreRecordsSidesAndTimeLeft()
    {
        var (first, store) = await RunningWar();
        var row = Assert.Single(store.Wars).Value;
        Assert.Equal(War(first).Id, row.WarId);

        var h = await Restart(store, later: 600);                                                 // 2700 s war, 600 s on
        var c = h.Service.Territories[Castle];
        Assert.Equal((byte)1, c.Status);
        Assert.True(c.CanBattle);
        Assert.Equal(row.WarId, War(h).Id);
        Assert.Equal((2300u, 2100u, (ushort)3, (ushort)1), (War(h).DefPower, War(h).AtkPower, War(h).DefKillPoint, War(h).AtkKillPoint));
        Assert.Equal((DefGuild, AtkGuild, "Blue", "Red"), (c.DefGuildId, c.AtkGuildId, c.DefName, c.AtkName));
        var rec = c.Records[DefGuild][1];
        Assert.Equal(((ushort)2, (ushort)1), (rec.Kills, rec.Deaths));
        Assert.InRange(War(h).EndMs, 2_090_000, 2_100_000);                                       // about 2100 s left on the new clock
        Assert.Equal(new ushort[] { 1, 2, 5, 6 }, War(h).Balls.Keys.ToArray());                    // fresh balls on their spots
        Assert.All(War(h).Towers.Values, t => Assert.Null(t.Ball));

        var ch = new FakeClientChannel();
        var s = new ClientSession(ch) { CharId = 1, Key = 11, IsMain = true, EntryValidated = true, Channel = 1, State = EnterState.Granted,
            Char = new Character { CharId = 1, Name = "Ann", Hp = 100, MaxHp = 100, PosX = 100, PosZ = 100, MapId = Map, GuildId = DefGuild, Castle = Castle, Camp = CampDefend, Country = D } };
        h.State.Register(s);
        await h.Service.DispatchClientAsync(s, MapTestHarness.ConReady());
        Assert.True(ch.Has(Msg.CS_ENTERCASTLE_ACK));                                               // the signed-up member is let in
        Assert.False(s.TeleportPending);
    }

    [Fact]
    public async Task TheWorldsBattleAlarmAfterTheRestartDoesNotStartAFreshWar()
    {
        var (_, store) = await RunningWar();
        var h = await Restart(store, later: 600);
        var id = War(h).Id;
        await h.Service.DispatchWorldAsync(CastleEnable(1, 1800));
        Assert.Equal(id, War(h).Id);
        Assert.Equal((2300u, 2100u), (War(h).DefPower, War(h).AtkPower));
        Assert.Equal(new ushort[] { 1, 2, 5, 6 }, War(h).Balls.Keys.ToArray());
    }

    [Fact]
    public async Task APeaceAlarmEndsTheResumedWarOnce_UnderTheWarsId_WithTheSavedScore()
    {
        var (_, store) = await RunningWar();
        var id = store.Wars[Castle].WarId;
        var h = await Restart(store, later: 600);
        await h.Service.DispatchWorldAsync(CastleEnable(4));
        await h.Service.DispatchWorldAsync(CastleEnable(4));
        var settled = Assert.Single(store.Journal);
        Assert.Equal(id, settled.Key);
        Assert.Equal(DefGuild, settled.Value.Settlement.Guild);                                    // 2300 against 2100
        Assert.Equal(1, store.Applies);
        Assert.Empty(store.Wars);                                                                  // step 1 took the snapshot with it
        Assert.Equal(id, SettlementOf(h.World.Last(Msg.MW_CASTLEOCCUPY_ACK)!));
    }

    [Fact]
    public async Task AWarWhoseTimeRanOutDuringTheDowntimeEndsOnTheFirstTickWithItsSavedScore()
    {
        var (_, store) = await RunningWar();
        var id = store.Wars[Castle].WarId;
        var h = await Restart(store, later: 4000);                                                 // the 2700 s are over
        Assert.Empty(store.Journal);
        await Ticks(h, 2);
        var settled = Assert.Single(store.Journal);
        Assert.Equal(id, settled.Key);
        Assert.Equal(DefGuild, settled.Value.Settlement.Guild);
        Assert.Equal(0, War(h).EndMs);
        Assert.False(h.Service.Territories[Castle].CanBattle);
    }

    [Fact]
    public async Task AWarSavedWithASideAtZeroPowerEndsAtOnce()
    {
        var (first, store) = await RunningWar();
        War(first).AtkPower = 0;
        await Ticks(first, 5);                                                                     // the next snapshot carries the loss
        await first.Service.CastleWarWritesAsync();
        var h = await Restart(store, later: 100);
        await Ticks(h, 2);
        var settled = Assert.Single(store.Journal);
        Assert.Equal(DefGuild, settled.Value.Settlement.Guild);
        Assert.Equal(0, War(h).EndMs);
    }

    [Fact]
    public async Task ACrashBeforeTheSettlementsStepOneEndsTheWarUnderTheSameId()
    {
        var store = new HeldTerritoryStore(0) { RecordFault = () => new IOException("the connection dropped") };
        var (first, _) = await RunningWar(store);
        var id = War(first).Id;
        await first.Service.DispatchWorldAsync(CastleEnable(4));                                   // step 1 fails: nothing journaled, the process dies
        await first.Service.CastleWarWritesAsync();
        Assert.Empty(store.Journal);
        Assert.Equal(id, store.Wars[Castle].WarId);                                                // the final score is there
        store.RecordFault = null;

        var h = await Restart(store, later: 5);
        await Ticks(h, 2);
        var settled = Assert.Single(store.Journal);
        Assert.Equal(id, settled.Key);
        Assert.Equal(DefGuild, settled.Value.Settlement.Guild);
    }

    [Fact]
    public async Task ACrashAfterTheSettlementsStepOneDoesNotRestoreTheWar()
    {
        var store = new HeldTerritoryStore(0) { SettleFault = _ => new IOException("the connection dropped") };
        var (first, _) = await RunningWar(store);
        await first.Service.DispatchWorldAsync(CastleEnable(4));                                   // step 1 committed, step 2 did not
        Assert.Single(store.Journal);
        Assert.Empty(store.Wars);

        var h = await Restart(store, later: 5);
        Assert.Equal(0, War(h).EndMs);
        Assert.NotEqual((byte)1, h.Service.Territories[Castle].Status);
        store.SettleFault = null;
        await h.Service.ReplayCastleSettlementsAsync();                                            // the settlement path finishes it, once
        Assert.Equal(1, store.Applies);
    }

    [Fact]
    public async Task TwoCastlesAreRestoredIndependently()
    {
        var store = new HeldTerritoryStore(0); store.Release.TrySetResult();
        var first = new MapTestHarness(TwoCastles());
        first.Service.InitTerritories();
        first.Service.TerritoryOccupationStore = store;
        await first.Service.DispatchWorldAsync(Sides(DefGuild, AtkGuild));
        await first.Service.DispatchWorldAsync(Sides2());
        await first.Service.DispatchWorldAsync(CastleEnable(1));
        await first.Service.CastleWarWritesAsync();
        var (war1, war2) = (first.Service.Territories[Castle].War!, first.Service.Territories[Castle2].War!);
        (war1.DefPower, war1.AtkPower, war2.DefPower, war2.AtkPower) = (2300, 2100, 2000, 2400);
        await Ticks(first, 5);
        await first.Service.CastleWarWritesAsync();
        Assert.Equal(2, store.Wars.Count);
        Assert.NotEqual(war1.Id, war2.Id);
        store.Wars[Castle2] = store.Wars[Castle2] with { EndUnix = Now() - 10 };                   // only the second castle's time is over

        var h = await Restart(store, later: 100, TwoCastles());
        var (c1, c2) = (h.Service.Territories[Castle], h.Service.Territories[Castle2]);
        Assert.Equal((war1.Id, DefGuild, 2300u), (c1.War!.Id, c1.DefGuildId, c1.War.DefPower));
        Assert.Equal((war2.Id, DefGuild2, 2400u), (c2.War!.Id, c2.DefGuildId, c2.War.AtkPower));
        await Ticks(h, 2);
        var settled = Assert.Single(store.Journal);
        Assert.Equal((war2.Id, Castle2, AtkGuild2), (settled.Key, settled.Value.Settlement.Castle, settled.Value.Settlement.Guild));   // 2400 beats 2000
        Assert.NotEqual(0, c1.War.EndMs);                                                          // the first castle's war goes on
        Assert.Equal(war1.Id, store.Wars[Castle].WarId);
    }

    [Fact]
    public async Task ASecondRestartResumesWithTheTimeTheFirstOneLeft()
    {
        var (_, store) = await RunningWar();
        var id = store.Wars[Castle].WarId;
        var second = await Restart(store, later: 100);
        second.Service.UnixNow = () => Now() + 110;                                                // the clock runs with the ticks
        await Ticks(second, 10);                                                                   // two snapshots of the resumed war
        await second.Service.CastleWarWritesAsync();
        var h = await Restart(store, later: 700);                                                  // 2700 s from the very start: ~2000 s left
        Assert.Equal((id, 2300u, 2100u), (War(h).Id, War(h).DefPower, War(h).AtkPower));
        Assert.InRange(War(h).EndMs, 1_990_000, 2_010_000);
    }

    [Fact]
    public async Task AnEndedWarIsNotSnapshottedAgain()
    {
        var (h, store) = await RunningWar();
        await h.Service.DispatchWorldAsync(CastleEnable(4));
        await Ticks(h, 10);
        await h.Service.CastleWarWritesAsync();
        Assert.Empty(store.Wars);                                                                  // a late snapshot cannot revive it
    }

    private static TemplateStore WithGateSwitches()
    {
        var t = Store();
        foreach (uint id in new uint[] { 295, 301, 302 }) t.Switches.Add(new SwitchDef(id, Map, 100, 0, 100, 1, 0, 0, 0));
        return t;
    }

    private static byte[] WarInfo(uint def, uint atk) => World(Msg.MW_CASTLEWARINFO_REQ, w =>
    {
        w.WriteUInt16(Castle); w.WriteUInt32(def); w.WriteString("Other"); w.WriteByte(C); w.WriteUInt16(55);
        w.WriteUInt32(atk); w.WriteString("Else"); w.WriteUInt16(66); w.WriteUInt32(1); w.WriteUInt32(DefGuild); w.WriteUInt32(7); w.WriteByte(0);
    });

    /// <summary>The world's connect: the castles' day and start (MW_LOCALENABLE_REQ), after which the world recomputes the scoreboard.</summary>
    private static byte[] WorldConnect() => World(Msg.MW_LOCALENABLE_REQ, w =>
    {
        w.WriteByte(0); w.WriteUInt32(0); w.WriteUInt32(0); w.WriteByte((byte)((int)DateTime.Now.DayOfWeek + 1)); w.WriteUInt32(70200);
    });

    [Fact]
    public async Task TheWorldsScoreboardAfterTheConnectDoesNotChangeTheSidesOfAResumedWar()
    {
        var (_, store) = await RunningWar();
        var h = await Restart(store, later: 600);
        await h.Service.DispatchWorldAsync(WorldConnect());
        Assert.True(h.World.Has(Msg.MW_CASTLEWARINFO_ACK));
        await h.Service.DispatchWorldAsync(WarInfo(99, 88));                                       // the recompute names other guilds
        var c = h.Service.Territories[Castle];
        Assert.Equal((DefGuild, AtkGuild, "Blue", "Red"), (c.DefGuildId, c.AtkGuildId, c.DefName, c.AtkName));
        Assert.Equal(N, c.DefCountry);                                                   // not the recompute's C
        Assert.Equal(7u, c.Points[DefGuild]);                                                      // the points still follow the world
        await h.Service.DispatchWorldAsync(CastleEnable(4));
        Assert.Equal(DefGuild, Assert.Single(store.Journal).Value.Settlement.Guild);               // 2300 against 2100, not against guild 99
        Assert.Equal(AtkGuild, store.Journal.Values.Single().Settlement.LoseGuild);
    }

    [Fact]
    public async Task TheResumedWarsResultDoesNotAddASecondWeekWhenTheWorldsConnectMovedTheNextWar()
    {
        var (_, store) = await RunningWar();
        var h = await Restart(store, later: 600);
        var c = h.Service.Territories[Castle];
        long atRestore = c.NextDefend;
        await h.Service.DispatchWorldAsync(WorldConnect());                                        // the real connect path sets NextDefend from the clock
        long next = c.NextDefend;
        Assert.NotEqual(atRestore, next);
        await h.Service.DispatchWorldAsync(CastleEnable(4));
        await h.Service.DispatchWorldAsync(Echo(h.World.Last(Msg.MW_CASTLEOCCUPY_ACK)!));
        Assert.Equal(next, c.NextDefend);
        Assert.Equal(DefGuild, c.Guild);
    }

    [Fact]
    public async Task TheResumedWarsResultAddsItsWeekWhenTheNextWarWasNeverMoved()
    {
        var (_, store) = await RunningWar();
        var h = await Restart(store, later: 600);                                                  // no world state: NextDefend stays the war's own date
        var c = h.Service.Territories[Castle];
        long own = c.NextDefend;
        await h.Service.DispatchWorldAsync(CastleEnable(4));
        await h.Service.DispatchWorldAsync(Echo(h.World.Last(Msg.MW_CASTLEOCCUPY_ACK)!));
        Assert.Equal(own + 7 * 86400, c.NextDefend);
    }

    [Fact]
    public async Task AWarSavedAsOverIsSettledFromItsSavedRecipientsAndEnd()
    {
        var store = new HeldTerritoryStore(0) { RecordFault = () => new IOException("the connection dropped") };
        var (first, _) = await RunningWar(store);
        var id = War(first).Id;
        await first.Service.DispatchWorldAsync(CastleEnable(4));                                   // ends with Ann (the winners' chief) in the castle; step 1 never commits
        await first.Service.CastleWarWritesAsync();
        Assert.Empty(store.Journal);
        store.RecordFault = null;

        var h = await Restart(store, later: 5);                                                    // nobody is in the castle now
        Assert.Equal((byte)4, h.Service.Territories[Castle].Status);                               // already over: peace
        await Ticks(h, 2);
        var s = Assert.Single(store.Journal).Value.Settlement;
        Assert.Equal(id, s.Id);
        Assert.Equal(DefGuild, s.Guild);
        Assert.Equal([1u], s.StatExpChars);                                                        // the winners of the real end
        Assert.Equal(1, s.Letters.Count(l => l.CharId == 1));
        Assert.Equal(1, store.Applies);
    }

    [Fact]
    public async Task AFailedFinalSnapshotResumesTheLastPeriodicOneAndEndsOnce()
    {
        var (first, store) = await RunningWar();
        var id = War(first).Id;
        store.FailWarWrites = true;
        store.RecordFault = () => new IOException("the connection dropped");
        await first.Service.DispatchWorldAsync(CastleEnable(4));
        await first.Service.CastleWarWritesAsync();
        store.FailWarWrites = false; store.RecordFault = null;
        Assert.Equal(id, store.Wars[Castle].WarId);                                                // the earlier snapshot is what is left

        var h = await Restart(store, later: 4000);
        await Ticks(h, 2);
        var settled = Assert.Single(store.Journal);
        Assert.Equal((id, DefGuild), (settled.Key, settled.Value.Settlement.Guild));
    }

    [Fact]
    public async Task ASnapshotWithMissingPartsIsRefusedBeforeTheCastleIsTouched()
    {
        var store = new HeldTerritoryStore(0);
        store.Wars[Castle] = new((ushort)Castle, Guid.NewGuid(), Now() + 600,
            "{\"DefGuild\":10,\"AtkGuild\":20,\"DefName\":\"Blue\",\"AtkName\":\"Red\",\"DefPower\":5,\"AtkPower\":6,\"OpenedGates\":null,\"Records\":null}");
        var h = await Restart(store, later: 0);                                                    // must not throw
        var c = h.Service.Territories[Castle];
        Assert.Equal((0u, 0u, 0L), (c.DefGuildId, c.AtkGuildId, War(h).EndMs));
        Assert.NotEqual((byte)1, c.Status);
        Assert.Empty(c.Records);
    }

    [Fact]
    public async Task AnOpenedGateStaysOpenAndItsGatekeeperIsNotBroughtBack()
    {
        var (first, store) = await RunningWar(chart: WithGateSwitches());
        first.State.FindSwitch(1, Map, 295)!.Opened = true;                                        // the left gatekeeper fell
        await Ticks(first, 5);
        await first.Service.CastleWarWritesAsync();

        var h = await Restart(store, later: 60, WithGateSwitches());
        Assert.True(h.State.FindSwitch(1, Map, 295)!.Opened);
        Assert.False(h.State.FindSwitch(1, Map, 301)!.Opened);
        Assert.False(h.State.FindSwitch(1, Map, 302)!.Opened);
        Assert.Null(h.State.FindMonster(Monster.MakeId(GateL, 1, 0)));
        Assert.NotNull(h.State.FindMonster(Monster.MakeId(GateC, 1, 0)));
    }

    [Fact]
    public async Task AGracefulShutdownSavesTheWarAsItStands()
    {
        var (h, store) = await RunningWar();
        War(h).DefPower = 2222;                                                                    // changed since the last snapshot
        int writes = store.WarWrites;
        await h.Service.FlushCastleWarsAsync();
        Assert.Equal(writes + 1, store.WarWrites);
        var again = await Restart(store, later: 60);
        Assert.Equal(2222u, War(again).DefPower);
    }

    private static byte[] GuildLeave(uint charId, uint key, string name, byte reason) => World(Msg.MW_GUILDLEAVE_REQ, w =>
    {
        w.WriteUInt32(charId); w.WriteUInt32(key); w.WriteString(name); w.WriteByte(reason); w.WriteUInt32(0);
    });

    [Fact]
    public async Task AWorldRecomputeThatNamesNoGuildDoesNotDropASideOfARunningWar()
    {
        var (h, store) = await RunningWar();
        await h.Service.DispatchWorldAsync(WarInfo(0, 0));                                         // a tie flip or a failed guild load: nobody selected
        var c = h.Service.Territories[Castle];
        Assert.Equal((DefGuild, AtkGuild), (c.DefGuildId, c.AtkGuildId));
        await h.Service.DispatchWorldAsync(CastleEnable(4));
        Assert.Equal(DefGuild, Assert.Single(store.Journal).Value.Settlement.Guild);
    }

    [Fact]
    public async Task AnExtinctGuildDropsItsSideOfARunningWar_AndTheSnapshotFollows()
    {
        var (h, store) = await RunningWar();
        await h.Service.DispatchWorldAsync(GuildLeave(1, 1, "Ann", 14));                           // GUILD_LEAVE_DISORGANIZATION: the defending guild was extinct
        var c = h.Service.Territories[Castle];
        Assert.Equal((0u, "", AtkGuild), (c.DefGuildId, c.DefName, c.AtkGuildId));
        await h.Service.CastleWarWritesAsync();
        Assert.Contains("\"DefGuild\":0", store.Wars[Castle].Payload);                             // a crash resumes it as it is now
        await h.Service.DispatchWorldAsync(CastleEnable(4));
        Assert.Equal(AtkGuild, Assert.Single(store.Journal).Value.Settlement.Guild);               // 2300 against 2100 does not save a defender that is gone
    }

    [Fact]
    public async Task AWarWithBothSidesGoneIsStillSnapshotted()
    {
        var (h, store) = await RunningWar();
        await h.Service.DispatchWorldAsync(GuildLeave(1, 1, "Ann", 14));
        await h.Service.DispatchWorldAsync(GuildLeave(2, 2, "Bob", 14));
        await h.Service.CastleWarWritesAsync();
        Assert.Contains("\"DefGuild\":0,\"AtkGuild\":0", store.Wars[Castle].Payload);
        var again = await Restart(store, later: 60);
        await Ticks(again, 2);
        Assert.Equal(0u, Assert.Single(store.Journal).Value.Settlement.Guild);                     // the guild-0 rule: nobody wins (the live proc then returns 1 for an owned castle, see PORT_STATUS)
        Assert.Equal((byte)4, again.Service.Territories[Castle].Status);                           // peace
        Assert.Equal(0, War(again).EndMs);
        Assert.Empty(store.Wars);
    }

    [Fact]
    public async Task ASavedAsOverWarWithASideGoneIsSettledFromItsSavedEnd()
    {
        var store = new HeldTerritoryStore(0); store.Release.TrySetResult();
        var id = Guid.NewGuid();
        store.Wars[Castle] = new((ushort)Castle, id, Now() - 5, ValidWar(0, 20,
            "\"End\":{\"Type\":1,\"Win\":20,\"Rewardees\":[{\"CharId\":7,\"Name\":\"Gus\",\"Chief\":true,\"Member\":true}],\"StatExpChars\":[7]}"));
        var h = await Restart(store, later: 0);
        await Ticks(h, 2);
        var s = Assert.Single(store.Journal).Value.Settlement;
        Assert.Equal(id, s.Id);
        Assert.Equal(AtkGuild, s.Guild);
        Assert.Equal([7u], s.StatExpChars);                                                        // not the empty list a start-up end would pick
        Assert.Equal(1, s.Letters.Count(l => l.CharId == 7));
    }

    [Fact]
    public async Task AResumedWarWhoseSideIsGoneEndsAtOnceUnderItsId()
    {
        var store = new HeldTerritoryStore(0); store.Release.TrySetResult();
        var id = Guid.NewGuid();
        store.Wars[Castle] = new((ushort)Castle, id, Now() + 600, ValidWar(0, 20, "\"End\":null"));
        var h = await Restart(store, later: 0);
        await Ticks(h, 2);
        var s = Assert.Single(store.Journal);
        Assert.Equal((id, AtkGuild), (s.Key, s.Value.Settlement.Guild));
        Assert.Equal(1, store.Applies);                                                            // settled once
        Assert.Equal((byte)4, h.Service.Territories[Castle].Status);
        Assert.Equal(0, War(h).EndMs);
        Assert.Empty(store.Wars);
    }

    private static string ValidWar(uint def, uint atk, string tail, string records = "[]")
        => $"{{\"DefGuild\":{def},\"AtkGuild\":{atk},\"DefName\":\"Blue\",\"AtkName\":\"Red\",\"DefCountry\":3,\"DPoint\":0,\"CPoint\":0,\"DefPower\":5,\"AtkPower\":6,\"DefKill\":0,\"AtkKill\":0,\"OpenedGates\":[],\"Records\":{records},{tail}}}";

    [Theory]
    [InlineData("\"End\":{\"Type\":1,\"Win\":10,\"Rewardees\":null,\"StatExpChars\":[]}", "[]")]
    [InlineData("\"End\":{\"Type\":1,\"Win\":10,\"Rewardees\":[],\"StatExpChars\":null}", "[]")]
    [InlineData("\"End\":{\"Type\":1,\"Win\":10,\"Rewardees\":[{\"CharId\":1,\"Chief\":true,\"Member\":true}],\"StatExpChars\":[]}", "[]")]
    [InlineData("\"End\":null", "[{\"Guild\":10,\"Char\":1,\"Kills\":1,\"Deaths\":0,\"Gain\":null}]")]
    [InlineData("\"End\":{\"Type\":1,\"Win\":99,\"Rewardees\":[],\"StatExpChars\":[]}", "[]")]
    public async Task EachMissingPartOfASnapshotRefusesItBeforeTheCastleIsTouched(string tail, string records)
    {
        var store = new HeldTerritoryStore(0); store.Release.TrySetResult();
        store.Wars[Castle] = new((ushort)Castle, Guid.NewGuid(), Now() - 600, ValidWar(DefGuild, AtkGuild, tail, records));   // expired: a resumed one would settle
        var h = await Restart(store, later: 0);                                                    // must not throw
        var c = h.Service.Territories[Castle];
        Assert.Equal((0u, 0u, 0L), (c.DefGuildId, c.AtkGuildId, War(h).EndMs));
        await Ticks(h, 2);
        Assert.Empty(store.Journal);
    }

    [Fact]
    public async Task AWarSavedAsOverStillBringsThePeaceNewsWhenTheWorldsAlarmComes()
    {
        var store = new HeldTerritoryStore(0) { RecordFault = () => new IOException("the connection dropped") };
        var (first, _) = await RunningWar(store);
        await first.Service.DispatchWorldAsync(CastleEnable(4));
        await first.Service.CastleWarWritesAsync();
        store.RecordFault = null;
        var h = await Restart(store, later: 5);
        var ch = new FakeClientChannel();
        var s = new ClientSession(ch) { CharId = 9, Key = 19, IsMain = true, EntryValidated = true, Channel = 1, State = EnterState.InGame,
            Char = new Character { CharId = 9, Name = "Zed", Hp = 100, MaxHp = 100, MapId = 100 } };
        h.State.Register(s); h.State.EnterWorld(s);
        await h.Service.DispatchWorldAsync(CastleEnable(4));
        Assert.Equal((byte)15, new PacketReader(ch.Last(Msg.CS_SYSTEMMSG_ACK)!).ReadByte());       // SM_CASTLE_PEACE
    }

    private const ushort Castle = 4, Map = 801, MonId = 500, AttrId = 900, Fort = 1;
    private const ushort GateL = 29937, GateR = 29938, GateC = 29939;
    private const uint DefGuild = 10, AtkGuild = 20, Owner = 2640;
    private const byte D = 0, C = 1, N = 3, CampDefend = 1, CampAttack = 2;

    private static TemplateStore Store()
    {
        var t = new TemplateStore { Rate1st = 1.0f };
        t.Classes[0] = new StatSeed(1, 1, 1, 1, 1, 1);
        t.Races[0] = new StatSeed(1, 1, 1, 1, 1, 1);
        t.Formulas[5] = new FormulaRow(10, 0f, 0f);                       // FTYPE_AL
        t.MonsterTemplates[MonId] = new MonsterTemplate(MonId, 5, AttrId);
        t.MonAttrs[TemplateStore.MonAttrKey(AttrId, 5)] = new MonAttrRow(AttrId, 5, 10, 50, 0);
        foreach (var id in new[] { GateL, GateR, GateC })
            t.MonsterSpawns.Add(new MonsterSpawnDef(new MonSpawnRow(id, Map, 100, 0, 100, 0, N, 1, 0, 100, 0, 30_000, 1, LocalId: Castle),
                new List<MapMonRow> { new(id, MonId, 0, 0, 100) }));
        t.BattleZones[Castle] = new BattleZone(Castle, "Chesed", Map, 0, 0, GateL, GateR, GateC, 295, 301, 302, 0, 0, 0, 0, 0, 0,
            0, 0, 0, 0, 0, 0, 0);
        t.BattleZones[Fort] = new BattleZone(Fort, "Moswood", 0, Castle, 25001, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        t.Territories.Add(new TerritoryRow(LocalType.Castle, Castle, C, Owner, "Owners", 0, 0, "", 0));
        t.Territories.Add(new TerritoryRow(LocalType.Occupation, Fort, D, 0, "", 0, 0, "", 0));
        t.LocalOccupy.Add(new LocalOccupyRow(Fort, 2, 77, 1));
        for (ushort i = 1; i <= 4; i++) t.GodTowers.Add(new GodTowerRow(i, Map, 100 + i, 0, 100));
        t.GodBallSpots.Add(new GodBallSpotRow(1, CampDefend, Map, 100, 0, 100));
        t.GodBallSpots.Add(new GodBallSpotRow(2, CampDefend, Map, 101, 0, 100));
        t.GodBallSpots.Add(new GodBallSpotRow(3, CampAttack, Map, 102, 0, 100));
        t.GodBallSpots.Add(new GodBallSpotRow(4, CampAttack, Map, 103, 0, 100));
        t.Items[18044] = new ItemTemplate(18044, 0, new float[4], Type: 7);   // the consolation reward
        t.LevelPvPoint[19] = 14;
        t.PvPointKill[(1, 2)] = (80, 20);
        t.LocalPvPoints[(Castle, 2, 6)] = (1770, 900);                     // WIN
        t.LocalPvPoints[(Castle, 2, 7)] = (500, 0);                        // DEFEND
        return t;
    }

    private static byte[] World(ushort id, Action<PacketWriter> body) { var w = new PacketWriter(id); body(w); return w.ToArray(); }
    private static byte[] CastleEnable(byte status, uint second = 2700) => World(Msg.MW_CASTLEENABLE_REQ, w => { w.WriteByte(status); w.WriteUInt32(second); });
    private static byte[] Sides(uint def, uint atk) => World(Msg.MW_CASTLEGUILDCHG_REQ, w =>
    {
        w.WriteUInt16(Castle); w.WriteUInt32(def); w.WriteString("Blue"); w.WriteUInt32(atk); w.WriteString("Red");
        w.WriteInt64(DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 86400);
    });
    private static byte[] Cs(ushort id, Action<PacketWriter> body) { var w = new PacketWriter(id); body(w); return w.ToArray(); }

    /// <summary>A (the defenders' chief) and B (an attacker) in the castle, signed up.</summary>
    private static async Task<(MapTestHarness h, ClientSession a, FakeClientChannel ca, ClientSession b, FakeClientChannel cb)> Setup(bool sides = true, TemplateStore? chart = null)
    {
        var h = new MapTestHarness(chart ?? Store());
        h.Service.InitTerritories();
        h.Service.InitSwitches();
        var (a, ca) = await h.EnterAsync(1, 1, 1, x: 100, z: 100, name: "Ann", preSeeded: new Character { CharId = 1, Name = "Ann", Level = 19, MaxHp = 100, Hp = 100 });
        var (b, cb) = await h.EnterAsync(2, 2, 2, x: 101, z: 100, name: "Bob", preSeeded: new Character { CharId = 2, Name = "Bob", Level = 19, MaxHp = 100, Hp = 100 });
        foreach (var (s, guild, camp, country) in new[] { (a, DefGuild, CampDefend, D), (b, AtkGuild, CampAttack, C) })
        {
            var ch = s.Char!;
            (ch.MapId, ch.GuildId, ch.Castle, ch.Camp, ch.Country, ch.AidCountry, ch.Level) = (Map, guild, Castle, camp, country, N, 19);
        }
        a.Char!.GuildDuty = 2;                                              // GUILD_DUTY_CHIEF
        if (sides) await h.Service.DispatchWorldAsync(Sides(DefGuild, AtkGuild));
        h.Service.Territories[Fort].NextDefend = long.MaxValue;              // its forts' wars come after: signing up is open
        h.Service.CombatRng = new Random(1);
        ca.Clear(); cb.Clear(); h.World.Clear();
        return (h, a, ca, b, cb);
    }

    private static CastleWar War(MapTestHarness h) => h.Service.Territories[Castle].War!;

    private static async Task Ticks(MapTestHarness h, int n) { for (int i = 0; i < n; i++) await h.Service.OnTimerAsync(); }

    private static (byte Type, uint Win) EndWar(FakeClientChannel c)
    {
        var r = new PacketReader(c.Last(Msg.CS_ENDWAR_ACK)!);
        return (r.ReadByte(), r.ReadUInt32());
    }

    [Fact]
    public async Task WithoutBothGuilds_TheWarEndsAtOnce_AndNothingIsSaved()
    {
        var (h, _, ca, _, _) = await Setup(sides: false);

        await h.Service.DispatchWorldAsync(CastleEnable(1));

        Assert.Equal(((byte)3 /* WIN_NOWAR */, 0u), EndWar(ca));
        Assert.Null(h.World.Last(Msg.MW_CASTLEOCCUPY_ACK));                // taken by no guild: the proc refuses
        var c = h.Service.Territories[Castle];
        Assert.False(c.CanBattle);
        Assert.Equal((byte)4, c.Status);
    }

    [Fact]
    public async Task AtWar_TheGatekeepersComeOut_AndEachSideGetsTwoGodBalls()
    {
        var (h, _, ca, _, _) = await Setup();

        await h.Service.DispatchWorldAsync(CastleEnable(1));

        Assert.NotNull(h.State.FindMonster(Monster.MakeId(GateC, 1, 0)));
        Assert.Equal(new ushort[] { 1, 2, 5, 6 }, War(h).Balls.Keys.ToArray());   // defence 1..4, attack 5..8
        Assert.Equal(4, ca.WithId(Msg.CS_ADDGODBALL_ACK).Count());
        Assert.Equal((2200u, 2200u), (War(h).DefPower, War(h).AtkPower));         // 1800 + half of the 800 forts' bonus each
    }

    [Fact]
    public async Task AMountedBall_MovesThePowerEverySecond_AndAFreshOneComesOut()
    {
        var (h, a, _, _, cb) = await Setup();
        await h.Service.DispatchWorldAsync(CastleEnable(1));

        await h.Service.DispatchClientAsync(a, Cs(Msg.CS_TAKEGODBALL_REQ, w => w.WriteUInt16(1)));
        await h.Service.DispatchClientAsync(a, Cs(Msg.CS_MOUNTGODBALL_REQ, w => w.WriteUInt16(1)));
        await Ticks(h, 1);

        Assert.True(cb.Has(Msg.CS_TAKEGODBALL_ACK));
        Assert.True(cb.Has(Msg.CS_MOUNTGODBALL_ACK));
        Assert.Equal((ushort)1, War(h).Towers[1].Ball!.Id);
        Assert.Equal((2201u, 2199u), (War(h).DefPower, War(h).AtkPower));
        var r = new PacketReader(cb.Last(Msg.CS_BALANCEOFPOWER_ACK)!);
        Assert.InRange(r.ReadFloat(), 50.0f, 50.1f);

        await Ticks(h, 15);
        Assert.Equal(2, War(h).Balls.Values.Count(x => x.Camp == CampDefend));   // a fresh defence ball
    }

    [Fact]
    public async Task ACarrierKnocksTheOtherSidesBallOff_ItGoesBackToItsSpotLater()
    {
        var (h, a, ca, b, _) = await Setup();
        await h.Service.DispatchWorldAsync(CastleEnable(1));
        await h.Service.DispatchClientAsync(a, Cs(Msg.CS_TAKEGODBALL_REQ, w => w.WriteUInt16(1)));
        await h.Service.DispatchClientAsync(a, Cs(Msg.CS_MOUNTGODBALL_REQ, w => w.WriteUInt16(1)));
        await h.Service.DispatchClientAsync(b, Cs(Msg.CS_TAKEGODBALL_REQ, w => w.WriteUInt16(5)));

        await h.Service.DispatchClientAsync(b, Cs(Msg.CS_DEMOUNTGODBALL_REQ, w => w.WriteUInt16(1)));

        Assert.Null(War(h).Towers[1].Ball);
        Assert.True(ca.Has(Msg.CS_DEMOUNTGODBALL_ACK));
        await Ticks(h, 15);
        Assert.True(War(h).Balls[1].Ground);
    }

    [Fact]
    public async Task OneMayNotTakeTheOtherGuildsBall()
    {
        var (h, a, _, _, _) = await Setup();
        await h.Service.DispatchWorldAsync(CastleEnable(1));

        await h.Service.DispatchClientAsync(a, Cs(Msg.CS_TAKEGODBALL_REQ, w => w.WriteUInt16(5)));

        Assert.Equal((ushort)0, a.Char!.GodBall);
    }

    [Fact]
    public async Task ACarrierLeaving_DropsTheBallWhereItStood()
    {
        var (h, a, _, _, cb) = await Setup();
        await h.Service.DispatchWorldAsync(CastleEnable(1));
        await h.Service.DispatchClientAsync(a, Cs(Msg.CS_TAKEGODBALL_REQ, w => w.WriteUInt16(1)));
        cb.Clear();

        h.Service.OnClientDisconnect(a);

        var ball = War(h).Balls[1];
        Assert.True(ball.Ground);
        Assert.Equal("", ball.Owner);
        Assert.True(cb.Has(Msg.CS_REMOVEGODBALL_ACK));
        Assert.True(cb.Has(Msg.CS_ADDGODBALL_ACK));
    }

    [Fact]
    public async Task ADeathInTheCastleAtWar_IsAKillPointForTheOtherSide()
    {
        var (h, a, _, b, _) = await Setup();
        await h.Service.DispatchWorldAsync(CastleEnable(1));
        a.Char!.Hp = 5;

        for (int i = 0; i < 5 && a.Char.Hp > 0; i++)
            await h.CastAndHitAsync(b, MapTestHarness.DefendReq(b.CharId, a.CharId, attackType: 1, targetType: 1));

        Assert.Equal((ushort)1, War(h).AtkKillPoint);
    }

    [Fact]
    public async Task ASideOutOfPower_Loses()
    {
        var (h, a, ca, _, _) = await Setup();
        await h.Service.DispatchWorldAsync(CastleEnable(1));
        await h.Service.DispatchClientAsync(a, Cs(Msg.CS_TAKEGODBALL_REQ, w => w.WriteUInt16(1)));
        await h.Service.DispatchClientAsync(a, Cs(Msg.CS_MOUNTGODBALL_REQ, w => w.WriteUInt16(1)));
        War(h).AtkPower = 1;

        await Ticks(h, 1);

        Assert.Equal(((byte)2 /* WIN_POWER */, DefGuild), EndWar(ca));
        var r = new PacketReader(h.World.Last(Msg.MW_CASTLEOCCUPY_ACK)!);
        Assert.Equal(((byte)1, Castle, DefGuild, D, AtkGuild), (r.ReadByte(), r.ReadUInt16(), r.ReadUInt32(), r.ReadByte(), r.ReadUInt32()));
        Assert.Empty(War(h).Balls);
        Assert.Equal((ushort)0, a.Char!.GodBall);
    }

    [Fact]
    public async Task WhenTimeRunsOut_TheStrongerSideWins()
    {
        var (h, _, ca, _, _) = await Setup();
        await h.Service.DispatchWorldAsync(CastleEnable(1));
        War(h).AtkPower = 3000;

        await h.Service.DispatchWorldAsync(CastleEnable(4));

        Assert.Equal(((byte)1 /* WIN_TIME */, AtkGuild), EndWar(ca));
    }

    [Fact]
    public async Task TheWorldsResult_NewOwner_FortsWeekWiped_NewsAndGuildPoints()
    {
        var (h, _, ca, _, _) = await Setup();

        await h.Service.DispatchWorldAsync(World(Msg.MW_CASTLEOCCUPY_REQ, w =>
        {
            w.WriteByte(1); w.WriteUInt16(Castle); w.WriteUInt32(AtkGuild); w.WriteByte(C); w.WriteString("Red"); w.WriteRaw(Guid.NewGuid().ToByteArray());
        }));

        var c = h.Service.Territories[Castle];
        Assert.Equal((AtkGuild, C, "Red", 0u, 0u), (c.Guild, c.Country, c.GuildName, c.DefGuildId, c.AtkGuildId));
        Assert.Equal(0u, h.Service.Territories[Fort].OccupyGuild[1]);
        var r = new PacketReader(ca.Last(Msg.CS_SYSTEMMSG_ACK)!);
        Assert.Equal(((byte)16 /* SM_CASTLE_END */, "Chesed", "Red"), (r.ReadByte(), r.ReadString(), r.ReadString()));
        var g = new PacketReader(h.World.Last(Msg.MW_GAINPVPPOINT_ACK)!);
        Assert.Equal(((byte)1, AtkGuild, 1770u), (g.ReadByte(), g.ReadUInt32(), g.ReadUInt32()));
    }

    [Fact]
    public async Task TheChiefSignsAMemberUp_ForItsSide()
    {
        var (h, a, ca, b, cb) = await Setup();

        await h.Service.DispatchClientAsync(a, Cs(Msg.CS_CASTLEAPPLY_REQ, w => { w.WriteUInt16(Castle); w.WriteUInt32(7); }));
        await h.Service.DispatchClientAsync(b, Cs(Msg.CS_CASTLEAPPLY_REQ, w => { w.WriteUInt16(Castle); w.WriteUInt32(8); }));   // not a chief

        var r = new PacketReader(h.World.Last(Msg.MW_CASTLEAPPLY_ACK)!);
        Assert.Equal((a.CharId, a.Key, Castle, 7u, CampDefend), (r.ReadUInt32(), r.ReadUInt32(), r.ReadUInt16(), r.ReadUInt32(), r.ReadByte()));
        Assert.Single(h.World.WithId(Msg.MW_CASTLEAPPLY_ACK));

        a.Char!.GuildId = 99;                                               // a guild out of this war
        await h.Service.DispatchClientAsync(a, Cs(Msg.CS_CASTLEAPPLY_REQ, w => { w.WriteUInt16(Castle); w.WriteUInt32(7); }));
        Assert.Equal((byte)4 /* CBS_CANTAPPLY */, new PacketReader(ca.Last(Msg.CS_CASTLEAPPLY_ACK)!).ReadByte());
    }

    [Fact]
    public async Task TheWorldsAnswer_GivesTheChiefItsCastleAndCamp()
    {
        var (h, a, ca, _, _) = await Setup();
        a.Char!.Castle = 0; a.Char.Camp = 0;

        await h.Service.DispatchWorldAsync(World(Msg.MW_CASTLEAPPLY_REQ, w =>
        {
            w.WriteUInt32(a.CharId); w.WriteUInt32(a.Key); w.WriteByte(0); w.WriteUInt16(Castle); w.WriteUInt32(a.CharId); w.WriteByte(CampDefend);
        }));

        Assert.Equal((Castle, CampDefend), (a.Char.Castle, a.Char.Camp));
        Assert.True(ca.Has(Msg.CS_CASTLEAPPLY_ACK));
    }
}
