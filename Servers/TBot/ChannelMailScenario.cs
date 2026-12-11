using TLogin.Protocol;

namespace TBot;

/// <summary>
/// <c>--Bot:Scenario=channelmail</c> (issue #16): mail between characters on different map servers, against the live stack (three Map
/// servers and their Wolverine nodes on the shared <c>mail-delivery</c>/<c>mail-notifications</c> SQL queues, one World, one SQL Server).
/// A is on channel 1 (server 1) and B on channel 2 (server 2). A sends B a mail with an item and money (<c>CS_POSTSEND_REQ</c>); B is
/// told once (<c>CS_POSTRECV_ACK</c>, the packet the client's new-mail notice comes from), lists and opens it, takes the attachments
/// (<c>CS_POSTGETITEM_REQ</c>) and a second take gets nothing. Then B sends A one the other way. A sends B a cash-shop present, whose
/// letter is a server letter on the Wolverine queues (<c>DeliverServerMail</c> on any node, then <c>MailDelivered</c> to the World).
/// Last B logs out, A sends B a mail and a present while it is offline, and B comes back on channel 3, where both are waiting. Each
/// delivery must happen once, items and money move once, both characters' save fence and queue drain, and the Wolverine tables
/// (queues, dead letters, the operator receipts against the letters) must agree. Everything it creates is removed.
/// </summary>
public static partial class Scenarios
{
    private const ushort CS_POSTINFO_ACK = M + 0x0226;
    private const byte PostPackageType = 1;                                       // POST_PACKAGE: a mail with an item (300 copper)
    private const uint PackagePostage = 300;
    private const byte PostNoItemResult = 2, PostInternalResult = 11;                // POST_RESULT
    private const long MailStartCooper = 2000;
    private static readonly (long Dl, ushort Item, byte Slot)[] MailItems = { (900_000_061, 101, 10), (900_000_062, 102, 10), (900_000_063, 103, 11) };

