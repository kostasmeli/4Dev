# GM and operator procedures

There is no web admin panel. Administration has two separate channels: the **Happy** desktop
console, which logs in to the Control server with an operator account, and **in-game GM
characters**, which get extra commands in the game client.

| Channel | Who | Stored in | Logs in with |
|---|---|---|---|
| Happy console → Control (port 3615) | Operator accounts | `TGlobal_gsp.dbo.TMANAGER` | Operator ID and password, not a game login |
| In-game GM | A specific character | `TGame_gsp.dbo.TOPERATORTABLE` | Normal game login; rights follow the character |
| SQL | You, as developer | Both databases | `sa` password from `.env` |

## Operator authority levels

Control checks every request against the operator's `bAuthority`: **1 is the highest, 7 the
lowest**, and an operator may use everything at its own number or higher
(`Servers/TControlSvr.Net/TControl.Server/Control/ControlService.cs`, `AuthorizeMessage`).

| Level | Name | Unlocks |
|---|---|---|
| 1 | All | Everything below, plus gifts and gift catalogue, item find/state, castles, help messages, RPS game, tournaments, chat-ban list |
| 2 | Control | Patch and preversion metadata, file upload to Control's `UploadRoot` |
| 3 | User | Event list, cash-shop item list |
| 4 | Service | Start/stop configured processes, auto-start, reconnect monitoring |
| 5 | GM level 1 | Announcements, monster spawn finder and actions, account protection |
| 6 | GM level 2 | Kick, teleport a player, find a player's position, message a character |
| 7 | GM level 3 | Service status, chat ban, scheduled events |

A status-only login (`CT_STLOGIN`) can only read service status, whatever its level.

## Create an operator account

The backup already contains one operator with ID `1` at level 1. `TMANAGER` stores passwords **in
plain text** and `TOPLogin` compares them directly, so use a password you use nowhere else.

```sql
USE TGlobal_gsp;
INSERT INTO dbo.TMANAGER (szID, szPasswd, bAuthority, szName, dCreateDate)
VALUES ('admin', 'choose-a-password', 1, 'Admin', GETDATE());
```

`bOPAuthority` defaults to 1. Change a level with
`UPDATE dbo.TMANAGER SET bAuthority = 5 WHERE szID = 'admin';`. No restart is needed; Control
checks at each login.

## Happy console

`Tools/Happy.Rust` is the current console (Rust, egui), added by PR #6. It needs Rust 1.88+ with the
MSVC toolchain (from rustup.rs). From the repo root:

```powershell
cargo run --locked --release --manifest-path Tools/Happy.Rust/Cargo.toml
```

Connect to `127.0.0.1:3615` (or set `HAPPY_HOST` / `HAPPY_PORT`) and log in with an operator account.

- **Overview & services**: topology, live user counts, CPU/memory, service status, CSV export.
- **Operator commands**: player messages, kicks, teleports, chat bans, monster actions, item states,
  castles, events, help messages, gifts, tournaments, patch metadata. Every change shows a review
  dialog first.
- **Deploy file**: upload a file to Control's `UploadRoot` in 48 KiB chunks (512 MiB cap).
- **Responses & activity**: decoded replies and an in-memory log; forms export and import as JSON.

Limits: "sent" means sent, not confirmed, because some commands have no reply. Happy cannot start or
stop Docker containers, only monitor them; use `docker compose`. The manager link is unencrypted,
so keep port 3615 on localhost or a private network. The old MFC tool in `Legacy/Happy` is kept only
as reference.

Control is connected on this install: its log shows it registered with `TWORLD_GSP` and `TMAP_GSP`.

## Make a character an in-game GM

1. Create the character in the client and log out.
2. Add its ID to the operator table:

   ```sql
   USE TGame_gsp;
   INSERT INTO dbo.TOPERATORTABLE (dwOperatorID)
   SELECT dwCharID FROM dbo.TCHARTABLE WHERE szNAME = 'MyGmName';
   ```

3. Restart Map and World, which both load the table only at startup (World uses it for the operator chat alias): `docker compose restart mapsvr worldsvr`. This disconnects anyone online.

An operator character can teleport to a position or to a player, give gifts from the gift chart,
chat-ban a player, and enter castles at any time; its chat shows as operator chat
(`Servers/TMapSvr.Net/TMap.Server/Map/MapService.Gm.cs`). The client sends these as chat commands
handled in `Client/TClient/TChatCommander.cpp`. The command words come from the string table
`Game/Tcd/TString.tcd` (IDs `TSTR_CMD_CHAT_BAN`, `TSTR_CMD_TELEPORT_POS`,
`TSTR_CMD_TELEPORT_TARGET`, `TSTR_CMD_GIFT`; string IDs 1543, 1883, 1884, 1893 in the English client). Type them in
chat with a `/` prefix (case-insensitive). Read from the client source and string table; not yet tried in the game:

