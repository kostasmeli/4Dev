"""Reads the Czech -> English display names of migration 062 (Database/migrations/062_english_display_names.sql) into the
{"I|<id>": {"<Czech>": "<English>"}, ...} map that english-drafts-plan.py uses as its optional last argument
(I = items, N = NPCs, M = monsters).

Usage: db-names-from-migration.py <062_english_display_names.sql> <db-names.json>
The migration lives on branch fix/english-db-names (PR #35); once that is merged it is in main and the path is the normal
Database/migrations/ one. Before that: git show fix/english-db-names:Database/migrations/062_english_display_names.sql > 062.sql
"""
import collections, json, pathlib, re, sys

sys.stdout.reconfigure(encoding="utf-8")
source, target = map(pathlib.Path, sys.argv[1:3])
rows = []
for line in source.read_text(encoding="utf-8").splitlines():
    m = re.match(r"\('(\w)',(\d+),'(\w+)',N'((?:[^']|'')*)',N'((?:[^']|'')*)'\)", line)
    if m: rows.append((m[1], int(m[2]), m[3], m[4].replace("''", "'"), m[5].replace("''", "'")))
if not rows: raise SystemExit("No rows found: is this migration 062?")
names = {}
for table, ident, column, before, after in rows: names.setdefault(f"{table}|{ident}", {})[before] = after
target.write_text(json.dumps(names, ensure_ascii=False), encoding="utf-8")
print(len(rows), "rows;", dict(collections.Counter(r[0] for r in rows)))
