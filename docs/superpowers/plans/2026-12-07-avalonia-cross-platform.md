# PSA Scan — Cross-platform UI (Avalonia) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace the Windows-only WPF shell with an Avalonia app that runs on Windows, Linux and macOS, with the same pages, headless UI tests, and four-platform release builds.

**Architecture:** `src/PsaScan.App` becomes an Avalonia 11 app on `net8.0`, using the existing Core and Presentation view-models. A new `tests/PsaScan.App.Tests` uses Avalonia.Headless, which lets the UI compile and be tested on Linux. CI publishes win-x64, linux-x64, osx-arm64 and osx-x64.

**Tech Stack:** .NET 8, Avalonia 11 (latest 11.x stable), Avalonia.Themes.Fluent, Avalonia.Headless.XUnit, CommunityToolkit.Mvvm, xUnit, FluentAssertions 7.2.0.

**Spec:** `docs/superpowers/specs/2026-12-07-avalonia-cross-platform-design.md` (roadmap: `docs/superpowers/specs/2026-12-03-psa-scan-design.md` items 13–15)

## Global Constraints

- No changes to Core behaviour. In Presentation, the ONLY allowed change is the confirm delegate becoming async (Task 1, Ruling A1).
- No write services anywhere. Clearing faults stays behind a confirmation.
- The look matches the existing WPF app and `docs` mockups: sidebar order Vehicle, Faults, Live data, Coding, Service, Log, Settings. Live data, Coding and Service are disabled with the tooltip "Coming in a later version". The adapter chip shows green "Connected – {Description}" or grey "Not connected". Fluent theme, light/dark following the OS, with a toggle in Settings.
- All user-facing text in plain English. Product name "PSA Scan". The Windows executable is still named `PsaScan.exe`; on Linux and macOS it is `PsaScan`.
- `data/` is copied beside the executable in build and publish output, and is NOT bundled into the single file.
- Saved files are UTF-8 with BOM. Saving returns false on cancel and throws on a write failure (as documented on `IFileSaver`).
- `TreatWarningsAsErrors` stays on. The whole solution must build and test on Linux: `dotnet build PsaScan.sln && dotnet test PsaScan.sln`.
- Commit messages end with:
  `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`
  `Claude-Session: https://claude.ai/code/session_01YWuUH6SKu6pyRhESeMHRdj`

**Ruling A1:** Avalonia has no synchronous modal dialog. So the confirm delegate changes from `Func<string,bool>` to `Func<string, Task<bool>>` in `FaultsViewModel`, and its callers await it. Existing Presentation tests are updated to pass `s => Task.FromResult(true/false)`. Behaviour is unchanged.

## Review Focus

1. **Silent binding failures:** a wrong binding path in Avalonia only logs a warning. *Test (Tasks 1–3):* each page test installs a log sink and asserts zero `Binding` errors after the page renders and after a simulator scan.
2. **Data folder on Linux/macOS:** paths are case-sensitive, and the folder must sit beside the executable. *Test (Task 1):* the composition root loads the database from `AppContext.BaseDirectory/data`. A test asserts it finds the B78 profile from the App test output, and the file names in `data/` match the case the code uses.
3. **No serial ports found** (Linux user not in `dialout`, or no adapter plugged in). *Test (Task 2):* with `listPorts` returning nothing, the Vehicle page shows the text "No serial ports found – plug in the adapter (Linux: add yourself to the dialout group)".
4. **Closing the window while connected:** *Test (Task 4):* closing the main window calls `ConnectionViewModel.CloseConnectionAsync()` and disposes the channel (a fake channel records the dispose).
5. **Dark theme legibility:** *Test (Task 3):* in dark theme, the status chip's foreground and background brushes resolve to theme resources rather than hard-coded light colours.

---

## File Structure

