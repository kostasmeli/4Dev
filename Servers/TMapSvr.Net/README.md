# TMapSvr.Net

Dated change entries, test-count history and the original phase-by-phase port notes are in [`HISTORY.md`](HISTORY.md).

## Current implementation

Set `Map:WorldTls:CertificatePath` to this Map's client-auth PFX, supply its password through
`Map__WorldTls__CertificatePassword`, and set `Map:WorldTls:ServerName` (matching the World certificate
SAN) and `Map:WorldTls:ServerSha256` (64 hex fingerprint). Add this Map's certificate and exact map id
to the [World allowlist](../TWorldSvr.Net/README.md). No plaintext World fallback exists.

Direct Control access uses a **separate** `Map:ControlPort` (default `0`, disabled). When enabled, configure
`Map:ControlTls` with a server-auth PFX and a `Peers` allowlist containing Control's client certificate,
`Role: "Control"`, `ServerId: 0`. Its password can be set through `Map__ControlTls__CertificatePassword`.
Point Control's configured Map service at this new port and configure its `PeerTls` client options.
`Map:ControlIp` no longer grants privileges on the game-client port. Existing client encryption is
unchanged. Real socket tests cover the TLS World link, the dedicated Control listener, rejection of a
Map certificate on that listener, and the removed IP-based privilege grant.

The full port ledger is in [`PORT_STATUS.md`](PORT_STATUS.md); the phase descriptions in [`HISTORY.md`](HISTORY.md) record the earlier work.
Cash shop and GM tools are implemented and covered by their existing tests. The follow-up includes:

- Account security codes with durable salted hashes, session-local unlocks, ten-attempt/24-hour account locks,
  and protected inventory, trade, mail, auction, guild and cash operations.
- Custom-cloak lists and changes, atomic ownership/payment/item updates, guild-cloak registration, and atomic medal-package redemption.
- Meeting-room rental, NPC availability, owner invitations, single-use acceptance, expiry and owner-leave cleanup.
  Rentals are transient; saved characters return outside after a logout/restart.
- Pooled outbound copies, bounded queues, immediate batching of up to 128 packets / 64 KiB, and allocation-free
  string encoding into the existing packet buffer. Client packet framing, encryption and sequence numbers are unchanged.

Migration `023_security_codes_and_cloaks.sql` supplies security columns and cloak/medal lookup indexes. Docker's migration
job applies it before the servers start. `Map:Db:GlobalConnectionString` supplies the security-code database; if absent,
the game connection's server/credentials are used with catalog `TGlobal_gsp`.
Configured security-database failures refuse entry. Production game entry requires both game and global data;
DB-free synthetic gameplay is available only through the test harness.

Tests include fake-channel gameplay, real encrypted loopback sockets, and isolated SQL transactions (set
`T4DEV_TEST_ADMIN` to enable those). Reproducible performance checks are in
[`Tools/ServerBenchmarks`](../../Tools/ServerBenchmarks/README.md).

## What TMapSvr is

Unlike `TWorldSvr` (accept-only, server↔server plaintext), the map server is a **hybrid**:

- a **TCP listener for game clients** on the `CS_MAP` plane — **encrypted** (RC4-outermost inbound,
  XOR-only outbound; the deployed C++ sets `m_bUseCrypt = TRUE` at accept), port **5816**;
- an **outbound TCP client to the World server** on the `MW`/`SM`/`DM` planes — **plaintext**, port
  **3816** (set `WorldPort` to **3815** to talk to `TWorldSvr.Net`, which listens there).

## Architecture (C++ → C#)

- **Accept loop** (`ClientListener`) replaces the C++ AcceptEx/IOCP control thread; each client is a
  `ClientConnection` (recv-frame-decrypt / encrypt-send).
- **World link** (`WorldLink`) is the C++ `m_world` session: connect, `MW_CONNECT_ACK`, reconnect on drop.
- **One serialized batch task** (`MapWorker`) processes every client packet, world packet, disconnect and
  1-second tick in order, so `MapState` needs no locks (replaces the C++ batch thread + global lock).
