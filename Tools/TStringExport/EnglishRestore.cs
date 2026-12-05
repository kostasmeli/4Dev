using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

// Reverse of --apply-content/--merge: writes English text from an older chart set into the CURRENT
// charts by record/field ID, keeping every non-text byte of the current files.
static class EnglishRestore
{
    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    // Replacement decoding keeps undefined bytes parseable; every written English string is encoded strictly.
    static readonly Encoding West = Encoding.GetEncoding(1252, EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback);
    static readonly Encoding East = Encoding.GetEncoding(1250, EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback);
    static readonly Regex NonAscii = new(@"[^\x00-\x7f]");
    // Untranslated Korean (CP949 bytes read as CP1252) shows up as runs of high characters; real English text rarely has two.
    static readonly Regex KoreanBytes = new(@"[\u0080-ÿ]{2,}");
    static bool LooksKorean(string s)
    {
        string t = Regex.Replace(s, @"[%\s]", "");   // mojibake can be split by spaces and percent signs
        int high = t.Count(c => c >= 0x80 && c <= 0xff);
        return KoreanBytes.Matches(t).Count >= 2 || KoreanBytes.IsMatch(t) && t.Length <= 12 && KoreanBytes.Match(t).Length * 2 >= t.Length || high >= 4 && high * 2 >= t.Length;
    }

    // The same ID can hold different content in the old and the Gameforge chart. Conservative checks: percent signs,
    // a very different length, two long texts that share no capitalised name, and for quest speaker names (/6) and titles (/0)
    // a missing shared name stem.
    static string? Mismatch(string english, string current, string field = "")
    {
        if (english.Count(c => c == '%') != current.Count(c => c == '%')) return "percent signs differ";
        int a = english.Length, b = current.Length;
        if (Math.Max(a, b) >= 40 && (a > b * 3 || b > a * 3)) return "length ratio";
        var ca = Names(english); var cb = Names(current);
        if (Math.Max(a, b) >= 80 && ca.Count >= 2 && cb.Count >= 2 && !ca.Overlaps(cb)) return "no shared names";
        if (Regex.IsMatch(field, @"^quest:[0-9]+/6$"))
        {
            // Speaker names are proper names ("Zpráva od Noela" = "Message from Noel"): when the Gameforge name is one, the old text must share it.
            string cn = StripMessage(current), en = StripMessage(english);
            if (ProperName(cn) && ProperName(en) && !Stems(cn).Overlaps(Stems(en))) return "speaker name differs";
        }
        else if (Regex.IsMatch(field, @"^quest:[0-9]+/0$") && cb.Count >= 1 && !cb.Overlaps(Stems(english))) return "title names differ";
        return null;
    }
    static HashSet<string> Names(string s) => Regex.Matches(s, @"(?<![.!?]\s)(?<!^)\b\p{Lu}\p{Ll}{3,}").Select(m => m.Value[..4].ToLowerInvariant()).ToHashSet();
    static readonly HashSet<string> Filler = ["zprava", "message", "from", "the"];
    static HashSet<string> Stems(string s) => Regex.Matches(s, @"\p{L}{3,}").Select(m => Fold(m.Value)).Where(w => !Filler.Contains(w) && w != "od").Select(w => w[..Math.Min(4, w.Length)]).ToHashSet();
    static string StripMessage(string s) => Regex.Replace(s.Trim(), @"^(Zpráva od|Message from) ", "");
    static bool ProperName(string s) => Regex.IsMatch(s, @"^\p{Lu}\p{L}+( \p{Lu}\p{L}+){0,2}$");
    static string Fold(string w) => new string(w.Normalize(NormalizationForm.FormD).Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray()).ToLowerInvariant();

    sealed record Missing(string File, string Id, string Field, string Text, string Reason, bool LooksCzech);

