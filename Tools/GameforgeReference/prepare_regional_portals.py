"""Generate migration 064 (nine Anbari/Undred portals, their NPCs and 48 travel routes) from committed client evidence.

Usage (read-only SQL snapshot first, then generate):
  python Tools/GameforgeReference/sql_snapshot.py --output <dir> --tables TNPCCHART TPORTALCHART TSPAWNPOSCHART \
      TDESTINATIONCHART TNPCITEMCHART
  python Tools/GameforgeReference/prepare_regional_portals.py --snapshot <dir>
"""
import argparse
import collections
import hashlib
import json
from pathlib import Path
import struct

from guarded_import import additions_sql

CRLF = chr(13) + chr(10)  # repo migrations use CRLF
REMAINING = Path('Gameforge/server-completion/remaining.json')
EVIDENCE = Path('Gameforge/client-reconstruction/evidence.json')
CLIENT_TDEST = Path('Game/Tcd/TDest.tcd')
CLIENT_TPORTAL = Path('Game/Tcd/TPortal.tcd')
PLAN = Path('Gameforge/regional-portals/plan.json')
SQL = Path('Database/migrations/064_regional_portals.sql')
NEW = (4700, 4701, 4702, 4703, 4704, 6013, 6014, 6015, 20178)
NEUTRAL = 3  # TCONTRY_N, as hubs 4008/4013/20000


def f32(v):
    return struct.unpack('<f', struct.pack('<f', v))[0]


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def client_dest():
    raw = CLIENT_TDEST.read_bytes()
    n = struct.unpack_from('<H', raw)[0]
    if len(raw) != 2 + 21 * n:
        raise ValueError('Unexpected TDest layout')
    out = {}
    for i in range(n):
        p, d, cost, npc, *_rest = struct.unpack_from('<HHIH7BHBB', raw, 2 + 21 * i)
        flags = struct.unpack_from('<4B', raw, 2 + 21 * i + 13)   # D, C, B, PEACE after base/local/hub
        out[(p, d)] = {'cost': cost, 'npc': npc, 'flags': tuple(flags)}
    return out


def client_portal_flags():
    """TPortal.tcd: u16 count, then key u16, length-prefixed name, 14 bytes (region, map, x, z, two flags)."""
    raw = CLIENT_TPORTAL.read_bytes()
    n, p, flags = struct.unpack_from('<H', raw)[0], 2, {}
    for _ in range(n):
        key, length = struct.unpack_from('<HB', raw, p)
        if length == 255:
            raise ValueError('Long portal name unsupported')   # shortcut: names here are all short
        p += 3 + length
        flags[key] = tuple(struct.unpack_from('<BB', raw, p + 12))
        p += 14
    if p != len(raw):
        raise ValueError('Unexpected TPortal layout')
    return flags


def single(flags):
    return sum(flags[:3]) == 1 and flags[3] == 0


def cat(p):
    """N = neutral and ungated (hubs 4008/4013, the new portals); Ng = neutral gated; Hg = home-country gated; Hu = home country, ungated (20000/20001)."""
    if p['bCountry'] == NEUTRAL:
        return 'N' if p['bCondition'] == 0 else 'Ng'
    return 'Hg' if p['bCondition'] == 1 else 'Hu'


def kind(flags):
    return 'single' if single(flags) else 'all' if flags == (1, 1, 1, 1) else 'other'


