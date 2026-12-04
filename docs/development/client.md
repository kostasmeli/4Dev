# Game client

The client is the original C++ code modernized to CMake, bgfx (renderer) and SDL3, built with MSVC
for 32-bit Windows; a Linux build with clang also exists. Source is in `Client/`, shared engine
libraries in `Lib/Own/`, and the runtime folder with all assets is `Game/`.

## Build

| Command | Result |
|---|---|
| `.\Client\build.ps1 -Deploy` | Release MSVC x86 build, copies `TClient.exe` into `Game\` |
| `.\Client\build.ps1` | Same build into `build\msvc-x86\bin\`, no copy |
| `.\Client\build.ps1 -Preset clang-x64` | 64-bit clang-cl build (needs the VS clang component) |
| `.\Client\build.ps1 -Clean -Deploy` | Full rebuild from scratch |
| `./Client/build-linux.sh` | Linux build into `~/build/tclient-linux/bin/` |

`build.ps1` finds Visual Studio through `vswhere`, enters its developer shell, then runs CMake and
Ninja. Requirements are in [Getting started](../setup/getting-started.md#prerequisites). A full
build is 647 steps and prints many legacy warnings (C4996, C4267); they are not errors.

Rider can open `Client/` as a CMake project for editing and debugging, but still needs the Visual
Studio C++ toolchain installed; Rider does not ship a compiler.

## Run

```powershell
cd Game
.\TClient.exe 127.0.0.1 4816
```

The client asks for administrator rights. Without the address and port it opens and closes
immediately.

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
