# PSA Scan — Plan 1: Foundation + Fault Scanner Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A Windows app that connects to a C4 Picasso B78 through an ELM327 adapter (or a simulator), reads the VIN, scans every known module for fault codes, clears them, saves a report, and logs all traffic — with the adapter reliability test in place before any later plan adds writes.

**Architecture:** A cross-platform `PsaScan.Core` library (transport, protocols, database, scanning) and `PsaScan.Presentation` view-models, both unit-tested on Linux/CI. A thin WPF shell `PsaScan.App` (net8.0-windows) on top. Adapters work at the *diagnostic message* level (request bytes in, response bytes out); the ELM327 and J2534 both do ISO-TP framing themselves, so Core never handles raw CAN frames. Car knowledge lives in JSON files under `data/`.

**Tech Stack:** C# 12, .NET 8 LTS, WPF, WPF-UI (lepoco/wpfui, Fluent look), CommunityToolkit.Mvvm, System.IO.Ports, System.Text.Json, xUnit + FluentAssertions.

**Spec:** `docs/superpowers/specs/2026-12-03-psa-scan-design.md`

**Later plans (not this one):** Plan 2 Live data · Plan 3 Coding (seed/key, backup/restore, 2–3 BSI options) · Plan 4 Service functions (service reset, battery reset) · Plan 5 Polish & v1 release · v2 J2534.

## Global Constraints

- Licence GPL-3.0; `LICENSE` file at repo root.
- Target `net8.0` for Core/Presentation/tests; `net8.0-windows` for the App with `<EnableWindowsTargeting>true</EnableWindowsTargeting>` so it builds on Linux CI.
- All user-facing text in plain English; never invent a label — unknown things show "Unknown" plus the raw hex.
- No Diagbox files and no forum database dumps in `data/`. Every module entry has a `source` field and a `verified` flag.
- Product name is the placeholder "PSA Scan"; do not use "Citroën"/"Peugeot" in the product name (they may appear in vehicle profile names).
- No write services (0x2E, 0x31, 0x3B, 0x27, 0x2F) may be sent by anything in this plan. Clear faults (0x14) is the only state-changing request allowed.
- Default diagnostic bus: CAN 11-bit, 500 kbit/s (ELM protocol 6). Modules on other bus speeds are reported "Unsupported", not attempted.
- Default response timeout 1000 ms; after an NRC 0x78 "response pending", keep waiting up to 5000 ms.
- Commit messages end with:
  `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`

## Review Focus

1. **A module doesn't answer** (absent on this car, ignition off) → that row shows "No response" after the timeout and the scan carries on. *Test: Task 8 `Scan_ContinuesWhenModuleSilent`.*
2. **Adapter unplugged mid-scan** (serial port disappears) → scan stops with "Adapter disconnected", earlier results kept, no crash. *Test: Task 8 `Scan_StopsCleanlyOnDisconnect`.*
3. **Clone ELM327 odd replies** (`?`, `SEARCHING...`, `CAN ERROR`, `BUS INIT...ERROR`, lowercase hex, stray spaces/blank lines) → parsed or turned into a clear error, never a hang. *Tests: Task 3 parser theory cases.*
4. **Fault code with no description** → shown as the raw code plus "No description yet". *Test: Task 6 `Describe_UnknownCode_ReturnsNoDescription`.*
5. **Slow module sends 0x78 (response pending)** before the real answer (common on clear faults) → waits and succeeds. *Test: Task 3 `Send_WaitsThroughResponsePending`.*

---

## File Structure

