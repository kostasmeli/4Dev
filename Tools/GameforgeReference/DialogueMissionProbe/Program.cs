// Drives the five migration-063 missions through the production packet handlers with in-memory characters.
// Reads SQL templates only (no writes). Usage: DialogueMissionProbe REPO DATABASE JOINED.json NEW-OUTPUT.json
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using TMap.Data;
using TMap.Protocol;
using TMap.Server.Map;
using TMap.Server.Tests;

if (args.Length != 4 || !Regex.IsMatch(args[1], @"^TGame_gsp(_t063)?$")) throw new ArgumentException("REPO DATABASE PLAN OUTPUT");
if (File.Exists(args[3])) throw new IOException("Choose a new output file to preserve earlier evidence.");
string secret = File.ReadLines(Path.Combine(args[0], ".env")).Single(x => x.StartsWith("SA_PASSWORD="));
var cs = new SqlConnectionStringBuilder { DataSource = "127.0.0.1,11433", InitialCatalog = args[1], UserID = "sa",
    Password = secret["SA_PASSWORD=".Length..].Trim().Trim('\'', '"'), TrustServerCertificate = true, Encrypt = false };
var templates = await new GameDatabase(cs.ConnectionString).LoadTemplatesAsync(byte.Parse(Environment.GetEnvironmentVariable("Map__GroupId") ?? new TMap.Server.MapServerOptions().GroupId.ToString()));
// Publisher values straight from the evidence (not from the generator's plan).
var joined = JsonDocument.Parse(File.ReadAllText(args[2])).RootElement.GetProperty("quests").EnumerateArray()
    .ToDictionary(x => x.GetProperty("id").GetUInt32(), x => x.GetProperty("publisher"));
(uint Exp, uint Gold) Pub(uint id) => (joined[id].GetProperty("experience").GetUInt32(), joined[id].GetProperty("money").GetUInt32());
var log = new List<object>();
var failures = new List<string>();
void Check(string scenario, string what, bool ok) { log.Add(new { scenario, what, ok }); if (!ok) failures.Add(scenario + ": " + what); }

NpcDef Npc(ushort id) => templates.Npcs[id];
async Task<Run> Start(string name, byte level, params uint[] completedPrereqs)
{
    var hero = new Character { CharId = 1, Name = name, MaxHp = 1000, Hp = 1000, Level = level, Country = 1, AidCountry = 1 };
    hero.Invens.Add(new Inven { InvenId = 0xFF });
    var h = new MapTestHarness(templates);
    var n = Npc(26656);
    var (s, c) = await h.EnterAsync(1, 1, 1, mapId: n.MapId, x: n.PosX, y: n.PosY, z: n.PosZ, preSeeded: hero);
    hero.Level = level; hero.Exp = templates.LevelExpOf(level - 1) ?? 0; // EnterAsync resets the level
    h.Service.InitNpcs(); h.Service.InitQuests();
    foreach (var p in completedPrereqs)
        hero.Quests[p] = new QuestProgress { Template = templates.Quests[p], TriggerCount = 1, CompleteCount = 1 };
    return new Run(h, s, c, hero);
}
int Count(Character ch, ushort item) => ch.Invens.SelectMany(b => b.Items).Where(i => i.TemplateId == item).Sum(i => i.Count);

foreach (var (mid, completion) in new (uint, uint)[] { (11245, 11246), (11247, 11248), (11331, 11332), (11340, 11341), (11358, 11359) })
{
    // Static contract: the loaded SQL rows carry the evidence rewards.
    var q = templates.Quests[mid];
    var (exp, gold) = Pub(mid);
    Check(mid.ToString(), "SQL-loaded rewards equal publisher EXP/gold in joined.json",
        q.Rewards.Where(r => r.RewardType == 6).Sum(r => (long)r.RewardId) == exp && q.Rewards.Where(r => r.RewardType == 1).Sum(r => (long)r.RewardId) == gold);
}

