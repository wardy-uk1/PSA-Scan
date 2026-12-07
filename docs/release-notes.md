**Early alpha: for testers.** Free, open-source, FORScan-style diagnostic tool for Citroën/Peugeot (PSA) cars.

**What works:** connect through an ELM327 adapter (USB or Bluetooth COM port at 38400 or 115200 baud, or Wi-Fi), read the VIN, scan every module for fault codes, clear faults after a confirmation, save a report and a traffic log. There is also a Simulator mode for trying it without a car.

**New: Docs page.** ServiceBook's workshop documents are built in. Connect and it opens your car's documents; on the Faults page, click a fault code (or *Repair info*) to search the documents for the part involved. Needs Microsoft's WebView2 Runtime (part of Windows 10 and 11).

**First car:** Citroën C4 Picasso II (B78). Module data is **unverified** until it has been checked on real cars.

**How to use:** pick one of the downloads below:
- **Installer** (`-setup.exe`): run it to install PSA Scan with a Start menu shortcut and an uninstaller. No admin rights needed.
- **Portable** (`-portable.zip`): unzip it anywhere and run `PsaScan.exe`. Keep the `data` folder next to it.

Windows may warn that the app is unrecognised (it isn't signed yet). Click "More info", then "Run anyway".

**Testers:** with the ignition on, run *Scan all*, then *Save report* and *Save log*, and send both files to the developer.

Read-only apart from clearing codes. Coding, service functions and J2534 support are on the roadmap.
