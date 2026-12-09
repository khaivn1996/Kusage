# Phase 2 — KhaiUSAGE Tray App Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Ship the MVP tray app (v0.1.0-beta) that shows Claude Code 5h/7d quota from `usage.json`, warns at thresholds, and can connect/disconnect the Collector to Claude Code safely.

**Architecture:** WPF app `KhaiUSAGE.exe` hosting a WinForms `NotifyIcon`; all decisions live in pure, unit-tested services (`src/KhaiUSAGE.App/Services`), the UI layer only renders them. The App references the Collector project for the snapshot schema and ships `KhaiUSAGE.Collector.exe` beside itself.

**Tech Stack:** .NET 10, C#, WPF + WinForms (`UseWindowsForms`), System.Text.Json, xUnit 2.9.3. No new NuGet packages.

**Spec:** `docs/superpowers/specs/2026-12-09-phase2-tray-app-design.md` (approved 09/12/2026).

## Global Constraints

- No network calls, no telemetry, no credential/cookie/token access; Standard User only; no DLL injection or hooks (`user32!DestroyIcon` P/Invoke allowed).
- No new NuGet packages in App or Collector.
- Data only under `%LOCALAPPDATA%\KhaiUSAGE\` (`usage.json`, `settings.json`, `notify-state.json`, `backups\`).
- Never show 0% for missing data; never present stale data as fresh; never reset to 0% when countdown ends.
- Claude config: only the `statusLine` key may be added/removed; backup first; atomic write; refuse if another tool's `statusLine` exists.
- Colors by **used** %: `<60` `#22A06B`, `<80` `#DBB044`, `<95` `#EF893E`, else `#DF4848`; inactive grey `#8A8F98`.
- Data-age thresholds: Aging `> 5 min`, Stale `> 15 min` since `receivedAtUtc`.
- Default alert thresholds `80, 95, 100`; one alert per (window, resetsAt, threshold).
- UI text in English per mockup §2.1; times in Windows local time zone.
- `TreatWarningsAsErrors` on all projects.
- **Git: no commits during execution.** The owner commits only on explicit request (owner rule). Each task ends with "suite green", not "commit".

## Review Focus

1. Claude Code rewrites `settings.json` while Connect is writing → must abort, not clobber (Task 5 test `Connect_FileChangedDuringWrite_Aborts`).
2. `settings.json` with CRLF line endings / no trailing newline / non-ASCII values → round-trip must keep them (Task 5 `ConnectThenDisconnect_PreservesBytes` theory).
3. App reading `usage.json` while Collector replaces it → Collector write must still succeed (Task 1 `Write_SucceedsWhileReaderHoldsFile`).
4. Machine wakes from sleep after the 5h reset passed → state must be WaitingForUpdate, never old % as Fresh and never 0% (Task 2 `ResetPassed_IsWaitingForUpdate_KeepsValue`).
5. Same usage seen again after app restart → no duplicate alert (Task 3 `StateRoundTrip_PreventsRepeatAfterRestart`).

---

### Task 1: Collector — public schema, shared-read, Delete

**Files:**
- Modify: `src/KhaiUSAGE.Collector/Models.cs` (make `QuotaWindow`, `UsageSnapshot` public)
- Modify: `src/KhaiUSAGE.Collector/SnapshotStore.cs`
- Test: `tests/KhaiUSAGE.Tests/SnapshotStoreTests.cs`

**Interfaces:**
- Produces: `public sealed record QuotaWindow`, `public sealed record UsageSnapshot`, `public sealed class SnapshotStore(string directory)` with `public UsageSnapshot? TryRead()`, `public string FilePath`, `public const string FileName`, `internal FileStream OpenForRead()`, `public bool Delete(TimeSpan lockTimeout)` (true if the file is gone afterwards).

- [ ] **Step 1: Failing tests**
  - `Write_SucceedsWhileReaderHoldsFile`: `store.Write(Sample)`; `using var s = store.OpenForRead();` then `store.Write(Sample with { UpdatedAtUtc = Now.AddMinutes(1) })` does not throw; after disposing, `TryRead()!.UpdatedAtUtc == Now.AddMinutes(1)`.
  - `Delete_RemovesSnapshot`: write, `Assert.True(store.Delete(TimeSpan.FromSeconds(2)))`, `Assert.Null(store.TryRead())`, `Assert.False(File.Exists(store.FilePath))`.
  - `Delete_WhenMissing_ReturnsTrue`.