// Shared flow pieces ------------------------------------------------------------------------------------------
async Task Move(Run r, ushort npc) { var n = Npc(npc); r.Hero.MapId = n.MapId; r.Hero.PosX = n.PosX; r.Hero.PosY = n.PosY; r.Hero.PosZ = n.PosZ; }
async Task Exec(Run r, uint id) { r.Client.Clear(); await r.H.Service.DispatchClientAsync(r.S, MapTestHarness.QuestExecReq(id)); }
byte? CompleteResult(Run r, uint mission)
{
    if (r.Client.Last(Msg.CS_QUESTCOMPLETE_ACK) is not { } p) return null;
    var rd = new PacketReader(p); byte code = rd.ReadByte(); return rd.ReadUInt32() == mission ? code : null;
}
async Task<byte?> Pickup(Run r, ushort npc, uint routing, ushort item)
{
    r.Client.Clear();
    await r.H.Service.DispatchClientAsync(r.S, MapTestHarness.ItemBuyReq(npc, item, 1, questId: routing));
    if (r.Client.Last(Msg.CS_ITEMBUY_ACK) is not { } p) return null;
    return new PacketReader(p).ReadByte();
}
async Task<bool> Offered(Run r, ushort npc, uint quest)
{
    r.Client.Clear(); await r.H.Service.DispatchClientAsync(r.S, MapTestHarness.QuestListPossibleReq(npc));
    var rd = new PacketReader(r.Client.Last(Msg.CS_QUESTLIST_POSSIBLE_ACK)!);
    byte n = rd.ReadByte();
    for (int i = 0; i < n; i++) { rd.ReadUInt16(); rd.ReadByte(); byte cnt = rd.ReadByte(); for (int j = 0; j < cnt; j++) { uint qid = rd.ReadUInt32(); byte con = rd.ReadByte(); if (qid == quest && con == 0) return true; } }
    return false;
}
// Complete helper at its NPC; verifies reward exactly once and no repeat.
void Observe(string sc, string what, object value) => log.Add(new { scenario = sc, what, observed = value });
async Task TurnIn(string sc, Run r, uint mission, uint helper, ushort npc, params ushort[] items)
{
    var (exp, gold) = Pub(mission);
    await Move(r, npc);
    uint e0 = r.Hero.Exp; long g0 = r.Hero.MoneyTotal; uint s0 = r.Hero.SoulLotExp;
    await Exec(r, helper);
    Check(sc, $"turn-in {mission} at NPC {npc} succeeds", CompleteResult(r, mission) == (byte)QuestResult.Success && r.Hero.FindQuest(mission)?.CompleteCount == 1);
    Check(sc, $"{mission} granted exactly EXP {exp} and gold {gold}", r.Hero.Exp == e0 + exp && r.Hero.MoneyTotal == g0 + gold);
    Check(sc, $"{mission} type-9 soul reward changed the soul bar (SoulLotExp {s0} -> {r.Hero.SoulLotExp})", r.Hero.SoulLotExp != s0);
    foreach (var it in items) Check(sc, $"term item {it} removed from the bags at turn-in", Count(r.Hero, it) == 0);
    await Exec(r, helper); await Exec(r, mission);
    Check(sc, $"{mission} repeat grants nothing and cannot restart", r.Hero.Exp == e0 + exp && r.Hero.MoneyTotal == g0 + gold && !r.Hero.IsRunningQuest(mission));
}
async Task<bool> Accept(Run r, uint mission, ushort giver)
{
    await Move(r, giver); await Exec(r, mission);
    return r.Hero.IsRunningQuest(mission) && r.Client.Has(Msg.CS_QUESTADD_ACK);
}

