"""Builds the English draft plan for records that have no English source (phase 2 of the English client restore).

Usage: english-drafts-plan.py <inventory.json> <mt.jsonl> <tm.json> <review-dir> <title-dump.txt> <out-plan.json> [db-names.json]
Priority per record: hand-written review (english-review/*.txt) > migration-062 DB names > hand-written names >
untranslated proper names > restored-English translation memory > rule-adjusted machine translation > raw machine translation.
Every entry records its source ("draft-hand" | "draft-mt") and how it was chosen ("via").
"""
import collections, json, pathlib, re, sys

sys.stdout.reconfigure(encoding="utf-8")
inventory, mt_path, tm_path, review, titles, out = map(pathlib.Path, sys.argv[1:7])
db_path = pathlib.Path(sys.argv[7]) if len(sys.argv) > 7 else None
# Committed client-drafts.json is the master for editorial (issue #36) entries; they are copied over the regenerated plan below.
editorial_path = pathlib.Path(sys.argv[8]) if len(sys.argv) > 8 else pathlib.Path("Gameforge/localization/client-drafts.json")

tokens = sorted({t for p in ("Client/TClient/TDetailInfo.cpp", "Client/TClient/TDetailInfo.h")
                 for m in re.finditer(r'"(/[^"\r\n]+)"', pathlib.Path(p).read_text(encoding="latin-1"))
                 for t in re.findall(r"/[A-Za-z][A-Za-z0-9]*", m.group(1))}, key=lambda t: (-len(t), t))
protected = re.compile("".join(re.escape(t) + "|" for t in tokens) +
    r"/[A-Za-z][A-Za-z0-9]*|\{[^}]*\}|<[^>]*>|\$[^$\r\n]+\$|%(?:[0-9.+\-]*(?:I64|I32|ll|hh|[hl])?[sdiufg])?|\\[nr]|\r\n|[\r\n]")
signature = lambda s: protected.findall(s)
quantities = lambda s: sorted(re.findall(r"\d+(?:[.,]\d+)?", protected.sub("", s)))
has_letters = lambda s: re.search(r"[^\W\d_]{2}", protected.sub("", s)) is not None
safe = lambda en, cs: signature(en) == signature(cs) and quantities(en) == quantities(cs)

def pairs(path):
    out = []
    for line in path.read_text(encoding="utf-8").splitlines():
        if " | " in line or line.endswith(" |"):
            a, b = line.split(" | ", 1) if " | " in line else (line[:-2], "")
            out.append((a.strip().replace("¶", "\n"), b.strip().replace("¶", "\n")))
    return out

strings = dict(pairs(review / "strings.txt"))      # TString id -> English (later lines win)
names = {a: b for a, b in pairs(review / "names.txt")}
mt = {}
for l in pathlib.Path(mt_path).read_text(encoding="utf-8").splitlines():
    v = json.loads(l); mt[v["Czech"]] = v["English"]
tm_pairs = json.loads(tm_path.read_text(encoding="utf-8"))
tm_counts = collections.defaultdict(collections.Counter)
item_tm = {}
def west_view(cs):
    """What the Czech text looks like when its CP1250 bytes are read as CP1252 (chars CP1252 leaves undefined map to C1 controls)."""
    try: raw = cs.encode("cp1250")
    except UnicodeEncodeError: return None
    return "".join(bytes([b]).decode("cp1252", errors="ignore") or chr(b) for b in raw)
for f, key, cs, en in tm_pairs:
    if west_view(cs) == en: continue   # an unrestored Czech field, not an English translation
    if f == "TQuest.mpq" and re.fullmatch(r"quest:\d+/[367]", key): continue   # replies, NPC names and per-quest lines differ by context
    if has_letters(cs) and has_letters(en): tm_counts[cs][en] += 1
    if f == "Tcd/TItem.tcd" and key.endswith("/0"): item_tm.setdefault(cs, en)
tm = {cs: c.most_common(1)[0][0] for cs, c in tm_counts.items() if len(c) == 1}
db = {}
if db_path and db_path.exists():
    for k, v in json.loads(db_path.read_text(encoding="utf-8")).items(): db[k] = v

