**Early alpha: for testers.** Free, open-source, FORScan-style diagnostic tool for Citroën/Peugeot (PSA) cars.

**What works:** connect through an ELM327 adapter (USB or Bluetooth serial port at 38400 or 115200 baud, or Wi-Fi), read the VIN, scan every module for fault codes, clear faults after a confirmation, save a report and a traffic log. There is also a Simulator mode for trying it without a car.

**New: Docs page.** ServiceBook's workshop documents are built in. Connect and it opens your car's documents; on the Faults page, click a fault code (or *Repair info*) to search the documents for the part involved. It shows in a built-in viewer on Windows, macOS and Linux (Linux needs WebKitGTK, the `libwebkit2gtk-4.1` package; without it, Docs opens in your web browser instead). To save a PDF, use Print → Save as PDF. Your garage, bookmarks and offline downloads are shared with ServiceBook (`%APPDATA%\ServiceBook` on Windows, `~/.config/ServiceBook` on Linux, `~/Library/Application Support/ServiceBook` on macOS).

**First car:** Citroën C4 Picasso II (B78). Module data is **unverified** until it has been checked on real cars.

**Platforms:** downloads are available for Windows, Linux and macOS. Unzip the one for your system and keep the `data` and `servicebook` folders next to the program.

- **Windows:** pick one of the two downloads:
  - **Installer** (`-setup.exe`): run it to install PSA Scan with a Start menu shortcut and an uninstaller. No admin rights needed.
  - **Portable** (`-win-x64.zip`): unzip it anywhere and run `PsaScan.exe`. Keep the `data` and `servicebook` folders next to it.

  Windows may warn that the app is unrecognised (it isn't signed yet). Click "More info", then "Run anyway".
- **Linux:** run `chmod +x PsaScan` first, and add yourself to the `dialout` group (`sudo usermod -aG dialout $USER`, then log out and back in) to use USB adapters.
- **macOS:** the first time, right-click `PsaScan` and choose Open. On macOS 15 (Sequoia) and later, try to open the app once, then go to System Settings → Privacy & Security and click "Open Anyway" (or run `xattr -d com.apple.quarantine PsaScan` in Terminal).

**Testers:** with the ignition on, run *Scan all*, then *Save report* and *Save log*, and send both files to the developer.

Read-only apart from clearing codes. Coding, service functions and J2534 support (Windows-only for now) are on the roadmap.
