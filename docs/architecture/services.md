# Services

All servers are C#/.NET 10 ports of the original C++/ATL Windows services, protocol- and
database-compatible with the client. Docker Compose (project name `araz`) runs them; every container
is named `araz-<service>`, and every host port binds to `127.0.0.1` only.

| Service | Role | Code | Host port | Config section |
|---|---|---|---|---|
| `mssql` | SQL Server 2022 Developer, both databases | image `mssql/server:2022-latest` | 11433 | `.env` → `SA_PASSWORD` |
| `mssql-importer` | Restores the `.bak` files once, applies migrations, then exits 0 | `Database/run-migrations.sh` | none | `.runtime/configure-topology.sql` |
| `loginsvr` | Account login, character list/create/delete, email 2FA | `Servers/TLoginSvr.Net` | 4816 | `Login:*`, `.runtime/config/login/` |
| `worldsvr` | Cluster hub: parties, guilds, chat routing, wars, mail notifications | `Servers/TWorldSvr.Net` | internal 3816 | `World:*`, `.runtime/config/world/` |
| `mapsvr` | The game world: movement, combat, NPCs, quests, items | `Servers/TMapSvr.Net` | 5816 (5817 is the Control port) | `Map:*`, `.runtime/config/map/` |
| `patchsvr` | Version check and patch list for the launcher | `Servers/TPatchSvr.Net` | 3716 | `Patch:*` |
| `controlsvr` | Operations hub: monitors World/Map, relays GM commands, scheduled events | `Servers/TControlSvr.Net` | 3615 | `Control:*`, `.runtime/config/control/` |
| `mailpit` | Local SMTP sink for 2FA codes (TLS) | image `axllent/mailpit` | 8025 (web UI) | `.runtime/certs/mailpit/` |

Start order is enforced by `depends_on`: `mssql` healthy → `mssql-importer` exits 0 → the servers.
World must start before Map, because only World consumes mail notifications.

## Configuration

- Each server reads `appsettings.json`, then `appsettings.LocalDocker.json` (mounted from
  `.runtime/config/<service>/`), then environment variables such as `Map__Port`. Connection strings
  come from `docker-compose.yml` with the password from `.env`.
- `scripts/configure-local-server.ps1` generates `.env`, the TLS identities in `.runtime/certs/` and
  the per-service config. Re-running it keeps existing passwords and valid certificates.
- Each project folder has a `README.md`, and most have a `PORT_STATUS.md` mapping every C++ handler
  to its .NET port. Read those before changing a handler.

## Login and email 2FA

- 2FA is per account, stored in `TLOGIN2FA` (migration 025), enabled with
  `TLoginTwoFactorConfigure`. Unenrolled accounts log in normally.
- Locally, codes go to Mailpit (http://127.0.0.1:8025), which never delivers to real mailboxes.
- SMTP settings live under `Login:TwoFactor:Smtp` (`Host`, `Port`, `Encryption`, `From`,
  `UserName`, `Password`); pass the password via `Login__TwoFactor__Smtp__Password`.
- Returning from the map to character select uses a one-use token instead of a new code; tokens are
  lost when Login restarts.

## Control

- Accepts operator (Happy) connections on 3615 and authenticates them with `TOPLogin` against
  `TGlobal_gsp.dbo.TMANAGER`. See [GM and operators](../admin/gm-and-operators.md).
- Connects out to World and Map with mutual TLS (`PeerTls` settings). Missing TLS config disables
  that link instead of falling back to plaintext.
- Runs the scheduled-event engine (event start/end, lottery and gift times, cash-sale windows).

## Shared mail layer

`Servers/FourDev.Mail` is the in-game mail system shared by Map and World, built on WolverineFx with
SQL Server storage (schemas `fourdev_mail` and `fourdev_mail_transport`). It needs migrations
041–046.

All Map code on the game connection string (`GameDatabase` and the other `TMap.Data` stores) shares one
ADO.NET connection pool with Wolverine. SQL Server keeps a session's isolation level when a pooled connection
is reused, and Wolverine runs `READPAST` without a transaction (SQL error 650 under SERIALIZABLE, issue #5).
Rule: don't change the session isolation level on pooled connections; use table hints such as `HOLDLOCK`
instead (see `LoadQuestsAsync`).

## Logs

All servers log to stdout with Serilog: `docker compose logs -f <service>`.
