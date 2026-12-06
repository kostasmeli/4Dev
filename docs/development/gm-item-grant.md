# GM item grant (Happy item editor)

Status: **Deployed and user-verified 2026-12-06.** PR 1 (server, migration 068 applied live, backup `TGame_gsp_pre068_20261206.bak` in the mssql data dir) and PR 2 (Happy "Grant item" editor). The user granted items from Happy and checked them in the real client; the audit table recorded every attempt (16 delivered, 1 failure). Custom GM/admin tooling, not Gameforge baseline content.

An operator builds one item in Happy (item, count, upgrade level, glow, gem, refine, up to six magic
options) and sends it by mail to one online character. Every attempt is audited in the database.

## Decisions (agreed 2026-12-06)

| Topic | Decision |
|---|---|
| Editor | In Happy (Rust/egui); icons and `items.json` read from `WEB/public` (path in Happy settings) |
| Editable fields | item, count, upgrade level, glow, gem, refine, 6 magic options with values. Durability = template max. No use time / expiry |
| Delivery | Mail through Control → World → Map. **Online targets only** in v1; offline = follow-up |
| Target | One character per send |
| Validation | Legal values only, checked in Happy and again on Map (trust boundary) |
| Authority | Level 1 (`ManagerClass.All`), same as gifts |
| Marking | None; items are normal items |
| Audit | New `TGame_gsp` table, one row per attempt including failures: operator login, target, all item fields, result, time |
| Presets | None (Happy's form JSON export/import is enough) |
| Gift catalog | Kept; shown with icons in PR 2 |
| Mail text | Editable, default "GM delivery" |

## Validation rules (server side, Map)

Reuse existing constants and chart data; do not introduce new magic numbers.

- Item template exists (`_templates.Item`). Count: 1 for non-stackable items, otherwise 1..template stack max.
- Upgrade level: 0..`ItemLevelMax` (24, `MapService.Craft.cs`), and only if the template can be graded.
- Glow (`GradeEffect`): 0 or allowed only when level ≥ `MinGradeEffectLevel` (17) and the item is not a cloak,
  mirroring `IkChgGradeEffect` in `MapService.Craft.cs`; range taken from the existing glow roll.
- Gem: within the range the craft code handles (`MapService.Craft.cs` gem branch).
- Refine: 0..template refine max.
- Magic options (`TITEMMAGICCHART`): option exists; template can take magic; the option's `dwKind` includes the item kind;
  1 ≤ value ≤ `max(wRareBound, wMaxBound)`; no duplicate ID; no two options sharing a non-zero `bExclIndex`; an item with
  level or gem carries no `bOptionKind` option (the craft code's `hasOptionKind`). Rare options allowed. Up to 6.
  **Deviations from the first plan, found while implementing:** `wMaxValue` is only a display scale (12 for options whose
  drops roll up to 100-133), so the legal ceiling is the larger roll bound used by `MakeItemMagicValue`; `bMinLevel` is
  1 on all 27 rows and the drop code compares it to a monster level, so it is not checked for a grant.

Shared limit constants move to one place if both craft code and the grant need them.

## PR 1: server (this PR)

1. **Migration `068_gm_item_grant_log.sql`**: table `TGMITEMGRANTLOG` (identity id, `dtTime`, `szOperator`,
   `dwCharID` (0 if unknown), `szTarget`, `wItemID`, `bCount`, `bLevel`, `bGradeEffect`, `bGem`, `bRefine`,
   `bMagic1..6`, `wValue1..6`, `bResult`) and an insert procedure. Idempotent, per `Database/migrations/README.md`.
2. **Control**: new manager packet `CT_CMITEMGRANT_REQ/ACK` (free `CT_CONTROL` offsets). Checks
   `ManagerClass.All`, forwards to the group's World(s) with `mgr.Id` and `mgr.StrId` (login name).
3. **World**: looks up the online character; not online → result `Target`, audit row, ACK to Control.
   Otherwise forwards to the character's Map via new `MW_CMITEMGRANT_REQ` (free ID, same value in World and Map
   `NetCode.cs`). Relays Map's result back to Control.
4. **Map**: validates (rules above), builds the item through the same path as `ItemFromRow`
   (`LinkItemAttr`, durability = template max), mails it with `MailGift` (`PostPackage`), writes the audit row
   through the DB write queue, replies with the result code.
5. **Happy**: one raw `cmd!` entry in `catalog.rs` (form fields only) so PR 1 can be exercised end to end.
6. **Tests**: Map validation (each rule accepts/rejects), item built correctly, mail sent, audit write on
   success and failure; World offline-target path; Control authority check.
7. **Docs**: `docs/admin/gm-and-operators.md` gets the command and the audit table.

### Implemented (PR 1)

- Packets (all custom, free in `Lib/Own/TProtocol` and in every server's `NetCode.cs`): `CT_CMITEMGRANT_REQ/ACK` = `CT_CONTROL + 0x0084/0x0085`
  (0x9385/0x9386; 0x0082/0x0083 stay reserved by commented-out C++ ids), `MW_CMITEMGRANT_REQ/ACK` = `MW_BASE + 0x0230/0x0231`, identical in World and Map.
- Happy to Control: `[group][strTarget][wItemID][bCount][bLevel][bGlow][bGem][bRefine][6 x bMagic][6 x wValue][strTitle][strMsg]`.
  Control strips `group` and appends `[dwManagerID][strOperator login]`; the ACK is `[bResult]` (World to Control adds `dwManagerID`).
- Code: `ControlService.Relay.cs` (`OnCT_CMITEMGRANT_*`), `WorldService.ItemGrant.cs`, `MapService.ItemGrant.cs` (`ValidateItemGrant`),
  `TWorld.Data/GmItemGrantStore.cs`, `GmStore.cs` (Map). `MailGift` now returns whether the mail and its item were saved.
- Tests: `TMap.Server.Tests/ItemGrantTests.cs`, `TWorld.Server.Tests/ItemGrantTests.cs`, Control `AuthorizationTests` / `HappyCompatibilityTests`.
- Not done: applying 068, rebuilding `controlsvr`/`worldsvr`/`mapsvr`, and a real-client check. With `group = 0` and several Worlds each answers, so Happy
  may show more than one result; use the group of the target's World.

Result codes: Success, Target (not online), InvalidItem, InvalidValue, MailFailed, Fail.

## PR 2: Happy editor (implemented, see below)

Done: `Tools/Happy.Rust/src/grant.rs` (catalog loading, legality filtering, packet values; unit tests), `grant_ui.rs` (the screen and the
gift list), WEB `script/steps/magic.ts`, `items.json` field `ed` (kind, stack, refine, grade, magic, rare from `TITEMCHART`, only for items where it
matters) and `public/magic.json` (option id, client name from `TItemMagic.tcd`, `max` = max(wRareBound, wMaxBound), `kinds`, `excl`, `rare`, `magic`,
`optionKind`). `itemgrant` is hidden from the generic command list; the wire format is unchanged. Not mirrored client-side: the server's
`ItemGradeProb[level-1]` check (every level 0-23 is upgradable on this install). The original plan follows.

- WEB extract writes `public/magic.json` (option id, name from the client string table, max value, kinds,
  exclusion group, rare flag, min level).
- Happy loads `items.json`, icons and `magic.json` from the configured `WEB/public` path; item search grid,
  property editor that greys out fields the item cannot take, option dropdown, client-side validation,
  review dialog, then send.
- Gift catalog shown with icons and names.

## Done means

Tests pass; an audit row round-trips through the database; the user receives a built item by mail in the
real client and confirms its upgrade level, glow and options.