- [ ] **Step 2:** `dotnet test --filter "FullyQualifiedName~SnapshotStoreTests"` → compile errors/FAIL.
- [ ] **Step 3:** `OpenForRead()` = `new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)`; `TryRead` reads through it (add `FileNotFoundException`/`DirectoryNotFoundException` → null, already covered by `IOException`). `Delete` takes the same named mutex as `Update` (extract a private `WithLock<T>(TimeSpan, Func<T>)`), deletes `usage.json`. Make the two records and `SnapshotStore` public; keep `SnapshotMerger`, parser, runner internal.
- [ ] **Step 4:** `dotnet test KhaiUSAGE.sln` → all green (65 + 3).

### Task 2: App scaffold + QuotaPresenter

**Files:**
- Create: `src/KhaiUSAGE.App/KhaiUSAGE.App.csproj` (WinExe, `net10.0-windows`, `UseWPF`, `UseWindowsForms`, `AssemblyName` `KhaiUSAGE`, `RootNamespace` `KhaiUSAGE.App`, `ApplicationManifest` `app.manifest` with PerMonitorV2, `TreatWarningsAsErrors`, `InvariantGlobalization` false, `<Using Remove="System.Net.Http" />`, `InternalsVisibleTo KhaiUSAGE.Tests`, ProjectReference to Collector)
- Create: `src/KhaiUSAGE.App/app.manifest`, placeholder `App.xaml`/`App.xaml.cs` (empty Application, `ShutdownMode=OnExplicitShutdown`) so it builds
- Create: `src/KhaiUSAGE.App/Services/QuotaPresenter.cs`
- Modify: `tests/KhaiUSAGE.Tests/KhaiUSAGE.Tests.csproj` (TFM `net10.0-windows`, add ProjectReference to App), `KhaiUSAGE.sln` (add App)
- Create: `docs/PLAN.md` (copy of `C:\Users\Admin\Downloads\KhaiUSAGE-PLAN.md`)
- Test: `tests/KhaiUSAGE.Tests/QuotaPresenterTests.cs`

**Interfaces:**
- Produces (namespace `KhaiUSAGE.App.Services`):
  - `public enum WindowState { NotAvailable, WaitingForUpdate, Stale, Aging, Fresh }`
  - `public enum Severity { Normal, Moderate, High, Critical, Inactive }`
  - `public enum DisplayMode { Used, Remaining }`
  - `public sealed record WindowView(WindowState State, double? UsedPercentage, Severity Severity, string ValueText, string SecondaryText, string ResetText, string? ReceivedText, double BarFraction)`
  - `public static class QuotaPresenter` with `TimeSpan AgingAfter = 5 min`, `StaleAfter = 15 min`, `WindowState GetState(QuotaWindow? w, DateTimeOffset nowUtc)`, `Severity GetSeverity(double used)`, `string FormatReset(DateTimeOffset resetsAtUtc, DateTimeOffset nowUtc, TimeZoneInfo tz)`, `WindowView Present(QuotaWindow? w, DisplayMode mode, DateTimeOffset nowUtc, TimeZoneInfo tz)`, `string ColorHex(Severity s)`.

