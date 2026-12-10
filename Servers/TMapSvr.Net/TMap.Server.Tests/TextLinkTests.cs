using TMap.Server.Map;
using Xunit;

namespace TMap.Server.Tests;

/// <summary>Pins the item chat-link wire format against C++ <c>CTTextLinkData::PackItem</c> (TTextLinkData.cpp) and
/// <c>CTTextLinker::MakeItemNetText</c> (TTextLinker.cpp): the expected strings are derived by hand from the C++.</summary>
public class TextLinkTests
{
    // 0x02 + the byte for each non-zero byte, a single 0x03 for a zero byte.
    private static string Bytes(params byte[] b) => string.Concat(b.Select(x => x == 0 ? "\u0003" : "\u0002" + (char)x));

    private static Item Plain() => new() { TemplateId = 0x0102 };

    [Fact]
    public void ItemLink_FieldOrderWidthsAndMarks()
    {
        var it = new Item
        {
            TemplateId = 0x0102, Level = 5, Gem = 0, DuraCur = 0x01020304, DuraMax = 0, RefineCur = 3, RefineMax = 7,
            GLevel = 2, MoggItemId = 0x0A0B, GradeEffect = 9, EndTime = 0x1122,
        };
        it.Ext[Item.IevWrap] = 1; it.Ext[Item.IevEld] = 4; it.Ext[Item.IevCompanion] = 0x0C0D;
        it.Magic.Add(new MagicOption(20, 0x0304)); it.Magic.Add(new MagicOption(10, 0x0001));   // sent in id order

        string expected = Bytes(2, 0, 0, 0)                      // DWORD TTEXT_LINK_TYPE_ITEM (2)
            + Bytes(0x02, 0x01)                                  // WORD item id
            + Bytes(5, 0)                                        // level, gem
            + Bytes(0x04, 0x03, 0x02, 0x01) + Bytes(0, 0, 0, 0)  // dura cur, dura max
            + Bytes(3, 7, 2)                                     // refine cur, template refine max, glevel
            + Bytes(1, 4)                                        // wrap, eld
            + Bytes(0x0B, 0x0A) + Bytes(0x0D, 0x0C)              // mogg item id, companion
            + Bytes(9)                                           // grade effect
            + Bytes(0x22, 0x11, 0, 0, 0, 0, 0, 0)                // __time64_t end time
            + Bytes(10, 1, 0) + Bytes(20, 0x04, 0x03);           // magic id, WORD value
        Assert.Equal(expected, MapService.ItemLink(it));
    }

    [Fact]
    public void ItemLink_ZeroByteBecomesSingleMark03()
    {
        // type DWORD 02 00 00 00 -> 02 02 | 03 03 03, then the item id 02 01 -> 02 02 02 01
        Assert.StartsWith("\u0002\u0002\u0003\u0003\u0003\u0002\u0002\u0002\u0001", MapService.ItemLink(Plain()));
    }

    [Fact]
    public void ItemNetText_OneItem_HeaderLengthsThenLinkThenBody()
    {
        string link = MapService.ItemLink(Plain());
        // header = "%04X%04X"(link length, body position) + link; whole = "%04X%04X"(header length, body length) + header + body
        string header = $"{link.Length:X4}0004" + link;
        Assert.Equal($"{header.Length:X4}0008" + header + "Got  now", MapService.ItemNetText("Got %s now", Plain()));
    }

    [Fact]
    public void ItemNetText_TextOnlyOverflow_TruncatesBodyTo504()
    {
        // 512 (TCHAT_CHAR_MAX) - 8 (TCHAT_DWORD_SIZE) leaves 504 characters of body.
        Assert.Equal("000001F8" + new string('a', 504), MapService.ItemNetText(new string('a', 600), Plain()));
    }

    [Fact]
    public void ItemNetText_LinkThatDoesNotFit_IsDropped()
    {
        string link = MapService.ItemLink(Plain());
        int prefix = 512 - 8 - (link.Length + 8) + 1;           // the link would take the size one past 512
        Assert.Equal($"0000{prefix:X4}" + new string('a', prefix), MapService.ItemNetText(new string('a', prefix) + "%s", Plain()));
    }
}