    public static void Run(string englishDir, string currentDir, string output, string[]? tokens = null)
    {
        if (Directory.Exists(output)) throw new IOException("Choose a new output directory.");
        ContentContract.Initialize(tokens ?? ContentTranslation.LoadTokens()); // throws when the client sources are missing
        var files = new List<object>(); var missing = new List<Missing>(); var notes = new List<object>();
        var names = Directory.EnumerateFiles(Path.Combine(currentDir, "Tcd"), "*.tcd").Select(p => "Tcd/" + Path.GetFileName(p)).Order(StringComparer.OrdinalIgnoreCase).ToList();
        names.Add("TQuest.mpq");
        foreach (string name in names)
        {
            string cur = Path.Combine(currentDir, name), eng = Path.Combine(englishDir, name);
            if (!File.Exists(cur) || new FileInfo(cur).Length == 0) continue;
            byte[] curBytes = File.ReadAllBytes(cur);
            byte[]? engBytes = File.Exists(eng) ? File.ReadAllBytes(eng) : null;
            string result = Path.Combine(output, name);
            try
            {
                files.Add(name.EndsWith("TString.tcd", StringComparison.OrdinalIgnoreCase)
                    ? RestoreString(name, curBytes, engBytes, result, missing, notes)
                    : RestoreContent(name, curBytes, engBytes, result, missing, notes));
            }
            catch (InvalidDataException e) when (e.Message.StartsWith("Unknown content schema"))
            { files.Add(new { file = name, status = "no-schema", bytes = curBytes.Length, identicalToEnglish = engBytes?.AsSpan().SequenceEqual(curBytes), englishExists = engBytes is not null }); }
        }
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "inventory.json"), JsonSerializer.Serialize(new
        {
            totals = new { files = files.Count, noEnglish = missing.Count, noEnglishLooksCzech = missing.Count(m => m.LooksCzech), noEnglishByReason = missing.GroupBy(m => m.Reason).ToDictionary(g => g.Key, g => g.Count()) },
            files, notes, noEnglishRecords = missing,
        }, Json));
        Console.WriteLine($"Restored English into {files.Count} files; {missing.Count} records have no usable English source. See {Path.Combine(output, "inventory.json")}.");
    }

    static object RestoreContent(string name, byte[] curBytes, byte[]? engBytes, string result, List<Missing> missing, List<object> notes)
    {
        string baseName = Path.GetFileName(name);
        var cur = ContentTranslation.Unique(ContentLocalizer.Parse(baseName, curBytes, East));
        if (!cur.Rewrite([], false, East).AsSpan().SequenceEqual(curBytes)) throw new InvalidDataException("Source round-trip failed: " + name);
        ContentDocument? eng = null; string? engError = null;
        if (engBytes is not null)
            try
            {
                eng = ContentTranslation.Unique(ContentLocalizer.Parse(baseName, engBytes, West));
                if (!eng.Rewrite([], false, West).AsSpan().SequenceEqual(engBytes)) throw new InvalidDataException("English round-trip failed");
            }
            catch (Exception e) when (e is InvalidDataException or EndOfStreamException or ArgumentOutOfRangeException or OverflowException) { eng = null; engError = e.Message; }
        var byKey = eng?.Fields.ToDictionary(f => f.Key) ?? [];
        var replacements = new Dictionary<string, string>(); int unchanged = 0, noEnglish = 0, contract = 0, numbers = 0;
        foreach (var f in cur.Fields)
        {
            string row = f.Key.Split('/')[0].Split('#')[0];
            void Miss(string reason) { missing.Add(new(name, row, f.Key, f.Text, reason, NonAscii.IsMatch(f.Text))); }
            if (NoText(f.Text)) { unchanged++; continue; }
            if (!byKey.TryGetValue(f.Key, out var e)) { noEnglish++; Miss(eng is null ? (engBytes is null ? "no English file" : "English file unparseable") : "no English record"); continue; }
            if (e.Text == f.Text) { unchanged++; continue; }
            // The old chart may already hold the same non-ASCII bytes (Czech text from an earlier import): that is not an English source.
            if (!e.Wide && !f.Wide && SameHighBytes(e.Text, f.Text)) { noEnglish++; Miss("English source is Czech (identical bytes)"); continue; }
            if (string.IsNullOrWhiteSpace(e.Text)) { noEnglish++; Miss("English empty"); continue; }
            if (LooksKorean(e.Text)) { noEnglish++; Miss("English source is untranslated Korean"); continue; }
            if (Mismatch(e.Text, f.Text, f.Key) is { } why) { noEnglish++; Miss("restore-mismatch (" + why + ")"); notes.Add(new { file = name, row, field = f.Key, kind = "restore-mismatch", why, english = e.Text, current = f.Text }); continue; }
            if (!ContentContract.Signature(e.Text).SequenceEqual(ContentContract.Signature(f.Text))) { contract++; Miss("placeholder mismatch with English"); continue; }
            try { (e.Wide ? Encoding.Unicode : West).GetBytes(e.Text); } catch (EncoderFallbackException) { noEnglish++; Miss("English not encodable"); continue; }
            if (!ContentContract.Numbers(e.Text).SequenceEqual(ContentContract.Numbers(f.Text))) { numbers++; notes.Add(new { file = name, row, field = f.Key, kind = "numbers differ (restored)", english = e.Text, current = f.Text }); }
            replacements[f.Key] = e.Text;
        }
        // Entity check: compare the fixed non-text tail of each row with the English row of the same ID.
        var suspects = new List<object>(); string? tailNote = null; int tailChanged = 0, tailCompared = 0;
        if (eng is not null && Tail(cur.Layout) is int tail)
        {
            if (Tail(eng.Layout) != tail) tailNote = $"row layouts differ: English {eng.Layout}, current {cur.Layout}";
            else
            {
                var lastE = LastFields(eng);
                foreach (var (row, f) in LastFields(cur))
                {
                    if (!lastE.TryGetValue(row, out var g) || !replacements.Keys.Any(k => k.StartsWith(row.Split('#')[0] + "/"))) continue;
                    int diff = 0; for (int i = 0; i < tail; i++) if (cur.Bytes[f.End + i] != eng.Bytes[g.End + i]) diff++;
                    tailCompared++; if (diff != 0) tailChanged++;
                    if (diff * 2 > tail) suspects.Add(new { row, differingTailBytes = diff, tail, current = f.Text, english = g.Text });
                }
            }
        }
        // Rows present in both files whose field list differs (e.g. quest terms, TInfo detail lines) were reshaped after the English version.
        var reshaped = new List<string>();
        if (eng is not null)
        {
            var ce = eng.Fields.GroupBy(f => f.Key.Split('/')[0]).ToDictionary(g => g.Key, g => string.Join(",", g.Select(f => f.Key)));
            foreach (var g in cur.Fields.GroupBy(f => f.Key.Split('/')[0]))
                if (ce.TryGetValue(g.Key, out var other) && other != string.Join(",", g.Select(f => f.Key))) reshaped.Add(g.Key);
        }
        string? sha = null;
        if (replacements.Count != 0)
        {
            byte[] outBytes = cur.Rewrite(replacements, false, West);
            var check = ContentTranslation.Unique(ContentLocalizer.Parse(baseName, outBytes, West, cur.Layout));
            if (!cur.Rewrite([], true).AsSpan().SequenceEqual(check.Rewrite([], true))) throw new InvalidDataException("Non-text data changed: " + name);
            if (!cur.Fields.Select(f => f.Key).SequenceEqual(check.Fields.Select(f => f.Key))) throw new InvalidDataException("Field identities changed: " + name);
            foreach (var f in check.Fields) if (replacements.TryGetValue(f.Key, out var want) && f.Text != want) throw new InvalidDataException("Text read-back mismatch: " + f.Key);
            // The client reads narrow text one byte per character; wide text counts two.
            int maxBytes = check.Fields.Select(f => f.Wide ? f.Text.Length * 2 : f.Text.Length).DefaultIfEmpty(0).Max();
            if (name == "TQuest.mpq" && maxBytes > 1536) throw new InvalidDataException("Quest text exceeds the client's 1536-byte reader limit.");
            Directory.CreateDirectory(Path.GetDirectoryName(result)!); File.WriteAllBytes(result, outBytes);
            sha = Convert.ToHexString(SHA256.HashData(outBytes));
        }
        return new { file = name, status = replacements.Count != 0 ? "restored" : "unchanged", layout = cur.Layout, englishLayout = eng?.Layout, englishError = engError, fields = cur.Fields.Count,
            restored = replacements.Count, unchanged, noEnglish, placeholderMismatch = contract, numbersDiffer = numbers, tailRowsCompared = tailCompared, tailRowsWithAnyChange = tailChanged, reshapedRows = reshaped.Count, reshapedSample = reshaped.Take(30), suspectRows = suspects.Count, tailNote, suspects = suspects.Take(100), resultSha256 = sha };
    }

    // Lists fields whose text differs between two versions of one chart (for example before/after a content commit).
    public static void TextDiff(string name, string before, string after)
    {
        var a = ContentTranslation.Unique(ContentLocalizer.Parse(name, File.ReadAllBytes(before), East)).Fields.ToDictionary(f => f.Key);
        var b = ContentTranslation.Unique(ContentLocalizer.Parse(name, File.ReadAllBytes(after), East)).Fields.ToDictionary(f => f.Key);
        var rows = a.Keys.Union(b.Keys).Where(k => a.GetValueOrDefault(k)?.Text != b.GetValueOrDefault(k)?.Text)
            .Select(k => new { key = k, before = a.GetValueOrDefault(k)?.Text, after = b.GetValueOrDefault(k)?.Text });
        Console.WriteLine(JsonSerializer.Serialize(rows, Json));
    }

    // Dumps key<TAB>text for a chart (decoded as CP1252) or a TString table, for terminology lookups.
    public static void Dump(string name, string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        var lines = name.EndsWith("TString.tcd", StringComparison.OrdinalIgnoreCase)
            ? Archive.Read(bytes).Records.Select(r => r.Id + "\t" + r.Text)
            : ContentLocalizer.Parse(name, bytes, West).Fields.Select(f => f.Key + "\t" + f.Text);
        Console.WriteLine(string.Join("\n", lines.Select(l => l.Replace("\r", "").Replace("\n", "\u00b6"))));
    }

    // True when the old chart holds the very same non-ASCII bytes as the current one (i.e. the "English" source is already Czech).
    // "Technical" in the forward pass means no two ASCII letters in a row, which wrongly hides Czech words such as "Vítěz".
    static bool NoText(string s) => !ContentContract.HasLetters(s) || s.StartsWith(".\\") || s.StartsWith("http", StringComparison.OrdinalIgnoreCase);

    static bool SameHighBytes(string english, string current)
    {
        try { byte[] b = East.GetBytes(current); return b.Any(x => x >= 0x80) && West.GetString(b) == english; }
        catch (EncoderFallbackException) { return false; }
    }

    static int? Tail(string layout) => layout.StartsWith("fixed:") ? int.Parse(layout[6..]) : layout.StartsWith("skill:") ? int.Parse(layout.Split(':')[2]) : null;

    static Dictionary<string, ContentField> LastFields(ContentDocument doc)
    {
        var last = new Dictionary<string, ContentField>();
        foreach (var f in doc.Fields) { int hash = f.Key.IndexOf('#'); last[f.Key.Split('/')[0].Split('#')[0] + (hash < 0 ? "" : f.Key[hash..])] = f; }
        return last;
    }

    static object RestoreString(string name, byte[] curBytes, byte[]? engBytes, string result, List<Missing> missing, List<object> notes)
    {
        var cur = Archive.Read(curBytes);
        if (!Archive.Write(cur).AsSpan().SequenceEqual(curBytes)) throw new InvalidDataException("Source round-trip failed: " + name);
        var eng = Archive.Read(engBytes ?? throw new InvalidDataException("English TString.tcd is required."));
        if (!Archive.Write(eng).AsSpan().SequenceEqual(engBytes)) throw new InvalidDataException("English round-trip failed: " + name);
        if (eng.Nation != "UNITEDKINGDOM") throw new InvalidDataException("Expected English nation UNITEDKINGDOM, found " + eng.Nation);
        var english = eng.Records.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.Last());
        var west = Encoding.GetEncoding(1252, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        int restored = 0, unchanged = 0, noEnglish = 0, mismatch = 0, unicode = 0; var output = new List<Entry>();
        foreach (var r in cur.Records)
        {
            string text = r.Text; bool wide = r.StoredAsUnicode;
            if (r.Id == 0) { text = "UNITEDKINGDOM"; wide = false; restored++; }
            else if (!english.TryGetValue(r.Id, out var e)) { noEnglish++; missing.Add(new(name, r.Id.ToString(), r.Id.ToString(), r.Text, "no English record", NonAscii.IsMatch(r.Text))); }
            else if (e.Text == r.Text) unchanged++;
            else if (!e.StoredAsUnicode && !r.StoredAsUnicode && SameHighBytes(e.Text, r.Text)) { noEnglish++; missing.Add(new(name, r.Id.ToString(), r.Id.ToString(), r.Text, "English source is Czech (identical bytes)", true)); }
            else if (LooksKorean(e.Text)) { noEnglish++; missing.Add(new(name, r.Id.ToString(), r.Id.ToString(), r.Text, "English source is untranslated Korean", NonAscii.IsMatch(r.Text))); }
            else if (Mismatch(e.Text, r.Text) is { } why) { noEnglish++; missing.Add(new(name, r.Id.ToString(), r.Id.ToString(), r.Text, "restore-mismatch (" + why + ")", NonAscii.IsMatch(r.Text))); notes.Add(new { file = name, row = r.Id.ToString(), field = r.Id.ToString(), kind = "restore-mismatch", why, english = e.Text, current = r.Text }); }
            else if (!Archive.FormatTokens(e.Text).SequenceEqual(Archive.FormatTokens(r.Text)))
            { mismatch++; missing.Add(new(name, r.Id.ToString(), r.Id.ToString(), r.Text, "printf mismatch with English", NonAscii.IsMatch(r.Text))); }
            else { text = e.Text; wide = e.StoredAsUnicode; restored++; }
            // Czech text kept for the MT phase must still be writable in the English code page.
            if (!wide) try { west.GetBytes(text); } catch (EncoderFallbackException) { wide = true; unicode++; }
            output.Add(r with { Text = text, StoredAsUnicode = wide });
        }
        byte[] outBytes = Archive.Write(new Table("UNITEDKINGDOM", 1252, output));
        var check = Archive.Read(outBytes);
        if (check.Nation != "UNITEDKINGDOM" || check.CodePage != 1252 || check.Records.Count != cur.Records.Count
            || !check.Records.Select(r => r.Id).SequenceEqual(cur.Records.Select(r => r.Id))
            || !check.Records.Zip(output).All(p => p.First.Text == p.Second.Text)) throw new InvalidDataException("TString read-back mismatch.");
        Directory.CreateDirectory(Path.GetDirectoryName(result)!); File.WriteAllBytes(result, outBytes);
        return new { file = name, status = "restored", fields = cur.Records.Count, restored, unchanged, noEnglish, printfMismatch = mismatch, czechKeptAsUtf16 = unicode, resultSha256 = Convert.ToHexString(SHA256.HashData(outBytes)) };
    }
}

