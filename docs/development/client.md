# Game client

The client is the original C++ code modernized to CMake, bgfx (renderer) and SDL3, built with MSVC
for 32-bit Windows by default (an x64 MSVC build also exists; see Build below); a Linux build with
clang also exists. Source is in `Client/`, shared engine
libraries in `Lib/Own/`, and the runtime folder with all assets is `Game/`.

## Build

| Command | Result |
|---|---|
| `.\Client\build.ps1 -Deploy` | Release MSVC x86 build, copies `TClient.exe` into `Game\` |
| `.\Client\build.ps1` | Same build into `build\msvc-x86\bin\`, no copy |
| `.\Client\build.ps1 -Preset msvc-x64` | Release MSVC x64 build into `build\msvc-x64\bin\` (warning-free; see below) |
| `.\Client\build.ps1 -Preset clang-x64` | 64-bit clang-cl build (needs the VS clang component) |
| `.\Client\build.ps1 -Clean -Deploy` | Full rebuild from scratch |
| `./Client/build-linux.sh` | Linux build into `~/build/tclient-linux/bin/` |

The 64-bit (`msvc-x64`) build compiles and links with 0 warnings, and the exe reaches the login screen
against the local stack (screenshot-verified 2026-12-11 and again 2026-12-15: window renders under bgfx
at hundreds of fps with the Name/Password box). Logging in and playing in the 64-bit build has not been
checked yet, so the x86 build remains the default for play (`-Deploy` with the default preset copies x86).

`build.ps1` finds Visual Studio through `vswhere`, enters its developer shell, then runs CMake and
Ninja. Requirements are in [Getting started](../setup/getting-started.md#prerequisites). A full
build is 647 steps. Both MSVC presets (x86 and x64) are free of compiler and linker warnings. Fix a new
warning at its cause; do not suppress it.

The TCML lexer and parser (`Lib/Own/TCML/TCML/TCML.l.cpp`, `TCML.cpp`, `TCML.cpp.h`) are generated and
committed; the build does not run flex or bison. Regenerate them after editing `TCML.l` or `TCML.y` with
[win_flex_bison 2.5.26](https://github.com/lexxmark/winflexbison/releases/tag/v2.5.26) (flex 2.6.4,
bison 3.8.2), from inside `Lib/Own/TCML/TCML`:

```powershell
win_flex -PTCML -o TCML.l.cpp TCML.l
win_bison --header=TCML.cpp.h -o TCML.cpp TCML.y
```

Rider can open `Client/` as a CMake project for editing and debugging, but still needs the Visual
Studio C++ toolchain installed; Rider does not ship a compiler.

## Run

```powershell
cd Game
.\TClient.exe 127.0.0.1 4816
```

The client runs as the normal user (manifest `asInvoker`, no UAC prompt). It needs no registry
writes, services or drivers; it writes only inside its own folder (`config.ini`, crash dumps next to
`TClient.exe`), so keep `Game\` in a user-writable location, not under Program Files. Without the
address and port it opens and closes immediately.

## config.ini

`Game\config.ini`, section `[Settings]`:

| Key | Tracked value | Meaning |
|---|---|---|
| `ScreenX` / `ScreenY` | 3440 / 1440 | Window size |
| `BGFXRenderer` | `D3D12` | `Auto`, `D3D11`, `D3D12`, `Vulkan` or `OpenGL`; falls back to `Auto` if unavailable |

The `TCLIENT_RENDERER` environment variable overrides the renderer for one run.

The client rewrites `config.ini` when it exits (for example the window size), so the tracked file
shows up as modified after playing. Don't commit those local changes. To hide them, run
`git update-index --skip-worktree Game/config.ini` once (undo with `--no-skip-worktree` before
changing the shared defaults).

## Game data files

- Large assets are in Git LFS; `Game\Data\Mesh\Character.TMH` must be about 146 MB.
- `Game\Tcd\*.tcd` are the client's data tables (strings, items, maps); `Game\TClientCmd.tif` is
  the compiled UI. `Game/GAME_FILES.md` lists what each file holds.
- Client data and server `*CHART` tables must agree. Changing an item or quest usually means a
  migration and a matching `.tcd` change. The [WEB item browser](../tools/web-item-browser.md) can
  show where they disagree.

## Client language

The client shows **English** text (`UNITEDKINGDOM`, TString ID 0, code page 1252). The Czech Gameforge text
that commit 19feb56 imported was replaced again by record ID, so the later data changes (Gor quests, new
NPCs, extra TString IDs) stay in place. English comes from the pre-19feb56 charts (RageZone/Araz text,
accepted as display text, not publisher-verified). Old text that is German, Italian, Korean mojibake or clearly belongs to
different content (same ID, different meaning; 1,244 records, listed in `Gameforge/localization/restore-mismatches.json`) is not
restored. All 10,468 records without usable English (charts and the 242 `TClientCmd.tif` captions that were German, Italian or Czech) carry a draft in `Gameforge/localization/client-drafts.json`: `draft-mt` (local OPUS-MT cs-en, 4,107),
`draft-hand` (hand-written by the agent, not human-reviewed, 3,433, including 1,103 records from 469 distinct texts lightly edited under issue #36 PR A and B (a further 761 machine drafts of that pass are `draft-auto` rule lines: 306 TInfo template labels, 455 chart item names): all chart/UI text and the quests with `TQUESTCHART.bLevel` 0-140, list in `Gameforge/localization/quest-levels.json`, terms in `Tools/TStringExport/english-review/glossary.txt`; quests that are only in the client are issue #38) or `draft-auto` (English already used for the same Czech text, kept proper names and
name-based rules and those 761 rule lines, 2,928). Czech is retired; there is no language pack.

Tool-verified and checked by the user in the real client on 2026-12-06 (overall look, not line by line): charts and the compiled UI keep every non-text byte of the previous files,
every draft keeps placeholders, numbers, line breaks and the counts of `?`, `*` and `%`, all text is plain CP1252, and a scan finds
no Czech-only letters, UTF-16 text, or Czech/German/Italian/Korean captions in the charts and `TClientCmd.tif`. The scan cannot prove
that every English word is right: quest dialogue is raw machine translation, and a few Czech place names inside it were replaced
by a short word list. Workflow and tools: `Tools/TStringExport/README.md`.
