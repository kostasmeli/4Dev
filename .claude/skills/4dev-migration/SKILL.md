---
name: 4dev-migration
description: Write and apply a SQL Server migration for the 4Dev / 4Story repo (Database/migrations/NNN_*.sql) the way this project does it. Use this whenever a change touches TGame_gsp or TGlobal_gsp data or schema, including chart rows (items, monsters, NPCs, quests, shops, spawns), stored procedures, new tables or columns, account or operator seed data, or when someone says "add a migration", "fix this in the database", "change this monster/quest/item", or asks how to apply or roll out a SQL change, even if they never say the word migration.
---

# 4Dev database migrations

All database changes in 4Dev ship as numbered SQL files that the `mssql-importer` container applies
once, in name order, on every `docker compose up`. Hand-run SQL is lost on the next reset and
diverges from everyone else's database, so even a one-row fix becomes a migration.

## 1. Find the next number

```bash
ls Database/migrations/*.sql | tail -3
```

Chart values are not always what players see: Map scales monster EXP by level (for example
`wExp × 62 / 100` at level 11), so ask whether a number someone gives you is the chart value or the
in-game result before writing it.

Use the next zero-padded number with a short snake_case description, for example
`062_fix_moray_exp.sql`. Never reuse or edit an applied file: the importer records file names in
`TGlobal_gsp.dbo._SchemaMigrations` and silently skips anything already recorded, so an edit never
runs on databases that already applied it.

## 2. Write the file

Hard rules (from `Database/migrations/README.md` and `Database/run-migrations.sh`):

- **First statement selects the database**: `USE [TGame_gsp];` or `USE [TGlobal_gsp];`, then `GO`.
  The runner connects to `master`.
- **Idempotent and re-runnable.** A failed run is not recorded and is retried on the next start,
  and people hand-run files while debugging. Guard every change (`IF NOT EXISTS`, `IF COL_LENGTH(...)
  IS NULL`, `CREATE OR ALTER`), or check the exact "before" state and accept the "after" state.
- **`GO` between batches**, for example around `CREATE OR ALTER PROCEDURE`.
- **Never hardcode the SA password.** Use the sqlcmd variable `'$(SA_PASSWORD)'`.
- A failing migration makes the importer exit non-zero, and then **no game server starts**. Prefer
  failing loudly with a clear message over a half-applied change.

Data changes to game content follow the house pattern of recent files (see
`061_gor_marka_spawn.sql`): one transaction, an app lock so imports never overlap, a check that
character snapshots are drained, identity guards on the exact rows touched, and `THROW 51NNN` where
NNN is the migration number:

```sql
-- What changes and why; cite the evidence file under Gameforge/ if there is one.
USE [TGame_gsp];
GO
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @lock int;
EXEC @lock = sys.sp_getapplock @Resource = N'4Dev.QuestTemplateImport', @LockMode = 'Exclusive',
     @LockOwner = 'Transaction', @LockTimeout = 15000;
IF @lock < 0 THROW 51062, 'Import lock unavailable', 1;
IF EXISTS (SELECT 1 FROM dbo.TCharacterSaveQueue WITH (UPDLOCK, HOLDLOCK))
    THROW 51062, 'Pending character snapshots must drain', 1;

-- Guard: the row still has the identity/state we expect (or already has the new state).
IF NOT EXISTS (SELECT 1 FROM dbo.TMONSTERCHART WHERE wID = 243)
    THROW 51062, 'Monster 243 missing', 1;

UPDATE dbo.TMONSTERCHART SET ... WHERE wID = 243 AND <old values>;   -- no-op when already applied

COMMIT;
GO
```

Schema-only or seed changes (a new procedure, an index, a test account) can be simpler: a `USE`,
an existence guard and the statement, like `001_seed_test_account.sql`.

Project rules that apply to content (`AGENTS.md`): the target is official Gameforge 5.0.1 data.
Don't invent spawn positions, drop rates, formulas or quest rules; the inherited RageZone values are
not official. If the change is a reconstruction or a user-approved custom value, say so in the
file's header comment.

## 3. Apply it

```powershell
docker compose run --rm mssql-importer      # applies only unapplied files
docker compose logs mssql-importer          # check it reached "Import + migrations complete."
```

Then restart whatever caches that data. Charts, NPCs, operators and help messages are loaded at
startup, mostly by Map:

| Changed | Restart |
|---|---|
| `TGame_gsp` charts, spawns, NPCs, quests | `docker compose restart mapsvr` (and `worldsvr` for guild/war/mail data) |
| `TOPERATORTABLE` | `docker compose restart mapsvr worldsvr` (both cache it) |
| Login procedures, `TACCOUNT*`, 2FA | `docker compose restart loginsvr` |
| Topology tables (`TSERVER`, `TIPADDR`, ...) | `loginsvr patchsvr controlsvr` |

Check that it worked with a `SELECT` through `docker exec` (see the 4dev-admin skill for the
command shape), not by assuming.

## 4. Client data and docs

- If the change alters something the client also stores (item names, quest text, map data in
  `Game/Tcd/*.tcd`), the client file needs a matching change; the `WEB/` item browser's "DB vs
  Game" tab shows mismatches.
- Add a short entry to `Database/migrations/README.md` for non-trivial content migrations, and
  update `docs/` if the change teaches something new (rule in `AGENTS.md`).

## When it fails

`docker compose logs mssql-importer` names the file and the SQL error. Fix the file (it was not
recorded, so editing it is fine at this point), then run the importer again.