def rule(src, dst, flags):
    """Country condition for one edge: 1 = PCT_COUNTRY against the destination portal, else none."""
    return 1 if single(flags) and cat(src) == 'N' and cat(dst) == 'Hg' else 0


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('--snapshot', type=Path, required=True)
    snap = ap.parse_args().snapshot
    load = lambda n: json.loads((snap / (n + '.json')).read_text(encoding='utf-8-sig'))
    schema = load('schema')
    npcs = {r['wID']: r for r in load('TNPCCHART')}
    portals = {r['wPortalID']: r for r in load('TPORTALCHART')}
    spawns = {r['wID']: r for r in load('TSPAWNPOSCHART')}
    dests = {(r['wPortalID'], r['wDestID']): r for r in load('TDESTINATIONCHART')}
    bound = collections.defaultdict(list)
    for r in load('TNPCITEMCHART'):
        bound[r['wNpcID']].append(r['dwItemID'])
    remaining = json.loads(REMAINING.read_bytes().decode('utf-8'))
    evidence = json.loads(EVIDENCE.read_bytes().decode('utf-8'))
    ev_npc = {n['wID']: n for n in evidence['npc_records']}
    cdest, cflags = client_dest(), client_portal_flags()
    new = {p['portal_id']: p for p in remaining['missing_regional_portals']}
    if tuple(sorted(new)) != tuple(sorted(NEW)):
        raise ValueError('Unexpected portal set')

    # 1. Verify the country rule on every route that exists in both the client and the server.
    price_ok = sum(cdest[k]['cost'] == dests[k]['dwPrice'] for k in cdest if k in dests)
    both = [k for k in cdest if k in dests and k[0] in portals and k[1] in portals]
    classes = collections.defaultdict(collections.Counter)   # (source, destination, flags) class -> existing bCondition1 values
    for k in both:
        classes[(cat(portals[k[0]]), cat(portals[k[1]]), kind(cdest[k]['flags']))][dests[k]['bCondition1']] += 1
    new_cat = {i: {'bCountry': NEUTRAL, 'bCondition': 0} for i in NEW}
    allp = {**portals, **new_cat}
    used = {(cat(allp[a]), cat(allp[b]), kind(cdest[(a, b)]['flags'])) for a, b in cdest if a in NEW or b in NEW}
    hit = total = raw_hit = raw_total = 0
    by_class = {}
    for c in sorted(used):
        want = rule({'N': new_cat[4700], 'Ng': {'bCountry': 3, 'bCondition': 1}, 'Hg': {'bCountry': 0, 'bCondition': 1}, 'Hu': {'bCountry': 0, 'bCondition': 0}}[c[0]],
                    {'N': new_cat[4700], 'Ng': {'bCountry': 3, 'bCondition': 1}, 'Hg': {'bCountry': 0, 'bCondition': 1}, 'Hu': {'bCountry': 0, 'bCondition': 0}}[c[1]],
                    {'single': (1, 0, 0, 0), 'all': (1, 1, 1, 1), 'other': (1, 1, 0, 0)}[c[2]])
        n = sum(classes[c].values())
        by_class['%s -> %s (%s flags)' % c] = {'rule_predicts': want, 'existing_bCondition1_values': dict(sorted(classes[c].items())), 'rule_matches': classes[c][want], 'of': n}
        raw_hit, raw_total = raw_hit + classes[c][want], raw_total + n
        hit += classes[c][want]
        total += sum(v for t, v in classes[c].items() if t < 9)   # types 9-23: tournament, meeting, castle, sky garden
    verification = {
        'routes_in_both_client_and_server': len([k for k in cdest if k in dests]),
        'price_equals_client_cost': price_ok,
        'classes_used_by_the_new_routes': by_class,
        'rule_matches_in_those_classes_excluding_event_conditions': {'matches': hit, 'of': total,
                                                                      'note': 'bCondition1 types 9-23 (tournament, meeting, castle, sky garden) are event gates, not country rules, and are left out'},
        'rule_matches_in_those_classes_raw': {'matches': raw_hit, 'of': raw_total},
        'portal_flag_pairs_vs_server_country_condition': {str(k): v for k, v in sorted(collections.Counter(
            (cflags[p], portals[p]['bCountry'], portals[p]['bCondition']) for p in portals if p in cflags).items())},
        'spawn_id_equals_portal_id': [sum(p['wSpawnID'] == p['wPortalID'] for p in portals.values()), len(portals)],
    }

    # 2. Rows.
    add = {t: [] for t in ('TNPCCHART', 'TPORTALCHART', 'TSPAWNPOSCHART', 'TNPCITEMCHART', 'TDESTINATIONCHART')}
    landing = {}
    for pid in NEW:
        p = new[pid]
        n = ev_npc[p['npc_id']]
        if pid in portals or pid in spawns or p['npc_id'] in npcs or p['npc_id'] in bound:
            raise ValueError(f'Portal {pid} or NPC {p["npc_id"]} already exists')
        if p['uninterpreted_flags'] != [0, 1] or cflags[pid] != (0, 1) or n['bType'] != 8 or n['bCountryID'] != NEUTRAL or n['wMapID'] != 0 \
                or p['map_id'] != 0 or [n['fPosX'], n['fPosY'], n['fPosZ']] != p['original_npc_position']:
            raise ValueError(f'Unexpected client record for {pid}')
        name = 'Region Portal' if n['name'].endswith('oblasti') else 'Portal'
        x, z, y = f32(p['x']), f32(p['z']), f32(p['terrain_y_at_portal'])
        landing[pid] = {'x': x, 'y_terrain_substitute': y, 'z': z, 'npc_y': f32(n['fPosY']), 'npc_minus_terrain_y': round(f32(n['fPosY']) - y, 4)}
        add['TNPCCHART'].append({'wID': p['npc_id'], 'NC_szName2': '_', 'szName': name, 'bType': 8, 'dwClass': 255, 'bCountryID': NEUTRAL,
                                 'wLocalID': 0, 'bCondition': 0, 'bDiscountRate': 0, 'bAddProb': 0, 'wItemID': 0, 'wMapID': 0,
                                 'fPosX': f32(n['fPosX']), 'fPosY': f32(n['fPosY']), 'fPosZ': f32(n['fPosZ']), 'szLocal': ''})
        add['TPORTALCHART'].append({'wPortalID': pid, 'bCountry': NEUTRAL, 'wLocalID': 0, 'wSpawnID': pid, 'bCondition': 0})
        add['TSPAWNPOSCHART'].append({'wID': pid, 'wMapID': 0, 'fPosX': x, 'fPosY': y, 'fPosZ': z, 'bType': 0})
        add['TNPCITEMCHART'].append({'wNpcID': p['npc_id'], 'dwItemID': pid})
    edges = {}
    for p in new.values():
        for e in p['client_edges']:
            edges[(e['portal_id'], e['destination_id'])] = e
    touching = {k for k in cdest if k[0] in NEW or k[1] in NEW}
    if set(edges) != touching or len(edges) != 48:
        raise ValueError('Evidence edges differ from the client TDest')
    cond_rows = collections.Counter()
    for (a, b), e in sorted(edges.items()):
        c = cdest[(a, b)]
        if (c['cost'], c['npc'], c['flags']) != (e['stored_cost'], e['npc_id'], tuple(e['country_flags_D_C_B_PEACE'])):
            raise ValueError(f'Edge {a}->{b} differs between evidence and TDest')
        if a not in NEW and (a not in portals or c['npc'] not in bound or a not in bound[c['npc']]):
            raise ValueError(f'Existing source portal {a} is not bound to NPC {c["npc"]}')
        if a in NEW and bound.get(c['npc']) is not None:
            raise ValueError('Unexpected binding')
        if a in NEW and next(p for p in new.values() if p['portal_id'] == a)['npc_id'] != c['npc']:
            raise ValueError(f'Edge {a}->{b} NPC is not the portal NPC')
        cond = rule(allp[a], allp[b], c['flags'])
        cond_rows[cond] += 1
        add['TDESTINATIONCHART'].append({'wPortalID': a, 'wDestID': b, 'dwPrice': c['cost'], 'bEnable': 1, 'bCondition1': cond,
                                         'dwConditionID1': 0, 'bCondition2': 0, 'dwConditionID2': 0, 'bCondition3': 0, 'dwConditionID3': 0})
    if len(add['TDESTINATIONCHART']) != 48 or cond_rows != {0: 42, 1: 6}:
        raise ValueError(f'Unexpected route conditions {dict(cond_rows)}')
    existing_sources = sorted({a for a, _ in edges if a not in NEW})
    for p in existing_sources:
        if p not in portals:
            raise ValueError(f'Source portal {p} missing')
    npc_ids = [r['wID'] for r in add['TNPCCHART']]

    # 3. SQL.
    ids, nl, sl = ','.join(map(str, NEW)), ','.join(map(str, npc_ids)), ','.join(map(str, existing_sources))
    drow = ','.join(f"({r['wPortalID']},{r['wDestID']})" for r in add['TDESTINATIONCHART'])
    lock = f"""DECLARE @lock int;
EXEC @lock=sys.sp_getapplock @Resource=N'4Dev.QuestTemplateImport',@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=15000;
IF @lock<0 THROW 51064,'Regional portal lock unavailable',1;
IF EXISTS(SELECT 1 FROM dbo.TCharacterSaveQueue WITH(UPDLOCK,HOLDLOCK)) THROW 51064,'Pending character snapshots must drain',1;
IF (SELECT COUNT(*) FROM dbo.TPORTALCHART WHERE (wPortalID=1002 AND bCountry=0 AND bCondition=1) OR (wPortalID=1102 AND bCountry=1 AND bCondition=1) OR (wPortalID=4502 AND bCountry=2 AND bCondition=1)
  OR (wPortalID IN(4008,4013,4108,4113) AND bCountry=3 AND bCondition=0) OR (wPortalID IN(20000,20001) AND bCountry=0 AND bCondition=0))<>{len(existing_sources)} THROW 51064,'Existing source portal missing or changed country/condition',1;
IF (SELECT COUNT(*) FROM dbo.TNPCITEMCHART WHERE (wNpcID=22137 AND dwItemID=1002) OR (wNpcID=22152 AND dwItemID=1102) OR (wNpcID=26171 AND dwItemID=4502)
  OR (wNpcID=22145 AND dwItemID=4008) OR (wNpcID=22150 AND dwItemID=4013) OR (wNpcID=22159 AND dwItemID=4108) OR (wNpcID=22163 AND dwItemID=4113)
  OR (wNpcID=26102 AND dwItemID=20000) OR (wNpcID=26103 AND dwItemID=20001))<>9 THROW 51064,'Existing source portal NPC binding missing',1;
"""
    foreign = f"""IF EXISTS(SELECT 1 FROM dbo.TPORTALCHART WHERE (wPortalID IN({ids}) OR wSpawnID IN({ids})) AND wPortalID NOT IN({ids})) THROW 51064,'Foreign portal row',1;
IF EXISTS(SELECT 1 FROM dbo.TSPAWNPOSCHART WHERE wID IN({ids}) AND NOT (wMapID=0 AND bType=0)) THROW 51064,'Foreign spawn row',1;
IF EXISTS(SELECT 1 FROM dbo.TNPCITEMCHART WHERE (wNpcID IN({nl}) OR dwItemID IN({ids})) AND NOT (wNpcID IN({nl}) AND dwItemID IN({ids}))) THROW 51064,'Foreign NPC binding',1;
IF EXISTS(SELECT 1 FROM dbo.TDESTINATIONCHART WHERE (wPortalID IN({ids}) OR wDestID IN({ids})) AND NOT EXISTS(SELECT 1 FROM (VALUES {drow}) v(p,d) WHERE v.p=wPortalID AND v.d=wDestID)) THROW 51064,'Foreign destination row',1;
IF (SELECT COUNT(*) FROM dbo.TPORTALCHART WHERE wPortalID IN({ids}))<>{len(NEW)} OR (SELECT COUNT(*) FROM dbo.TSPAWNPOSCHART WHERE wID IN({ids}))<>{len(NEW)}
  OR (SELECT COUNT(*) FROM dbo.TNPCCHART WHERE wID IN({nl}))<>{len(NEW)} OR (SELECT COUNT(*) FROM dbo.TNPCITEMCHART WHERE wNpcID IN({nl}))<>{len(NEW)}
  OR (SELECT COUNT(*) FROM dbo.TDESTINATIONCHART WHERE wPortalID IN({ids}) OR wDestID IN({ids}))<>{len(add['TDESTINATIONCHART'])}
  THROW 51064,'Postcondition: unexpected row counts',1;
PRINT 'Migration 064: {len(NEW)} portals, NPCs, spawns and bindings and {len(add['TDESTINATIONCHART'])} routes verified.';
COMMIT TRANSACTION;"""
    sql = additions_sql(add, schema, PLAN.as_posix(), key_overrides={'TNPCITEMCHART': ['wNpcID']}, error_code=51064)
    sql = sql.replace('BEGIN TRANSACTION;', 'BEGIN TRANSACTION;\n' + lock, 1).replace('COMMIT TRANSACTION;', foreign, 1)
    header = """-- Issue #18, user-approved scope: the nine missing Anbari/Undred portals (4700-4704, 20178, 6013-6015), their portal NPCs
-- (26585, 26588, 26595, 26596, 26597, 26627, 26641, 26640, 26639) and the 48 client travel routes that touch them.
-- From the client data (Game/Tcd/TDest.tcd and TPortal.tcd; the 48 routes equal the pinned-client extraction in Gameforge/server-completion/remaining.json): portal x/z,
-- NPC identity/position, route prices (stored cost) and country flags. Spawn IDs follow the existing convention wSpawnID = wPortalID.
-- SUBSTITUTE, not a publisher value (same status as the user-approved substitutes of 054/057/060): no live capture of the server's
-- arrival point exists, so each landing spawn uses the client portal x/z and the client's TERRAIN height at that point
-- (Gameforge/client-reconstruction/evidence.json terrain_y_at_portal). Bridges/platforms may raise the real floor; the user tests each route.
-- RECONSTRUCTED country rule (derived from the 885 routes present in both client and server, see plan.json): the new portals are neutral
-- (TPORTALCHART bCountry 3, bCondition 0, like hubs 4008/4013/20000); a route from a neutral ungated portal to a single-country gated home portal
-- gets bCondition1 = 1 (PCT_COUNTRY); all other routes get no condition (incl. 20000/20001 -> 20178, as the existing analogues). Existing portals and routes are not changed.
-- Generated by Tools/GameforgeReference/prepare_regional_portals.py; evidence summary in Gameforge/regional-portals/.
"""
    SQL.write_text(header + sql, encoding='utf-8', newline=CRLF)
    PLAN.parent.mkdir(exist_ok=True)
    PLAN.write_text(json.dumps({
        'inputs_sha256': {p.as_posix(): sha(p) for p in (REMAINING, EVIDENCE, CLIENT_TDEST, CLIENT_TPORTAL)},
        'note': 'Game/Tcd/TDest.tcd holds 1,278 routes; the 48 touching the new portals equal evidence.json. It is not the pinned reference hash (the pinned original client is not on this machine).',
        'portal_ids': list(NEW), 'npc_ids': npc_ids, 'rows': {t: len(r) for t, r in add.items()},
        'landing_substitute': landing, 'country_rule': verification,
        'route_conditions': {'bCondition1=1': cond_rows[1], 'none': cond_rows[0]},
        'reconstructed': ['landing height = client terrain height at the portal (substitute)', 'country rule for the new neutral portals',
                          'portals are neutral (client flags [0,1] occur on every country class and are not informative)',
                          'bEnable 1, wLocalID 0, bType 0 spawn',
                          'NPC wLocalID/bCondition/bDiscountRate/bAddProb/szLocal/wItemID copied from existing portal NPCs (all 0/empty)',
                          'English NPC names by convention (Portal / Region Portal); the English client TNPCINFO.tcd gives the same name for all nine IDs'],
        'alternative_landing_y_npc_height': {str(k): v['npc_y'] for k, v in landing.items()},
        'additions': add}, ensure_ascii=False, indent=1) + '\n', encoding='utf-8', newline='\n')
    print({t: len(r) for t, r in add.items()}, dict(cond_rows))
    print(json.dumps({k: verification[k] for k in ('routes_in_both_client_and_server', 'price_equals_client_cost', 'classes_used_by_the_new_routes', 'rule_matches_in_those_classes_excluding_event_conditions', 'rule_matches_in_those_classes_raw')}, indent=1))


if __name__ == '__main__':
    main()
