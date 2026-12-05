"""Generate migration 063 (five Anbari/Undred dialogue/pickup missions) from committed client evidence.

Usage (read-only SQL snapshot first, then generate):
  python Tools/GameforgeReference/sql_snapshot.py --output <dir> --tables TQUESTCHART TQUESTTERMCHART \
      TQCONDITIONCHART TQREWARDCHART TNPCCHART TITEMCHART
  python Tools/GameforgeReference/prepare_dialogue_missions.py --snapshot <dir>
"""
import argparse
import hashlib
import json
from pathlib import Path

from guarded_import import additions_sql

CRLF = chr(13) + chr(10)  # repo migrations use CRLF
MISSIONS = (11245, 11247, 11331, 11340, 11358)
PARENTS_EXISTING = {11327: 8, 11356: 8}   # parent missions that migration 036 already deployed
EVIDENCE = Path('Gameforge/server-completion/current/joined.json')
PLAN = Path('Gameforge/regional-dialogue-missions/plan.json')
SQL = Path('Database/migrations/063_regional_dialogue_missions.sql')
LOCK_BLOCK = """DECLARE @lock int;
EXEC @lock=sys.sp_getapplock @Resource=N'4Dev.QuestTemplateImport',@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=15000;
IF @lock<0 THROW 51063,'Regional dialogue mission lock unavailable',1;
IF EXISTS(SELECT 1 FROM dbo.TCharacterSaveQueue WITH(UPDLOCK,HOLDLOCK)) THROW 51063,'Pending character snapshots must drain',1;
DECLARE @fresh bit=CASE WHEN EXISTS(SELECT 1 FROM dbo.TQUESTCHART WHERE dwQuestID IN({ids})) THEN 0 ELSE 1 END; -- 1 = before state
IF @fresh=1 AND (EXISTS(SELECT 1 FROM dbo.TQUESTTABLE WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID IN({ids})) OR EXISTS(SELECT 1 FROM dbo.TQUESTTERMTABLE WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID IN({ids})))
 THROW 51063,'Saved progress for these quest IDs must be preserved',1;
IF @fresh=1 AND (EXISTS(SELECT 1 FROM dbo.TQUESTTERMCHART WHERE bTermType IN(1,18) AND dwTermID IN({ids})) OR EXISTS(SELECT 1 FROM dbo.TQCONDITIONCHART WHERE bConditionType IN(3,15,18) AND dwConditionID IN({ids})) OR EXISTS(SELECT 1 FROM dbo.TQUESTCHART WHERE dwParentID IN({ids}) OR (bTriggerType=1 AND dwTriggerID IN({ids}))))
 THROW 51063,'Another quest already references these quest IDs',1;
IF (SELECT COUNT(*) FROM dbo.TQUESTCHART WHERE dwQuestID IN(11327,11356) AND bType=8)<>2 THROW 51063,'Parent missions 11327/11356 (migration 036) missing',1;
IF (SELECT COUNT(*) FROM dbo.TNPCCHART WHERE wMapID=0 AND wID IN({npcs}))<>{npc_n} THROW 51063,'Referenced NPC missing or not on map 0',1;
IF (SELECT COUNT(*) FROM dbo.TITEMCHART WHERE wItemID IN({items}))<>{item_n} THROW 51063,'Referenced item missing',1;
"""


