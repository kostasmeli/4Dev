# Troubleshooting and operations

Most problems come from Docker not running, a failed migration, or missing LFS files. Check
`docker compose ps` and the logs first.

## Healthy state

`docker compose ps` shows `mssql-importer` as **Exited (0)** and every other service as **Up**;
`mssql` and `mailpit` also show `(healthy)`. Healthy logs contain "Login server listening on port
4816", "World server listening on port 3816" and "Map server listening for clients on port 5816".

## Common problems

| Symptom | Cause | Fix |
|---|---|---|
| `failed to connect to the docker API` | Docker Desktop not running or crashed | Start Docker Desktop, wait for "Engine running", then `docker compose up -d` |
| `docker compose up --build` fails with `unexpected EOF` | Docker Desktop crashed during an image pull | Restart Docker and rerun; finished layers are kept |
| Servers never start | A migration failed, so the importer did not exit 0 | `docker compose logs mssql-importer`, fix the SQL, `docker compose up -d` |
| Client crashes at startup | LFS files are placeholders | `git lfs pull`; `Game\Data\Mesh\Character.TMH` must be about 146 MB |
| Client opens and closes | No address given | `TClient.exe 127.0.0.1 4816` |
| Login fails right after start | Servers still loading game data | Wait 1–2 minutes; `docker compose logs loginsvr` |
| Login works, world entry hangs | Check the logs first: if `mapsvr` logs `Char <id> live on map ...` the servers finished entry and the problem is in the client | Client side: retry with another renderer for one run (`$env:TCLIENT_RENDERER='D3D11'`), then a clean client rebuild. Server side (no `live` line, or Login hands out a wrong `@ <ip>:5816`): re-run `scripts/configure-local-server.ps1`, then `docker compose run --rm mssql-importer` and `docker compose restart loginsvr patchsvr` |
| A friend on another machine can't connect | All ports are bound to `127.0.0.1`, and the topology (`TIPADDR`) hands out `127.0.0.1` | Change the port bindings in `docker-compose.yml`, the topology addresses and the firewall; not yet done or tested on this install |
| 2FA codes never reach a real inbox | Login sends to the local Mailpit | Read codes at http://127.0.0.1:8025, or configure `Login:TwoFactor:Smtp` (see `Servers/TLoginSvr.Net/README.md`) |
| `Renderer=D3D9` (or any `Renderer=`) in `Game\config.ini` has no effect | The D3D9 renderer was removed (issue #26); bgfx is the only renderer and the key is ignored | Pick the bgfx backend with `BGFXRenderer` under `[Settings]` (`Auto`, `D3D11`, `D3D12`, `Vulkan` or `OpenGL`; any other value, such as `D3D9`, means `Auto`), or set `$env:TCLIENT_RENDERER='D3D11'` for one run |
| GM rights not applied | Map and World cache `TOPERATORTABLE` at startup | `docker compose restart mapsvr worldsvr` |
| Client build: `cmake` is not recognized | VS "C++ CMake tools for Windows" missing | See [Getting started](getting-started.md#prerequisites) |
| VS installer run from a script appears to do nothing | Installer needs elevation; window was closed | Run it elevated: `Start-Process ... -Verb RunAs -Wait` and check exit code 0 |
| Control log: `Server NNNNN requires configured PeerTls; connection denied` | Extra servers in the backup's topology tables | Expected locally; Control still registers with World and Map |

## Audit log

Map and Control write operator audit events to the normal Serilog console output under the logger category
`Audit` (`docker compose logs mapsvr | grep Audit`). One Information event is written after a successful action,
never for a refused one, with named properties (character id and name, item as `templateIdxcount#uid`, money in
copper, map, partner or target). The event ids are in `AuditEvents.cs` of each project.

| Server | Events |
|---|---|
| Map | `DealCompleted` (9001), `AuctionRegistered` / `AuctionBid` / `AuctionBought` / `AuctionSettled` (9010-9013), `StoreBought` / `StoreSold` / `StoreTraded` (9020-9022, the last is a player-store purchase), `QuestItemTaken` (9023, a routing-quest pickup from an NPC), `ItemDestroyed` (9030, an item dropped out of the bags), `ItemPickedUp` (9031, corpse loot), `MailSent` / `MailTaken` (9040-9041) |
| Control | `Announcement`, `Kick` (a kick requested and relayed), `Move`, `Ban`, `ChatBan` (9101-9105), each with the operator's id |

Auction and mail events may repeat after a restart replays an unfinished operation: they carry an `Operation` id,
so dedupe by it. Deal, player-store, auction and mail events are written once the exchange is durable. Shop buy and
sell, item destroy and corpse pickup follow the immediate client answer and are not durable: a crash before the
next character save can roll the action back although its event was written. A mail take whose record was saved
but whose later step failed is applied by the next replay without a `MailTaken` line.

Mute or change them with the existing Serilog configuration, per server, in `appsettings.json` or as an
environment variable in `docker-compose.yml`:

```json
"Serilog": { "MinimumLevel": { "Override": { "Audit": "Warning" } } }
```

`Serilog__MinimumLevel__Override__Audit=Warning` is the same setting as an environment variable.

## Crash dumps

Every .NET server (login, world, map, patch, control) writes a dump when the runtime crashes on an unhandled
exception. `docker-compose.yml` sets `DOTNET_DbgEnableMiniDump=1`, `DOTNET_DbgMiniDumpType=2` (Heap: all memory
except mapped images; `4` Full is much larger) and `DOTNET_DbgMiniDumpName=/dumps/<service>-%p-%t.dmp` (pid,
Unix time), see [Collect dumps on crash](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/collect-dumps-crash).
The containers run as root and `/dumps` is the bind mount `.runtime/dumps/`, so the files land on the host in
`.runtime/dumps/` (git-ignored). A service started before this setting needs `docker compose up -d <service>`
to recreate it.

- Analyse: `dotnet tool install -g dotnet-dump`, then `dotnet-dump analyze .runtime/dumps/mapsvr-<pid>-<time>.dmp`
  and `clrstack`, `pe` (print exception), `dumpheap -stat`.
- Size: a Map heap dump is as large as the process memory (can be gigabytes) and holds player data and the SQL
  password from the environment. Do not share or commit it.
- Cleanup: delete old files in `.runtime/dumps/`; nothing prunes them.
- Dumps are written for a runtime crash only, not for a handled exception or a `docker stop`.

## Secrets and backups

None of these are in git; back them up privately:

- `.env`: the SQL `sa` password. Losing it locks you out of the existing database volume.
- `.runtime/`: TLS identities, per-service config and the project's own data snapshots.
- `DB_RAGEZONE/`: the two baseline `.bak` files needed for a fresh install.

## Safety

- `docker compose down` is safe; `docker compose down -v` deletes all game data and Mailpit messages.
- All ports listen on `127.0.0.1` only. Do not expose 3615 (Control) or 11433 (SQL) to a network:
  the Control manager link is unencrypted and operator passwords are stored in plain text.
- Rebuilding a server image does not touch the database.
