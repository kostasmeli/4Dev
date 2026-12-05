# Migration 062 verification (2026-12-05)

Method: `BACKUP` of live `TGame_gsp` (COPY_ONLY), `RESTORE` as scratch DB `TGame_gsp_l10n_test`, migration run
with only its `USE` line rewritten, then the scratch DB and backup were dropped. Live DB untouched.

- Run 1: "changed 7063 display values" (6,891 item names, 161 NPC cells in 152 rows, 9 monster cells in 7 rows, 2 welcome-mail cells).
- Run 2: "changed 0 display values".
- Row diffs live vs scratch (VARBINARY compare): 6,891 TITEMCHART, 152 TNPCCHART, 7 TMONSTERCHART rows.
- Checksum: [`062-checksum.sql`](062-checksum.sql) emits `COUNT(*)` and `CHECKSUM_AGG(CHECKSUM(cols))` for all 225 tables,
  excluding only the translated columns (TITEMCHART.szNAME, TNPCCHART.szName/NC_szName2, TMONSTERCHART.szName/szName2,
  TWelcomeMailSettings.Title/Message). Result: identical for 224 tables; `wolverine_nodes` differs because the live mail
  service updates its heartbeat row (runtime state, unrelated).
- Leftover Czech/German letters (binary collation scan): only 'Sautéed Crabmeat' (item 9641), Géronimo (item 10015,
  NPCs 20050/20456) and Delnié (NPCs 22705/22706), which are English-era proper names kept on purpose.
- Evidence level: SQL only; no server restart or client check. English text is Araz-era or draft, not publisher-verified.
