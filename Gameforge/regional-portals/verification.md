# Migration 064: regional portals

Issue #18, user-approved scope: the nine Anbari/Undred portals that the client has and the server lacked, with their portal NPCs and the
48 client routes that touch them. Generator: `Tools/GameforgeReference/prepare_regional_portals.py`; exact rows in `plan.json`.

## Rows

| Table | Rows |
|---|---|
| TNPCCHART | 9 (type 8, neutral, map 0, client position; names `Portal` for 26585/26588, `Region Portal` for the other seven) |
| TPORTALCHART | 9 (`bCountry` 3 = TCONTRY_N, `bCondition` 0, `wLocalID` 0, `wSpawnID` = portal ID) |
| TSPAWNPOSCHART | 9 (map 0, `bType` 0, spawn ID = portal ID like 527 of the 529 existing portals) |
| TNPCITEMCHART | 9 (the NPC-to-portal binding that Map reads, as for 22137/22145/22152/26102/26171) |
| TDESTINATIONCHART | 48 (`bEnable` 1, price = client stored cost, `bCondition1` 1 on 6 routes) |

Existing portals, NPCs and routes are not changed; the new routes from 1002, 1102, 4008, 4013, 4108, 4113, 4502, 20000 and 20001 are new
TDESTINATIONCHART rows only. Evidence inputs (SHA-256 in `plan.json`): `Gameforge/server-completion/remaining.json`,
`Gameforge/client-reconstruction/evidence.json`, `Game/Tcd/TDest.tcd`, `Game/Tcd/TPortal.tcd`. The pinned original client is not on this machine;
`Game/Tcd/TDest.tcd` (1,278 routes) differs from the pinned file (1,267) but its 48 routes touching the new portals equal the pinned-client extraction.

## SUBSTITUTE: landing height

No live capture of the server's arrival point exists. Each landing uses the client portal x/z and the client's TERRAIN height at that point
(`terrain_y_at_portal`). This is a user-approved substitute (same status as the substitutes of 054/057/060), not a publisher value. Bridges, platforms
and mesh collision can raise the real floor; the user tests every route in the real client.

| Portal | NPC | landing x | landing y (terrain) | landing z | NPC y (client) | NPC y - landing y |
|---|---|---|---|---|---|---|
| 4700 | NPC 26585 (Portal) | 3976.61 | 65.00 | 1336.13 | 67.25 | +2.25 |
| 4701 | NPC 26588 (Portal) | 3606.76 | 99.61 | 1572.87 | 99.57 | -0.04 |
| 4702 | NPC 26595 (Region Portal) | 3454.36 | 66.45 | 1282.10 | 66.46 | +0.01 |
| 4703 | NPC 26596 (Region Portal) | 4012.43 | 104.00 | 1814.56 | 104.01 | +0.01 |
| 4704 | NPC 26597 (Region Portal) | 4035.68 | 157.12 | 1879.13 | 157.13 | +0.01 |
| 6013 | NPC 26641 (Region Portal) | 3962.13 | 75.00 | 2952.21 | 75.01 | +0.01 |
| 6014 | NPC 26640 (Region Portal) | 3253.70 | 91.00 | 2970.89 | 91.01 | +0.01 |
| 6015 | NPC 26639 (Region Portal) | 3199.87 | 75.00 | 2173.01 | 75.01 | +0.01 |
| 20178 | NPC 26627 (Region Portal) | 3591.84 | 51.00 | 2604.03 | 52.50 | +1.50 |

Measured offset on existing portals: the server spawn height equals the height of the NPC bound to the portal to within 0.005 for 184 of 365 existing
portal/NPC pairs (median 0.00, x/z distance median 4.3), so the existing spawns track the NPC placement, not the terrain. The client terrain under the
existing portals is outside the two terrain units extracted, so a landing-minus-terrain offset cannot be measured. For the new portals the client NPC height
is above the terrain by 2.25 (4700) and 1.50 (20178) and by at most 0.06 elsewhere; using the NPC height instead would be the alternative substitute.
Deployed: applied live 2026-12-06 via mssql-importer (backup TGame_gsp_pre064_20261206.bak in the mssql data dir; Map restarted and initialized 2764 NPCs). Not real-client verified. Portals 4700 (2.25 above terrain) and 20178 (1.50) are the routes most likely to need the NPC-height alternative. Alternative landing y (NPC height): 4700 67.25, 4701 99.57, 4702 66.46, 4703 104.01, 4704 157.13, 6013 75.01, 6014 91.01, 6015 75.01, 20178 52.50 (terrain substitute in the table above).

## RECONSTRUCTED: country rule