```
src/PsaScan.App/                       (replaced: WPF files deleted)
  PsaScan.App.csproj                   Avalonia WinExe, net8.0, AssemblyName PsaScan
  Program.cs                           Avalonia entry point (BuildAvaloniaApp)
  App.axaml / App.axaml.cs             theme + composition root
  CompositionRoot.cs                   builds the database, catalog, log, factory, view-models (testable)
  Services/AvaloniaFileSaver.cs        IFileSaver over StorageProvider
  Services/DialogService.cs            ConfirmAsync(string) → Task<bool>; ShowError(string)
  Converters/HexBytesConverter.cs      ported
  Views/MainWindow.axaml(.cs)          sidebar + chip + page host
  Views/VehiclePage.axaml(.cs)
  Views/FaultsPage.axaml(.cs)
  Views/LogPage.axaml(.cs)
  Views/SettingsPage.axaml(.cs)
  Views/ConfirmDialog.axaml(.cs)
tests/PsaScan.App.Tests/               Avalonia.Headless.XUnit
  TestAppBuilder.cs  BindingErrorSink.cs  *PageTests.cs
.github/workflows/ci.yml               Linux build/test + 4-RID publish + release attach
README.md                              platform notes
```

---

### Task 1: Avalonia shell, composition root, headless test harness

