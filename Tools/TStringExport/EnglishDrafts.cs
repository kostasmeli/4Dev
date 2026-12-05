using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

// Phase 2 of the English restore: writes machine-translated / hand-reviewed English drafts for the records
// that had no English source, and verifies the final charts against the current (HEAD) ones.
sealed record DraftRecord(string File, string Id, string Field, string Original, string English, string Source, string? Via = null, bool Waive = false);

static class EnglishDrafts
{
    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    static readonly Encoding West = Encoding.GetEncoding(1252, EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback);
    static readonly Encoding East = Encoding.GetEncoding(1250, EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback);
    sealed record Rec(string File, string Id, string Field, string Text);

    // The plan (built by english-drafts-plan.py) holds one entry per record; inventory records without letters need no draft.
    public static void Apply(string inventoryPath, string planPath, string restoredDir, string currentDir, string outDir, string draftsPath, string[]? tokens = null)
    {
        if (Directory.Exists(outDir)) throw new IOException("Choose a new output directory.");
        ContentContract.Initialize(tokens ?? ContentTranslation.LoadTokens()); // throws when the client sources are missing
        var plan = JsonSerializer.Deserialize<List<DraftRecord>>(File.ReadAllText(planPath), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!
            .ToDictionary(d => d.File + "|" + d.Field);
        var inv = JsonDocument.Parse(File.ReadAllText(inventoryPath)).RootElement.GetProperty("noEnglishRecords").EnumerateArray()
            .Select(e => (File: e.GetProperty("file").GetString()!, Field: e.GetProperty("field").GetString()!, Text: e.GetProperty("text").GetString()!))
            .Where(r => ContentContract.HasLetters(r.Text)).ToList();
        var missing = inv.Where(r => !plan.ContainsKey(r.File + "|" + r.Field)).Select(r => r.File + "|" + r.Field).ToList();
        if (missing.Count != 0) { Directory.CreateDirectory(outDir); File.WriteAllLines(Path.Combine(outDir, "missing-drafts.txt"), missing); throw new InvalidDataException($"{missing.Count} records have no English draft; see missing-drafts.txt"); }
        CopyDir(restoredDir, outDir);
        foreach (var group in plan.Values.GroupBy(d => d.File))
        {
            string name = group.Key;
            string target = Path.Combine(outDir, name);
            if (name == "TClientCmd.tif") { foreach (var d in group) CheckDraft(d, d.Original); continue; }  // written by apply-ui-drafts.ts
            if (!File.Exists(target)) { Directory.CreateDirectory(Path.GetDirectoryName(target)!); File.Copy(Path.Combine(currentDir, name), target); }
            bool isString = name.EndsWith("TString.tcd", StringComparison.OrdinalIgnoreCase);
            byte[] bytes = File.ReadAllBytes(target), current = File.ReadAllBytes(Path.Combine(currentDir, name));
            var currentText = isString
                ? Archive.Read(current).Records.GroupBy(r => r.Id.ToString()).ToDictionary(g => g.Key, g => g.Last().Text)
                : ContentTranslation.Unique(ContentLocalizer.Parse(Path.GetFileName(name), current, East)).Fields.ToDictionary(f => f.Key, f => f.Text);
            foreach (var d in group)
            {
                if (!currentText.TryGetValue(d.Field, out var now) || now != d.Original) throw new InvalidDataException($"Original text changed: {name} {d.Field}");
                CheckDraft(d, now);
            }
            var map = group.ToDictionary(d => d.Field, d => d.English);
            if (isString)
            {
                var table = Archive.Read(bytes);
                var output = table.Records.Select(r => map.TryGetValue(r.Id.ToString(), out var m) ? r with { Text = m, StoredAsUnicode = false } : r).ToList();
                byte[] result = Archive.Write(table with { Records = output });
                var check = Archive.Read(result);
                if (!check.Records.Select(r => r.Id).SequenceEqual(table.Records.Select(r => r.Id)) || !check.Records.Zip(output).All(p => p.First.Text == p.Second.Text)) throw new InvalidDataException("TString read-back mismatch.");
                File.WriteAllBytes(target, result);
            }
            else
            {
                var d = ContentTranslation.Unique(ContentLocalizer.Parse(Path.GetFileName(name), bytes, East));
                foreach (var key in map.Keys) if (d.Fields.All(f => f.Key != key)) throw new InvalidDataException($"Field not found: {name} {key}");
                byte[] result = d.Rewrite(map, false, West);
                var check = ContentTranslation.Unique(ContentLocalizer.Parse(Path.GetFileName(name), result, West, d.Layout));
                if (!d.Rewrite([], true).AsSpan().SequenceEqual(check.Rewrite([], true))) throw new InvalidDataException("Non-text data changed: " + name);
                if (!d.Fields.Select(f => f.Key).SequenceEqual(check.Fields.Select(f => f.Key))) throw new InvalidDataException("Field identities changed: " + name);
                foreach (var f in check.Fields) if (map.TryGetValue(f.Key, out var want) && f.Text != want) throw new InvalidDataException("Text read-back mismatch: " + f.Key);
                int max = check.Fields.Select(f => f.Wide ? f.Text.Length * 2 : f.Text.Length).DefaultIfEmpty(0).Max();
                if (name == "TQuest.mpq" && max > 1536) throw new InvalidDataException("Quest text exceeds the client's 1536-byte reader limit.");
                File.WriteAllBytes(target, result);
            }
        }
        var ordered = plan.Values.OrderBy(d => d.File, StringComparer.Ordinal).ThenBy(d => long.TryParse(d.Id, out var n) ? n : -1).ThenBy(d => d.Field, StringComparer.Ordinal).ToList();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(draftsPath))!);
        File.WriteAllText(draftsPath, "[" + (char)10 + string.Join("," + (char)10, ordered.Select(d => JsonSerializer.Serialize(d, Json))) + (char)10 + "]" + (char)10, new UTF8Encoding(false));
        Console.WriteLine($"Applied {plan.Count} drafts ({plan.Values.Count(d => d.Source == "draft-mt")} draft-mt, {plan.Values.Count(d => d.Source == "draft-hand")} draft-hand, {plan.Values.Count(d => d.Source == "draft-auto")} draft-auto) to {outDir}.");
    }

    // Every draft keeps the placeholders, numbers, line breaks and the counts of '?', '*' and '%' of the original and is plain CP1252.
    // The waiver (only printf arguments must match) exists for TString.tcd alone.
    static void CheckDraft(DraftRecord d, string original)
    {
        if (d.Original != original) throw new InvalidDataException($"Original text changed: {d.File} {d.Field}");
        if (d.Waive && d.File != "Tcd/TString.tcd") throw new InvalidDataException($"A contract waiver is only allowed in TString.tcd: {d.File} {d.Field}");
        bool printf = Archive.FormatTokens(d.Original).SequenceEqual(Archive.FormatTokens(d.English));
        // UI captions are not parsed for engine tokens: printf arguments and line breaks are what matters there.
        bool contract = d.File == "TClientCmd.tif" ? printf && d.Original.Count(x => x == (char)10) == d.English.Count(x => x == (char)10) : d.Waive ? printf : ContentContract.Safe(d.Original, d.English);
        if (!contract) throw new InvalidDataException($"Text contract changed: {d.File} {d.Field}: {d.Original} -> {d.English}");
        foreach (char c in "?*%")
            if (d.Original.Count(x => x == c) != d.English.Count(x => x == c)) throw new InvalidDataException($"Count of '{c}' changed: {d.File} {d.Field}: {d.Original} -> {d.English}");
        West.GetBytes(d.English); // must be CP1252-encodable
    }

    // Final verification (allowed = proper names, one per line, that may keep their Czech-only letters): every changed chart keeps all non-text bytes of the HEAD chart; reports remaining non-ASCII text.
    public static (int Problems, int Leftovers) Verify(string headDir, string finalDir, string reportPath, string[] allowed, string[]? tokens = null, bool checkUi = true)
    {
        ContentContract.Initialize(tokens ?? ContentTranslation.LoadTokens());
        var allow = allowed.ToHashSet(); var problems = new List<string>(); var leftovers = new List<object>(); int files = 0, fields = 0, nonAscii = 0, skippedIdentical = 0; var skippedNames = new List<string>();
        foreach (string path in Directory.EnumerateFiles(finalDir, "*", SearchOption.AllDirectories))
        {
            string name = Path.GetRelativePath(finalDir, path).Replace('\\', '/');
            if (!(name.StartsWith("Tcd/", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".tcd", StringComparison.OrdinalIgnoreCase)) && name != "TQuest.mpq") continue;
            byte[] fin = File.ReadAllBytes(path), head = File.ReadAllBytes(Path.Combine(headDir, name)); files++;
            void Scan(string id, string field, string text, bool wide)
            {
                fields++;
                if (Regex.IsMatch(text, @"[^\x00-\x7f]")) nonAscii++;
                if ((wide || CzechLetters(allow.Aggregate(text, (t, w) => t.Replace(w, ""))))) leftovers.Add(new { file = name, id, field, wide, text });
            }
            if (name.EndsWith("TString.tcd", StringComparison.OrdinalIgnoreCase))
            {
                var a = Archive.Read(head); var b = Archive.Read(fin);
                if (b.Nation != "UNITEDKINGDOM" || b.CodePage != 1252) problems.Add(name + ": nation is " + b.Nation);
                if (!Archive.Write(b).AsSpan().SequenceEqual(fin)) problems.Add(name + ": round trip failed");
                if (!a.Records.Select(r => r.Id).SequenceEqual(b.Records.Select(r => r.Id))) problems.Add(name + ": IDs/order changed");
                foreach (var r in b.Records) Scan(r.Id.ToString(), r.Id.ToString(), r.Text, r.StoredAsUnicode);
                foreach (var (x, y) in a.Records.Zip(b.Records)) if (x.Id != 0 && !Archive.FormatTokens(x.Text).SequenceEqual(Archive.FormatTokens(y.Text))) problems.Add($"{name}: printf contract changed for {x.Id}"); else if (x.Id != 0 && x.Text.Count(c => c == (char)37) != y.Text.Count(c => c == (char)37)) problems.Add($"{name}: count of percent signs changed for {x.Id}");
                continue;
            }
            ContentDocument h0;
            try { h0 = ContentTranslation.Unique(ContentLocalizer.Parse(Path.GetFileName(name), head, East)); }
            catch (InvalidDataException e) when (e.Message.StartsWith("Unknown content schema") || e.Message.StartsWith("No validated record layout")) { files--; skippedIdentical++; skippedNames.Add(name + ": " + e.Message); continue; }  // no text schema for this chart
            var h = h0;
            var f = ContentTranslation.Unique(ContentLocalizer.Parse(Path.GetFileName(name), fin, West));
            if (!f.Rewrite([], false, West).AsSpan().SequenceEqual(fin)) problems.Add(name + ": round trip failed");
            if (!h.Rewrite([], true).AsSpan().SequenceEqual(f.Rewrite([], true))) problems.Add(name + ": non-text data differs from HEAD");
            if (!h.Fields.Select(x => x.Key).SequenceEqual(f.Fields.Select(x => x.Key))) problems.Add(name + ": field identities differ");
            foreach (var (x, y) in h.Fields.Zip(f.Fields))
            {
                Scan(y.Key.Split('/')[0], y.Key, y.Text, y.Wide);
                if (x.Text != y.Text && !ContentContract.Signature(x.Text).SequenceEqual(ContentContract.Signature(y.Text))) problems.Add($"{name} {y.Key}: placeholder signature changed");
                if (x.Text != y.Text && x.Text.Count(c => c == (char)37) != y.Text.Count(c => c == (char)37)) problems.Add($"{name} {y.Key}: count of percent signs changed");
            }
            if (name == "TQuest.mpq" && f.Fields.Max(x => x.Wide ? x.Text.Length * 2 : x.Text.Length) > 1536) problems.Add("TQuest.mpq: text over 1536 bytes");
        }
        File.WriteAllText(reportPath, JsonSerializer.Serialize(new { files, fields, nonAsciiFieldsInTotal = nonAscii, chartsWithoutTextSkipped = skippedIdentical, skippedNames, problems, czechOrWideText = leftovers }, new JsonSerializerOptions(Json) { WriteIndented = true }));
        Console.WriteLine($"Verified {files} files, {fields} text fields: {problems.Count} problems, {leftovers.Count} fields with Czech letters or UTF-16 text remaining ({nonAscii} fields have other non-ASCII characters such as typographic quotes or accented names). Report: {reportPath}");
        foreach (var p in problems.Take(20)) Console.WriteLine("  PROBLEM " + p);
        // The compiled UI has its own codec: the TypeScript verifier checks structure and caption languages. A missing file or script is an error, not a skip.
        if (checkUi)
        {
            string tif = Path.Combine(finalDir, "TClientCmd.tif"), headTif = Path.Combine(headDir, "TClientCmd.tif");
            string script = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "verify-ui-english.ts"));
            if (!File.Exists(tif) || !File.Exists(headTif)) throw new FileNotFoundException("TClientCmd.tif must exist in both the previous and the final directory.", File.Exists(tif) ? headTif : tif);
            if (!File.Exists(script)) throw new FileNotFoundException("The UI verifier script is missing.", script);
            var run = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("node", $"\"{script}\" \"{headTif}\" \"{tif}\" \"{Path.ChangeExtension(reportPath, ".ui.json")}\"") { UseShellExecute = false })
                ?? throw new InvalidOperationException("Could not start node for the UI verifier.");
            run.WaitForExit();
            if (run.ExitCode != 0) problems.Add("TClientCmd.tif: verify-ui-english.ts reported findings");
        }
        if (problems.Count != 0) Environment.ExitCode = 1;
        return (problems.Count, leftovers.Count);
    }

    // A leftover Czech field keeps its CP1250 bytes: read back as CP1250 they show a Czech-only letter.
    static bool CzechLetters(string text)
    {
        try { return Regex.IsMatch(East.GetString(West.GetBytes(text)), "[ěščřžťďňůĚŠČŘŽŤĎŇŮ]"); }
        catch (EncoderFallbackException) { return true; }
    }

    static void CopyDir(string from, string to)
    {
        foreach (string p in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(from, p);
            if (rel.EndsWith(".json")) continue; // reports
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(to, rel))!);
            File.Copy(p, Path.Combine(to, rel));
        }
    }
}
