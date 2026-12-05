# TString export

Exports the Czech text table from a locally installed 4Story client without modifying either
installation. Reads MFC CArchive CString lengths, UTF-16 markers and the nation's Windows code
page. Keeps duplicate records in their original order; the game uses the final occurrence of an ID.

```powershell
dotnet run --project Tools/TStringExport -- --self-test
dotnet run --project Tools/TStringExport -- 'C:\Program Files (x86)\4Story' Game/Tcd/TString.tcd .runtime/localization/gameforge-cs
```

Choose a new output folder on each run. It contains verified original copies, UTF-8 JSON exports,
checksums and a comparison against our current table. Keep these generated donor assets local in
the ignored `.runtime/` folder.

The ID comparison is diagnostic. Matching IDs or printf arguments do not prove matching meanings
between different game versions. Item names, quests and UI labels can live outside TString.tcd.

The reviewed `czech-map.json` is tied to SHA-256 fingerprints of our original English table and
the installed Czech donor. It maps the shifted blocks and explicitly handles later rearrangements
and custom gameplay messages. Technical paths, URLs, format-only fields and GM commands remain
unchanged. The merge validates every printf argument and retains the original record IDs/order.

```powershell
# Use the ORIGINAL English table from the backup after Czech has been deployed.
dotnet run --project Tools/TStringExport -- --merge Game/Tcd/TString.tcd 'C:\Program Files (x86)\4Story\Tcd\TString.tcd' Tools/TStringExport/czech-map.json .runtime/localization/czech-ready
node Tools/TStringExport/localize-ui.ts Game/TClientCmd.tif .runtime/localization/czech-ready/ui-dictionary.json .runtime/localization/czech-ready/TClientCmd.tif .runtime/localization/czech-ready/ui-report.json
```

`localize-ui.ts` uses the existing UI editor codec. It requires Node with native TypeScript support,
translates unambiguous matching captions/tooltips into CP1250, and verifies every non-text field.
It leaves image resources, component IDs, dimensions, commands, shared lists and fonts intact.

Both tools stage new files and reports, without overwriting an existing output or deploying them.
Before copying the staged files into `Game`, close the client, back up `TString.tcd`,
`TClientCmd.tif`, `TStringCF.tcd`, `config.ini` and `TClient.exe`, and verify their hashes. Retain
the reports beside that backup. The Gameforge installation is only read.

For the full menu pass, first convert the donor UI with `Tools/TifDedupe/tif-dedupe.mjs`, then use
`ui-donor.ts original-English.tif donor-v2.tif report.json` to compare the same frame/control IDs.
`prepare-ui.ts report.json TString-dictionary.json NEW-directory` resolves unambiguous translations,
applies the reviewed `ui-overrides.json`, and reports remaining strings. Pass its dictionary to
`localize-ui.ts`. Generate from the original English UI, not a previously localized file.

`prepare-ui.ts` also generates `CzechUiText.inc` for the explicit `CTChart::Localize` call sites.
Copy it into `Lib/Own/TChart/TChart/` and rebuild the client. The checked-in generated include lets
normal builds run without a donor installation or Node. Its byte escapes preserve CP1250 independently
of the compiler's source encoding. The helper only applies to fixed UI text and retains English
when another nation is selected; player names, chat, commands and network data do not pass through it.

The menu deployment covers the compiled UI and fixed client captions, including custom game options,
keyboard descriptions, companion controls and security-code menus. It also changes text fields in
`TDynamicH`, `THelp`, `TMenuItem`, `TAuctionTree`, `TCountryInfo`, `TClassInfo` and `TRaceInfo`.
Their IDs, counts and every non-text byte were verified unchanged; only CString lengths/text changed.
Restart an already running game to reload these charts.

Runtime captions and messages have a separate reviewed dictionary in `runtime-overrides.json`.
`prepare-ui.ts` checks `CTChart::Localize` calls in every client `.cpp`, validates format arguments and
generates CP1250 literals. Runtime overrides do not replace context-specific captions in the binary UI.
`audit-ui.ts Game/TClientCmd.tif NEW-report.json` inventories all frames, controls and command references,
checks a byte-identical round trip, and finds literal-caption dispatch and mismatched hit-test/visibility
controls. An unmatched resource command is a review item: constructors and manual handlers can replace it.

From a Visual Studio developer shell, run `python Tools/GameforgeReference/test_quest_execution.py`,
`test_quest_buttons.py` and `test_ui_actions.py` (in the same directory) for native regression checks.
They compile the actual client handler bodies with recording UI/session fixtures. They do not launch
the graphical game or modify gameplay data; they do not establish a graphical playthrough.

