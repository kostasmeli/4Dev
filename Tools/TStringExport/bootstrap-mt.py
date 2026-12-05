"""Download the official OPUS-MT weights and convert them for local CPU inference.

Usage: bootstrap-mt.py <root> [<repo> <target-dir-name> [<revision>]]
Default (no repo): the en->cs model used by the forward pass, latest revision as before. For the cs->en model used by the English
restore (Helsinki-NLP/opus-mt-cs-en) the revision defaults to the pinned commit and the downloaded weights must match the SHA-256
recorded in Tools/TStringExport/README.md, otherwise nothing is converted.
"""
import hashlib, json, pathlib, sys, urllib.request
from huggingface_hub import snapshot_download
from ctranslate2.converters import TransformersConverter

# repo -> (pinned revision, SHA-256 of pytorch_model.bin)
PINNED = {"Helsinki-NLP/opus-mt-cs-en": ("577d2053d249b476aefec9524a37ec945ccbd331", "a361e8c556e606a3aa29a0fceba605aa483247c127638c2e0956a6f78eb58bbb")}

sys.stdout.reconfigure(encoding="utf-8")
root = pathlib.Path(sys.argv[1]).resolve()
repo = sys.argv[2] if len(sys.argv) > 2 else "Helsinki-NLP/opus-mt-tc-big-en-ces_slk"
name = sys.argv[3] if len(sys.argv) > 3 else "opus-en-cs-int8"
legacy = name == "opus-en-cs-int8"
metadata = json.load(urllib.request.urlopen("https://huggingface.co/api/models/" + repo))
pinned_revision, pinned_sha = PINNED.get(repo, (None, None))
revision = sys.argv[4] if len(sys.argv) > 4 else pinned_revision or metadata["sha"]
print("Downloading", repo, revision, flush=True)
source = snapshot_download(repo, revision=revision, local_dir=root / ("mt-source" if legacy else "mt-source-" + name),
                           local_dir_use_symlinks=False,
                           allow_patterns=["*.json", "*.spm", "*.safetensors", "README.md"] + ([] if legacy else ["pytorch_model.bin"]))
if pinned_sha and revision == pinned_revision:
    digest = hashlib.sha256((pathlib.Path(source) / "pytorch_model.bin").read_bytes()).hexdigest()
    if digest != pinned_sha: raise SystemExit(f"pytorch_model.bin SHA-256 {digest} does not match the pinned {pinned_sha}; not converting.")
target = root / name
if not (target / "model.bin").exists():
    print("Converting to local int8 CPU model", flush=True)
    TransformersConverter(source).convert(str(target), quantization="int8")
(root / ("mt-model.json" if legacy else "mt-model-" + name + ".json")).write_text(json.dumps({"Model": repo, "Revision": revision,
    "License": (metadata.get("cardData") or {}).get("license") or ("CC-BY-4.0" if legacy else "see model card"), "Source": str(source), "Converted": str(target),
    "Attribution": "Jörg Tiedemann and Santhosh Thottingal, OPUS-MT, EAMT 2020; Helsinki-NLP"}, indent=2), encoding="utf-8")
print("Ready:", target, flush=True)
