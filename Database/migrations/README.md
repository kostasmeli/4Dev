# Database migrations

SQL migrations applied automatically by the `mssql-importer` service (after the `.bak` restore) and
tracked in `TGlobal_gsp.dbo._SchemaMigrations`. Each file is applied once, in filename order.

## Conventions

- Name files `NNN_short_description.sql` (zero-padded, e.g. `001_...`, `002_...`) so they sort correctly.
- **Start each file by selecting its database**: `USE [TGame_gsp];` or `USE [TGlobal_gsp];` (the runner
  connects to `master`).
- **Make every migration idempotent and re-runnable** (guard with `IF ... EXISTS` / `IF COL_LENGTH(...)`),
  so a partially-applied or hand-run migration can't wedge the importer.
- Separate batches with `GO` where needed (e.g. before/after `ALTER PROCEDURE`).
- To reference the `.env` SA password without committing the secret, use the sqlcmd variable
  `'$(SA_PASSWORD)'` — the runner passes it via `-v SA_PASSWORD=...`. (The value must not contain a
  single quote, since it's substituted into a string literal.)
- A failing migration aborts the importer and is **not** recorded, so it will be retried next run.

## Running

Migrations run on every `docker compose up`. To apply new ones against an already-running stack:

```bash
docker compose run --rm mssql-importer
```

To re-apply a specific migration during development, delete its row first:

```sql
DELETE FROM TGlobal_gsp.dbo._SchemaMigrations WHERE Id = N'001_example.sql';
```

## Migration notes

Notes are in migration-number order. Each states what was verified when it
was applied; test counts are historical.

### 025 Login email two-factor

`025_login_email_two_factor.sql` is required by the Login email-OTP implementation. It creates durable
per-account challenge/rate-limit state and the administrator-only `TLoginTwoFactorConfigure` procedure.
It does not enroll users automatically or modify the baseline `TLogin` procedure. Configure SMTP and
independently verify the recipient before enabling an account; see
[`TLoginSvr.Net`](../../Servers/TLoginSvr.Net/README.md#email-two-factor-authentication).

### 026 Monster levels and HP

`026_gameforge_monster_levels_hp.sql` restores the 213 exact level/HP pairs documented in
[`Gameforge/monster-restoration.json`](../../Gameforge/monster-restoration.json), using the official CZ
web database and names from the pinned local client. It retains every original attribute row and stores
old/new mappings and source hashes in `TGAMEFORGEMONSTERRESTORE`. Each affected monster receives a separate
attribute row. EXP and unpublished combat columns are preserved, not certified as official. Ambiguous
ranges, name mismatches and missing source attributes are deferred. A different SQL baseline or a changed
reserved attribute ID causes an error rather than overwriting unknown data.

Before applying 026 to an unmodified baseline, `scripts/test-gameforge-monster-restore.ps1` applies it twice
inside a rollback transaction, checks original attribute hashes/EXP, and verifies the Moray example. The
test intentionally refuses an already-restored database. Restart Map after applying this migration.

The capture and audit tools are `Tools/GameforgeReference/reference.py` and `monsters.py`. Web responses are
cached under `.runtime/`; the tracked manifests preserve their URLs/hashes and the exact client reference.
The public web database's patch is not assumed to be the selected executable's patch.

### Verified Gameforge extensions (027–033)

These migrations use the **post-026 baseline**, the pinned original client and SHA-256-recorded official
web captures. They were applied to `TGame_GameforgeStage`, checked against complete chart rows, then
deployed atomically to the live database and registered by the importer. Each rerun retains the same values.

| Migration | Verified scope |
|---|---|
| 027 | 1,979 more ID-specific monster level/HP pairs; 494 level changes; original rows/EXP retained |
| 028 | 9,471 decoded shared client fields, including 6,883 item names; NPC candidates remain deferred |
| 029 | 545 missions with matching type, parent, objectives and public giver; 1,083 gold/XP fields and 143 level/main fields |
| 030 | 56 normal gold-shop item sets, with item existence and final-price checks |
| 031 | 2,051 explicit Valorian/Derion/Gor item-country mappings; ambiguous generic country labels retained |
| 032 | Neutral level-one creation, ignored legacy start option, no private welcome mail or account-mount replacement |
| 033 | Remove 163 higher-level starter-skill assignments and clear only their 111 starter hotkeys |

The individual before/after values and deferred records are in `Gameforge/normalization/`. The readable
[`identity-audit.html`](../../Gameforge/normalization/identity-audit.html) compares original IDs with the public
catalogues and includes direct lookups of same-name monster variants. Catalogue ranges must not be assigned
arbitrarily to an individual ID. The website's derived item power level is not simply its raw attribute grade.

`Tools/GameforgeReference/client_facts.py`, `catalogue.py`, `direct_variants.py` and `identity_audit.py` capture
and compare evidence. The `prepare_*.py` tools generate plans from saved baseline charts; `normalization.py`
generates guarded field updates. **Do not regenerate an applied migration from the modified live database.**
`verify_normalization.py` compares every column/row in the affected charts with the baseline plus only the
planned changes. `test_creation.py --database <explicit-db> --output <json>` tests all six classes/four legacy
options inside one rollback transaction, including preserved account pets and absence of custom mail and
higher-level skills. It leaves only identity-number gaps. Raw pages, saved chart snapshots, verified SQL
backups and numeric client-file backups are under `.runtime/gameforge-normalization/`.

Deploy the corresponding prepared numeric client patches with `prepare_client_sync.py` /
`deploy_client_sync.py`, preserving current translations and unrelated bytes, and restart Map to reload
templates. Original client formats differ; a whole-file copy is not a general conversion.

This is not a complete official server-database import. Unpublished monster EXP/combat columns, progression
curves, loot probabilities, spawn mechanics and unsupported quest/NPC dependencies remain unverified.

### Supported client-content reconstruction (034)

`034_gameforge_supported_content.sql` inserts 790 supported rows: eight mount deeds, seven noncombat
species registrations, 128 NPCs, 24 explicit NPC-to-existing-portal links, nine local map routes and 134
craft recipes with their ingredients, rewards and derived class conditions. It also widens NPC/monster
labels to Unicode, preserving defaults and the inspected name indexes. Existing rows are retained and
conflicting import keys abort the transaction. It requires the corresponding Map `QT_CRAFT` handler.

The [deployment report](../../Gameforge/server-import/report.html) distinguishes original client fields
and published giver/output data from local compatibility policy. In particular, the recipe class gates
are derived from the output-item class mask; they are not an official server-condition export. Ordinary
mission conditions, combat stats, drops and missing skill effects are not fabricated. The full original-ID
audit is broader than the previous client-import delta.

`prepare_server_content.py` generates from the saved **post-033** snapshot, pinned client and cached public
evidence. Do not regenerate an applied 034 from a modified live database. `verify_server_content.py`
compares every pre-existing row of the affected tables and allows only planned insertions. Explicit
`retained_hashes.py --exclude ...` checks protect all other tables. `Tools/GameforgeServerProbe` loads the
actual SQL charts and exercises packet handlers using ephemeral characters with no SQL gameplay writes.
`analyze_gameforge_sources.py` records publisher sources, native navigation NPC endpoints and public
quest-tree edges; its analysis does not automatically activate unresolved mission chains.

### Gameforge EXP through 140 and supported regional deliveries (035–036)

`035_gameforge_progression_140.sql` uses the 26 November 2018 EXP table published by the CZ Gameforge
team. It corrects 27 old cumulative thresholds and adds rows 126–140, with zero as the closed ceiling
at maximum level. SQL row L contains the threshold to reach L+1. Client fees are original; other new
columns retain level-125 compatibility values and are explicitly not certified Gameforge curves.
Deploy the accompanying Map EXP overflow/cap and soul-bar corrections together with the chart.

`036_gameforge_region_deliveries.sql` adds 12 closed NPC-delivery missions with completion records,
terms, rewards and reconstructed eligibility conditions, Lamian and Elina with 26 exact published
stock entries/prices, and two local terrain-unit routes. It does not fabricate monster spawns or drops.
68 existing regional NPC placements were verified. 126 other missions and nine portal NPCs remain deferred.

The [report](../../Gameforge/progression-140/report.html) links publisher evidence, frozen plans,
deployment and tests. `prepare_progression.py` / `prepare_high_level_regions.py` generate only from
the immutable post-034 snapshot. `verify_high_level.py` checks all 34,603 prior affected-chart rows plus
143 additions, with only the 27 planned EXP edits permitted. 194 other game tables and 69 global tables
(excluding migration metadata) are retained. `Tools/GameforgeHighLevelProbe` exercises actual SQL
templates and packet handlers without writing character progress. Applied migrations must not be
regenerated from the modified live database.

The [combined evidence report](../../Gameforge/combined-evidence/report.html) joins original client
records, verified public Gameforge captures and a later read-only server snapshot. Its
`reconstruction-plan.json` records missing dependencies and source conflicts; it is not an applied
migration. `join_gameforge_evidence.py` checks typed IDs, raw-source SHA-256, quest objectives/rewards,
NPC dependencies, monster attribute references and portal edges. Do not turn guidance points into
spawn counts, qualitative loot labels into percentages, term-21 spawn references into monster IDs,
or terrain heights into certified portal landing heights.

### Further verified fields and shops (037)

`037_gameforge_verified_regional_fields.sql` restores the exact published level/HP pairs for monster
IDs 3529 and 3588 using separate attribute clones, aligns 16 mapped original-client fields on five
other monster templates, and registers Elrod 26647/26648 with 22 source-verified gold-shop stock rows.
The imported level/HP values do not certify the retained damage, defence, mana, EXP or AI parameters.
It preserves old attribute rows and aborts on conflicting keys or field baselines. An outer transaction
covers all three parts. The live deployment also registered the migration atomically.

`Gameforge/server-completion/plan.json` is frozen against `.runtime/gameforge-verified-import/before/`;
do not regenerate it from modified live charts. Stage/live full-row comparisons, idempotence and a
deliberate conflicting-baseline rollback probe passed. SQL-loaded packet probes exercised all 22
new purchases plus existing delivery/EXP regressions using the deployed server DLL, with no SQL
gameplay writes. The Map service reloaded the charts. The
[remaining-content report](../../Gameforge/server-completion/report.html) lists all unresolved IDs and
dependencies; this migration does not invent quest conditions, monster populations or drop odds.

### Training Registration / Gripan (038)

`038_gripan_training_registration.sql` repairs six corrupted fields on Gripan (NPC 20001), whose invalid
country `69` blocked both quest markers and NPC conversations. Country, class selector, required item
and position come from the pinned original CZ client and match the current game client. The frozen
source and before-state are in `Gameforge/quest-training/gripan-repair.json`. The migration accepts only
that exact baseline or the already-repaired values. Quest 7981, its completion 7983, rewards and player
progress remain unchanged. Restart Map after applying it so the NPC registry reloads.

### Dialogue NPC maps (039)

`039_npc_dialogue_maps.sql` moves NPCs 22424–22433 from SQL map 11 to map 12, matching both the
pinned original CZ client and the current client. The mismatch prevented dialogue quests 4578–4587
from executing on the client's map. `Gameforge/npc-map-repair/plan.json` retains the source hashes
and frozen before-state. The migration checks NPC identities, exact position bits and quest links,
accepts the repaired map for reruns, and changes only `TNPCCHART.wMapID`. Restart Map to reload it.

SQL-backed packet probes use the deployed Map DLL and isolated prerequisite progress to exercise each
dialogue. The deployment report records both the original failure and the repaired responses, plus
wrong-map/prerequisite guards. The server also resolves the dialogue response's NPC ID from its NPC
trigger, so the client can match it to the selected NPC. Saved player quests and inventory are unchanged.

### Skill target-active prerequisite (040)

`040_gameforge_skill_target_active.sql` restores skill 201's `wTargetActiveID` from 0 to 200, matching
the pinned original CZ client's `TSkill.tcd`. The comparison checked previous-active, target-active and
durability-selector fields for all 765 shared skill IDs; this was the only difference. The source hash,
layout and frozen before-state are in `Gameforge/normalization/skill-active-wear.json`. The migration
requires effect 200 and accepts only the expected before-value or the already-correct value; unexpected
or missing rows abort. Five connection-local temporary-table scenarios passed, including reruns and
conflicting/missing-row rejection. It was applied with the rebuilt Map service on 2026-10-28. A read-only
probe using the deployed library confirms prerequisite 200 and all loaded fields on 765 skills,
27 magic options and 142 ammunition-consuming weapons. See the
[deployment record](../../Gameforge/deployments/2026-10-28-baseline.json); the actual skill chain still
requires verification in the client.

### Persistence, mail and inventory integrity (041–047)

Applied with the [2026-10-30 deployment](../../Gameforge/deployments/2026-10-30-wolverine.json)
(041–046) and the [inventory repair](../../Gameforge/deployments/2026-10-30-inventory.json) (047).

- `041_character_save_integrity.sql` repairs the inherited save procedure without changing
  formulas or rewards, and removes the private name-only gift.
- `042_quest_post_operations.sql` adds a durable `SendPost` issuance identity and continuation outbox.
- `043_character_save_queue.sql` adds the SQL save queue. Apply it before the Map image that uses it.
- `044_territory_occupation_targets.sql` repairs territory occupation target integrity, with no reward,
  timing or balance changes.
- `045_operator_post_receipts.sql` keeps durable receipts for SQL-queued server reward mail.
- `046_wolverine_mail.sql` provisions the WolverineFx.SqlServer message store and transport for the
  Map and World mail queues. Production runs with auto-DDL disabled.
- `047_inventory_visible_slots.sql` moves items beyond client-visible container capacity into
  visible slots. Stop Map and drain its save queue first; it changes only slot coordinates.

### 048 Character welcome mail

`048_character_welcome_mail.sql` adds the explicitly requested custom welcome gift. It starts disabled
and never enrolls existing characters. A trigger registers characters born while SQL settings are
enabled; the Map actor freezes their letter at the first authenticated, playable main-session entry.
Deploy the matching Map image before running [`enable-welcome-mail.sql`](../enable-welcome-mail.sql).
That activation selects 5 small life potions (8001) and 5 small mana potions (8101), after checking the
native item chart. Settings and item counts live in `TWelcomeMailSettings` / `TWelcomeMailItem`.

`TCharacterWelcomeMail` stores the immutable first-entry intent and dispatch acknowledgement in SQL.
Wolverine SQL transport and the permanent native operator-mail receipt recover accepted delivery
without another gift after replay, collection or deletion. There is no filesystem game-state journal.
Setting `Enabled=0` stops enrollment and preparation; previously prepared letters still recover.
An eligible character entering while disabled consumes eligibility without postponing a gift to a
later login. Configuration changes affect unprepared letters only. Migration reruns preserve settings
and receipts; there is no existing-character backfill. See [`welcome-mail.json`](../../Gameforge/welcome-mail.json).

### 049 Dianna quest turn-in

`049_dianna_quest_turn_in.sql` corrects only quest 8007's completion NPC from 20004 to Karl (20012).
The pinned `TQNode.qpd` explicitly assigns mission 8006's completion marker to Karl; existing SQL
already has both objectives satisfied on the reported character. The migration guards quest identity,
completion term and NPC/map, preserves progress and rewards, and accepts reruns. Restart Map to reload
the quest trigger index. Evidence and remaining reward/client gaps: [`dianna-quest-turn-in.json`](../../Gameforge/dianna-quest-turn-in.json).

### 050 Quest completion NPCs

`050_quest_completion_npcs.sql` corrects 30 further completion NPC assignments from pinned original
quest/navigation records. It validates mission/completion identities, exact objectives, completion
conditions and NPC map/country before one atomic update; reruns retain already corrected values.
Only completion trigger IDs change. All 1,497 existing completion actions were audited; 699 NPC
actions still need compatible reference/graph evidence. See [`quest-turn-in-npcs.json`](../../Gameforge/quest-turn-in-npcs.json)
and its complete before/after reports. Restart Map after applying the migration.

### 051 Gor paper quest givers

`051_gor_paper_quest_givers.sql` completes the scoped Gor repair by assigning missions 8883/8885/8887
to Houba (22919), matching both original start and completion markers. Their completion actions were
already repaired by 050. Mission identities, objectives, rewards, conditions and NPC identity are
guarded; only the three acceptance trigger IDs change. Repeat caps and player progress are retained.
Seven isolated SQL checks and three actor acceptance/turn-in cases pass. See [`gor-quests.json`](../../Gameforge/gor-quests.json)
for the full Gor/Tebekut audit and its incomplete quest-chain/reward coverage. Restart Map to reload.

### 052 Gor event missions

`052_gor_event_missions.sql` restores six of the thirteen requested disabled Gor missions: 233–237
at Elyssa and 2398 at Pivař, together with their six completion actions. NPC labels, item objectives
and rewards come from the pinned client; existing repeat caps are retained. The import checks an
exact semantic baseline, NPC/item dependencies, running legacy quests and unexpected child actions.
Nine isolated SQL scenarios and six new actor cases pass. It changes static SQL charts only, with no
invented event drops or calendar rules. Seven missions still need missing reward/objective/chain
contracts; see [`gor-quest-activation.json`](../../Gameforge/gor-quest-activation.json). Restart Map to reload.

### 053 Gor tripartite pact

`053_gor_tripartite_pact.sql` restores level-90 mission 547 at Bílý sokol (26200), completing at
Randaygaron (26436) through action 548. Its exact rewards are 1,782 money units, 855 EXP and 167
Soul Power; deploy the RT_SOUL-capable Map image with the data. Existing repeat cap 1 is retained.
Inherited mission 3200 has a stale prerequisite on 547 but is a different completion action in the
pinned client; it is quarantined before that dependency could expose obsolete content. The import
rejects any saved target progress, unexpected active dependencies, missing NPCs or changed semantic
baselines, including unused reward metadata. Ten isolated migration scenarios and four native
quest-store lifecycle scenarios pass. Migration 054 later resolves the other five regular missions
under an explicit reconstruction exception; the New Year event stays disabled. See
[`gor-remaining-quests.json`](../../Gameforge/gor-remaining-quests.json).

### 054 Gor reconstructed missions

`054_gor_reconstructed_missions.sql` applies the user's approved exception for the five remaining
missions (1082/1084/1203/1208/3209). It restores pinned NPCs, conditions, objectives and rewards,
adds their canonical completion actions and repeatable seal producer 3210, and quarantines six
incompatible legacy helpers. It adds one stationary population for each required monster kind
at the pinned navigation target, with 60-second delay and 100% spawn chance. These population
parameters and the two-round PvP-only match are reconstruction choices, not publisher certification.
Arena rows 1/2 explicitly opt in through `bQuestMatch`; sizes become 3/5, existing fees stay intact.
Deploy the new Map image alongside this migration (type-28 results and default RT_POINT support).
Sixteen isolated import scenarios and five SQL-loaded lifecycle scenarios cover native quest and
inventory reload, repeatable seals, consumed ingredients and replay refusal. Legacy progress or
identity conflicts reject atomically. New Year mission 291 remains disabled. See
[`gor-remaining-quests.json`](../../Gameforge/gor-remaining-quests.json).

### 055 Gor content repairs

`055_gor_content_repairs.sql` aligns 32 existing recipes and nine aligned mission reward lists
with the pinned client, adds recipe 10634 at Beshil, and restores Corneus missions 5917/5919 with
their canonical completion actions. Existing recipe NPCs, class restrictions, caps and aligned
mission progress remain intact. Source type-0 ingredient slots remain inactive. Conflicting identities,
missing dependencies, legacy Corneus progress and pending character snapshots reject atomically.
Fifteen import scenarios and 44 SQL-loaded execution/inventory/quest reload cases pass, including
repeatable Corneus exchanges. No runtime code changes or invented drop rates are involved.

### 056 Gor wake-up quest

`056_gor_wakeup_quest.sql` restores mission 7307 (Parakelius 25223 on map 2010 to Biseira 26003
on map 0), completion 9720 and prerequisite 7243. The inherited switch action occupying ID 7307
is preserved under internal ID 40007307, with its trigger 7125, condition and switch 363 unchanged.
It rejects saved legacy progress, occupied identities and external references. Thirteen import
scenarios and two SQL-loaded execution cases verify persistence, destination-map gating and the
old switch action. This does not certify the whole trial/portal chain or alter its balance.
Both migrations are data-only; restart Map to reload. Evidence:
[`gor-content-repairs.json`](../../Gameforge/gor-content-repairs.json).

### 057 Gor training

`057_gor_training.sql` activates the 14 captured initial Gor training missions and their
completion/pickup actions. The once-per-character cap, guaranteed missing quest items and fixed
60-second Moray population are explicitly approved substitutes. Existing legacy routing and player
state are preserved. The frozen plan, approval, SQL tests and deployment evidence are in
`Gameforge/gor-training.json` and `Gameforge/gor-training/`.

The working native client also needs the three routing alias definitions. Run
`python Tools/GameforgeReference/repair_training_client.py --apply` from the repository root,
then fully restart the game. Without these client records the sword objects ignore the
advertised quest IDs and cannot open their collection dialogs. The tool preserves existing
records, saves a backup and can be rerun without adding duplicates.

### 058 Gor portal destinations

`058_gor_portal_destinations.sql` aligns the second guard post and Marka's hideout with
captured portal acknowledgements and removes the duplicate portal binding on NPC 26176.
It reuses the existing second-post spawn, adds one captured hideout spawn and preserves player
state. Run the isolated migration and full request/World/verdict checks with
`FOURDEV_TRAINING_SQL_TEST=1 python Tools/GameforgeReference/test_gor_training_sql.py --portals`.
Evidence and deployment: `Gameforge/gor-training/portal-destinations.json`.

### 059 Gor Moray combat

`059_gor_moray_combat.sql` corrects the uniquely owned level-10 Moray attribute row:
physical power 72–75, magic power 74–77, physical attack level 23 and MP 485 match
the original server capture. The internal base/weapon split uses the existing level-10
base and is explicitly recorded as an inference. Other monster attributes, quest rules
and combat formulas are preserved. Run the captured-packet and isolated SQL/native hit
checks with `FOURDEV_MORAY_SQL_TEST=1 python -m unittest discover -s Tools/GameforgeReference -p test_moray_combat.py -v`.
Evidence and remaining unknowns: `Gameforge/gor-training/moray-combat.json`.

### 060 Gor Moray defense

`060_gor_moray_defense.sql` applies the explicitly approved functional substitute for
Moray 801: physical and magic defense levels 124 -> 11. It depends on 059 and leaves
damage-reduction power, other attributes and player progress intact. The value 11 is
the inherited standard level-10 reference, not a verified Gameforge value. The reviewed
SQL body is the same as `Gameforge/gor-training/moray-defense-proposal.sql`.
Validate both repairs in an isolated SQL fixture with `FOURDEV_MORAY_SQL_TEST=1
FOURDEV_MORAY_DEFENSE_TEST=1 python -m unittest discover -s Tools/GameforgeReference -p test_moray_combat.py -v`.
Approval, checks and deployment: `Gameforge/gor-training/moray-defense-proposal.json`.

### 061 Gor Marka spawn

`061_gor_marka_spawn.sql` corrects only the three coordinates of existing Marka spawn
5024. Two captured full-HP appearances with that same spawn ID match the pinned
quest 11027 hunt marker; inherited SQL placed the boss about 90 units away and
10 units higher. Existing count, radius, probability, delay, attributes and saved
progress are retained. Run the isolated migration, rejection and SQL-loaded native
appearance/kill-credit/respawn checks with `FOURDEV_MARKA_SQL_TEST=1 python -m
unittest discover -s Tools/GameforgeReference -p test_marka_spawn.py -v`.
Evidence and remaining limits: `Gameforge/gor-training/marka-spawn.json`.

### 062 English display names

`062_english_display_names.sql` (issue #33, part 1) switches display text back to English: it reverses
028's 6,883 `TITEMCHART.szNAME` replacements, translates 8 items, 152 NPC IDs and 7 monster IDs (Czech from
034/036/037 plus German legacy names, including 'Basis Portal') and the migration 048 welcome mail. 7,063 values
change; no ID or stat column does. Each row accepts its old or new text and throws 51062 on anything else, NULL
included. Pre-19feb56 English is Araz-era and not publisher-verified; 178 draft translations (`from` cs/de) are
listed in [`Gameforge/localization/drafts.json`](../../Gameforge/localization/drafts.json). Proper names
(including `Géronimo`, `Delnié`) are unchanged. Customised welcome-mail text is left alone. Verification
(restored copy, second run 0 changes, checksums of all other columns equal): see
[`062-verification.md`](../../Gameforge/localization/062-verification.md). Restart Map to reload. Deployed 2026-12-06 with the English client files (PRs #35, #37, #39, #40):
[`Gameforge/deployments/2026-12-06-english-display.json`](../../Gameforge/deployments/2026-12-06-english-display.json).

### 063 Regional dialogue missions

`063_regional_dialogue_missions.sql` (issue #18, user-approved scope) adds five Anbari/Undred missions that
need no monster: 11245 (talk to gate guard 26659) then 11247 (turn in to Peciled 26658); 11331 (pick up
mushrooms 15121-15123 from NPCs 26679-26681) then 11340 (deliver to Garus 26678); and 11358 (item 9898 given on
accept, 9900 picked up from NPC 26672). 15 quest rows with their original-client completion, routing-pickup and
give-item helpers, 17 terms, 15 conditions and 15 rewards. Names, parents, terms, helpers, rewards and NPCs come from
the pinned client; EXP/gold equal the published values (the type-9 soul reward is paid by Map's default soul handler; client display unverified). These
are RECONSTRUCTED, not publisher values: the level gate (client minimum when given, else the displayed level), repeat
count 1, `bForceRun`/`bConditionCheck` 0, the helper trigger types and the pickup/give-item conditions (same shape as
migration 036 and routing quest 8005). Item 9898 is given on accept but nothing in the client data requires or consumes it (reconstruction gap). Parents 11327/11356 come from 036. Rows must be absent or exactly equal; saved
a missing NPC/item/parent, or (before the first run only) saved progress or other quests referencing these IDs, throw 51063; after the first run the exact-row checks alone apply. The other 121 missions stay out (blocked by monster
spawns/drops, issue #17). Generator: `Tools/GameforgeReference/prepare_dialogue_missions.py`. Verification (restored
copy, second run 0 changes, other-table checksums equal, re-run with saved progress present 0 changes, 76 probe checks against the current source build of Map):
[`verification.md`](../../Gameforge/regional-dialogue-missions/verification.md). Restart Map to reload. Applied live 2026-12-06 via
`mssql-importer` (backup `TGame_gsp_pre063_20261206.bak` in the mssql data dir); Map restarted and indexed 6,478 quests; not real-client verified.

### 064 Regional portals

`064_regional_portals.sql` (issue #18, user-approved scope) adds the nine missing Anbari/Undred portals (4700-4704, 20178, 6013-6015)
with their portal NPCs (26585, 26588, 26595, 26596, 26597, 26627, 26641, 26640, 26639) and the 48 client routes that touch them: 9 rows each in
`TNPCCHART`, `TPORTALCHART`, `TSPAWNPOSCHART` and `TNPCITEMCHART` (the NPC-to-portal binding) and 48 in `TDESTINATIONCHART`. NPC identity and position,
portal x/z, route prices and country flags come from the client. SUBSTITUTE, not a publisher value: no live capture of the server's arrival point exists,
so each landing spawn (`wSpawnID` = portal ID, like every existing portal) uses the client portal x/z and the client's terrain height at that point
(bridges and platforms may raise the real floor; the user tests each route). The country conditions are a RECONSTRUCTED rule measured on the 885
routes present in both client and server: the new portals are neutral (`bCountry` 3, ungated, like hubs 4008/4013); a single-country route from a
neutral ungated portal to a gated home portal gets `bCondition1` 1 (67 of 67 existing analogues); all other routes, including 20000/20001 to 20178,
get none. The client's portal flag pair is `[0,1]` for all nine and is not informative. Existing portals and routes are untouched; rows must be absent or
exactly equal and foreign rows on the new IDs throw 51064. Generator: `Tools/GameforgeReference/prepare_regional_portals.py`. Verification (scratch copy,
second run 0 changes, other-table checksums equal, 178 probe checks against the current source build of Map):
[`verification.md`](../../Gameforge/regional-portals/verification.md). Restart Map to reload. Deployed: applied live 2026-12-06 via mssql-importer (backup TGame_gsp_pre064_20261206.bak in the mssql data dir; Map restarted and initialized 2764 NPCs).

### 065 GM test gift catalog

`065_gm_test_gift_catalog.sql` is user-requested CUSTOM GM/testing content, not Gameforge baseline (like 048).
It adds 118 prebuilt gear/accessory templates (`TQUESTITEMCHART` 50001-50118: 86 level-34 top-grade gear pieces and 2
necklaces at +24, 3 rings and 3 earrings at +0 in four stat profiles, magic options from `TITEMMAGICCHART.wRareBound`;
level-120 tournament gear and class-less items are not used; ties on top grade, e.g. Dawn/Twilight pairs, are all included) and 128 tool-only gifts (`TCMGIFTCHART` 2000-2117 gear as type 2, 3000-3009
upgrade consumables as type 1). Options with `bRvType<>0` are only used when the item's matching revision column is
non-zero. It asserts the expected source counts and fails (THROW 51065) if a target ID already holds a different row;
re-runs insert nothing. Restart `worldsvr` (gift chart) and `mapsvr` (templates).

### 066 GM test gift glow

`066_gm_test_gift_glow.sql` (custom GM/testing content, follows 065) sets `bGradeEffect=10` on the 93 065 templates
that are +24 and not cloaks (85 gear + 8 necklaces; rings, earrings and the cloak stay without glow), adds tool-only
gift 3010 (Formula of Transformation x200, rerolls the glow) and reseeds the `TCMGIFTCHART` identity to the highest
`wGiftID` below 2000 (065's `IDENTITY_INSERT` bumps it to 3009). Mails delivered before 066 keep no glow.
Restart `mapsvr` (templates) and `worldsvr` (gift chart) after applying.

### 067 GM test gift drop, iconless items

`067_gm_test_gift_drop_iconless.sql` (custom GM/testing content, follows 065/066) deletes 7 of the 065 gifts and
their templates (items 22406, 23206, 23306, 23506, 23606, 23706, 23906: unfinished RageZone grade-42 items with no
visual in the client's `TItem.tcd`, which show an empty icon and crash on delete). No replacements, so daggers and
wands have no gift; `TITEMCHART` is untouched. Leaves 111 templates and 122 GM gifts. Restart `mapsvr` and `worldsvr`.
After 066/067, hand re-runs of 065 and 066 are expected to fail (THROW 51065/51066) rather than restore the removed
rows.

### 068 GM item grant log

`068_gm_item_grant_log.sql` is custom GM tooling (not Gameforge baseline): creates `TGMITEMGRANTLOG` (one audit row per GM item grant attempt, success
and failure; operator login, target, all item fields, result code) and the insert procedure `TGmItemGrantLogAdd`. `wItemID`/`wValue1..6` are `int` so a
rejected out-of-range value is logged as sent. Idempotent (table guarded, procedure `CREATE OR ALTER`); no data changes and no restart needed by itself,
but the grant feature needs `controlsvr`, `worldsvr` and `mapsvr` rebuilt. Plan and flow: [`docs/development/gm-item-grant.md`](../../docs/development/gm-item-grant.md).

### 069 Auction buy-direct bidder scope

`069_auction_buydirect_bidder_scope.sql` (issue #62, functional defect fix, not a balance change) re-creates the inherited
`TAuctionBuyDirect` with the same signature, return codes and tax. The old proc dropped the lot's best bidder with
`DELETE TAUCTIONBIDDER WHERE dwCharID = @dwDropBidder` (no auction filter), wiping that player's winning bids on every
other lot without a refund, and ran the delete before its `RETURN 7` count check. The delete is now scoped to the bought
lot and runs after the check. Verified with a rolled-back SQL scenario on the live database before and after
(`dotnet run --project Tools/QuestEngineCheck -- --auction-buydirect-rollback`). No restart needed.

### 070 Post operation receipts

`070_post_operation_receipts.sql` (issue #63, functional defect fix) creates `TPostOperation`, the receipt table for
player mail operations (send, take a mail's contents, pay a bill) that the Map now journals as version-5
`TCharacterSaveQueue` records (character snapshot + item operations + one immutable mail operation) before answering
the client. Schema only, idempotent (table guarded). **Drain the Map save queue before deploying**
(`TCharacterSaveQueue` empty): an older Map image rejects a version-5 record at startup, and the new Map checks the
table at startup. Apply the migration before the Map image, then rebuild `mapsvr`.

Each receipt keeps `PayloadHash`, the SHA-256 of the operation content stamped when the Map created it (not recomputed
from a later record shape), so a deploy that changes the record layout cannot make an already committed operation look
like an id reuse.

**Recovery when the mail operation at the head of the Map save queue keeps failing.** The Map logs an Error naming the
operation (`Mail operation <id> (<Kind>) for character <id> failed; the SQL save queue is blocked behind it`), refuses
that character's mail requests, and holds every later save record behind it (admission is denied until the queue drains).
1. Read the Error text: an attachment id that is already owned or a missing recipient/bill needs data repair; an
   "operation id with different content" error means the receipt in `TPostOperation` belongs to another operation.
2. A hash mismatch is a real conflict (an operation id reused for other content) or corruption, never a stale layout:
   the hash is stamped once and never recomputed. Inspect the `TPostOperation` row and the queued record. Never edit
   `PayloadHash` to clear the error: the replay would adopt the other operation's result while the snapshot still
   debits the player, so the money or item would vanish. If the receipt row for that id is the same operation, it
   committed already and the record only needs its snapshot applied.
3. If the operation cannot succeed (for example its attachment id collides with an existing item), fix or remove the
   conflicting `TITEMTABLE` row in a transaction, then restart `mapsvr`; recovery replays the record before admission.
4. Never delete the queue row by hand unless the character's snapshot in it is superseded and the operation is
   confirmed not to have committed (no receipt, no mail row, the item still in the character's save): that discards
   the player's money and item moves.

### 071 Auction operation receipts

`071_auction_operation_receipts.sql` (issue #13, functional defect fix) extends migration 070's `TPostOperation` for the
auction: a nullable `Outcome nvarchar(max)` column (the proc's outcome and the letters written, as JSON, so a replay
answers from the receipt) and the `Kind` check now admits 4 register, 5 bid, 6 buy direct, 7 cancel, 8 end. The table name
`TPostOperation` is kept: it is the Map's one operation receipt, and renaming an applied table would need a data copy.
Schema only, idempotent. **Drain the Map save queue before deploying** (`TCharacterSaveQueue` empty): version-5 records
with an auction operation and the new version-6 record (no character snapshot) are rejected by an older Map. Apply the
migration before the Map image; the new Map checks the `Outcome` column at startup. Verified with
`dotnet run --project Tools/QuestEngineCheck -- --auction-operation-rollback Database/migrations/070_post_operation_receipts.sql Database/migrations/071_auction_operation_receipts.sql`
(rolled back, applies the schema inside its transaction when missing). The 070 recovery notes apply: a failing auction
operation at the queue head is logged with its id and kind; never edit `PayloadHash`.

### 072 Castle settlement journal

`072_castle_settlement.sql` (issues #73/#78, functional defect fix) creates `TCastleSettlement` (one row per castle war end, keyed by a
GUID the Map mints) and `TCastleSettlementStatExp` (one row per snapshotted winner owing the stat exp, with an `AppliedAt` mark).
Schema only, idempotent (tables guarded), no procedure changes: `TSaveCastleOccupy` is still the inherited non-idempotent proc, now
called once per settlement id inside the Map transaction that also inserts the reward letters. The Map checks both tables at start,
so apply the migration before the Map image, then rebuild `mapsvr` (and `worldsvr`: the Map/World castle packets gained the id).
Open settlements (not applied, stat exp owed, or not echoed by the World) are finished at the next Map start.
Live check: `dotnet run --project Tools/QuestEngineCheck -- --castle-settlement-rollback Database/migrations/072_castle_settlement.sql`.

**Parked settlements (`QuarantinedAt`, `LastError`).** A settlement whose replay can never succeed is parked at Map start instead of
crash-looping the Map: the Map logs an Error naming the settlement id, sets `QuarantinedAt`/`LastError`, and skips it from then on. Only an
error that repeats parks a row (a letter that no longer validates, a rejected attachment, a SQL constraint or THROW error, unreadable stored
letters). **Anything else** (a lost or busy connection, a deadlock or timeout, an exhausted pool, a blocked save lane, the settlement's own
applock timeout) is retried once and then left open for the next start, never parked. The Map logs a Warning with the count of parked rows at
every start. Operator procedure:
1. `SELECT SettlementId, Castle, Type, Guild, LastError FROM TCastleSettlement WHERE QuarantinedAt IS NOT NULL;`
2. If `AppliedAt IS NULL` nothing happened for it (castle row, letters, stat exp untouched): fix the cause (data or code), then
   `UPDATE TCastleSettlement SET QuarantinedAt = NULL, LastError = NULL WHERE SettlementId = '<id>'` and restart the Map, which replays it.
3. If the castle's owner is already correct and the settlement can only be dropped, close it by hand rather than deleting it:
   `UPDATE TCastleSettlement SET AppliedAt = ISNULL(AppliedAt, SYSUTCDATETIME()), WorldAckedAt = ISNULL(WorldAckedAt, SYSUTCDATETIME()) WHERE SettlementId = '<id>'`
   and `UPDATE TCastleSettlementStatExp SET AppliedAt = SYSUTCDATETIME() WHERE SettlementId = '<id>' AND AppliedAt IS NULL`
   (the owed stat exp is then given by hand, or knowingly forgone). Never re-run `TSaveCastleOccupy` by hand: each call moves the next war a week.

### 073 Castle stat exp settlement marker

`073_castle_stat_exp_settlement.sql` (issue #92, functional defect fix) creates `TCastleStatExpSettlement` (one row per castle settlement id the
World paid the guild stat exp for) and `TSaveCastleStatExp`, which inserts the marker and calls `TSaveGuildStats` in one transaction and
returns `@bApplied` (0 = already paid, nothing changed) plus the guild's stored skill point/level/exp (`@bOut*`), which the World takes over after an
ambiguous commit. Idempotent (`IF OBJECT_ID`, `CREATE OR ALTER`). Apply it before rebuilding `worldsvr`.
Live check: `dotnet run --project Tools/QuestEngineCheck -- --castle-statexp-rollback Database/migrations/073_castle_stat_exp_settlement.sql`.

### 074 Cash shop operations

`074_cash_item_back_operation.sql` (issue #64, functional defect fix) widens the `TPostOperation.Kind` check to admit 9 and 10. Kind 9,
SendBack: a cash cabinet item the player cannot receive (gone before the proc answered, no room) moves into an operator letter, header and
attachment in one transaction behind the receipt; an item id another character owns is a durable refusal (receipt result 1, no letter,
an Error in the Map log), never an exception at the queue head. Kind 10, CashBonus: `TGame_gsp.TGainCashBonus` (which runs TGlobal_gsp's
proc on the same server) and the receipt commit in one transaction, journaled with the character's snapshot (a version-5 record) that removes the
used-up card, so card and credit stand or fall together; a refusal (character row gone) is a receipt without a letter; a replay reads the receipt. SendBack is a
version-6 record (no character snapshot). Schema only, idempotent.
**Drain the Map save queue before deploying**; apply the migration before the Map image, which checks the constraint at startup
(`VerifyPostOperationSchemaAsync`). Live check: `dotnet run --project Tools/QuestEngineCheck -- --cash-item-back-rollback Database/migrations/074_cash_item_back_operation.sql`.

### 075 Castle war state

`075_castle_war_state.sql` (issue #74, functional defect fix) creates `TCastleWar`: one row per castle with a running war (`Castle` PK, `WarId`,
`EndUnix` the absolute end in Unix seconds, `Payload` JSON, `UpdatedAt`). The Map snapshots each running war there and resumes it after a restart
(see the Map `PORT_STATUS.md`, 2026-12-10 castle war resume). `WarId` is also the war's `TCastleSettlement.SettlementId`; journaling the settlement
deletes the row in the same transaction, and a snapshot for a war whose settlement exists is a no-op. Schema only, idempotent (table guarded).
Apply it before the Map image, which checks the table at startup. Live check:
`dotnet run --project Tools/QuestEngineCheck -- --castle-war-rollback Database/migrations/075_castle_war_state.sql` (rolled back; the 072 check also applies 075
inside its transaction). Operator note: a row that stays in `TCastleWar` after its war is over (an unreadable payload, a war that was never settled) can be
deleted by hand once no settlement with that `WarId` is open.

### 076 Territory war settled

`076_territory_war_settled.sql` (issue #106, functional defect fix) creates `TTerritoryWarSettled` (`WarId` PK, `Territory`, the proc's `Ret`/`Country`/`Guild`, `SettledAt`). Fort, mission and sky garden
wars resume after a Map restart through the same `TCastleWar` table as castle wars (its `Castle` column is the territory id of any type; the applied table is not
renamed). A castle's `TCastleSettlement` row stops a late snapshot reviving a settled war; these types have no journal, so the Map inserts the war's id here in the
same transaction that runs `TSaveLocalOccupy` / `TSaveMissionOccupy` / `TSaveSkyGardenOccupy` and deletes the war's `TCastleWar` row, and a snapshot of an id
here is a no-op. The occupation transaction also reads this table first and, for a recorded war, runs nothing and returns the recorded answer, and at start the Map reads each territory's latest
`SettledAt`, so a restart inside a war window that already had its result starts no second war. Ids older than 7 days are removed by the same statement. Schema only, idempotent (table guarded). Apply it before the Map image, which
checks the table at startup. Live check: `dotnet run --project Tools/QuestEngineCheck -- --castle-war-rollback Database/migrations/075_castle_war_state.sql
Database/migrations/076_territory_war_settled.sql` (rolled back; creates the table inside its transaction when missing). Operator note: a `TCastleWar` row of a
fort, mission or sky garden that stays after its war is over (an unreadable payload) can be deleted by hand once no `TTerritoryWarSettled` row has its `WarId`.

### 077 Character save fence

`077_character_save_fence.sql` (issue #16, phase 1: one map server per channel) creates `TCharacterSaveFence` (`Sequence` FK to `TCharacterSaveQueue` `ON DELETE CASCADE`,
`OwnerKey`, `CharId`; PK `(Sequence, CharId)`; index `(CharId, OwnerKey)`). Each Map server has its own save queue (one `OwnerKey` per server). The Map writes one fence row
per affected character in the same SQL batch as every queue append (a full snapshot, both sides of an exchange, direct item changes, a mail or auction operation) and the row
disappears with its queue row when the entry is applied. A server about to load a character (connect, or the read-back of a main change) refuses with CN_INTERNAL while a row
of ANOTHER owner fences it, so a character moving to another channel server is never read from a row an old server's queued write is about to change. Schema only, idempotent.
**Apply it before the Map image**: the Map checks the table when it opens its queue. The game database runs at compatibility level 100 (no `OPENJSON`), so the append passes the
characters as XML. Live check: `dotnet run --project Tools/QuestEngineCheck -- --save-fence-rollback Database/migrations/077_character_save_fence.sql` (one transaction, rolled
back; it applies the migration twice inside it and runs the shipped append and fence queries). Operator note: a fence row can only outlive its record if the record is deleted by
hand without cascade, which the FK prevents; to release a character whose old server is gone for good, drain or delete that server's `TCharacterSaveQueue` rows (see 043).

### 078 Channel servers

`078_channel_servers.sql` (issue #16, phase 1) makes `TGlobal_gsp` match the three map containers. `TSERVER` already lists the Map servers 2 and 3 in the inherited database
(TMAP2_GSP 5819, TMAP3_GSP 5820, machine 1; the rows are added with those values only when missing, an existing row is not touched), which is what `TRoute` hands to the world and the
login. `TCHANNEL` 50 (Battle Royale) is set to status 0: TLoginSvr offers every `TCHANNEL` row whose status is not 0, and there is no server 50 before phase 3. The BoW server (30) has no
`TCHANNEL` row. `TIPADDR` is untouched (`configure-local-server.ps1` sets its address). Idempotent; restart `loginsvr patchsvr controlsvr` after applying (topology tables). Live check
(rolled back): the file's batch run twice inside an outer transaction on the live `TGlobal_gsp`, then `TCHANNEL`/`TSERVER` read and the transaction rolled back.

### 079 Braise NPC position

`079_braise_npc_position.sql` (issue #19) moves NPC 22273 (Braise) in `TNPCCHART` from the retained SQL
position (3649.86, 86.18, 4245.64) to the pinned-client placement in `Tcd/TNPC00000403.tcd`
(3285.68994140625, 94.87000274658203125, 4609.72998046875) — the placement repair deferred by migration 050.
Only `fPosX/fPosY/fPosZ` change, guarded by the full row identity and exact float bit patterns (either the
before or after state is accepted), under the chart-import app lock with a drained save queue. The December
2026 recount (1,524 completion actions, 826 aligned, 0 verified mismatches) is in
[`quest-turn-in-npcs-20261215.json`](../../Gameforge/quest-turn-in-npcs-20261215.json); a full NPC position
audit found 70 mismatches of mixed character in total (69 still unrepaired after Braise) that are
deliberately not bulk-repaired. Restart
`mapsvr mapsvr2 mapsvr3` after applying. Applied live 2026-12-15 (backup `TGame_gsp_pre079_20261215.bak` in
the mssql data dir); not real-client verified.

### 080 Regional monster singletons

`080_regional_monster_singletons.sql` (issue #23) repairs the two regional monsters whose publisher
detail and catalogue agree on exact singleton level/HP: 3538 (107 / 13654) and 3557 (120 / 9146).
Following migration 037, it clones each monster's own attribute-family row — (32617,80) for 3538, whose
sole referrer it is, and (32611,90) for 3557 — setting only `bLevel`/`dwMaxHP` and the monster chart
level, under the chart-import app lock with a drained save queue and full-row EXCEPT guards. All other
combat fields are retained inherited values and stay unverified, as are spawns/drops (none exist for
these monsters). The other five October conflicts are deliberately untouched: 3527/3546 are range-only,
3547's publisher sources disagree, and 3595/3597 have exact level 115 but range-only HP. Full
per-monster disposition: [`monster-conflicts-20261215.json`](../../Gameforge/monster-conflicts-20261215.json).
Restart `mapsvr mapsvr2 mapsvr3` after applying. Applied live 2026-12-15 (backup
`TGame_gsp_pre080_20261215.bak` in the mssql data dir); not real-client verified.

### 081 Regional spawn reconstruction

`081_regional_spawn_reconstruction.sql` (issue #17) is an explicitly approved functional
reconstruction, **not** a certified Gameforge population export: one spawn point per pinned
TQNode hunt target for the 51 regional monster kinds in the 3527–3588 range (a sparse subset:
3528/3547 have no hunt term in the considered quests, and 3571 already had spawns) that
still-missing Anbari/Undred missions reference and that had no population — 60 spawn rows
(ids 32405–32464), 188 slots. Positions are the pinned client quest targets; slots scale with
each kind's largest hunt objective (`ceil(n/10)`, cap 5). Respawn delay 60 s, country 3
(neutral) and map 0 follow the Gor 054 precedent and the dominant field-spawn convention,
while the slot scaling and scatter radius 5 for multi-slot points are new substitute choices
(48 of 468 existing multi-slot spawns use range 5; most use 10). Guarded by template/attribute identity checks and full-row EXCEPT before/after
states under the chart-import app lock with a drained save queue. Kind 3571 already had spawns
and is untouched. The missions (issue #18) and drop tables remain out of scope.
Frozen evidence: [`regional-spawn-reconstruction-20261215.json`](../../Gameforge/regional-spawn-reconstruction-20261215.json)
(tool `Tools/GameforgeReference/audit_regional_spawns.py`). Verified on a scratch copy (apply +
idempotent re-apply). Restart `mapsvr mapsvr2 mapsvr3` after applying. Applied live 2026-12-15
via mssql-importer; all three Map servers restarted clean (spawn points 18,353 → 18,413,
slots 18,830 → 19,018); not real-client verified. No separate pre-081 backup was retained;
rollback is deleting spawn ids 32405–32464 and their mapmon rows.

### 082 Gor X missions

`082_gor_x_missions.sql` (issue #20) restores the 15 regular Gor "X's Mission" quests
(11384, 11393, 11397, 11401, 11405, 11409, 11413, 11441, 11557, 11561, 11565, 11569, 11573,
11577, 11581) following the mission-3209 pattern from migration 054: giver NPC 26081
(Temisus), collect 5 seal items (15192–15206) from the named seal NPCs (26684–26698, whose
SQL placements already match the pinned navigation points), level conditions from the client
min/max levels, rewards copied verbatim from the pinned client (cross-checked against the
publisher web database: giver, level and EXP/gold agree for all 15). Guarded by
pristine/applied full-row EXCEPT states over all four quest tables under the chart-import
app lock with a drained save queue. The five Gor event quests (8992, 9247, 11080, 22000,
22002) are deliberately not included: event gating and item acquisition are not evidenced.
Frozen evidence: [`gor-x-missions-20261215.json`](../../Gameforge/gor-x-missions-20261215.json).
Verified on a scratch copy (apply + idempotent re-apply). Restart `mapsvr mapsvr2 mapsvr3`
after applying. Applied live 2026-12-15 via mssql-importer (Maps indexed 6,478 → 6,493
quests); not real-client verified. Client text for these quests was lightly edited in the
same change under issue #38 (51 records `draft-mt` → `draft-hand`, `Game/TQuest.mpq`
rebuilt; full client reproduction byte-identical). Seals are granted one per completion by
repeatable producer hunt quests at the same NPCs (the 3210 pattern), restored with the
regional slice in migrations 083/084 below — 082 alone would dead-end at the collect
objective, as an independent review of this change set caught.

### 083 Regional hunt slice A + seal producers

`083_regional_hunt_slice_a.sql` (issues #18/#20) restores 21 standalone pure-hunt regional
missions plus their type-7 completion helpers (42 chart rows): the 20 slice-A missions from
`Gameforge/regional-missions-sliceA-20261215.json` and Gor producer 11388 (Magot's seal).
The 15 seal producers grant one seal (15192–15206) per completion and follow the 3210/3211
pattern (repeatable, `bCountMax` 0; helper `bCountMax` 1/`bMain` 1); the other six are
one-time missions (063 pattern). Headers/terms/rewards are pinned-client values
cross-checked against publisher data where a publisher row exists (producer 11388 is
client-only); eligibility conditions follow the 063 reconstructed rule. Guarded by
pristine/applied full-row EXCEPT states over all four quest tables plus a saved-progress
guard, under the chart-import app lock with a drained save queue. One disclosed deviation:
quest 11349's client parent is 11346 (then unrestored), so its `dwParentID` is temporarily
0; migration 085 restores the 11346 chain and this parent. Verified on a scratch copy
(apply + idempotent re-apply, with 084). Applied live 2026-12-15 via mssql-importer
(Maps indexed 6,493 → 6,535 quests); not real-client verified.

### 084 Gor producer spawns

`084_gor_producer_spawns.sql` (issue #20) adds approved-substitute populations for the six
Gor kinds hunted by producer 11388 (3500, 3501, 3508, 3509, 3516, 3518; one slot each at the
pinned hunt points, 60 s delay, country 3, map 0 — the 081/054 policy, not publisher data).
Frozen evidence: [`gor-producer-spawns-20261215.json`](../../Gameforge/gor-producer-spawns-20261215.json).
Verified on a scratch copy with 083. Applied live 2026-12-15 via mssql-importer (spawn points
18,413 → 18,419); not real-client verified.

### 085 Regional chain slice B

`085_regional_chain_slice_b.sql` (issue #18) restores two regional chains — 11251→11253→11255
(under slice-A 11249) and 11344→11346→11351→11352 (under slice-A 11342) — plus their type-7
completion helpers (14 chart rows), and restores quest 11349's client parent (`dwParentID`
11346, severed to 0 in slice A). Headers/terms/rewards are pinned-client values cross-checked
against publisher data; eligibility follows the 063 reconstructed rule. Guards: external
parents and trigger NPCs exist, every hunt kind (3542/3549/3572/3573/3575) already has spawns,
pristine/applied full-row EXCEPT states over all four quest tables, and a saved-progress
guard that only blocks the fresh-apply path (063 pattern). Frozen evidence:
[`regional-chain-sliceB-20261215.json`](../../Gameforge/regional-chain-sliceB-20261215.json).
Verified on a scratch copy (apply + idempotent re-apply, incl. the 11349 parent). Applied
live 2026-12-15 via mssql-importer (Maps indexed 6,535 → 6,549 quests); not real-client
verified. Client text for the 7 quests lightly edited under issue #38 in the same change
(24 records `draft-mt` → `draft-hand`).

### 086 Regional seal pairs

`086_regional_seal_pairs.sql` (issue #18) restores the 28 country-pair seal missions
(14 seal items × givers 20760 Medeilos / 20831 Totilla) plus their 28 type-7 completion
helpers (56 quest-chart rows). Headers/terms/rewards are pinned-client values cross-checked against
publisher data; eligibility follows the 063 reconstructed rule (client min/max levels).
Server-only fields not exported by the client keep the 063/085 values (`bCountMax` 1/0,
`bForceRun`/`bConditionCheck` 0, helper trigger at the turn-in NPC).
Seals are farmed from the repeatable slice-A producers (083), one per completion. Guards:
giver NPCs (map 0), seal items and all 14 producer quests exist; pristine/applied full-row
EXCEPT states; conditional saved-progress guard over both progress tables (063 pattern).
Frozen evidence: [`regional-seal-pairs-20261215.json`](../../Gameforge/regional-seal-pairs-20261215.json).
Verified on a scratch copy (apply + idempotent re-apply). Applied live 2026-12-15 via
mssql-importer (Maps indexed 6,549 → 6,605 quests); not real-client verified. Client text
for the 28 quests lightly edited under issue #38 in the same change (100 records
`draft-mt` → `draft-hand`).

### 087 Regional spawn-instance pairs

`087_regional_spawnid_pairs.sql` (issue #18) restores the 8 spawn-instance (term type 21)
pair missions (kinds 3539/3555/3568/3580 × givers 26424/26425) plus their type-7 completion
helpers (16 chart rows). Term 21 counts kills of the named kind anchored at its spawn
(native `CTPlayer::CheckQuest` type-21 rule, `SpawnObjectiveCount` in the .NET port), so
client terms copy verbatim and migration 081's spawns anchor them. Rewards are type-10
(RT_POINT) pinned-client values — the publisher pages carry no EXP/gold for these quests;
eligibility follows the 063 reconstructed rule. Guards: trigger NPCs on map 0, every hunt
kind spawned, pristine/applied EXCEPT states, conditional saved-progress guard. Frozen
evidence: [`regional-spawnid-pairs-20261215.json`](../../Gameforge/regional-spawnid-pairs-20261215.json).
Verified on a scratch copy (apply + idempotent re-apply). Applied live 2026-12-15 via
mssql-importer (Maps indexed 6,605 → 6,621 quests); not real-client verified. Client text
for the 8 quests lightly edited under issue #38 in the same change (28 records
`draft-mt` → `draft-hand`). Review of this change set found the kill path never dispatched
type-21 objectives (only QttHunt, in both engines); the same change set adds the dispatch
in `HuntQuest` (MapService.Loot.cs, regression `Kill_SpawnIdDel_Objective_Advances`, full
Map suite green, maps redeployed) — without it these quests could be accepted but never
progressed. Remote party relays cannot evaluate the proximity rule, so type-21 credit is
local-only there.

### 088 Regional chain slice E

`088_regional_chain_slice_e.sql` (issue #18) restores the 9-mission Anbari chain
11176→11178→11180→11182→11184→11236→11239→11241→11243 (rooted at slice-A 11172) plus its
12 helpers (21 chart rows): type-7 completions, a type-4 routing drop for 11236's crystals
from kind 3535 (trigger 5; prob-20 condition copied from the live 699/700 precedent —
an independent review found its HaveNoItem condition would cap carried crystals at 1
against the ×10 objective, removed by migration 092 below), a
type-3 give-item bait helper for 11241 (11377 pattern) and a type-5 boss-spawn helper
(11263, summoning spawn instance 27757 created by migration 089). Headers/terms/rewards are
pinned-client values cross-checked against publisher data; eligibility follows the 063 rule.
Guards: external parent 11172 typed 8, trigger NPCs on map 0, hunt kinds spawned,
pristine/applied EXCEPT states, conditional saved-progress guard over both progress tables.
Frozen evidence: [`regional-chain-sliceE-20261215.json`](../../Gameforge/regional-chain-sliceE-20261215.json).
Verified on a scratch copy with 089 (apply + idempotent re-apply). Applied live 2026-12-15
via mssql-importer (Maps indexed 6,621 → 6,642 quests); not real-client verified. Client
text for the 9 quests lightly edited under issue #38 in the same change (33 records).

### 089 Regional boss spawn 27757

`089_regional_boss_spawn_27757.sql` (issue #18) creates spawn instance 27757 (kind 3538,
one slot) at the pinned quest-11241 hunt point — the exact id type-5 helper 11263
references. An approved substitute (081 conventions); a field spawn for 3538 at the same
point already exists from migration 081 under a different id, and either instance satisfies
the kind-based hunt objective. Frozen evidence:
[`regional-boss-spawn-27757-20261215.json`](../../Gameforge/regional-boss-spawn-27757-20261215.json).
Verified on a scratch copy with 088. Applied live 2026-12-15 via mssql-importer (spawn
points 18,419 → 18,420); not real-client verified.

### 090 Regional chain slice F

`090_regional_chain_slice_f.sql` (issue #18) restores the 7-mission chain
11362→11364→11366→11368→11370→11372→11375 (rooted at slice-A 11360) plus its 9 helpers
(16 chart rows): type-7 completions, a type-3 give-item helper for 11362's item 15124
(11377 pattern) and a type-5 boss-spawn helper for 11368 (11374, summoning instance 27747
created by migration 091). Headers/terms/rewards are pinned-client values cross-checked
against publisher data; eligibility follows the 063 reconstructed rule. Guards: external
parent typed 8, trigger NPCs on map 0, hunt kinds spawned, pristine/applied EXCEPT states,
conditional saved-progress guard. Frozen evidence:
[`regional-chain-sliceF-20261215.json`](../../Gameforge/regional-chain-sliceF-20261215.json).
Verified on a scratch copy with 091/092 (apply + idempotent re-apply). Applied live
2026-12-15 via mssql-importer (Maps indexed 6,642 → 6,658 quests); not real-client
verified. Client text for the 7 quests lightly edited under issue #38 in the same change
(26 records, plus the 11241/3 grammar fix from slice E).

### 091 Regional boss spawn 27747

`091_regional_boss_spawn_27747.sql` (issue #18) creates spawn instance 27747 (kind 3583,
one slot) at the pinned quest-11368 hunt point — the exact id type-5 helper 11374
references. Approved substitute (081 conventions), same terms as 089. Frozen evidence:
[`regional-boss-spawn-27747-20261215.json`](../../Gameforge/regional-boss-spawn-27747-20261215.json).
Verified on a scratch copy with 090/092. Applied live 2026-12-15 via mssql-importer (spawn
points 18,420 → 18,421); not real-client verified.

### 093 Regional chain slice G

`093_regional_chain_slice_g.sql` (issue #18) restores chain
11304→11307→11311→11313→11315→11317→11322 (rooted at SQL 11300), exec missions
11257/11325/11354 (client parents 11255/11322/11352 exist in SQL; linked by migration 097
after initially being severed — see corrections below), and mini-chain 11228→11230
(11228's client parent 11214 is itself unrestored — it appears in the missing-ids recount
but has no SQL row; severed to 0 and disclosed), plus 22 helpers (34 chart rows):
type-7 completions, type-4 routing drops (trigger = parent nav monster kind 3561/3564/3567;
cond 13 only for ×1 objectives, prob 20 copied from 699/700 — post-092 policy), type-9 NPC
pickups at 26668, type-3 give-items (bait 9898, item 15075) and type-16 delete-items
(trigger 9 on-completion pattern per 7104/4910 after the 096 correction).
Headers/terms/rewards are pinned-client values cross-checked against
publisher data (11228 client-only); eligibility follows the 063 rule. Quest 11329 was
initially excluded (its type-4 helpers have no per-helper navigation); review showed the
publisher objective links kinds 3568/3569/3570 — exactly three, all spawned — so 11329 is
restored by migration 098 below with that arbitrary-but-equivalent bijection disclosed.
Frozen evidence:
[`regional-chain-sliceG-20261215.json`](../../Gameforge/regional-chain-sliceG-20261215.json).
Verified on a scratch copy (apply + idempotent re-apply). Applied live 2026-12-15 via
mssql-importer (Maps indexed 6,658 → 6,692 quests); not real-client verified. Client text
for the 12 quests lightly edited under issue #38 in the same change (35 records incl. the
11366/2 leftover-sentence fix from slice F). Review corrections applied the same day:
migration 095 adds the missing kind-3567 spawn (11317's necklace source, missed by 081),
096 switches type-16 helpers 11644/11645 to trigger 9 (on parent completion; trigger 1
deleted the just-given parchment on accept), 097 links the severed parents above, and 098
restores quest 11329 with publisher-kind triggers.

### 092 Fix 11238 crystal gate

`092_fix_11238_crystal_gate.sql` (issue #18) removes routing helper 11238's
HaveNoItem condition (type 13, item 9940) copied from quests 699/700, whose parents need
only ×1: against parent 11236's ×10 objective it capped carried crystals at 1, making the
chain uncompletable (review-critical in PR #143; live multi-count type-4 precedents never
combine cond 13 with count > 1). Prob-20 (cond 12) is retained from the same precedents
(~50 kills expected). Guarded exact-row identity with pre/post states. Verified on a
scratch copy with 090/091. Applied live 2026-12-15 via mssql-importer.

### 094 Regional chain slice H

`094_regional_chain_slice_h.sql` (issue #18) restores the 15-mission chain
11261→11265→11267→11269→11271/11273→11279→11281/11283→11286→11288→11290→11292→11294→11298
(rooted at SQL 11259) plus 21 helpers (36 chart rows): type-7 completions, type-9 NPC
pickups for 11271's three items at NPCs 26662–26664 (11378 pattern), type-4 routing drops
for 11273/11283 (trigger 5 = parent-nav monster kinds 3546/3551; no HaveNoItem gate for
×10 objectives, prob 20 copied from 699/700) and empty type-0 shell 11296 (header-only,
mirroring live empty type-0 children). Headers/terms/rewards are pinned-client values
cross-checked against publisher data (level/EXP/gold agree for all 15; giver agrees for
14 — 11261's giver 26660 is publisher-only (no client type-19 point; publisher giver and
client turn-in agree), and 11292's giver conflicts: client nav npc_id 26666 vs
publisher/coords/dialogue 26673, resolved to 26673 by migration 099 below); eligibility
follows the 063 rule. Guards:
external parent typed 8, trigger NPCs on map 0, hunt kinds spawned, pristine/applied
EXCEPT states, conditional saved-progress guard. Frozen evidence:
[`regional-chain-sliceH-20261215.json`](../../Gameforge/regional-chain-sliceH-20261215.json).
Verified on a scratch copy with 095–098 (apply + idempotent re-apply). Applied live
2026-12-15 via mssql-importer (Maps indexed 6,692 → 6,728 quests, 6,733 after 098 in the
same run); not real-client verified. Client text for the 15 quests lightly edited under
issue #38 in the same change (48 records `draft-mt` → `draft-hand`).

### 099 Fix 11292 giver

`099_fix_11292_giver.sql` (issue #18) repoints quest 11292's trigger from NPC 26666 to
26673: the publisher giver_id, the navigation point's own coordinates (exactly 26673's
position; 26666/Fannibal stands elsewhere as 11298's turn-in) and the accept-dialogue
speaker (the Wounded expedition member = 26673) all agree against the client nav npc_id
field alone (review-critical in PR #145). Guarded exact identity (quest type/trigger,
NPC 26673 on map 0, current trigger in (26666, 26673)); idempotent. Verified on a scratch
copy (apply + re-apply). Applied live 2026-12-15 via mssql-importer; Maps restarted clean.
Evidence amendment: `regional-chain-sliceH-20261215.json` (`corrections_099`).

### 100 RT_SOUL reward restore

`100_rt_soul_rewards_restore.sql` (issue #22, RT_SOUL half) inserts the missing type-9
(RT_SOUL) reward rows for 1,236 quests whose pinned client record carries exactly one
such row (amount > 0) and whose SQL reward list has none — copied verbatim (dwID
6514–7749, chunked under SQL Server's 1000-row VALUES limit). Verified client-wide before
generating: wherever both sides carry a type-9 row the amounts always agree (0 conflicts),
so the client is an exact mirror for this type; 677 quests whose only client amount is 0
are skipped (no effect). Type-1/2/6/7/10 reward differences on other quests are a separate
normalization backlog and are untouched. TT_WARREGION mail templates remain blocked (24
quests carry trigger 13 in the chart, but no producer event is documented and .NET has no
war-region mail dispatch). Frozen evidence:
[`rt-soul-restore-20261215.json`](../../Gameforge/rt-soul-restore-20261215.json). Verified
on a scratch copy (apply + idempotent re-apply; type-9 rows 130 → 1,366). Applied live
2026-12-15 via mssql-importer; Maps restarted clean.

### 101 Regional last mission

`101_regional_last_mission.sql` (issue #18) restores quest 11174 — the last entry on the
regional missing list — plus its type-7 completion helper (11175) and type-4 routing-drop
helper (11206, trigger 5 = nav kind 3529; prob-20 precedent, no HaveNoItem gate for the
×20 objective). Header/terms/rewards are pinned-client values cross-checked against
publisher data; eligibility follows the 063 rule. With this, all 126 regional missions
from the October remaining report have SQL rows. Frozen evidence:
[`regional-last-mission-20261215.json`](../../Gameforge/regional-last-mission-20261215.json).
Verified on a scratch copy (apply + idempotent re-apply). Applied live 2026-12-15 via
mssql-importer (Maps indexed 6,733 → 6,736 quests); not real-client verified. Client text
lightly edited under issue #38 in the same change (3 records).

