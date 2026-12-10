# KhaiUSAGE Phase 4 — Production Hardening (v1.0.0) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Ship KhaiUSAGE 1.0.0 as a self-contained zip that a colleague installs by double-clicking `setup.cmd`, with uninstall/rollback, CI, a draft GitHub Release with SHA-256, full docs and an audit report.

**Architecture:** Thin PowerShell scripts copy files and call new headless app modes (`--install`, `--uninstall`, `--exit`), which reuse the tested C# services (`ClaudeModInstaller`, `AutoStart`, `ClaudeIntegration`) through a new testable `SetupRunner`. One packaging script builds the app folder for both the dev `publish.ps1` and the release workflow.

**Tech Stack:** .NET 10 (WPF + WinForms NotifyIcon), xUnit, Windows PowerShell 5.1, GitHub Actions (`windows-latest`).

**Spec:** `docs/superpowers/specs/2026-12-10-phase4-production-hardening-design.md` (approved 2026-12-10). Product plan: `docs/PLAN.md` §7, §8 Phase 4, §9, §10, §12.1.

## Global Constraints

- **No commits, staging, tags, pushes or releases by implementers.** The controller checkpoints in the git index; the owner approves every commit/tag/publish.
- Never read `~/.claude/.credentials.json`; KhaiUSAGE/Collector/scripts never open network connections; no telemetry.
- Never change the real Claude config, real `%LOCALAPPDATA%\KhaiUSAGE`, real `%LOCALAPPDATA%\Programs\KhaiUSAGE`, real HKCU Run, or Start Menu during development; manual runs use `--data-dir <temp>` and script parameters pointing at temp folders. Never kill `explorer.exe` or the owner's running KhaiUSAGE.
- No Administrator; scripts refuse to run elevated. Never change the machine ExecutionPolicy — `.cmd` wrappers use `-ExecutionPolicy Bypass` for the child process only.
- Scripts target Windows PowerShell 5.1; avoid `Add-Type` (Constrained Language Mode friendliness is "should", not "must").
- Version `1.0.0` for App and Collector, declared once.
- Install dir `%LOCALAPPDATA%\Programs\KhaiUSAGE`; data dir `%LOCALAPPDATA%\KhaiUSAGE` (unchanged).
- Zip name `KhaiUSAGE-<version>-win-x64.zip`; checksum file `SHA256SUMS.txt`; build info file `BUILDINFO.txt`.
- Child `claude` processes get `CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC=1`.
- Docs in Vietnamese, technical terms/commands/paths in English. App UI strings stay English (existing style).
- Release workflow creates a **draft** release only.

## Review Focus

1. **Upgrade over the existing Phase 3 install while the app runs** — setup asks the running app to exit (never kills), mirrors files (old framework-dependent files removed), app restarts with the same data and settings. → Task 5 verification step "upgrade over running app".
2. **User profile path with spaces and Vietnamese characters** (e.g. `C:\Users\Nguyễn Văn A`) — `.cmd`/`.ps1` quoting, `--result` path, shortcut targets, autostart command all work. → Task 5 runs setup/uninstall into `"%TEMP%\KU tëst ổn\…"`.
3. **Claude Desktop updates after install** (new `claude-code\<version>` folder, old one removed) — locator picks the highest valid version; junk folders ignored. → Task 2 tests.
4. **`settings.json` with missing keys, unknown keys or `{}`** — each missing key takes the app default. → Task 1 tests.
5. **Uninstall launched from the Start Menu shortcut (script inside the install dir) while the app runs** — app exits gracefully, install dir removed, data kept by default. → Task 5 verification step.

---

### Task 1: Settings — missing keys take app defaults

**Files:**
- Modify: `src/KhaiUSAGE.App/Services/AppSettings.cs`
- Test: `tests/KhaiUSAGE.Tests/AppSettingsTests.cs`

**Interfaces:**
- Produces: unchanged public API (`AppSettings`, `AppSettingsStore.Load/Save`). `AppSettings.ShowOnTaskbar` returns to `{ get; init; }`.

- [ ] **Step 1: Write failing tests**

`Load_EmptyObject_ReturnsDefaults` (file `{}` → `new AppSettings()` field by field, `SchemaVersion` missing treated as current). `Load_MissingKey_UsesDefault` as `[Theory]` over each key (`theme`, `display`, `notificationsEnabled`, `thresholds`, `showOnTaskbar`): write a full valid file without that key, assert that property equals `new AppSettings()`'s value and the others keep the file's non-default values. `Load_UnknownKeys_Ignored`. `Load_NullThresholds_UsesDefault`.

