# Project state — 2026-12-15

Snapshot of where the Gameforge-baseline reconstruction stands: what is done,
what remains, what blocks it, and what comes after. Companion records:
[`Gameforge/baseline-readiness.json`](../Gameforge/baseline-readiness.json)
(machine record), the [real-client checklist](development/real-client-checklist.md),
and the GitHub issues referenced below. Numbers here were re-verified on
2026-12-15 (build, full test run, live chart counts).

## Goal and ground rules

Reconstruct the official **Gameforge 4Story** server (content baseline 5.0.1,
exact patch unidentified) as a complete, playable game — before any custom
gameplay. Evidence hierarchy: pinned original client
(`C:\Program Files (x86)\4Story`, reference-only, never launched to play) and
publisher web data over the inherited RageZone/Araz C++/SQL. Missing values are
never invented silently: reconstructions are labelled approved substitutes, and
items with no evidence stay blocked. English is the display language
(`Game/`); the Czech install is a data reference only.

## Current snapshot (verified 2026-12-15)

| Signal | Value |
|---|---|
| Build (`Servers.Net.slnx`, Release) | 0 warnings, 0 errors |
| Full .NET test suite | **2,656 passed / 11 skipped / 0 failed** (14 projects; skips are SQL-gated) |
| Live chart | 6,736 quests · 2,764 NPCs · 3,707 monsters · 20,433 spawn rows · 8,150 items · 765 skills |
| Migrations | 001–101 numbered, all deployed live via `mssql-importer` |
| Stack | Docker Compose: mssql, loginsvr, worldsvr, mapsvr/mapsvr2/mapsvr3 (channels 1–3), patchsvr, controlsvr, mailpit — all running |
| Overall baseline status | **incomplete** (per `baseline-readiness.json` acceptance gates) |

## What has been done

### Servers and infrastructure
- Complete .NET port of the in-scope inherited C++ stack (Login, World, Map,
  Patch, Control) plus a durable mail server (`Servers/FourDev.Mail`,
  Wolverine transport). The BoW/BR match runtimes are separate inherited
  services and remain deferred (§C).