SMALL = {"a", "an", "the", "of", "in", "on", "to", "for", "and", "or", "with", "at", "by", "from", "vs", "as"}
def title_case(s):
    lead = s[:len(s) - len(s.lstrip())]; words = s.strip().split(" ")
    out = []
    for i, w in enumerate(words):
        if i and w.lower() in SMALL: out.append(w.lower())
        elif w[:1].islower() and not w.startswith(("/", "%")): out.append(w[0].upper() + w[1:])
        else: out.append(w)
    return lead + " ".join(out)

def is_title_field(f, field, text):
    short = len(text) <= 60 and len(text.split()) <= 7 and not re.search(r"[.!?]$", text.strip()) and "%" not in text
    if f == "TQuest.mpq": return short and (re.fullmatch(r"quest:\d+/(0|6)", field) is not None or field.startswith("class:"))
    return short and f in ("Tcd/TMon.tcd", "Tcd/TItem.tcd", "Tcd/TSkill.tcd", "Tcd/TRegion.tcd", "Tcd/TPortal.tcd", "Tcd/TPortalRegion.tcd", "Tcd/TNPCINFO.tcd") or short and "TNPC" in f

# Czech place names the model left untouched inside quest text.
WORD_FIXES = [(r"Hradbách Ne(?:ved|ded)", "Neved Walls"), (r"Tábor's", "Camp's"), (r"Tábor Venuk", "Venuk's Camp"), (r"Tábor", "Camp"),
              (r"Út(?:ese|eše) echo(?:es)?", "Echo Reef"), (r"Strážnice", "Guard Post"), (r"Zelný farm", "Cabbage Farm"),
              (r"Anbari Kasárens", "Anbari Barracks"), (r"Kasáren Anbari", "Anbari Barracks"), (r"Koáters", "Koaters"),
              (r"vraští forehead", "furrows his brow"), (r"uková", "Ukova"), (r"Hodových", "Hod's")]
def fix_mt(f, field, cs, en):
    for pattern, repl in WORD_FIXES: en = re.sub(pattern, repl, en)
    en = re.sub(r"\bLes ([A-Z][\w']+)\b", r"\1 Forest", en)
    if is_title_field(f, field, cs): en = title_case(en)
    return en

def english_of_item(cs_name):
    for src in (names, item_tm):
        if cs_name in src: return src[cs_name], "names"
    return None, None

# TCharTitle: Czech 96..111 carry the same titles as the English chart's 130..145.
title_en = {}
for line in titles.read_text(encoding="utf-8").splitlines():
    k, _, t = line.partition("\t"); title_en[k] = t.replace("¶", "\n")
TABLE = {"Tcd/TItem.tcd": "I", "Tcd/TMon.tcd": "M"}

records = json.loads(inventory.read_text(encoding="utf-8"))["noEnglishRecords"]
# "<Name>ova mise" / "<Name>ova žádost" titles: take the NPC's own spelling from the quest NPC fields.
npc_names = sorted({r["text"] for r in records if re.fullmatch(r"quest:\d+/6", r["field"]) and re.fullmatch(r"[A-Z][A-Za-z]+", r["text"])})
def possessive_title(cs):
    m = re.fullmatch(r"([A-Z]\w+?)(?:ova|ina|ino|ův|in) (mise|žádost)", cs)
    if not m: return None
    cands = [n for n in npc_names if n.startswith(m.group(1)) or m.group(1).startswith(n)]
    cands = [n for n in cands if abs(len(n) - len(m.group(1))) <= 2]
    return f"{min(cands, key=len)}'s {'Mission' if m.group(2) == 'mise' else 'Request'}" if len(cands) >= 1 else None
