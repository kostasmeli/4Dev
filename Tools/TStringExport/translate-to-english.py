"""Czech -> English drafts for the records that have no English source (local OPUS-MT cs-en, CPU).

Usage: translate-to-english.py <inventory.json> <model-dir> <out.jsonl>
Reads noEnglishRecords from the restore inventory, protects placeholders/numbers/engine tokens like the
forward pass (translate-content.py) and writes one {"Czech","English","Method"} line per unique text.
The JSONL is a resumable cache: texts already present are skipped.
"""
import json, pathlib, re, sys, time, unicodedata
import ctranslate2
from transformers import MarianTokenizer

sys.stdout.reconfigure(encoding="utf-8")
inventory, model_dir, destination = map(pathlib.Path, sys.argv[1:4])
meta = json.loads((model_dir.parent / ("mt-model-" + model_dir.name + ".json")).read_text(encoding="utf-8"))
tokenizer = MarianTokenizer.from_pretrained(meta["Source"], local_files_only=True)
translator = ctranslate2.Translator(meta["Converted"], device="cpu", compute_type="int8", intra_threads=4)

# Same protected-token set as ContentContract.Initialize (engine tokens from TDetailInfo + placeholders).
tokens = sorted({t for p in ("Client/TClient/TDetailInfo.cpp", "Client/TClient/TDetailInfo.h")
                 for m in re.finditer(r'"(/[^"\r\n]+)"', pathlib.Path(p).read_text(encoding="latin-1"))
                 for t in re.findall(r"/[A-Za-z][A-Za-z0-9]*", m.group(1))}, key=lambda t: (-len(t), t))
protected = re.compile("".join(re.escape(t) + "|" for t in tokens) +
    r"/[A-Za-z][A-Za-z0-9]*|\{[^}]*\}|<[^>]*>|\$[^$\r\n]+\$|%(?:[0-9.+\-]*(?:I64|I32|ll|hh|[hl])?[sdiufg])?|\\[nr]|\r\n|[\r\n]")
numbers = re.compile(r"\d+(?:[.,]\d+)?")
masking = re.compile(protected.pattern + r"|\d+(?:[.,]\d+)?|\*")   # asterisks (*actions*) are protected one by one
signature = lambda s: protected.findall(s)
quantities = lambda s: sorted(numbers.findall(protected.sub("", s)))
hasText = lambda s: re.search(r"[^\W\d_]{2}", s) is not None

SMART = {"‘": "'", "’": "'", "‚": ",", "“": '"', "”": '"', "„": '"', "–": "-", "—": "-",
         "…": "...", " ": " ", " ": " ", "−": "-", "﻿": "", "‑": "-",
         "∗": "*", "⁎": "*", "٭": "*", "＊": "*", "✱": "*", "✻": "*",
         "′": "'", "″": '"', "‹": "'", "›": "'", "‐": "-", "‒": "-", "―": "-"}
def to_cp1252(s):
    """Map typographic characters to ASCII; refuse anything CP1252 cannot hold instead of writing '?'."""
    s = "".join(SMART.get(c, c) for c in s)
    for c in s:
        try: c.encode("cp1252")
        except UnicodeEncodeError: raise ValueError("not representable in CP1252: " + repr(c))
    return s

def encode(s): return tokenizer.convert_ids_to_tokens(tokenizer.encode(s))
def decode(r):
    text = tokenizer.decode(tokenizer.convert_tokens_to_ids(r.hypotheses[0]), skip_special_tokens=True)
    return re.sub(" *[♪♫♬] *", " ", text).strip()   # the model hallucinates music notes for short action phrases
def run(batch, beam=3):
    out = []
    for i in range(0, len(batch), 48):
        res = translator.translate_batch([encode(s) for s in batch[i:i + 48]], beam_size=beam, max_decoding_length=400, max_input_length=400)
        out += [decode(r) for r in res]
    return out

