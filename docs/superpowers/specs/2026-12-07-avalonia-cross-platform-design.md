# PSA Scan — Cross-platform UI (Avalonia) — short design

Status: draft for Alan's approval · 2026-12-07 · roadmap item 13

## Intent
Run PSA Scan on Windows, Linux and macOS from one set of screens, before the J2534
build, while there are only four screens to move. Users see the same app they see today.

## Approaches
| | Approach | Trade-off |
|---|---|---|
| **Chosen (Alan)** | Replace the WPF shell with Avalonia | One UI for all OSes (and Android later); rebuild 4 pages once |
| Rejected | Keep WPF + add Avalonia | Every feature built twice |
| Rejected | Stay Windows-only for now | Linux/macOS users wait; the move only gets bigger |

## Design
- **Replace** `src/PsaScan.App` (WPF + WPF-UI) with an Avalonia 11 app targeting
  `net8.0`. Same pages and layout: Vehicle, Faults, Log, Settings, plus the sidebar with
  greyed-out Live data / Coding / Service and the green/grey adapter chip. Avalonia's
  built-in **Fluent theme**, light/dark following the OS, with a toggle in Settings.
- **No changes to Core or Presentation.** The view-models already have no WPF types. The
  App supplies the same injected services:
  - file saver: Avalonia's save dialog, UTF-8 with BOM, false on cancel;
  - confirm: a small Yes/No dialog window;
  - dispatch: `Dispatcher.UIThread.Invoke`;
  - port list: `SerialPort.GetPortNames()`, which gives `COMx` on Windows, `/dev/ttyUSB*`
    and `/dev/ttyACM*` on Linux, `/dev/tty.*` on macOS.
- **The unhandled-error safety net** is kept: a plain-English message box, marked as
  handled, guarded against a flood of repeated pop-ups.
- **Testing:** unlike WPF, Avalonia builds and runs on Linux. That means:
  - the App now compiles in this workspace;
  - a new `tests/PsaScan.App.Tests` uses **Avalonia.Headless** to open each page against
    the demo recording, check that the bindings resolve, and run Scan all to check the
    rows show up.
- **CI/releases:** build and test on Linux; publish self-contained single-file builds for
  **win-x64, linux-x64, osx-arm64 and osx-x64**. A published release gets all four zips
  attached, each with `data/` beside the executable. The Windows build keeps
  `PsaScan.exe`.
- **README:** platform notes:
  - macOS: the app is unsigned, so right-click → Open the first time;
  - Linux: the user must be in the `dialout` group to use serial adapters;
  - J2534 is Windows-only for now (roadmap item 14 covers the alternatives).

## Non-goals
New features; SocketCAN; J2534; Android; signing or notarising builds.

## Anti-goals
The look or behaviour changing for Windows users beyond toolkit differences; any change to
the scanning or safety logic.

## Left to the builder
Exact Avalonia package versions; how the pages are structured in XAML; how the dialog is
implemented; the CI matrix layout.
