// Drives the nine migration-064 portal NPCs through the production NPC-list and teleport handlers with in-memory characters.
// Reads SQL templates only (no writes). Usage: RegionalPortalProbe REPO DATABASE PLAN.json NEW-OUTPUT.json
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using TMap.Data;
using TMap.Protocol;
using TMap.Server.Map;
using TMap.Server.Tests;

if (args.Length != 4 || !Regex.IsMatch(args[1], @"^TGame_gsp(_t064)?$")) throw new ArgumentException("REPO DATABASE PLAN OUTPUT");
if (File.Exists(args[3])) throw new IOException("Choose a new output file to preserve earlier evidence.");
string secret = File.ReadLines(Path.Combine(args[0], ".env")).Single(x => x.StartsWith("SA_PASSWORD="));
var cs = new SqlConnectionStringBuilder { DataSource = "127.0.0.1,11433", InitialCatalog = args[1], UserID = "sa",
    Password = secret["SA_PASSWORD=".Length..].Trim().Trim('\'', '"'), TrustServerCertificate = true, Encrypt = false };
var templates = await new GameDatabase(cs.ConnectionString).LoadTemplatesAsync(byte.Parse(Environment.GetEnvironmentVariable("Map__GroupId") ?? new TMap.Server.MapServerOptions().GroupId.ToString()));
var plan = JsonDocument.Parse(File.ReadAllText(args[2])).RootElement;
var log = new List<object>();
var failures = new List<string>();
int checks = 0;
void Check(string scenario, string what, bool ok) { checks++; log.Add(new { scenario, what, ok }); if (!ok) failures.Add(scenario + ": " + what); }
void Observe(string scenario, string what, object value) => log.Add(new { scenario, what, observed = value });

// Client truth, read straight from Game/Tcd/TDest.tcd (not from the generator): portal, dest, cost, npc, flags D/C/B/PEACE.
var raw = File.ReadAllBytes(Path.Combine(args[0], "Game", "Tcd", "TDest.tcd"));
int count = BitConverter.ToUInt16(raw, 0);
if (raw.Length != 2 + 21 * count) throw new InvalidDataException("TDest layout");
ushort[] newIds = plan.GetProperty("portal_ids").EnumerateArray().Select(x => x.GetUInt16()).ToArray();
var edges = new List<(ushort Src, ushort Dst, uint Cost, ushort Npc, byte[] Flags)>();
for (int i = 0; i < count; i++)
{
    int o = 2 + 21 * i;
    ushort src = BitConverter.ToUInt16(raw, o), dst = BitConverter.ToUInt16(raw, o + 2);
    if (newIds.Contains(src) || newIds.Contains(dst))
        edges.Add((src, dst, BitConverter.ToUInt32(raw, o + 4), BitConverter.ToUInt16(raw, o + 8), raw[(o + 13)..(o + 17)]));
}
Check("client", "48 client routes touch the nine portals", edges.Count == 48);

// 1. SQL-loaded rows equal the plan ------------------------------------------------------------------------------
// Landing expectations come from the client itself: x/z from Game/Tcd/TPortal.tcd (u16 key, u8-length name, then region u16, map u16, x, z, 2 flags),
// y from the extracted terrain height in evidence.json (the user-approved substitute), not from the generator's plan.
var tp = File.ReadAllBytes(Path.Combine(args[0], "Game", "Tcd", "TPortal.tcd"));
var clientPortal = new Dictionary<ushort, (ushort Map, float X, float Z)>();
{
    int n = BitConverter.ToUInt16(tp, 0), o = 2;
    for (int i = 0; i < n; i++)
    {
        ushort key = BitConverter.ToUInt16(tp, o); int len = tp[o + 2]; o += 3 + len;
        clientPortal[key] = (BitConverter.ToUInt16(tp, o + 2), BitConverter.ToSingle(tp, o + 4), BitConverter.ToSingle(tp, o + 8));
        o += 14;
    }
    if (o != tp.Length) throw new InvalidDataException("TPortal layout");
}
var terrain = JsonDocument.Parse(File.ReadAllText(Path.Combine(args[0], "Gameforge", "client-reconstruction", "evidence.json"))).RootElement
    .GetProperty("portals").EnumerateArray().ToDictionary(x => x.GetProperty("portal_id").GetUInt16(), x => (float)x.GetProperty("terrain_y_at_portal").GetDouble());
