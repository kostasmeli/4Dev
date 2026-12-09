using TWorld.Data;
using TWorld.Protocol;
using TWorld.Server.World;
using Xunit;

namespace TWorld.Server.Tests;

/// <summary>Issue #79: the timer awaits an expiry, so the world loop (which runs the next packet only after the tick)
/// never handles a renewal while the expiry is half done. The test host has no such loop, so each test plays it: the packet
/// is sent only once the timer call has returned.</summary>
public class TacticsExpiryRaceTests
{
    /// <summary>Completes every call at once except the first call of <c>hold</c>, which waits for <see cref="Release"/>.
    /// <see cref="Events"/> lists the calls in the order they finished.</summary>
    private sealed class HeldStore(string hold) : IGuildTacticsStore
    {
        private readonly TaskCompletionSource _release = new();
        private bool _held;
        public readonly TaskCompletionSource Reached = new();
        public readonly List<string> Events = [];
        public void Release() => _release.SetResult();

        private async Task Done(string what)
        {
            if (what == hold && !_held) { _held = true; Reached.SetResult(); await _release.Task; }
            lock (Events) Events.Add(what);
        }
        public Task HireTacticsAsync(GuildTacticsHire hire, CancellationToken ct = default) => Done("hire");
        public Task SaveGuildPointRewardAsync(uint guildId, uint point, string name, uint total, uint useable, CancellationToken ct = default) => Done("pointReward");
        public async Task<uint> TacticsDelAsync(uint charId, CancellationToken ct = default) { await Done("tacticsDel"); return 0; }
        public Task WantedDelAsync(uint guildId, CancellationToken ct = default) => Done("wantedDel");
        public Task TacticsWantedDelAsync(uint id, CancellationToken ct = default) => Done("tacticsWantedDel");
    }

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    [Theory]
    [InlineData("pointReward")]
    [InlineData("tacticsDel")]
    public async Task ExpiryHeldInPersistence_RenewalWaitsForIt_AndTheRenewedContractSurvives(string hold)
    {
        await using var host = new WorldTestHost(); using var client = await host.ConnectAsync();
        CastleTests.Connect(client);
        CastleTests.EnterChar(client, 30, 11);
        CastleTests.EnterChar(client, 31, 22);
        var chief = host.State.Characters[30]; var merc = host.State.Characters[31];
        chief.Name = "Chief"; merc.Name = "Merc";
        host.State.CharactersByName["Chief"] = chief; host.State.CharactersByName["Merc"] = merc;
        var guild = new Guild
        {
            Id = 10, Chief = 30, Name = "Knights", Country = (byte)Contry.Craxion, LevelChart = new GuildLevel { TacticsCnt = 2 },
            PvPUseablePoint = 100, PvPTotalPoint = 100, PvPMonthPoint = 100, Gold = 1, Silver = 50, Cooper = 7,
        };
        guild.Members[30] = new GuildMember { CharId = 30, OnlineChar = chief };
        host.State.Guilds[10] = guild; chief.Guild = guild;
        guild.Tactics[31] = new TacticsMember { CharId = 31, Name = "Merc", Level = 20, RewardPoint = 5, RewardMoney = 100, Day = 1, EndTime = 1000, OnlineChar = merc };
        host.State.CharTactics[31] = 10;
        host.State.Expired.Add(new ExpiredBuf((byte)ExpiredType.GuildTactics, 1000, 10, 31));
        var store = new HeldStore(hold); host.Service.GuildTacticsStore = store;

        var loop = Task.Run(async () =>
        {
            await host.Service.OnTimerAsync();       // the world loop reads the renewal only after the tick returned
            client.Send(new PacketWriter(Msg.MW_GUILDTACTICSANSWER_ACK).WriteUInt32(31).WriteUInt32(22)
                .WriteByte(Ask.Yes).WriteString("Chief").WriteByte(3).WriteUInt32(40).WriteUInt32(0).WriteUInt32(20).WriteUInt32(5));
        });
        await store.Reached.Task.WaitAsync(Wait);
        await Task.Delay(400);                        // before the fix the tick has returned and the renewal runs now
        store.Release();
        await loop.WaitAsync(Wait);
        for (int i = 0; i < 100 && !store.Events.Contains("hire"); i++) await Task.Delay(50);
        await Task.Delay(200);

        Assert.Equal("hire", store.Events[^1]);       // the expiry's writes all landed before the hire row
        Assert.Single(store.Events, e => e == "pointReward");   // the old contract was paid once
        Assert.True(guild.Tactics.TryGetValue(31, out var renewed));
        Assert.True(renewed.EndTime > 1000 + 86400L);
        Assert.Equal(10u, host.State.CharTactics[31]);
        Assert.Contains(host.State.Expired, e => e.Type == (byte)ExpiredType.GuildTactics && e.Value2 == 31 && e.TimeExpired == renewed.EndTime);
    }

    [Theory]
    [InlineData("wantedDel")]
    [InlineData("tacticsWantedDel")]
    public async Task WantedExpiry_IsAwaitedByTheTimer(string hold)
    {
        await using var host = new WorldTestHost();
        host.State.GuildWanted[10] = new GuildWanted { GuildId = 10 };
        host.State.TacticsWanted[7] = new GuildTacticsWanted { Id = 7, GuildId = 10 };
        var type = hold == "wantedDel" ? ExpiredType.GuildWanted : ExpiredType.GuildTacticsWanted;
        host.State.Expired.Add(new ExpiredBuf((byte)type, 1000, 10, hold == "wantedDel" ? 0u : 7u));
        var store = new HeldStore(hold); host.Service.GuildTacticsStore = store;

        var timer = host.Service.OnTimerAsync();
        await store.Reached.Task.WaitAsync(Wait);
        Assert.False(timer.IsCompleted);              // before the fix the tick did not wait for the expiry
        store.Release();
        await timer.WaitAsync(Wait);
        Assert.Equal([hold], store.Events);
        Assert.Equal(hold != "wantedDel", host.State.GuildWanted.ContainsKey(10));
        Assert.Equal(hold == "wantedDel", host.State.TacticsWanted.ContainsKey(7));
    }
}
