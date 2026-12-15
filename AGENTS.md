# AGENTS.md

Guidance for coding agents (Claude Code, Codex and others) working in this repository.
Developer documentation lives in [`docs/`](docs/README.md);
first-time setup is [`docs/setup/installation.md`](docs/setup/installation.md).

## Project priority: restore the Gameforge baseline first

The user wants a complete, playable reconstruction of the official Gameforge 4Story game before any custom gameplay changes.

- Follow `Gameforge/target.json` and the pinned client in `Gameforge/reference.json`. The documented content baseline is 5.0.1; the selected executable's exact release remains unknown. Do not silently switch patches or combine conflicting rules.
- Prioritize the normal player journey: account and character lifecycle, movement and portals, combat and skills, regeneration and revival, progression, quests, drops, equipment, economy, groups, persistence and the official game modes.
- Do not add custom balance, boosted starts, rates, rewards, convenience gameplay, cosmetics or new content while the baseline remains incomplete, unless the user explicitly changes this priority. Preserve existing unrelated work.
- Prefer publisher evidence and the pinned original client for content and balance. The inherited C++ server and SQL data are implementation references, not proof of Gameforge parity. Do not invent missing spawn positions, probabilities, formulas or quest rules.
- Fix reproducible functional defects and necessary integrity checks without presenting them as certified publisher balance changes. Add regression coverage for material gameplay fixes and preserve valid client packet sequences.
- Before changing an existing .NET implementation, inspect the relevant `git log`, commit diffs and `git blame`, together with its regression tests. Earlier C# changes can be deliberate fixes to the inherited C++; a difference from C++ is not by itself a defect. Preserve those fixes unless a reproduced defect and stronger evidence justify a specific change, and record that reasoning. Check every existing entry point when moving shared gameplay rules.
- Passing unit tests is one verification layer. Baseline completion also requires database round trips, persistence across logout/restart, and real-client playthroughs of the required player journeys. Keep missing evidence and incomplete features visible in `Gameforge/baseline-readiness.json`.
- Distinguish implemented, tested, deployed and verified against the reference. Never describe the whole server as complete, bug-free or equivalent to Gameforge solely because a build or test suite passes.

## Working in this repository

- Servers run in Docker (`docker compose up -d --build`); the client builds with `.\Client\build.ps1 -Deploy`.
  Build and test the .NET servers with `dotnet build|test Servers/Servers.Net.slnx -c Release`.
- Database changes ship only as a new, idempotent, numbered file in `Database/migrations/`; never edit an
  applied migration. Its conventions are in `Database/migrations/README.md`.
- Keep `docs/` current: when you learn something new about setup, architecture, the database, admin/GM
  procedures or tools, update the matching page in `docs/` (and its index) in the same change, and move
  confirmed items off the open-questions list in `docs/README.md`.
- Never commit `.env`, `.runtime/` or database backups (`*.bak`); they hold secrets or private data.
- Paths under `.runtime/` named below are the original maintainer's local backups and evidence
  snapshots. They are git-ignored and do not exist in a fresh clone.

## Current project target

English is the display language (issue #33): migration 062 restores English database names (text only; Araz-era
English is not publisher-verified, draft translations are in `Gameforge/localization/drafts.json`). The Czech
Gameforge install remains the gameplay/content reference. Migration 062 is deployed (2026-12-06); the English client
files are in `Game/` (see Client language below).

The user has chosen the local **Gameforge CZ installation** in `C:\Program Files (x86)\4Story` as the
gameplay/content reference. `Gameforge/reference.json` pins its files. Use
`python Tools/GameforgeReference/reference.py verify --source 'C:\Program Files (x86)\4Story'` to check it.
The exact official patch is unidentified; neither the PE timestamp nor a matching asset ID establishes
release parity. Preserve the modern engine and .NET infrastructure while restoring verified official behavior.

