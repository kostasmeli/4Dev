# 4Dev developer documentation

Everything needed to run, change and administer 4Dev locally. Start with
[Getting started](setup/getting-started.md). For the overall picture —
done vs remaining vs blocked vs future scope — see [Project state](project-state.md).

| Category | Document | What it covers |
|---|---|---|
| Setup | [Installation](setup/installation.md) | Step-by-step first install (moved from the repo root) |
| Setup | [Getting started](setup/getting-started.md) | What 4Dev is, local setup, daily commands |
| Setup | [Troubleshooting](setup/troubleshooting.md) | Common failures, crash dumps, secrets to back up, safety rules |
| Architecture | [Overview](architecture/overview.md) | How client, servers and database connect |
| Architecture | [Services](architecture/services.md) | Each Docker service: role, code, port, config, logs |
| Architecture | [Database](architecture/database.md) | Databases, key tables, migrations, backups |
| Architecture | [Legacy RageZone package](architecture/legacy-ragezone.md) | The historical C++ servers, client, build and file formats |
| Architecture | [Legacy folder](../Legacy/README.md) | Reference-only C++ tools (old launcher, Happy, TCMLParser, TachyonControl), not built |
| Development | [Workflow](development/workflow.md) | Repo layout, building and testing servers, deploying, project rules, git |
| Development | [Game client](development/client.md) | Building, running and configuring `TClient.exe` |
| Development | [Client language](development/client.md#client-language) | English client text, draft translations and the restore tools |
| Development | [GM item grant](development/gm-item-grant.md) | Happy "Grant item" editor: build an item and mail it to an online player, audited |
| Development | [Real-client checklist](development/real-client-checklist.md) | Implemented-but-unverified features to tick off in the real client (issues #1/#2/#3/#16/#51/#55) |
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

## Known issues (PR #6 review, audited 2026-12-15)

Originally found in a read-only review of PR #6 (2026-12-04); each item re-checked against the current
code on 2026-12-15. Local risk is low because every published port binds to `127.0.0.1`. Fix the
still-open items before exposing the servers to other machines.

- **Map save queue lease** (still open, by design): if the SQL connection holding a Map server's save
  lease drops, that server never reacquires it (`TMap.Data/CharacterSaveQueueStore.cs`: "No automatic
  reconnect/reacquisition after losing the lease is permitted"). Journal appends then fail; sessions
  reaching a quest checkpoint are quarantined and disconnected instead of playing on without durable
  storage, and Map entry admission is denied while records stay pending. Unsaved in-memory progress since
  the drop is lost for quarantined sessions. After a SQL restart, run
  `docker compose restart mapsvr mapsvr2 mapsvr3` (each server holds its own lease).
- **Save queue head-of-line** (still open, by design): one always-failing entry blocks later records in
  that server's FIFO queue (`TMap.Server/Map/SaveQueue.cs`: "The failed head remains in SQL and prevents
  later records from overtaking it"), also retried on every queued DB write with the periodic retry
  throttled to every 5 s, without limit. Fix the SQL cause (procedure,
  constraint, data) and the queue drains; there is deliberately no skip mechanism, because ordering is
  the integrity guarantee.
- **Reward mail durability** (changed since the original finding, split by path): *Quest* SendPost
  mail is journal-first — the intent freezes into the SQL save queue before any mail write and
  reservation is receipt-guarded during drain (migration 042), so a crash or outage replays instead of
  losing or duplicating it. *Operator/server* mail is also journal-first since 2026-12-15: `MailOperator`
  appends the intent to the save-queue `ServerPosts` journal synchronously, then the drain forwards it to
  Wolverine's durable SQL transport (migrations 045/046) and acks the journal record only after durable
  acceptance; delivery is receipt-guarded with the notification envelope enlisted in the mail transaction
  (`Servers/FourDev.Mail`). Residuals: a persistently failing forward now blocks that server's FIFO queue
  head (and Map entry admission) until fixed — accepted coupling, since journal and transport share the
  same SQL database — envelopes that exhaust transport retries dead-letter in
  `fourdev_mail.wolverine_dead_letters` with no alerting — check it after any mail-path incident — and
  GM-gift mail (`/cmgift`) is still a single synchronous attempt with no retry or journal (its failure is
  ignored there; the MW grant path at least surfaces it).
- **2FA resume tokens** (still open, narrowed): in-memory "verified" grants last 24 h, are bound to
  password + IP, single-use, and replaced on each new 2FA-verified login — but nothing revokes them when 2FA is
  re-enrolled (`TLogin.Server/Security/LoginResumeTokens.cs` has no revoke path, and the login flow only
  consults them while the account currently requires 2FA). Disabling 2FA makes a grant moot; re-enrolling
  a new factor within the window does not.
- **Control/Happy login** (still open): no throttling, lockout, or delay on operator login attempts in
  the .NET handler (`ControlService.Manager.cs`, `TOPLogin` proc — the proc definition is not in this
  repo; the live DB copy inspected 2026-12-15 is a plain credential SELECT with no lockout logic), and
  the manager listener is plain TCP bound to all interfaces *inside* the container
  (`TControl.Server/Net/PacketServer.cs`), so the operator password travels
  unencrypted on the compose network. Host exposure is loopback-only (`127.0.0.1:3615`); game-server peer
  links are unaffected (mutual pinned TLS). Do not publish port 3615 beyond loopback without addressing
  both halves.
- **Importer on a fresh clone**: needs `.runtime/configure-topology.sql`, so run
  `scripts/configure-local-server.ps1` before the first `docker compose up`. (Setup prerequisite, not a
  runtime defect.)
- **Tests**: `PvpTests.LocalRecord_AppendsMemberRecord_SkipsEntryPointWhenOffline` failed once in a full
  run before 2026-12-04; not reproduced since (passed 3/3 isolated on 2026-12-15 and in the recorded
  2026-12-14 full run) — keep watching it. Login's SQL-backed 2FA tests skip without a test DB
  (`TLOGIN_2FA_TEST_ADMIN` unset; 10 skipped in the 2026-12-14 full run); that skip is by design.
