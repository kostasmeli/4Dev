---
name: 4dev-server-change
description: Change, fix or extend a 4Dev / 4Story .NET game server (Servers/TLoginSvr.Net, TWorldSvr.Net, TMapSvr.Net, TControlSvr.Net, TPatchSvr.Net, FourDev.Mail) the way this project requires - investigate history first, keep wire compatibility with the client, add regression tests, run the right test suite, and ship only the affected container. Use this for any bug fix, packet handler change, gameplay rule, quest/combat/inventory/mail logic, or "the server does X wrong" report, even when the person only describes a symptom in the game.
---

# Changing a 4Dev .NET server

The servers are C#/.NET 10 ports of the original C++/ATL servers, byte-compatible with the existing
client and stored procedures. Many differences from the C++ code are deliberate fixes, so the
order below matters: understand first, change second, prove third.

## 1. Locate and understand

| Server | Folder | Solution |
|---|---|---|
| Login | `Servers/TLoginSvr.Net` | `TLoginSvr.slnx` |
| World | `Servers/TWorldSvr.Net` | `TWorldSvr.slnx` |
| Map | `Servers/TMapSvr.Net` | `TMapSvr.slnx` |
| Control | `Servers/TControlSvr.Net` | `TControlSvr.slnx` |
| Patch | `Servers/TPatchSvr.Net` | `TPatchSvr.slnx` |
| Shared mail | `Servers/FourDev.Mail` | in `Servers/Servers.Net.slnx` |

Each project is split into `*.Protocol` (wire codec, message IDs), `*.Data` (SQL access via stored
procedures), `*.Server` (handlers; Map's are `TMap.Server/Map/MapService.<Area>.cs`) and `*.Tests`.

Before editing, read:
- the folder's `README.md` and `PORT_STATUS.md` (handler-by-handler map to the C++ source and known
  gaps);
- `git log --oneline -- <file>` and `git blame` on the lines you'll touch, plus the commit diff that
  introduced them. `AGENTS.md` requires this: an earlier C# change may be an intentional fix of the
  inherited C++, and "different from C++" is not by itself a bug;
- the existing tests for that handler (`grep -rn "<HandlerName>" Servers/<Svr>/*.Tests`);
- the original C++ handler under `Servers/T<Name>Svr/` when wire behavior is in question, and the
  packet layout in `Lib/Own/TProtocol/`.

Check every entry point if you move a shared rule (several handlers often reach the same logic).

## 2. Change

- Keep packet layouts and sequences the client accepts. The client is the fixed point; changing a
  packet also means changing and rebuilding `Client/`.
- Fix reproducible defects; don't add custom balance, rates, rewards or content (the project goal
  is official Gameforge 5.0.1 parity, see `AGENTS.md`). If a change is a reconstruction choice, say so.
- Data shape changes go in a migration (4dev-migration skill), not in code defaults.

## 3. Prove it

Add a regression test that fails before the fix and passes after; material gameplay fixes require
one. Then run the suite for that server:

```powershell
dotnet test Servers\TMapSvr.Net\TMapSvr.slnx -c Release
dotnet test Servers\Servers.Net.slnx -c Release          # everything, when shared code changed
```

- DB-gated tests (for Map: env var `TMAP_TEST_GAME`) **silently no-op without a connection string**
  and still pass. A green run without it says nothing about the SQL path; set it to the local DB
  (`127.0.0.1,11433`, password from `.env`) when the change touches `*.Data`.
- Some Control process tests are known to fail on Linux; compare against the failures before your
  change rather than chasing them.
- Report results as tested, not as "fixed in game": real-client verification is a separate step.

## 4. Ship locally

```powershell
docker compose up -d --build mapsvr       # rebuild only what changed (World before Map if both)
docker compose logs -f mapsvr             # confirm "listening" and no exceptions
```

Shared code (`FourDev.Mail`, a library used by both) means rebuilding every server that uses it.
Then ask the person to check the behavior in the real client if it's player-visible.

## 5. Record

Update `PORT_STATUS.md`/`README.md` for the server when behavior or coverage changes, and `docs/`
when you learned something worth knowing (rule in `AGENTS.md`). Keep missing verification visible
(for example in `Gameforge/baseline-readiness.json`) instead of claiming completeness.
