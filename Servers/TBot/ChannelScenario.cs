using TLogin.Protocol;

namespace TBot;

/// <summary>
/// <c>--Bot:Scenario=channel</c> (issue #16): a real channel change against the live servers, one bot. A backpack item is put in the
/// character's SQL row, and the bot moves it one slot on every server it stands on — channel 1, then 2, back to 1, then 3, each time by
/// <c>CS_CHGCHANNEL_REQ</c> and the client's sequence (<see cref="Bot.ChangeChannel"/>). The next server only has the item where the last
/// one left it if the old server saved before the new one read the row back (<c>MW_RELEASEMAIN_ACK</c> then <c>MW_ENTERSVR_REQ</c> with
/// <c>bDBLoad</c>), so each move is the proof. The character's save fence and queue (<c>TCharacterSaveFence</c>,
/// <c>TCharacterSaveQueue</c>) must drain after each change, and the item must be in the database once, in its last slot, after logout.
/// The item is removed afterwards.
/// </summary>
public static partial class Scenarios
{
    private const long ChannelItemDl = 900_000_051;
    private const ushort ChannelItem = 101;
    private const byte ChannelFirstSlot = 10;
    private static readonly byte[] ChannelHops = { 2, 1, 3 };
    private static readonly TimeSpan ChannelSettle = TimeSpan.FromSeconds(15);

    private static async Task<int> RunChannelAsync(BotConfig cfg)
    {
        foreach (byte channel in ChannelHops.Append((byte)1))
            if (!cfg.ChannelPorts.ContainsKey(channel)) { Console.Error.WriteLine($"the channel scenario needs --Bot:ChannelPorts:{channel}=<port>"); return 2; }
        var db = new GameDb(cfg.GameConnectionString);
        uint id = await FirstChar(db, cfg.Account);
        try
        {
            await db.ExecAsync("DELETE FROM TITEMTABLE WHERE dlID=@p0", ChannelItemDl);
            await db.ExecAsync(@"INSERT INTO TITEMTABLE (dlID, bStorageType, dwStorageID, bOwnerType, dwOwnerID, bItemID, wItemID, bLevel,
                bCount, bGLevel, dwDuraMax, dwDuraCur, bRefineCur, dEndTime, bGradeEffect, bMagic1, bMagic2, bMagic3, bMagic4, bMagic5,
                bMagic6, wValue1, wValue2, wValue3, wValue4, wValue5, wValue6, dwTime1, dwTime2, dwTime3, dwTime4, dwTime5, dwTime6,
                bGem, wMoggItemID)
                VALUES (@p0, 0, 255, 0, @p1, @p2, @p3, 0, 1, 0, 0, 0, 0, '1900-01-01', 0, 0,0,0,0,0,0, 0,0,0,0,0,0, 0,0,0,0,0,0, 0, 0)",
                ChannelItemDl, (int)id, (int)ChannelFirstSlot, (int)ChannelItem);
            await ChannelLife(cfg, db, id);
        }
        finally
        {
            // The logout save lands some time after the socket closes: wait for the item in its last slot with nothing pending.
            string expected = $"slot {ChannelFirstSlot + 1 + ChannelHops.Length}";
            var rows = await ItemRows(db, id);
            for (var end = DateTime.UtcNow + ChannelSettle; DateTime.UtcNow < end; rows = await ItemRows(db, id))
            {
                if (rows.Count == 1 && rows[0].Slot == expected && await Pending(db, id) == (0, 0)) break;
                await Task.Delay(500);
            }
            Check("channel: after logout the character has the item once, in the slot the last server moved it to",
                rows.Count == 1 && rows[0].Slot == expected, $"{ItemRowsText(rows)}, expected {expected}");
            foreach (var row in rows) await db.ExecAsync("DELETE FROM TITEMTABLE WHERE dlID=@p0", row.DlId);
            await db.ExecAsync("DELETE FROM TITEMTABLE WHERE dlID=@p0", ChannelItemDl);
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] test item removed");
        }
        return PrintResults();
    }

    private static async Task ChannelLife(BotConfig cfg, GameDb db, uint id)
    {
        using var bot = new Bot(Clone(cfg, cfg.Account, "[A]"));
        bot.Enter();
        Thread.Sleep(1500);
        byte slot = ChannelFirstSlot;
        Check("channel: in game on channel 1 (server 1)", bot.Channel == 1 && bot.Port == cfg.ChannelPorts[1], $"channel {bot.Channel}, port {bot.Port}");
        MoveChannelItem(bot, ref slot, "channel 1");

        foreach (byte channel in ChannelHops)
        {
            ushort port = cfg.ChannelPorts[channel];
            string? error = bot.ChangeChannel(channel);
            bool entered = error is null && bot.Port == port && bot.Channel == channel;
            Check($"channel: change to channel {channel}: CS_BEGINTELEPORT_ACK names it, CS_CONNECT_ACK for the new server on port {port} (CS_CONREADY_REQ sent), the old server hung up after CS_DISCONNECT_REQ",
                entered, $"{error ?? "no error"}; channel {bot.Channel}, port {bot.Port}; received {ByteReport(bot)}");
            if (!entered) return;
            MoveChannelItem(bot, ref slot, $"channel {channel}");

            (int Fence, int Queue) left = (-1, -1);
            for (var end = DateTime.UtcNow + ChannelSettle; DateTime.UtcNow < end; await Task.Delay(500))
                if ((left = await Pending(db, id)) == (0, 0)) break;
            Report("channel", $"rows of the item: {ItemRowsText(await ItemRows(db, id))}");
            Check($"channel: after the change to channel {channel} the character's TCharacterSaveFence and TCharacterSaveQueue rows drain",
                left == (0, 0), $"fence {left.Fence}, queue {left.Queue}");
        }
    }

    /// <summary>The character's rows in the save fence, and the save queue records they fence (the fence rows cascade from the queue).</summary>
    private static async Task<(int Fence, int Queue)> Pending(GameDb db, uint id)
    {
        var row = await db.RowAsync(@"SELECT (SELECT COUNT(*) FROM TCharacterSaveFence WHERE CharId=@p0),
            (SELECT COUNT(*) FROM TCharacterSaveQueue q WHERE EXISTS (SELECT 1 FROM TCharacterSaveFence f WHERE f.Sequence=q.Sequence AND f.CharId=@p0))", (int)id);
        return (Convert.ToInt32(row![0]), Convert.ToInt32(row[1]));
    }

    /// <summary>The character's backpack rows of the test item. The server gives a moved item a fresh dlID, so they are found by item id.</summary>
    private static async Task<List<(string Slot, long DlId)>> ItemRows(GameDb db, uint id)
    {
        var rows = new List<(string, long)>();
        for (int k = 0; ; k++)
        {
            var row = await db.RowAsync(@"SELECT bItemID, dlID FROM TITEMTABLE WHERE bOwnerType=0 AND dwOwnerID=@p0 AND bStorageType=0 AND dwStorageID=255 AND wItemID=@p1
                ORDER BY bItemID OFFSET @p2 ROWS FETCH NEXT 1 ROWS ONLY", (int)id, (int)ChannelItem, k);
            if (row is null) return rows;
            rows.Add(($"slot {row[0]}", Convert.ToInt64(row[1])));
        }
    }

    private static string ItemRowsText(List<(string Slot, long DlId)> rows)
        => rows.Count == 0 ? "no row" : string.Join(", ", rows.Select(r => $"{r.Slot} (dlID {r.DlId})"));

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