| Command | Effect |
|---|---|
| `/tppos <x> <y> <z>` | Move yourself to a position on the current map and channel |
| `/tp <character>` | Move yourself next to a character |
| `/cmgift <character> <giftID>` | Send gift `giftID` from `TCMGIFTCHART` (without an ID: the level-based gift) |
| `/chatban <character> <minutes>` | Ban a character's chat |

Gift types in `TCMGIFTCHART.bGiftType`: 1 item (`dwValue` = item ID, `bCount`), 2 magic item, 3 money (copper;
1 gold = 1,000,000 copper; `dwValue` is a signed int, so at most 2,147 gold per gift), 4 merit, 5 EXP (applied at once,
several level-ups included, with their skill points). Items and money arrive by mail; EXP applies directly.
`bTakeType` 0 delivers without a take limit. World loads the chart at startup, so restart `worldsvr` after adding
rows (`wGiftID` is an IDENTITY column: use `SET IDENTITY_INSERT dbo.TCMGIFTCHART ON`). Gift rows you add for local
testing are not Gameforge content. The one shipped exception is migration 065 (user-requested, tool-only):

| wGiftID | Content |
|---|---|
| 2000-2117 | Type 2 gifts: 86 level-34 top-grade gear pieces and 2 necklaces (+24), 3 rings and 3 earrings (+0); accessories in four stat profiles (Warrior, Ranger/Archer, Wizard/Sorcerer, Priest); ties on top grade (country variants, Dawn/Twilight) are all included; templates are `TQUESTITEMCHART` 50001-50118 |
| 3000-3009 | Type 1 consumables (upgrade formulas, gemstones, tinctures, books, letters) at stack size |
| 3010 | Formula of Transformation x200 (migration 066): rerolls an item's glow (random 1-39) |

Migration 067 removed seven gifts whose items have no client visual (Rahu Slaughterer 22406, Pendatron's Mercy, Pendatron's Revenge, Derion's Soul, Pauldron's Protection, Pauldron's Soul, Pauldron's Revenge; gift IDs 2006, 2016, 2017, 2019, 2020, 2021, 2023), so daggers and wands have no gift and the 2000.. ID range has gaps. Refresh Happy's gift catalog after restarting World: editing a removed gift from a stale list puts it back in World's memory until the next restart (sending it still fails cleanly).

Since migration 066 the +24 gear and necklaces carry glow 10 (`bGradeEffect`); cloaks, rings and earrings have none (cloaks never glow, the +0 accessories are below the glow level). Gifts mailed before 066 keep no glow. 066 also resets the TCMGIFTCHART identity to the highest ID below 2000, so gifts added in Happy count up from there; after about 1,090 new gifts they would reach 2000 and the insert fails (World logs "TCMGiftAdd failed").

All are `bToolOnly=1`, `bTakeType=0` (repeatable). Custom GM/testing content, not Gameforge baseline.

### Item grant (Happy "Grant item" screen, authority 1)

Open **Grant item** in Happy's left menu (the raw `itemgrant` form is no longer listed under Operator commands). Sections, top to bottom:
Recipient (World group and character name; the character must be online), Item (a picture grid with filters: search by name or id, category (the broad group: Weapon, Defensive, Usable, ...), kind (the specific sort, named from the client's own item descriptions: One-Handed Sword, Bow, Ring, ...; it lists only kinds in the chosen category), class,
item level range, and "can be upgraded" / "takes magic options" / "stackable"; **Clear filters** resets them; click a picture, and the card shows the
picture, level, type and what the item can take), Enhancement (count, upgrade +0 to +24, glow, gem, refine; each dropdown shows only legal values and a disabled one
says why, for example glow needs +17), Magic options (six rows: an option dropdown that lists only options that fit the item and are not already
used or in the same family, plus **Strength**, how big the bonus is; **Clear** empties a row), and Mail (title,
message, length counters). The bottom line shows exactly what will be sent; **Review and send** opens the usual review dialog, and the result appears
as words ("Sent", "Character not online", ...). Changing the item resets the dependent fields. The screen applies the same rules as the server
below, but only the Map server decides.

Option strength is shown in **game units**: the number the player sees, not the stored value. The game displays
`max(WORD(revision * stored * wMaxValue) / 100, 1)`, where `revision` is the item's `fRevision`/`fMRevision`/`fAtRate`/`fMAtRate`
column picked by the option's `bRvType` (1.0 when `bRvType` is 0). An item whose revision for an option is 0 always shows 1 (for example
Radiant Rod 1355 with Magic Hit Chance), so Happy lists such options last, marked "no effect on this item (shows 1)", and still lets you grant them;
Sepira Rod 1312 has the revision, so stored 213 shows 102. The glow dropdown uses the client's names (`TITEMGRADEEFFECT_TYPE`: Sea, Fire, ...,
QT pink); effects 18-39 have no client name and are "Effect E1".."E22". The client is unreliable for some of them: on gear (+17..+24) E2 and E13 have no case in
`GetGradeVISUAL` and fall back to the plain low-grade look, on costumes and cloaks their texture is never set by `CTChart::InitTITEMGRADEVISUAL`
(undefined), so Happy labels them "(unreliable)"; E1 and E8 get the texture of E3 and E9 (a missing `break`).

