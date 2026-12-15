using TMap.Data;
using TMap.Protocol;

namespace TMap.Server.Map;

/// <summary>
/// GM item grant (custom, docs/development/gm-item-grant.md): an operator in Happy mails one built item (upgrade level, glow, gem,
/// refine, up to six magic options) to a character here. The world forwards the request (<c>MW_CMITEMGRANT_REQ</c>); this is the trust
/// boundary, so every value is checked again against the charts and the craft code's own limits, the item is mailed like a gift
/// (<c>MailGift</c>, a package — journaled first since the issue #50 follow-up, so GigSuccess means durably journaled for
/// receipt-guarded delivery and GigMailFailed means the journal append itself failed), one audit row is written for success
/// and every failure, and the result goes back to the world.
/// </summary>
public sealed partial class MapService
{
    private const byte GigSuccess = 0, GigTarget = 1, GigInvalidItem = 2, GigInvalidValue = 3, GigMailFailed = 4, GigFail = 5;   // GMITEMGRANT_RESULT

    private const string GrantDefaultTitle = "GM delivery";

    private async Task OnMW_CMITEMGRANT_REQ(PacketReader r)
    {
        uint charId = r.ReadUInt32(), managerId = r.ReadUInt32();
        string op = r.ReadString(), targetName = r.ReadString();
        ushort itemId = r.ReadUInt16();
        byte count = r.ReadByte(), level = r.ReadByte(), glow = r.ReadByte(), gem = r.ReadByte(), refine = r.ReadByte();
        var magic = new byte[TmagicMax]; var value = new ushort[TmagicMax];
        for (int i = 0; i < TmagicMax; i++) magic[i] = r.ReadByte();
        for (int i = 0; i < TmagicMax; i++) value[i] = r.ReadUInt16();
        string title = r.ReadString(), msg = r.ReadString();

        byte ret;
        if (_state.FindByChar(charId) is not { Char: { } target }) ret = GigTarget;
        else
        {
            if (title.Length == 0) title = GrantDefaultTitle;
            ret = title.Length > MaxBoardTitle - 8 || msg.Length > MaxBoardText - 8      // NetString adds an 8-char prefix; also bounds the packet
                ? GigInvalidValue : ValidateItemGrant(itemId, count, level, glow, gem, refine, magic, value);
            if (ret == GigSuccess)
            {
                try
                {
                    var t = _templates.Item(itemId)!;
                    var item = new Item { TemplateId = itemId, Template = t, Count = count, Level = level, Gem = gem, RefineCur = refine,
                        GradeEffect = glow, DuraMax = t.DuraMax, DuraCur = t.DuraMax };
                    SetEndTime(item);
                    Item.AddPersistedMagic(item, magic, value, _templates);
                    LinkItemAttr(item);
                    bool mailed = await MailGift(target.CharId, target.Name, title, msg, PostPackage, 0, 0, 0, item, dropIfItemLost: true);
                    ret = mailed ? GigSuccess : GigMailFailed;
                }
                catch (Exception ex) { _log.LogWarning(ex, "GM item grant {Item} for {Target} failed.", itemId, targetName); ret = GigFail; }
            }
        }
        if (GmStore is { } db)
        {
            var row = new GmItemGrantLogRow(op, charId, targetName, itemId, count, level, glow, gem, refine, magic, value, ret);
            _ = EnqueueDbWrite(() => db.ItemGrantLogAsync(row));
        }
        var w = new PacketWriter(Msg.MW_CMITEMGRANT_ACK);
        w.WriteByte(ret); w.WriteUInt32(managerId);
        _world.Send(w);
    }

    /// <summary>The legal values of one grant, from the charts and the limits the craft code and the drops already use. A template that
    /// cannot take what is asked is <c>GigInvalidItem</c>; a number out of range, or a combination the craft code never makes, is
    /// <c>GigInvalidValue</c>.</summary>
    private byte ValidateItemGrant(ushort itemId, byte count, byte level, byte glow, byte gem, byte refine, byte[] magic, ushort[] value)
    {
        if (_templates.Item(itemId) is not { } t) return GigInvalidItem;
        if (count < 1 || count > Math.Max(t.Stack, (byte)1)) return GigInvalidValue;                   // a non-stackable item is 1
        if (level > ItemLevelMax || gem > GemMax || refine > t.RefineMax || glow >= IeCount) return GigInvalidValue;
        // IkUpgrade gate (Craft.cs:108) applies to the level an upgrade starts from, so the level below must be upgradable (level 24 itself has prob 0).
        if (level != 0 && _templates.ItemGradeProb[level - 1] == 0) return GigInvalidValue;
        if ((level != 0 || gem != 0) && t.CanGrade == 0) return GigInvalidItem;                        // IkUpgrade / IkGem: it.CanGrade
        if (glow != 0)
        {
            if (t.Kind is IkNoGradeEffect or IkBack) return GigInvalidItem;                             // IkChgGradeEffect: not a cloak
            if (level < MinGradeEffectLevel && t.Type != ItCostume) return GigInvalidValue;             // ... and level 17+ (costumes any)
        }

        var seen = new HashSet<byte>();
        var used = new List<MagicTemplate>();
        for (int i = 0; i < TmagicMax; i++)
        {
            if (magic[i] == 0) { if (value[i] != 0) return GigInvalidValue; continue; }                 // an empty slot carries no value
            if (t.CanMagic == 0) return GigInvalidItem;
            if (_templates.Magic(magic[i]) is not { } m || !seen.Add(magic[i])) return GigInvalidValue; // the option exists; no duplicate id
            if (!_templates.MagicsByKind.TryGetValue(t.Kind, out var pool) || !pool.Any(p => p.MagicId == m.MagicId))
                return GigInvalidItem;                                                                  // dwKind includes this item's kind
            // The rolled value is bounded by RareBound / MaxBound (MakeItemMagicValue); wMaxValue is only the display scale.
            if (value[i] < 1 || value[i] > Math.Max(m.RareBound, m.MaxBound)) return GigInvalidValue;
            if (m.ExclIndex != 0 && used.Any(o => o.ExclIndex == m.ExclIndex)) return GigInvalidValue;   // one option per exclusion group
            used.Add(m);
        }
        if ((level != 0 || gem != 0) && used.Any(m => m.OptionKind != 0)) return GigInvalidValue;      // IkUpgrade / IkGem: hasOptionKind
        return GigSuccess;
    }
}
