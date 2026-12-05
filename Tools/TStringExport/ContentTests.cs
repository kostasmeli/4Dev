using System.Text;

static class ContentTests
{
    public static void Run()
    {
        string legacy=Encoding.GetEncoding(1252).GetString(Encoding.GetEncoding(949).GetBytes("관문 경비대장"));
        if(LegacyNpc.Translate(legacy,"20811/1")!="Velitel stráže brány")throw new Exception("Legacy NPC encoding/role regression.");
        ContentContract.Initialize(["/ItemNormal","/Grade"]);
        if(!ContentContract.Technical("/ItemSet/SetItemName") || !ContentContract.Technical("/UseTime"))throw new Exception("Legacy tokens must remain technical.");
        if(!ContentContract.Safe("Bring 12 objects to %s.\n/UseTime","Přines 12 předmětů pro %s.\n/UseTime"))throw new Exception("Valid contract rejected.");
        foreach(string bad in new[]{"Přines 13 předmětů pro %s.\n/UseTime","Přines 12 předmětů pro %u.\n/UseTime","Přines 12 předmětů pro %s. /UseTime"})
            if(ContentContract.Safe("Bring 12 objects to %s.\n/UseTime",bad))throw new Exception("Broken text contract accepted.");
        foreach(bool wide in new[]{false,true})
        {
            using var stream=new MemoryStream();using var w=new BinaryWriter(stream,Encoding.UTF8,true);
            w.Write((ushort)1);w.Write(71u);
            if(wide){w.Write((byte)255);w.Write((ushort)65534);w.Write((byte)4);w.Write(Encoding.Unicode.GetBytes("Gate"));}
            else{w.Write((byte)4);w.Write(Encoding.ASCII.GetBytes("Gate"));}
            w.Write(Enumerable.Range(0,55).Select(i=>(byte)i).ToArray());
            byte[] original=stream.ToArray();var a=ContentLocalizer.Parse("TRegion.tcd",original,Encoding.GetEncoding(1252));
            string text=string.Concat(Enumerable.Repeat("Přízračná brána ",30));
            byte[] result=a.Rewrite(new(){{"71/0",text}});var b=ContentLocalizer.Parse("TRegion.tcd",result,ContentLocalizer.Czech,a.Layout);
            if(b.Fields.Single().Text!=text||b.Fields.Single().Wide!=wide||!a.Rewrite([],true).SequenceEqual(b.Rewrite([],true)))throw new Exception("CString length/encoding/structure regression.");
            if(!a.Bytes.SequenceEqual(original))throw new Exception("Source was mutated.");
        }
        using(var stream=new MemoryStream())
        {
            using var w=new BinaryWriter(stream,Encoding.UTF8,true);
            void Text(string value){byte[] b=Encoding.ASCII.GetBytes(value);w.Write(b.Length);w.Write(b);}
            w.Write(0);w.Write(123u);w.Write((byte)5);w.Write(17u);w.Write((byte)1);
            for(int i=0;i<8;i++)Text(i==0?"Bring 12 mushrooms to %s":"");
            w.Write((byte)9);w.Write(1);w.Write((byte)2);w.Write(700u);w.Write((byte)12);Text("Mushroom");Text("Missing mushrooms");
            w.Write(1);w.Write((byte)1);w.Write(777u);w.Write((byte)2);w.Write((byte)1);w.Write((byte)100);w.Write(7u);w.Write(93u);
            byte[] bytes=stream.ToArray();var a=ContentLocalizer.Parse("TQuest.mpq",bytes,Encoding.GetEncoding(1252));
            var b=ContentLocalizer.Parse("TQuest.mpq",a.Rewrite(new(){{"quest:123/0","Přines 12 hub pro %s"}}),ContentLocalizer.Czech,a.Layout);
            if(!a.Rewrite([],true).SequenceEqual(b.Rewrite([],true)))throw new Exception("Quest IDs/terms/rewards changed.");
            foreach(byte[] invalid in new[]{bytes[..^1],new byte[]{0xff,0xff,0xff,0xff}})
            {
                bool rejected=false;try{ContentLocalizer.Parse("TQuest.mpq",invalid,ContentLocalizer.Czech,a.Layout);}catch(Exception e)when(e is InvalidDataException or EndOfStreamException){rejected=true;}
                if(!rejected)throw new Exception("Truncated/invalid quest archive accepted.");
            }
        }
        RestoreEnglish();
        ApplyAndVerifyDrafts();
        Console.WriteLine("Content codec tests passed: CP1250, UTF-16, long CString lengths, quest rewards, token/quantity preservation, malformed input.");
    }