def split_units(text):
    """Return alternating [literal-separator, unit, ...]; units are single sentences without line breaks."""
    parts = re.split(r"(\r\n|[\r\n]|\\n)", text)
    units = []
    for i, part in enumerate(parts):
        if i % 2: units.append(part); continue
        pieces = re.split(r"(?<=[.!?])(\s+)(?=[^\s])", part)
        units += pieces
    return units  # even index = text, odd index = separator (whitespace/newline), mixed after split: handled by hasText

def mask(unit):
    saved = []
    def sub(m): saved.append(m.group()); return f"XQZ{len(saved) - 1}XQZ"
    return masking.sub(sub, unit), saved

def unmask(text, saved):
    for i, v in enumerate(saved):
        text, n = re.subn(r"X\s*Q\s*Z\s*" + r"\s*".join(str(i)) + r"\s*X\s*Q\s*Z", lambda _: v, text, flags=re.I)
        if n != 1: return None
    return None if "XQZ" in text.upper() else text

# Pass 1: gather unique translatable units.
records = json.loads(inventory.read_text(encoding="utf-8"))["noEnglishRecords"]
texts = sorted({r["text"] for r in records if hasText(protected.sub("", r["text"]))})
done = {}
if destination.exists():
    for line in destination.read_text(encoding="utf-8").splitlines():
        v = json.loads(line); done[v["Czech"]] = v
todo = [t for t in texts if t not in done]
unit_set = {}
for t in todo:
    for u in split_units(t):
        if hasText(protected.sub("", u)): unit_set[u] = None
print(f"{len(texts)} unique texts, {len(todo)} to do, {len(unit_set)} unique units", flush=True)
masked = {u: mask(u) for u in unit_set}
order = sorted(unit_set, key=lambda u: len(masked[u][0]))
started = time.time()
for off in range(0, len(order), 256):
    chunk = order[off:off + 256]
    for u, tr in zip(chunk, run([masked[u][0].strip() for u in chunk])):
        lead = u[:len(u) - len(u.lstrip())]; trail = u[len(u.rstrip()):]
        r = unmask(tr, masked[u][1])
        unit_set[u] = None if r is None else lead + r + trail
    print(f"units {min(off + 256, len(order))}/{len(order)} {time.time() - started:.0f}s", flush=True)

def segmented(u):
    """Fallback: keep every protected span verbatim and translate only the literal text between them."""
    spans = list(masking.finditer(u)); lits = []; p = 0
    for m in spans: lits.append(u[p:m.start()]); p = m.end()
    lits.append(u[p:])
    idx = [i for i, s in enumerate(lits) if hasText(s)]
    for i, tr in zip(idx, run([lits[i].strip() for i in idx], beam=2)):
        lits[i] = lits[i][:len(lits[i]) - len(lits[i].lstrip())] + tr + lits[i][len(lits[i].rstrip()):]
    return "".join(lit + (spans[i].group() if i < len(spans) else "") for i, lit in enumerate(lits))

failed = []
def valid(t, en):
    return (signature(t) == signature(en) and quantities(t) == quantities(en)
            and t.count("*") == en.count("*") and t.count("?") == en.count("?") and "XQZ" not in en.upper())
def attempt(make):
    try:
        en = to_cp1252(make())
        return en if valid(t_current, en) else None
    except ValueError:
        return None
with destination.open("a", encoding="utf-8") as out:
    for t in todo:
        t_current = t
        def first():
            pieces = []
            for u in split_units(t):
                if not hasText(protected.sub("", u)): pieces.append(u); continue
                v = unit_set.get(u)
                pieces.append(v if v is not None else segmented(u))
            return "".join(pieces)
        # Number words/digits drift or an unmappable character: fall back to a fully segmented pass before giving up.
        en = attempt(first) or attempt(lambda: "".join(u if not hasText(protected.sub("", u)) else segmented(u) for u in split_units(t)))
        if en is None: failed.append(t); continue
        out.write(json.dumps({"Czech": t, "English": en, "Method": "draft-mt"}, ensure_ascii=False) + chr(10))
print(f"done; {len(failed)} texts failed the placeholder/number/asterisk/question-mark contract and were not written", flush=True)
if failed: pathlib.Path(str(destination) + ".failed.json").write_text(json.dumps(failed, ensure_ascii=False, indent=1), encoding="utf-8")
