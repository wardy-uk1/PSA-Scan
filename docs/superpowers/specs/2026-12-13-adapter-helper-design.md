# PSA Scan – Adapter helper (USB driver and permissions) design

Date: 2026-12-13 · Status: draft for Alan's approval · Built next, before history/reports/updates.

## 1. Intent

Cheap USB ELM327 adapters (e.g. Alan's Multibao "FORScan" adapter, ELM327 v1.5, CH340 USB chip) often
don't show up as a port the first time: no driver on Windows, no permission on Linux, a clashing old driver
on macOS. Testers then think PSA Scan is broken. Alan wants PSA Scan to sort the driver out itself on all
three systems.

## 2. Alan's decisions

- **Windows:** download WCH's official driver installer **on demand** from WCH's own site and run it;
  nothing of WCH's is stored in our repo or installer.
- **Linux and macOS helpers too** (they need no driver, but have their own problems).
- **Built next**, before history/reports/updates.

## 3. Facts found (research)

- Windows: WCH's CH340 driver is in Windows Update, so most PCs install it by themselves; when they don't,
  WCH's official download is `https://www.wch-ic.com/download/file?id=65` (CH341SER.EXE, v4.0 at the time
  of writing), Authenticode-signed by **Nanjing Qinheng Microelectronics**. No licence allows us to
  redistribute it.
- macOS 10.14 Mojave and later include Apple's own CH34x driver (`com.apple.DriverKit-AppleUSBCHCOM`);
  installing WCH's old driver can stop the adapter appearing.
- Linux has the `ch341` kernel driver; typical problems are serial-port permissions (`dialout` /
  `uucp` group) and, on Ubuntu, the `brltty` service grabbing CH340 adapters.

## 4. Goals / non-goals / anti-goals

**Goals:** detect common USB-serial chips with no usable port and explain/fix it; Windows one-click
official driver install; Linux permission and brltty guidance; macOS clash check.

**Non-goals:** Bluetooth LE (separate item), FTDI/Prolific/CP210x driver installs (detected and named,
with a link to the maker's page, but not installed), changing system settings silently.

**Anti-goals:** running any download that is not validly signed by WCH; doing anything with admin rights
without the user clicking a button and seeing the system's own prompt; storing WCH files in our repo;
nagging users whose adapter already works.

## 5. Approaches

| Approach | Trade-off | Verdict |
|---|---|---|
| **Download official on demand + signature check** | Needs internet once; survives WCH updating the file | **Chosen by Alan** |
| Bundle WCH's driver in setup.exe | Works offline; no permission to redistribute | Rejected |
| Detect and explain only | Simplest; leaves the user to find the driver | Rejected |
| Pin a fixed SHA-256 of the download | Strong, but breaks every time WCH updates the file | Replaced by signature check *(my call)* |

## 6. Design

### 6.1 Detection (Core, per OS)
`UsbSerialProbe` lists USB devices with known USB-serial chips by vendor/product ID — WCH CH340/CH341
(1A86:7523, 1A86:5523, 1A86:7522), FTDI (0403:6001/6015), Prolific (067B:2303), Silicon Labs CP210x
(10C4:EA60) — and for each says: chip, whether a usable port exists (name), and a problem code:
`Ok`, `NoDriver` (Windows), `NoPermission` (Linux), `GrabbedByBrltty` (Linux), `ClashingDriver` (macOS),
`Unknown`.
- Windows: query devices via `pnputil /enum-devices /connected` (or SetupAPI/WMI `Win32_PnPEntity`) for
  `USB\VID_xxxx&PID_yyyy`; a matching device with an error status / no COM port → `NoDriver`.
- Linux: walk `/sys/bus/usb/devices/*/idVendor|idProduct`; find the `ttyUSB*` under it; no tty while
  `brltty` is running and the kernel log/`/sys` shows the device was claimed → `GrabbedByBrltty`;
  tty exists but opening fails with access denied → `NoPermission`.
- macOS: `ioreg -p IOUSB -l` for the IDs; check `/dev/cu.*` appears; presence of WCH's legacy kext/dext
  (`/Library/Extensions/usbserial.kext`, `/Library/Extensions/CH34xVCPDriver.kext`,
  `/Library/DriverExtensions/cn.wch.CH34xVCPDriver*`) → `ClashingDriver`.
*(Exact OS queries are the builder's call; behaviour above is fixed.)*

### 6.2 Where it shows
- **Vehicle page, connection box:** when a known adapter has a problem, a yellow note under the port
  list: "Your adapter (CH340 USB) is plugged in but has no driver." + the fix button/steps. Nothing shown
  when everything works.
- **Settings → Adapter help:** the same check on demand ("Check my adapter"), listing what was found.

### 6.3 Fixes
- **Windows `NoDriver` (WCH chips):** button **Install driver (from WCH)** → downloads
  `https://www.wch-ic.com/download/file?id=65` over HTTPS to a temp folder (progress, cancel), verifies the
  file's Authenticode signature is valid and the signer is Nanjing Qinheng Microelectronics (WinVerifyTrust
  + signer subject check), then starts it with the normal admin prompt (`runas`). After it finishes, the
  app re-checks and refreshes the port list. Any failure (no internet, bad signature, cancelled prompt)
  → clear message + link to WCH's download page. Other chips: "Get the driver from <maker>" link only.
- **Linux `NoPermission`:** explain, show the command `sudo usermod -aG dialout $USER` (group detected:
  `dialout` or `uucp`), **Copy** button, and "then log out and back in". *(My call: copy rather than
  running sudo for the user.)*
- **Linux `GrabbedByBrltty`:** explain; show `sudo systemctl stop brltty-udev.service && sudo systemctl
  mask brltty-udev.service` (only if the user has no Braille display), Copy button, then unplug/replug.
- **macOS `ClashingDriver`:** explain that macOS already has the driver; show how to remove the old
  WCH driver (path found + uninstall steps), Copy button, then restart.

### 6.4 Testing
- Detection parsers tested with captured sample outputs for each OS (fake `pnputil`, `/sys` tree, `ioreg`).
- Signature check tested against a signed and an unsigned test file on Windows CI (unit tests for the
  rule logic everywhere).
- Download/install flow tested with a fake downloader and fake process starter (no real installs in CI).
- Headless UI tests for the note and the Settings section.

## 7. Decided by Alan / my calls / left to the builder

**Alan:** on-demand official download on Windows; Linux/macOS helpers too; built next.
**My calls:** signature check instead of a pinned checksum; copy-the-command on Linux/macOS rather than
running sudo; FTDI/Prolific/CP210x detected and linked but not installed; nothing shown when all is well.
**Builder:** exact OS query mechanisms, UI wording details.