// 11245 -> 11247 --------------------------------------------------------------------------------------------
{
    const string sc = "11245-11247 talk";
    var r = await Start("Talk", 105);
    Check(sc, "11245 not offered/accepted at level 105 (client minimum 106)", !await Offered(r, 26656, 11245) && !await Accept(r, 11245, 26656));
    r.Hero.Level = 106; r.Hero.Exp = templates.LevelExpOf(105) ?? 0;
    Check(sc, "11245 offered by NPC 26656 at level 106", await Offered(r, 26656, 11245));
    Check(sc, "11247 not offered before 11245 is complete", !await Offered(r, 26656, 11247));
    Check(sc, "11245 accepted", await Accept(r, 11245, 26656));
    await Exec(r, 11246);
    Check(sc, "turn-in before talking to the gate guard is rejected (QR_TERM)", CompleteResult(r, 11245) == (byte)QuestResult.Term && (r.Hero.FindQuest(11245)?.CompleteCount ?? 0) == 0);
    await Move(r, 26658); r.Client.Clear(); await r.H.Service.DispatchClientAsync(r.S, MapTestHarness.NpcTalkReq(26658));
    await Exec(r, 11246);
    Check(sc, "talking to the wrong NPC (26658) does not satisfy the objective", CompleteResult(r, 11245) == (byte)QuestResult.Term);
    await Move(r, 26659); r.Client.Clear(); await r.H.Service.DispatchClientAsync(r.S, MapTestHarness.NpcTalkReq(26659));
    Check(sc, "talking to gate guard 26659 advances the objective", r.Client.Has(Msg.CS_QUESTUPDATE_ACK));
    await TurnIn(sc, r, 11245, 11246, 26656);
    var g = await Start("Chain guard", 107);
    Check(sc, "11247 cannot start without completing 11245", !await Accept(g, 11247, 26656));
    r.Hero.Level = 107; r.Hero.Exp = templates.LevelExpOf(106) ?? 0;
    Check(sc, "11247 offered after 11245", await Offered(r, 26656, 11247));
    Check(sc, "11247 accepted", await Accept(r, 11247, 26656));
    await Move(r, 26658); r.Hero.MapId = 1; await Exec(r, 11248);   // the handler gates on the NPC's map, not on distance
    Check(sc, "11247 turn-in on another map: no ack, no completion", CompleteResult(r, 11247) is null && (r.Hero.FindQuest(11247)?.CompleteCount ?? 0) == 0);
    await TurnIn(sc, r, 11247, 11248, 26658);
}

// 11331 -> 11340 --------------------------------------------------------------------------------------------
{
    const string sc = "11331-11340 mushrooms";
    var routes = new (uint Route, ushort Npc, ushort Item)[] { (11337, 26679, 15121), (11338, 26680, 15122), (11339, 26681, 15123) };
    var noParent = await Start("No parent", 127);
    Check(sc, "11331 rejected without parent 11327", !await Accept(noParent, 11331, 26677));
    var r = await Start("Mushroom", 127, 11327);
    Check(sc, "11331 offered by Maton 26677 once 11327 is complete", await Offered(r, 26677, 11331));
    Check(sc, "pickup refused before the mission is accepted", await Pickup(r, 26679, 11337, 15121) == (byte)ItemBuyResult.NotFound && Count(r.Hero, 15121) == 0);
    Check(sc, "11331 accepted", await Accept(r, 11331, 26677));
    foreach (var (route, npc, item) in routes)
    {
        await Move(r, 26677);
        Check(sc, $"item {item} pickup refused at the wrong NPC (26677 instead of {npc})", await Pickup(r, 26677, route, item) == (byte)ItemBuyResult.NotFound && Count(r.Hero, item) == 0);
        await Move(r, npc);
        Check(sc, $"item {item} refused for the wrong routing quest", await Pickup(r, npc, route == 11337 ? 11338u : 11337u, item) == (byte)ItemBuyResult.NotFound);
        Check(sc, $"item {item} picked up from NPC {npc}", await Pickup(r, npc, route, item) == (byte)ItemBuyResult.Success && Count(r.Hero, item) == 1);
        Check(sc, $"item {item} objective update sent", r.Client.WithId(Msg.CS_QUESTUPDATE_ACK).Any(p => { var rd = new PacketReader(p); return rd.ReadUInt32() == 11331 && rd.ReadUInt32() == item; }));
        Check(sc, $"item {item} cannot be picked up twice", await Pickup(r, npc, route, item) == (byte)ItemBuyResult.NotFound && Count(r.Hero, item) == 1);
        if (item == 15121) { await Move(r, 26677); await Exec(r, 11332); Check(sc, "turn-in with one of three mushrooms rejected", CompleteResult(r, 11331) == (byte)QuestResult.Term); }
    }
    await TurnIn(sc, r, 11331, 11332, 26677, 15121, 15122, 15123);
    r.Hero.Level = 128; r.Hero.Exp = templates.LevelExpOf(127) ?? 0;
    Check(sc, "11340 offered by Maton after 11331", await Offered(r, 26677, 11340));
    Check(sc, "11340 accepted", await Accept(r, 11340, 26677));
    await Move(r, 26678); r.Hero.MapId = 1; await Exec(r, 11341);
    Check(sc, "11340 turn-in on another map: no ack, no completion", CompleteResult(r, 11340) is null && (r.Hero.FindQuest(11340)?.CompleteCount ?? 0) == 0);
    await TurnIn(sc, r, 11340, 11341, 26678);
    var noChain = await Start("Chain", 128);
    Check(sc, "11340 rejected without 11331", !await Accept(noChain, 11340, 26677));
}

