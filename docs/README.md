# 4Dev developer documentation

Everything needed to run, change and administer 4Dev locally. Start with
[Getting started](setup/getting-started.md).

| Category | Document | What it covers |
|---|---|---|
| Setup | [Installation](setup/installation.md) | Step-by-step first install (moved from the repo root) |
| Setup | [Getting started](setup/getting-started.md) | What 4Dev is, local setup, daily commands |
| Setup | [Troubleshooting](setup/troubleshooting.md) | Common failures, crash dumps, secrets to back up, safety rules |
| Architecture | [Overview](architecture/overview.md) | How client, servers and database connect |
| Architecture | [Services](architecture/services.md) | Each Docker service: role, code, port, config, logs |
| Architecture | [Database](architecture/database.md) | Databases, key tables, migrations, backups |
| Architecture | [Legacy RageZone package](architecture/legacy-ragezone.md) | The historical C++ servers, client, build and file formats |
| Architecture | [Legacy folder](../Legacy/README.md) | Reference-only C++ tools (old launcher, Happy, TCMLParser, TLogSvr, TachyonControl), not built |
| Development | [Workflow](development/workflow.md) | Repo layout, building and testing servers, deploying, project rules, git |
| Development | [Game client](development/client.md) | Building, running and configuring `TClient.exe` |
| Development | [Client language](development/client.md#client-language) | English client text, draft translations and the restore tools |
| Development | [GM item grant](development/gm-item-grant.md) | Happy "Grant item" editor: build an item and mail it to an online player, audited |
| Admin | [GM and operators](admin/gm-and-operators.md) | Happy console, operator levels, in-game GMs, player accounts |
| Tools | [WEB item browser](tools/web-item-browser.md) | The item catalogue site in `WEB/` |

Agent and project rules are in the root `AGENTS.md`. Other upstream
reference docs stay where they are: `README.md`, each server's `Servers/*.Net/README.md` and
`PORT_STATUS.md`, and `Database/migrations/README.md`.

## Open questions

- The in-game GM chat commands (`/tppos`, `/tp`, `/cmgift`, `/chatban`) are read from the client source but not yet tried in the game.
- The Happy console and the SQL examples in [GM and operators](admin/gm-and-operators.md) have not
  been run end to end on this install.
- The WEB item browser has not been run on this install.

## Known issues (PR #6 review, 2026-12-04)

Found in a read-only review of PR #6; none fixed yet. Local risk is low because every port binds to
`127.0.0.1`. Fix them before exposing the servers to other machines.

- **Map save queue**: if the SQL connection holding the save lease drops, Map neither reacquires it
  nor stops (`TMap.Data/CharacterSaveQueueStore.cs`, deliberate "no reacquisition" rule). Saves then
  fail until restart and progress since the drop is lost. After a SQL restart, run
  `docker compose restart mapsvr`.
- **Save queue head-of-line**: one entry that always fails blocks later saves on that map
  (`TMap.Server/Map/SaveQueue.cs`), retried every 5 s without limit.
- **Reward mail**: `FourDev.Mail` sends server mail synchronously and sets no retry policy, so a
  SQL outage or deadlock at that moment can lose a quest-reward mail.
- **2FA resume tokens**: in-memory "verified" grants last 24 h and survive re-enrolling or disabling
  2FA (`TLogin.Server/Security/LoginResumeTokens.cs`).
- **Control/Happy login**: no rate limit on operator logins, password sent unencrypted; Control
  listens on all interfaces inside the container.
- **Importer on a fresh clone**: needs `.runtime/configure-topology.sql`, so run
  `scripts/configure-local-server.ps1` before the first `docker compose up`.
- **Tests**: `PvpTests.LocalRecord_AppendsMemberRecord_SkipsEntryPointWhenOffline` failed once in a
  full run and passed 3/3 alone (likely flaky). Login's SQL-backed 2FA tests skip without a test DB.