The explicit content target is **Gameforge 5.0+**, anchored in the publisher's 5.0.1 notes.
Migrations 035–036 deploy the CZ team's EXP thresholds through 140, 12 supported delivery quests,
two original-position gold shops and local routes for Anbari/Undred. See
`Gameforge/progression-140/report.html`, the frozen plans, deployment hashes and SQL-backed packet probes.
The regions still have no monster population: 140 quest guidance points do not establish original spawn
counts/timers/drops. 126 other missions (121 once 063 is applied) and nine portal NPCs remain deferred. New non-EXP/non-client-fee
level columns retain row-125 compatibility values; do not call those original Gameforge curves.
Validated at the time by 1,177 Linux map-server tests plus actual deployed-DLL probes. Saved characters were
not rewritten. Immutable post-034 snapshots/backups are under `.runtime/gameforge-high-level/`.

`Gameforge/combined-evidence/report.html` and `joined.json` join the original client, captured public
Gameforge records and a fresh read-only SQL snapshot for 138 regional missions, 64 monster IDs, 93 NPCs
(79 regional) and 1,051 relevant items. All mission names/levels match; 130 published EXP/gold pairs and
14 item reward sets match. Quest 11292 has a giver conflict; 11261 lacks a client giver. Nine monster
levels disagreed with public details before migration 037, and 3538/3557 lack their referenced SQL attribute rows. Public
catalogue/detail level ranges conflict for 3547. That combined report is the pre-037 research snapshot.
It retains eight quest-item source relationships, ten drop helper records and 48 portal edges; spawn
population, numeric loot odds, complete conditions and portal landing heights remain unresolved.
Term 21 has two contexts: in exec quests (SpawnMonDel) it references a spawn-instance row id, while
as a type-8 mission objective it stores the monster chart/template id and counts anchor-proximate
kills (`SpawnObjectiveCount`; chart id equals kind for the four 087 monsters); do not join
exec-context ids directly to monster templates. The .NET kill
path now dispatches type-21 objectives (the leaked C++ kill path never did). `Tools/GameforgeReference/join_gameforge_evidence.py` verifies captured pages and
pinned client inputs before rebuilding the report. Its SQL snapshot is under `.runtime/gameforge-combined-evidence/`.

Migration 037 is deployed: exact singleton level/HP pairs for 3529 (102/5422) and 3588 (130/11365),
16 mapped original-client fields across 3550/3565/3567/3571/3583, and Elrod 26647/26648 with 22 published
stock rows and verified prices. Original attribute rows and all other combat fields were retained.
`Gameforge/server-completion/report.html` is the current remaining-content report; `remaining.json`
and `current/joined.json` contain refreshed IDs. Seven regional level conflicts and both missing
attribute references remained at that snapshot (two repaired by migration 080 in Dec 2026; see the
December 2026 paragraph below); 126 missions (121 now that 063 is applied; it adds five without spawns), all 64 related monster populations, loot rules and nine
regional portals remain unresolved. Global missing NPCs are now 33, including eight BoW merchants
whose pricing mode is not implemented. Backups and the frozen pre-037 baseline are under
`.runtime/gameforge-verified-import/`. Full comparison checked 23,568 old affected rows; 198 other game
tables and 69 global tables were retained. Probes used the actual deployed DLL and checked 22 new
purchases, two monster level/HP pairs, mapped monster fields and 12 existing deliveries without SQL
gameplay writes. Map restarted and loaded 2,755 NPCs. No graphical playthrough was performed.

