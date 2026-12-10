# Development workflow

Server code changes in `Servers/*.Net`, is tested with `dotnet test`, and ships by rebuilding its
container; data changes ship as a new numbered migration.

## Repository layout

| Folder | Contents |
|---|---|
| `Servers/` | .NET servers (`*.Net`), `FourDev.Mail`, and the original C++ servers kept as reference |
| `Client/` | C++ game client (CMake) |
| `Lib/Own/`, `Lib/3rdParty/` | Engine, UI, chart and network libraries; bundled SDL3, bgfx, zlib |
| `Game/` | Runtime client: executable, assets, `config.ini` |
| `Database/` | Restore script, migration runner, `migrations/` |
| `Tools/` | Happy admin console (Rust), .NET launcher, Gameforge import/probe tools, UI editor, string export |
| `Legacy/` | Reference-only C++ tools (old launcher, Happy, TCMLParser, TLogSvr, TachyonControl), not built |
| `Gameforge/` | Evidence and reports comparing against the official Gameforge client; `baseline-readiness.json` tracks progress |
| `WEB/` | Item browser, see [WEB item browser](../tools/web-item-browser.md) |
| `scripts/` | Local setup: `configure-local-server.ps1`, `install-build-deps.ps1` |
| `docs/` | This documentation |

## Build and test the servers

Each server has its own solution; `Servers/Servers.Net.slnx` holds them all. Needs the .NET 10 SDK.

```powershell
dotnet build Servers\Servers.Net.slnx -c Release
dotnet test  Servers\TMapSvr.Net\TMapSvr.slnx
docker compose up -d --build mapsvr   # ship one server
```

The Map tests alone number about 1,800; some Control process tests are known to fail on Linux.

## Deploy

Deploy only merged, committed code, so every running build maps to one commit:

1. `git switch main`, `git pull --ff-only fork main`, and check that `git status --porcelain` prints
   nothing. Never build containers from a feature branch or a dirty tree.
2. Wait until `araz-mssql` reports `healthy`, then back up `TGame_gsp` (and `TGlobal_gsp` if the
   migration touches it) to the mssql data directory, named `<db>_pre<NNN>_<yyyymmdd>.bak`.
3. Apply migrations only if the backup succeeded: chain it, `backup && docker compose run --rm
   mssql-importer`. A backup taken while the database is still starting fails (`msg 3013`).
4. Rebuild only the affected services: `docker compose up -d --build mapsvr`.
5. Check the logs and the migration row in `TGlobal_gsp.dbo._SchemaMigrations`, then add a record
   to `Gameforge/deployments/` with the source commit hash (`source_base_commit`),
   `deployed_from_dirty_worktree: false`, the backup name and the post-checks. The commit hash
   identifies the build; no extra tag is needed.

## Project rules (from AGENTS.md)

- The goal is the official Gameforge 5.0.1 game first. No custom balance, boosted starts or new
  content while the baseline is incomplete.
- Before changing a .NET handler, read its `git log` and `git blame`: many differences from the C++
  code are deliberate bug fixes.
- Material gameplay fixes need regression tests. Passing tests do not prove parity; real-client
  playthroughs are a separate check.
- Do not invent missing spawn positions, probabilities, formulas or quest rules.

## Git setup

| Remote | Points to | Use |
|---|---|---|
| `origin` | `Pi-Bouf/4Dev` | Upstream; read-only for you |
| `fork` | your fork of 4Dev | Your copy; push here |

- `pr-6` holds upstream PR #6 (24 commits on top of `main`) and tracks `fork/pr-6`.
- Pull new PR commits: `git pull origin pull/6/head` while on `pr-6`.
- Pull upstream `main`: `git fetch origin`, then merge `origin/main`.
- Merge PR #6 into your fork only: `git checkout main`, `git merge --ff-only pr-6`,
  `git push fork main`. When using a GitHub PR instead, set the base to your fork, not upstream.
- Never commit `.env`, `.runtime/` or `DB_RAGEZONE/`. The first two are in `.gitignore`; the last
  is in `.git/info/exclude`, which is local to this clone.