- [ ] **Step 1: Failing tests** (tz = `TimeZoneInfo.CreateCustomTimeZone("GMT+7", TimeSpan.FromHours(7), "GMT+7", "GMT+7")`, now = 2026-12-09T00:41:00Z):
  - `NullWindow_IsNotAvailable`: `Present(null, Used, …)` → `State NotAvailable`, `ValueText "N/A"`, `Severity Inactive`, `BarFraction 0`, `ResetText ""`.
  - `Fresh_UsedMode`: used 38, reset now+2h16m, received now → `Fresh`, `ValueText "38%"`, `SecondaryText "62% remaining"`, `ResetText "Resets in 2h 16m"`, `ReceivedText null`, `BarFraction 0.38`, `Severity Normal`.
  - `RemainingMode_ShowsRemaining_ColorStillByUsed`: used 85 → `ValueText "15%"`, `SecondaryText "85% used"`, `Severity High`, `BarFraction 0.15`.
  - `Severity_Boundaries` theory: 0→Normal, 59.9→Normal, 60→Moderate, 79.9→Moderate, 80→High, 94.9→High, 95→Critical, 100→Critical.
  - `Aging_After5Min`: received now−6min → `Aging`, `ReceivedText "Last received 07:35"`.
  - `Stale_After15Min`: received now−16min → `Stale`, `Severity Inactive`, `ValueText "38%"` (value kept).
  - `ResetPassed_IsWaitingForUpdate_KeepsValue`: reset now−1min, received now−20min, used 80 → `WaitingForUpdate`, `ValueText "80%"`, `ResetText "Waiting for update"`, `Severity Inactive`.
  - `FormatReset` theory: +16m → `"Resets in 16m"`; +30s → `"Resets in <1m"`; +23h59m → `"Resets in 23h 59m"`; reset 2026-12-15T15:00Z (+6d) → `"Resets Tue 22:00"`.
  - `Rounding_AwayFromZero`: used 38.5 → `"39%"`.
