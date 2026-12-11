using TLogin.Protocol;

namespace TBot;

/// <summary>
/// <c>--Bot:Scenario=mailtake</c> (issue #16): a stress test of taking a mail's contents several times in a row. A (channel 1) and B
/// (channel 2) pass one item and some copper back and forth, <see cref="BotConfig.MailTakeRounds"/> mails in all. For each mail the receiver
/// opens it and then sends three <c>CS_POSTGETITEM_REQ</c> back to back, without waiting for an answer. Exactly one answer must be a success
/// and the others a refusal that gives nothing (POST_NOITEM, POST_INTERNAL while the first take's save record is unapplied, or POST_NOTFOUND),
/// with one money notice and one item notice only. After the save fence and queue drain, SQL must hold the item once, in the receiver's bag,
/// no item in a mail, and both characters' money as the sends and the single take add up to. Then the receiver deletes the mail and no mail
/// may be left.
/// </summary>
public static partial class Scenarios
{
    private const uint MailTakeCooper = 5;
    private const byte PostNotFoundResult = 8;                                    // POST_RESULT

    private static async Task<int> RunMailTakeAsync(BotConfig cfg)
    {
        var db = new GameDb(cfg.GameConnectionString);
        uint idA = await FirstChar(db, cfg.Account), idB = await FirstChar(db, cfg.Account2);
        const string Money = "SELECT dwGold, dwSilver, dwCooper FROM TCHARTABLE WHERE dwCharID=@p0";
        var moneyA = await db.RowAsync(Money, (int)idA);
        var moneyB = await db.RowAsync(Money, (int)idB);
        await WaitReservedPosts(db, idA, idB);
        int lastPost = Convert.ToInt32((await db.RowAsync("SELECT ISNULL(MAX(dwPostID), 0) FROM TPOSTTABLE"))![0]);
        _mailMaxDl = Convert.ToInt64((await db.RowAsync("SELECT ISNULL(MAX(dlID), 0) FROM TITEMTABLE"))![0]);
        if (await MailFixturesBlocked("mailtake", db, idA, idB, MailItems[0])) return 2;
        try
        {
            await db.ExecAsync("UPDATE TCHARTABLE SET dwGold=0, dwSilver=20, dwCooper=0 WHERE dwCharID IN (@p0, @p1)", (int)idA, (int)idB);
            var (dl, item, slot) = MailItems[0];
            await db.ExecAsync(@"INSERT INTO TITEMTABLE (dlID, bStorageType, dwStorageID, bOwnerType, dwOwnerID, bItemID, wItemID, bLevel,
                bCount, bGLevel, dwDuraMax, dwDuraCur, bRefineCur, dEndTime, bGradeEffect, bMagic1, bMagic2, bMagic3, bMagic4, bMagic5,
                bMagic6, wValue1, wValue2, wValue3, wValue4, wValue5, wValue6, dwTime1, dwTime2, dwTime3, dwTime4, dwTime5, dwTime6,
                bGem, wMoggItemID)
                VALUES (@p0, 0, 255, 0, @p1, @p2, @p3, 0, 1, 0, 0, 0, 0, '1900-01-01', 0, 0,0,0,0,0,0, 0,0,0,0,0,0, 0,0,0,0,0,0, 0, 0)",
                dl, (int)idA, (int)slot, (int)item);
            await MailTakeLife(cfg, db, idA, idB, lastPost);
        }
        finally
        {
            await Task.Delay(2500);                                              // the logout saves land first
            await ClearMailFixtures(db, idA, idB, lastPost);
            foreach (var (id, row) in new[] { (idA, moneyA), (idB, moneyB) })
                if (row is not null)
                    await db.ExecAsync("UPDATE TCHARTABLE SET dwGold=@p1, dwSilver=@p2, dwCooper=@p3 WHERE dwCharID=@p0", (int)id, row[0], row[1], row[2]);
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] item, letters and money put back");
        }
        return PrintResults();
    }

    private static async Task MailTakeLife(BotConfig cfg, GameDb db, uint idA, uint idB, int lastPost)
    {
        using var a = MailBot(cfg, cfg.Account, 1, "[A]");
        using var b = MailBot(cfg, cfg.Account2, 2, "[B]");
        Thread.Sleep(1500);
        string nameA = a.Spawn.Name, nameB = b.Spawn.Name;
        long cooperA = await CooperOf(db, idA), cooperB = await CooperOf(db, idB);
        var failedRounds = new List<int>();
        for (int round = 1; round <= cfg.MailTakeRounds; round++)
        {
            bool aSends = round % 2 == 1;
            Bot from = aSends ? a : b, to = aSends ? b : a;
            uint idFrom = aSends ? idA : idB, idTo = aSends ? idB : idA;
            string nameFrom = aSends ? nameA : nameB, nameTo = aSends ? nameB : nameA;
            string title = $"TbotTake {round}";
            var slot = await db.RowAsync("SELECT bItemID FROM TITEMTABLE WHERE bOwnerType=0 AND dwOwnerID=@p0 AND wItemID=@p1 AND bStorageType=0 AND dwStorageID=255 AND " + MailItemRow, (int)idFrom, (int)MailItems[0].Item);
            if (slot is null) { Check($"mailtake {round}: the sender has the item in its bag", false, "no row"); return; }

            from.Discard(CS_MONEY_ACK); from.Discard(CS_DELITEM_ACK); to.Discard(CS_POSTRECV_ACK);
            from.Send(PostSendItem(nameTo, title, "take me twice", MailTakeCooper, Convert.ToByte(slot[0])));
            var sent = from.TryWait(CS_POSTSEND_ACK);
            var recv = to.TryWait(CS_POSTRECV_ACK, timeoutMs: 10000);
            if (sent is null || Read(sent, r => r.ReadByte()) != 0 || recv is null) { Check($"mailtake {round}: sent and notified", false, $"{Describe(sent)} / {Describe(recv)}"); return; }
            uint postId = recv.ReadUInt32();
            AddCooper(ref cooperA, ref cooperB, aSends, -(long)(PackagePostage + MailTakeCooper));
            to.Send(Req(CS_POSTVIEW_REQ, w => w.WriteUInt32(postId)));
            if (to.TryWait(CS_POSTVIEW_ACK) is null) { Check($"mailtake {round}: opened", false, "no CS_POSTVIEW_ACK"); return; }

            to.Discard(CS_MONEY_ACK); to.Discard(CS_ADDITEM_ACK); to.Discard(CS_UPDATEITEM_ACK);
            for (int k = 0; k < 3; k++) to.Send(Req(CS_POSTGETITEM_REQ, w => w.WriteUInt32(postId)));      // no waiting in between
            var results = new List<byte>();
            for (int k = 0; k < 3; k++)
                if (to.TryWait(CS_POSTGETITEM_ACK) is { } ack) results.Add(ack.ReadByte());
            int moneyNotes = 0; while (to.TryWait(CS_MONEY_ACK, timeoutMs: moneyNotes == 0 ? 3000 : 400) is not null) moneyNotes++;
            int itemNotes = 0; while ((to.TryWait(CS_ADDITEM_ACK, timeoutMs: 400) ?? to.TryWait(CS_UPDATEITEM_ACK, timeoutMs: 100)) is not null) itemNotes++;
            AddCooper(ref cooperA, ref cooperB, !aSends, MailTakeCooper);

            bool drained = await Drained(db, idFrom) && await Drained(db, idTo);
            to.Send(Req(CS_POSTDEL_REQ, w => w.WriteUInt32(postId)));
            var del = to.TryWait(CS_POSTDEL_ACK);
            drained &= await Drained(db, idFrom) && await Drained(db, idTo);

            int items = await Count(db, "SELECT COUNT(*) FROM TITEMTABLE WHERE wItemID=@p0 AND bOwnerType=0 AND dwOwnerID IN (@p1, @p2) AND " + MailItemRow, (int)MailItems[0].Item, (int)idA, (int)idB);
            int inReceiver = await Count(db, "SELECT COUNT(*) FROM TITEMTABLE WHERE wItemID=@p0 AND bOwnerType=0 AND dwOwnerID=@p1 AND bStorageType=0 AND dwStorageID=255 AND " + MailItemRow, (int)MailItems[0].Item, (int)idTo);
            int inMails = await Count(db, "SELECT COUNT(*) FROM TITEMTABLE WHERE bStorageType=2 AND dwStorageID > @p0 AND dwOwnerID IN (@p1, @p2)", lastPost, (int)idA, (int)idB);
            int mails = await Count(db, "SELECT COUNT(*) FROM TPOSTTABLE WHERE dwPostID > @p0 AND dwCharID IN (@p1, @p2)", lastPost, (int)idA, (int)idB);
            long gotA = await CooperOf(db, idA), gotB = await CooperOf(db, idB);
            bool ok = results.Count == 3 && results.Count(r => r == 0) == 1 && results.All(r => r is 0 or PostNoItemResult or PostInternalResult or PostNotFoundResult)
                && moneyNotes == 1 && itemNotes == 1 && drained && del is not null && items == 1 && inReceiver == 1 && inMails == 0 && mails == 0 && gotA == cooperA && gotB == cooperB;
            Report("mailtake", $"{(ok ? "ok " : "BAD")} round {round} {nameFrom} -> {nameTo}: take results [{string.Join(",", results)}], money notes {moneyNotes}, item notes {itemNotes}, item rows {items} (receiver {inReceiver}, in mails {inMails}), mails left {mails}, money A {gotA}/{cooperA} B {gotB}/{cooperB}");
            if (!ok) failedRounds.Add(round);
        }
        Check($"mailtake: in all {cfg.MailTakeRounds} mails exactly one of three immediate takes succeeded, the item exists once, in the receiver's bag, no item or mail is left, and the money moved once",
            failedRounds.Count == 0, $"rounds {string.Join(", ", failedRounds)}");
    }

    private static void AddCooper(ref long a, ref long b, bool toA, long delta)
    {
        if (toA) a += delta; else b += delta;
    }
}