Migrations 065–078 are deployed (December 2026): GM test-gift catalogue/glow/iconless variants and the
audited GM item-grant log (065–068), auction bidder-scope and post/auction operation receipts, castle
settlement journal, castle stat/EXP settlement marker, cash-item back operation and CashBonus kind (069–074), castle war resume after
Map restart (075), fort/mission/Sky Garden war resume (076), the character save fence (077) and the
channel-server topology with one Map server per channel (078; issue #16 phase 1). Per-migration notes are
in `Database/migrations/README.md`; deployment records are in `Gameforge/deployments/2026-12-09-*.json`,
`2026-12-10-*.json` and `2026-12-11-*.json` (065–068 are evidenced in `docs/development/gm-item-grant.md`
and the Dec-09 persistence record). The full .NET suite was verified 2026-12-14: build 0 warnings/errors, 2,618
passed / 0 failed / 10 SQL-gated skipped.

December 2026 recounts (reference client restored, new pin in `Gameforge/reference.json`): migration 079
repairs Braise 22273's deferred position; migration 080 applies the 037 clone pattern to the two remaining
exact-singleton regional monsters (3538: 107/13654, 3557: 120/9146). Five conflicts remain: 3527/3546
range-only, 3547 range with disagreeing publisher sources, 3595/3597 exact level 115 but range-only HP.
See `Gameforge/monster-conflicts-20261215.json` and `Gameforge/quest-turn-in-npcs-20261215.json`. Both
migrations are deployed (2026-12-15, backups in the mssql data dir) and not real-client verified.
Migration 081 (issue #17, deployed 2026-12-15) adds approved-substitute populations for 51 regional
monster kinds (60 spawn points at pinned TQNode hunt targets, 188 slots; evidence
`Gameforge/regional-spawn-reconstruction-20261215.json`) — not publisher spawn data; drops and the
regional missions remain unrestored. The issue #24 audit (`Gameforge/level-chart-audit-20261215.json`)
finds the fee/skill-point plateaus predate 035 (they stop at level 80) and that
dwHP/dwMP/dwScore/dwPvPExp have no consumer in either server; official skill-point, fee and PvP
curves remain unpublished, so #24 stays blocked on a publisher chart.
Migration 082 (issue #20, deployed 2026-12-15) restores the 15 regular Gor "X's Mission" quests
following the 3209 pattern (evidence `Gameforge/gor-x-missions-20261215.json`); their client text
was lightly edited under issue #38 in the same change. The five Gor event quests
(8992/9247/11080/22000/22002) remain unrestored for lack of gating/acquisition evidence.
Migrations 083/084 (same deployment, 2026-12-15) restore the 21 slice-A regional hunt missions
including the 15 repeatable seal producers the X missions depend on, plus Gor producer spawns
for kinds 3500–3518 (evidence `Gameforge/regional-missions-sliceA-20261215.json`).
Migration 085 (issue #18 slice B, deployed 2026-12-15) restores the chains
11251→11253→11255 and 11344→11346→11351→11352 plus helpers and quest 11349's parent
(evidence `Gameforge/regional-chain-sliceB-20261215.json`); their client text was lightly
edited under issue #38 in the same change.
Migration 086 (issue #18 slice C, deployed 2026-12-15) restores the 28 country-pair seal
missions plus helpers (evidence `Gameforge/regional-seal-pairs-20261215.json`), with the
issue #38 text pass in the same change.
Migration 087 (issue #18 slice D, deployed 2026-12-15) restores the 8 spawn-instance
(term 21) pair missions plus helpers (evidence
`Gameforge/regional-spawnid-pairs-20261215.json`), with the issue #38 text pass.
Migrations 088/089 (issue #18 slice E, deployed 2026-12-15) restore the 9-mission Anbari
chain 11176→…→11243 plus type-7/4/5/3 helpers and boss spawn instance 27757 (evidence
`Gameforge/regional-chain-sliceE-20261215.json`), with the issue #38 text pass.
Migrations 090–092 (issue #18 slices F + fix, deployed 2026-12-15) restore the chain
11362→…→11375 plus helpers and boss spawn 27747, and remove helper 11238's HaveNoItem
crystal gate (evidence `Gameforge/regional-chain-sliceF-20261215.json`).
Migration 093 (issue #18 slice G, deployed 2026-12-15) restores chain
11304→…→11322, exec missions and mini-chain 11228→11230 plus helpers
(evidence `Gameforge/regional-chain-sliceG-20261215.json`); review fixes 095–098 added the
kind-3567 spawn, on-completion type-16 triggers, parent links, and quest 11329.
Migration 094 (issue #18 slice H, deployed 2026-12-15) restores the 15-mission chain
11261→…→11298 plus helpers (evidence `Gameforge/regional-chain-sliceH-20261215.json`),
with the issue #38 text pass.
Migration 100 (issue #22) restores missing RT_SOUL reward rows for 1,236 quests from the
pinned client (zero amount conflicts client-wide); TT_WARREGION templates stay blocked
(exhaustion record `Gameforge/tt-warregion-evidence-20261215.json`: no producer in the
leaked C++ tree, low word undecoded in current-DB terms, event/recipients unevidenced).
The #17 drops signature-matching study (`Gameforge/regional-drops-study-20261215.json`,
tool `Tools/GameforgeReference/audit_regional_drops.py`) likewise concluded not
reconstructable without inventing probabilities: publisher loot sets are near-identical
generic pools (validation Jaccard 0.156 for kind 3571's own live rows).
Migration 101 (deployed 2026-12-15) restores quest 11174, completing the regional missing
list (126/126 have SQL rows).
The issue #21 recount (`Gameforge/missing-global-ids-20261215.json`) finds 2,451 quests, 32 NPCs, 133
monsters, 37 items and 48 skills still without SQL rows; no rows were added by the recount itself.

Migration 039 is deployed: NPCs 22424–22433 now use map 12, as verified in both clients. Dialogue
quests 4578–4587 were blocked by their former SQL map 11. NPC-talk quest execution also now returns
the trigger NPC's ID, so the client no longer ignores an otherwise valid response addressed to NPC 0.
`Gameforge/npc-map-repair/report.html` records exact row/source evidence, before/after packet probes
using the deployed DLL, wrong-map/prerequisite guards and 1,194 passing map-server tests. All 2,755 NPC
dialog/list probes and 48 delivery/talk completions passed. Only ten NPC map fields changed; 202 other
game tables and 69 global tables matched their pre-migration hashes, excluding migration tracking.
Probe characters and prerequisite progress were in memory; no graphical playthrough was performed.

Quest-object pickup is deployed: mission 8003 (Byliny pro Karla) now collects item 9656 from NPC 26193
through routing quest 8005. `CS_ITEMBUY_REQ` resolves eligible routing-quest item terms independently
of shop stock and checks the trigger NPC/map/conditions. Unknown quest IDs no longer bypass shop payment.
`Gameforge/quest-herbs/report.html` records the old deployed-DLL failure and the new pickup → objective
update → turn-in → follow-up probe. All 1,204 map tests, the ten repaired NPC-map dialogue probes and
48 existing delivery/talk completions passed. Quest charts and saved player data were not manually edited.

The read-only pickup audit in `Gameforge/quest-pickup-audit/` compared all 183 routing definitions.
All 182 definitions with real items reproduce ITEMBUY_NOTFOUND on the old deployed DLL and pass pickup,
repeat/prerequisite/NPC/map guards on the current DLL. These include 141 pickup definitions in 58 active
missions, 14 recovery pickups and 27 definitions whose parent missions remain disabled. Quest 877 is a
placeholder referencing item/quest 0. Prerequisites were seeded only in memory; the result does not prove
whole-story reachability. Six cases use global NPC templates, whose map-0 template file is not a static
placement; their dynamic spawning remains unverified. The audit changed no production state.

Migrations 040–061 are deployed (2026-10-28 to 2026-11-01). Per-migration notes, approvals and test
commands are in `Database/migrations/README.md`; deployment records are in `Gameforge/deployments/`.
- 040: skill 201 target-active prerequisite. 041–047: save-procedure integrity, durable quest-mail
  outbox, SQL save queue, territory targets, operator-mail receipts, the Wolverine mail schema
  (`Servers/FourDev.Mail`) and the hidden-inventory-slot repair.
- 062 (deployed 2026-12-06): English display names, text only (`Gameforge/deployments/2026-12-06-english-display.json`).
- 048: the user-requested custom welcome mail (disabled until `Database/enable-welcome-mail.sql`).
  It is not Gameforge baseline content.
- 049–061: completion-NPC corrections and Gor quest/training/portal/Moray/Marka repairs. Several use
  explicitly user-approved substitutes or reconstruction choices (054, 057, 060). Do not present these
  as publisher-certified values. Evidence is in `Gameforge/gor-*.json` and `Gameforge/gor-training/`.
The latest recorded Map run (`Gameforge/baseline-readiness.json`, loot-notification fix) passes 1,897
tests; the latest full-solution run there passed 1,891 Map and 220 World tests.
Migration 063 (issue #18) adds five spawn-free Anbari/Undred missions (11245/11247, 11331/11340, 11358); eligibility values are
reconstructed, see `Gameforge/regional-dialogue-missions/`. Applied live 2026-12-06 via mssql-importer (backup `TGame_gsp_pre063_20261206.bak` in the
mssql data dir; Map restarted and indexed 6,478 quests); not real-client verified.
Migration 064 (issue #18) adds the nine missing Anbari/Undred portals 4700-4704, 20178, 6013-6015 with their portal NPCs and 48 client routes.
Landing heights are a user-approved SUBSTITUTE (client terrain height at the portal x/z, no live capture exists) and the country conditions follow a rule
derived from existing routes; see `Gameforge/regional-portals/`. Verified on a scratch copy and applied live 2026-12-06 via mssql-importer (backup TGame_gsp_pre064_20261206.bak in the mssql data dir; Map restarted and initialized 2764 NPCs); not real-client verified.
Test counts quoted above are historical. Real-client playthroughs remain pending.

The inherited RageZone/Araz client and SQL backups contain private-server changes. Do not call them
vanilla Gameforge, infer official monster levels from their values, or import unverified custom content.
Character creation now starts neutral at level 1 and ignores legacy boosted-start options. Existing test
characters are not progression evidence. The official CZ web database supplements the selected client:
`Gameforge/normalization/identity-audit.html` compares complete captured public catalogues with decoded
original-client IDs; the JSON retains every ID, name difference and source hash. The catalogue omits some
same-name variants: direct lookups confirmed 992 additional monster IDs. Migrations 026/027 correct level/HP
for 213 + 1,979 monsters, using exact IDs/names and singleton ID-detail values. Original SQL attributes,
EXP and mappings remain available. Migrations 028–033 restore mapped client fields, verified mission
gold/XP/levels, 56 gold-shop stock sets, explicit item countries and new-character profiles. Starter skills
above the original client's level-one requirement and their starter hotkeys are removed only from new
character profiles. Private 4StoryPW welcome mail and account-mount replacement are removed.

Read the plans in `Gameforge/normalization/` before further normalization. Do not regenerate an applied
migration from an already-modified live baseline. Backups, pre-change chart snapshots, raw web pages,
isolated staging DB checks and the client-file backups are under `.runtime/gameforge-normalization/`.
The live deployment passed full chart comparison, idempotent reruns and 24 transactionally rolled-back
creation probes. Current character/inventory/pet/skill/mail data was retained.

Retained monster damage/defence/EXP/mana, non-EXP progression columns, spawns, drops, rates, unsupported quest graphs
and remaining NPC stock/placement are unverified. Moray's retained EXP is a later chart value (live
`wExp` 500 at the Dec 2026 recount), not a publisher-verified figure. The website's item
power level/default price is derived and must not be equated blindly to the raw item-attribute grade.
Do not infer an individual level from a published range or map the website's damage to internal attack
columns without validating that mapping. Matching monster levels do not establish matching HP or other stats.


## Client language

The client shows English text again (nation `UNITEDKINGDOM`, code page 1252, TString ID 0). The Czech text from
commit 19feb56 was replaced by record ID with the older English charts; 10,468 records without usable English source use local
OPUS-MT drafts (4,107) or agent-written/rule text (3,433 hand, 2,928 auto; not human-reviewed; issue #36 PR A and B lightly edited 1,864 machine drafts: non-quest text and quests of level 0-140, client-only quests stay in issue #38), all listed in `Gameforge/localization/client-drafts.json`. This is display text only
and is tool-verified and checked by the user in the real client on 2026-12-06 (overall look, no defects reported; not a line-by-line review) (`client_english_localization` in
`Gameforge/baseline-readiness.json`). Czech is not kept as a language pack. Tools: `Tools/TStringExport/README.md`.

## Historical notes: the imported RageZone package

Moved to [`docs/architecture/legacy-ragezone.md`](docs/architecture/legacy-ragezone.md) (old C++/ATL
services, `Reg Services`, msbuild solutions, file formats). Two rules still apply:

- The `Reg Services\*.reg` files contain real `sa`/DB credentials in plaintext. Never print or commit them.
- `Game/4storyEU.ini` is encrypted/obfuscated. Don't read or hand-edit it as an INI file.