## Item, NPC and quest content

The content pass keeps our original charts and replaces text spans only. It supports both quest-file
versions, both skill layouts, legacy NPC maps and the NPC name index. Every output is parsed again;
removing all text spans from the old/new files must leave identical bytes. This checks IDs, statistics,
positions, counts, quest terms/rewards and all other binary data. Placeholder/quantity contracts and
Windows-1250 encoding are checked separately. Never copy a complete retail gameplay table over ours.

Prepare from the **original English content backup**, including the port markers in `Tcd/*.applied`.
The tool rejects already localized items. The first pass uses matching Gameforge translations and
unambiguous translation memory. Reviewed custom names, NPC roles, titles and patterns are in
`content-overrides.json`, `reviewed-names.tsv`, `dialog-overrides.json` and `legacy-npc.tsv`. Legacy Korean names use canonical
NPC IDs where possible, translated roles/objects and Latin romanization for unmapped personal names.

```powershell
dotnet run --project Tools/TStringExport -c Release -- --prepare-content ENGLISH-BACKUP/Game 'C:/Program Files (x86)/4Story' NEW-PLAN
python Tools/TStringExport/bootstrap-mt.py .runtime/localization
python Tools/TStringExport/translate-content.py NEW-PLAN .runtime/localization TRANSLATIONS.jsonl
python Tools/TStringExport/translate-content.py NEW-PLAN .runtime/localization TRANSLATIONS.jsonl --sentences
dotnet run --project Tools/TStringExport -c Release -- --apply-content NEW-PLAN/plan.json TRANSLATIONS.jsonl NEW-OUTPUT
```

The optional Python translation step runs **locally**. Use a dedicated virtual environment,
`requirements-local-mt.txt`, and CPU PyTorch from `https://download.pytorch.org/whl/cpu` (validated with
PyTorch 2.14.1+cpu). No game text is sent to an online translation service. The sentence pass retains
every sentence instead of allowing a sentence model to shorten a whole dialogue. JSONL caches are
resumable; keep them with `plan.json`, the model revision and output reports for later language edits.
Source hashes must still match at apply/deployment time. Stage first, verify a backup, then deploy.