- **`MapService`** is the C# counterpart of the `CTMapSvrModule` handler methods — one `sealed partial
  class` split into `MapService.<Feature>.cs` (Enter, Movement, Chat, Misc). Handlers are `On<MSG>`;
  senders `SendMW_*` / `SendCS_*`.
- **DB** (`GameDatabase`, `Microsoft.Data.SqlClient`) — the C++ `TMapSvr` embeds the DB-manager role and
  loads a char on its own connection during the handshake; we do the same directly, and degrade DB-free.

## Projects

| Project | What it is |
|---|---|
| `TMap.Protocol` | Wire codec (header/reader/writer/framer), asymmetric `SessionCipher` + `Crypto/*`, `Msg` IDs + enums. Dependency-free. |
| `TMap.Data` | `GameDatabase` (char + inventory/item/skill/maintain/hotkey load + item/magic/formula/class/race/item-attr/item-grade/monster/**skill**/**NPC** template charts) + `TemplateStore` (`ItemTemplate`/`MagicTemplate`/`FormulaRow`/`StatSeed`/`ItemAttr`/`SkillTemplate`/`NpcDef`/`QuestTemplate`) + `SqlProc`/`SqlExtensions` helpers. `Microsoft.Data.SqlClient` only. |
| `TMap.Server` | The worker host: `Net/` (listener, client connection, world link), `Map/` (`MapService.*` incl. `.Items`/`.Stats`/`.Npc`/`.Quest`/`.Persist`, `MapState`, `MapGrid`, `Cell`, `ClientSession`, `Character`, `Item`, `Skill`, `Npc`, `QuestProgress`, `Hotkey`, `StatEngine`), `MapWorker`, `Program`. |
| `*.Tests` | xUnit, DB-free (456 tests when this table was written; the latest recorded run passes 1,891 — see `Gameforge/baseline-readiness.json`. The 4 `TMAP_TEST_GAME`-gated ones are counted here but assert nothing until a game DB is configured). Codec/cipher round-trips, the full enter handshake, movement/view/chat, disconnect, ping, item `WrapPacketClient` round-trip, populated CHARINFO/ENTER inventory + gear + skills + hotkeys (incl. C++-map key-order serialization), the spatial grid (cell math + 3×3 visibility + enter/leave-on-move diff), the jump/block broadcast sets (near-filter, self-echo) + first-spawn `bNewMember`, the item template charts (template `RefineMax` + computed `GetMagicValue`), the stat engine (derived stats + computed MaxHP/MaxMP + equip enchants + level scaling + HP clamp), the AP/DP sheet (naked + equipped-weapon attr + broken-item skip + the 87-byte `CS_CHARSTATINFO`), the skill-use spine (MP/HP cost + reuse cooldown math, the `<`/`<=` guards, the byte-exact `CS_SKILLUSE_ACK` payload), the skill-data engine (GetValue/Calculate `SVI_*` + attack-type/long classification + the CS_DEFEND damage scaling), HP/MP regen (flat/25% amounts, the battle-mode suppression + anchor reset), loot/exp (attacker-scaled exp + level-up + money corpse drop/take + the anti-farm rules), monster idle roam (CS_MONACTION_ACK on-radius destination, host-gated), monster aggro/chase (target-on-hit → TA_FOLLOW chase → leash drop-aggro), monster-attacks-player (melee AP−DP hit + cadence + player death), player revival (reposition + HP/MP-by-type restore + live-guard), item drop-loot (weighted drop roll → corpse items → CanPush take), NPC shops (talk country-gate + buy-charges-gold/adds-item + sell-earns-¼/removes + quest-free-buy), quests (accept→objective(get-item/kill/talk)→turn-in→reward, level/parent gates, fetch-item hand-over, drop, possible-quest list), skill learning (add-only grant + class-mask gate + `CS_SKILLBUY_ACK` byte layout), the cabinet/warehouse (open cost/already/max, put-in tradable-gate/merge/full, whole-stack take-out + fee, item-list byte layout, cabinet-storage save stamping), party gameplay (value-exact shared-exp split + level-weighting, non-member exclusion, solo-unchanged, party-keeper assignment, any-member loot + non-member denial + loot broadcast, PT_SOLO mask), player deal/trade (ask-notify, accept-opens-both, decline, add-notifies-partner, full item+money swap, first-confirm-no-execute, cancel, untradable-item, receiver-bag-full, not-enough-money), player store (open+broadcast, untradable/over-owned fails, close, browse layout, item+money buy, auto-close-on-last-sold, partial-offer remainder, not-enough-money, buyer-bag-full), the shield-block roll (rate-100-always/rate-0-never/no-shield/enchant-adds-to-rate+power/broken-shield-inert/magic-multivajra-variant, plus live monster→shielded-player reduces-damage+HT_BLOCK, unshielded full-damage, lethal-through-shield reports HT_LASTHIT), the CalcDamage exec dispatch (byte-exact vs the parsed damage map + world packet: MTYPE_HP/MP direct drain keyed 14/22, HP-heal restores+clamps, MTYPE_MDAMAGE MP-damage keyed 88 with HP untouched, multi-row two-entry map, full-roll-on-kill, SATT_NONE-deals-nothing, MTYPE_HI/MI MW_GETBLOOD_ACK lifedrain + no-blood-when-that-pool-untouched), the HP/MP transfer/swap execs (HPTRANS/MPTRANS add-from-transferred+clamp, HPMPCHANGE swaps-pools+per-side-clamp+MP0-fails, HPTOMP half-HP-into-MP+clamp), the monster aggro table (warrior ×1.5, accumulate+floor, same-country reject, the 10% hysteresis steal, LeaveAggro survivor pick, the GetAggro magnitude formula, the CS_MONHOST_ACK wire bytes, end-to-end leash re-pick of an in-view survivor over going home), host acquisition (aggressive-acquires-recent-player + CS_MONHOST_ACK, passive-never-auto-aggros, nearest-player pick, lazy-activation fallback, end-to-end MOVE→eligibility→acquire), persistence gating (IsSaveDue throttle/gate, the TSaveChar snapshot round-trip, dirty-quest collection + flag-clear), and the inventory snapshot (container/item DTOs, new-item dlID stamping, magic-slot packing). |

