# PSA Scan

PSA Scan is a free, open-source diagnostic tool for Windows, in the spirit of FORScan but for Citroën/Peugeot (PSA) cars. It talks to your car through a cheap OBD adapter and shows you, in plain English, what is wrong. It is licensed under GPL-3.0. "PSA Scan" is a working name and may change.

## Current status

This is Plan 1 of the project. It can currently:

- Scan the car's modules for fault codes, and clear them.
- Read the VIN.
- Save a fault report.
- Record a traffic log of everything sent to and from the adapter.
- Run in a simulator mode, so you can try the app without a car.

The first car is the Citroën C4 Picasso II (B78) 1.6 HDi. **The module data for this car is UNVERIFIED until it has been tested on a real car.** Treat what you see as a best guess. Anything unknown is shown as "Unknown" with the raw hex value rather than a made-up label.

Coding, adaptations and other write features do not exist yet.

## Supported adapters

- ELM327 over USB.
- ELM327 over Bluetooth (as a COM port).
- ELM327 over Wi-Fi.
- J2534 pass-through adapters are planned, but not supported yet.

Many cheap ELM327 clones are unreliable. Reading faults and the VIN works even on clones that reject the custom flow-control commands (PSA Scan then uses the adapter's default flow control), but such adapters fail the built-in adapter test, so write features stay locked on them. See the safety notes below.

USB and Bluetooth adapters connect at 38400 baud by default; pick 115200 under **Speed (baud)** on the Vehicle page if yours does not answer.

## Getting started

1. Get the program from the [Releases page](https://github.com/wardy-uk1/psa-scan/releases). There are two downloads:
   - **Installer** (`...-setup.exe`): installs PSA Scan with a Start menu shortcut and an uninstaller. It installs just for you, so it doesn't need admin rights.
   - **Portable** (`...-portable.zip`): nothing to install. Unzip it anywhere (even a USB stick) and run `PsaScan.exe`. Keep the `data` folder next to it, because the program reads its vehicle information from there.

   Or build it yourself on Windows with .NET 8:
   `dotnet publish src/PsaScan.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish`
2. Windows may warn that the app is unrecognised, because it isn't signed yet. Click **More info**, then **Run anyway**.
3. On the **Vehicle** page, in the **Adapter type** list, choose **Simulator** to try it without a car, or pick your adapter and click **Connect**.

## Safety notes

- Reading faults and the VIN is safe. It only asks the car questions.
- Clearing codes does not fix the underlying fault. If the problem is still there, the code will come back. Make a note of the codes (use the report) before clearing them.
- Later features that change settings in the car (coding) will only unlock on adapters that pass the built-in reliability test, and will always make a backup first. None of those features exist yet, and this version sends no write requests apart from clearing faults.
- Use at your own risk. Do not scan while driving.

## Adding a vehicle or module

Vehicle information lives in the `data` folder as plain JSON files:

```
data/
  dtc/generic.json                      fault code descriptions shared by all cars
  recordings/                           simulator recordings
  vehicles/
    <vehicle-id>/
      vehicle.json                      the car itself
      modules/
        01-engine.json                  one file per module (ECU)
```

`vehicle.json`:

```json
{"id":"citroen-c4-picasso-b78","name":"Citroën C4 Picasso II (B78)","vinPatterns":["^VF7"]}
```

- `id`: a short unique name for the car.
- `name`: what the user sees.
- `vinPatterns`: regular expressions; a car whose VIN matches one of them is recognised as this vehicle.

A module file:

```json
{"id":"engine","name":"Engine (ECU)","protocol":"auto","requestId":"6A8","responseId":"688","busSpeedKbps":500,"verified":false,"source":"ludwig-v/arduino-psa-diag ECU_LIST.md","dtcs":{}}
```

- `id`: unique within the vehicle.
- `name`: what the user sees.
- `protocol`: `auto`, `uds` or `kwp`.
- `requestId` / `responseId`: the CAN ids (1 to 3 hex digits, up to 7FF) used to talk to the module and to hear its answers. Each module needs its own request id.
- `busSpeedKbps`: bus speed; defaults to 500. Modules on other speeds are reported as "Unsupported" rather than tried.
- `verified`: **required.** Keep it `false` until you have confirmed the module on a real car.
- `source`: **required.** Where the information came from (a public project and file, or "tested on my own car").
- `dtcs`: fault codes specific to this module, as `"code": "description"`.

Rules for contributions:

- Describe faults in your own words.
- Do not add Diagbox files or dumps from forum databases.
- Always fill in `source`, and only set `verified` to `true` after testing on a car.

## Building and testing

```
dotnet test tests/PsaScan.Core.Tests
dotnet test tests/PsaScan.Presentation.Tests
```

The core logic and tests build on any system with the .NET 8 SDK. The WPF app (`src/PsaScan.App`) needs Windows to run.

## Credits

- [ludwig-v's arduino-psa-diag](https://github.com/ludwig-v/arduino-psa-diag) for the public PSA diagnostic IDs and commands.
- The PSA-RE project, for its public reverse-engineering work on PSA vehicles.

## Licence

GPL-3.0. See the `LICENSE` file.