    // Round trip of --restore-english: Czech (CP1250) charts get English (CP1252) text by ID, nothing else changes.
    static void RestoreEnglish()
    {
        string root=Path.Combine(Path.GetTempPath(),"tstring-restore-"+Guid.NewGuid().ToString("N"));
        try
        {
            byte[] Region(Encoding enc,string text)
            {
                using var stream=new MemoryStream();using var w=new BinaryWriter(stream);
                w.Write((ushort)1);w.Write(71u);byte[] b=enc.GetBytes(text);w.Write((byte)b.Length);w.Write(b);
                w.Write(Enumerable.Range(0,55).Select(i=>(byte)i).ToArray());
                return stream.ToArray();
            }
            Encoding west=Encoding.GetEncoding(1252),east=Encoding.GetEncoding(1250);
            var english=new Table("UNITEDKINGDOM",1252,[new(0,"UNITEDKINGDOM",false),new(1,"Hello %s",false),new(2,"Quit",false)]);
            var czech=new Table("CZECH",1250,[new(0,"CZECH",false),new(1,"Ahoj %s",false),new(2,"Končit %d",false),new(3,"Jen česky",false)]);
            foreach(var (dir,region,table) in new[]{("en",Region(west,"Gate"),english),("cs",Region(east,"Přízračná brána"),czech)})
            {
                Directory.CreateDirectory(Path.Combine(root,dir,"Tcd"));
                File.WriteAllBytes(Path.Combine(root,dir,"Tcd","TRegion.tcd"),region);
                File.WriteAllBytes(Path.Combine(root,dir,"Tcd","TString.tcd"),Archive.Write(table));
            }
            EnglishRestore.Run(Path.Combine(root,"en"),Path.Combine(root,"cs"),Path.Combine(root,"out"),[]);
            var region2=ContentLocalizer.Parse("TRegion.tcd",File.ReadAllBytes(Path.Combine(root,"out","Tcd","TRegion.tcd")),west);
            var original=ContentLocalizer.Parse("TRegion.tcd",File.ReadAllBytes(Path.Combine(root,"cs","Tcd","TRegion.tcd")),east);
            if(region2.Fields.Single().Text!="Gate"||!original.Rewrite([],true).SequenceEqual(region2.Rewrite([],true)))throw new Exception("Restore changed non-text data or missed text.");
            var strings=Archive.Read(File.ReadAllBytes(Path.Combine(root,"out","Tcd","TString.tcd")));
            var text=strings.Records.ToDictionary(r=>r.Id);
            if(strings.Nation!="UNITEDKINGDOM"||strings.CodePage!=1252||text[1].Text!="Hello %s"||text[2].Text!="Končit %d"||text[3].Text!="Jen česky"||!text[3].StoredAsUnicode)
                throw new Exception("TString restore regression (nation, printf mismatch kept, no-English record kept).");
            if(!File.ReadAllText(Path.Combine(root,"out","inventory.json")).Contains("\"noEnglish\": 2"))throw new Exception("Inventory missing the no-English records.");
        }
        finally{if(Environment.GetEnvironmentVariable("KEEP_TEST")==null&&Directory.Exists(root))Directory.Delete(root,true);}
    }