## Build & test

```bash
dotnet build TMapSvr.slnx -c Release
dotnet test  TMapSvr.slnx            # DB-free unit tests
```

### The DB-gated tests

Four `TMap.Data.Tests` cases exercise the real query path (ping, unknown-char load, the item/magic chart
load, and the Phase-46 `TAICHART` AI-script load). They are gated on `TMAP_TEST_GAME`, and **without it they
no-op** — they pass while asserting nothing, and log a `… — skipping` line saying so. A green suite is not
evidence the DB path works; point them at a live game DB to get that:

```powershell
# against the compose stack (repo-root docker-compose.yml; SA_PASSWORD comes from the .env beside it)
$env:TMAP_TEST_GAME = "Server=localhost,11433;Database=TGame_gsp;User ID=sa;Password=$env:SA_PASSWORD;TrustServerCertificate=True;Encrypt=False"
dotnet test TMapSvr.slnx
```

`LoadTemplates_PopulatesAiScripts_WhenConfigured` pins the live chart shape (2 scripts / 47 bindings /
6 conditions, script 1 aggressive + script 2 not). If a migration ever changes `TAICHART`, that test is the
one that should make you re-read the scripts — so it is worth running it deliberately after a DB change.

## Run

### Console executable

```bash
pwsh ./publish-console.ps1           # self-contained win-x64 + linux-x64 single-file exes
```

Then run `TMap.Server(.exe)`. It reads `appsettings.json` (section `Map`) and env overrides. It listens
for clients on `Port`, dials `WorldIp:WorldPort`, and runs DB-free if `Db:GameConnectionString` is empty
or unreachable.

### Docker

```bash
docker build -t tmapsvr .            # EXPOSE 5816
```

### The local stack (recommended)

The repo-root `docker-compose.yml` runs the whole cluster — SQL Server + the baseline restore/migrations,
then `loginsvr` (4816), `worldsvr` (3816), `patchsvr` (3716), `controlsvr` (3615) and **`mapsvr` (5816)**:

```bash
docker compose up -d --build         # from the repo root
docker compose logs -f mapsvr        # watch the map↔world handshake
```

`mapsvr` waits on the migration job and on `worldsvr`, then dials `worldsvr:3816` (the compose
`World__Port` override lines the world up with this server's `WorldPort` default — the world's own default
is 3815). A client's path through the stack is `patchsvr → loginsvr → mapsvr`.

## Configuration (`Map` section / env with `Map__` prefix, `__` nesting)

| Key | Default | Notes |
|---|---|---|
| `Port` | 5816 | Client listen port (C++ `GamePort`). |
| `WorldIp` / `WorldPort` | 127.0.0.1 / 3816 | The world to connect to (use 3815 for `TWorldSvr.Net`). |
| `GroupId` / `ServerId` | 1 / 1 | This map's identity in the topology. |
| `Channels` | `[1]` | Channels announced in `MW_CONNECT_ACK`. |
| `LogIp` / `LogPort` | 127.0.0.1 / 7000 | UDP log-sink endpoint (integration deferred). |
| `NoCrypt` | false | Set true to accept clients in plaintext (interop with a plaintext bot/client). |
| `SaveQueueName` | `<group>-<server>` | SQL save queue ownership scope, protected by a session SQL lock. Keep matching game/global databases; pending/corrupt rows block admission. No save directory or file fallback. |
| `Db:GameConnectionString` | — | Empty ⇒ run DB-free (char synthesized). |
| `Db:GlobalConnectionString` | — | Account security codes; falls back to the game server/credentials with catalog `TGlobal_gsp`. |

## Roadmap

See the current completed modules and remaining handlers in [`PORT_STATUS.md`](PORT_STATUS.md).
Security codes (S7d), cloaks (S7e) and meeting rooms (S7f) are complete. The remaining S7g miscellaneous
handlers and the relay/multi-map/anti-cheat planes are outside this stack's current scope.
