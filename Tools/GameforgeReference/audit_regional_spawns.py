"""Plan approved-substitute populations for regional hunt monsters (issue #17), read-only.

Joins pinned-client hunt quests (TQNode type-3 navigation points) against a SQL chart
snapshot: for every monster kind referenced only by still-missing regional missions,
with a canonical template (wID = kind), a resolvable (wMonAttr, bLevel) attribute row
and zero current spawns, it emits one spawn point per pinned navigation point.

The positions are pinned quest-target points, NOT a certified publisher population
export (cf. the Gor reconstruction in migration 054). Slots per point scale with the
largest hunt objective for the kind: ceil(objective/10) capped at 5. Slot scaling and
the scatter radius 5 for multi-slot points are new substitute choices (radius 5 matches
48 of 468 existing multi-slot spawns); the 60 s respawn delay, country 3 (neutral) and
map 0 follow the Gor 054 precedent and the dominant field-spawn convention.

Run via: uv run --with pefile python Tools/GameforgeReference/audit_regional_spawns.py --snapshot <dir> --output <fresh path>
(pefile is required transitively by Tools/ClientCompare/compare.py.)
"""
import argparse
import collections
import hashlib
import json
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "ClientCompare"))
from audit_quest_turn_in_npcs import load_reference

DELAY_MS = 60000
COUNTRY_NEUTRAL = 3
MAP_ID = 0