- [ ] **Step 2:** `dotnet test --filter "FullyQualifiedName~QuotaPresenterTests"` → FAIL.
- [ ] **Step 3:** Implement. `ddd` with `CultureInfo.InvariantCulture`; state precedence exactly as spec §5.3; Severity `Inactive` for NotAvailable/Stale/WaitingForUpdate; `ColorHex` returns the Global Constraints colors.
- [ ] **Step 4:** full suite green; `dotnet build -c Release` 0 warnings; confirm `src/KhaiUSAGE.App/bin/Release/net10.0-windows/KhaiUSAGE.Collector.exe` exists (if the SDK does not copy the apphost, add a post-build `Copy` of the Collector's `$(TargetDir)KhaiUSAGE.Collector.exe` + `.runtimeconfig.json` + `.deps.json`).

### Task 3: Notifications — planner + state store

**Files:**
- Create: `src/KhaiUSAGE.App/Services/NotificationPlanner.cs`, `src/KhaiUSAGE.App/Services/NotifyStateStore.cs`
- Test: `tests/KhaiUSAGE.Tests/NotificationPlannerTests.cs`

**Interfaces:**
- Consumes: `QuotaPresenter.GetState`, `UsageSnapshot`.
- Produces:
  - `public sealed record QuotaAlert(string WindowLabel, int Threshold, double UsedPercentage, DateTimeOffset ResetsAtUtc)` — `WindowLabel` is `"5-hour"` or `"Weekly"`.
  - `public sealed record NotifyState(IReadOnlySet<string> SentKeys)` with `static NotifyState Empty`; key format `"{fiveHour|sevenDay}:{resetsAtEpoch}:{threshold}"`.
  - `public static class NotificationPlanner { (IReadOnlyList<QuotaAlert> Alerts, NotifyState State) Plan(UsageSnapshot? snapshot, NotifyState state, IReadOnlyList<int> thresholds, bool enabled, DateTimeOffset nowUtc) }`
  - `public sealed class NotifyStateStore(string directory) { NotifyState Load(); void Save(NotifyState s); void Delete(); }` file `notify-state.json`.

- [ ] **Step 1: Failing tests**
  - `CrossingThreshold_AlertsOnce`: 5h used 82 fresh → 1 alert (`"5-hour"`, 80); planning again with returned state → 0 alerts.
  - `MultipleThresholdsCrossed_SingleAlertForHighest`: used 96 → 1 alert threshold 95; state contains keys for 80 and 95.
  - `NewWindow_AlertsAgain`: after alert for resets R, snapshot with resets R+5h and used 81 → 1 alert.
  - `StaleOrWaiting_NoAlert`: received now−16min used 99 → 0; reset passed → 0.
  - `Disabled_NoAlert_StateUnchanged`.
  - `BothWindows_IndependentAlerts`: 5h 81, 7d 96 → 2 alerts (`"5-hour"` 80, `"Weekly"` 95).
  - `PrunesKeysOfPastWindows`: state has key with resetsAt < now → removed from returned state.
  - `StateRoundTrip_PreventsRepeatAfterRestart`: plan → `store.Save` → `store.Load` → plan again → 0 alerts.
  - `CorruptStateFile_LoadsEmpty`.
- [ ] **Step 2:** run filter → FAIL.
- [ ] **Step 3:** Implement; only windows whose state is Fresh or Aging are considered; atomic save (temp + `File.Move`).
- [ ] **Step 4:** suite green.

### Task 4: App settings

**Files:**
- Create: `src/KhaiUSAGE.App/Services/AppSettings.cs` (record + store + threshold parsing)
- Test: `tests/KhaiUSAGE.Tests/AppSettingsTests.cs`

**Interfaces:**
- Produces: `public enum ThemePreference { System, Light, Dark }`; `public sealed record AppSettings { int SchemaVersion = 1; ThemePreference Theme = System; DisplayMode Display = Used; bool NotificationsEnabled = true; int[] Thresholds = [80, 95, 100]; }`; `public sealed class AppSettingsStore(string directory) { AppSettings Load(); void Save(AppSettings s); }` file `settings.json` (camelCase, enums as strings); `public static class Thresholds { bool TryParse(string text, out int[] values); string Format(IEnumerable<int> values); }`.

- [ ] **Step 1: Failing tests**
  - `MissingFile_ReturnsDefaults`, `CorruptFile_ReturnsDefaults`, `SaveLoad_RoundTrips` (Theme Dark, Display Remaining, Thresholds [70, 90]).
  - `InvalidThresholdsInFile_FallBackToDefault` (e.g. `[0, 150]`).
  - `TryParse` theory: `"80, 95, 100"` → [80,95,100]; `"95,80"` → [80,95]; `"80,80"` → [80]; `""`, `"abc"`, `"0"`, `"101"` → false.
  - `Format([80,95,100])` → `"80, 95, 100"`.
- [ ] **Step 2–4:** red → implement (`JsonStringEnumConverter`, source-gen context) → green.

### Task 5: Claude Code integration

**Files:**
- Create: `src/KhaiUSAGE.App/Services/ClaudeIntegration.cs`
- Test: `tests/KhaiUSAGE.Tests/ClaudeIntegrationTests.cs`

**Interfaces:**
- Produces:
  - `public enum IntegrationState { NotConnected, Connected, ConnectedElsewhere, OtherStatusLine, Invalid }`
  - `public sealed record IntegrationResult(bool Success, string Message, string? BackupPath)`
  - `public sealed class ClaudeIntegration(string settingsPath, string collectorExePath, string backupDirectory)` with `IntegrationState GetState()`, `IntegrationResult Connect(DateTimeOffset nowLocal)`, `IntegrationResult Disconnect(DateTimeOffset nowLocal)`, `internal Action? BeforeCommitForTest`.
  - `public static string DefaultSettingsPath()` (`%CLAUDE_CONFIG_DIR%\settings.json` else `%USERPROFILE%\.claude\settings.json`), `public static string BuildCommand(string exePath)` → `"\"C:/x/KhaiUSAGE.Collector.exe\""` (backslashes → `/`, wrapped in quotes).
  - `public static string? ManagedPolicyWarning(string? managedSettingsJson)` → non-null if JSON has any of `statusLine`, `disableAllHooks: true`, `allowManagedHooksOnly: true`; plus `public static string? ReadManagedSettings()` (reads `C:\Program Files\ClaudeCode\managed-settings.json`, then `HKLM`/`HKCU\SOFTWARE\Policies\ClaudeCode` value `Settings`; read-only).

- [ ] **Step 1: Failing tests** (all on temp files; `exe = @"C:\Users\X\AppData\Local\Programs\KhaiUSAGE\KhaiUSAGE.Collector.exe"`)
  - `GetState` theory: no file → NotConnected; `{}` → NotConnected; statusLine with `BuildCommand(exe)` → Connected; statusLine command containing `KhaiUSAGE.Collector.exe` at another path → ConnectedElsewhere; `{"statusLine":{"type":"command","command":"~/.claude/x.sh"}}` → OtherStatusLine; `not json` / `[]` / duplicate keys → Invalid.
  - `Connect_AddsOnlyStatusLine_AtEnd_KeepsOthers`: input with `permissions`, `model`, `theme` → output keys in order `permissions, model, theme, statusLine`; `statusLine` = `{"type":"command","command":BuildCommand(exe)}` (no `refreshInterval`); backup file exists with original bytes.
  - `ConnectThenDisconnect_PreservesBytes` theory over: LF + trailing newline; CRLF + no trailing newline; value with `"Tiếng Việt <&>"` — final bytes == original bytes.
  - `Connect_OtherStatusLine_Refuses_FileUnchanged`; `Connect_Invalid_Refuses_FileUnchanged`; `Disconnect_OtherStatusLine_Refuses`.
  - `Connect_ConnectedElsewhere_Repoints`.
  - `Connect_NoFile_CreatesFile`; then `Disconnect` → file content `{}` + newline.
  - `Connect_FileChangedDuringWrite_Aborts`: `BeforeCommitForTest` appends a key to the file → result `Success false`, message contains `"changed"`, file equals the modified content, no temp files left.
  - `ManagedPolicyWarning` theory: `null` → null; `{"model":"x"}` → null; `{"disableAllHooks":true}` → not null; `{"statusLine":{}}` → not null.
- [ ] **Step 2:** red.
- [ ] **Step 3:** Implement with `JsonNode.Parse` (`JsonNodeOptions` default, `JsonDocumentOptions { AllowDuplicateProperties = false }` if available, otherwise detect duplicates via `JsonDocument` enumeration). Serialize with `WriteIndented`, `IndentSize 2`, `Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping`; normalize output newlines to the detected style; append trailing newline iff original had one; UTF-8 without BOM. Commit sequence: backup → write temp in same dir → `BeforeCommitForTest?.Invoke()` → re-read original bytes; if different abort (delete temp) → `File.Move(temp, settingsPath, overwrite: true)`. Backup name `claude-settings.yyyyMMdd-HHmmss.json` (suffix `-N` if exists).
- [ ] **Step 4:** suite green.

### Task 6: Auto start + snapshot monitor

**Files:**
- Create: `src/KhaiUSAGE.App/Services/AutoStart.cs`, `src/KhaiUSAGE.App/Services/SnapshotMonitor.cs`
- Test: `tests/KhaiUSAGE.Tests/AutoStartTests.cs`, `tests/KhaiUSAGE.Tests/SnapshotMonitorTests.cs`

**Interfaces:**
- Produces:
  - `public sealed class AutoStart(string runKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run", string valueName = "KhaiUSAGE")` with `string? RegisteredCommand()`, `bool IsEnabledFor(string exePath)`, `void Enable(string exePath)` (value `"\"<exePath>\""`), `void Disable()`.
  - `public sealed class SnapshotMonitor(string dataDirectory, TimeSpan debounce) : IDisposable` with `UsageSnapshot? Current`, `DateTimeOffset? LastReadErrorUtc`, `event Action? Changed`, `void Start()`, `void Refresh()`.

- [ ] **Step 1: Failing tests**
  - AutoStart on `@"Software\KhaiUSAGE.Tests\Run-" + Guid` (deleted in `Dispose`): `Enable` → `RegisteredCommand() == "\"C:\\a b\\KhaiUSAGE.exe\""`, `IsEnabledFor` true, other path false; `Disable` → null; `Disable` when absent does not throw.
  - SnapshotMonitor (debounce 50 ms, wait up to 5 s with `TaskCompletionSource`): `Start_ReadsExisting`; `WriteAfterStart_RaisesChanged_WithNewValue`; `CorruptFile_KeepsLastGood_SetsLastReadError`; `DeletedFile_CurrentBecomesNull`; `MissingDirectory_StartDoesNotThrow` (creates directory).
- [ ] **Step 2–4:** red → implement (`FileSystemWatcher` filter `usage.json`, `NotifyFilter = FileName | LastWrite | Size`, events marshalled to one `System.Threading.Timer` for debounce; distinguish missing file via `File.Exists` before `TryRead`) → green.

### Task 7: Tray shell, popup, theme, notifications (UI)

**Files:**
- Modify: `src/KhaiUSAGE.App/App.xaml`, `App.xaml.cs`
- Create: `src/KhaiUSAGE.App/Shell/SingleInstance.cs`, `Shell/TrayIconHost.cs`, `Shell/TrayIconRenderer.cs`, `Shell/ThemeManager.cs`, `Shell/AppPaths.cs`, `Themes/Light.xaml`, `Themes/Dark.xaml`, `Views/UsagePopup.xaml(.cs)`, `Views/QuotaBlock.xaml(.cs)` (UserControl bound to `WindowView`)
- Test: `tests/KhaiUSAGE.Tests/TrayIconRendererTests.cs`

**Interfaces:**
- Consumes: Tasks 1–6.
- Produces: `public static class TrayIconRenderer { string Label(WindowView fiveHour); string Tooltip(WindowView fiveHour, WindowView sevenDay); System.Drawing.Icon Render(WindowView fiveHour, int sizePx); }`; `AppPaths.DataDirectory` (`%LOCALAPPDATA%\KhaiUSAGE`), `AppPaths.CollectorExe` (`AppContext.BaseDirectory\KhaiUSAGE.Collector.exe`), `AppPaths.AppExe` (`Environment.ProcessPath`), `AppPaths.IsBuildOutput` (path contains `\bin\Debug\` or `\bin\Release\`).

- [ ] **Step 1: Failing tests**
  - `Label` theory: Fresh 17 → `"17"`; Remaining mode value 83 → `"83"`; NotAvailable → `"–"`; used 100 (Used mode) → `"!"`; Stale 40 → `"40"`.
  - `Tooltip`: Fresh 17 / 8 → `"KhaiUSAGE — 5h 17% · 7d 8%"`; Stale 5h → `"KhaiUSAGE — 5h 17% (stale) · 7d 8%"`; length ≤ 127.
  - `Render_ReturnsIconOfRequestedSize` (16 and 32).
- [ ] **Step 2–3:** red → implement renderer (GDI+ bitmap, rounded rect `ColorHex(severity)`, white bold text, `Icon.FromHandle` + `Clone`, `DestroyIcon` on the raw handle).
- [ ] **Step 4: Implement shell (no unit tests; verified in Task 9).**
  - `SingleInstance`: mutex `Local\KhaiUSAGE.App`; `EventWaitHandle` `Local\KhaiUSAGE.App.Show`; second instance signals and exits 0.
  - `App.OnStartup`: single instance → load settings → `ThemeManager.Apply(theme)` → `SnapshotMonitor.Start()` → `TrayIconHost` → 30 s `DispatcherTimer` re-evaluation + `SystemEvents.PowerModeChanged(Resume)` → `Refresh()`; on every update: re-render icon/tooltip, refresh open popup, run `NotificationPlanner` and show `ShowBalloonTip(5000, "Claude Code quota", "<label> quota at <used>% — <ResetText>", Warning|Info)`, save notify state.
  - Tray: left click toggles popup; context menu `Open`, `Settings…`, `Open official usage`, `Exit`. `Open official usage` → `Process.Start(new ProcessStartInfo("https://claude.ai/settings/usage") { UseShellExecute = true })` (fixed URL only).
  - Popup per mockup §2.1 (header "KhaiUSAGE" + "Local" badge; "Current session - 5h"; "Weekly - All models"; bar, value, secondary, reset; "Last updated: HH:mm:ss" from `UpdatedAtUtc` or "No data yet"; read-error line when `LastReadErrorUtc` set; links "Open official usage", "Settings"). Created on open, closed (not hidden) on `Deactivated`/Esc; positioned at cursor, clamped to the work area of that screen; 1 s timer only while open.
  - `ThemeManager`: swap merged dictionary Light/Dark; System reads `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\AppsUseLightTheme`; listens `SystemEvents.UserPreferenceChanged`.
  - Exit: dispose tray icon (`Visible=false` first), monitor, timers, mutex; `Shutdown()`.
- [ ] **Step 5:** suite green; Release build 0 warnings; launch `KhaiUSAGE.exe --data-dir <temp>` (App accepts `--data-dir` for testing only) with a synthetic `usage.json`, confirm icon + popup render (screenshot evidence collected in Task 9).

### Task 8: Settings window + wiring

**Files:**
- Create: `src/KhaiUSAGE.App/Views/SettingsWindow.xaml(.cs)`
- Modify: `App.xaml.cs` (open Settings, apply changes live)

**Interfaces:**
- Consumes: `AppSettingsStore`, `Thresholds`, `AutoStart`, `ClaudeIntegration`, `SnapshotStore.Delete`, `NotifyStateStore.Delete`, `AppPaths`.

- [ ] **Step 1: Implement** (logic already tested; window is binding/wiring only):
  - Theme radio (System/Light/Dark) → save + apply live.
  - Display radio (Used/Remaining) → save + refresh icon/popup.
  - Notifications checkbox + thresholds textbox (validate via `Thresholds.TryParse`; red hint "Enter numbers 1–100, e.g. 80, 95, 100").
  - "Start with Windows" checkbox → `AutoStart.Enable(AppPaths.AppExe)` / `Disable()`; state read from registry on open.
  - Claude Code section: state text per `IntegrationState` ("Not connected", "Connected", "Connected to another KhaiUSAGE copy — reconnect", "Another status line is configured — KhaiUSAGE will not replace it", "settings.json is not valid JSON"); buttons Connect/Reconnect/Disconnect enabled per state; result message incl. backup path; managed-policy warning line; note "A project's own .claude/settings.json statusLine overrides this."
  - Warning line when `AppPaths.IsBuildOutput`: "Running from a build folder. Use scripts/publish.ps1 before connecting or enabling start with Windows."
  - "Reset data" button → confirm dialog "Delete local quota data? Use this after switching Claude accounts." → `SnapshotStore.Delete(2 s)` + `NotifyStateStore.Delete()` → monitor `Refresh()`.
- [ ] **Step 2:** suite green; Release build 0 warnings; manual check of every control against a temp `--data-dir` and a temp Claude settings path (App accepts `--claude-settings <path>` for testing only).

### Task 9: publish script, real-machine verification, report

**Files:**
- Create: `scripts/publish.ps1`, `PHASE2-REPORT.md`
- Modify: `README.md`

- [ ] **Step 1:** `scripts/publish.ps1` (PS 5.1-compatible, `param([string]$Destination = "$env:LOCALAPPDATA\Programs\KhaiUSAGE")`): refuse if a `KhaiUSAGE` process runs from `$Destination`; `dotnet test`; `dotnet publish src/KhaiUSAGE.App -c Release -r win-x64 --self-contained false -o $Destination`; print SHA-256 of `KhaiUSAGE.exe` and `KhaiUSAGE.Collector.exe`; exit non-zero on any failure.
- [ ] **Step 2:** Run publish; record hashes; record `~/.claude/settings.json` SHA-256 before.
- [ ] **Step 3 (with owner):** start published app; Connect; use Claude Code CLI; compare icon/popup with claude.ai usage page; theme switch; Explorer restart (`Stop-Process explorer` is the owner's call — ask first); sleep/resume if owner agrees; synthetic thresholds via a temp `--data-dir` to see alerts without spending quota; Reset data; Disconnect → settings.json SHA-256 equals "before".
- [ ] **Step 4:** Measure on published build: working set after 5 min idle with popup closed (`Get-Process KhaiUSAGE`), CPU over 60 s (`(Get-Process).CPU` delta), UI latency (timestamp in `usage.json` vs icon refresh — debounce 250 ms + render).
- [ ] **Step 5:** Static checks: App + Collector referenced assemblies contain no `System.Net.*`; grep `src/` for `HttpClient|Socket|WebRequest`.
- [ ] **Step 6:** `PHASE2-REPORT.md` (checklist §8 Phase 2 with evidence/NOT TESTED, perf numbers vs budget, Verified/Assumption/Unknown, warnings); README update (install via publish, Connect, Reset data). Ask owner for acceptance and whether to commit.
