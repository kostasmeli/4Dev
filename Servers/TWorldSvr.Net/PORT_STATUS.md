# TWorldSvr → TWorldSvr.Net — Port Status

2026-12-11 channel servers (issue #16 phase 1): the World already ran the second-server chain (CONLIST/ROUTELIST/ROUTE_ACK/ADDCONNECT/CHECKMAIN/RELEASEMAIN/ENTERSVR/MAPSVRLIST, WorldService.Movement.cs); the
Map side of it is new (Servers/TMapSvr.Net/PORT_STATUS.md). Two World changes: (a) `OnMW_CHECKMAIN_ACK` now has the C++ `!m_bSave` guard (SSHandler.cpp:1133): a CHECKMAIN while the main is being replaced (`Save`
cleared by the hand-off until the new main's `MW_ENTERSVR_ACK` sets it) closes the character; `Character.Save` starts true here (the C++ starts false) because every real map answers CHECKMAIN after its ENTERSVR_ACK;
(b) the once-per-world posts that took `Servers.Values.FirstOrDefault()` (`SendPostLotItem`, the tactics kick/end letter) go to `WorldState.FindJobMapSvr()`: the lowest-numbered ordinary map server that announced
the default channel, never BoW/BR or another channel's server, which is the server that runs the wars, the auctions and the arenas. Broadcasts to every map (`BroadcastServers`, rank, tournament, nation) are unchanged: each
server acts on its own players. Note for operators: each map server needs its own certificate pinned in `World:PeerTls:Peers`, one per server id (1025, 1026, 1027), because a pin maps to exactly one id; `scripts/configure-local-server.ps1` creates and writes them. Tests: `ChannelServerTests`.

Faithful C#/.NET 10 port of the C++/ATL `TWorldSvr`. Byte-exact wire/DB compat with this repo's
client + SQL baselines. Container boots on **:3816**.

> **Snapshot from June 2026.** Test counts here (97/109/119) are historical; the latest recorded run
> passes 220 World tests (`Gameforge/baseline-readiness.json`). Later work (guild fixes against C++ 5.0,
> social/corps, events, tournaments, BoW/BR queues, GM tools, mail/persistence hardening) is described
> in [README.md](README.md) and the git log.

**Every `TWorldSvr` handler is now ported — including the GM-only subsystems.** Beyond the
single-world-complete core, a later pass ported the active-char nation refresh
(`DM_ACTIVECHARUPDATE`), guild auto-extinction (`SM_GUILDDISORGANIZATION`), the CT item-admin + cash-mall
gift-catalog/take-check handlers, the full **event/lottery/quarter subsystem** (`CT_EVENTUPDATE` +
`CT_EVENTQUARTER*` + `SM_EVENTQUARTER*` / `SM_EVENTEXPIRED`), and the complete **GM tournament-event admin**
(`CT_TOURNAMENTEVENT` + `SM_TOURNAMENTEVENT`, now incl. the per-event schedule machinery and the
PLAYERADD char-info lookup) — see "Done — previously-deferred". **The DM-thread DB persistence the C++ does is
now wired too** (tournament apply/clear/status/result/payback, cash-item sale, tournament-event
schedule/entry/reward, help message) — all 17 target stored procs verified present in the `TGame_gsp`
baseline. What remains is only behaviors gated on peers absent from this repo (a relay, a second world) —
none change the handler surface. The precise list is at the bottom.

---

## ✅ Done

- [x] **Core session** — map connect, full char-login handshake (ENTERSVR→CHARINFO/ROUTE→CHARDATA→ENTERCHAR→**CHECKMAIN→CONRESULT**), close, keepalive, chat relay
- [x] **Guild** + **guild extended** (cabinet, articles, fame, wanted, volunteering, points, PvP record, skills, cooldowns, tactics sub-guild)
- [x] **Party** + **Corps**
- [x] **Friends** (incl. `PROTECTEDCHECK` online-status) + **Soulmate**
- [x] **Rankings** + monthly rollover
- [x] **BoW** + **BR** + **Tournament** (scheduler/bracket/betting) + **battle-time machine**
- [x] **Movement / teleport** — `TELEPORT`/`CONLIST`/`MAPSVRLIST`/`RELEASEMAIN`/`REGION`/`BEGINTELEPORT`/solo-map, ConCess queue, CheckMainCON, main hand-off
- [x] **Combat / loot** — `LEVELUP`, `MONSTERDIE`, `TAKEMONMONEY`, `ADDITEM`(+`RESULT`), `PARTYORDERTAKEITEM`
- [x] **Castle war (implemented + tested, not real-client verified; see the note below the list)** — `CASTLEAPPLY` → battle-time start → `CASTLEWARINFO` scoreboard + defender/attacker selection → `CASTLEOCCUPY`/`LOCALOCCUPY`/`MISSIONOCCUPY`/`SKYGARDENOCCUPY`/`ENDWAR` → war-end (week records + scoreboard clear)
- [x] **PvP scoring** — `GAINPVPPOINT`, `LOCALRECORD`
- [x] **Nation balance** — `WARCOUNTRYBALANCE` + `SetCharLevel` war-country ladder
- [x] **Pets / mounts / summons** — `MONTEMPT`(+`EVO`), `GETBLOOD`, `MAGICMIRROR`, `DEALITEMERROR`, `PETRIDING`, `HELMETHIDE`, `RECALLMONDEL`, `SPOLECNIKMONDEL`, `RECALLMONDATA`
- [x] **Char info / mail / misc** — `CHARSTATINFO`(+ANS), `POSTRECV`, `CHANGECHARBASE` (face/hair/race/sex/name/title), `HEROSELECT`
- [x] **TMS** multi-person private chat — send / invite / invite-ask / out
- [x] **Arena join** (`ARENAJOIN`)
- [x] **Summon creation** — `CREATERECALLMON` / `CREATESPOLECNIKMON` (GenRecallID alloc + full-record fan-out)
- [x] **Guild economy** — `GUILDPOINTREWARD` (chief→member PvP-point grant), `MONSTERBUY` (treasury spend)
- [x] **Minigames** — `RPSGAME` (win-keep period arbitration), `MEETINGROOM` (invite/accept + CT_USERMOVE teleport)
- [x] **Battle-mode status** — `BATTLEMODESTATUS` (BoW/BR snapshot)
- [x] **Cash mall** — `CMGIFT` / `CMGIFTRESULT` (gift delivery + result routing), `CASHITEMSALE` (all-maps-confirmed gate)
- [x] **CT control plane (self-contained ~13)** — service monitor, GM teleport (`USERMOVE`) / position, chat-ban, char-message, castle owner override (`CASTLEGUILDCHG`), broadcasts (`EVENTMSG` / `CASHSHOPSTOP` / `HELPMESSAGE`), RPS config read+change, gift-list, GM gift (`CMGIFT`). Fixed `CT_CTRLSVR_REQ` id (was wrongly `+0x0001`, now `+0x0058`).
- [x] **CT cash-item sale feeder** (`CASHITEMSALE`) — records the sale catalog, resets per-map confirm flags, fans to all maps; completes the round trip with the `MW_CASHITEMSALE_ACK` consumer. CT plane is now **dispatch-complete** (remaining handlers recognized, see below).

> **All `MW_*` handlers are ported.** Three handlers carry deferred downstreams (not MW-plane work):
> RPS chart **DB load** + win-record persistence; cash-mall gift catalog + cash-sale catalog are **CT-fed**
> (empty until the CT plane lands); the gift **take-check** and cash-sale **record write** ride the DM plane.
> Each degrades faithfully (e.g. an unconfigured RPS row → "win denied").

- [x] **Char lifecycle** — `ChangeCountry` (re-bucket nation balance + party/guild/tactics/social fix-ups), rename DB clean-up (friend/soulmate erase, wanted-app + tournament-player name), guild PvP-rank recompute (`CalcGuildRanking`), map-server-drop char cleanup (`SM_DELSESSION`, via `OnDisconnect`).

> **Single-world deployment is functionally ported.** Everything the client + map server exercise is
> ported and tested (97 xUnit cases at the time; char login, pets/summons, guild/party, castle war,
> BoW/BR, tournaments, TMS, the self-contained CT admin plane). None of this is real-client verified, and the
> castle war in particular is not verified against a real client or across a restart
> (`Gameforge/territory-wars.json`: `real_client_verified` and `full_war_restart_verified` are false). The
> 2026-12-09/10 settlement work (#69-#73, #78, #79, #92) made castle results durable and paid once; issue #74
> (restart of an active war) is still open. The DB-persistence and config-load gaps are
> all closed (`GenRecallID`, `CTBLSvrMsg`, RPS chart, `CASTLEAPPLY`, RPS records, guild ranking).

---

## ✅ Done — previously-deferred handlers now ported (inline-DB, unit-tested)

A later pass ported the bulk of the "remaining" list. These no longer require the external peer to be
**implemented** (they're faithful ports of the C++ handlers); they only require it to be **live-exercised**.
Each folds the C++ `CT→DM→ACK` (separate DB-thread) round trip into a single inline best-effort call on the
batch task — the established Phase-2 simplification — and is covered by DB-free wire-format xUnit tests.
Test count rose **97 → 109**.

- [x] **`CT_ITEMFIND` / `CT_ITEMSTATE`** — GM item search (`CTBLItemFind`) + item init-state change
  (`TItemStateChange`), fanning `MW_ITEMSTATE_REQ` to all maps and `CT_ITEMSTATE_ACK` to control
  (`World/WorldService.ControlDb.cs`, `GameDatabase`). Tests: `ControlDbTests`.
- [x] **`CT_CMGIFTCHARTUPDATE`** (gift-catalog add/update/del; DB-assigned ids via `TCMGiftAdd`) + the catalog
  is now loaded at boot from `TCMGIFTCHART` and re-sent to control via `CT_CMGIFTLIST_ACK`.
- [x] **Cash-mall gift take-check** — `CSPCMGiftCanTake` wired into the `CT_CMGIFT` / `MW_CMGIFT` paths; the
  full `RouteCmGift` now implements the `CMGIFT_DUPLICATE → errGift` refetch (`→ CMGIFT_ERRPOST`) that was
  previously deferred (`World/WorldService.Mall.cs`).
- [x] **`DM_ACTIVECHARUPDATE`** — the active-char nation-balance rebuild (`CTBLActiveCharTable/Del`), ported as
  `RefreshActiveCharBucketsAsync` (best-effort at startup), **guarded** so an empty/absent table never wipes
  the live single-world buckets (`World/WorldService.Nation.cs`).
- [x] **`SM_GUILDDISORGANIZATION`** + the guild **auto-extinction** timer it drives — disbanding guilds are
  deleted (members + tactics unlinked, `TGuildDelete`) once the 7-day grace elapses, driven off the live
  `Guild.Disorg`/`Time` (`World/WorldService.GuildExtinction.cs`). Tests: `GuildExtinctionTests`.
- [x] **Event subsystem** — `CT_EVENTUPDATE` (byte-exact `EVENTINFO` read/write + the lottery / gift-time
  item distribution, delivered as system mail relayed via `MW_WORLDPOSTSEND_REQ` like the C++ `SendPost`),
  `CT_EVENTQUARTERLIST` / `CT_EVENTQUARTERUPDATE` (the `LUCKYEVENT` chart + `TGetItemName` lookups +
  `TEventQuarterUpdate`), and the SM half driven off the 1-second tick: `SM_EVENTQUARTER` /
  `SM_EVENTQUARTERNOTIFY` (the timed lucky-draw + world-chat announce, via `CheckEventQuarter`) and
  `SM_EVENTEXPIRED` (the sorted auto-expiry queue + `CheckEventExpired`, dropping expired guild-wanted /
  tactics-wanted ads). (`World/WorldService.Event.cs`, `EventModels.cs`.) Tests: `EventTests`.
- [x] **GM tournament-event admin** — `CT_TOURNAMENTEVENT`, **complete**: `TET_ENTRYADD`/`TET_ENTRYDEL` (the
  event-tournament entry+reward set, `m_mapTournament`); the per-event **schedule machinery**
  `TET_SCHEDULEADD`/`TET_SCHEDULEDEL` — `SetTournamentTime` date-math (Nth-weekday window → chained step
  start/end, this month then next), the window-overlap arbitration, and `TournamentUpdate`'s
  earliest-schedule-wins activation that copies the winning schedule's steps + entries into the running
  tournament (`m_mapTournamentSchedule`/`m_mapTournamentTime`); `TET_PLAYERADD` — the **DB char-info lookup**
  (`CTBLGetCharInfo` by name) + registration into the 1st-grade roster (folds `DM_TOURNAMENTEVENTCHARINFO`);
  `TET_PLAYERDEL` (drop a registrant); `TET_PLAYEREND` (seed+match via the live `TournamentSelectPlayer` /
  `TournamentMatchBroadcast`); and `TET_LIST` (schedules + entries + 1st-grade rosters back to control).
  (`World/WorldService.TournamentEvent.cs`.) Tests: `TournamentEventTests`, `TournamentEventScheduleTests`.
  Per-char rank in seeding is reported 0 (as elsewhere in the tournament port).
- [x] **DM-thread DB persistence** — every side-write the C++ does via `SayToDB` is now wired (best-effort,
  matching the inline pattern, no-op when no game DB): `TTournamentApply` (apply/party-add/del, GM
  player-add/del, unseeded unregister), `TTournamentClear`, `TTournamentStatus` (per step), `TTournamentResult`,
  `TTournamentPayback` (unseeded fee-back), `TCashItemSale` (per item once all maps confirm),
  `TTnmtEventTime`/`TTnmtEventSchedule`/`TTnmtEventDel` + `TTnmtEventEntry`/`TTnmtEventReward` (entry/reward
  writes sequenced after the clear sentinel), and `THelpMessage`. Proc names + param orders are verbatim from
  `DBAccess.h`; **all 17 verified present in the `TGame_gsp` baseline**. (`TWorld.Data/GameDatabase.cs` +
  call sites in `WorldService.{Mall,Control,Tournament,TournamentSched,TournamentResult,TournamentEvent}.cs`.)

## Genuinely N/A here (no behavior to add single-world)

- `SM_*` already covered via direct ticks/disconnect: `DELSESSION`, `QUITSERVICE` (no-op in C++ too),
  `BATTLESTATUS`, `MONTHRANKSAVE`, `TOURNAMENT`/`TOURNAMENTUPDATE`, `CHANGEDAY`.
- `DM_ACTIVECHARUPDATE`: ported, but a no-op reconcile single-world (the live buckets are exact).

## Not ported — not in these sources

- **`RW_*` relay plane** — there is no `TRelaySvr` in this release, so the relay plane is intentionally not
  ported (the world never gets a relay peer). The C++ `TWorldSvr` carries `RWHandler`/`RWSender`, but with no
  relay server they are dead code here.

## 2026-12-09 - tactics expiry waits for a map (issue #69)

The loaded mercenary contracts are no longer queued for expiry at load; they are queued once when the first map
connects (C++ `OnMW_CONNECT_ACK` `bInitExpired`, the only expiry kind that block covers). A contract that ran out
while the world was down is therefore paid by mail instead of deleted unpaid. Tested (`TacticsExpiryTests`), not
real-client verified.

## 2026-12-09 - mercenary hire is atomic (issue #70)

A hire (answer to an invite, or a volunteer application taken by the chief) now saves the guild money, PvP points, the
contract and the mercenary's castle sign-up in one SQL transaction (`GuildDatabase.HireTacticsAsync`, the existing procs,
no migration) before memory changes or any client ack is sent. On failure nothing changes and the answer carries
`GUILD_FAIL`. A renewed contract is replaced by the upsert in `TGuildTacticsAdd`, so its old row is no longer deleted
separately. Tested (`TacticsHireTests`, `QuestEngineCheck --guild-tactics-hire-rollback`), not real-client verified.

## 2026-12-10 - a resent castle result pays guild stat exp once (issue #73)

`MW_CASTLEOCCUPY_ACK` from a Map now ends with the Map's 16-byte settlement id (migration 072 journal). World applies the castle guild
stat exp once per id (`_appliedCastleSettlements`) and still broadcasts `MW_CASTLEOCCUPY_REQ` (with the id) every time so the Map can
mark the result echoed. A result without the id (an older Map) is logged as an error and dropped: **deploy mapsvr and worldsvr together**.
Fort/mission/Sky Garden results are unchanged. Tested (`CastleTests`), not real-client verified.

## 2026-12-10 - castle stat exp is paid durably, once per settlement (issue #92)

The settlement id is now durable: migration 073 adds `TCastleStatExpSettlement` and `TSaveCastleStatExp`, which writes the id marker and calls
`TSaveGuildStats` in ONE transaction and returns whether it paid (`GameDatabase.ApplyCastleStatExpAsync`, `ICastleStatExpStore`). A resent
result after a World restart is a no-op in SQL, and the in-memory guild is only changed after the commit (`RollStatExp` computes the new
point/level/exp without touching the guild). A failed SQL write is logged, nothing changes in memory and the result is not broadcast yet: the World keeps it
(`_castleOccupyRetries`) and retries it every timer tick, broadcasting as soon as SQL answers (a Map-side periodic resend is deliberately not used:
its set also holds fort/mission/Sky Garden results without ids, which would apply twice). The proc also returns the stored stats; a commit whose
answer was lost makes the retry see "already paid" and memory takes the stored stats over, so a later absolute `TSaveGuildStats` cannot erase the
payment. The loop awaits the write like #79/#84. The World refuses to start when migration 073 is missing (`VerifyCastleStatExpSchemaAsync`), and
a failed guild-stats load at start-up is now fatal (it was swallowed, after which absolute saves would have overwritten real stats with zeros).
Fort, mission and Sky Garden results carry no settlement id and still apply on every resend (out of scope; the C++ `SaveGuildStats` path used
by local occupations and guild skills is unchanged and still only logs a failed save). Tested (`CastleStatExpSettlementTests`,
`QuestEngineCheck --castle-statexp-rollback`), not real-client verified. Migration 073 is not applied live by this change.

## 2026-12-09 - expiries are awaited by the world loop (issue #79)

`ExpiryFire` (guild-wanted, tactics-wanted and tactics-contract expiry, from `OnTimerAsync` and `SM_EVENTEXPIRED_ACK`) was
called without `await`, so after its first await it ran on the thread pool beside the next packet handler. A renewal
handled in that window could have its fresh `TGUILDTACTICSTABLE` row deleted, or the old contract paid twice. It is now
awaited all the way up (`CheckEventExpired`, `DispatchSm`). The expiry writes go through `IGuildTacticsStore`, which tests
hold open. Tested (`TacticsExpiryRaceTests`), not real-client verified.