    private static async Task<int> RunChannelMailAsync(BotConfig cfg)
    {
        foreach (byte channel in new byte[] { 1, 2, 3 })
            if (!cfg.ChannelPorts.ContainsKey(channel)) { Console.Error.WriteLine($"the channelmail scenario needs --Bot:ChannelPorts:{channel}=<port>"); return 2; }
        var db = new GameDb(cfg.GameConnectionString);
        uint idA = await FirstChar(db, cfg.Account), idB = await FirstChar(db, cfg.Account2);
        var users = await db.RowAsync("SELECT (SELECT dwUserID FROM TCHARTABLE WHERE dwCharID=@p0), (SELECT dwUserID FROM TCHARTABLE WHERE dwCharID=@p1)", (int)idA, (int)idB);
        int userA = Convert.ToInt32(users![0]), userB = Convert.ToInt32(users[1]);
        var pick = await db.RowAsync(@"SELECT TOP 1 v.wID, v.wItemID, v.dwMoney FROM TVIEW_CASHSHOPITEMCHART v JOIN TITEMCHART i ON i.wItemID = v.wItemID
            WHERE v.bCanSell = 1 AND v.dwMoney > 0 AND (i.bIsSell & 4) <> 0 AND i.bItemCountry = 3 ORDER BY v.dwMoney, v.wID");
        if (pick is null) { Report("channelmail", "no cash item that may go to a cabinet"); return 2; }
        ushort shopItem = Convert.ToUInt16(pick[0]);
        uint price = Convert.ToUInt32(pick[2]);
        if (await Count(db, "SELECT COUNT(*) FROM TGLOBAL_GSP.dbo.TCASHTESTTABLE WHERE dwUserID IN (@p0, @p1)", userA, userB) != 0)
        { Report("channelmail", "the bot accounts already have a cash row; not touching it"); return 2; }

        const string Money = "SELECT dwGold, dwSilver, dwCooper FROM TCHARTABLE WHERE dwCharID=@p0";
        var moneyA = await db.RowAsync(Money, (int)idA);
        var moneyB = await db.RowAsync(Money, (int)idB);
        await WaitReservedPosts(db, idA, idB);
        int lastPost = Convert.ToInt32((await db.RowAsync("SELECT ISNULL(MAX(dwPostID), 0) FROM TPOSTTABLE"))![0]);
        int lastCabinet = Convert.ToInt32((await db.RowAsync("SELECT ISNULL(MAX(dwID), 0) FROM TGLOBAL_GSP.dbo.TCASHITEMCABINETTABLE"))![0]);
        _mailMaxDl = Convert.ToInt64((await db.RowAsync("SELECT ISNULL(MAX(dlID), 0) FROM TITEMTABLE"))![0]);
        if (await MailFixturesBlocked("channelmail", db, idA, idB, MailItems)) return 2;
        var wolverine = await WolverineCounts(db);
        try
        {
            await db.ExecAsync("UPDATE TCHARTABLE SET dwGold=0, dwSilver=0, dwCooper=@p1 WHERE dwCharID IN (@p0, @p2)", (int)idA, (int)MailStartCooper, (int)idB);
            await db.ExecAsync("INSERT INTO TGLOBAL_GSP.dbo.TCASHTESTTABLE (dwUserID, dwCash, dwBonus) VALUES (@p0, 1000, 0)", userA);
            foreach (var (dl, item, slot) in MailItems)
                await db.ExecAsync(@"INSERT INTO TITEMTABLE (dlID, bStorageType, dwStorageID, bOwnerType, dwOwnerID, bItemID, wItemID, bLevel,
                    bCount, bGLevel, dwDuraMax, dwDuraCur, bRefineCur, dEndTime, bGradeEffect, bMagic1, bMagic2, bMagic3, bMagic4, bMagic5,
                    bMagic6, wValue1, wValue2, wValue3, wValue4, wValue5, wValue6, dwTime1, dwTime2, dwTime3, dwTime4, dwTime5, dwTime6,
                    bGem, wMoggItemID)
                    VALUES (@p0, 0, 255, 0, @p1, @p2, @p3, 0, 1, 0, 0, 0, 0, '1900-01-01', 0, 0,0,0,0,0,0, 0,0,0,0,0,0, 0,0,0,0,0,0, 0, 0)",
                    dl, (int)(item == 102 ? idB : idA), (int)slot, (int)item);
            await ChannelMailLife(cfg, db, idA, idB, userB, shopItem, price, lastPost, wolverine);
        }
        finally
        {
            await Task.Delay(2500);                                              // the logout saves land first
            await ClearMailFixtures(db, idA, idB, lastPost);
            await db.ExecAsync("DELETE FROM TGLOBAL_GSP.dbo.TCASHTESTTABLE WHERE dwUserID IN (@p0, @p1)", userA, userB);
            await db.ExecAsync("DELETE FROM TGLOBAL_GSP.dbo.TCASHITEMCABINETTABLE WHERE dwID > @p0 AND dwUserID IN (@p1, @p2)", lastCabinet, userA, userB);
            foreach (var (id, row) in new[] { (idA, moneyA), (idB, moneyB) })
                if (row is not null)
                    await db.ExecAsync("UPDATE TCHARTABLE SET dwGold=@p1, dwSilver=@p2, dwCooper=@p3 WHERE dwCharID=@p0", (int)id, row[0], row[1], row[2]);
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] items, letters, receipts, cash rows and money put back");
        }
        return PrintResults();
    }

    /// <summary>The highest item id before the run: every item row the run makes (or the server makes from the fixtures) is above it.</summary>
    private static long _mailMaxDl;

    /// <summary>SQL for "an item row of this run": a fixture, or one the server created since the run started. Other rows of the same item ids are the characters' own.</summary>
    private static string MailItemRow => $"(dlID > {_mailMaxDl} OR dlID IN ({MailItems[0].Dl}, {MailItems[1].Dl}, {MailItems[2].Dl}))";

    /// <summary>True (and says why) when a fixture's dlID or a bag slot it needs is already taken: nothing is deleted to make room.</summary>
    private static async Task<bool> MailFixturesBlocked(string scenario, GameDb db, uint idA, uint idB, params (long Dl, ushort Item, byte Slot)[] fixtures)
    {
        foreach (var (dl, item, slot) in fixtures)
        {
            uint owner = item == 102 ? idB : idA;
            if (await Count(db, "SELECT COUNT(*) FROM TITEMTABLE WHERE dlID=@p0 OR (bOwnerType=0 AND dwOwnerID=@p1 AND bStorageType=0 AND dwStorageID=255 AND bItemID=@p2)", dl, (int)owner, (int)slot) == 0) continue;
            Report(scenario, $"backpack slot {slot} of character {owner} (or item id {dl}) is not free; not touching it");
            return true;
        }
        return false;
    }

    /// <summary>The run's letters and their items, the fixture items and what the server made of them (rows above <see cref="_mailMaxDl"/>), and the operator receipts for this run's letters.</summary>
    private static Task ClearMailFixtures(GameDb db, uint idA, uint idB, int lastPost)
        => db.ExecAsync($@"DELETE FROM TITEMTABLE WHERE bStorageType=2 AND bOwnerType=0 AND dwOwnerID IN (@p0, @p1) AND dwStorageID > @p2;
            DELETE FROM TPOSTTABLE WHERE dwCharID IN (@p0, @p1) AND dwPostID > @p2;
            DELETE FROM TOperatorPostOperation WHERE CharId IN (@p0, @p1) AND PostId > @p2;
            DELETE FROM TITEMTABLE WHERE {MailItemRow} AND wItemID IN (101, 102, 103) AND bOwnerType=0 AND dwOwnerID IN (@p0, @p1)",
            (int)idA, (int)idB, lastPost);

    /// <summary>What the Wolverine tables hold: the two transport queues (and their scheduled halves), dead letters, nodes, handled envelopes.</summary>
    private readonly record struct WolverineState(int Queued, int Dead, int Nodes, HashSet<Guid> Delivery, HashSet<Guid> Delivered);

    /// <summary>The handled envelopes are kept for a retention time and then purged, so a count can fall during a run; the run's own envelopes are the ids that were not there before.</summary>
    private static async Task<WolverineState> WolverineCounts(GameDb db)
    {
        var r = await db.RowAsync(@"SELECT
            (SELECT COUNT(*) FROM fourdev_mail_transport.wolverine_queue_mail_delivery) + (SELECT COUNT(*) FROM fourdev_mail_transport.wolverine_queue_mail_delivery_scheduled)
              + (SELECT COUNT(*) FROM fourdev_mail_transport.wolverine_queue_mail_notifications) + (SELECT COUNT(*) FROM fourdev_mail_transport.wolverine_queue_mail_notifications_scheduled),
            (SELECT COUNT(*) FROM fourdev_mail.wolverine_dead_letters),
            (SELECT COUNT(*) FROM fourdev_mail.wolverine_nodes),
            ISNULL((SELECT STRING_AGG(CONVERT(varchar(36), id), ',') FROM fourdev_mail.wolverine_incoming_envelopes WHERE message_type LIKE '%DeliverServerMail'), ''),
            ISNULL((SELECT STRING_AGG(CONVERT(varchar(36), id), ',') FROM fourdev_mail.wolverine_incoming_envelopes WHERE message_type LIKE '%MailDelivered'), '')");
        HashSet<Guid> Ids(object o) => o.ToString()!.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(Guid.Parse).ToHashSet();
        return new(Convert.ToInt32(r![0]), Convert.ToInt32(r[1]), Convert.ToInt32(r[2]), Ids(r[3]), Ids(r[4]));
    }

    /// <summary>A new character gets a reserved letter (<c>TRESERVEDPOST</c>, the scam notice with an item) that the world delivers on a later
    /// minute tick, so it can land in the middle of a run. The run starts once none is waiting for either bot.</summary>
    private static async Task WaitReservedPosts(GameDb db, uint idA, uint idB)
    {
        for (var end = DateTime.UtcNow.AddSeconds(90); DateTime.UtcNow < end; await Task.Delay(2000))
            if (await Count(db, "SELECT COUNT(*) FROM TRESERVEDPOST WHERE bSend=0 AND dwRecverID IN (@p0, @p1)", (int)idA, (int)idB) == 0) return;
        Report("channelmail", "a reserved letter is still waiting for a bot; the run may see it arrive");
    }

    private static async Task<bool> Drained(GameDb db, uint id)
    {
        (int Fence, int Queue) left = (-1, -1);
        for (var end = DateTime.UtcNow + ChannelSettle; DateTime.UtcNow < end; await Task.Delay(500))
            if ((left = await Pending(db, id)) == (0, 0)) return true;
        Report("channelmail", $"pending after {ChannelSettle.TotalSeconds:0} s: fence {left.Fence}, queue {left.Queue}");
        return false;
    }

    private static Bot MailBot(BotConfig cfg, string account, byte channel, string tag)
    {
        var c = Clone(cfg, account, tag);
        c.Channel = channel;
        var bot = new Bot(c);
        bot.Enter();
        return bot;
    }

    private static uint MoneyTotal(PacketReader r) => r.ReadUInt32() * 1_000_000 + r.ReadUInt32() * 1000 + r.ReadUInt32();

    private static PacketWriter PostSendItem(string target, string title, string text, uint cooper, byte slot) => Req(CS_POSTSEND_REQ, w =>
    {
        w.WriteString(target); w.WriteString(title); w.WriteString(text); w.WriteByte(PostPackageType);
        w.WriteUInt32(0); w.WriteUInt32(0); w.WriteUInt32(cooper);
        w.WriteByte(InvenBackpack); w.WriteByte(slot);
    });

    private static async Task ChannelMailLife(BotConfig cfg, GameDb db, uint idA, uint idB, int userB, ushort shopItem, uint price, int lastPost, WolverineState before)
    {
        using var a = MailBot(cfg, cfg.Account, 1, "[A]");
        var b = MailBot(cfg, cfg.Account2, 2, "[B]");
        try
        {
            Thread.Sleep(1500);
            Check("channelmail: A is in game on channel 1 (server 1) and B on channel 2 (server 2)",
                a.Channel == 1 && a.Port == cfg.ChannelPorts[1] && b.Channel == 2 && b.Port == cfg.ChannelPorts[2],
                $"A channel {a.Channel} port {a.Port}, B channel {b.Channel} port {b.Port}");
            string nameA = a.Spawn.Name, nameB = b.Spawn.Name;

            // ---- A (server 1) -> B (server 2), then B -> A ----
            await MailAcross("A to B", a, b, nameA, nameB, idA, idB, MailItems[0], 5, db, lastPost);
            await MailAcross("B to A", b, a, nameB, nameA, idB, idA, MailItems[1], 6, db, lastPost);

            // ---- a cash-shop present: a server letter through the Wolverine queues ----
            b.Discard(CS_POSTRECV_ACK);
            a.Send(Req(CS_CASHITEMPRESENT_REQ, w => { w.WriteString(nameB); w.WriteUInt16(shopItem); }));
            var bought = a.TryWait(CS_CASHITEMBUY_ACK);
            Check("channelmail: A's present to B is bought (CS_CASHITEMBUY_ACK)", bought is not null && Read(bought, r => (r.ReadByte(), r.ReadUInt32(), r.ReadUInt32())) is (0, var cash, 0) && cash == 1000 - price, Describe(bought));
            var letter = b.TryWait(CS_POSTRECV_ACK, timeoutMs: 20000);
            var presentLetter = letter is null ? default : Read(letter, r => (r.ReadUInt32(), r.ReadByte(), r.ReadByte(), r.ReadString(), r.ReadString(), r.ReadInt64()));
            Check("channelmail: B, on another server than A, is told of the present's letter (CS_POSTRECV_ACK from the server letter, via the queues and the World)",
                letter is not null && presentLetter.Item1 > lastPost, Describe(letter));
            Check("channelmail: … once (no second CS_POSTRECV_ACK from another node)", b.TryWait(CS_POSTRECV_ACK, timeoutMs: 3000) is null, "a second notification");
            var queues = await WolverineCounts(db);
            for (var end = DateTime.UtcNow + ChannelSettle; queues.Queued != 0 && DateTime.UtcNow < end; queues = await WolverineCounts(db)) await Task.Delay(500);
            Check("channelmail: the present's letter is in B's mailbox once, with one operator receipt for it",
                await Count(db, "SELECT COUNT(*) FROM TPOSTTABLE WHERE dwCharID=@p0 AND dwPostID=@p1 AND dwSendID=0", (int)idB, (int)presentLetter.Item1) == 1
                && await Count(db, "SELECT COUNT(*) FROM TOperatorPostOperation WHERE CharId=@p0 AND PostId=@p1 AND Result=0", (int)idB, (int)presentLetter.Item1) == 1,
                $"post {presentLetter.Item1}");

            // ---- B offline: a mail with an item and a second present wait for it ----
            b.Dispose();
            Check("channelmail: B's logout save and queue drain", await Drained(db, idB), "pending after logout");
            long cooperA = await CooperOf(db, idA);
            a.Discard(CS_MONEY_ACK); a.Discard(CS_DELITEM_ACK);
            a.Send(PostSendItem(nameB, "TbotMail offline", "B is away", 7, MailItems[2].Slot));
            var sentOff = a.TryWait(CS_POSTSEND_ACK);
            Check("channelmail: A sends B (offline) a mail with an item and 7 copper", sentOff is not null && Read(sentOff, r => r.ReadByte()) == 0
                && a.TryWait(CS_DELITEM_ACK) is not null && a.TryWait(CS_MONEY_ACK) is { } mo && MoneyTotal(mo) == cooperA - PackagePostage - 7, Describe(sentOff));
            a.Send(Req(CS_CASHITEMPRESENT_REQ, w => { w.WriteString(nameB); w.WriteUInt16(shopItem); }));
            var boughtOff = a.TryWait(CS_CASHITEMBUY_ACK);
            Check("channelmail: A sends B (offline) a second present", boughtOff is not null && Read(boughtOff, r => (r.ReadByte(), r.ReadUInt32(), r.ReadUInt32())).Item1 == 0, Describe(boughtOff));
            queues = await WolverineCounts(db);
            for (var end = DateTime.UtcNow + ChannelSettle; (queues.Queued != 0 || await Count(db, "SELECT COUNT(*) FROM TPOSTTABLE WHERE dwCharID=@p0 AND dwPostID>@p1", (int)idB, lastPost) < 3) && DateTime.UtcNow < end; queues = await WolverineCounts(db))
                await Task.Delay(500);
            Report("channelmail", $"B's mailbox: {await Mailbox(db, idB, lastPost)}");
            Check("channelmail: B has the mail and the present's letter waiting, and the queues are empty",
                queues.Queued == 0 && await Count(db, "SELECT COUNT(*) FROM TPOSTTABLE WHERE dwCharID=@p0 AND dwPostID>@p1 AND bRead=0", (int)idB, lastPost) == 3,
                $"queued {queues.Queued}, unread {await Count(db, "SELECT COUNT(*) FROM TPOSTTABLE WHERE dwCharID=@p0 AND dwPostID>@p1 AND bRead=0", (int)idB, lastPost)}");

            // ---- B comes back on channel 3 ----
            b = MailBot(cfg, cfg.Account2, 3, "[B]");
            Thread.Sleep(1500);
            Check("channelmail: B logs in on channel 3 (server 3)", b.Channel == 3 && b.Port == cfg.ChannelPorts[3], $"channel {b.Channel}, port {b.Port}");
            var info = b.TryWait(CS_POSTINFO_ACK, timeoutMs: 1000);
            Report("channelmail", info is null ? "no CS_POSTINFO_ACK at login (the C++ map sends one from SendCS_POSTINFO_ACK)" : $"CS_POSTINFO_ACK at login: {Describe(info)}");
            b.Send(Req(CS_POSTLIST_REQ, w => w.WriteUInt16(0)));
            var list = b.TryWait(CS_POSTLIST_ACK);
            var mails = new List<(uint Id, string Sender, string Title, byte Contain)>();
            if (list is not null)
                Read(list, r =>
                {
                    r.ReadUInt16(); r.ReadUInt16(); r.ReadUInt16();
                    for (ushort n = r.ReadUInt16(), i = 0; i < n; i++)
                    {
                        uint id = r.ReadUInt32(); r.ReadByte(); r.ReadByte(); string sender = r.ReadString(); string title = r.ReadString(); r.ReadInt64();
                        mails.Add((id, sender, title, r.ReadByte()));
                    }
                    return 0;
                });
            var fromA = mails.Where(m => m.Sender == nameA && m.Title == "TbotMail offline").ToList();
            Check("channelmail: the mail list on channel 3 holds the mail from A once, with its attachment, and the present's letter",
                fromA.Count == 1 && fromA[0].Contain != 0 && mails.Count(m => m.Id > lastPost) >= 3, $"{string.Join(", ", mails.Select(m => $"{m.Id}/{m.Sender}/{m.Title}"))}");
            if (fromA.Count == 1)
                await TakeMail("offline", b, fromA[0].Id, MailItems[2].Item, 7, db, idB, lastPost);
            foreach (var other in mails.Where(m => m.Id > lastPost && m.Id != (fromA.Count == 1 ? fromA[0].Id : 0)))
            {
                b.Send(Req(CS_POSTVIEW_REQ, w => w.WriteUInt32(other.Id)));
                b.TryWait(CS_POSTVIEW_ACK);
                b.Send(Req(CS_POSTDEL_REQ, w => w.WriteUInt32(other.Id)));
                b.TryWait(CS_POSTDEL_ACK);
            }
        }
        finally { b.Dispose(); }

        a.Dispose();
        Check("channelmail: after logout both characters' TCharacterSaveFence and TCharacterSaveQueue rows are drained",
            await Drained(db, idA) && await Drained(db, idB), $"A {await Pending(db, idA)}, B {await Pending(db, idB)}");
        var after = await WolverineCounts(db);
        int newDelivery = after.Delivery.Count(id => !before.Delivery.Contains(id)), newDelivered = after.Delivered.Count(id => !before.Delivered.Contains(id));
        Report("channelmail", $"Wolverine: dead letters {before.Dead} -> {after.Dead}, queued {after.Queued}, new handled envelopes: {newDelivery} DeliverServerMail, {newDelivered} MailDelivered");
        Check("channelmail: no dead letters and nothing left on the transport queues", after.Dead == before.Dead && after.Queued == 0, $"dead {before.Dead} -> {after.Dead}, queued {after.Queued}");
        Check("channelmail: Wolverine's node table lists the World and three Maps", after.Nodes >= 4, $"{after.Nodes} node(s)");
        Check("channelmail: each of the two server letters was handled once as a delivery and once as a notification",
            newDelivery == 2 && newDelivered == 2, $"{newDelivery} and {newDelivered} new envelopes");
        Check("channelmail: the two server letters have two operator receipts, both for B and both delivered (Result 0, a letter id above this run's start)",
            await Count(db, "SELECT COUNT(*) FROM TOperatorPostOperation WHERE CharId=@p0 AND Result=0 AND PostId > @p1", (int)idB, lastPost) == 2
            && await Count(db, "SELECT COUNT(DISTINCT PostId) FROM TOperatorPostOperation WHERE CharId=@p0 AND PostId > @p1", (int)idB, lastPost) == 2
            && await Count(db, "SELECT COUNT(*) FROM TOperatorPostOperation WHERE CharId=@p0 AND PostId > @p1", (int)idA, lastPost) == 0,
            "receipts");
        Check("channelmail: the three items are each in one backpack, once, and none is left in a mail",
            await Count(db, "SELECT COUNT(*) FROM TITEMTABLE WHERE bOwnerType=0 AND dwOwnerID=@p0 AND wItemID IN (101, 103) AND bStorageType=0 AND dwStorageID=255 AND " + MailItemRow, (int)idB) == 2
            && await Count(db, "SELECT COUNT(*) FROM TITEMTABLE WHERE bOwnerType=0 AND dwOwnerID=@p0 AND wItemID=102 AND bStorageType=0 AND dwStorageID=255 AND " + MailItemRow, (int)idA) == 1
            && await Count(db, "SELECT COUNT(*) FROM TITEMTABLE WHERE wItemID IN (101, 102, 103) AND bOwnerType=0 AND dwOwnerID IN (@p0, @p1) AND " + MailItemRow, (int)idA, (int)idB) == 3
            && await Count(db, "SELECT COUNT(*) FROM TITEMTABLE WHERE bStorageType=2 AND dwStorageID > @p0 AND dwOwnerID IN (@p1, @p2)", lastPost, (int)idA, (int)idB) == 0,
            await ItemsText(db, idA, idB));
        // 5 and 6 copper moved once each, and two postages each way, plus the offline one: A -300-5, +6, -300-7; B -300-6, +5, +7.
        long wantA = MailStartCooper - 305 + 6 - 307, wantB = MailStartCooper - 306 + 5 + 7;
        long gotA = await CooperOf(db, idA), gotB = await CooperOf(db, idB);
        Check("channelmail: the money moved once: A and B hold what the sends and takes add up to", gotA == wantA && gotB == wantB, $"A {gotA} (want {wantA}), B {gotB} (want {wantB})");
    }

    private static async Task<string> Mailbox(GameDb db, uint id, int lastPost)
    {
        var rows = new List<string>();
        for (int k = 0; ; k++)
        {
            var r = await db.RowAsync("SELECT dwPostID, dwSendID, szTitle, bRead FROM TPOSTTABLE WHERE dwCharID=@p0 AND dwPostID>@p1 ORDER BY dwPostID OFFSET @p2 ROWS FETCH NEXT 1 ROWS ONLY", (int)id, lastPost, k);
            if (r is null) return rows.Count == 0 ? "empty" : string.Join("; ", rows);
            rows.Add($"{r[0]} from {r[1]} '{r[2]}' read={r[3]}");
        }
    }

    private static async Task<string> ItemsText(GameDb db, uint idA, uint idB)
    {
        var rows = new List<string>();
        for (int k = 0; ; k++)
        {
            var r = await db.RowAsync(@"SELECT dwOwnerID, bStorageType, dwStorageID, bItemID, wItemID FROM TITEMTABLE WHERE wItemID IN (101, 102, 103) AND bOwnerType=0 AND dwOwnerID IN (@p0, @p1) AND " + MailItemRow + @"
                ORDER BY dlID OFFSET @p2 ROWS FETCH NEXT 1 ROWS ONLY", (int)idA, (int)idB, k);
            if (r is null) return rows.Count == 0 ? "no item rows" : string.Join("; ", rows);
            rows.Add($"item {r[4]} owner {r[0]} storage {r[1]}/{r[2]} slot {r[3]}");
        }
    }

    private static async Task<int> Count(GameDb db, string sql, params object[] args) => Convert.ToInt32((await db.RowAsync(sql, args))![0]);

    private static async Task<long> CooperOf(GameDb db, uint id)
    {
        var r = await db.RowAsync("SELECT dwGold, dwSilver, dwCooper FROM TCHARTABLE WHERE dwCharID=@p0", (int)id);
        return Convert.ToInt64(r![0]) * 1_000_000 + Convert.ToInt64(r[1]) * 1000 + Convert.ToInt64(r[2]);
    }

    /// <summary>One mail with an item and money from <paramref name="from"/> to <paramref name="to"/>, who is on another server and online.</summary>
    private static async Task MailAcross(string what, Bot from, Bot to, string nameFrom, string nameTo, uint idFrom, uint idTo,
        (long Dl, ushort Item, byte Slot) item, uint cooper, GameDb db, int lastPost)
    {
        string title = $"TbotMail {what}";
        long cooperBefore = await CooperOf(db, idFrom);
        from.Discard(CS_MONEY_ACK); from.Discard(CS_DELITEM_ACK); to.Discard(CS_POSTRECV_ACK);
        from.Send(PostSendItem(nameTo, title, "across the channels", cooper, item.Slot));
        var sent = from.TryWait(CS_POSTSEND_ACK);
        var gone = from.TryWait(CS_DELITEM_ACK);
        var paid = from.TryWait(CS_MONEY_ACK);
        Check($"channelmail: {what}: the sender's mail is accepted, the item leaves its bag and the postage and money are paid (CS_POSTSEND_ACK, CS_DELITEM_ACK, CS_MONEY_ACK)",
            sent is not null && Read(sent, r => r.ReadByte()) == 0 && gone is not null && paid is not null && MoneyTotal(paid) == cooperBefore - PackagePostage - cooper,
            $"{Describe(sent)} / {Describe(gone)} / {Describe(paid)}");

        var recv = to.TryWait(CS_POSTRECV_ACK, timeoutMs: 10000);
        var rc = recv is null ? default : Read(recv, r => (r.ReadUInt32(), r.ReadByte(), r.ReadByte(), r.ReadString(), r.ReadString(), r.ReadInt64()));
        if (!Check($"channelmail: {what}: the receiver, on another server, is told once (CS_POSTRECV_ACK: sender, title, time)",
                recv is not null && rc.Item4 == nameFrom && rc.Item5 == title && rc.Item1 > lastPost && Math.Abs(rc.Item6 - DateTimeOffset.UtcNow.ToUnixTimeSeconds()) < 120, Describe(recv)))
            return;
        Check($"channelmail: {what}: … and not a second time", to.TryWait(CS_POSTRECV_ACK, timeoutMs: 2000) is null, "a second CS_POSTRECV_ACK");
        Check($"channelmail: {what}: the database has the letter once, with its item once, held by the mail",
            await Count(db, "SELECT COUNT(*) FROM TPOSTTABLE WHERE dwCharID=@p0 AND dwPostID=@p1 AND dwSendID=@p2 AND szTitle=@p3", (int)idTo, (int)rc.Item1, (int)idFrom, title) == 1
            && await Count(db, "SELECT COUNT(*) FROM TITEMTABLE WHERE bStorageType=2 AND dwStorageID=@p0 AND wItemID=@p1", (int)rc.Item1, (int)item.Item) == 1,
            $"post {rc.Item1}");

        to.Send(Req(CS_POSTLIST_REQ, w => w.WriteUInt16(0)));
        var list = to.TryWait(CS_POSTLIST_ACK);
        byte contain = 0;
        if (list is not null)
            Read(list, r =>
            {
                r.ReadUInt16(); r.ReadUInt16(); r.ReadUInt16();
                for (ushort n = r.ReadUInt16(), i = 0; i < n; i++)
                {
                    uint id = r.ReadUInt32(); r.ReadByte(); r.ReadByte(); r.ReadString(); r.ReadString(); r.ReadInt64();
                    byte c = r.ReadByte();
                    if (id == rc.Item1) contain = c;
                }
                return 0;
            });
        Check($"channelmail: {what}: the receiver's mail list shows it with an attachment", contain != 0, Describe(list));
        await TakeMail(what, to, rc.Item1, item.Item, cooper, db, idTo, lastPost);
        Check($"channelmail: {what}: both characters' TCharacterSaveFence and TCharacterSaveQueue rows drain",
            await Drained(db, idFrom) && await Drained(db, idTo), $"sender {await Pending(db, idFrom)}, receiver {await Pending(db, idTo)}");
    }

    /// <summary>Opens a mail, takes its item and money once, and deletes it.</summary>
    private static async Task TakeMail(string what, Bot to, uint postId, ushort itemId, uint cooper, GameDb db, uint idTo, int lastPost)
    {
        to.Send(Req(CS_POSTVIEW_REQ, w => w.WriteUInt32(postId)));
        var view = to.TryWait(CS_POSTVIEW_ACK);
        Check($"channelmail: {what}: opened, the mail carries the item and {cooper} copper (CS_POSTVIEW_ACK)", view is not null && Read(view, r =>
        {
            uint id = r.ReadUInt32(); r.ReadByte(); r.ReadString(); uint g = r.ReadUInt32(), s = r.ReadUInt32(), c = r.ReadUInt32(); r.ReadByte();
            byte count = r.ReadByte();
            var got = count == 1 ? MiniItem(r) : default;
            return id == postId && g == 0 && s == 0 && c == cooper && count == 1 && got.Id == itemId && got.Count == 1;
        }), Describe(view));

        long cooperBefore = await CooperOf(db, idTo);
        to.Discard(CS_MONEY_ACK); to.Discard(CS_ADDITEM_ACK); to.Discard(CS_UPDATEITEM_ACK);
        to.Send(Req(CS_POSTGETITEM_REQ, w => w.WriteUInt32(postId)));
        var took = to.TryWait(CS_POSTGETITEM_ACK);
        var added = to.TryWait(CS_ADDITEM_ACK, timeoutMs: 3000) ?? to.TryWait(CS_UPDATEITEM_ACK, timeoutMs: 500);
        var money = to.TryWait(CS_MONEY_ACK, timeoutMs: 3000);
        // The money ack carries the character's total, which may include a take that has not reached the row yet: the row is read before the take.
        Check($"channelmail: {what}: the take is accepted, the item arrives in the bag and the money is paid once", took is not null && Read(took, r => r.ReadByte()) == 0
            && added is not null && money is not null && MoneyTotal(money) == cooperBefore + cooper, $"{Describe(took)} / {Describe(added)} / {Describe(money)}");

        to.Discard(CS_MONEY_ACK); to.Discard(CS_ADDITEM_ACK); to.Discard(CS_UPDATEITEM_ACK);
        to.Send(Req(CS_POSTGETITEM_REQ, w => w.WriteUInt32(postId)));
        var again = to.TryWait(CS_POSTGETITEM_ACK);
        Check($"channelmail: {what}: a second take gets nothing (POST_NOITEM, or POST_INTERNAL while the first take is still being saved; no item, no money)", again is not null && Read(again, r => r.ReadByte()) is PostNoItemResult or PostInternalResult
            && to.TryWait(CS_ADDITEM_ACK, timeoutMs: 500) is null && to.TryWait(CS_MONEY_ACK, timeoutMs: 500) is null, Describe(again));

        // The map drops a delete without an answer while the character's last mail operation is unapplied (MapService.Post.cs:234).
        Check($"channelmail: {what}: the receiver's take is saved before the delete is sent", await Drained(db, idTo), $"pending {await Pending(db, idTo)}");
        to.Send(Req(CS_POSTDEL_REQ, w => w.WriteUInt32(postId)));
        var del = to.TryWait(CS_POSTDEL_ACK);
        Check($"channelmail: {what}: the mail is deleted", del is not null && Read(del, r => r.ReadUInt32()) == postId, Describe(del));
    }
}
