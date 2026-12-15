"""Signature-matching study for regional monster drop tables (issue #17), read-only.

Question: can the missing TMONITEMCHART rows for the 56 dropless regional kinds
(3527-3588 + 3567) be reconstructed by matching a live drop-row signature to each
monster's publisher loot membership set, without inventing probabilities?

Method: pool semantics are taken from the server code (MapService.Drops.cs
MonChoiceItem: item group = bChartType, DropLevel band, id range, InitState != 0,
country filter; GameDatabase.cs DropItems index requires bDropLevel != 0).
Validation: for the one publisher-listed monster that HAS live drop rows
(kind 3571, templates 30160/30281), compare the computed pool of its own rows
against its publisher membership set. Then score every regional kind's publisher
set against every distinct live signature (Jaccard).

Run via: uv run python Tools/GameforgeReference/audit_regional_drops.py --output <fresh path>
"""
import argparse
import collections
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from sql_snapshot import sql

TCOUNTRY_N = 3


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--loot", type=Path, default=Path("Gameforge/combined-evidence/loot-memberships.json"))
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    if args.output.exists():
        raise ValueError("Retain prior evidence; choose a fresh output path")

    loot = json.loads(args.loot.read_text(encoding="utf-8"))
    pub_by_mon = collections.defaultdict(dict)
    for r in loot:
        pub_by_mon[r["monster_id"]][r["item_id"]] = r["frequency_label"]

    items = {r["wItemID"]: r for r in sql(
        "SELECT wItemID,bGroupID,bDropLevel,bInitState,bItemCountry,bLevel FROM dbo.TITEMCHART FOR JSON PATH;")}
    drop_index = collections.defaultdict(lambda: collections.defaultdict(list))
    for iid, t in items.items():
        if t["bDropLevel"] != 0:
            drop_index[t["bGroupID"]][t["bDropLevel"]].append(iid)
    for g in drop_index:
        for lv in drop_index[g]:
            drop_index[g][lv].sort()

    import bisect
    def pool(rows, country_mode):
        out = set()
        for row in rows:
            if row["wWeight"] == 0:
                continue  # zero-width in the weighted corpse-slot pick: never selected
            if row["bChartType"] == 0:
                continue  # prebuilt-magic rows (TQUESTITEMCHART): not part of the item-pool comparison
            if row["wItemID"]:
                if row["wItemID"] in items:
                    out.add(row["wItemID"])
                continue
            for lv, ids in drop_index.get(row["bChartType"], {}).items():
                if lv < row["bLevelMin"] or lv > row["bLevelMax"]:
                    continue
                lo = bisect.bisect_left(ids, row["wItemIDMin"])
                hi = bisect.bisect_right(ids, row["wItemIDMax"])
                for iid in ids[lo:hi]:
                    t = items[iid]
                    if t["bInitState"] == 0:
                        continue
                    if country_mode == "peace" or t["bItemCountry"] in (country_mode, TCOUNTRY_N):
                        out.add(iid)
        return out

    drop_rows = sql("SELECT * FROM dbo.TMONITEMCHART FOR JSON PATH;")
    mons = {r["wID"]: r for r in sql("SELECT wID,wKind,bLevel FROM dbo.TMONSTERCHART FOR JSON PATH;")}
    rows_by_mon = collections.defaultdict(list)
    for r in drop_rows:
        rows_by_mon[r["wMonID"]].append(r)

    ROW_FIELDS = ("bChartType","wItemID","wItemIDMin","wItemIDMax","bLevelMin","bLevelMax",
                  "bItemProb_N1","bItemProb_N2","bItemProb_N3","bItemProb_N4","bItemProb_M","bItemProb_S","bItemProb_R",
                  "bItemMagicOpt","bItemRareOpt","wWeight")
    def signature(rows):
        return tuple(sorted(tuple(r[f] for f in ROW_FIELDS) for r in rows))

    signatures = {}
    for mid, rows in rows_by_mon.items():
        signatures.setdefault(signature(rows), []).append(mid)

    kind_templates = collections.defaultdict(list)
    for mid, m in mons.items():
        kind_templates[m["wKind"]].append(mid)

    # Validation on monsters present in BOTH publisher loot and live drop rows.
    # Modes follow MonChoiceItem exactly: Peace and Broa (B) looters both get the
    # all-countries pool; a country-1 (Valorian) looter gets country-1 + neutral.
    validation = []
    for mode in ("peace", 1):
        for mid, pub in sorted(pub_by_mon.items()):
            templates = [t for t in ([mid] if mid in rows_by_mon else []) + kind_templates.get(mid, []) if t in rows_by_mon]
            templates = list(dict.fromkeys(templates))
            if not templates:
                continue
            pools = set()
            for t in templates:
                pools |= pool(rows_by_mon[t], mode)
            inter = len(pools & set(pub))
            union = len(pools | set(pub))
            validation.append({
                "monster": mid, "mode": str(mode), "templates": templates,
                "template_levels": {str(t): mons[t]["bLevel"] for t in templates},
                "pool_size": len(pools), "publisher_size": len(pub), "intersection": inter,
                "jaccard": round(inter / union, 4) if union else 0,
            })

    # Publisher set diagnostics: are the sets discriminative at all?
    sets = {k: frozenset(v) for k, v in pub_by_mon.items()}
    distinct_sets = collections.Counter(sets.values())
    pub_levels = {}
    for mid, s in pub_by_mon.items():
        lv = [items[i]["bLevel"] for i in s if i in items]
        if lv:
            pub_levels[mid] = [min(lv), max(lv)]

    regional_kinds = sorted({m["wKind"] for m in mons.values() if 3527 <= m["wKind"] <= 3588} | {3567})
    dropless = [k for k in regional_kinds
                if not any(t in rows_by_mon for t in kind_templates.get(k, []))]

    # Best-signature scores for dropless kinds (peace semantics).
    sig_list = []
    for sig, mids in signatures.items():
        rows = [dict(zip(ROW_FIELDS, row)) for row in sig]
        sig_list.append((sig, mids, pool(rows, "peace")))
    best = {}
    for kind in dropless:
        pub = set(pub_by_mon.get(kind, {}))
        if not pub:
            best[kind] = {"best_jaccard": 0, "publisher_items": 0}
            continue
        scored = []
        for sig, mids, p in sig_list:
            inter = len(p & pub)
            jac = inter / max(1, len(p | pub))
            scored.append((jac, mids))
        scored.sort(key=lambda x: -x[0])
        best[kind] = {"best_jaccard": round(scored[0][0], 4), "best_signature_monsters": scored[0][1][:5],
                      "runner_up_jaccard": round(scored[1][0], 4) if len(scored) > 1 else 0,
                      "publisher_items": len(pub)}

    report = {
        "schema": 1,
        "date": "2026-12-15",
        "issue": 17,
        "method": (
            "Pool semantics from MapService.Drops.cs MonChoiceItem (group=bChartType, DropLevel band, "
            "id range, InitState!=0, country filter, wWeight!=0 rows only; bChartType==0 prebuilt-magic "
            "rows excluded as they drop TQUESTITEMCHART entries, not TITEMCHART items; Peace/Broa looters "
            "share the all-countries pool). Validated on the only publisher-listed monster with live drop "
            "rows (kind 3571, templates 30160/30281 at levels 20/30), then every distinct live signature "
            "scored against every dropless regional kind's publisher set."
        ),
        "validation_own_rows_vs_publisher": validation,
        "publisher_set_diagnostics": {
            "distinct_monsters": len(pub_by_mon),
            "distinct_item_sets": len(distinct_sets),
            "set_sizes": sorted({len(s) for s in distinct_sets}),
            "item_level_window_sample": {str(k): pub_levels[k] for k in sorted(pub_levels)[:5]},
            "note": "Publisher sets are near-identical ~1005-item pools (item levels 0-34) regardless of monster level (90-140): generic website pools, not per-monster drop tables.",
        },
        "live_signatures": {
            "distinct": len(signatures),
            "monsters_with_rows": len(rows_by_mon),
            "level_ge_90": {
                "cut": "TMONSTERCHART.bLevel >= 90 among monsters with drop rows (orphan wMonID rows without a monster-chart entry excluded)",
                "monsters": sum(1 for mid in rows_by_mon if mons.get(mid, {}).get("bLevel", 0) >= 90),
                "distinct_signatures": len({signature(rows_by_mon[mid]) for mid in rows_by_mon if mons.get(mid, {}).get("bLevel", 0) >= 90}),
            },
        },
        "dropless_kinds": dropless,
        "best_signature_per_dropless_kind": {str(k): v for k, v in best.items()},
        "conclusion": (
            "Not reconstructable without inventing data. Publisher memberships carry no per-monster "
            "signal (near-identical sets; validation Jaccard "
            f"{next((v['jaccard'] for v in validation if v['mode'] == 'peace'), 'n/a')} "
            "for the one monster with live rows), and live monsters use hundreds of distinct "
            "row-set signatures (see live_signatures) with no way to assign one to a regional kind "
            "from available evidence. Copying a sibling signature wholesale would fabricate "
            "probabilities. Revisit only with official drop-rate captures or publisher "
            "per-monster probability data."
        ),
    }
    args.output.write_text(json.dumps(report, ensure_ascii=False, indent=1) + "\n", encoding="utf-8")
    print(f"validation rows: {len(validation)}")
    for v in validation:
        print(" ", v)
    print(f"distinct live signatures: {len(signatures)}; dropless kinds: {len(dropless)}")
    bj = sorted((v["best_jaccard"] for v in best.values()), reverse=True)
    print("best-jaccard across dropless kinds (top5):", bj[:5])
    print(f"Saved {args.output}")


if __name__ == "__main__":
    main()
