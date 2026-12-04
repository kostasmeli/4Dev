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
| Login works, world entry hangs | Client topology addresses wrong | Re-run `scripts/configure-local-server.ps1`, then `docker compose run --rm mssql-importer` and `docker compose restart loginsvr patchsvr` |
| GM rights not applied | Map caches `TOPERATORTABLE` at startup | `docker compose restart mapsvr` |
| Client build: `cmake` is not recognized | VS "C++ CMake tools for Windows" missing | See [Getting started](getting-started.md#prerequisites) |
| VS installer run from a script appears to do nothing | Installer needs elevation; window was closed | Run it elevated: `Start-Process ... -Verb RunAs -Wait` and check exit code 0 |
| Control log: `Server NNNNN requires configured PeerTls; connection denied` | Extra servers in the backup's topology tables | Expected locally; Control still registers with World and Map |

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
