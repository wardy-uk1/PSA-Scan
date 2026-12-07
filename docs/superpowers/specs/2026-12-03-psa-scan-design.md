# PSA Scan — Design (working name)

A FORScan-style Windows diagnostic tool for Citroën / Peugeot (PSA) cars.

Status: draft for Alan's approval · 2026-12-03

---

## 1. Intent and the why

Ford owners have FORScan: cheap adapter, a laptop, and near-dealer-level access to every
module. Citroën/Peugeot owners mostly have Diagbox (dealer tool, needs a Lexia/PP2000
interface, closed, awkward) or basic OBD apps that only see the engine.

Alan wants the FORScan experience for PSA cars: an open-source Windows app that talks to
**all** modules, not just the engine, through cheap or pro adapters. It starts with his own
car and is published on GitHub so other owners can use it and add their cars.

**First target vehicle:** Alan's 2014 Citroën C4 Picasso (B78), 1.6 HDi.

## 2. Goals

1. **Faults** – scan every module on the car, show fault codes with plain-English
   descriptions and status (current / stored / intermittent where available), clear them
   per module or all at once, save a scan report.
2. **Live data** – pick readings from any module, see values updating, graph several at
   once, record a session to file and replay it.
3. **Coding** – read and change module configuration (hidden options), mainly the BSI
   first, with automatic backup and restore.
4. **Service functions** – run guided procedures: service-interval reset, DPF forced
   regeneration / additive reset, injector code entry, battery replacement reset, and others
   as they are verified.
5. **Adapters** – ELM327-family (USB, Bluetooth COM, Wi-Fi/TCP, including vLinker and STN
   chips) and SAE J2534 pass-thru devices.
6. **Extensible database** – everything specific to a car lives in data files, so adding a
   vehicle or module means adding files, not changing code.
7. **Polished look** – FORScan's plain, practical layout (sidebar + tables), but modern:
   Windows 11 Fluent style, light/dark theme, clean graphs.
8. **Public GitHub repo**, open source.

## 3. Non-goals (for now)

- ECU flashing / software updates / remapping (for now — see roadmap item 10; remapping stays out).
- Immobiliser, key programming, mileage changes (also legally sensitive — never).
- Cars other than the C4 Picasso B78 in the first release (the format supports them; the
  data comes later).
- Android/mobile version (a cross-platform UI keeps it possible later).
- Old VAN-bus PSA cars.
- An LCARS theme (could come later as an optional skin; not in scope now).

## 4. Anti-goals (failure even if it "works")

- **Bricking or upsetting a module.** A write that leaves a BSI half-coded is the worst
  outcome. Every write must be backed up, verified and reversible.
- **Copying PSA's proprietary data.** No extracting or redistributing Diagbox's database or
  files. The database is built from public sources and testing on real cars.
- **Looking like a hacker tool.** It should feel like a finished product a normal owner
  would trust.
- **Guessing silently.** If the tool doesn't know what a byte or code means, it shows
  "unknown" and the raw value rather than inventing a label.

## 5. Constraints and known facts

