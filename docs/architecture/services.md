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
| `mapsvr` | The game world, channel 1: movement, combat, NPCs, quests, items, and the once-per-world jobs | `Servers/TMapSvr.Net` | 5816 (5817 is the Control port) | `Map:*`, `.runtime/config/map/` |
| `mapsvr2`, `mapsvr3` | The same server for channels 2 and 3 | `Servers/TMapSvr.Net` | 5819, 5820 | `Map:*` (same file; `Map__ServerId` 2/3) |
| `patchsvr` | Version check and patch list for the launcher | `Servers/TPatchSvr.Net` | 3716 | `Patch:*` |
| `controlsvr` | Operations hub: monitors World/Map, relays GM commands, scheduled events | `Servers/TControlSvr.Net` | 3615 | `Control:*`, `.runtime/config/control/` |
| `mailpit` | Local SMTP sink for 2FA codes (TLS) | image `axllent/mailpit` | 8025 (web UI) | `.runtime/certs/mailpit/` |

Start order is enforced by `depends_on`: `mssql` healthy → `mssql-importer` exits 0 → the servers.
World must start before Map, because only World consumes mail notifications.

## Channels

Each channel is its own map server (issue #16): `TSVRCHART` (database `TGame_gsp`) says which server owns which map unit in which channel, `TSERVER`/`TIPADDR` (`TGlobal_gsp`) where it listens
(5816, 5819, 5820, the ports the compose file publishes). A server learns its channels from that table by its `Map__ServerId`; there is no channel setting. The login offers the `TCHANNEL`
rows with a status other than 0 (channel 50, the Battle Royale, is off until phase 3 gives it a server) and routes the client to the server that owns the character's position in that channel.

- **Channel change in game:** the client asks, the old map starts a world teleport to the same map and position in the new channel, the world asks the owner of that cell, the old map
  relays the new server's address (`CS_ADDCONNECT_ACK`), the client connects to it, and the old server saves the character and releases it before the new one reads it from SQL
  (save and reload, never an in-memory copy). A save queued on one server fences the character against loading on another (migration 077).
- **Only channel 1 runs the shared systems:** castle, fort, mission and sky garden wars, the auction house, the arenas and the tournament matches, as in the original (`FindTMap(DEFAULT_CHANNEL)`).
  The world sends once-per-world mail to that server. Players on channels 2 and 3 get the war news but cannot use these.
- **Adding or removing a channel server** is a `TSVRCHART`/`TCHANNELCHART`/`TSERVER`/`TCHANNEL` change plus a compose service; see `Database/migrations/078_channel_servers.sql`.
- Each map server has its own TLS identity (`.runtime/certs/mapsvr`, `mapsvr2`, `mapsvr3`), and the World pins each certificate to exactly one server id (1025-1027); one certificate cannot serve two ids. `scripts/configure-local-server.ps1` creates them; re-run it once after pulling this change so the World accepts `mapsvr2` and `mapsvr3`.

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
