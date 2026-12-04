# WEB item browser

`WEB/` is a local website for searching every 4Story item and comparing the database with the game
client's files. It is a developer tool that reads data; it is not an admin panel and cannot manage
players, accounts or servers. Full details are in `WEB/README.md`.

Stack: Vite 8, React 19, Tailwind 4, TypeScript, Prisma 7 over SQL Server.

## What it shows

| Tab | Contents |
|---|---|
| Items | Search by name or ID, type filter, detail view with stats, flags and description. 7,541 of 8,150 items get their real icon (Dec 2026) |
| Icon Atlas | Every icon extracted from the client, searchable by ID |
| DB vs Game | Diff of SQL `TITEMCHART` against `Game/Tcd/TItem.tcd`: items only in one side, and fields that disagree (price excluded) |
| Mounts & Pets | Mounts, pets and companions, plus the same diff for those item types |

## How it works

1. `script/extract.ts` reads `TITEMCHART` through Prisma and the client files in `../Game/`
   (`TItem.tcd`, `TClientCmd.tif`, image archives).
2. It writes `public/items.json`, `atlas.json`, `meta.json`, `diff.json`, `mounts.json`,
   `missing.json`, `missing-mountpet-items.sql` and `public/icons/<id>.png`. All of them are
   git-ignored, so run the extract after cloning; the migration of record for missing mount/pet
   items is the tracked `Database/migrations/006_titemchart_missing_mountpet_items.sql`.
   `TClientCmd.tif` may be v1 or the deduplicated v2 format; the extractor reads both.
3. The React app only reads those static files; it does not query the database at runtime.

## Run

Needs the `mssql` container running. The SA password is read from the repo-root `.env`; keep it on
one line in single quotes (`SA_PASSWORD='...'`), because the extractor only strips one pair of quotes.

```powershell
cd WEB
pnpm install
pnpm run db:generate   # generate the Prisma client
pnpm run extract       # DB + game files -> public/
pnpm run dev           # http://localhost:5173
```

Use pnpm only: the project ships `pnpm-lock.yaml` and no npm lockfile. All scripts above, plus
`pnpm run typecheck` and `pnpm run build`, were verified with pnpm in Dec 2026.

## Writing data

`pnpm run gen:missing` (database required) writes an idempotent migration that adds mount/pet items
present in the client but missing from `TITEMCHART`. It clones a same-type row and overwrites the
fields the client provides, because `TITEMCHART` has 52 NOT NULL columns. Apply it with the normal
migration runner and restart the game servers.