- **Protocols:** PSA cars of this era use ISO-TP over CAN (500 kbit/s, OBD pins 6/14) with
  UDS (ISO 14229) or KWP2000-on-CAN depending on the module. Each module has its own
  diagnostic request/response CAN IDs (11-bit). Exact IDs and the protocol for each module
  on the B78 must be confirmed on the car (ludwig-v's arduino-psa-diag lists many).
- **Security unlock:** writing configuration needs PSA's seed/key unlock. The algorithm is
  public (ludwig-v/psa-seedkey-algorithm); per-module keys/constants are needed in the
  database.
- **J2534 DLLs are usually 32-bit.** A 64-bit app can't load them directly. The app must
  either build as x86, or run a small 32-bit helper process for J2534. *(Builder's call;
  my suggestion: a 32-bit helper process so the main app stays 64-bit.)*
- **ELM327 clones are unreliable**, especially for long multi-frame writes. Coding and
  service functions are only allowed on an ELM adapter after it passes a built-in
  reliability test (correct ATs supported, multi-frame round-trip, no dropped frames,
  custom header/flow-control support). Reading faults and live data is always allowed.
- **Licence:** GPL-3.0 (the PSA reference projects it learns from are GPL-3.0; also
  matches Alan's other repos).
- **Testing reality:** only one real car to test on, and it is Alan's **daily driver**.
  The builder can't reach the car: every on-car test means Alan running a build and
  sending back the traffic log, so the raw log and the simulator are first-class
  features, not extras.
- **Recovery fallback:** Alan's Launch diagnostic tool can do coding and service
  functions, so it's both the reference for checking our readings and writes and the
  way to put a module right if something goes wrong.
- **Hardware on hand:** a generic ELM327 clone only. No vLinker and no J2534 device yet.
  Cheap clones often won't pass the reliability test, so writes may stay locked until
  Alan has a better adapter (e.g. vLinker FS USB or OBDLink EX). J2534 support is built
  against the J2534 spec and **marked untested** until a device is available.
- **Where data may come from:** openly published sources (ludwig-v's repos, PSA-RE, other
  public GitHub projects) plus what we find on Alan's car, including capturing what the
  Launch tool sends when it codes or runs a service function on his car. **Not** Diagbox
  files and **not** forum database dumps. Every database entry records its source.

## 6. Approaches considered

| | Approach | Trade-off |
|---|---|---|
| **1 (chosen)** | **C# / WPF from scratch** – our own UDS/KWP engine, adapter layer and data-driven database | Most up-front work; best polish, single native .exe, matches Alan's VantaraMCUTool code |
| 2 | Python + Qt on ludwig-v's Python tools | Fastest prototype; harder to polish and package, inherits someone else's structure |
| 3 | Fork DDT4All (Renault) or OpenVehicleDiag (Rust) | Adapter/UI done; built around other makes' formats, bending them to PSA fights the polish goal |

**Alan picked option 1.**

## 7. Decided

- **Platform:** Windows desktop, C# / .NET (current LTS) / WPF.
- **Look:** FORScan-style layout, modern polish. Left sidebar: *Vehicle, Faults, Live
  data, Coding, Service, (Settings / Log)*. Connection/adapter status at the bottom of the
  sidebar. Tables for faults and coding, graphs for live data, light/dark themes.

```
┌───────────┬──────────────────────────────────────────┐
│ ● C4 Pic. │  Faults                     [Scan all]   │
│           │  ┌──────────┬────────┬──────────────────┐│
│ Vehicle   │  │ Module   │ Status │ Codes            ││
│ Faults  ◀ │  │ Engine   │ ● 2    │ P2463 DPF soot.. ││
│ Live data │  │ BSI      │ ● 0    │                  ││
│ Coding    │  │ ABS/ESP  │ ● 1    │ C1A02 ...        ││
│ Service   │  └──────────┴────────┴──────────────────┘│
│ ───────── │                                          │
│ vLinker ✓ │  [Clear selected]  [Save report]         │
└───────────┴──────────────────────────────────────────┘
```

- **Features:** all four areas (faults, live data, coding, service functions).
- **Adapters:** ELM327-family and J2534.
- **First car:** C4 Picasso B78 1.6 HDi only.
- **Distribution:** public GitHub repo.

### My calls (Alan can override)

- **Safety rules for any write (coding or service function):**
  1. Check battery voltage (refuse below ~12.0 V; warn to connect a charger for long jobs).
  2. Read and save a **backup** of the module's current configuration to a timestamped
     file before writing.
  3. Show a plain-English summary of exactly what will change, and require confirmation.
  4. Write, then **read back and verify**. On mismatch, offer restore from backup.
  5. Every write is logged (time, module, old value, new value).
  6. "Restore backup" is available any time from the Coding page.
- **Adapter reliability test** gating writes on ELM adapters (see constraints).
- **Raw traffic log** of all frames sent/received, viewable in the app and saveable — for
  bug reports and for reverse-engineering new modules.
- **Offline / simulator mode:** a fake adapter that replays recorded car responses, so the
  app can be developed and tested without sitting in the car, and so automated tests can
  run in CI.
- **Database format:** human-readable files (JSON or YAML — builder's call) in the repo,
  one folder per vehicle, one file per module. Each module file describes:
  - name, protocol (UDS / KWP), request/response IDs, session needed, unlock level and key
  - fault code table (code → description, optional notes)
  - live readings (identifier → name, unit, scaling formula)
  - coding parameters (identifier/zone, byte, bit mask, allowed values with labels,
    default) — unknown bytes shown raw
  - service routines (steps, preconditions such as engine running / ignition on / speed 0,
    expected responses, timeouts)
- **Vehicle selection:** read the VIN from the car and match it to a vehicle profile;
  also allow choosing manually. Unknown modules found during a scan are listed as
  "unknown module at ID …" with raw access only.
- **Working name "PSA Scan"** — placeholder; final name to be decided before the repo goes
  public (avoid using "Citroën"/"Peugeot" trademarks in the product name).

## 8. First release (v1) — definition of done

Alan chose: **faults + live data, plus a few extras.**

- Full fault scan of every module found on the B78, with read, clear and report.
- Live data with graphs and record/replay.
- Service functions: **service-interval reset** and **battery replacement reset**.
- **2–3 BSI coding options**, chosen because they are harmless and easily undone (e.g.
  comfort/lighting options, not anything touching safety systems or immobiliser).
  The exact options are picked once we can read Alan's BSI. *(My call: daily-driver car,
  so writes start with the lowest-risk options only.)*
- ELM327 support with the reliability test, and the simulator.
- Everything else (DPF regen, injector coding, more coding, J2534 confirmed working) is v2.

## 9. Suggested build order (milestones)

1. **Foundation:** adapter layer (ELM327 + simulator), ISO-TP, UDS/KWP engine, raw traffic
   log, connect + read VIN, **adapter reliability test** (must exist before any write is
   possible — no ungated writes, even during development).
2. **Faults:** module discovery for the B78, read/clear faults, scan report.
3. **Live data:** reading picker, live table, graphs, record/replay.
4. **Coding:** seed/key unlock, read config, backup/restore, edit + verify, starting with
   the BSI and the 2–3 v1 options.
5. **Service functions:** service reset and battery reset for v1, each checked on the car
   against the Launch tool.
6. **Polish & v1 release:** themes, portable .exe, README, contributor guide for adding
   cars.
7. **v2:** J2534 (32-bit helper, built to spec, confirmed once a device is available), more
   service functions and coding options.
8. **Docs tab — ServiceBook integration (added 2026-12-03, Alan's choices):** a "Docs"
   page in the sidebar showing Citroen ServiceBook (wardy-uk1/Citroen-ServiceBook)
   documentation. ServiceBook stays its own project; its Android app carries on
   standalone; the Windows docs experience lives in PSA Scan. Features (all chosen):
   auto-open the manuals for the connected car from the VIN read on connect; click a
   fault code to jump to the related repair procedure; show the workshop guide beside
   service functions and coding jobs; free browse and search like ServiceBook today.
   **Constraint:** the documentation itself is Citroën's copyrighted material. PSA Scan's
   repo and releases must not contain or redistribute it. The Docs tab reads
   ServiceBook's offline model packs that the user downloads into their own copy (the
   same approach ServiceBook already chose). Our own data (e.g. fault code → doc page
   links) may live in PSA Scan's database with a `source`, like everything else.
   Its own plan, after this one; shares ServiceBook's document renderer where practical.
   **Built 2026-12-07 (Alan chose to do it now, ahead of J2534):** ServiceBook's Windows
   screens are copied into `servicebook/` (tools/update-servicebook.sh) and run in WebView2
   on the Docs page; `sbhost.js` + `DocsBridge` replace ServiceBook's Electron parts and share
   `%APPDATA%\ServiceBook` (garage, bookmarks, offline packs). Like ServiceBook for Windows, it
   reads the community backup online when a model isn't downloaded; PSA Scan still ships no
   Citroën documentation. Finding: the documents never mention fault codes, so a clicked code
   searches by part name (`data/docs/search-rules.json`, module `docsSearch`). "Beside service
   functions and coding jobs" waits for those features. When the UI moves to Avalonia, the
   Docs page needs a WebView for Avalonia; the bridge and scheme code carry over.
9. **Actuator tests (added 2026-12-03 at Alan's request):** run a component on command
   (e.g. radiator fan, relays, injectors, wipers, lights) to check it works. Uses UDS
   0x2F / 0x31 or KWP 0x30, so it is a write-class feature: same safety rules as coding
   (WriteGate, confirmation, preconditions such as engine off / speed 0, automatic stop
   after a timeout). Its own plan after service functions.
10. **Software updates / flashing (added 2026-12-07, considered later):** only after J2534
   and coding are solid. Rules if it goes ahead: J2534 only (never ELM327); the user
   supplies the software file themselves (PSA firmware is never included or
   distributed); battery-voltage check and charger warning; start with ONE module
   family that can recover from an interrupted flash; per-module flash sequences
   tested on real cars first. Motivating case: a tester's SMEG iV2 head unit (CarPlay),
   though a manufacturer USB-stick update may make flashing unnecessary there.
11. **Towing (towbar) coding — Alan's top coding priority (added 2026-12-07):** tell the
   car a towbar is fitted (trailer warning, rear parking sensors off with a trailer,
   ESP trailer stability where fitted). Touches ESP/parking aid, so not a "harmless
   comfort" option: in the coding plan it comes right AFTER one safe test setting has
   proved backup/restore/verify on Alan's car, and is checked against the Launch tool.
   Alan's towbar wiring type is unknown (fitted, dedicated vs universal not known) —
   the BSI read will show the current towing setting; ask before building.
12. **Multimedia unit coding (SMEG iV2):** first module after the BSI in the coding
   plan, with a real tester car (2016 Peugeot, model to be confirmed).
13. **Linux and macOS support (added 2026-12-07, Alan's choices):** replace the WPF shell
   with **Avalonia** so one set of screens runs on Windows, Linux and macOS (the Core and
   Presentation projects are already cross-platform). Done **before** the J2534 build,
   while there are only four screens. CI builds and publishes Windows, Linux and macOS
   packages.
14. **Coding-grade adapters off Windows (J2534 drivers are Windows-only), all three chosen:**
   - **SocketCAN** on Linux: cheap USB-CAN adapters the OS already supports.
   - **Direct USB support for one J2534 device** on all three systems (candidate: Tactrix
     OpenPort 2.0; check that its protocol is open and documented first).
   - **Our own ESP32-based PSA Scan adapter** with our firmware (USB / Wi-Fi / Bluetooth),
     identical on every OS — its own hardware project and plan.
   Windows keeps standard J2534 through the vendor drivers. The reliability test and
   write gate apply to every adapter type.
15. **Multiple languages (added 2026-12-07 at Alan's request):** the app in languages other
   than English. All on-screen text goes into resource files (no hard-coded strings), with a
   language picker in Settings that defaults to the system language. Fault-code
   descriptions, reading names and coding option names in the car data files get
   per-language text, falling back to English when a translation is missing. Testers and
   contributors can add a language by translating the files, with a short guide in the
   repo. First languages after English (Alan's choice): French, Spanish, Portuguese and
   Hindi, plus any other language a tester or contributor volunteers to translate.
16. **Build order now:** Avalonia switch → J2534 (Windows) → live data → coding (safe test
   setting, then towing, then SMEG) → service functions → SocketCAN / direct-USB adapter →
   ESP32 adapter → Docs tab → actuator tests → languages → flashing (later). Moving
   on-screen text into resource files can happen any time new screens are built, so the
   translation step later is just adding languages.

## 10. Left to the builder

- UI component library (e.g. a Fluent WPF library) and charting library.
- JSON vs YAML for the database; exact schema.
- MVVM structure, project/solution layout, test framework.
- Whether J2534 uses a 32-bit helper process or the whole app ships as x86.
- How the simulator recordings are captured and stored.
- Exact wording of warnings and confirmations (must stay plain English).
- How to capture the Launch tool's traffic (e.g. ELM327 monitor mode, or a cheap CAN
  sniffer board if the clone can't keep up).