foreach (var pid in newIds)
{
    var cp = clientPortal[pid];
    bool portalOk = templates.Portals.TryGetValue(pid, out var p) && p.Country == 3 && p.Condition == 0 && p.SpawnId == pid && p.LocalId == 0;
    bool spawnOk = templates.SpawnPositions.TryGetValue(pid, out var sp) && sp.MapId == cp.Map && sp.PosX == cp.X && sp.PosZ == cp.Z && sp.PosY == terrain[pid];
    Check("rows", $"portal {pid}: neutral, ungated, spawn {pid}; landing = TPortal.tcd x/z ({cp.X},{cp.Z}) + evidence terrain y ({terrain[pid]})", portalOk && spawnOk);
}
foreach (var n in plan.GetProperty("npc_ids").EnumerateArray().Select(x => x.GetUInt16()))
{
    var d = templates.Npcs.GetValueOrDefault(n);
    Check("rows", $"NPC {n}: type 8 (portal), neutral, map 0, bound to one new portal", d is { Type: 8, Country: 3, MapId: 0 } && d.ItemIds.Count == 1 && newIds.Contains(d.ItemIds[0]));
}

// 2/3. NPC lists and teleports per country --------------------------------------------------------------------------
string[] countryName = { "Derion(0)", "Valorian(1)", "third country(2)" };
async Task<(MapTestHarness H, ClientSession S, FakeClientChannel C, Character Ch)> Stand(ushort npc, byte country, long money)
{
    var n = templates.Npcs[npc];
    var hero = new Character { CharId = 1, Name = "Walker", MaxHp = 1000, Hp = 1000, Level = 90, Country = country, AidCountry = country };
    hero.Invens.Add(new Inven { InvenId = 0xFF });
    var h = new MapTestHarness(templates);
    var (s, c) = await h.EnterAsync(1, 1, 1, mapId: n.MapId, x: n.PosX, y: n.PosY, z: n.PosZ, preSeeded: hero);
    hero.Country = country; hero.AidCountry = country;   // EnterAsync resets the country
    h.Service.InitNpcs();
    hero.SetMoneyTotal(money);
    c.Clear(); h.World.Clear();
    return (h, s, c, hero);
}
Dictionary<ushort, uint> List(FakeClientChannel c)
{
    var d = new Dictionary<ushort, uint>();
    if (c.Last(Msg.CS_NPCITEMLIST_ACK) is not { } p) return d;
    var r = new PacketReader(p); r.ReadUInt16(); r.ReadByte(); r.ReadByte(); byte k = r.ReadByte();
    for (int i = 0; i < k; i++) { ushort id = r.ReadUInt16(); d[id] = r.ReadUInt32(); }
    return d;
}
var npcs = edges.Select(e => e.Npc).Distinct().OrderBy(x => x).ToArray();
foreach (var npc in npcs)
{
    for (byte country = 0; country < 3; country++)
    {
        var (h, s, c, ch) = await Stand(npc, country, 0);
        await h.Service.DispatchClientAsync(s, new PacketWriter(Msg.CS_NPCITEMLIST_REQ).WriteUInt16(npc).ToArray());
        var listed = List(c);
        var mine = edges.Where(e => e.Npc == npc).ToList();
        bool ok = true;
        byte npcCountry = templates.Npcs[npc].Country;
        bool talk = npcCountry == 3 || npcCountry == country;   // a country-bound portal NPC (22137, 26102, ...) is silent to other countries
        foreach (var e in mine)
        {
            bool want = e.Flags[country] == 1 && talk;
            ok &= listed.ContainsKey(e.Dst) == want && (!want || listed[e.Dst] == e.Cost);
        }
        // a new portal's NPC lists exactly its client routes and nothing else
        if (newIds.Contains(templates.Npcs[npc].ItemIds[0]))
            ok &= listed.Keys.ToHashSet().SetEquals(mine.Where(e => e.Flags[country] == 1 && talk).Select(e => e.Dst));
        Check("list", $"NPC {npc} ({string.Join(",", mine.Select(e => e.Src).Distinct())}) offers to {countryName[country]} exactly the client-allowed new routes at the client price", ok);
        Observe("list", $"NPC {npc} / {countryName[country]} listed destinations", listed.OrderBy(x => x.Key).Select(x => $"{x.Key}:{x.Value}").ToArray());

        foreach (var e in mine.Where(e => e.Flags[country] == 1 && talk))
        {
            if (!listed.ContainsKey(e.Dst)) continue;   // an NPC the country cannot talk to; covered by the list check above
            var t = await Stand(npc, country, e.Cost + 7);
            await t.H.Service.DispatchClientAsync(t.S, new PacketWriter(Msg.CS_TELEPORT_REQ).WriteUInt16(npc).WriteUInt16(e.Dst).ToArray());
            var spawn = templates.SpawnPositions[templates.Portals[e.Dst].SpawnId];
            ushort map; float x, y, z; bool far = t.H.World.Last(Msg.MW_BEGINTELEPORT_ACK) is not null;
            if (far)
            {
                var r = new PacketReader(t.H.World.Last(Msg.MW_BEGINTELEPORT_ACK)!);
                r.ReadUInt32(); r.ReadUInt32(); r.ReadByte(); r.ReadByte(); map = r.ReadUInt16(); x = r.ReadFloat(); y = r.ReadFloat(); z = r.ReadFloat();
            }
            else
            {
                var r = new PacketReader(t.C.Last(Msg.CS_TELEPORT_ACK)!);
                byte res = r.ReadByte(); r.ReadUInt32(); r.ReadByte(); r.ReadUInt32(); map = r.ReadUInt16(); x = r.ReadFloat(); y = r.ReadFloat(); z = r.ReadFloat();
                if (res != 0) map = 0xFFFF;
            }
            Check("teleport", $"{countryName[country]} {e.Src}->{e.Dst} via NPC {npc}: lands on map {spawn.MapId} at spawn {spawn.Id} ({spawn.PosX},{spawn.PosY},{spawn.PosZ}), charges {e.Cost}",
                map == spawn.MapId && x == spawn.PosX && y == spawn.PosY && z == spawn.PosZ && t.Ch.MoneyTotal == 7);
        }
    }
}