- [ ] **Step 2: Run, verify the missing-key cases fail** — `dotnet test --filter FullyQualifiedName~AppSettingsTests` → `notificationsEnabled` case FAILS (false).
- [ ] **Step 3: Implement** — deserialize into an internal DTO `AppSettingsFile` with nullable properties (`int? SchemaVersion`, `ThemePreference? Theme`, `DisplayMode? Display`, `bool? NotificationsEnabled`, `int[]? Thresholds`, `bool? ShowOnTaskbar`) registered in `AppSettingsJsonContext`; map with `?? defaults.X`; keep existing validation (schema mismatch → defaults, undefined enum → defaults, threshold normalization). `Save` still writes `AppSettings`.
- [ ] **Step 4: Run full suite** — `dotnet test KhaiUSAGE.sln` → all pass.
- [ ] **Step 5: Checkpoint** (controller).

### Task 2: Claude Code locator — Desktop-bundled fallback, quiet child traffic

**Files:**
- Modify: `src/KhaiUSAGE.App/Services/ClaudeCli.cs` (`ClaudeCliLocator`, `ProcessCommandRunner`)
- Modify: `src/KhaiUSAGE.App/App.xaml.cs:282` (pass roaming AppData)
- Modify: `src/KhaiUSAGE.App/Views/SettingsWindow.xaml(.cs)` / `Shell/SettingsPresenter.cs` (show source)
- Test: `tests/KhaiUSAGE.Tests/ClaudeModInstallerTests.cs` (or new `ClaudeCliLocatorTests.cs`)

**Interfaces:**
- Produces:
  - `ClaudeCliLocator.Find(Func<string,string?> pathLookup, string userProfile, string? roamingAppData) -> string?` — order: PATH (`claude.exe`, `claude.cmd`) → `<userProfile>\.local\bin\claude.exe` → highest-version `<roamingAppData>\Claude\claude-code\<version>\<any>\claude.exe`.
  - `ClaudeCliLocator.IsDesktopBundled(string claudePath, string? roamingAppData) -> bool`.
  - `ClaudeCliLocator.FindDefault() -> string?` (real PATH, profile, roaming AppData) used by App and `SetupRunner` wiring.

