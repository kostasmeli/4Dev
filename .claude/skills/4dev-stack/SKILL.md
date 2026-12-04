---
name: 4dev-stack
description: Run, rebuild, check and troubleshoot the local 4Dev / 4Story stack (Docker Compose servers mssql, loginsvr, worldsvr, mapsvr, patchsvr, controlsvr, mailpit, plus the TClient.exe game client). Use this whenever someone wants to start or stop the servers, rebuild after a code change, build or launch the game client, check whether everything is up, read server logs, or reports that login fails, the client crashes or closes, servers won't start, Docker errors, or "it doesn't work", even if they don't name Docker or a specific service.
---

# Running and troubleshooting the 4Dev stack

Everything server-side runs in Docker Compose (project `araz`, containers `araz-<service>`, all
ports bound to `127.0.0.1`). The game client is a native Windows build in `Game\`. Commands run
from the repo root in PowerShell. Architecture details: `docs/architecture/overview.md`.

## Healthy state, and how to check it

```powershell
docker compose ps
```

Healthy means: `mssql-importer` **Exited (0)** (it runs once and stops; that is normal), and
`mssql`, `mailpit`, `loginsvr`, `worldsvr`, `mapsvr`, `patchsvr`, `controlsvr` **Up**, with `mssql`
and `mailpit` also `(healthy)`. Confirm with the logs, which say what a status column can't:

| Service | Healthy log line |
|---|---|
| loginsvr | `Login server listening on port 4816.` |
| worldsvr | `World server listening on port 3816.` |
| mapsvr | `Map server listening for clients on port 5816` |
| controlsvr | `Registered with game server TWORLD_GSP` and `TMAP_GSP` |
| mssql-importer | `Import + migrations complete.` |

Servers load game data at boot, so login can fail for 1–2 minutes after a start even when all is well.

## Everyday commands

| Task | Command |
|---|---|
| Start | `docker compose up -d` |
| Stop (keeps data) | `docker compose down` |
| Rebuild after server code changes | `docker compose up -d --build` (or `--build mapsvr` for one) |
| Logs | `docker compose logs -f mapsvr` |
| Re-run migrations | `docker compose run --rm mssql-importer` |
| Build client | `.\Client\build.ps1 -Deploy` (copies `TClient.exe` into `Game\`) |
| Play | `cd Game; .\TClient.exe 127.0.0.1 4816` (needs admin rights) |
| Test login | `test` / `test123` |

`docker compose down -v` deletes the database and all characters. Don't run it, and don't suggest
it, unless the person explicitly wants a full reset; say what it destroys first.

## Diagnose in this order

1. **Is Docker up?** `docker info`. `failed to connect to the docker API` or a mid-command
   `unexpected EOF` means Docker Desktop is stopped or crashed: ask the person to restart it and
   wait for "Engine running". You can't fix that from the shell.
2. **Did the importer succeed?** If any server is missing, `docker compose logs mssql-importer`.
   A failed migration blocks every server; fix the SQL and rerun the importer.
3. **Which service is unhappy?** Read that service's logs; look for `ERR`, `FTL`, exceptions.
4. **Client side**:

| Symptom | Cause | Fix |
|---|---|---|
| Crash at startup | Git LFS placeholders | `git lfs pull`; `Game\Data\Mesh\Character.TMH` must be ~146 MB |
| Opens then closes | No address | `TClient.exe 127.0.0.1 4816` |
| Login OK, entering the world hangs | Check the logs before changing anything. loginsvr logs `Start: ... @ <ip>:5816`; mapsvr logs `Char <id> live on map ...` once entry completed | If mapsvr logged `live`, the servers are fine and the hang is in the client: retry with `$env:TCLIENT_RENDERER='D3D11'` for one run, then a clean client rebuild; don't restart or reset servers. Only if there is no `live` line or Login hands out a wrong address: rerun `scripts\configure-local-server.ps1`, `docker compose run --rm mssql-importer`, `docker compose restart loginsvr patchsvr` |
| `cmake` not recognized during `build.ps1` | VS "C++ CMake tools for Windows" missing | add component `Microsoft.VisualStudio.Component.VC.CMake.Project` with the VS Installer (needs admin) |

The client rewrites `Game\config.ini` (window size and similar) when it exits, so that tracked file shows as modified after playing; don't commit it.

Expected noise you can ignore: controlsvr warns `Server NNNNN requires configured PeerTls;
connection denied` for extra servers in the old backup topology; it still registers with World and
Map. The client build prints hundreds of C4996/C4267 warnings; only errors matter.

## Setup facts that trip people up

- First-time setup needs `.\scripts\configure-local-server.ps1 -BackupDirectory <folder with
  TGLOBAL_RAGEZONE.bak and TGAME_RAGEZONE.bak>` before `docker compose up`. It writes `.env` (SQL
  password) and `.runtime\` (certs, config); both are secret, git-ignored, and need private backups.
- On this Windows machine the shell may not see newly installed tools (gh, cargo) until PATH is
  reloaded; in PowerShell: `$env:Path = [Environment]::GetEnvironmentVariable('Path','Machine') + ';' + [Environment]::GetEnvironmentVariable('Path','User')`.
- Admin installs (VS components) need elevation: `Start-Process <exe> -ArgumentList ... -Verb RunAs -Wait -PassThru`
  and check the exit code is 0.

When you learn a new failure mode, add it to `docs/setup/troubleshooting.md` (rule in `AGENTS.md`).
