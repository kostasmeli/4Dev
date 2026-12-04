# 4Dev developer documentation

Everything needed to run, change and administer 4Dev locally. Start with
[Getting started](setup/getting-started.md).

| Category | Document | What it covers |
|---|---|---|
| Setup | [Installation](setup/installation.md) | Step-by-step first install (moved from the repo root) |
| Setup | [Getting started](setup/getting-started.md) | What 4Dev is, local setup, daily commands |
| Setup | [Troubleshooting](setup/troubleshooting.md) | Common failures, secrets to back up, safety rules |
| Architecture | [Overview](architecture/overview.md) | How client, servers and database connect |
| Architecture | [Services](architecture/services.md) | Each Docker service: role, code, port, config, logs |
| Architecture | [Database](architecture/database.md) | Databases, key tables, migrations, backups |
| Development | [Workflow](development/workflow.md) | Repo layout, building and testing servers, project rules, git |
| Development | [Game client](development/client.md) | Building, running and configuring `TClient.exe` |
| Admin | [GM and operators](admin/gm-and-operators.md) | Happy console, operator levels, in-game GMs, player accounts |
| Tools | [WEB item browser](tools/web-item-browser.md) | The item catalogue site in `WEB/` |

Agent and project rules are in the root `AGENTS.md`. Other upstream
reference docs stay where they are: `README.md`, each server's `Servers/*.Net/README.md` and
`PORT_STATUS.md`, and `Database/migrations/README.md`.

## Open questions

- The exact in-game GM chat command words (stored in `Game/Tcd/TString.tcd`) are not yet confirmed.
- The Happy console and the SQL examples in [GM and operators](admin/gm-and-operators.md) have not
  been run end to end on this install.
- The WEB item browser has not been run on this install.