The screen reads `items.json`, `magic.json`, `meta.json` and `icons/` from **WEB/public** (the "Item data" box at the top; default
`WEB/public` of this repo, or the `HAPPY_WEB_PUBLIC` environment variable; **Load** remembers a new folder in `%APPDATA%\Happy\settings.json`).
Generate them with `pnpm extract` in `WEB` (needs the game files in `Game/` and the database container; they are not committed). Option names come
from the client's `Game/Tcd/TItemMagic.tcd`. Without that folder Happy says so and falls back to plain number fields (item id, option id,
strength) with no pictures and no filtering. The **Gift catalog** menu entry lists the World's gifts with the item picture and name for item gifts.

Custom GM tooling, not Gameforge baseline (plan: [`docs/development/gm-item-grant.md`](../development/gm-item-grant.md)). Mails one built item to
one **online** character: Happy `itemgrant` (`CT_CMITEMGRANT_REQ`) goes Control, World, then the character's Map, which validates, builds the item
and mails it as a package (sender "operator"; the mail title defaults to "GM delivery"). Fields: `group` (0 = all Worlds), `target` (character
name), `item_id`, `count`, `level`, `glow`, `gem`, `refine`, `magic1..6` and `value1..6` (option id and value; 0 = empty slot), `title`, `message`.
The item gets the template's maximum durability and the template's own expiry, if it has one.

The Map checks every value again (it never trusts Happy): the item exists; count is 1 for a non-stackable item, else up to its stack size; level 0-24 and
gem 0-5 only on an item that can be graded; refine up to the template's maximum; glow 1-39 only at level 17 or higher (any level on a costume) and never on a
cloak; each option must exist, fit the item's kind, appear once, not share an exclusion group with another, have a value from 1 to
`max(wRareBound, wMaxBound)` (the largest value the drop and craft rolls produce; `wMaxValue` is only a display scale), and an item with a level or gem
cannot carry an `bOptionKind` option. `bMinLevel` is not checked (it is 1 on every row of `TITEMMAGICCHART`).

The Map also rejects a mail title over 248 or text over 2040 characters (Control rejects the same lengths without an answer), and a level whose lower step has no `TITEMGRADECHART.bProb` (every level 0-23 has one on this install; level 24 itself has 0, which is why the check is on the level below).

Limits: if the Map connection drops after World forwarded the request, there is no ACK and no audit row for that attempt. If the item row cannot be saved after the letter, the Map deletes the letter and answers 4; if that delete also fails, an empty package letter can remain (result 4 then means "letter delivered without item").

Happy shows the result code: 0 sent, 1 target not online, 2 item cannot take it (unknown item, or no grading/options), 3 value out of range or illegal
combination, 4 mail failed, 5 failed. Only online characters work: an offline name answers 1.

Every attempt, successful or not, is one row in `TGame_gsp.dbo.TGMITEMGRANTLOG` (migration 068): `dwID`, `dtTime`, `szOperator` (the Happy login name),
`dwCharID` (0 if the name was not online), `szTarget`, `wItemID`, `bCount`, `bLevel`, `bGradeEffect`, `bGem`, `bRefine`, `bMagic1..6`, `wValue1..6`,
`bResult` (the code above). World writes the rows for "not online"; Map writes all others. Look at them with
`SELECT TOP 50 * FROM dbo.TGMITEMGRANTLOG ORDER BY dwID DESC` (see the `4dev-admin` skill for the `docker exec` shape).

## Player accounts

- **Create**: the client sends passwords as an uppercase SHA-1 hex string, so store them that way
  (same pattern as migration 001):

  ```sql
  USE TGlobal_gsp;
  INSERT INTO dbo.TACCOUNT_PW (szUserID, szPasswd)
  VALUES ('player2', UPPER(CONVERT(VARCHAR(40), HASHBYTES('SHA1', 'secret'), 2)));
  ```

- **Reset a password**: `UPDATE` the same column with the same expression.
- **Enable email 2FA**:
  `EXEC dbo.TLoginTwoFactorConfigure @dwUserID = <id>, @szEmail = N'name@4dev.local', @bEnabled = 1;`
  then read codes at http://127.0.0.1:8025.
- **Kick, ban chat, move a player**: Happy console, or an in-game GM character.