plan = []; problems = []
# Korean mojibake and a "/" in a plain word look like engine tokens to the contract; only printf arguments must match there.
CRLF, LF = chr(13) + chr(10), chr(10)
WAIVE = {("Tcd/TString.tcd", i) for i in ("2066", "2067", "2068", "2164")}
printf = lambda s: re.findall(r"%(?:[0-9.+\-]*(?:I64|I32|ll|hh|[hl])?[sdiufg])?", s)
def same_breaks(cs, en):
    """Re-use the original line-break sequences (CRLF vs LF, blank lines) when the number of break groups is the same."""
    a = re.findall(chr(10) + "|" + chr(13), cs) and re.findall("[" + chr(13) + chr(10) + "]+", cs)
    parts = re.split("[" + chr(13) + chr(10) + "]+", en)
    if a and len(a) == len(parts) - 1: return "".join(p + (a[i] if i < len(a) else "") for i, p in enumerate(parts))
    return en
CURRENT_MISMATCH = [False]
def add(r, en, source, via):
    cs = r["text"]; waive = (r["file"], r["field"]) in WAIVE
    for pattern, repl in WORD_FIXES: en = re.sub(pattern, repl, en)
    en = same_breaks(cs, en)
    ui = r["file"] == "TClientCmd.tif"   # UI captions are not parsed for engine tokens: printf arguments and line breaks must match
    if not (printf(cs) == printf(en) and cs.count(chr(10)) == en.count(chr(10)) if ui else printf(cs) == printf(en) if waive else safe(cs, en)): problems.append((r["file"], r["field"], cs, en)); return False
    try: en.encode("cp1252")
    except UnicodeEncodeError: problems.append((r["file"], r["field"], cs, en)); return False
    plan.append({"file": r["file"], "id": r["id"], "field": r["field"], "original": cs, "english": en, "source": source, "via": via, **({"reason": "restore-mismatch"} if CURRENT_MISMATCH[0] else {}), **({"waive": True} if waive else {})})
    return True

for r in records:
    f, field, cs, rid = r["file"], r["field"], r["text"], r["id"]
    if not has_letters(cs): continue
    en = None
    CURRENT_MISMATCH[0] = r.get("reason", "").startswith("restore-mismatch")
    mismatch = r.get("reason", "").startswith("restore-mismatch")   # old English belonged to different content: hand text or MT only
    auto = not mismatch
    if f == "Tcd/TString.tcd" and field in strings: en, source, via = strings[field], "draft-hand", "hand"
    elif auto and f == "Tcd/TCharTitle.tcd" and 96 <= int(rid) <= 111 and f"{int(rid) + 34}/{field.split('/')[1].split('#')[0]}" in title_en:
        en, source, via = title_en[f"{int(rid) + 34}/{field.split('/')[1].split('#')[0]}"], "draft-auto", "english-chart"
    elif auto and f in TABLE and (TABLE[f] + "|" + rid) in db and cs in db[TABLE[f] + "|" + rid]: en, source, via = db[TABLE[f] + "|" + rid][cs], "draft-auto", "migration-062"
    elif auto and "TNPC" in f and ("N|" + rid) in db and cs in db["N|" + rid]: en, source, via = db["N|" + rid][cs], "draft-auto", "migration-062"
    elif cs in names: en, source, via = names[cs], "draft-hand", "hand"
    elif auto and field.endswith("/0") and "TNPC" in f and cs.isascii() and re.fullmatch(r"[A-Za-z][A-Za-z' .\-]*", cs): en, source, via = cs, "draft-auto", "proper name kept"
    elif re.fullmatch(r"quest:\d+/6", field) and re.fullmatch(r"[A-Za-zÀ-ÿ][A-Za-zÀ-ÿ' .\-]*", cs) and (cs.isascii() or " " not in cs) and not cs.startswith("Zpráva od"): en, source, via = cs, "draft-auto", "proper name kept"
    elif f == "TClientCmd.tif" and (re.fullmatch(r"[A-Za-z_]+[0-9_]*|\+[A-Z]+", cs) and len(set(cs.lower())) <= 4 or re.fullmatch(r"(?i)[a-z]+_\d+|tab\d|abcdefghijk|abdcdfeg|asdasd|mctank", cs) or len(set(cs.replace(" ", "").lower())) <= 3 and len(cs) >= 5): en, source, via = cs, "draft-auto", "placeholder kept"
    elif re.fullmatch(r"Zpráva od [^ ]+( [^ ]+)?", cs): en, source, via = "Message from " + cs[len("Zpráva od "):], "draft-auto", "rule: message from"
    elif auto and possessive_title(cs): en, source, via = possessive_title(cs), "draft-auto", "rule: possessive title from NPC name"
    elif auto and cs in tm: en, source, via = tm[cs], "draft-auto", "restored-english memory"
    else:
        m = re.fullmatch(r"(.+?) \(Vzácné osvědčení\)", cs)
        item = re.fullmatch(r"(/Item(?:Normal|Grade|Magic|Rare|Unique))(.+?)( \(\+/Grade\))?", cs)
        if m:
            base = m.group(1)
            b = names.get(base) or tm.get(base) or fix_mt(f, field, base, mt.get(base, ""))
            if b: en, source, via = b + " (Rare Certificate)", "draft-mt" if base not in names and base not in tm else "draft-auto", "rule: rare certificate suffix"
        elif item and f == "Tcd/TInfo.tcd":
            e, _ = english_of_item(item.group(2))
            if e is None and cs in mt and mt[cs].startswith(item.group(1)):
                tail = mt[cs][len(item.group(1)):]
                if item.group(3) and tail.endswith(item.group(3)): tail = tail[:-len(item.group(3))]
                e = title_case(tail.strip()); src = "draft-mt"
            else: src = "draft-auto"
            if e: en, source, via = item.group(1) + e + (item.group(3) or ""), src, "rule: item name token"
        if en is None and cs in mt:
            en = fix_mt(f, field, cs, mt[cs]); source, via = "draft-mt", "mt"
            if not safe(cs, en): en = mt[cs]
    if en is None: problems.append((f, field, cs, None)); continue
    if not add(r, en, source, via) and via != "mt" and cs in mt and safe(cs, mt[cs]):
        problems.pop(); add(r, mt[cs], "draft-mt", "mt (review text rejected)")

