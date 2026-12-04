# Getting started

4Dev is a self-hosted reconstruction of the MMO 4Story: a modernized C++ game client plus servers
rewritten in .NET, all running locally in Docker. The content target is the Gameforge CZ 5.0+
release; progress is tracked in `Gameforge/baseline-readiness.json`.

The step-by-step first install is in [Installation](installation.md). This page records the state of
the local install and the commands used every day.

## This install

| Item | Value |
|---|---|
| Repo | `C:\Developer\4story`, branch `pr-6` (upstream PR #6) |
| Remotes | `origin` = `Pi-Bouf/4Dev`, `fork` = your fork |
| DB backups | `DB_RAGEZONE\` (`TGLOBAL_RAGEZONE.bak`, `TGAME_RAGEZONE.bak`), excluded via `.git/info/exclude` |
| Secrets | `.env` (SQL `sa` password), `.runtime\` (TLS certs, per-service config) |
| Client | `Game\TClient.exe`, MSVC x86 Release build |
| Game login | `test` / `test123` (the only seeded account) |
| Mailpit | http://127.0.0.1:8025 |

## Prerequisites

- Docker Desktop (running).
- PowerShell 7.4+.
- Git and Git LFS.
- Visual Studio 2022 Build Tools with: Desktop development with C++, ATL/MFC, Windows SDK
  10.0.22621, and **C++ CMake tools for Windows**. `scripts/install-build-deps.ps1` installs all but
  the last one; add it with:

  ```powershell
  & "C:\Program Files (x86)\Microsoft Visual Studio\Installer\setup.exe" modify --installPath "C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools" --add Microsoft.VisualStudio.Component.VC.CMake.Project --passive
  ```

  Ignore the "retarget every project to v143 / build the .sln files" steps that script prints at
  the end: they describe the old build. Servers now run in Docker and the client builds with
  `Client\build.ps1`.
- .NET 10 SDK, only for building and testing servers outside Docker.

## First-time setup

```powershell
.\scripts\configure-local-server.ps1 -BackupDirectory 'C:\Developer\4story\DB_RAGEZONE'
docker compose up -d --build
docker compose ps          # mssql-importer "Exited (0)", everything else "Up"
.\Client\build.ps1 -Deploy
cd Game; .\TClient.exe 127.0.0.1 4816
```

## Daily commands

| Task | Command (from the repo root) |
|---|---|
| Start servers | `docker compose up -d` |
| Stop servers (keeps data) | `docker compose down` |
| Status | `docker compose ps` |
| Logs of one service | `docker compose logs -f mapsvr` |
| Rebuild servers after code changes | `docker compose up -d --build` |
| Rebuild and deploy client | `.\Client\build.ps1 -Deploy` |
| Play | `cd Game; .\TClient.exe 127.0.0.1 4816` |

Never run `docker compose down -v` unless you mean to delete every character, item and mail.