- [ ] **Step 1: Write failing tests** with a temp directory tree: `Find_PrefersPathThenLocalBin` (existing behaviour kept); `Find_FallsBackToDesktopBundled_HighestVersion` (folders `2.1.335\a\claude.exe`, `2.1.341\b\claude.exe`, `2.1.40\c\claude.exe` → picks `2.1.341`); `Find_IgnoresUnparsableAndEmptyVersionFolders` (`latest\`, `2.1.999\` without exe, `x.y\claude.exe`); `Find_NoCandidates_ReturnsNull`; `IsDesktopBundled_TrueOnlyUnderClaudeCodeFolder`.
- [ ] **Step 2: Run, verify they fail.**
- [ ] **Step 3: Implement** — parse folder names with `Version.TryParse`; if several hash folders under the winning version, take the first containing `claude.exe` (ordinal order). `ProcessCommandRunner` sets `psi.Environment["CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC"] = "1"`. Settings mod line appends ` (bundled with Claude Desktop)` when `IsDesktopBundled`. Add test `ProcessCommandRunner_SetsQuietTrafficVariable` if the runner exposes its `ProcessStartInfo` builder (make an `internal static ProcessStartInfo BuildStartInfo(...)` for this).
- [ ] **Step 4: Run full suite → pass.** Also run, read-only, the real locator once (`FindDefault`) and print the result in the report.
- [ ] **Step 5: Checkpoint.**

### Task 3: Version 1.0.0 and build identity

**Files:**
- Create: `Directory.Build.props` (repo root): `<Version>1.0.0</Version>`, keep SDK default `IncludeSourceRevisionInInformationalVersion`.
- Create: `src/KhaiUSAGE.App/Shell/AppInfo.cs`
- Modify: `src/KhaiUSAGE.App/Views/SettingsWindow.xaml(.cs)` (footer line)
- Test: `tests/KhaiUSAGE.Tests/AppShellTests.cs`

**Interfaces:**
- Produces: `AppInfo.FormatVersion(string? informationalVersion) -> string`; `AppInfo.DisplayVersion` (from `AssemblyInformationalVersionAttribute` of the App assembly); `AppInfo.CommitSha` (`string?`, full SHA after `+`).

- [ ] **Step 1: Tests** — `FormatVersion("1.0.0+0123456789abcdef")` == `"1.0.0 (0123456)"`; `FormatVersion("1.0.0")` == `"1.0.0"`; `FormatVersion(null)` == `"unknown"`; `FormatVersion("1.0.0+abc")` == `"1.0.0 (abc)"`.
- [ ] **Step 2: Run → fail. Step 3: Implement.** Settings shows `KhaiUSAGE 1.0.0 (0123456)` at the bottom.
- [ ] **Step 4: Verify** — `dotnet build -c Release` then read `[System.Diagnostics.FileVersionInfo]::GetVersionInfo('<bin>\KhaiUSAGE.exe').ProductVersion` → starts with `1.0.0+` followed by the current HEAD SHA; same for `KhaiUSAGE.Collector.exe`. Full suite passes.
- [ ] **Step 5: Checkpoint.**

### Task 4: Headless setup modes — `SetupRunner`, `--install`, `--uninstall`, `--exit`

**Files:**
- Create: `src/KhaiUSAGE.App/Services/SetupRunner.cs`
- Modify: `src/KhaiUSAGE.App/Shell/AppOptions.cs`, `Shell/SingleInstance.cs`, `App.xaml.cs` (`Start`)
- Test: create `tests/KhaiUSAGE.Tests/SetupRunnerTests.cs`; extend `AppShellTests.cs` (options, single-instance exit)

**Interfaces:**
- Consumes: `ClaudeCliLocator.FindDefault()` (Task 2); existing `ClaudeModInstaller`, `AutoStart`, `ClaudeIntegration`.
- Produces:
  - `AppOptions`: `bool Install` (`--install`), `bool Uninstall` (`--uninstall`), `bool Exit` (`--exit`), `string? ResultPath` (`--result <path>`).
  - `enum SetupOutcome { Ok, Skipped, Failed }`; `record SetupStep(string Name, SetupOutcome Outcome, string Message)`; `record SetupReport(string Action, string Version, IReadOnlyList<SetupStep> Steps)` with `int ExitCode` (0 = no Failed, 2 = some Failed); JSON via source-gen context, camelCase, string enums.
  - Step names (exact): `mod`, `autostart`, `statusline`, `marker`.
  - `interface IModOps { ModStatus GetStatus(); IntegrationResult Install(); IntegrationResult Remove(); }`, `interface IAutoStartOps { string? RegisteredCommand(); void Enable(string exePath); void Disable(); }`, `interface IStatusLineOps { IntegrationState GetState(); IntegrationResult Disconnect(DateTimeOffset now); }` — thin adapters over the real classes.
  - `SetupRunner(IModOps mod, IAutoStartOps autoStart, IStatusLineOps statusLine, string markerPath, string exePath, bool testMode, Func<DateTimeOffset> now)` with `SetupReport Install()` and `SetupReport Uninstall()`. Marker file name `install-marker.json` in the data dir (content: version + UTC time).
  - `SingleInstance.ExitEventBaseName = @"Local\KhaiUSAGE.App.Exit"`; instance method `ListenForExitRequests(Action onExit)`; `static bool RequestExit(string suffix, TimeSpan timeout)` (sets the event; returns true when the mutex can be acquired-and-released within timeout or no instance runs).

Decision table `SetupRunner.Install()` (first = marker absent):

| Step | Condition | Action → Outcome |
|---|---|---|
| mod | testMode | Skipped "test mode" |
| mod | ClaudeNotFound / TooOld | Skipped + guidance (open Claude Desktop → Code tab once, then Settings → Connect) |
| mod | NotInstalled & first | `Install()` → Ok / Failed(message) |
| mod | NotInstalled & !first | Skipped "removed earlier; use Settings → Connect" |
| mod | Installed | Ok "up to date (read in place)" |
| mod | Disabled | Skipped "kept disabled" |
| mod | InstalledElsewhere | Skipped "installed from another folder; left unchanged" (include path) |
| mod | ModFilesMissing / Unknown | Failed(detail) |
| autostart | testMode | Skipped |
| autostart | first, or `RegisteredCommand()` not null | `Enable(exePath)` → Ok |
| autostart | otherwise | Skipped "was off; kept off" |
| statusline | `GetState()==Connected` | Skipped "old KhaiUSAGE statusLine still set; Settings → Disconnect" |
| statusline | otherwise | Ok/Skipped "none" |
| marker | always (also testMode, marker in test data dir) | write → Ok |

`Uninstall()`: mod — testMode Skipped; ClaudeNotFound Skipped(guidance); InstalledElsewhere Skipped; NotInstalled Ok "not installed"; else `Remove()`. statusline — Connected → `Disconnect(now)` (existing backup) → Ok/Failed; else Ok "none". autostart — testMode Skipped, else `Disable()` → Ok. marker — delete → Ok. Any exception inside a step → Failed with `ex.Message`, later steps still run.

- [ ] **Step 1: Failing tests (fakes for the three interfaces, temp marker path)** — one test per table row, named `Install_<Condition>_<Outcome>` / `Uninstall_<Condition>_<Outcome>`, asserting step outcome, which fake methods were called (e.g. `Install_NotInstalledNotFirst_DoesNotInstall` asserts `Install()` not called), `ExitCode`, and marker existence. Plus `Report_SerializesCamelCaseStringEnums` and `StepException_RecordedAsFailed_OtherStepsRun`. Options: `Parse_SetupFlags` (`--install --result C:\x y\r.json`), `Parse_ResultMissingValue_Ignored`. SingleInstance: `RequestExit_NoInstance_ReturnsTrue`, `RequestExit_SignalsListener_AndReturnsTrueAfterRelease` (use a unique suffix).
- [ ] **Step 2: Run → fail.**
- [ ] **Step 3: Implement `SetupRunner`, adapters, options, SingleInstance exit.**
- [ ] **Step 4: Wire `App.Start`** — after `AppPaths.Configure(options)` and before `TryAcquire`:
  - `Exit`: `RequestExit(suffix, 10 s)` → `Shutdown(ok ? 0 : 3)`.
  - `Install`/`Uninstall`: build adapters with real services (`testMode = AppPaths.IsDataDirectoryOverridden || options.ClaudeSettingsPath is not null`), run, write report JSON to `ResultPath` (atomic write; if null, skip), `Shutdown(report.ExitCode)`; exception → crash log + `Shutdown(1)`. No tray, no windows, no single-instance mutex.
  - Normal start: `_instance.ListenForExitRequests(RequestExit)` next to `ListenForShowRequests`.
- [ ] **Step 5: Verify** — full suite passes; Release build 0 warnings; manual: `KhaiUSAGE.exe --data-dir <tmp> --install --result <tmp>\r.json` → exit 0, JSON shows `mod`/`autostart` Skipped "test mode", marker Ok; second run identical; `--uninstall` → marker removed; start a `--data-dir <tmp>` instance then `--data-dir <tmp> --exit` → instance gone within 10 s, exit code 0. Real HKCU Run and `claude plugin list` unchanged (compare before/after, read-only).
- [ ] **Step 6: Checkpoint.**

### Task 5: Packaging and install/uninstall scripts

**Files:**
- Create: `scripts/build-app.ps1`, `scripts/package.ps1`, `scripts/setup.ps1`, `scripts/uninstall.ps1`, `setup.cmd`, `uninstall.cmd`, `packaging/README.txt`
- Modify: `scripts/publish.ps1` (use `build-app.ps1`; behaviour unchanged otherwise)

**Interfaces:**
- Consumes: app modes from Task 4 (`--exit`, `--install`, `--uninstall`, `--result`, exit codes 0/2/1/3, report JSON with steps `mod`, `autostart`, `statusline`, `marker`).
- Produces:
  - `build-app.ps1 -Output <dir> [-SelfContained] [-Configuration Release]` — `dotnet publish` App (win-x64) into `<dir>`, copy `mod\` (excluding `*.test.ts(x)`, `node_modules`), verify `KhaiUSAGE.exe`, `KhaiUSAGE.Collector.exe`, `mod\.claude-plugin\marketplace.json`, `mod\khaiusage-feed\hooks\register.ts` exist.
  - `package.ps1 [-OutDir dist] [-SkipTests]` — runs tests (unless skipped), `build-app.ps1 -SelfContained` into staging `KhaiUSAGE-<ver>-win-x64\app\`, adds `setup.cmd`, `uninstall.cmd`, `scripts\setup.ps1`, `scripts\uninstall.ps1`, `README.txt`, `LICENSE`, `BUILDINFO.txt` (`Version`, `Commit` = `git rev-parse HEAD`, `Dirty` = true/false from `git status --porcelain`, `BuiltUtc`, `Repository`), zips to `dist\KhaiUSAGE-<ver>-win-x64.zip`, writes `dist\SHA256SUMS.txt` (`<hash>  <file>` lines for the zip), prints the hash. Version read from `Directory.Build.props`.
  - `setup.ps1 [-InstallDir] [-DataDir] [-NoShortcuts] [-NoLaunch] [-NoPause]` and `uninstall.ps1 [-InstallDir] [-DataDir] [-RemoveData|-KeepData] [-NoShortcuts] [-NoPause]` — defaults are the real paths; `-DataDir` is passed to the exe as `--data-dir` (test mode) and is the data folder uninstall offers to remove.
  - `setup.cmd`: `powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\setup.ps1" %*`; `uninstall.cmd` likewise (works both from the zip root and from the install dir, where the script sits next to it under `scripts\`).

Setup steps exactly as spec §7.3; uninstall as §7.4 (self-copy to `%TEMP%` before deleting the install dir; data kept unless `-RemoveData` or the user answers `y`; default answer keep). Output in Vietnamese, one line per report step (`mod` → "Mod Claude Code", `autostart` → "Khởi động cùng Windows", `statusline` → "statusLine cũ", `marker` → "Ghi nhận cài đặt"), then a summary. Elevated → stop with message. Shortcuts: Start Menu `Programs\KhaiUSAGE\KhaiUSAGE.lnk` and `Uninstall KhaiUSAGE.lnk` via `WScript.Shell` COM.

- [ ] **Step 1: `build-app.ps1` + refactor `publish.ps1`; verify** `publish.ps1 -Destination <tmp>` produces the same file set as before (compare names with the current install folder listing; read-only).
- [ ] **Step 2: Self-contained check** — `build-app.ps1 -Output <tmp> -SelfContained`; confirm both `KhaiUSAGE.runtimeconfig.json` and `KhaiUSAGE.Collector.runtimeconfig.json` contain `includedFrameworks` (self-contained). If the Collector's does not, publish the Collector project self-contained into the same folder too. Run the Collector with a synthetic payload from `TestPayloads` and `--data-dir`-equivalent arguments it supports → exit 0.
- [ ] **Step 3: `package.ps1`** → zip + SHA256SUMS + BUILDINFO; `Get-FileHash` equals the SHA256SUMS line; zip size reported.
- [ ] **Step 4: setup/uninstall in a temp sandbox** — extract the zip to `"$env:TEMP\KU tëst ổn\zip"`, mark it with MOTW (`Set-Content -Stream Zone.Identifier`), run `setup.cmd -InstallDir "<tmp>\KU tëst ổn\Programs" -DataDir "<tmp>\KU tëst ổn\data" -NoShortcuts -NoPause` → files unblocked, installed, report printed (mod/autostart Skipped "test mode"), app launched with `--data-dir` (verify process + exit it with `--exit`).
- [ ] **Step 5: Upgrade over running app** — run setup again while the test instance runs → it exits gracefully (no kill), files mirrored (put a stale `old.dll` in the install dir first; it disappears), app relaunched, settings file in data dir unchanged.
- [ ] **Step 6: Uninstall from inside install dir while app runs** — run `<InstallDir>\uninstall.cmd -DataDir … -NoShortcuts -NoPause -KeepData` → app exits, install dir gone, data dir kept; repeat setup then uninstall with `-RemoveData` → data dir gone.
- [ ] **Step 7: Confirm real state untouched** — real HKCU Run value, `claude plugin list --json` (read-only), real install dir timestamps, Start Menu: unchanged.
- [ ] **Step 8: Checkpoint.**

### Task 6: CI and release workflows

**Files:**
- Create: `.github/workflows/ci.yml`, `.github/workflows/release.yml`

**Interfaces:**
- Consumes: `scripts/package.ps1 -SkipTests -OutDir dist` (Task 5), test command `dotnet test KhaiUSAGE.sln -c Release`.

- [ ] **Step 1: `ci.yml`** — on push/PR to `main`; `windows-latest`; `actions/checkout` (full history not needed), `actions/setup-dotnet` (`10.0.x`); `dotnet restore`; `dotnet build KhaiUSAGE.sln -c Release --no-restore -warnaserror`; `dotnet test … --no-build --logger "trx"` and print passed/skipped counts; `dotnet list package --vulnerable --include-transitive` failing the job when the output contains `has the following vulnerable packages`. `permissions: contents: read`. Pin actions to full commit SHA with a version comment.
- [ ] **Step 2: `release.yml`** — on push of tags `v*`; same build/test; verify tag `vX.Y.Z` equals `Directory.Build.props` version (fail otherwise); `pwsh`/`powershell` run `scripts/package.ps1 -SkipTests -OutDir dist`; create a **draft** release with `gh release create $TAG --draft --title "KhaiUSAGE $VER" --notes-file <generated notes> dist/*.zip dist/SHA256SUMS.txt` using `GITHUB_TOKEN`; notes contain version, full commit SHA, SHA-256 of the zip, SmartScreen note, link to README install section. `permissions: contents: write` on that job only.
- [ ] **Step 3: Verify locally** — YAML parses (`python -c` not assumed; use `powershell` + `ConvertFrom-Yaml` only if available, else careful review); run the exact build/test/vulnerable commands locally and show output; dry-run release notes generation script locally. The real CI run happens after the owner pushes (Task 8).
- [ ] **Step 4: Checkpoint.**

### Task 7: Documentation

**Files:**
- Create: `docs/SECURITY.md`, `docs/ARCHITECTURE.md`, `docs/TESTING.md`
- Modify: `README.md`, `packaging/README.txt` (from Task 5)

- [ ] **Step 1: Write** per spec §7.9: README sections "Cài đặt cho đồng nghiệp" (Release link `https://github.com/khaivn1996/Kusage/releases`, verify SHA-256 with `Get-FileHash`, SmartScreen "More info → Run anyway", double-click `setup.cmd`, what setup does), "Nâng cấp", "Gỡ cài đặt", "Khắc phục sự cố" (mod not connected → open Claude Desktop Code tab once then Settings → Connect; overlay hidden reasons; where logs are); SECURITY with the `claude` child-process network exception and `CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC`, action pinning rationale, the accepted RAM deviation; ARCHITECTURE with a text diagram mod → Collector → snapshot → App (tray/popup/overlay) and setup modes; TESTING with automated tests, skipped live tests on CI, mod tests needing `claude`, manual checklists (tray, overlay, install/upgrade/uninstall), CPU/RAM measurement commands used in Phase 3.
- [ ] **Step 2: Verify** every command, path, flag and file name in the docs exists in the code/scripts (grep each); README.txt ≤ 40 lines.
- [ ] **Step 3: Checkpoint.**

### Task 8: Audit, real-machine acceptance, report, release (owner present)

**Files:**
- Create: `PHASE4-REPORT.md`

- [ ] **Step 1: Source + repo audit at the checkpoint commit** — grep for network APIs (`HttpClient`, `WebRequest`, `Socket`, `TcpClient`, `Dns`, `fetch(`), credential paths (`.credentials`), registry writes, `Process.Start`, P/Invoke list; `git log -p --all` scan for tokens/keys (`ghp_`, `sk-ant`, `AKIA`, `-----BEGIN`, `password`), Claude config content, personal paths beyond those already in reports; list NuGet packages (`dotnet list package --include-transitive`) and mod dependencies.
- [ ] **Step 2: Owner commits** (ask) the Phase 4 work; owner pushes; confirm CI green on GitHub (owner reports or reads the Actions page in the browser pane).
- [ ] **Step 3: Owner tags `v1.0.0`** (ask; or owner allows Claude to create and push the tag) → release workflow creates the draft; download the zip from the draft (owner consent for the download), verify SHA-256 and BUILDINFO commit.
- [ ] **Step 4: Real-machine acceptance with the owner** — owner exits app; upgrade the owner's install with the release zip's `setup.cmd` (real paths); verify tray, overlay, mod status (Installed, read in place from new install), autostart, Settings version line; network sampling of KhaiUSAGE/Collector/setup PIDs during the session (`Get-NetTCPConnection`/`Get-NetUDPEndpoint` by PID, every second for the session) → none; uninstall with data kept → verify HKCU Run removed, `claude plugin list` no longer lists `khaiusage-feed`, marketplace removed, Start Menu shortcuts gone, install dir gone, data kept; reinstall → back to working. Optional: one colleague installs on their machine (owner arranges).
- [ ] **Step 5: Write `PHASE4-REPORT.md`** — sections like earlier reports: process, PLAN §8 Phase 4 checklist, §10 acceptance checklist with PASS/NOT TESTED + evidence, security audit results, performance (RAM deviation accepted), artifact hashes and commit SHA, working-tree state, rollback evidence, remaining limits.
- [ ] **Step 6: Owner publishes the draft release** (owner clicks Publish) and commits the report (ask).
