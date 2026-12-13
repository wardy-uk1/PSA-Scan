# Adapter Helper Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** PSA Scan detects USB adapters (CH340 and other common USB-serial chips) that are plugged in but unusable, and fixes or explains it per OS: official WCH driver download + install on Windows, permission/brltty help on Linux, clashing-driver check on macOS.

**Architecture:** Core gets an `Adapters/UsbSerial` namespace: a pure model + per-OS parsers fed by seams (`ICommandRunner`, `IFileSystemView`) so they are unit-tested with captured sample output; a Windows driver installer (download → Authenticode check → elevated launch) behind seams. Presentation gets `AdapterHelpViewModel`, shown as a note on the Vehicle page and a section in Settings.

**Tech Stack:** C# 12 / .NET 8, Avalonia 11.3.23, CommunityToolkit.Mvvm, xUnit + FluentAssertions 7.2.0.

**Spec:** `docs/superpowers/specs/2026-12-13-adapter-helper-design.md`

## Global Constraints

- WCH driver URL exactly `https://www.wch-ic.com/download/file?id=65`; WCH download page for links `https://www.wch-ic.com/downloads/CH341SER_EXE.html`.
- Only run a download whose Authenticode signature is valid AND whose signer subject contains `Nanjing Qinheng Microelectronics`; otherwise delete it and refuse.
- Admin rights only after the user clicks the button, via the OS's own prompt (`Verb = "runas"`, `UseShellExecute = true`). Never run sudo/admin on Linux/macOS — show copyable commands only.
- Nothing from WCH stored in the repo or installer.
- Known chips (VID:PID, hex, case-insensitive): WCH 1A86:7523, 1A86:5523, 1A86:7522 → "CH340/CH341"; FTDI 0403:6001, 0403:6015 → "FTDI"; Prolific 067B:2303 → "Prolific PL2303"; Silicon Labs 10C4:EA60 → "Silicon Labs CP210x".
- Maker links for non-WCH chips: FTDI `https://ftdichip.com/drivers/vcp-drivers/`, Prolific `https://www.prolific.com.tw/US/ShowProduct.aspx?p_id=225&pcid=41`, Silicon Labs `https://www.silabs.com/developers/usb-to-uart-bridge-vcp-drivers`.
- Show nothing when every detected adapter is `Ok` (or none detected).
- Linux commands shown exactly: `sudo usermod -aG <group> $USER` (group = `dialout` if it exists in /etc/group, else `uucp`); brltty: `sudo systemctl stop brltty-udev.service && sudo systemctl mask brltty-udev.service`.
- Probes must never throw into the UI: any failure → empty result + logged reason; each external command has a 5 s timeout.
- Commit trailers: `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>` and `Claude-Session: https://claude.ai/code/session_01YWuUH6SKu6pyRhESeMHRdj`.

## Review Focus

1. Two adapters plugged in, one working and one not → only the broken one gets a note, and the working port is still listed (Task 1 + Task 3 tests).
2. Probe command missing or slow (no `pnputil`/`ioreg`, `/sys` unreadable) → no crash, no note, Settings check says "Couldn't check adapters: …" (Task 1, Task 3).
3. User cancels the Windows admin prompt (Win32 error 1223) → friendly "Install cancelled", no error dialog, button still available (Task 2).
4. Download interrupted / no internet / proxy → temp file deleted, message with WCH link (Task 2).
5. Checking repeatedly (page shown many times) doesn't spawn overlapping probes — one probe at a time, last result reused for 5 s (Task 3).

---

### Task 1: USB-serial detection model and per-OS probes

**Files:**
- Create: `src/PsaScan.Core/Adapters/UsbSerial/UsbSerialModel.cs`, `KnownChips.cs`, `ICommandRunner.cs` (+ `ProcessCommandRunner`), `IFileSystemView.cs` (+ `RealFileSystemView`), `WindowsUsbProbe.cs`, `LinuxUsbProbe.cs`, `MacUsbProbe.cs`, `UsbSerialProbe.cs` (picks the OS probe)
- Test: `tests/PsaScan.Core.Tests/Adapters/UsbSerial/*Tests.cs` with sample outputs under `tests/PsaScan.Core.Tests/Adapters/UsbSerial/Samples/`

