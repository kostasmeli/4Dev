using System.Diagnostics;
using System.Net.Sockets;

namespace TBot;

/// <summary>
/// <c>--Bot:Scenario=restart</c> (issue #55): a full MapWorker restart acceptance round trip against the
/// live stack. Phase 1 moves a test backpack item one slot, waits for the tick's journal flush, then the
/// scenario SIGKILLs the mapsvr container (<c>docker kill</c> — no graceful save) while the bot is still
/// online. After `docker compose up -d mapsvr` and the port accepting again, phase 2 logs the same
/// character back in and moves the item again: the second move only works if the restarted server read
/// the journaled move back from SQL. The save fence/queue must drain, and the item must be in the
/// database once, in its final slot, after the phase-2 logout. The item is removed afterwards. The first
/// phase-2 login attempt can race the killed session's cleanup in the World, so Enter is retried.
/// Run from the repository root so `docker compose` finds the compose file.
/// </summary>
public static partial class Scenarios
{
    private const long RestartItemDl = 900_000_077;
    private const ushort RestartItem = 101;
    private const byte RestartFirstSlot = 10;
    private const string RestartContainer = "araz-mapsvr";
    private static readonly TimeSpan RestartSettle = TimeSpan.FromSeconds(60);

    private static async Task<int> RunRestartAsync(BotConfig cfg)
    {
        if (!cfg.ChannelPorts.ContainsKey(1)) { Console.Error.WriteLine("the restart scenario needs --Bot:ChannelPorts:1=<port>"); return 2; }
        if (!File.Exists(Path.Combine(Directory.GetCurrentDirectory(), "docker-compose.yml")))
        { Console.Error.WriteLine("the restart scenario must run from the repository root (docker-compose.yml not found here)"); return 2; }
        var db = new GameDb(cfg.GameConnectionString);
        uint id = await FirstChar(db, cfg.Account);
        try
        {
            await db.ExecAsync("DELETE FROM TITEMTABLE WHERE dlID=@p0", RestartItemDl);
            await db.ExecAsync(@"INSERT INTO TITEMTABLE (dlID, bStorageType, dwStorageID, bOwnerType, dwOwnerID, bItemID, wItemID, bLevel,
                bCount, bGLevel, dwDuraMax, dwDuraCur, bRefineCur, dEndTime, bGradeEffect, bMagic1, bMagic2, bMagic3, bMagic4, bMagic5,
                bMagic6, wValue1, wValue2, wValue3, wValue4, wValue5, wValue6, dwTime1, dwTime2, dwTime3, dwTime4, dwTime5, dwTime6,
                bGem, wMoggItemID)
                VALUES (@p0, 0, 255, 0, @p1, @p2, @p3, 0, 1, 0, 0, 0, 0, '1900-01-01', 0, 0,0,0,0,0,0, 0,0,0,0,0,0, 0,0,0,0,0,0, 0, 0)",
                RestartItemDl, (int)id, (int)RestartFirstSlot, (int)RestartItem);
            await RestartLife(cfg, db, id);
        }
        finally
        {
            string expected = $"slot {RestartFirstSlot + 2}";
            var rows = await ItemRows(db, id);
            bool drained = false;
            for (var end = DateTime.UtcNow + RestartSettle; DateTime.UtcNow < end; rows = await ItemRows(db, id))
            {
                if (rows.Count == 1 && rows[0].Slot == expected && await Pending(db, id) == (0, 0)) { drained = true; break; }
                await Task.Delay(500);
            }
            Check("restart: after the phase-2 logout the character has the item once, in the slot the restarted server moved it to, with fence/queue drained",
                rows.Count == 1 && rows[0].Slot == expected && drained, $"{ItemRowsText(rows)}, expected {expected}, drained={drained}");
            foreach (var row in rows) await db.ExecAsync("DELETE FROM TITEMTABLE WHERE dlID=@p0", row.DlId);
            await db.ExecAsync("DELETE FROM TITEMTABLE WHERE dlID=@p0", RestartItemDl);
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] test item removed");
        }
        return PrintResults();
    }

    private static async Task RestartLife(BotConfig cfg, GameDb db, uint id)
    {
        byte slot = RestartFirstSlot;
        bool killed = false, restarted = false;
        try
        {
            var bot = new Bot(Clone(cfg, cfg.Account, "[R]"));
            try
            {
                bot.Enter();
                Thread.Sleep(1500);
                Check("restart: phase 1 in game on channel 1 (server 1)", bot.Channel == 1 && bot.Port == cfg.ChannelPorts[1],
                    $"channel {bot.Channel}, port {bot.Port}");
                MoveChannelItem(bot, ref slot, "phase 1 (before the kill)");
                // Poll SQL until the tick journal flush applies the move: the kill must land after the
                // move is durable, or phase 2 would correctly not find it.
                var rows = await ItemRows(db, id);
                for (var end = DateTime.UtcNow + TimeSpan.FromSeconds(15); DateTime.UtcNow < end; rows = await ItemRows(db, id))
                {
                    if (rows.Count == 1 && rows[0].Slot == $"slot {RestartFirstSlot + 1}") break;
                    await Task.Delay(500);
                }
                Check("restart: journaled move is in SQL before the kill",
                    rows.Count == 1 && rows[0].Slot == $"slot {RestartFirstSlot + 1}",
                    $"{ItemRowsText(rows)}, pending {await Pending(db, id)}");

                var (killExit, killOut) = await RunDockerAsync("kill", RestartContainer);
                Check("restart: mapsvr container SIGKILLed while the bot was online (docker kill)", killExit == 0, killOut.Trim());
                if (killExit != 0) return;
                killed = true;
                for (var end = DateTime.UtcNow + TimeSpan.FromSeconds(5); DateTime.UtcNow < end && !bot.Closed; await Task.Delay(200)) { }
                Check("restart: the phase-1 bot's connection died with the container", bot.Closed, $"closed={bot.Closed}");
            }
            finally
            {
                try { bot.Dispose(); } catch { /* socket already dead */ }
            }

            var (upExit, upOut) = await RunDockerAsync("compose", "up", "-d", "mapsvr");
            Check("restart: mapsvr started again (docker compose up -d mapsvr)", upExit == 0, upOut.Trim().Split('\n').LastOrDefault() ?? "");
            if (upExit != 0) return;
            restarted = true;

            bool listening = false;
            for (var end = DateTime.UtcNow + TimeSpan.FromSeconds(180); DateTime.UtcNow < end && !listening; await Task.Delay(2000))
            {
                try { using var probe = new TcpClient(); await probe.ConnectAsync("127.0.0.1", cfg.ChannelPorts[1]); listening = true; }
                catch { /* not yet */ }
            }
            Check("restart: mapsvr accepts connections again after restart", listening, $"port {cfg.ChannelPorts[1]}");
            if (!listening) return;

            using var bot2 = new Bot(Clone(cfg, cfg.Account, "[R]"));
            for (int attempt = 1; ; attempt++)
            {
                try { bot2.Enter(); break; }
                catch (Exception ex) when (attempt < 4)
                {
                    Report("restart", $"phase-2 login attempt {attempt} failed ({ex.GetType().Name}); waiting for prior session cleanup");
                    Thread.Sleep(10000);
                }
            }
            Thread.Sleep(1500);
            Check("restart: phase 2 logged the same character back in on channel 1", bot2.Channel == 1 && bot2.Port == cfg.ChannelPorts[1],
                $"channel {bot2.Channel}, port {bot2.Port}");
            MoveChannelItem(bot2, ref slot, "phase 2 (restarted server read the journaled move back)");
        }
        finally
        {
            // Leave the stack as found: if we killed mapsvr and never completed the restart, try once
            // more best-effort so channel 1 is not left down by a failed scenario run.
            if (killed && !restarted)
            {
                Report("restart", "attempting best-effort mapsvr restart after failed scenario");
                try { await RunDockerAsync("compose", "up", "-d", "mapsvr"); }
                catch (Exception ex) { Report("restart", $"best-effort restart failed: {ex.GetType().Name}"); }
            }
        }
    }

    private static async Task<(int Exit, string Output)> RunDockerAsync(params string[] args)
    {
        var psi = new ProcessStartInfo("docker") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.WorkingDirectory = Directory.GetCurrentDirectory();
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        string output = await stdout + await stderr;
        Report("restart", $"docker {string.Join(' ', args)} -> exit {p.ExitCode}");
        return (p.ExitCode, output);
    }
}