def load_snapshot(snapshot, name):
    return json.loads((snapshot / (name + ".json")).read_text(encoding="utf-8-sig"))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, default=Path("C:/Program Files (x86)/4Story"))
    parser.add_argument("--manifest", type=Path, default=Path("Gameforge/reference.json"))
    parser.add_argument("--snapshot", type=Path, required=True)
    parser.add_argument("--previous", type=Path, default=Path("Gameforge/server-completion/remaining.json"))
    parser.add_argument("--gor-audit", type=Path, default=Path("Gameforge/gor-full-audit-20261215.json"))
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    if args.output.exists():
        raise ValueError("Retain prior evidence; choose a fresh output path")

    manifest = json.loads(args.manifest.read_text(encoding="utf-8"))
    ref, nav, _placements, _evidence = load_reference(args.source, manifest)

    sql_quests = {r["dwQuestID"] for r in load_snapshot(args.snapshot, "TQUESTCHART")}
    monsters = load_snapshot(args.snapshot, "TMONSTERCHART")
    mon_by_id = {m["wID"]: m for m in monsters}
    attr_keys = {(a["wID"], a["bLevel"]) for a in load_snapshot(args.snapshot, "TMONATTRCHART")}
    spawn_by_kind = collections.Counter()
    for mm in load_snapshot(args.snapshot, "TMAPMONCHART"):
        m = mon_by_id.get(mm["wMonID"])
        if m:
            spawn_by_kind[m["wKind"]] += 1
    max_spawn_id = max(r["wID"] for r in load_snapshot(args.snapshot, "TMONSPAWNCHART"))

    previous = json.loads(args.previous.read_text(encoding="utf-8"))
    missing_ids = [q["id"] for q in previous["missing_regional_quests"] if q["id"] not in sql_quests]
    gor = json.loads(args.gor_audit.read_text(encoding="utf-8"))
    gor_missing = {r["id"] for r in gor["rows"] if r.get("server_type") is None}
    regional = [i for i in missing_ids if i not in gor_missing]

    kinds = {}
    for qid in regional:
        q = ref.get(qid)
        if not q:
            continue
        for t in q["terms"]:
            if t["bTermType"] != 3:  # hunt term: dwTermID is the monster kind
                continue
            kind = t["dwTermID"]
            entry = kinds.setdefault(kind, {"quests": [], "max_count": 0, "points": []})
            entry["quests"].append({"quest": qid, "count": t["bCount"]})
            entry["max_count"] = max(entry["max_count"], t["bCount"])
            seen = {(p["map"], round(p["x"], 1), round(p["y"], 1), round(p["z"], 1)) for p in entry["points"]}
            for p in nav.get(qid, []):
                if p["type"] == 3 and p["monster_kind"] == kind:
                    # The nav point must be this hunt term's own target on the
                    # field map; anything else needs a fresh decision, not a guess.
                    assert p["term_id"] == kind, (qid, kind, p)
                    assert p["map_id"] == MAP_ID, (qid, kind, p)
                    key = (p["map_id"], round(p["x"], 1), round(p["y"], 1), round(p["z"], 1))
                    if key not in seen:
                        entry["points"].append({"map": p["map_id"], "x": p["x"], "y": p["y"], "z": p["z"]})
                        seen.add(key)

    rows = []
    excluded = []
    next_spawn_id = max_spawn_id + 1
    for kind in sorted(kinds):
        e = kinds[kind]
        template = mon_by_id.get(kind)
        reasons = []
        if spawn_by_kind.get(kind, 0):
            reasons.append(f"already has {spawn_by_kind[kind]} spawn(s)")
        if template is None or template["wKind"] != kind:
            reasons.append("no canonical template (wID = kind)")
        elif (template["wMonAttr"], template["bLevel"]) not in attr_keys:
            reasons.append("no attribute row at (wMonAttr, bLevel)")
        if not e["points"]:
            reasons.append("no pinned navigation point")
        if reasons:
            excluded.append({"kind": kind, "reasons": reasons})
            continue
        slots = min(5, max(1, math.ceil(e["max_count"] / 10)))
        spawns = []
        for p in e["points"]:
            spawns.append({
                "spawn_id": next_spawn_id,
                "map_id": MAP_ID,
                "x": p["x"], "y": p["y"], "z": p["z"],
                "slots": slots,
                "range": 0 if slots == 1 else 5,
                "delay_ms": DELAY_MS,
                "country": COUNTRY_NEUTRAL,
            })
            next_spawn_id += 1
        rows.append({
            "kind": kind,
            "template_id": kind,
            "template_level": template["bLevel"],
            "max_objective_count": e["max_count"],
            "hunt_quests": sorted({q["quest"] for q in e["quests"]}),
            "spawns": spawns,
        })

    def sha256(path):
        return hashlib.sha256(Path(path).read_bytes()).hexdigest()

    report = {
        "schema": 1,
        "date": "2026-12-15",
        "issue": 17,
        "inputs": {
            "manifest": str(args.manifest),
            "manifest_sha256": sha256(args.manifest),
            "snapshot": str(args.snapshot),
            "snapshot_sha256": {
                name: sha256(args.snapshot / (name + ".json"))
                for name in ("TQUESTCHART", "TMONSTERCHART", "TMONATTRCHART", "TMAPMONCHART", "TMONSPAWNCHART")
            },
        },
        "status": "approved_substitute_reconstruction_not_publisher_data",
        "method": (
            "Pinned-client TQNode type-3 hunt navigation points for still-missing regional "
            "missions (Gor chains excluded), joined to snapshot templates/attributes/spawns. "
            "Positions are quest targets, not a certified population export; the 60 s delay, "
            "country 3 and map 0 follow the Gor 054 precedent, while slot scaling "
            "(ceil(objective/10), cap 5) and scatter radius 5 are new substitute choices. "
            "Drops and the missions themselves are out of scope."
        ),
        "parameters": {
            "slots_per_point": "min(5, max(1, ceil(max_objective_count/10)))",
            "range": "0 for one slot, else 5 (existing herd-row practice)",
            "delay_ms": DELAY_MS,
            "country": COUNTRY_NEUTRAL,
            "map_id": MAP_ID,
            "group": 0, "local_id": 0, "dir": 0, "link": 0, "prob": 100,
            "roam_type": 0, "region": 0, "event": 0, "party_id": 0,
        },
        "missing_regional_quests_considered": len(regional),
        "hunt_kinds_considered": len(kinds),
        "selected_kinds": len(rows),
        "total_spawn_points": sum(len(r["spawns"]) for r in rows),
        "total_slots": sum(s["slots"] for r in rows for s in r["spawns"]),
        "spawn_id_range": [max_spawn_id + 1, next_spawn_id - 1],
        "excluded_kinds": excluded,
        "rows": rows,
    }
    args.output.write_text(json.dumps(report, ensure_ascii=False, indent=1) + "\n", encoding="utf-8")
    print(f"considered {len(regional)} missing regional quests, {len(kinds)} hunt kinds")
    print(f"selected {len(rows)} kinds, {report['total_spawn_points']} spawn points, "
          f"{report['total_slots']} slots, ids {report['spawn_id_range']}")
    print(f"excluded: {excluded}")
    print(f"Saved {args.output}")


if __name__ == "__main__":
    main()