**Interfaces:**
- Produces:
  - `enum AdapterProblem { Ok, NoDriver, NoPermission, GrabbedByBrltty, ClashingDriver, Unknown }`
  - `enum ChipFamily { Wch, Ftdi, Prolific, SiliconLabs }`
  - `record DetectedAdapter(ChipFamily Family, string ChipName, string VidPid, string? PortName, AdapterProblem Problem, string? Detail)` — Detail: e.g. Linux group name, clashing driver path, Windows status text.
  - `record ProbeResult(IReadOnlyList<DetectedAdapter> Adapters, string? Error)`
  - `interface ICommandRunner { Task<CommandResult> RunAsync(string file, string args, TimeSpan timeout, CancellationToken ct); }`, `record CommandResult(int ExitCode, string StdOut, string StdErr, bool TimedOut, bool NotFound)`
  - `interface IFileSystemView { bool FileExists(string p); bool DirectoryExists(string p); IEnumerable<string> ListDirectory(string p); string? ReadAllText(string p); bool CanOpenReadWrite(string devicePath); }`
  - `interface IUsbProbe { Task<ProbeResult> ProbeAsync(CancellationToken ct); }`; `static class UsbSerialProbe { static IUsbProbe ForCurrentOs(ICommandRunner r, IFileSystemView fs); }`
- Rules:
  - Windows: run `pnputil /enum-devices /connected /class Ports` and `pnputil /enum-devices /connected /problem`; parse `Instance ID: USB\VID_1A86&PID_7523\...`, `Device Description`, `Status`, `Problem Code`; a known chip with a problem (e.g. code 28 "no driver") or not under class Ports → `NoDriver`; under Ports with `(COMn)` in its description → `Ok` with PortName `COMn`.
  - Linux: for each `/sys/bus/usb/devices/*` with `idVendor`/`idProduct` matching, find a `tty*` child (e.g. `.../ttyUSB0` via `*:*/ttyUSB*`); tty found and `CanOpenReadWrite("/dev/ttyUSB0")` false → `NoPermission` (Detail = group); tty found and openable → `Ok`; no tty and `/run/systemd/units` or `systemctl is-active brltty-udev.service` (runner) reports active → `GrabbedByBrltty`; no tty otherwise → `Unknown`.
  - macOS: run `ioreg -p IOUSB -l -w0`, parse `"idVendor" = 6790` / `"idProduct" = 29987` (decimal) blocks; port = a `/dev/cu.usbserial-*` or `/dev/cu.wchusbserial*` present → `Ok`; known WCH chip without such a port and any of `/Library/Extensions/usbserial.kext`, `/Library/Extensions/CH34xVCPDriver.kext`, `/Library/DriverExtensions/` entries starting `cn.wch.` present → `ClashingDriver` (Detail = path); else `Unknown`.
  - Command `NotFound`/`TimedOut`/exception → `ProbeResult([], "<reason>")`.

