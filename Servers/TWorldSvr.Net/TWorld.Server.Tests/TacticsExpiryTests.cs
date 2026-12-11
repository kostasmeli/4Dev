using TWorld.Protocol;
using TWorld.Server.World;
using Xunit;

namespace TWorld.Server.Tests;

/// <summary>Issue #69: contracts that ran out while the world was down are queued for expiry when the first map
/// connects (C++ OnMW_CONNECT_ACK bInitExpired), so the pay mail has a map to go through. No DB.</summary>
public class TacticsExpiryTests
{
    private static void Connect(TcpTestClient client, byte serverId)
    {
        var c = new PacketWriter(Msg.MW_CONNECT_ACK);
        c.WriteUInt16((ushort)((4 << 8) | serverId)); c.WriteByte(1); c.WriteByte(1);   // the default channel
        client.Send(c);
    }

    private static async Task WaitServersAsync(WorldTestHost host, int count)
    {
        await host.SettleAsync();   // the whole registration, not just the map entering Servers: the first map also queues the expiries
        Assert.Equal(count, host.State.Servers.Count);
    }

    private static int CountPosts(TcpTestClient client)
    {
        int posts = 0;
        try { while (true) if (client.Receive(TimeSpan.FromMilliseconds(300)).Id == Msg.MW_WORLDPOSTSEND_REQ) posts++; }
        catch (IOException) { }
        return posts;
    }

    [Fact]
    public async Task ContractExpiredWhileDown_IsKeptUntilAMapConnects_ThenPaidOnce()
    {
        await using var host = new WorldTestHost();
        var guild = new Guild { Id = 10, Chief = 30, Name = "Knights" };
        guild.Members[30] = new GuildMember { CharId = 30, Name = "Chief" };
        guild.Tactics[31] = new TacticsMember { CharId = 31, Name = "Merc", RewardPoint = 5, RewardMoney = 100, EndTime = 1 };
        host.State.Guilds[10] = guild;
        host.State.CharTactics[31] = 10;

        await host.Service.OnTimerAsync();
        Assert.True(guild.Tactics.ContainsKey(31));          // no map yet: nothing is queued, nothing is deleted

        using var first = await host.ConnectAsync();
        Connect(first, 1);
        await WaitServersAsync(host, 1);
        await host.Service.OnTimerAsync();
        Assert.False(guild.Tactics.ContainsKey(31));
        Assert.Equal(1, CountPosts(first));

        using var second = await host.ConnectAsync();         // a later map must not queue the initial expiries again
        guild.Tactics[31] = new TacticsMember { CharId = 31, Name = "Merc", EndTime = 1 };
        Connect(second, 2);
        await WaitServersAsync(host, 2);
        await host.Service.OnTimerAsync();
        Assert.True(guild.Tactics.ContainsKey(31));
    }
}