// 4. money gate -----------------------------------------------------------------------------------------------------
{
    var e = edges.First(e => e.Src == 4700 && e.Dst == 4701);   // 170771
    var t = await Stand(e.Npc, 0, e.Cost - 1);
    await t.H.Service.DispatchClientAsync(t.S, new PacketWriter(Msg.CS_TELEPORT_REQ).WriteUInt16(e.Npc).WriteUInt16(e.Dst).ToArray());
    byte res = new PacketReader(t.C.Last(Msg.CS_TELEPORT_ACK)!).ReadByte();
    Check("money", "4700->4701 with one unit too little is refused (TPR_NEEDMONEY) and charges nothing", res == 4 && t.Ch.MoneyTotal == e.Cost - 1 && !t.H.World.Has(Msg.MW_BEGINTELEPORT_ACK));
}

// 5. packet-level observation: the teleport handler does not itself test the country flags (only the NPC list does) --------
{
    var e = edges.First(e => e.Src == 4700 && e.Dst == 1002 && e.Flags[1] == 0);
    var t = await Stand(e.Npc, 1, e.Cost + 7);
    await t.H.Service.DispatchClientAsync(t.S, new PacketWriter(Msg.CS_TELEPORT_REQ).WriteUInt16(e.Npc).WriteUInt16(e.Dst).ToArray());
    Observe("forbidden", "Valorian sends CS_TELEPORT_REQ 4700->1002 by hand (client flags: Derion only; not offered in the list)",
        new { worldTeleport = t.H.World.Has(Msg.MW_BEGINTELEPORT_ACK), moneyLeft = t.Ch.MoneyTotal });
}

var report = new { Database = args[1], Passed = failures.Count == 0, Checks = checks, Failures = failures, DatabaseWrites = 0, Log = log,
    MapServerSha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(typeof(MapService).Assembly.Location))),
    Limits = "Actual SQL templates and the current source build of the Map server (not the deployed DLL); in-memory characters, no SQL writes. Client flags read from Game/Tcd/TDest.tcd. Landing heights are the terrain-height substitute, not publisher values. No real-client playthrough." };
File.WriteAllText(args[3], JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"checks={checks} failures={failures.Count}");
foreach (var f in failures) Console.WriteLine("FAIL " + f);
if (failures.Count != 0) Environment.ExitCode = 1;