- Docker Compose topology with one Map server per channel (issue #16 phase 1);
  journal-first persistence everywhere it matters: SQL save queue, quest
  checkpoints, quest SendPost and operator-mail intents frozen to SQL before
  dispatch, castle/territory war settlement journals with resume-after-restart.
- Migration pipeline: every data change is a new numbered, idempotent,
  scratch-verified SQL file; applied migrations are never edited.

### Client
- English display text restored for the whole client (drafts pipeline,
  byte-identical reproduction, `--verify-english` clean); 353 quest records
  across 102 restored quests hand-edited (`via=editorial-38` in
  `client-drafts.json`; issue #38, closed).
- Client builds: x86 `-Deploy` is the default; `msvc-x64` builds warning-free
  and login-screen-verified, gameplay not yet checked (§7 of the checklist).

### Content and data normalization
- Monster level/HP corrected for 2,000+ monsters from publisher singletons
  (migrations 026/027/037/080); mapped client monster fields (037).
- EXP thresholds through level 140 (035); gold shops, Anbari/Undred routes (036).
- English database names (062). Missing RT_SOUL quest rewards restored for
  1,236 quests from the pinned client (100, zero conflicts).
- **Regional content complete in data terms:** all 126 regional missions
  restored slice by slice with helpers (063, 083, 085–088, 090, 093–094, 101),
  9 portal NPCs (064), regional + Gor producer/boss spawns (081, 084, 089,
  091, 095 — explicitly approved substitutes at pinned-client nav points, not
  publisher spawn data), Gor "X's Mission" quests (082) and seal producers.
- Quest-engine fixes en route: term-21 spawn-objective dispatch (was dead in
  both engines), completion-NPC corrections (039), quest-object pickup (8003).

### Verification culture
- Standing convention: migrations are scratch-tested (apply + idempotent
  re-apply) before going live, and PRs are independently reviewed before
  merge. Recount/audit tools in `Tools/GameforgeReference/` re-derive
  content gaps on demand.

## Implemented ≠ verified — the honest gap

Almost everything above is **implemented, tested (unit/SQL/process) and
deployed**, but only a few items are **real-client verified**: the
loot-notification symptom fix (user-confirmed 2026-11-01), overall English
client look (2026-12-06, not line-by-line), x64 login screen (2026-12-11/15).
No graphical playthrough of the restored regional content, party loot modes,
channel change, GM commands, Happy console or WEB browser has happened yet.
That is what the [checklist](development/real-client-checklist.md) is for
(issues #1, #2, #3, #51, #55's acceptance clause, #16 observation).

## What needs to be done

### A. Real-client verification (critical path, needs playtime)
Execute the checklist: basic journey + restart persistence (#1), the full
#2 feature sweep, multi-client flows (#3), party loot modes (#51), restored
regional playthrough, channel change + Map hard-kill (#16/#55), x64 gameplay.
Expected fallout: packet/behaviour fixes with regression tests, as before.

### B. Blocked on publisher evidence (do not invent)
| Issue | Blocker | What would unblock |
|---|---|---|
| #17 drops | 56 regional kinds dropless; publisher sets are generic pools (study: Jaccard 0.156) | Official drop-rate captures or per-monster probability data |
| #22 TT_WARREGION | 24 trigger-13 quests; no producer anywhere (leaked C++ has zero references) | Gameforge server source or a war-end mail capture |
| #23 monster conflicts | 3527/3546 range-only; 3547 sources disagree; 3595/3597 EN-vs-CZ conflict | One authoritative exact value per monster |
| #24 level curves | Live fee coefficients and `bSkillPoint` stop at level 80 (inherited plateau; PvP columns last change at 124–125); official chart unpublished (web-researched Dec-15) | Publisher level chart |
| #19 NPC conflicts | At the Dec-15 recount (6,478-quest snapshot): 697 unverified completion actions (149 graph + 517 identity + 22 objective + 9 missing-marker), 0 verified mismatches | Publisher evidence per quest |
| #20 Gor events/roots | 5 event quests lack gating/acquisition evidence; root conflicts are completion-NPC/objective differences on active missions | Acquisition/gating evidence |

### C. Deferred by owner decision
BoW (#8) and BR (#9) runtimes, and #16 phase 3 (servers 30/50). Parked until
the baseline is client-verified; starting them is a one-word scope change.

### D. Trackers kept open by design
#21 missing global IDs (Dec-15 recount snapshot at 6,478 quests: 2,451 quests,
32 NPCs, 133 monsters, 37 items, 48 skills without SQL rows — the live missing
count is lower since migrations 082–101; still the largest remaining content
gap) and #30 baseline readiness.

### E. Pre-exposure hardening (localhost is fine; do not publish ports as-is)
Operational/exposure items from the `docs/README.md` known-issues list (which
also covers the fresh-clone importer prerequisite and a flaky-test watch item —
neither is an exposure blocker): save-queue lease never reacquires after a
SQL connection drop (restart Maps after SQL restarts); head-of-line blocking by
one failing queue entry (by design); 2FA resume tokens not revoked on
re-enrolment; Control/Happy login without throttling on plaintext-in-container
TCP (loopback-only binding is load-bearing); mail dead-letters without alerting.

## Deployment readiness

Against the five acceptance gates in `baseline-readiness.json`:

| Gate | State |
|---|---|
| Player journeys end-to-end in the real client | **Open** — checklist pending |
| State persists across logout/restart | **Partial** — SQL/process-exit verified; real-client clause open (#1 journey, #55 acceptance) |
| Regression tests + protocol/DB checks pass | **Passing** — 2,656 tests, build clean, DB round trips with each migration |
| Rules have publisher/pinned-client evidence | **Partial** — scoped content yes; §B items blocked on evidence |
| Reference-data gaps resolved; deployed builds verified separately | **Partial** — regional/Gor scope done; #21 global gaps remain; no post-deploy graphical verification |

Qualitatively, split by what "ready" means: **for local deployment**
(loopback, single-operator) code and scoped data are essentially complete and
§B's evidence gaps are documented non-blockers. **For baseline completion**
(the five gates above) the remaining work is (1) one focused playtime pass
plus its fix fallout, (2) evidence for §B (external, may never arrive — those
items stay documented gaps), and (3) #21 restoration waves if full-corpus
parity is wanted.

## Future scope (after baseline verification)

1. **#21 restoration waves** — slice-by-slice mission/NPC/monster/item/skill
   restoration from pinned client + publisher joins, same evidence discipline
   as the regional slices.
2. **BoW/BR + #16 phase 3** — match runtimes on dedicated Map servers.
3. **x64 as default client** once §7 of the checklist passes.
4. **Substitute replacement** — if official spawn/portal-height data ever
   surfaces, swap out the labelled substitutes (081/084/089/091/095, 064 heights).
5. **Hardening** (§E) before any exposure beyond loopback.
6. **Custom gameplay** — only after baseline completion, per project rule
   (the one existing exception is the user-requested welcome mail, migration 048).
