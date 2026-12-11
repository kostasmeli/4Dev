using TLogin.Protocol;

namespace TBot;

/// <summary>
/// <c>--Bot:Scenario=channel</c> (issue #16): a real channel change against the live servers, one bot. A backpack item is put in the
/// character's SQL row, and the bot moves it one slot on every server it stands on — channel 1, then 2, back to 1, then 3, each time by
/// <c>CS_CHGCHANNEL_REQ</c> and the client's sequence (second connection on <c>CS_ADDCONNECT_ACK</c>, <c>CS_SHUTDOWN_ACK</c> closes the old
/// one). The next server only has the item where the last one left it if the old server saved before the new one read the row back
/// (<c>MW_RELEASEMAIN_ACK</c> then <c>MW_ENTERSVR_REQ</c> with <c>bDBLoad</c>), so each move is the proof. The save fence and queue
/// (<c>TCharacterSaveFence</c>, <c>TCharacterSaveQueue</c>) must be empty after each change, and the item must be in its last slot after logout.
/// The item is removed afterwards.
/// </summary>
public static partial class Scenarios
{
    private const long ChannelItemDl = 900_000_051;
    private const ushort ChannelItem = 101;
    private const byte ChannelFirstSlot = 10;
    // The map server ports the compose file publishes, by channel.
    private static readonly Dictionary<byte, ushort> ChannelPorts = new() { [1] = 5816, [2] = 5819, [3] = 5820 };
    private static readonly byte[] ChannelHops = { 2, 1, 3 };

    private static async Task<int> RunChannelAsync(BotConfig cfg)
    {
        var db = new GameDb(cfg.GameConnectionString);
        uint id = await FirstChar(db, cfg.Account);
        try
        {
            await db.ExecAsync("DELETE FROM TITEMTABLE WHERE bOwnerType=0 AND dwOwnerID=@p0 AND bStorageType=0 AND dwStorageID=255 AND wItemID=@p1", (int)id, (int)ChannelItem);
            await db.ExecAsync(@"INSERT INTO TITEMTABLE (dlID, bStorageType, dwStorageID, bOwnerType, dwOwnerID, bItemID, wItemID, bLevel,
                bCount, bGLevel, dwDuraMax, dwDuraCur, bRefineCur, dEndTime, bGradeEffect, bMagic1, bMagic2, bMagic3, bMagic4, bMagic5,
                bMagic6, wValue1, wValue2, wValue3, wValue4, wValue5, wValue6, dwTime1, dwTime2, dwTime3, dwTime4, dwTime5, dwTime6,
                bGem, wMoggItemID)
                VALUES (@p0, 0, 255, 0, @p1, @p2, @p3, 0, 1, 0, 0, 0, 0, '1900-01-01', 0, 0,0,0,0,0,0, 0,0,0,0,0,0, 0,0,0,0,0,0, 0, 0)",
                ChannelItemDl, (int)id, (int)ChannelFirstSlot, (int)ChannelItem);
            ChannelLife(cfg, db, id);
        }
        finally
        {
            await Task.Delay(2500);                                                       // the logout save lands first
            string last = await ItemRows(db, id), expected = $"slot {ChannelFirstSlot + 1 + ChannelHops.Length}";
            Check("channel: after logout the character has the item once, in the slot the last server moved it to", last.StartsWith(expected) && !last.Contains(','),
                $"{last}, expected {expected}");
            await db.ExecAsync("DELETE FROM TITEMTABLE WHERE bOwnerType=0 AND dwOwnerID=@p0 AND bStorageType=0 AND dwStorageID=255 AND wItemID=@p1", (int)id, (int)ChannelItem);
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] test item removed");
        }
        return PrintResults();
    }

    private static void ChannelLife(BotConfig cfg, GameDb db, uint id)
    {
        using var bot = new Bot(Clone(cfg, cfg.Account, "[A]"));
        bot.Enter();
        Thread.Sleep(1500);
        byte slot = ChannelFirstSlot;
        Check("channel: in game on channel 1 (server 1)", bot.Channel == 1 && bot.Port == ChannelPorts[1], $"channel {bot.Channel}, port {bot.Port}");
        MoveChannelItem(bot, ref slot, "channel 1");

        foreach (byte channel in ChannelHops)
        {
            ushort port = ChannelPorts[channel];
            ushort? now = bot.ChangeChannel(channel);
            bool entered = now == port;
            Check($"channel: change to channel {channel}: second connection to port {port} accepted (CS_CONNECT_ACK, CS_CONREADY_REQ sent), old connection shut down (CS_SHUTDOWN_ACK)",
                entered, $"port {(now is null ? "none" : now)}; received {ByteReport(bot)}");
            if (!entered) return;
            MoveChannelItem(bot, ref slot, $"channel {channel}");
            Thread.Sleep(1500);
            Report("channel", "rows of the item: " + ItemRows(db, id).GetAwaiter().GetResult());
            var left =db.RowAsync(@"SELECT (SELECT COUNT(*) FROM TCharacterSaveFence WHERE CharId=@p0), (SELECT COUNT(*) FROM TCharacterSaveQueue)", (int)id)
                .GetAwaiter().GetResult();
            Check($"channel: after the change to channel {channel} nothing is left in TCharacterSaveFence or TCharacterSaveQueue",
                left is not null && Convert.ToInt32(left[0]) == 0 && Convert.ToInt32(left[1]) == 0, left is null ? "no row" : $"fence {left[0]}, queue {left[1]}");
        }
    }

    /// <summary>The character's backpack rows of the test item, as "slot (dlID)" — the server gives a moved item a fresh dlID.</summary>
    private static async Task<string> ItemRows(GameDb db, uint id)
    {
        var rows = new List<string>();
        for (int k = 0; ; k++)
        {
            var row = await db.RowAsync(@"SELECT bItemID, dlID FROM TITEMTABLE WHERE bOwnerType=0 AND dwOwnerID=@p0 AND bStorageType=0 AND dwStorageID=255 AND wItemID=@p1
                ORDER BY bItemID OFFSET @p2 ROWS FETCH NEXT 1 ROWS ONLY", (int)id, (int)ChannelItem, k);
            if (row is null) return rows.Count == 0 ? "none" : string.Join(", ", rows);
            rows.Add($"slot {row[0]} ({row[1]})");
        }
    }

    /// <summary>Moves the test item one backpack slot up on the server the bot is on. The server can only do it if it has the item in
    /// <paramref name="slot"/>, which it read from SQL when the character entered.</summary>
    private static void MoveChannelItem(Bot bot, ref byte slot, string where)
    {
        bot.Discard(CS_MOVEITEM_ACK);
        bot.Send(MoveItem(InvenBackpack, slot, InvenBackpack, (byte)(slot + 1)));
        var ack = bot.TryWait(CS_MOVEITEM_ACK);
        Check($"channel: on {where} the item is in slot {slot} and moves to {slot + 1} (CS_MOVEITEM_ACK)", ack is not null && Read(ack, r => r.ReadByte()) == 0, Describe(ack));
        slot++;
    }
}