```
PsaScan.sln
LICENSE  README.md  .gitignore  .github/workflows/ci.yml
src/PsaScan.Core/
  Transport/IDiagnosticChannel.cs      message-level adapter interface + exceptions
  Transport/IByteStream.cs             serial/TCP abstraction
  Transport/SerialByteStream.cs        System.IO.Ports implementation
  Transport/TcpByteStream.cs           Wi-Fi ELM implementation
  Transport/Elm327/Elm327Channel.cs    ELM init + request/response
  Transport/Elm327/ElmResponseParser.cs
  Transport/Simulator/SimulatorChannel.cs
  Transport/LoggingChannel.cs          decorator that records traffic
  Logging/TrafficEntry.cs  Logging/TrafficLog.cs
  Protocols/IModuleProtocol.cs  Protocols/UdsProtocol.cs  Protocols/KwpProtocol.cs
  Protocols/Dtc.cs  Protocols/DtcDecoder.cs  Protocols/NegativeResponse.cs
  Database/ModuleDefinition.cs  Database/VehicleProfile.cs  Database/VehicleDatabase.cs
  Database/DtcCatalog.cs
  Vehicle/VinReader.cs
  Scanning/FaultScanner.cs  Scanning/ModuleScanResult.cs
  Adapters/AdapterReliabilityTest.cs  Adapters/WriteGate.cs
  Reports/ScanReportWriter.cs
src/PsaScan.Presentation/              view-models (net8.0, testable)
  ShellViewModel.cs  ConnectionViewModel.cs  FaultsViewModel.cs  LogViewModel.cs
src/PsaScan.App/                       WPF shell (net8.0-windows)
  App.xaml  MainWindow.xaml  Views/*.xaml
data/vehicles/citroen-c4-picasso-b78/vehicle.json
data/vehicles/citroen-c4-picasso-b78/modules/*.json
data/dtc/generic.json
data/recordings/b78-demo.json          simulator recording
tests/PsaScan.Core.Tests/  tests/PsaScan.Presentation.Tests/
```

---

### Task 1: Solution scaffold, traffic log

**Files:**
- Create: `PsaScan.sln`, the three `src` projects, two test projects, `.gitignore` (dotnet), `LICENSE` (GPL-3.0 text), `src/PsaScan.Core/Logging/TrafficEntry.cs`, `src/PsaScan.Core/Logging/TrafficLog.cs`
- Test: `tests/PsaScan.Core.Tests/Logging/TrafficLogTests.cs`

**Interfaces:**
- Produces:
  - `enum TrafficDirection { Request, Response, Info, Error }`
  - `record TrafficEntry(DateTimeOffset Time, TrafficDirection Direction, ushort CanId, byte[] Data, string? Note)` — `Data` serialised as spaced upper-case hex (`"19 02 09"`).
  - `class TrafficLog { void Add(TrafficEntry e); IReadOnlyList<TrafficEntry> Entries { get; } event Action<TrafficEntry>? EntryAdded; string ToJson(); static TrafficLog FromJson(string json); void SaveTo(string path); }`

- [ ] **Step 1:** Install .NET 8 SDK if missing (`dotnet --list-sdks` shows 8.x). Create solution and projects; App csproj uses `UseWPF` + `EnableWindowsTargeting`; add package refs: Core → System.IO.Ports; Presentation → CommunityToolkit.Mvvm; App → WPF-UI; tests → xunit, FluentAssertions, Microsoft.NET.Test.Sdk.
- [ ] **Step 2: Write failing tests**

```csharp
[Fact] public void Add_RaisesEventAndStores() { /* Add one entry; Entries.Count == 1; event fired once with same entry */ }
[Fact] public void Json_RoundTrips_WithHexData() {
    var log = new TrafficLog();
    log.Add(new(T0, TrafficDirection.Request, 0x752, new byte[]{0x19,0x02,0x09}, null));
    log.ToJson().Should().Contain("\"19 02 09\"").And.Contain("\"752\"");
    TrafficLog.FromJson(log.ToJson()).Entries.Single().Data.Should().Equal(0x19,0x02,0x09);
}
```
(`CanId` serialised as 3-digit hex string.)
- [ ] **Step 3:** Run `dotnet test` → FAIL (types missing).
- [ ] **Step 4:** Implement with System.Text.Json custom converters for `byte[]` and `ushort` CAN ID.
- [ ] **Step 5:** Run `dotnet build PsaScan.sln && dotnet test` → all PASS, App builds.
- [ ] **Step 6:** Commit `feat: solution scaffold and traffic log`.

### Task 2: Channel interface, simulator, logging decorator

**Files:**
- Create: `Transport/IDiagnosticChannel.cs`, `Transport/Simulator/SimulatorChannel.cs`, `Transport/LoggingChannel.cs`
- Test: `tests/PsaScan.Core.Tests/Transport/SimulatorChannelTests.cs`, `LoggingChannelTests.cs`