def table(rows):
    return {r['dwQuestID'] if 'dwQuestID' in r else r['wID']: r for r in rows}


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('--snapshot', type=Path, required=True)
    snap = ap.parse_args().snapshot
    load = lambda n: json.loads((snap / (n + '.json')).read_text(encoding='utf-8-sig'))
    schema = load('schema')
    quests_db = {r['dwQuestID']: r for r in load('TQUESTCHART')}
    npcs = {r['wID']: r for r in load('TNPCCHART')}
    items = {r['wItemID'] for r in load('TITEMCHART')}
    counters = {t: max(r['dwID'] for r in load(t)) for t in ('TQUESTTERMCHART', 'TQCONDITIONCHART', 'TQREWARDCHART')}
    for pid, typ in PARENTS_EXISTING.items():
        if quests_db.get(pid, {}).get('bType') != typ:
            raise ValueError(f'Parent {pid} missing')
    raw = EVIDENCE.read_bytes()  # shortcut: line endings of the evidence file are hashed as-is
    joined = {q['id']: q for q in json.loads(raw.decode('utf-8'))['quests'] if q['id'] in MISSIONS}
    if set(joined) != set(MISSIONS):
        raise ValueError('Evidence missing a mission')
    add = {t: [] for t in ('TQUESTCHART', 'TQUESTTERMCHART', 'TQCONDITIONCHART', 'TQREWARDCHART')}
    used_npcs, used_items, summary, marker_offsets = set(), set(), {}, {}

    def put(table_name, row):
        if table_name != 'TQUESTCHART':
            counters[table_name] += 1
            row = {'dwID': counters[table_name], **row}
        add[table_name].append(row)

    def quest(rec, trigger_type, trigger_id, mission):
        qid = rec['dwQuestID']
        if qid in quests_db or any(r['dwQuestID'] == qid for r in add['TQUESTCHART']):
            raise ValueError(f'Quest {qid} already exists')
        if trigger_type == 3:
            used_npcs.add(trigger_id)
        put('TQUESTCHART', {'dwQuestID': qid, 'dwParentID': rec['unknown_prefix'], 'bType': rec['bType'], 'bForceRun': 0,
                            'bTriggerType': trigger_type, 'dwTriggerID': trigger_id, 'bCountMax': 1 if mission else 0,
                            'bLevel': rec['bLevel'], 'bMain': rec['bMain'], 'bConditionCheck': 0})
        for t in rec['terms']:
            put('TQUESTTERMCHART', {'dwQuestID': qid, **t})
            if t['bTermType'] in (2, 5):
                used_items.add(t['dwTermID'])
            if t['bTermType'] == 13:
                used_npcs.add(t['dwTermID'])

    for mid in MISSIONS:
        j = joined[mid]
        c, pub = j['client'], j['publisher']
        rew = {r['bRewardType']: r['dwRewardID'] for r in c['rewards']}
        if rew[1] != pub['money'] or rew[6] != pub['experience'] or j['comparisons']['money'] != 'match' \
                or j['comparisons']['experience'] != 'match':
            raise ValueError(f'Reward mismatch for {mid}')
        if len(j['client_giver_ids']) != 1 or len(j['client_turnin_ids']) != 1:
            raise ValueError(f'Ambiguous giver/turn-in for {mid}')
        pickup = {n['term_id']: n['npc_id'] for n in j['client_navigation'] if n['type'] == 2}
        for n in j['client_navigation']:       # navigation NPC positions must equal live NPC rows
            if n['npc_id']:
                db = npcs[n['npc_id']]
                off = max(abs(db[k] - n[v]) for k, v in (('fPosX', 'x'), ('fPosY', 'y'), ('fPosZ', 'z')))
                # shortcut: guidance markers may sit a few units off the NPC placement (26679: 3.0); >10 is a real mismatch
                if db['wMapID'] != n['map_id'] or off > 10:
                    raise ValueError(f"NPC {n['npc_id']} differs from original navigation")
                if off > .001:
                    marker_offsets[n['npc_id']] = round(off, 3)
        quest(c, 3, j['client_giver_ids'][0], True)
        # reconstructed (as in migration 036): level gate = client minimum, else displayed level
        put('TQCONDITIONCHART', {'dwQuestID': mid, 'bConditionType': 1, 'dwConditionID': c['min_level'] or c['bLevel'], 'bCount': 0})
        if c['max_level']:
            put('TQCONDITIONCHART', {'dwQuestID': mid, 'bConditionType': 2, 'dwConditionID': c['max_level'], 'bCount': 0})
        for rw in c['rewards']:
            put('TQREWARDCHART', {'dwQuestID': mid, **rw, 'dwQuestMob': 0, 'dwQuestTime': 0, 'dwQuestPathMob': 0,
                                  'dwTicketID': 0, 'bSendQ': 0})
        for h in sorted(j['client_helper_records'], key=lambda r: r['dwQuestID']):
            if h['bType'] == 7:
                quest(h, 3, j['client_turnin_ids'][0], False)
            elif h['bType'] == 9:       # routing pickup, same shape as live routing quest 8005
                item = h['terms'][0]['dwTermID']
                quest(h, 3, pickup[item], False)
                put('TQCONDITIONCHART', {'dwQuestID': h['dwQuestID'], 'bConditionType': 13, 'dwConditionID': item, 'bCount': 1})
                put('TQCONDITIONCHART', {'dwQuestID': h['dwQuestID'], 'bConditionType': 3, 'dwConditionID': mid, 'bCount': 0})
            elif h['bType'] == 3:       # give-item on accept: fires from the parent (TT_EXECQUEST), like live 11029
                item = h['terms'][0]['dwTermID']
                quest(h, 1, mid, False)
                put('TQCONDITIONCHART', {'dwQuestID': h['dwQuestID'], 'bConditionType': 13, 'dwConditionID': item, 'bCount': 1})
                put('TQCONDITIONCHART', {'dwQuestID': h['dwQuestID'], 'bConditionType': 3, 'dwConditionID': mid, 'bCount': 0})
            else:
                raise ValueError(f"Unsupported helper type {h['bType']}")
        summary[mid] = {'name': j['name'], 'gold': rew[1], 'exp': rew[6], 'soul_type9': rew[9]}
    missing = [n for n in used_npcs if n not in npcs] + [i for i in used_items if i not in items]
    if missing:
        raise ValueError(f'Missing NPC/item: {missing}')
    ids = sorted(r['dwQuestID'] for r in add['TQUESTCHART'])
    sql = additions_sql(add, schema, PLAN.as_posix(), error_code=51063)
    # Identity guard on top of the generic exact-row guard: nothing extra may hang off these quest IDs.
    id_list = ','.join(map(str, ids))
    extra = '\n'.join(
        f"IF EXISTS(SELECT 1 FROM dbo.{t} WHERE dwQuestID IN({id_list}) AND dwID NOT IN({','.join(str(r['dwID']) for r in add[t])})) THROW 51063,'Unexpected {t} row for these quests',1;"
        for t in ('TQUESTTERMCHART', 'TQCONDITIONCHART', 'TQREWARDCHART'))
    counts = ' OR '.join(f"(SELECT COUNT(*) FROM dbo.{t} WHERE dwQuestID IN({id_list}))<>{len(add[t])}" for t in add)
    post = f"""{extra}
IF {counts} THROW 51063,'Postcondition: unexpected row counts',1;
PRINT 'Migration 063: {len(ids)} quest rows, {len(add['TQUESTTERMCHART'])} terms, {len(add['TQCONDITIONCHART'])} conditions, {len(add['TQREWARDCHART'])} rewards verified.';
COMMIT TRANSACTION;"""
    lock = LOCK_BLOCK.format(ids=id_list, npcs=','.join(map(str, sorted(used_npcs))), npc_n=len(used_npcs),
                             items=','.join(map(str, sorted(used_items))), item_n=len(used_items))
    sql = sql.replace('BEGIN TRANSACTION;', 'BEGIN TRANSACTION;\n' + lock, 1).replace('COMMIT TRANSACTION;', post, 1)
    header = """-- Issue #18, user-approved scope: five Anbari/Undred missions completable without monster spawns
-- (11245 -> 11247 talk/turn-in; 11331 -> 11340 mushroom pickups and delivery; 11358 parchment given/picked up).
-- Rows from the pinned original client (Gameforge/server-completion/current/joined.json): quest IDs, parents, terms,
-- helper quests, rewards (EXP/gold equal the published values; the type-9 soul reward is paid by Map's default soul handler, client display unverified)
-- and giver/turn-in/pickup NPCs. RECONSTRUCTED, not publisher values (policy of migration 036 and live routing quest 8005):
-- the level gate (client minimum, else displayed level), repeat count 1, bForceRun/bConditionCheck 0, helper trigger
-- types, and the routing/give-item conditions (not holding the item, mission running). Item 9898 is given on accept but
-- nothing in the client data requires or consumes it (reconstruction gap). 121 other missions stay out.
-- Generated by Tools/GameforgeReference/prepare_dialogue_missions.py; evidence summary in Gameforge/regional-dialogue-missions/.
"""
    SQL.write_text(header + sql, encoding='utf-8', newline=CRLF)
    PLAN.write_text(json.dumps({'evidence_sha256': hashlib.sha256(raw).hexdigest(), 'evidence': EVIDENCE.as_posix(),
                                'missions': summary, 'navigation_marker_offsets': marker_offsets, 'quest_ids': ids, 'additions': add,
                                'reconstructed': ['level gate', 'bCountMax=1', 'bForceRun=0', 'bConditionCheck=0',
                                                  'helper trigger types', 'routing and give-item conditions']},
                               ensure_ascii=False, indent=1) + '\n', encoding='utf-8')
    print({t: len(r) for t, r in add.items()}, ids)


if __name__ == '__main__':
    main()
