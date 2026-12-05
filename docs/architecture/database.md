# Database

Two SQL Server databases hold everything: `TGlobal_gsp` (accounts, operators, server topology; 71
tables) and `TGame_gsp` (characters, items, guilds, quests and the game's data charts; 223 tables,
89 of them `*CHART` tables). Both start from the RageZone backups and change only through
migrations. The servers call the original stored procedures (for example `TLogin`, `TCreateChar`,
`TOPLogin`) rather than writing their own SQL.

The RageZone backups contain private-server changes: do not treat their values as official
Gameforge data.

## Key tables

| Database | Table | Holds |
|---|---|---|
| `TGlobal_gsp` | `TACCOUNT_PW`, `TACCOUNT` | Game accounts; passwords are uppercase SHA-1 hex |
| `TGlobal_gsp` | `TLOGIN2FA` | Email 2FA enrolment (migration 025) |
| `TGlobal_gsp` | `TMANAGER`, `TMANAGERLOG`, `TIPAUTHORITY` | Admin-tool operators (plain-text passwords), their actions, IP allowlist |
| `TGlobal_gsp` | `TMACHINE`, `TGROUP`, `TSERVER`, `TIPADDR`, `TSVRTYPE` | Server topology and addresses handed to the client |
| `TGlobal_gsp` | `_SchemaMigrations` | Which migration files have run |
| `TGame_gsp` | `TCHARTABLE` (`dwCharID`, `dwUserID`, `szNAME`, …) | Characters |
| `TGame_gsp` | `TITEMTABLE`, `TSKILLTABLE`, `TQUESTTABLE` | Characters' items, skills, quest progress |
| `TGame_gsp` | `TGUILDTABLE`, `TPOSTTABLE` | Guilds and in-game mail |
| `TGame_gsp` | `TOPERATORTABLE` (`dwOperatorID`) | Character IDs with in-game GM rights |
| `TGame_gsp` | `T*CHART` (89 tables) | Static game data: items, monsters, NPCs, quests, shops |

## Connecting

- From the host: `127.0.0.1,11433`, user `sa`, password from `.env`. Works with SSMS, Azure Data
  Studio or Rider's database tool (tick "Trust server certificate").
- From a shell, without putting the password in your history:

  ```powershell
  "SELECT szUserID FROM dbo.TACCOUNT_PW" | docker exec -i araz-mssql /bin/bash -c '/opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -C -d TGlobal_gsp -W'
  ```

  `sqlcmd` rejects `-W` together with `-y 0`, and `-h -1` together with `-y 0`.

## Migrations

- Files live in `Database/migrations/NNN_description.sql`; 001–061 are applied on this install.
- `mssql-importer` runs on every `docker compose up`: it restores the backups only if the databases
  are missing, applies each unapplied file once in name order, records it in `_SchemaMigrations`,
  then reapplies the local client topology.
- Rules (`Database/migrations/README.md`): start with `USE [TGame_gsp];` or `USE [TGlobal_gsp];`,
  make the file idempotent (`IF EXISTS` guards), use `GO` between batches, and reference the
  password as `'$(SA_PASSWORD)'`.
- A failing migration is not recorded and blocks every server from starting until fixed.
- Never edit an applied migration; add a new numbered file.
- Apply a new migration without restarting everything: `docker compose run --rm mssql-importer`,
  then restart the server that caches the data (usually `mapsvr`; charts load at startup).

## Display language (issue #33)

English is the display language for chart names; the Czech Gameforge install remains the gameplay and
content reference. Migration 028 had replaced 6,883 `TITEMCHART.szNAME` values with Czech client text
and 034/036/037 inserted Czech NPC/monster/item names; `062_english_display_names.sql` restores English
(text only, no IDs or stats). Pre-19feb56 English is RageZone/Araz-era text, accepted for display but not
publisher-verified. Names without an English source (and the German NPC/monster strings) are draft
translations listed row by row in `Gameforge/localization/drafts.json`. Personal proper names, `Géronimo`
(item 10015, NPCs 20050/20456) and `Delnié` (NPCs 22705/22706) are unchanged. The client's own text is
reverted separately (issue #33, part 2). The custom welcome mail (migration 048) is translated too, and
`Database/enable-welcome-mail.sql` now writes English text.

## Backups and resets

- Data lives in the Docker volume `araz_mssql-data`; it survives rebuilds and `docker compose down`.
- `docker compose down -v` deletes the volume; the next start restores the RageZone backups and
  replays all migrations.
- The project's own snapshots go under `.runtime/` (git-ignored).
