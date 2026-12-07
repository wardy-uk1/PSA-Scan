# PSA Scan — Bring master's Docs tab + installer into the Avalonia app — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development. Steps use checkbox (`- [ ]`) syntax.

**Goal:** Merge `origin/master` (6 commits made in the old WPF app: ServiceBook Docs tab, fault → repair info, extra DTC lists, Windows installer, tick-box fix, roadmap languages) into `feat/avalonia-cross-platform`, so the Docs tab works on Windows, Linux and macOS.

**Architecture:** The Docs pages are served by a private localhost HTTP server inside PSA Scan, which replaces WebView2's custom `sb://` scheme and `chrome.webview` bridge. They are shown in an embedded cross-platform web view (Avalonia.Controls.WebView, MIT from 11.4) when available, and otherwise opened in the system browser. Core, Presentation, data and the ServiceBook assets come over from master unchanged.

**Tech Stack:** .NET 8, Avalonia 11.3.x, Avalonia.Controls.WebView (MIT version, 11.4.x if it works with the app's Avalonia), `System.Net.HttpListener`, xUnit + Avalonia.Headless.

**Spec / decisions:** roadmap item 8 in `docs/superpowers/specs/2026-12-03-psa-scan-design.md`, and Alan's choices on 2026-12-07:
- Docs shown **inside the app, with the browser as backup**.
- PDF becomes **Print → Save as PDF**.
- **Only this chat** works on PSA Scan from now on.
- Copyright check is clean: `servicebook/` holds viewer code and an index only, and manuals are downloaded or fetched at runtime into the user's own folder.

## Global Constraints

- All constraints from `docs/superpowers/plans/2026-12-07-avalonia-cross-platform.md` still apply (no write services, plain English, warnings as errors, data beside the executable, UTF-8 BOM saves, commit trailers).
- No Citroën/PSA manual content may be committed. The server only proxies or serves what the user's own app-data packs contain, or what is fetched at runtime, as master already does.
- **Localhost server security:**
  - Bind to `127.0.0.1` only, on a random free port.
  - Every request needs a per-run random token, passed as a query parameter on the first page load and then a cookie.
  - Reject any `Host` header other than `127.0.0.1:<port>`.
  - Keep the path-traversal guard.
  - `/api/*` accepts POST from same-origin pages only.
- Keep master's pack folder layout, so ServiceBook and PSA Scan share packs. User folder by OS:
  - Windows: `%APPDATA%\ServiceBook`
  - Linux: `~/.config/ServiceBook`
  - macOS: `~/Library/Application Support/ServiceBook`
- No network in tests. The live-fetch base URL and the HTTP client are injectable.
- Commits end with:
  `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`
  `Claude-Session: https://claude.ai/code/session_01YWuUH6SKu6pyRhESeMHRdj`

## Review Focus

1. **Another local web page calling the API** (cross-site request to `127.0.0.1:<port>/api/call`). Expected: rejected without the token, and with a wrong Host or Origin. *Test (Task 2).*
2. **Path traversal** (`/../../etc/passwd`, encoded `%2e%2e`). Expected: 404. *Test (Task 2).*
3. **Web view unavailable** (Linux without WebKitGTK, or headless). Expected: the page shows "Docs open in your web browser" plus an "Open in browser" button, and the browser is opened once. *Test (Task 3).*
4. **Fault clicked before any pack is downloaded.** Expected: Docs opens the live online copy (master's behaviour) or shows ServiceBook's own "download this model" prompt, and nothing crashes. *Test (Task 2, data-route fallback with a fake fetcher).*
5. **App closing while the server is running.** Expected: the server stops and the port is freed. *Test (Task 2/3).*

---

### Task 1: Merge master; restore a green build with Docs logic and a placeholder page

**Files:** resolve the merge across the repo; see the conflict map below.

- [ ] **Step 1:** `git merge origin/master` on `feat/avalonia-cross-platform`. Resolve the conflicts as follows:
  - **`PsaScan.App.csproj`:** keep the Avalonia packages. Drop WPF-UI and WebView2. Keep master's `servicebook/**` content item group and the embedded `sbhost.js`.
  - **`FaultsViewModel.cs`:** the constructor becomes `(…, Func<string, Task<bool>> confirm, Action<Action> dispatch, DocsSearchRules? docsRules = null)`. Keep every other master hunk.
  - **`tests/PsaScan.Presentation.Tests/Rig.cs`:** combine both sides (`Task.FromResult(ConfirmAnswer)` plus `rules`).
  - **`README.md`, `docs/release-notes.md`:** keep both sides' content. The Platforms section stays, and master's Docs and installer text is added.
  - **`ci.yml`:** take the branch version for now. Task 4 adds the installer.
  - **Delete** master's WPF-only files: `Views/DocsPage.xaml*`, `Docs/DocPdf.cs`. **Keep** `Docs/ServiceBookPacks.cs`, `Docs/ServiceBookFiles.cs`, `Docs/SbScheme.cs`, `Docs/DocsBridge.cs` and `Docs/sbhost.js` for now, but exclude the WebView2-dependent ones from compilation (`<Compile Remove>`) until Task 2 rewrites them.
- [ ] **Step 2:** Port master's `App.xaml.cs` changes into `CompositionRoot.cs`: `DtcCatalog.LoadFolder`, `DocsSearchRules.Load(data/docs/search-rules.json)`, `DocsViewModel`, and the new `ShellViewModel` constructor. Add a **Docs** page to MainWindow (placeholder text "Docs") and its sidebar icon. Port the Faults "Repair info" button and code link from master's `FaultsPage.xaml` to `FaultsPage.axaml`. Check whether the tick-box fix applies in Avalonia; the Task 3 checkbox test already guards it.
- [ ] **Step 3:** Fix the tests that break: the sidebar order now includes Docs (in master's order, read from `ShellViewModel.NavItems`), plus `CompositionRoot`, `MainWindowTests` and `DemoRecordingTests`. Add an App test: clicking "Repair info" on the Engine row switches to the Docs page. Run `dotnet build PsaScan.sln && dotnet test PsaScan.sln` → all pass, 0 warnings.
- [ ] **Step 4:** Commit the merge: `merge: bring master's Docs, DTC lists and installer work into the Avalonia app`.

### Task 2: Docs localhost server and HTTP bridge (toolkit-free, tested)

**Files:** Create `src/PsaScan.App/Docs/DocsServer.cs`, `IDocsHost.cs`. Rewrite `DocsBridge.cs`, `SbScheme.cs` (into the server's data route) and `sbhost.js`. Update `ServiceBookFiles.cs` for per-OS folders. Tests in `tests/PsaScan.App.Tests/Docs/DocsServerTests.cs`.

**Interfaces:**
- `sealed class DocsServer : IAsyncDisposable { DocsServer(string servicebookRoot, ServiceBookPacks packs, DocsBridge bridge, Func<HttpClient>? http = null, string? liveBase = null); Task StartAsync(); Uri EntryUrl { get; } /* http://127.0.0.1:<port>/index.html?t=<token> */ void Navigate(string? vin, string? search); /* pushes a psascan.open SSE event */ }`
- `interface IDocsHost { Task<string?> SaveFileAsync(string suggestedName, string filter, byte[] content); Task<byte[]?> OpenFileAsync(string filter); void OpenExternal(Uri url); }`. The Avalonia version uses StorageProvider and the platform launcher.
- Routes:
  - `GET /*`: servicebook assets. When serving `lib.js`, rewrite `sb://app/` to `/`.
  - `GET /data/<repo>/data/<path>`: the pack file if present, else a live fetch from `liveBase` (the same logic as master's `SbScheme.ServeAsync`).
  - `POST /api/call` with `{id, method, args}` → `{id, result|error}`, supporting the same methods as master's `DocsBridge`.
  - `GET /api/events`: an SSE stream of `packs:state` and `psascan:open`.
  - `doc:pdf` and `doc:print` answer with an instruction for the page to open `doc.html?…&theme=light` and call `window.print()`.
- `sbhost.js` keeps the same `window.sbHost` API, using `fetch` and `EventSource` underneath.

- [ ] **Step 1: Failing tests** (real HttpClient against the started server):
  - `Assets_ServedWithToken`
  - `NoToken_Rejected403`
  - `WrongHost_Rejected`
  - `PathTraversal_404` (raw and `%2e%2e`)
  - `LibJs_SbSchemeRewritten`
  - `DataRoute_PrefersPack_ElseLiveFetch` (fake fetcher)
  - `ApiCall_StoreSetThenGet_RoundTrips`
  - `ApiCall_UnknownMethod_ReturnsError`
  - `Events_NavigatePushesPsascanOpen`
  - `Dispose_FreesPort`
  - `ServiceBookFiles_UserFolderPerOs` (OS name injected)
- [ ] **Step 2:** Run → FAIL. **Step 3:** Implement. **Step 4:** Run `dotnet test PsaScan.sln` → PASS, 0 warnings. **Step 5:** Commit `feat: Docs localhost server and HTTP bridge`.

### Task 3: Avalonia Docs page (embedded view, browser fallback)

**Files:** Create `Views/DocsPage.axaml(.cs)`. Wire `CompositionRoot` / `App` (start the server lazily the first time Docs is shown, stop it on shutdown). Tests in `tests/PsaScan.App.Tests/DocsPageTests.cs`.

- [ ] **Step 1:** Add `Avalonia.Controls.WebView`. Use the MIT version, 11.4.x, if it works with the app's Avalonia 11.3.x. If it doesn't, either upgrade all Avalonia packages to the matching 11.4.x (then re-run every test) or skip the embedded view and keep the browser-only path. Record which in the report.
- [ ] **Step 2: Failing headless tests:**
  - `Docs_NoWebView_ShowsBrowserFallback`: with the web-view factory returning null, the page shows "Docs open in your web browser" and an "Open in browser" button, and `IDocsHost.OpenExternal` is called once with `EntryUrl`.
  - `Docs_RepairInfo_NavigatesServer`: clicking Repair info on the Engine fault calls `DocsServer.Navigate(vin, search)` with the search words from `DocsSearchRules`.
  - `Docs_VinRead_AutoOpensCar`
  - `Docs_NoBindingErrors`
  - `Shutdown_StopsDocsServer`
- [ ] **Step 3:** Implement. The embedded view loads `EntryUrl`. On a load failure or factory exception, fall back to the browser. Keep the "Open in browser" button visible in both modes. **Step 4:** Run `dotnet test PsaScan.sln` → PASS. **Step 5:** Commit `feat: cross-platform Docs page`.

### Task 4: CI with the Windows installer; docs

**Files:** `.github/workflows/ci.yml`, `installer/PsaScan.iss`, `README.md`, `docs/release-notes.md`

- [ ] **Step 1:** Change the matrix:
  - `win-x64` on `windows-latest`, with steps only for that leg (`if: matrix.rid == 'win-x64'`, `shell: pwsh`):
    - stamp the version;
    - make the portable zip;
    - build the Inno Setup installer with master's choco fallback for `iscc`.
  - The other RIDs are unchanged (ubuntu for linux; macOS runners with codesign for osx).
  - On `release: published`, upload all four zips plus `PsaScan-<tag>-setup.exe`.
  - Merge master's `workflow_dispatch` tag input.
  - In `PsaScan.iss`, add `{app}\servicebook` to `[InstallDelete]`, and make sure `data\` and `servicebook\` are included.
- [ ] **Step 2:**
  - README: the Docs tab (built-in viewer, falls back to the browser; Linux needs `libwebkit2gtk-4.1` for the built-in viewer; PDF via Print → Save as PDF).
  - README: the Windows installer.
  - Release notes: the same points.
  - Check that the YAML parses, then run local `dotnet publish -r linux-x64` and `-r win-x64` and confirm `servicebook/` and `data/` sit beside the executable.
- [ ] **Step 3:** Commit `ci: Windows installer alongside four-platform builds; Docs notes`.
