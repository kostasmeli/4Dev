#!/usr/bin/env bash
# Rebuilds the English client files from committed material only (no machine translation needed) and compares them with Game/.
#
# Usage: Tools/TStringExport/reproduce-english-client.sh <base-commit> <new-output-dir>
#   base-commit  the commit that still has the Czech charts (5886e899a12014310a1ed5f078fb6fb89f8d96c2, the tip of main before the English change)
#   output dir   must not exist; receives english-src, head, restored, final and inventory.json
# Needs: git + git-lfs (the LFS objects of 19feb56^ and the base commit), dotnet, node (native TypeScript), python.
set -euo pipefail
BASE=${1:?base commit}; OUT=${2:?new output directory}
[ -e "$OUT" ] && { echo "Choose a new output directory." >&2; exit 2; }
cd "$(git rev-parse --show-toplevel)"
T="dotnet run --project Tools/TStringExport -c Release --"
mkdir -p "$OUT/english-src" "$OUT/head"
extract() {  # <revision> <directory>
  for f in $(git ls-tree -r --name-only "$1" -- Game/Tcd Game/TQuest.mpq); do
    mkdir -p "$(dirname "$2/${f#Game/}")"; git show "$1:$f" > "$2/${f#Game/}"
  done
  git show "$1:Game/TClientCmd.tif" | git lfs smudge > "$2/TClientCmd.tif"
}
extract '19feb56^' "$OUT/english-src"   # the English charts before the Czech import
extract "$BASE" "$OUT/head"             # the Czech charts that get their text replaced
$T --restore-english "$OUT/english-src" "$OUT/head" "$OUT/restored"
node Tools/TStringExport/restore-ui-english.ts "$OUT/english-src/TClientCmd.tif" "$OUT/head/TClientCmd.tif" "$OUT/restored/TClientCmd.tif" "$OUT/restored/ui-report.json"
python Tools/TStringExport/merge-ui-inventory.py "$OUT/restored" "$OUT/restored/ui-report.json" "$OUT/restored/TClientCmd.tif" "$OUT/inventory.json"
# The committed drafts are the plan: every record without English source with its text.
$T --apply-english-drafts "$OUT/inventory.json" Gameforge/localization/client-drafts.json "$OUT/restored" "$OUT/head" "$OUT/final" "$OUT/client-drafts.rewritten.json"
rm -f "$OUT/final/TClientCmd.tif"
node Tools/TStringExport/apply-ui-drafts.ts "$OUT/restored/TClientCmd.tif" Gameforge/localization/client-drafts.json "$OUT/final/TClientCmd.tif" "$OUT/ui-drafts-report.json"
$T --verify-english "$OUT/head" "$OUT/final" "$OUT/verify-report.json" Tools/TStringExport/english-review/allowed-names.txt
# Same bytes as the working tree?
status=0
for f in $(cd "$OUT/final" && find . -type f ! -name '*.json' | sed 's|^\./||'); do
  cmp -s "$OUT/final/$f" "Game/$f" || { echo "DIFFERS from Game/$f"; status=1; }
done
[ $status -eq 0 ] && echo "Reproduced: every file in $OUT/final is byte-identical to Game/."
exit $status