# Hand-corrected records that were restored from the old English but are known to be wrong (TMenuItem 38).
plan.append({"file": "Tcd/TMenuItem.tcd", "id": "38", "field": "38/0", "original": "Bitva (3 proti 3)", "english": "Battle (3 vs 3)", "source": "draft-hand", "via": "hand"})
# 29/43 are swapped between the old English and the Gameforge chart; follow the Gameforge order.
for rid, cs, en in (("29", "Malý krystal", "Small Crystal"), ("43", "Měsíční krystal", "Moon Crystal")):
    plan.append({"file": "Tcd/TMenuItem.tcd", "id": rid, "field": rid + "/0", "original": cs, "english": en, "source": "draft-hand", "via": "hand"})
# Chat channel labels keep their command hints (the Gameforge text has "/r" etc.; the old English dropped them).
for rid, cs, en in (("340", "Raid /r", "Raid /r"), ("341", "Klan /g", "Guild /g"), ("342", "Všichni /a", "All /a"), ("343", "Normální /n", "Normal /n"), ("344", "Skupina /p", "Group /p")):
    plan.append({"file": "Tcd/TString.tcd", "id": rid, "field": rid, "original": cs, "english": en, "source": "draft-hand", "via": "hand"})
if editorial_path.exists():
    keep = {(d["file"], d["id"], d["field"]): d for d in json.loads(editorial_path.read_text(encoding="utf-8")) if d["via"].startswith(("editorial-36", "rule:editorial-36"))}
    kept = 0
    for p in plan:
        d = keep.get((p["file"], p["id"], p["field"]))
        if d and d["original"] == p["original"]:
            p.update(english=d["english"], source=d["source"], via=d["via"]); kept += 1
    print(kept, "editorial entries kept from", editorial_path)
out.write_text(json.dumps(plan, ensure_ascii=False), encoding="utf-8")
cnt = collections.Counter((p["source"], p["via"]) for p in plan)
print(len(plan), "plan entries;", len(problems), "problems")
for k, v in sorted(cnt.items(), key=lambda kv: -kv[1]): print(" ", v, k)
for p in problems[:30]: print("PROBLEM", p)