    // --apply-english-drafts and --verify-english: good drafts pass; '?', '*', '%' changes and a waiver outside TString.tcd are rejected.
    static void ApplyAndVerifyDrafts()
    {
        string root = Path.Combine(Path.GetTempPath(), "tstring-drafts-" + Guid.NewGuid().ToString("N"));
        try
        {
            Encoding east = Encoding.GetEncoding(1250), west = Encoding.GetEncoding(1252);
            byte[] Region(Encoding enc, string text)
            {
                using var stream = new MemoryStream(); using var w = new BinaryWriter(stream);
                w.Write((ushort)1); w.Write(71u); byte[] b = enc.GetBytes(text); w.Write((byte)b.Length); w.Write(b);
                w.Write(Enumerable.Range(0, 55).Select(i => (byte)i).ToArray());
                return stream.ToArray();
            }
            string czRegion = "Přízračná brána? *tiše*";
            var czTable = new Table("CZECH", 1250, [new(0, "CZECH", false), new(1, "Jistě 100%% ano", false), new(2, "Ahoj", false)]);
            var ukTable = new Table("UNITEDKINGDOM", 1252, [new(0, "UNITEDKINGDOM", false), new(1, "Jistě 100%% ano", true), new(2, "Ahoj", false)]);
            foreach (var (dir, region, table) in new[] { ("head", Region(east, czRegion), czTable), ("restored", Region(east, czRegion), ukTable) })
            {
                Directory.CreateDirectory(Path.Combine(root, dir, "Tcd"));
                File.WriteAllBytes(Path.Combine(root, dir, "Tcd", "TRegion.tcd"), region);
                File.WriteAllBytes(Path.Combine(root, dir, "Tcd", "TString.tcd"), Archive.Write(table));
            }
            string inventory = Path.Combine(root, "inventory.json");
            File.WriteAllText(inventory, System.Text.Json.JsonSerializer.Serialize(new { noEnglishRecords = new object[] {
                new { file = "Tcd/TRegion.tcd", id = "71", field = "71/0", text = czRegion },
                new { file = "Tcd/TString.tcd", id = "1", field = "1", text = "Jistě 100%% ano" },
                new { file = "Tcd/TString.tcd", id = "2", field = "2", text = "Ahoj" } } }));
            DraftRecord[] Plan(string region, string percent, bool waiveRegion = false) =>
            [
                new("Tcd/TRegion.tcd", "71", "71/0", czRegion, region, "draft-hand", "hand", waiveRegion),
                new("Tcd/TString.tcd", "1", "1", "Jistě 100%% ano", percent, "draft-hand", "hand"),
                new("Tcd/TString.tcd", "2", "2", "Ahoj", "Hello", "draft-mt", "mt"),
            ];
            void Run(string name, DraftRecord[] plan)
            {
                string planPath = Path.Combine(root, name + ".json");
                File.WriteAllText(planPath, System.Text.Json.JsonSerializer.Serialize(plan));
                EnglishDrafts.Apply(inventory, planPath, Path.Combine(root, "restored"), Path.Combine(root, "head"), Path.Combine(root, name), Path.Combine(root, name + "-drafts.json"), []);
            }
            void Rejected(string name, DraftRecord[] plan)
            {
                try { Run(name, plan); } catch (InvalidDataException) { return; }
                throw new Exception("Draft check accepted: " + name);
            }
            Run("good", Plan("Ghostly Gate? *quietly*", "Sure, 100%% yes"));
            var (problems, leftovers) = EnglishDrafts.Verify(Path.Combine(root, "head"), Path.Combine(root, "good"), Path.Combine(root, "report.json"), [], [], checkUi: false);
            if (problems != 0 || leftovers != 0) throw new Exception("Verify rejected good drafts.");
            Rejected("question", Plan("Ghostly Gate. *quietly*", "Sure, 100%% yes"));      // '?' dropped
            Rejected("asterisk", Plan("Ghostly Gate? quietly", "Sure, 100%% yes"));        // '*' dropped
            Rejected("percent", Plan("Ghostly Gate? *quietly*", "Sure, 100% yes"));        // '%%' became '%'
            Rejected("waiver", Plan("Ghostly Gate? *quietly*", "Sure, 100%% yes", waiveRegion: true));   // waiver outside TString.tcd
            // A chart that still has Czech letters is reported (restored dir has the Czech region text).
            var (_, czech) = EnglishDrafts.Verify(Path.Combine(root, "head"), Path.Combine(root, "restored"), Path.Combine(root, "report2.json"), [], [], checkUi: false);
            if (czech == 0) throw new Exception("Verify missed Czech text.");
        }
        finally { if (Environment.GetEnvironmentVariable("KEEP_TEST") == null && Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
