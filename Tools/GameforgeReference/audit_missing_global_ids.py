"""Recount original-client IDs that have no SQL chart row (issue #21), read-only.

Compares the pinned client (quests, NPC placements, monsters, items, skills)
against live chart snapshots and classifies the delta since the previous
server-completion remaining report. Client files alone do not carry the
server-side stats/stock/attributes a safe chart row needs, so this audit
never generates repairs by itself.

Run via: uv run --with pefile python Tools/GameforgeReference/audit_missing_global_ids.py --snapshot <dir> --output <fresh path>
(pefile is required transitively by Tools/ClientCompare/compare.py.)
"""
import argparse
import collections
import hashlib
import json
import re
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "ClientCompare"))
from client_facts import npcs, quests
from compare import table

TABLES = {
    "quests": ("TQUESTCHART", "dwQuestID"),
    "npcs": ("TNPCCHART", "wID"),
    "monsters": ("TMONSTERCHART", "wID"),
    "items": ("TITEMCHART", "wItemID"),
    "skills": ("TSKILLCHART", "wID"),
}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, default=Path("C:/Program Files (x86)/4Story"))
    parser.add_argument("--manifest", type=Path, default=Path("Gameforge/reference.json"))
    parser.add_argument("--snapshot", type=Path, required=True)
    parser.add_argument("--previous", type=Path, default=Path("Gameforge/server-completion/remaining.json"))
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    if args.output.exists():
        raise ValueError("Retain prior evidence; choose a fresh output path")

    manifest = json.loads(args.manifest.read_text(encoding="utf-8"))
    pins = {r["path"].lower(): r["sha256"] for r in manifest["files"]}
    evidence = []

    def read_pin(relative):
        data = (args.source / relative).read_bytes()
        if pins.get(relative.lower()) != hashlib.sha256(data).hexdigest():
            raise ValueError("Unpinned or changed client input: " + relative)
        evidence.append({"path": relative, "sha256": hashlib.sha256(data).hexdigest()})
        return data

    def sql_ids(category):
        table_name, column = TABLES[category]
        rows = json.loads((args.snapshot / (table_name + ".json")).read_text(encoding="utf-8-sig"))
        ids = [r[column] for r in rows]
        if len(ids) != len(set(ids)):
            raise ValueError(f"Duplicate {column} identities in SQL snapshot table {table_name}")
        return set(ids)

    def text_of(record):
        texts = record.get("texts", [])
        return texts[-1] if texts else ""

    # Quests: every record in the pinned quest file, any type.
    quest_records = quests(read_pin("TQuest.mpq"))["quests"]
    if len(quest_records) != len({q["dwQuestID"] for q in quest_records}):
        raise ValueError("Duplicate quest identities in pinned reference")
    client_quests = {q["dwQuestID"]: q for q in quest_records}
    sql_quests = sql_ids("quests")
    missing_quests = sorted(set(client_quests) - sql_quests)

    # NPCs: placements from unit files plus the global template file.
    # Global-only ids are flagged so they can be excluded for comparability
    # with the October count, which used unit placements only.
    placements = collections.defaultdict(list)
    for entry in manifest["files"]:
        relative = entry["path"]
        unit_match = re.fullmatch(r"Tcd/TNPC([0-9a-fA-F]{8})\.tcd", relative)
        global_match = re.fullmatch(r"Tcd/TNPCGlobal\.tcd", relative, re.IGNORECASE)
        if not unit_match and not global_match:
            continue
        data = read_pin(relative)
        if len(data) < 2:
            continue
        unit = int(unit_match.group(1), 16) >> 16 if unit_match else None
        for npc in npcs(data, unit):
            placements[npc["wID"]].append({**npc, "source_file": relative})
    sql_npcs = sql_ids("npcs")
    missing_npcs = sorted(set(placements) - sql_npcs)
    npc_global_only = sorted(
        i for i in missing_npcs
        if all(p["source_file"].lower().endswith("tnpcglobal.tcd") for p in placements[i])
    )

    def chart_ids(relative, category):
        read_pin(relative)
        records, _metadata = table(args.source / relative)
        client = {int(r["id"]): r for r in records}
        return client, sorted(set(client) - sql_ids(category))

    client_monsters, missing_monsters = chart_ids("Tcd/TMon.tcd", "monsters")
    client_items, missing_items = chart_ids("Tcd/TItem.tcd", "items")
    client_skills, missing_skills = chart_ids("Tcd/TSkill.tcd", "skills")

    previous = json.loads(args.previous.read_text(encoding="utf-8"))["missing_global_ids"]
    previous_sets = {k: {r["id"] for r in previous[k]} for k in TABLES}
    current_sets = {
        "quests": set(missing_quests),
        "npcs": set(missing_npcs),
        "monsters": set(missing_monsters),
        "items": set(missing_items),
        "skills": set(missing_skills),
    }
    delta = {
        category: {
            "still_missing": sorted(current_sets[category] & previous_sets[category]),
            "newly_present_since_previous": sorted(previous_sets[category] - current_sets[category]),
            "newly_missing_vs_previous": sorted(current_sets[category] - previous_sets[category]),
        }
        for category in TABLES
    }

    report = {
        "schema": 1,
        "scope": "Original-client IDs with no SQL chart row, by category. Read-only; adding a chart row needs separate server-side evidence (attributes, stats, stock, spawns), so no repairs are generated here.",
        "snapshot": str(args.snapshot),
        "invocation": "uv run --with pefile python Tools/GameforgeReference/audit_missing_global_ids.py --snapshot " + str(args.snapshot) + " --output " + str(args.output),
        "client_counts": {
            "quests": len(client_quests),
            "npcs": len(placements),
            "monsters": len(client_monsters),
            "items": len(client_items),
            "skills": len(client_skills),
        },
        "sql_counts": {category: len(sql_ids(category)) for category in TABLES},
        "missing_counts": {category: len(ids) for category, ids in current_sets.items()},
        "previous_counts": {category: len(ids) for category, ids in previous_sets.items()},
        "delta_vs_previous": delta,
        "quests_by_type": dict(sorted(collections.Counter(
            client_quests[i].get("bType") for i in missing_quests
        ).items(), key=lambda kv: (kv[0] is None, kv[0] if isinstance(kv[0], int) else 0))),
        "npc_global_template_only_missing": npc_global_only,
        "npc_unit_placement_missing_comparable": sorted(set(missing_npcs) - set(npc_global_only)),
        "missing": {
            "quests": [
                {
                    "id": i,
                    "name": client_quests[i].get("title", ""),
                    "type": client_quests[i].get("bType"),
                    "level": client_quests[i].get("bLevel"),
                }
                for i in missing_quests
            ],
            "npcs": [
                {
                    "id": i,
                    "name": placements[i][0].get("name", ""),
                    "maps": sorted({p.get("wMapID") for p in placements[i] if p.get("wMapID") is not None}),
                    "global_template_only": i in npc_global_only,
                }
                for i in missing_npcs
            ],
            "monsters": [{"id": i, "name": text_of(client_monsters[i])} for i in missing_monsters],
            "items": [{"id": i, "name": text_of(client_items[i])} for i in missing_items],
            "skills": [{"id": i, "name": text_of(client_skills[i])} for i in missing_skills],
        },
        "original_inputs": evidence,
        "snapshot_inputs": [
            {"table": TABLES[c][0], "sha256": hashlib.sha256((args.snapshot / (TABLES[c][0] + ".json")).read_bytes()).hexdigest()}
            for c in TABLES
        ],
        "previous_report": str(args.previous),
    }
    args.output.write_text(json.dumps(report, ensure_ascii=False, indent=1) + "\n", encoding="utf-8")
    print(json.dumps({
        "client": report["client_counts"],
        "sql": report["sql_counts"],
        "missing_now": report["missing_counts"],
        "missing_previous": report["previous_counts"],
        "quests_by_type": report["quests_by_type"],
        "npc_global_only": npc_global_only,
        "output": str(args.output),
    }, ensure_ascii=False, indent=1))


if __name__ == "__main__":
    main()