// 11358 -----------------------------------------------------------------------------------------------------
{
    const string sc = "11358 parchment";
    var np = await Start("No parent", 133);
    Check(sc, "11358 rejected without parent 11356", !await Accept(np, 11358, 26675) && Count(np.Hero, 9898) == 0);
    var r = await Start("Parchment", 133, 11356);
    Check(sc, "11358 offered by Poltio 26675", await Offered(r, 26675, 11358));
    Check(sc, "pickup of 9900 refused before acceptance", await Pickup(r, 26672, 11378, 9900) == (byte)ItemBuyResult.NotFound && Count(r.Hero, 9900) == 0);
    Check(sc, "11358 accepted", await Accept(r, 11358, 26675));
    Check(sc, "item 9898 given on accept", Count(r.Hero, 9898) == 1);
    await Move(r, 26675); Check(sc, "9900 pickup refused at the giver", await Pickup(r, 26675, 11378, 9900) == (byte)ItemBuyResult.NotFound);
    await Exec(r, 11359); Check(sc, "turn-in without 9900 rejected", CompleteResult(r, 11358) == (byte)QuestResult.Term);
    await Move(r, 26672);
    Check(sc, "9900 picked up from NPC 26672", await Pickup(r, 26672, 11378, 9900) == (byte)ItemBuyResult.Success && Count(r.Hero, 9900) == 1);
    Check(sc, "9900 objective update sent", r.Client.WithId(Msg.CS_QUESTUPDATE_ACK).Any(p => { var rd = new PacketReader(p); return rd.ReadUInt32() == 11358 && rd.ReadUInt32() == 9900; }));
    Check(sc, "9900 cannot be picked up twice", await Pickup(r, 26672, 11378, 9900) == (byte)ItemBuyResult.NotFound && Count(r.Hero, 9900) == 1);
    await TurnIn(sc, r, 11358, 11359, 26675, 9900);
    Observe(sc, "item 9898 count after turn-in (nothing consumes it)", Count(r.Hero, 9898));
    await Move(r, 26675); await Exec(r, 11358);
    Check(sc, "restarting 11358 gives no second 9898", Count(r.Hero, 9898) == 1);
}

var report = new { Database = args[1], Passed = failures.Count == 0, Checks = log.Count, Failures = failures, DatabaseWrites = 0, Log = log,
    MapServerSha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(typeof(MapService).Assembly.Location))),
    Limits = "Actual SQL templates and the current source build of the Map server (not the deployed DLL); in-memory characters, prerequisites 11327/11356 seeded as completed. No real-client playthrough; monsters/spawns not involved." };
File.WriteAllText(args[3], JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"checks={log.Count} failures={failures.Count}");
foreach (var f in failures) Console.WriteLine("FAIL " + f);
if (failures.Count != 0) Environment.ExitCode = 1;

sealed record Run(MapTestHarness H, ClientSession S, FakeClientChannel Client, Character Hero);
