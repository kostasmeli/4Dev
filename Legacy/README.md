# Legacy

Reference-only C++ code. Nothing here is built or maintained. The project files point at paths that no
longer exist (for example the removed DirectX SDK), so they do not build and are not to be fixed.
Kept to read the original behaviour. Background: [legacy RageZone package](../docs/architecture/legacy-ragezone.md).

| Folder | What it was | Replacement |
|---|---|---|
| `TLauncher` | MFC launcher; source of `Game/4Story.exe`. Reference for the patch protocol. | `Tools/TLauncher.Wpf`, `Tools/TLauncher.Core`, `Tools/TLauncher.Net`; server side `Servers/TPatchSvr.Net` |
| `Happy` | MFC operator console for TControlSvr | `Tools/Happy.Rust` |
| `TCMLParser` | Compiler from UI text to `TClientCmd.tif` | None as a compiler: `Tools/TifDedupe` and `Tools/UiEditor` edit/rewrite the compiled `.tif` instead (the reader is `Lib/Own/TCML`) |
| `TLogSvr` | UDP log sink service | None (the .NET servers log themselves) |
| `TachyonControl` | Standalone UI-control library | None (unused) |