Missing older dialogue uses [Helsinki-NLP OPUS-MT English–Czech/Slovak](https://huggingface.co/Helsinki-NLP/opus-mt-tc-big-en-ces_slk),
target `>>ces<<`, converted to int8 with CTranslate2. This is an automatic draft where no original Czech
translation exists; binary/placeholder verification does not replace editorial language review.
Attribution: Jörg Tiedemann and Santhosh Thottingal, [OPUS-MT — Building open translation services for
the World](https://aclanthology.org/2020.eamt-1.61/), EAMT 2020; Helsinki-NLP. Model license: CC-BY-4.0.

`--self-test` also exercises long/Unicode CString fields, quest terms/rewards, malformed archives,
legacy NPC encodings and rejected placeholder/quantity changes. Generated model files, caches,
backups and diagnostics stay in the ignored `.runtime/` directory.

## Restoring English text (reverse of the Czech pass)

`--restore-english <englishDir> <currentDir> <newOutDir>` writes English text from an older chart set
(directories holding `Tcd/` and `TQuest.mpq`, e.g. `git show 19feb56^:Game/...`) into the CURRENT charts by
record/field ID, as CP1252. Same safety checks as `--apply-content` (round trips, masked non-text bytes,
identities, read-back, 1536-byte quest limit). Records are left untouched and listed in `inventory.json`
when there is no English source, the English is empty or untranslated Korean, or placeholders/printf
arguments differ. `TString.tcd` becomes nation `UNITEDKINGDOM`; Czech text kept for later translation is
stored as UTF-16 when CP1252 cannot encode it. `--text-diff <name> <before> <after>` lists text changes between
two versions of one chart. `restore-ui-english.ts english.tif current.tif new.tif report.json` does the same for
`TClientCmd.tif` captions/tooltips, matched by control path.

### English drafts for records with no English source (Czech to English)

`inventory.json` (from `--restore-english` plus `merge-ui-inventory.py`) lists every record that has no usable English
text. They get a draft in four steps; run them in order, each into a new folder:

```powershell
# 1. Environment (once): venv, pinned model, converted int8 model
python -m venv .runtime/localization/mt-venv   # pip install ctranslate2==4.8.4 transformers==4.57.6 sentencepiece==0.2.2 sacremoses==0.2.0 huggingface_hub; torch from https://download.pytorch.org/whl/cpu
$py = '.runtime/localization/mt-venv/Scripts/python'
& $py -I Tools/TStringExport/bootstrap-mt.py .runtime/localization/mt Helsinki-NLP/opus-mt-cs-en opus-cs-en-int8   # pinned revision, SHA-256 checked
# 2. Inputs: english-src = the charts of 19feb56^ (git show 19feb56^:Game/<path>), head = the Czech charts of the base commit; both with
#    Tcd/*.tcd, TQuest.mpq and TClientCmd.tif (LFS: git show REV:Game/TClientCmd.tif | git lfs smudge).  See reproduce-english-client.sh.
dotnet run --project Tools/TStringExport -c Release -- --restore-english english-src head restored
node Tools/TStringExport/restore-ui-english.ts english-src/TClientCmd.tif head/TClientCmd.tif restored/TClientCmd.tif restored/ui-report.json
python Tools/TStringExport/merge-ui-inventory.py restored restored/ui-report.json restored/TClientCmd.tif inventory.json
# 3. Machine translation of every record without English (resumable cache)
& $py -I Tools/TStringExport/translate-to-english.py inventory.json .runtime/localization/mt/opus-cs-en-int8 mt-cs-en.jsonl
# 4. Translation memory and helper inputs
dotnet run --project Tools/TStringExport -c Release -- --tm-export head restored tm.json            # Czech/English pairs of the restored fields
dotnet run --project Tools/TStringExport -c Release -- --dump-text TCharTitle.tcd english-src/Tcd/TCharTitle.tcd > title-dump.txt
python Tools/TStringExport/db-names-from-migration.py 062_english_display_names.sql db-names.json   # optional, see below
# 5. Plan, apply, verify
python Tools/TStringExport/english-drafts-plan.py inventory.json mt-cs-en.jsonl tm.json Tools/TStringExport/english-review title-dump.txt drafts-plan.json db-names.json
dotnet run --project Tools/TStringExport -c Release -- --apply-english-drafts inventory.json drafts-plan.json restored head final Gameforge/localization/client-drafts.json
node Tools/TStringExport/apply-ui-drafts.ts restored/TClientCmd.tif drafts-plan.json final/TClientCmd.tif ui-drafts-report.json   # delete final/TClientCmd.tif first
dotnet run --project Tools/TStringExport -c Release -- --verify-english head final report.json Tools/TStringExport/english-review/allowed-names.txt
```

**Reproduce `Game/` from committed material** (no model, no network): `Tools/TStringExport/reproduce-english-client.sh
5886e899a12014310a1ed5f078fb6fb89f8d96c2 .runtime/localization/repro` extracts the two chart sets from git, runs
`--restore-english`, `restore-ui-english.ts`, `merge-ui-inventory.py`, `--apply-english-drafts` with the committed
`Gameforge/localization/client-drafts.json` as the plan, `apply-ui-drafts.ts` and `--verify-english`, then compares every output
file with `Game/` byte for byte. `db-names-from-migration.py` reads migration 062 (`Database/migrations/062_english_display_names.sql`,
on branch `fix/english-db-names` / PR #35 until it is merged into main) into the optional `db-names.json` of step 4; the committed
drafts already contain its result (`via: migration-062`).

- Model: [Helsinki-NLP/opus-mt-cs-en](https://huggingface.co/Helsinki-NLP/opus-mt-cs-en), revision
  `577d2053d249b476aefec9524a37ec945ccbd331` (Apache-2.0; the official repository only ships `pytorch_model.bin`).
  SHA-256: `pytorch_model.bin` `a361e8c556e606a3aa29a0fceba605aa483247c127638c2e0956a6f78eb58bbb`, converted int8
  `model.bin` `de0245799748891da6b91844552a450a066b0bda8296119cb29a812a63643fd3` (ctranslate2 4.8.4, torch 2.15.0+cpu,
  transformers 4.57.6). Everything runs locally; no game text leaves the machine. Keep the venv and model in `.runtime/`.
  Attribution: Jörg Tiedemann and Santhosh Thottingal, OPUS-MT, EAMT 2020; Helsinki-NLP.
- `translate-to-english.py` protects placeholders, numbers and the engine tokens with the same contract as the forward pass
  (`ContentContract`), translates sentence by sentence and falls back to translating only the text between protected spans.
  Texts that still break the contract are not written and are reported (they were translated by hand).
- `english-review/strings.txt` (TString ID | English) and `names.txt` (Czech text | English) hold the hand-written English.
  `english-drafts-plan.py` picks, per record, hand text > migration 062 DB names (optional `db-names.json`) > proper names kept
  as-is > English already used for the same Czech text in the restored charts > rule-adjusted MT > raw MT, and records the
  source (`draft-hand` | `draft-mt`) and `via` for each entry. `--apply-english-drafts` checks the contract again, writes
  strict CP1252 only and runs the same non-text, identity and read-back checks as the other passes.
- Editorial pass (issue #36 PR A and B): 1,864 `draft-mt` records were lightly edited (PR A: 1,456; PR B: 408 more (319 hand, 89 item-chart) for quests of level 31-140) - 1,103 `draft-hand`/`editorial-36` records from 469 distinct hand-edited texts, 306 `draft-auto`/`rule:editorial-36-label` fixed TInfo template lines, 455 `draft-auto`/`rule:editorial-36-item-chart` item-name lines taken from the item charts: every non-quest chart/UI draft (TInfo, TString, TClientCmd) and the quest drafts of quests whose `TQUESTCHART.bLevel` is 0-140 (`Gameforge/localization/quest-levels.json`, 747 quest IDs + levels, read from `TGame_gsp`). Quests without a `TQUESTCHART` row (client-only) are untouched (issue #38). Lines that already read acceptably stay `draft-mt`. Terms: `english-review/glossary.txt`. **`client-drafts.json` is the master for editorial entries**: `english-drafts-plan.py` (optional 8th argument, default `Gameforge/localization/client-drafts.json`) copies every `editorial-36`/`rule:editorial-36*` entry over the regenerated plan, so regenerating the plan never reverts them. Steps 3-5 are the *generation* path and are only exactly repeatable with the original machine-translation cache and translation-memory file used for the committed drafts (that `tm.json`, about 18.8 MB, is not committed): a fresh `--tm-export` of the current restore differs from it (it lacks about 1,200 older pairs that the restore safeguards now route to drafts and has about 500 others), which changes 36 machine-draft quest records (e.g. `quest:10511/1`) and makes `--apply-english-drafts` stop on a `?`-count check. The reproducible path is `reproduce-english-client.sh`, which uses the committed `client-drafts.json` itself as the plan and rebuilds `Game/` byte for byte.
- `--verify-english` compares final charts with the previous (Czech) ones: identical non-text bytes and identities, unchanged
  placeholders and `%` counts, and a list of any field that still shows Czech-only letters or UTF-16 text. It also runs
  `verify-ui-english.ts` on `TClientCmd.tif` (structure identical to the previous UI; no Czech, German, Italian or Korean
  captions). The scan looks for Czech-only letters and a short list of foreign words; it is not a language detector, so
  English quality still needs a reader. The last run on `Game/` found nothing; 173 chart fields and 0 captions have other non-ASCII
  characters (typographic quotes, accented names such as Géronimo).
- `client-drafts.json` is a JSON array with one object per line (file, id, field, original, english, `source`
  `draft-mt` | `draft-hand` | `draft-auto`, `via`, optional `reason: "restore-mismatch"` and `waive`). `draft-auto` marks
  text taken from the restored English for the same Czech text, kept proper names and rules; `draft-hand` is hand-written.
- Restore safeguards: old text is not used when it is German/Italian/Korean mojibake (also split by spaces or `%`), the same
  Czech bytes, or belongs to other content (different `%` count, length ratio above 3 for texts of 40+ characters, or no shared
  capitalised name in long texts: `restore-mismatch`, see `Gameforge/localization/restore-mismatches.json`). Such records get
  an MT or hand draft from the current Czech. The translation memory is built only from restored pairs and leaves out quest lines
  /3, /6 and /7. Contract waivers (only printf arguments must match) exist for four TString.tcd records; `--apply-english-drafts`
  rejects a waiver anywhere else and any change in the number of `?`, `*` or `%`.
- `TClientCmd.tif`: `restore-ui-english.ts` (old English captions; German/Italian frames and Czech old text are routed to drafts),
  `apply-ui-drafts.ts` (drafts, strict CP1252, structure verified) and `verify-ui-english.ts`. The 242 UI drafts are in the plan
  with `file: "TClientCmd.tif"` and `field: "<control path>:<text|tooltip>"`.
- `bootstrap-mt.py` takes `<root> <repo> <dir-name> [revision]`; the cs-en model defaults to the pinned revision and refuses to
  convert weights whose SHA-256 differs from the one above.
