---
name: 4dev-admin
description: Administer a local 4Dev / 4Story server: create or reset player accounts, create Happy/Control operator accounts and set their authority level, make a character an in-game GM, enable email 2FA, look up accounts/characters, and run ad-hoc SQL against TGlobal_gsp/TGame_gsp through the araz-mssql container. Use this whenever someone asks for login credentials, a new account, an admin or GM account, GM commands, operator permissions, the Happy console, banning/kicking/teleporting players, or "give me access" to the game server, even if they don't mention SQL.
---

# 4Dev administration

There is no web admin panel. Three channels exist, and picking the wrong one is the most common
mistake:

| Need | Channel | Stored in |
|---|---|---|
| Log in to the game | Player account | `TGlobal_gsp.dbo.TACCOUNT_PW` |
| Kick/ban/teleport/announce from a desktop tool | Operator account in the **Happy** console (Control, port 3615) | `TGlobal_gsp.dbo.TMANAGER` |
| GM powers while playing | A **character** in `TOPERATORTABLE` | `TGame_gsp.dbo.TOPERATORTABLE` |

Full reference: `docs/admin/gm-and-operators.md`.

## Running SQL safely

Use the container's own password variable so the secret never appears in your command or history:

```powershell
"SET NOCOUNT ON; SELECT szUserID FROM dbo.TACCOUNT_PW;" | docker exec -i araz-mssql /bin/bash -c '/opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -C -b -W -d TGlobal_gsp'
```

- `-d TGlobal_gsp` or `-d TGame_gsp` picks the database. `-W` trims padding; `sqlcmd` refuses `-W`
  or `-h -1` together with `-y 0`.
- Never print the SA password, `.env`, or the `szPasswd` column of any table in your reply.
- Read before you write: `SELECT` the target row first, and confirm with the person before
  `UPDATE`/`DELETE` on existing accounts or characters.
- One-off admin actions (an account for yourself) are fine as direct SQL. Anything every install
  should get (a seed account, a schema change) belongs in a migration: use the 4dev-migration skill.

## Player accounts

The client sends the password as an **uppercase SHA-1 hex string** and `TLogin` compares it
directly, so store it hashed exactly like migration 001 does. A plain-text password never matches.

```sql
-- create (TGlobal_gsp); dwUserID is an IDENTITY
IF NOT EXISTS (SELECT 1 FROM dbo.TACCOUNT_PW WHERE szUserID = 'player2')
    INSERT INTO dbo.TACCOUNT_PW (szUserID, szPasswd)
    VALUES ('player2', UPPER(CONVERT(VARCHAR(40), HASHBYTES('SHA1', 'secret'), 2)));
-- reset
UPDATE dbo.TACCOUNT_PW SET szPasswd = UPPER(CONVERT(VARCHAR(40), HASHBYTES('SHA1', 'newpass'), 2))
WHERE szUserID = 'player2';
```

The seeded development login is `test` / `test123`.

**Email 2FA** (per account, off by default):
`EXEC dbo.TLoginTwoFactorConfigure @dwUserID = <id>, @szEmail = N'name@4dev.local', @bEnabled = 1;`
Codes arrive in Mailpit at http://127.0.0.1:8025; Mailpit never delivers to real inboxes. Real
delivery needs the loginsvr `Login:TwoFactor:Smtp` settings pointed at a real SMTP server.
All ports are bound to `127.0.0.1`, so a friend on another machine can't connect until the port
bindings, the topology addresses (`TIPADDR`) and the firewall are changed; say so when someone
asks for an account for another person.

## Operator accounts (Happy console)

`TMANAGER` stores passwords **in plain text** and `TOPLogin` compares them directly, so warn the
person to use a password they use nowhere else.

```sql
-- TGlobal_gsp
INSERT INTO dbo.TMANAGER (szID, szPasswd, bAuthority, szName, dCreateDate)
VALUES ('admin', 'choose-a-password', 1, 'Admin', GETDATE());
```

`bAuthority`: **1 is the highest, 7 the lowest**; an operator can use every command whose required
level is equal to or higher-numbered than its own. No restart needed.

| Level | Unlocks (cumulative upward) |
|---|---|
| 1 All | gifts and gift catalogue, item find/state, castles, help messages, RPS, tournaments, chat-ban list |
| 2 Control | patch/preversion metadata, file upload |
| 3 User | event list, cash-shop item list |
| 4 Service | start/stop configured processes, reconnect monitoring |
| 5 GM 1 | announcements, monster spawn finder/actions, account protection |
| 6 GM 2 | kick, teleport a player, find position, message a character |
| 7 GM 3 | service status, chat ban, scheduled events |

Source of truth: `AuthorizeMessage` in `Servers/TControlSvr.Net/TControl.Server/Control/ControlService.cs`.

Happy itself: `cargo run --locked --release --manifest-path Tools/Happy.Rust/Cargo.toml`, connect
to `127.0.0.1:3615`. It needs Rust 1.88+ (MSVC toolchain). It cannot start/stop Docker containers;
use the 4dev-stack skill for that.

## In-game GM characters

```sql
-- TGame_gsp: the character must already exist
INSERT INTO dbo.TOPERATORTABLE (dwOperatorID)
SELECT dwCharID FROM dbo.TCHARTABLE
WHERE szNAME = 'MyGmName'
  AND dwCharID NOT IN (SELECT dwOperatorID FROM dbo.TOPERATORTABLE);
```

Then `docker compose restart mapsvr worldsvr`: both read this table only at startup (World uses it
for the operator chat alias), so without the restart nothing changes. The restart disconnects
anyone online. If the character doesn't exist yet the INSERT adds 0 rows silently, so check the
`SELECT` first and tell the person to create the character in the client and log out. The character can then teleport to a position or player, give gift-chart gifts,
chat-ban, and enter castles; its chat shows as operator chat. The chat command words live in
`Game/Tcd/TString.tcd` (`TSTR_CMD_*`) and are not yet documented; say so rather than guessing them.

## Useful lookups

```sql
-- TGlobal_gsp: account id by name
SELECT dwUserID, szUserID FROM dbo.TACCOUNT_PW WHERE szUserID = 'test';
-- TGame_gsp: characters of an account
SELECT dwCharID, szNAME FROM dbo.TCHARTABLE WHERE dwUserID = <id>;
-- TGlobal_gsp: operators (never select szPasswd)
SELECT szID, bAuthority FROM dbo.TMANAGER;
```

If you confirm something new (for example the GM command words), update
`docs/admin/gm-and-operators.md` and its open questions in `docs/README.md`.