- [ ] **Step 1: Write failing tests** with captured samples (write realistic sample text files yourself from the tools' documented formats): `Windows_ch340_with_com_port_is_ok` (PortName "COM5"); `Windows_ch340_problem_28_is_no_driver`; `Windows_two_adapters_one_broken` (Review Focus 1); `Windows_pnputil_missing_gives_error_not_throw` (Review Focus 2); `Linux_ttyUSB_not_openable_is_no_permission_with_dialout`; `Linux_uucp_group_used_when_no_dialout`; `Linux_no_tty_and_brltty_active_is_grabbed`; `Linux_sys_unreadable_gives_error`; `Mac_ch340_with_cu_port_is_ok`; `Mac_ch340_no_port_with_wch_kext_is_clashing`; `Mac_decimal_ids_parsed`; `Unknown_vidpid_ignored`; `Timeout_gives_error`.
- [ ] **Step 2: Run** `dotnet test tests/PsaScan.Core.Tests --filter UsbSerial` — FAIL (types missing).
- [ ] **Step 3: Implement** the model, seams (ProcessCommandRunner with timeout + kill; RealFileSystemView `CanOpenReadWrite` = try `File.Open(path, Open, ReadWrite, ReadWrite)` and dispose) and the three probes.
- [ ] **Step 4: Run** — PASS; full `dotnet test`.
- [ ] **Step 5: Commit** `feat(adapters): detect USB-serial adapters and their problems`.

### Task 2: Windows WCH driver installer

**Files:**
- Create: `src/PsaScan.Core/Adapters/UsbSerial/WchDriverInstaller.cs`, `ISignatureVerifier.cs` (+ `AuthenticodeVerifier` Windows-only), `IElevatedLauncher.cs` (+ `ShellRunasLauncher`)
- Test: `tests/PsaScan.Core.Tests/Adapters/UsbSerial/WchDriverInstallerTests.cs`

**Interfaces:**
- Consumes: Task 1 nothing directly.
- Produces:
  - `enum InstallOutcome { Installed, Cancelled, DownloadFailed, BadSignature, LaunchFailed, NotWindows }`
  - `record InstallResult(InstallOutcome Outcome, string Message)`
  - `interface ISignatureVerifier { SignatureCheck Verify(string filePath); }`, `record SignatureCheck(bool Valid, string? SignerSubject, string? Error)`
  - `interface IElevatedLauncher { Task<int> RunElevatedAndWaitAsync(string exePath, CancellationToken ct); }` — throws `OperationCanceledException` when the user declines UAC (Win32Exception 1223 mapped).
  - `class WchDriverInstaller { WchDriverInstaller(HttpClient http, ISignatureVerifier verifier, IElevatedLauncher launcher, Func<string> tempFolder, bool isWindows); Task<InstallResult> InstallAsync(IProgress<double>? progress, CancellationToken ct); const string DownloadUrl = "https://www.wch-ic.com/download/file?id=65"; const string PageUrl = "https://www.wch-ic.com/downloads/CH341SER_EXE.html"; }`
- Rules: download to `<temp>/PsaScan-CH341SER-<guid>.exe`, streaming with progress; any HTTP/IO failure or cancel → delete file, `DownloadFailed` (message includes PageUrl); verify: `Valid && SignerSubject contains "Nanjing Qinheng Microelectronics"` else delete, `BadSignature`; launch elevated and wait; user declines → `Cancelled` "Install cancelled"; other launch failure → `LaunchFailed`; delete the file afterwards in all cases. `AuthenticodeVerifier`: `WinVerifyTrust` (WINTRUST_ACTION_GENERIC_VERIFY_V2, revocation check off for offline robustness) for validity, `X509Certificate.CreateFromSignedFile` for the subject; on non-Windows returns Valid=false.

- [ ] **Step 1: Write failing tests** with a fake HttpMessageHandler, fake verifier and fake launcher: `Good_signature_runs_installer_and_deletes_file`; `Wrong_signer_refused_and_deleted`; `Invalid_signature_refused`; `Download_error_deletes_partial_file` (Review Focus 4); `Cancel_during_download_deletes_file`; `Uac_declined_is_cancelled_not_error` (Review Focus 3); `Not_windows_returns_NotWindows_without_download`; `Progress_reported`.
- [ ] **Step 2: Run** — FAIL.
- [ ] **Step 3: Implement**; P/Invoke for WinVerifyTrust in `AuthenticodeVerifier` guarded by `OperatingSystem.IsWindows()`.
- [ ] **Step 4: Run** — PASS (add one Windows-only test `[SkippableFact]`-style via `if (!OperatingSystem.IsWindows()) return;` that verifies `AuthenticodeVerifier` reports an unsigned temp file as invalid and a Windows system file like `C:\Windows\System32\notepad.exe` as valid with a Microsoft subject).
- [ ] **Step 5: Commit** `feat(adapters): official WCH driver install with signature check`.

### Task 3: AdapterHelpViewModel

**Files:**
- Create: `src/PsaScan.Presentation/Adapters/AdapterHelpViewModel.cs`, `AdapterIssueViewModel.cs`
- Modify: `src/PsaScan.Presentation/ConnectionViewModel.cs` (expose `AdapterHelp`; re-probe when the port list refreshes), `src/PsaScan.Presentation/ShellViewModel.cs` / Settings VM (expose the same `AdapterHelp` for Settings), `src/PsaScan.App/CompositionRoot.cs` (build probe, installer, clipboard/url seams)
- Test: `tests/PsaScan.Presentation.Tests/AdapterHelpViewModelTests.cs`

**Interfaces:**
- Consumes: `IUsbProbe`, `ProbeResult`, `DetectedAdapter`, `WchDriverInstaller`, `InstallResult`.
- Produces: `AdapterHelpViewModel(IUsbProbe probe, WchDriverInstaller? installer, Func<string, Task> copyToClipboard, Func<string, Task> openUrl, Action<Action> dispatch, TimeProvider clock)` with `ObservableCollection<AdapterIssueViewModel> Issues`, `bool HasIssues`, `string? CheckStatus`, `IAsyncRelayCommand CheckCommand`; `AdapterIssueViewModel`: `Title`, `Explanation`, `string? Command` (copyable), `string? LinkText`, `string? LinkUrl`, `bool CanInstallDriver`, `IAsyncRelayCommand InstallDriverCommand`, `IAsyncRelayCommand CopyCommand`, `IRelayCommand OpenLinkCommand`, `bool IsInstalling`, `double InstallProgress`, `string? InstallMessage`.
- Text (exact titles): NoDriver → "Your adapter ({ChipName}) is plugged in but has no driver."; NoPermission → "Your adapter ({ChipName}) is plugged in but PSA Scan isn't allowed to use it."; GrabbedByBrltty → "Your adapter ({ChipName}) was taken over by the Braille display service (brltty)."; ClashingDriver → "An old {ChipName} driver is stopping your adapter from appearing."; Unknown → "Your adapter ({ChipName}) is plugged in but no port appeared." Explanations and steps per spec 6.3 (builder writes friendly plain-English text; include "then log out and back in" for NoPermission, "unplug and plug it back in" for brltty, "restart your Mac" for ClashingDriver). `CanInstallDriver` only for Wch + NoDriver on Windows; other chips + NoDriver → LinkText "Get the driver from {maker}" + LinkUrl from Global Constraints.
- Rules: one probe at a time; a result is reused for 5 s (by clock) unless `CheckCommand` is executed explicitly (Review Focus 5); after a successful install → re-probe and refresh the port list; `CheckStatus` for the Settings check: "No USB adapters found.", "Your adapter looks fine ({port}).", "Couldn't check adapters: {Error}" (Review Focus 2).

- [ ] **Step 1: Write failing tests:** `No_issues_when_all_ok`; `Only_broken_adapter_listed` (Review Focus 1); `Wch_no_driver_on_windows_can_install`; `Ftdi_no_driver_shows_maker_link`; `No_permission_shows_dialout_command_and_copy_works`; `Brltty_shows_systemctl_command`; `Clashing_driver_mentions_path`; `Probe_error_sets_check_status_and_no_issues`; `Concurrent_checks_share_one_probe_and_5s_cache` (Review Focus 5); `Install_success_reprobes_and_refreshes_ports`; `Install_cancelled_shows_message_keeps_button` (Review Focus 3).
- [ ] **Step 2–4:** FAIL, implement, PASS; update existing Connection/Shell tests for new constructor parameters.
- [ ] **Step 5: Commit** `feat(adapters): adapter help view-model`.

### Task 4: Vehicle note, Settings section, wiring and docs

**Files:**
- Modify: `src/PsaScan.App/Views/VehiclePage.axaml` (yellow note under the port list bound to `Connection.AdapterHelp.Issues` when `HasIssues`), `src/PsaScan.App/Views/SettingsPage.axaml` (section "Adapter help": "Check my adapter" button, CheckStatus, the same issue cards), `src/PsaScan.App/App.axaml.cs` / `CompositionRoot.cs` (real ProcessCommandRunner, RealFileSystemView, HttpClient with app User-Agent `PSA-Scan/<version>`, AuthenticodeVerifier, ShellRunasLauncher, clipboard via `TopLevel.Clipboard`, URLs via `Launcher.LaunchUriAsync`), `README.md` (short "Adapter driver help" section), `docs/release-notes.md` (start a v0.3.1-alpha section at the top: "PSA Scan now spots a USB adapter that's plugged in but not working and helps you fix it" + per-OS one-liners), `Directory.Build.props` Version → 0.3.1
- Test: `tests/PsaScan.App.Tests/AdapterHelpViewTests.cs`

- [ ] **Step 1: Failing headless tests** (BindingErrorSink guard): `Vehicle_note_hidden_when_no_issues`; `Vehicle_note_shows_issue_title_and_install_button`; `Settings_check_button_shows_status`; `Copy_button_puts_command_on_clipboard` (fake clipboard).
- [ ] **Step 2–4:** FAIL, implement, PASS; full `dotnet test`.
- [ ] **Step 5: Commit** `feat(adapters): adapter help on Vehicle and Settings pages`.