**Interfaces:**
- Consumes: `TrafficLog`, `TrafficEntry` (Task 1).
- Produces:
  - `interface IDiagnosticChannel : IAsyncDisposable { string Description { get; } bool IsOpen { get; } Task OpenAsync(CancellationToken ct); Task<byte[]> SendAsync(ushort requestId, ushort responseId, byte[] request, TimeSpan timeout, CancellationToken ct); }`
  - `class NoResponseException : Exception` (timeout / NO DATA), `class AdapterDisconnectedException : Exception`, `class AdapterException : Exception` (adapter-level error text in `Message`).
  - `SendAsync` returns the final response (positive **or** a 0x7F negative response other than 0x78).
  - `SimulatorChannel(TrafficLog recording)` — answers a request with the Response entry that followed the first matching Request (same CanId + Data) in the recording; repeats are allowed; no match → `NoResponseException`.
  - `LoggingChannel(IDiagnosticChannel inner, TrafficLog log)` — logs Request before sending, Response after; logs `Error` with exception message on failure, then rethrows.

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public async Task Simulator_ReplaysRecordedResponse()   // request 752 "19 02 09" → "59 02 FF"
[Fact] public async Task Simulator_UnknownRequest_ThrowsNoResponse()
[Fact] public async Task Logging_RecordsRequestAndResponse()   // log has 2 entries, directions Request then Response, CanIds 752 then 652
[Fact] public async Task Logging_RecordsErrorAndRethrows()
```
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit `feat: diagnostic channel interface, simulator and traffic logging`.

### Task 3: ELM327 channel

**Files:**
- Create: `Transport/IByteStream.cs`, `SerialByteStream.cs`, `TcpByteStream.cs`, `Transport/Elm327/ElmResponseParser.cs`, `Transport/Elm327/Elm327Channel.cs`
- Test: `tests/PsaScan.Core.Tests/Transport/ElmResponseParserTests.cs`, `Elm327ChannelTests.cs`, `tests/.../Fakes/ScriptedByteStream.cs`

**Interfaces:**
- Consumes: `IDiagnosticChannel`, exceptions (Task 2).
- Produces:
  - `interface IByteStream : IAsyncDisposable { Task OpenAsync(CancellationToken ct); Task WriteAsync(string text, CancellationToken ct); Task<string> ReadUntilPromptAsync(TimeSpan timeout, CancellationToken ct); }` — returns text up to (not including) `>`. Throws `AdapterDisconnectedException` if the port/socket closes, `TimeoutException` on timeout.
  - `SerialByteStream(string portName, int baud = 38400)`, `TcpByteStream(string host, int port = 35000)`.
  - `static class ElmResponseParser { static ElmReply Parse(string raw); }` with `abstract record ElmReply; record ElmData(byte[] Payload); record ElmNoData; record ElmError(string Text);`
  - `Elm327Channel(IByteStream stream)`; `string? AdapterVersion { get; }` (from `ATI`); `Task<string> SendCommandAsync(string at, CancellationToken ct)` (public — used by Task 9).

**Init sequence (exact):** `ATZ` (wait 1500 ms), `ATE0`, `ATL0`, `ATS1`, `ATH0`, `ATCAF1`, `ATSP6`, `ATAT1`, `ATI`. Any reply other than `OK` (or the version for ATZ/ATI) → `AdapterException`.

**Per request:** if `requestId` changed since last call send `ATSH {req:X3}`, `ATCRA {resp:X3}`, `ATFCSH {req:X3}`, `ATFCSD 30 00 00`, `ATFCSM1`; `ATST` set from timeout (`ATST {min(255, ms/4):X2}`). Then send request as hex. If parsed payload is `7F xx 78`, keep calling `ReadUntilPromptAsync` until a different reply or 5000 ms total.

**Parser rules:** strip `\r\n`, spaces, `SEARCHING...`, `BUS INIT: ...` prefixes; case-insensitive hex. Multi-frame (ATCAF1, ATH0) arrives as a length line (`014`) then `0:` `1:` … lines — strip index prefixes, concatenate, truncate to the length. `NO DATA` → `ElmNoData`. `?`, `CAN ERROR`, `BUFFER FULL`, `STOPPED`, `UNABLE TO CONNECT`, `...ERROR` → `ElmError(text)`. Non-hex leftovers → `ElmError("Unreadable reply: …")`.

- [ ] **Step 1: Write failing tests**

```csharp
[Theory]
[InlineData("59 02 FF 01 23 45 09\r\r", "59 02 FF 01 23 45 09")]
[InlineData("SEARCHING...\r59 02 ff\r", "59 02 FF")]
[InlineData("014\r0: 49 02 01 56 46 37\r1: 41 42 43 44 45 46 47\r2: 48 31 32 33 34 35 36\r", "49 02 01 56 46 37 41 42 43 44 45 46 47 48 31 32 33 34 35 36")]
public void Parse_Data(string raw, string expectedHex)
[Theory] [InlineData("NO DATA\r")] public void Parse_NoData(string raw)
[Theory] [InlineData("?\r")] [InlineData("CAN ERROR\r")] [InlineData("BUS INIT: ...ERROR\r")] [InlineData("BUFFER FULL\r")]
public void Parse_Error(string raw)