All nine client portal records carry the flag pair `[0, 1]`; that pair occurs on neutral, Derion, Valorian and third-country server portals alike, so it
does not decide the country. The new portals are therefore neutral and ungated, like hubs 4008/4013/4108/4113. Route conditions were derived from the
885 routes present in both the client and the server. Price equals the client stored cost on 856 of 885.

Rule: `bCondition1` = 1 (PCT_COUNTRY, checked against the destination portal) iff the client flags name exactly one country, the source portal is neutral and
ungated, and the destination is a gated home-country portal; otherwise no condition. Match against the existing routes in the classes the 48 routes use:

| Class | Rule predicts | Existing `bCondition1` values | Matches |
|---|---|---|---|
| Hg -> N (single flags) | 0 | {'0': 47, '10': 8} | 47 / 55 |
| Hu -> N (all flags) | 0 | {'0': 16} | 16 / 16 |
| Hu -> N (single flags) | 0 | {'0': 8} | 8 / 8 |
| N -> Hg (single flags) | 1 | {'1': 67} | 67 / 67 |
| N -> N (all flags) | 0 | {'0': 47, '1': 7, '9': 63, '10': 133, '11': 96, '12': 5, '15': 4, '16': 4, '17': 4, '18': 1, '19': 1, '20': 1, '21': 1, '22': 1, '23': 1} | 47 / 369 |

Excluding event gates (types 9-23: tournament, meeting, castle, sky garden) the rule matches 185 of 192 existing routes in those classes;
the raw rate over all of them is 185 of 515. The four existing hubs lead to 20178 with all-country flags and no condition. Edges
20000 -> 20178 (Valorian only) and 20001 -> 20178 (Derion only) get no condition: the existing 8 of 8 analogues (country-0 ungated source to neutral portal,
single flag) have none; their source NPCs (26102 Valorian, 26103 Derion) are country-bound, which is what restricts them. Six routes carry the condition:
4700 and 20178 to 1002, 1102 and 4502. The routes from 1002, 1102 and 4502 to the new portals have none (the source portal's own gate suffices).

## Verification (not a real-client playthrough)

1. Scratch copy: `TGame_gsp` backed up COPY_ONLY and restored as `TGame_gsp_t064`; the migration (with its `USE` retargeted to the copy) run twice. First run added exactly
   TDESTINATIONCHART +48, TNPCCHART +9, TNPCITEMCHART +9, TPORTALCHART +9, TSPAWNPOSCHART +9; the second run changed nothing. The `CHECKSUM_AGG` of all dbo tables
   was identical before and after except those five (`checksum-diff.txt`). Guard checks on the copy: a changed spawn row throws 51064 (`Conflicting existing TSPAWNPOSCHART key`);
   a foreign `TNPCITEMCHART` row on a new NPC throws 51064 (`Foreign NPC binding`); restoring the state and re-running leaves checksums identical. Copy and backup dropped afterwards.
2. `Tools/GameforgeReference/RegionalPortalProbe` loads the SQL templates and drives the production NPC-list and `CS_TELEPORT_REQ` handlers of the current source build of Map
   (SHA-256 9352B28B7C22FDF781F05930C7C15F0C7286C1D51931AC2B82F8FADBBB8FED64; not the deployed DLL) with in-memory characters of the three countries (no SQL writes), reading the
   expected routes, prices and country flags straight from `Game/Tcd/TDest.tcd`: 178 checks, 0 failures (`probe-results.json`): SQL rows equal the plan; each of the 18 portal NPCs (nine new,
   nine existing sources) offers every country exactly the client-allowed routes at the client price (a new portal's NPC lists nothing else; country-bound NPCs such as 22137, 26102, 26103 stay silent
   to other countries); each of the 104 allowed routes teleports to the destination's spawn (map, x, y, z) and charges exactly the price; one unit too little is refused (`TPR_NEEDMONEY`) with no charge.
   Against the unmigrated live database the probe fails immediately (NPC 26585 absent). Landing x/z are checked against `Game/Tcd/TPortal.tcd` and y against the `evidence.json` terrain height, not against `plan.json`.
   The migration also refuses to run if the source portals' country/condition differ from 1002 (0,1), 1102 (1,1), 4502 (2,1), 4008/4013/4108/4113 (3,0), 20000/20001 (0,0) (verified on the copy: 51064). The English client `TNPCINFO.tcd` names all nine NPCs `Portal` (26585, 26588) or `Region Portal` (the rest), as used. No .NET server code changed, so the server test suite was not re-run.

Limits: country gating exists only in the NPC list. `CS_TELEPORT_REQ` itself checks the NPC's talk gate, the destination row, price, item and meeting conditions but not the PCT_COUNTRY condition, so a hand-made
packet from a Valorian for 4700 -> 1002 is accepted (observed in the probe); this is existing behaviour for every portal and was not changed. Not done: live deployment, Map restart, real-client playthrough
of each route (landing height, position, price), logout/restart persistence.