static class TranslationMemory
{
    static readonly Encoding West = Encoding.GetEncoding(1252, EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback);
    static readonly Encoding East = Encoding.GetEncoding(1250, EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback);

    // Pairs every field that differs between the HEAD chart (Czech) and its restored English chart: [file, key, czech, english].
    public static void Export(string headDir, string englishDir, string output)
    {
        var pairs = new List<string[]>();
        foreach (string path in Directory.EnumerateFiles(englishDir, "*", SearchOption.AllDirectories))
        {
            string name = Path.GetRelativePath(englishDir, path).Replace('\\', '/');
            if (!(name.EndsWith(".tcd", StringComparison.OrdinalIgnoreCase) || name == "TQuest.mpq")) continue;
            string baseName = Path.GetFileName(name);
            if (name.EndsWith("TString.tcd", StringComparison.OrdinalIgnoreCase))
            {
                var cs = Archive.Read(File.ReadAllBytes(Path.Combine(headDir, name))); var en = Archive.Read(File.ReadAllBytes(path));
                var enById = en.Records.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.Last().Text);
                foreach (var a in cs.Records) if (a.Id != 0 && enById.TryGetValue(a.Id, out var b) && a.Text != b) pairs.Add([name, a.Id.ToString(), a.Text, b]);
                continue;
            }
            var h = ContentTranslation.Unique(ContentLocalizer.Parse(baseName, File.ReadAllBytes(Path.Combine(headDir, name)), East));
            var e = ContentTranslation.Unique(ContentLocalizer.Parse(baseName, File.ReadAllBytes(path), West));
            var byKey = e.Fields.ToDictionary(x => x.Key);
            foreach (var a in h.Fields) if (byKey.TryGetValue(a.Key, out var b) && a.Text != b.Text) pairs.Add([name, a.Key, a.Text, b.Text]);
        }
        File.WriteAllText(output, JsonSerializer.Serialize(pairs, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        Console.WriteLine($"{pairs.Count} Czech/English pairs written to {output}.");
    }
}