[Fact] public async Task Open_SendsInitSequenceInOrder()        // ScriptedByteStream records writes
[Fact] public async Task Send_SetsHeadersOnlyWhenModuleChanges()  // two sends to 752 → one ATSH; then 6A8 → new ATSH
[Fact] public async Task Send_WaitsThroughResponsePending()       // "7F 14 78" then "54" → returns 54
[Fact] public async Task Send_NoData_ThrowsNoResponse()
[Fact] public async Task Send_StreamClosed_ThrowsAdapterDisconnected()
[Fact] public async Task Open_InitCommandRejected_ThrowsAdapterException()  // ATSP6 → "?"
```
- [ ] **Step 2:** Run → FAIL.
- [ ] **Step 3:** Implement parser, then channel, then the two byte streams (byte streams are not unit-tested; keep them thin).
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit `feat: ELM327 channel with clone-tolerant parser`.

### Task 4: Negative responses and DTC decoding

**Files:**
- Create: `Protocols/NegativeResponse.cs`, `Protocols/Dtc.cs`, `Protocols/DtcDecoder.cs`
- Test: `tests/PsaScan.Core.Tests/Protocols/DtcDecoderTests.cs`, `NegativeResponseTests.cs`

**Interfaces:**
- Produces:
  - `class NegativeResponseException(byte service, byte code) : Exception` with `byte Service`, `byte Code`, `string Meaning` (map at least 0x10 General reject, 0x11 Service not supported, 0x12 Sub-function not supported, 0x13 Wrong length, 0x22 Conditions not correct, 0x31 Out of range, 0x33 Security access denied, 0x7E/0x7F Not supported in this session; otherwise "Unknown (0xNN)").
  - `static class NegativeResponse { static void ThrowIfNegative(byte[] response, byte requestedService); }` — also throws `UnexpectedResponseException` if `response[0] != requestedService + 0x40`.
  - `record Dtc(string Code, byte? FailureType, byte Status, string RawHex) { bool IsCurrent; bool IsStored; bool IsPending; }`
  - `static class DtcDecoder { static string FormatCode(byte hi, byte lo); static IReadOnlyList<Dtc> DecodeUds(byte[] response); static IReadOnlyList<Dtc> DecodeKwp(byte[] response); }`

**Rules:** `FormatCode`: top 2 bits of `hi` → P/C/B/U; next 2 bits → first digit; rest → 3 hex digits (`0x01,0x23` → `P0123`, `0xC1,0x55` → `U0155`, `0x5A,0x02` → `C1A02`).
UDS (`59 02 <mask>` then 4-byte records `hi lo failureType status`): status bit0 → current, bit2 → pending, bit3 → stored. Skip records with status 0.
KWP (`57 <count>` then 3-byte records `hi lo status`): current = bit6 (0x40) set, stored = any record returned. **Assumption to confirm against a real capture of Alan's car in Task 12; keep the decoder isolated so it's a one-place fix.**

- [ ] **Step 1: Write failing tests**

```csharp
[Theory] [InlineData(0x01,0x23,"P0123")] [InlineData(0xC1,0x55,"U0155")] [InlineData(0x5A,0x02,"C1A02")] [InlineData(0x80,0x00,"B0000")]
public void FormatCode(byte hi, byte lo, string expected)
[Fact] public void DecodeUds_TwoRecords()   // 59 02 FF 24 63 00 09 | 01 23 14 08 → P2463 current+stored, P0123 stored only, failure type 0x14
[Fact] public void DecodeUds_NoRecords_Empty() // 59 02 FF
[Fact] public void DecodeKwp_Records()      // 57 02 01 23 60 | 11 22 20
[Fact] public void ThrowIfNegative_MapsMeaning()  // 7F 19 11 → Service 0x19, "Service not supported"
[Fact] public void ThrowIfNegative_WrongService_Throws()
```
- [ ] **Step 2:** Run → FAIL. **Step 3:** Implement. **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit `feat: DTC decoding and negative response handling`.

### Task 5: UDS and KWP module protocols

**Files:**
- Create: `Protocols/IModuleProtocol.cs`, `Protocols/UdsProtocol.cs`, `Protocols/KwpProtocol.cs`
- Test: `tests/PsaScan.Core.Tests/Protocols/ModuleProtocolTests.cs` (uses SimulatorChannel)

**Interfaces:**
- Consumes: `IDiagnosticChannel` (Task 2), `DtcDecoder`, `NegativeResponse` (Task 4).
- Produces:
  - `enum ProtocolKind { Auto, Uds, Kwp }`
  - `interface IModuleProtocol { ProtocolKind Kind { get; } Task StartSessionAsync(CancellationToken ct); Task<IReadOnlyList<Dtc>> ReadFaultsAsync(CancellationToken ct); Task ClearFaultsAsync(CancellationToken ct); }`
  - `UdsProtocol(IDiagnosticChannel ch, ushort req, ushort resp, TimeSpan timeout)`; `KwpProtocol(...)` same.
  - `static class ProtocolFactory { static Task<IModuleProtocol> DetectAsync(IDiagnosticChannel ch, ushort req, ushort resp, TimeSpan timeout, CancellationToken ct); }` — tries UDS session first, then KWP; throws `NoResponseException` if neither answers.

**Exact requests (source: ludwig-v/arduino-psa-diag README):**

| | UDS | KWP |
|---|---|---|
| Session | `10 03` | `10 C0` |
| Read faults | `19 02 09` | `17 FF 00` |
| Clear faults | `14 FF FF FF` | `14 FF 00` |

- [ ] **Step 1: Write failing tests** — `Uds_ReadFaults_SendsExactRequest`, `Kwp_ClearFaults_SendsExactRequest`, `Detect_PicksUdsWhenItAnswers`, `Detect_FallsBackToKwp` (UDS gets `7F 10 11`), `Detect_NeitherAnswers_ThrowsNoResponse`.
- [ ] **Step 2:** Run → FAIL. **Step 3:** Implement. **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit `feat: UDS and KWP fault protocols with auto-detect`.

### Task 6: Vehicle database and B78 profile

**Files:**
- Create: `Database/ModuleDefinition.cs`, `VehicleProfile.cs`, `VehicleDatabase.cs`, `DtcCatalog.cs`, `data/vehicles/citroen-c4-picasso-b78/vehicle.json`, `.../modules/*.json`, `data/dtc/generic.json`
- Test: `tests/PsaScan.Core.Tests/Database/VehicleDatabaseTests.cs`, `DtcCatalogTests.cs`

**Interfaces:**
- Consumes: `ProtocolKind` (Task 5).
- Produces:
  - `record ModuleDefinition(string Id, string Name, ProtocolKind Protocol, ushort RequestId, ushort ResponseId, int BusSpeedKbps, bool Verified, string Source, IReadOnlyDictionary<string,string> Dtcs)`
  - `record VehicleProfile(string Id, string Name, IReadOnlyList<string> VinPatterns, IReadOnlyList<ModuleDefinition> Modules)`
  - `class VehicleDatabase { static VehicleDatabase LoadFrom(string dataRoot); IReadOnlyList<VehicleProfile> Profiles { get; } IReadOnlyList<VehicleProfile> MatchVin(string vin); }` — throws `DatabaseException(file, reason)` on bad JSON, bad hex ID, duplicate module `Id`, or duplicate `RequestId` within a vehicle.
  - `class DtcCatalog { static DtcCatalog Load(string genericPath); string Describe(Dtc dtc, ModuleDefinition module); }` — module-specific description first, then generic, else `"No description yet"`.

**JSON shape** (module file): `{"id":"bsi","name":"Body computer (BSI)","protocol":"auto","requestId":"752","responseId":"652","busSpeedKbps":500,"verified":false,"source":"ludwig-v/arduino-psa-diag ECU_LIST.md","dtcs":{}}`. `vehicle.json`: `{"id":"citroen-c4-picasso-b78","name":"Citroën C4 Picasso II (B78)","vinPatterns":["^VF7"]}` — the pattern is a broad placeholder; manual selection covers mismatches.

**Initial B78 modules** (all `protocol: auto`, `verified: false`, source as above): Engine `6A8/688`, BSI `752/652`, ABS/ESP `6AD/68D`, Airbag `744/644`, Gearbox `6A9/689`, Instrument cluster `75F/65F`, Steering column `742/642`, Power steering `6B5/695`, Climate `76D/66D`.

`generic.json`: object of SAE generic code → description. Seed it with entries written in our own words for common diesel codes (at least P0087, P0093, P0101, P0102, P0201–P0204, P0234, P0299, P0380, P0401, P0403, P0420, P0470, P0560, P2002, P2463); more are added over time.

- [ ] **Step 1: Write failing tests** — `Load_RealDataFolder_HasB78WithNineModules` (point at repo `data/`), `Load_DuplicateRequestId_Throws`, `Load_BadHex_ThrowsWithFileName`, `MatchVin_VF7Prefix_ReturnsB78`, `Describe_ModuleSpecificWinsOverGeneric`, `Describe_UnknownCode_ReturnsNoDescription`.
- [ ] **Step 2:** Run → FAIL. **Step 3:** Implement + write data files. Copy `data/` to test output via csproj `<None Include="..\..\data\**" CopyToOutputDirectory="PreserveNewest" LinkBase="data" />` (same in App). **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit `feat: JSON vehicle database with initial C4 Picasso B78 profile`.

### Task 7: VIN reader

**Files:**
- Create: `Vehicle/VinReader.cs`
- Test: `tests/PsaScan.Core.Tests/Vehicle/VinReaderTests.cs`

**Interfaces:**
- Consumes: `IDiagnosticChannel`.
- Produces: `static class VinReader { static Task<string?> ReadAsync(IDiagnosticChannel ch, CancellationToken ct); static bool IsValid(string vin); }` — sends OBD `09 02` to `7DF`, listens on `7E8`; expects `49 02 01` + 17 ASCII bytes; returns null on no response or invalid VIN. `IsValid`: 17 chars, A–Z/0–9, no I, O, Q.

- [ ] **Step 1:** Tests `Read_ReturnsVin`, `Read_NoResponse_ReturnsNull`, `IsValid_RejectsLetterO`, `IsValid_RejectsShort`.
- [ ] **Step 2–4:** FAIL → implement → PASS.
- [ ] **Step 5:** Commit `feat: read VIN over OBD mode 09`.

### Task 8: Fault scanner

**Files:**
- Create: `Scanning/ModuleScanResult.cs`, `Scanning/FaultScanner.cs`
- Test: `tests/PsaScan.Core.Tests/Scanning/FaultScannerTests.cs`

**Interfaces:**
- Consumes: `IDiagnosticChannel`, `ProtocolFactory`, `IModuleProtocol`, `VehicleProfile`, `ModuleDefinition`, `DtcCatalog`, exceptions.
- Produces:
  - `enum ModuleScanStatus { Ok, FaultsFound, NoResponse, Error, Unsupported, NotScanned }`
  - `record ScannedFault(Dtc Dtc, string Description)`
  - `record ModuleScanResult(ModuleDefinition Module, ModuleScanStatus Status, ProtocolKind DetectedProtocol, IReadOnlyList<ScannedFault> Faults, string? Message)`
  - `class FaultScanner(IDiagnosticChannel ch, DtcCatalog catalog, TimeSpan timeout) { Task<IReadOnlyList<ModuleScanResult>> ScanAsync(VehicleProfile v, IProgress<ModuleScanResult>? progress, CancellationToken ct); Task<ModuleScanResult> ClearAndRescanAsync(ModuleDefinition m, CancellationToken ct); Task<IReadOnlyList<ModuleScanResult>> ClearAllAndRescanAsync(VehicleProfile v, IProgress<ModuleScanResult>? progress, CancellationToken ct); }`
  - Behaviour: `BusSpeedKbps != 500` → `Unsupported`; `NoResponseException` → `NoResponse`; `NegativeResponseException`/`AdapterException` → `Error` with message; `AdapterDisconnectedException` → mark remaining modules `NotScanned` with message "Adapter disconnected" and return (do not throw). Detected protocol is cached per module for the session.

- [ ] **Step 1: Write failing tests** (SimulatorChannel + a `ThrowingChannel` fake)

```csharp
[Fact] public async Task Scan_ReportsFaultsWithDescriptions()
[Fact] public async Task Scan_ContinuesWhenModuleSilent()       // module 2 of 3 silent → NoResponse, module 3 still scanned
[Fact] public async Task Scan_StopsCleanlyOnDisconnect()        // disconnect on module 2 → module1 result kept, 2..n NotScanned, no exception
[Fact] public async Task Scan_SkipsUnsupportedBusSpeed()        // 125 kbit/s module → Unsupported, no request sent
[Fact] public async Task Scan_ReportsProgressPerModule()
[Fact] public async Task ClearAndRescan_SendsClearThenReads()   // traffic order: 14..., then 19/17...
```
- [ ] **Step 2–4:** FAIL → implement → PASS.
- [ ] **Step 5:** Commit `feat: fault scanner with per-module status`.

### Task 9: Adapter reliability test and write gate

**Files:**
- Create: `Adapters/AdapterReliabilityTest.cs`, `Adapters/WriteGate.cs`
- Test: `tests/PsaScan.Core.Tests/Adapters/AdapterReliabilityTestTests.cs`

**Interfaces:**
- Consumes: `Elm327Channel.SendCommandAsync`, `Elm327Channel.AdapterVersion`, `IDiagnosticChannel.SendAsync`, `VinReader`.
- Produces:
  - `record ReliabilityCheck(string Name, bool Passed, string Detail)`
  - `record ReliabilityReport(bool Passed, IReadOnlyList<ReliabilityCheck> Checks, DateTimeOffset Time)`
  - `class AdapterReliabilityTest { static Task<ReliabilityReport> RunAsync(Elm327Channel ch, CancellationToken ct); }`
  - `static class WriteGate { static bool IsWriteAllowed(IDiagnosticChannel ch, ReliabilityReport? report); }` — `true` for `SimulatorChannel`; for ELM only if `report?.Passed == true` and taken on this connection. (No caller in this plan; Plan 3 uses it.)

**Checks (all must pass):** "Adapter identifies" (`ATI` reply contains `ELM327` or `STN`); "Flow-control commands" (`ATFCSH 7DF`, `ATFCSD 30 00 00`, `ATFCSM1` each reply `OK`); "Custom receive filter" (`ATCRA 7E8` → `OK`); "Multi-frame reply" (VIN read returns a valid VIN); "Repeat stability" (VIN read 20 times, all identical, none missing).

- [ ] **Step 1:** Tests via `ScriptedByteStream`: `Run_GenuineAdapter_Passes`, `Run_CloneRejectsFlowControl_Fails` (`ATFCSH` → `?`, detail names the command), `Run_DroppedFrameOnce_FailsRepeatStability`, `WriteGate_ElmWithoutReport_False`, `WriteGate_Simulator_True`.
- [ ] **Step 2–4:** FAIL → implement → PASS.
- [ ] **Step 5:** Commit `feat: adapter reliability test and write gate`.

### Task 10: Scan report writer

**Files:**
- Create: `Reports/ScanReportWriter.cs`
- Test: `tests/PsaScan.Core.Tests/Reports/ScanReportWriterTests.cs`

**Interfaces:**
- Consumes: `ModuleScanResult` (Task 8).
- Produces: `static class ScanReportWriter { static string ToText(string? vin, string vehicleName, string adapter, DateTimeOffset time, IReadOnlyList<ModuleScanResult> results); }` — header (app name + version, date `yyyy-MM-dd HH:mm`, VIN or "Unknown", vehicle, adapter), then one block per module: name, status in words, each fault as `P2463  current, stored  Diesel particulate filter – soot build-up` (description from result), and a closing line "Generated by PSA Scan — unverified module data is marked (unverified)".

- [ ] **Step 1:** Tests `ToText_IncludesHeaderAndEachModule`, `ToText_MarksUnverifiedModules`, `ToText_NoResponseModuleSaysNoResponse`.
- [ ] **Step 2–4:** FAIL → implement → PASS.
- [ ] **Step 5:** Commit `feat: plain-text scan report`.

### Task 11: View-models

**Files:**
- Create: `src/PsaScan.Presentation/ShellViewModel.cs`, `ConnectionViewModel.cs`, `FaultsViewModel.cs`, `LogViewModel.cs`, `IFileSaver.cs`
- Test: `tests/PsaScan.Presentation.Tests/*ViewModelTests.cs`

**Interfaces:**
- Consumes: everything in Core above.
- Produces (CommunityToolkit.Mvvm `ObservableObject` / `[RelayCommand]`):
  - `ConnectionViewModel`: `AdapterKind` (`Serial`, `WiFi`, `Simulator`), `PortName`, `Host`, `AvailablePorts`, `ConnectCommand`, `DisconnectCommand`, `RunReliabilityTestCommand`, `IsConnected`, `Status` (text), `Vin`, `SelectedVehicle`, `Vehicles`, `ReliabilityReport`. Connect = open channel wrapped in `LoggingChannel`, read VIN, auto-select first `MatchVin` result (else leave manual choice). Channel construction goes through `Func<ConnectionSettings, IDiagnosticChannel>` injected for tests.
  - `FaultsViewModel`: `ObservableCollection<ModuleRowViewModel> Modules` (name, status text, fault count, faults, `IsUnverified`), `ScanAllCommand`, `ClearSelectedCommand`, `ClearAllCommand`, `SaveReportCommand` (uses `IFileSaver`), `IsBusy`, cancellation via `CancelCommand`. Clear commands require `Func<string,bool> confirm` returning true (message: "Clear fault codes from {module}? Codes come back if the fault is still there.").
  - `LogViewModel`: live `ObservableCollection<TrafficEntry>` from `TrafficLog.EntryAdded` (marshalled via injected `Action<Action> dispatch`), `SaveCommand`.
  - `ShellViewModel`: holds the three, plus nav items `Vehicle, Faults, Live data, Coding, Service, Log, Settings`; Live data/Coding/Service `IsEnabled=false`, tooltip "Coming in a later version".

- [ ] **Step 1:** Tests: `Connect_Simulator_ReadsVinAndSelectsB78`, `ScanAll_FillsRowsFromScanner`, `ClearSelected_DeclinedConfirm_SendsNothing`, `Log_ShowsEntriesAsTheyArrive`, `Shell_LaterFeaturesDisabled`.
- [ ] **Step 2–4:** FAIL → implement → PASS.
- [ ] **Step 5:** Commit `feat: view-models for connection, faults and log`.

### Task 12: WPF shell and simulator recording

**Files:**
- Create: `src/PsaScan.App/App.xaml(.cs)`, `MainWindow.xaml(.cs)`, `Views/VehiclePage.xaml`, `Views/FaultsPage.xaml`, `Views/LogPage.xaml`, `Views/SettingsPage.xaml`, `Services/WpfFileSaver.cs`, `data/recordings/b78-demo.json`
- Test: build only (UI not unit-tested); manual checklist below.

**Interfaces:**
- Consumes: `ShellViewModel` and children (Task 11).

**Look (from spec):** WPF-UI `FluentWindow` with Mica, `NavigationView` left sidebar in the nav order above; adapter status chip at the sidebar foot (green "Connected – {Description}", grey "Not connected"); light/dark follows Windows, toggle in Settings. Faults page = DataGrid (Module, Status chip, Codes) with expandable row details listing each fault (code, current/stored, description); buttons `Scan all`, `Clear selected`, `Clear all`, `Save report`; unverified modules show a small "unverified" tag. Log page = monospace list `time  →/←  ID  hex  note`, `Save log`. Vehicle page = adapter type, port/host, Connect, VIN, vehicle dropdown, `Test adapter` button + report list.

`b78-demo.json`: a hand-made recording (TrafficLog JSON) where VIN read works, Engine reports P2463 (current+stored), BSI no faults, ABS one fault `C1A02`, others silent — so the simulator demo exercises every status.

- [ ] **Step 1:** Build XAML + DI wiring in `App.xaml.cs` (construct real `Elm327Channel` over `SerialByteStream`/`TcpByteStream`, or `SimulatorChannel` from the recording).
- [ ] **Step 2:** Run `dotnet build src/PsaScan.App` → succeeds with 0 warnings-as-errors.
- [ ] **Step 3 (Alan, on Windows):** run the app in Simulator mode: connect → VIN shown, B78 selected → Scan all → Engine 1 fault, ABS 1 fault, BSI OK, rest "No response" → Save report opens file → Log shows traffic.
- [ ] **Step 4 (Alan, in the car, ignition on, engine off):** connect with the ELM327, Scan all, Save report and Save log; send both back. Compare codes with the Launch tool. Update module JSON `protocol` and `verified: true` for modules that answered and matched; fix the KWP decoder if the capture disagrees with Task 4's assumption (add the capture as a test case).
- [ ] **Step 5:** Commit `feat: WPF shell with vehicle, faults and log pages`.

### Task 13: CI, single-file build, README

**Files:**
- Create: `.github/workflows/ci.yml`, `README.md`
- Modify: `src/PsaScan.App/PsaScan.App.csproj` (publish settings)

- [ ] **Step 1:** Workflow on `windows-latest`: `dotnet test` then `dotnet publish src/PsaScan.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true`; upload `PsaScan.exe` + `data/` as an artifact.
- [ ] **Step 2:** README: what it is, status ("faults only, C4 Picasso B78, unverified data"), supported adapters, how to run simulator mode, safety note, how to add a vehicle/module (JSON shape from Task 6, `source` mandatory), licence, credit to ludwig-v and PSA-RE.
- [ ] **Step 3:** Run `dotnet test` locally → PASS; push branch and confirm the workflow goes green (if Alan has created the GitHub repo).
- [ ] **Step 4:** Commit `chore: CI, single-file publish and README`.
