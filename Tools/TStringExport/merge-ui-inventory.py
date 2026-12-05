"""Adds the TClientCmd.tif restore report and the totals to the inventory written by --restore-english.

Usage: merge-ui-inventory.py <english-restored-dir> <ui-report.json> <restored-TClientCmd.tif> <inventory-out.json>
"""
import collections, hashlib, json, pathlib, sys

sys.stdout.reconfigure(encoding="utf-8")
root, ui_path, tif_path, out = map(pathlib.Path, sys.argv[1:5])
d = json.loads((root / "inventory.json").read_text(encoding="utf-8"))
ui = json.loads(ui_path.read_text(encoding="utf-8"))
d["files"].append({"file": "TClientCmd.tif", "status": "restored", "fields": ui["controls"], "restored": ui["restored"], "unchanged": ui["unchanged"],
                   "noEnglish": ui["noEnglish"], "resultSha256": hashlib.sha256(tif_path.read_bytes()).hexdigest().upper()})
d["noEnglishRecords"] += [{"file": "TClientCmd.tif", "id": str(x["id"]), "field": x["path"] + ":" + x["field"], "text": x["text"], "reason": x["reason"], "looksCzech": True} for x in ui["noEnglishRecords"]]
fs = [f for f in d["files"] if f["status"] != "no-schema"]
d["totals"].update(restoredFields=sum(f["restored"] for f in fs), unchangedFields=sum(f["unchanged"] for f in fs),
                   filesWritten=sum(1 for f in fs if f.get("resultSha256")),
                   noSchemaFilesChangedBy19feb56=[f["file"] for f in d["files"] if f["status"] == "no-schema" and f.get("identicalToEnglish") is False],
                   noEnglishTotal=len(d["noEnglishRecords"]),
                   noEnglishByFile=dict(collections.Counter(x["file"] for x in d["noEnglishRecords"]).most_common()))
out.write_text(json.dumps(d, ensure_ascii=False, indent=1), encoding="utf-8")
print({k: d["totals"][k] for k in ("filesWritten", "restoredFields", "unchangedFields", "noEnglishTotal", "noEnglishByReason")})