**Files:**
- Delete: every WPF file under `src/PsaScan.App/` (App.xaml*, MainWindow.xaml*, Views/*.xaml*, Services/WpfFileSaver.cs, the converter's WPF version)
- Create: the shell files above: `Program.cs`, `App.axaml(.cs)`, `CompositionRoot.cs`, `Services/*`, `Views/MainWindow.axaml(.cs)`, `Views/SettingsPage.axaml(.cs)`, `Views/ConfirmDialog.axaml(.cs)`, `Converters/HexBytesConverter.cs`
- Create: `tests/PsaScan.App.Tests/` (add to `PsaScan.sln`; copy `data/**` to output the same way Core.Tests does)
- Modify: `src/PsaScan.Presentation/FaultsViewModel.cs` and its tests (Ruling A1)

**Interfaces:**
- Produces:
  - `static class CompositionRoot { static ShellViewModel Build(string dataRoot, IFileSaver saver, Func<string, Task<bool>> confirm, Action<Action> dispatch, Func<IEnumerable<string>> listPorts, Func<ConnectionSettings, IDiagnosticChannel>? channelFactory = null); }`. The default factory is the same as the WPF one: Serial → `Elm327Channel(new SerialByteStream(port, baud))`; WiFi → `TcpByteStream`; Simulator → `SimulatorChannel` from `data/recordings/b78-demo.json`. Startup failures throw, and App shows them via `DialogService.ShowError` and shuts down.
  - `class DialogService { Task<bool> ConfirmAsync(string message); Task ShowErrorAsync(string message); }`. The error box is re-entrancy guarded: while one is open, further errors are only logged.
  - `MainWindow(ShellViewModel vm)`: the sidebar ListBox binds `NavItems` and `SelectedNav`, and the pages are shown by the selected title (the same approach as WPF).
  - Test helpers: `TestAppBuilder` ([assembly: AvaloniaTestApplication]); `BindingErrorSink : ILogSink` that collects `LogArea.Binding` warnings and errors, with `IReadOnlyList<string> Errors`.

- [ ] **Step 1:** Remove the WPF files and the WPF-UI package. Create the Avalonia project (`Avalonia`, `Avalonia.Desktop`, `Avalonia.Themes.Fluent`, `Avalonia.Fonts.Inter`; latest 11.x) with `AssemblyName` PsaScan, `OutputType` WinExe, `net8.0`, and the `data/**` copy items (`CopyToOutputDirectory`/`CopyToPublishDirectory` PreserveNewest, `ExcludeFromSingleFile` true). Apply Ruling A1 in Presentation and update its tests. Run `dotnet test tests/PsaScan.Presentation.Tests` → all pass.
- [ ] **Step 2: Failing headless tests** in `tests/PsaScan.App.Tests/MainWindowTests.cs`:

```csharp
[AvaloniaFact] public void MainWindow_ShowsSidebarInOrder()        // titles == Vehicle, Faults, Live data, Coding, Service, Log, Settings; last three of the middle disabled
[AvaloniaFact] public void MainWindow_ChipSaysNotConnected()       // chip TextBlock text == "Not connected"
[AvaloniaFact] public void MainWindow_HasNoBindingErrors()         // BindingErrorSink.Errors empty after window shown
[AvaloniaFact] public void Settings_ThemeToggle_SwitchesToDark()   // Application.Current.RequestedThemeVariant == ThemeVariant.Dark after toggle
[Fact] public void CompositionRoot_LoadsRealData()                 // Build(AppContext.BaseDirectory/data, …) → Connection.Vehicles contains "Citroën C4 Picasso II (B78)"
```
- [ ] **Step 3:** Run `dotnet test tests/PsaScan.App.Tests` → FAIL.
- [ ] **Step 4:** Implement the shell, composition root, services, Settings page (theme toggle: Light / Dark / Follow system) and confirm dialog. The chip follows the same rule as before: `IsConnected` → `Connected – {Channel.Description}`, green; otherwise "Not connected", grey. Its brushes come from theme resources (`SystemFillColorSuccessBrush`-style keys or your own `ThemeDictionaries`).
- [ ] **Step 5:** Run `dotnet build PsaScan.sln && dotnet test PsaScan.sln` → all pass, 0 warnings.
- [ ] **Step 6:** Commit `feat: Avalonia shell, composition root and headless test harness`.

### Task 2: Vehicle and Log pages

**Files:**
- Create: `Views/VehiclePage.axaml(.cs)`, `Views/LogPage.axaml(.cs)`
- Test: `tests/PsaScan.App.Tests/VehiclePageTests.cs`, `LogPageTests.cs`

**Interfaces:**
- Consumes: `ConnectionViewModel` (AdapterKind, PortName, AvailablePorts, BaudRate, BaudRates, Host, Port, ConnectCommand, DisconnectCommand, RunReliabilityTestCommand, Status, Vin, Vehicles, SelectedVehicle, CanSelectVehicle, ReliabilityReport) and `LogViewModel` (Entries, SaveCommand, Status). Read the VM source for the exact names; the WPF XAML from git history (`git show master:src/PsaScan.App/Views/VehiclePage.xaml`) is the layout reference.
- Produces: pages hosted by MainWindow.

- [ ] **Step 1: Failing tests:**

```csharp
[AvaloniaFact] public void Vehicle_SimulatorConnect_ShowsVinAndSelectsB78()  // pick Simulator, click Connect → VIN text not empty, vehicle combo shows B78, chip "Connected – Simulator"
[AvaloniaFact] public void Vehicle_NoPorts_ShowsHelpText()                    // listPorts → empty: page shows "No serial ports found – plug in the adapter (Linux: add yourself to the dialout group)"
[AvaloniaFact] public void Vehicle_SerialFieldsOnlyForSerial()                // Port + Speed visible for Serial, hidden for Simulator; Host/Port for Wi-Fi only
[AvaloniaFact] public void Log_ShowsTrafficAfterConnect()                     // after simulator connect, log list has ≥2 rows; first row contains "7E0" and "09 02"
[AvaloniaFact] public void VehicleAndLog_NoBindingErrors()                    // sink empty after connect + navigation
```
- [ ] **Step 2:** Run → FAIL. **Step 3:** Implement the pages. Add a computed `bool HasNoPorts` only in the View (code-behind or a converter), never in the VM. **Step 4:** Run `dotnet test PsaScan.sln` → PASS, 0 warnings.
- [ ] **Step 5:** Commit `feat: Avalonia vehicle and log pages`.

### Task 3: Faults page

**Files:**
- Create: `Views/FaultsPage.axaml(.cs)`
- Test: `tests/PsaScan.App.Tests/FaultsPageTests.cs`

**Interfaces:**
- Consumes: `FaultsViewModel` (Modules, ScanAllCommand, ClearSelectedCommand, ClearAllCommand, SaveReportCommand, CancelCommand, IsBusy, Status) and `ModuleRowViewModel` (Name, StatusText, FaultCount, Faults, IsUnverified, IsSelected); `ScannedFault` (Dtc.Code, Dtc.IsCurrent/IsStored/IsPending, Dtc.RawHex, Description).

- [ ] **Step 1: Failing tests** (simulator connect via the VM, then interact with the page):

```csharp
[AvaloniaFact] public void Faults_ScanAll_ShowsDemoResults()      // Engine "1 fault(s)" with P2463; BSI "No faults"; ABS / ESP "1 fault(s)" with C1A02; others "No response"
[AvaloniaFact] public void Faults_UnverifiedTagShown()            // each B78 row shows an "unverified" tag
[AvaloniaFact] public void Faults_ClearAll_DeclinedSendsNothing() // confirm returns false → traffic log has no "14 FF FF FF"
[AvaloniaFact] public void Faults_DarkTheme_ChipsUseThemeBrushes() // in Dark variant, status chip Foreground/Background are resolved from resources (not the light hex values)
[AvaloniaFact] public void Faults_NoBindingErrors()               // sink empty after scan + expanding a fault row
```
- [ ] **Step 2:** Run → FAIL. **Step 3:** Implement the page. Use a DataGrid (`Avalonia.Controls.DataGrid` package + its Fluent theme include) or an ItemsControl table, with expandable fault details (code, states, description, raw bytes) and the buttons Scan all, Clear selected, Clear all, Save report, Cancel. Show a progress bar while `IsBusy`. **Step 4:** Run `dotnet test PsaScan.sln` → PASS, 0 warnings.
- [ ] **Step 5:** Commit `feat: Avalonia faults page`.

### Task 4: Shutdown, error safety net, README

**Files:**
- Modify: `App.axaml.cs`, `Views/MainWindow.axaml.cs`, `README.md`
- Test: `tests/PsaScan.App.Tests/LifetimeTests.cs`

- [ ] **Step 1: Failing tests:**

```csharp
[AvaloniaFact] public void ClosingWindow_ClosesConnection()    // fake channel factory; connect; close MainWindow → channel disposed
[Fact] public void ErrorBox_IsReentrancyGuarded()              // DialogService: 3 rapid ShowErrorAsync calls while first is open → one dialog shown (count via injected window factory)
```
- [ ] **Step 2:** Run → FAIL. **Step 3:** Implement: on window `Closing`, await `Connection.CloseConnectionAsync()` (bounded to 3 s), then close. Unhandled exceptions from the dispatcher and from `TaskScheduler.UnobservedTaskException` → `DialogService.ShowErrorAsync` with a plain-English message. README: replace the Windows-only wording with a "Platforms" section covering Windows (`PsaScan.exe`; the SmartScreen "More info → Run anyway" note), Linux (`chmod +x PsaScan`; add yourself to the `dialout` group with `sudo usermod -aG dialout $USER`, then log out and back in; ports look like `/dev/ttyUSB0`), macOS (right-click → Open the first time; ports look like `/dev/tty.usbserial-…`), and "J2534 is Windows-only for now". Also update `docs/release-notes.md` to mention the three platforms. **Step 4:** Run `dotnet test PsaScan.sln` → PASS.
- [ ] **Step 5:** Commit `feat: clean shutdown, error safety net, platform notes`.

### Task 5: CI for four platforms

**Files:**
- Modify: `.github/workflows/ci.yml`

- [ ] **Step 1:** Workflow:
  - a `test` job on `ubuntu-latest` (restore, build, `dotnet test PsaScan.sln`);
  - a `publish` job (needs test) with a matrix of `rid: [win-x64, linux-x64, osx-arm64, osx-x64]` on `ubuntu-latest`, running `dotnet publish src/PsaScan.App -c Release -r ${{ matrix.rid }} --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish/${{ matrix.rid }}`, and uploading an artifact `PsaScan-${{ matrix.rid }}`;
  - on `release: published`, each matrix leg zips its folder as `PsaScan-<tag>-<rid>.zip` and runs `gh release upload <tag> <zip> --clobber`;
  - keep `permissions: contents: write`, and triggers on push, pull_request and release published.
- [ ] **Step 2:** Validate the YAML parses (`python3 -c "import yaml; yaml.safe_load(open('.github/workflows/ci.yml'))"`). Locally run `dotnet publish src/PsaScan.App -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -o /tmp/pub` and confirm `/tmp/pub/PsaScan` and `/tmp/pub/data/vehicles` exist. Repeat for `-r win-x64` and confirm `PsaScan.exe` exists.
- [ ] **Step 3:** Commit `ci: build and test on Linux, publish Windows, Linux and macOS builds`.
