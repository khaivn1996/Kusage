# Claude Code mod as quota source — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Feed KhaiUSAGE from a Claude Code mod (`khaiusage-feed`) that pushes quota into the existing Collector from every Claude Code session (CLI, Desktop Code tab, VS Code), and let Settings install/remove the mod instead of connecting a statusLine.

**Architecture:** A tiny TypeScript mod reads `$.session.usage().rateLimits` on `session.start`, `session.measure` (rateLimits changed) and `turn.complete` (≤ 1/60 s), converts it to the statusLine-shaped payload the Collector already parses, and runs `KhaiUSAGE.Collector.exe` (path derived from `$.plugin.root`) with that payload on stdin. The WPF app gets a `ClaudeModInstaller` service that drives the official `claude plugin …` CLI; the statusLine Connect button is removed (legacy Disconnect kept).

**Tech Stack:** Claude Code mods API (2.1.335 types), TypeScript, `claude plugin validate/test`; .NET 10 WPF, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-09-claude-mod-feed-design.md` (approved 09/12/2026).

## Global Constraints

- Mod calls only: `$.session.usage`, `$.process.run`, `$.ui.log` (to `debug`), `$.plugin.root`. Never `$.model`, `$.http`, `$.fs.write`, `$.prompt`, `$.env`, conversation content. No `userConfig`.
- Payload = `{"rate_limits":{"five_hour":{"used_percentage":N,"resets_at":EPOCH_SECONDS},"seven_day":{...}}}` with only windows of kind `five_hour`/`seven_day` whose `percentUsed` is a finite number and `resetsAt` parses; nothing else.
- Collector path = `<plugin root>\..\..\KhaiUSAGE.Collector.exe`; `$.process.run([path], { stdin, timeoutMs: 5000 })`, called after `next(e)`, never awaited by the event's result, errors swallowed; at most one run in flight per session.
- `turn.complete` resend ≤ 1 per 60 s per session; `session.measure` sends only when the payload differs from the last one sent.
- App: Claude config changed **only** through `claude plugin …` CLI commands (plus the existing legacy `Disconnect`); never hand-edit `settings.json` for the mod. Timeouts on every CLI call; a failed command never reported as success.
- Test mode (`--data-dir`): mod Install/Reinstall/Enable/Remove disabled.
- Minimum Claude Code for mods: **2.1.286**.
- No new NuGet packages; `TreatWarningsAsErrors`; UI text English.
- **Git: no commits during execution** (owner commits on request); checkpoint via index.

## Review Focus

1. Collector missing / app moved → mod must do nothing harmful, no crash, no repeated spam (Task 1 `missingCollector_logsOnceAndNeverThrows`).
2. Many concurrent sessions each running the mod → Collector merge already handles; mod must not run two Collectors at once in one session (Task 1 `neverRunsTwoAtOnce`).
3. `claude` CLI absent, slow, or printing non-JSON → app shows `ClaudeNotFound`/`Unknown`, never "Installed" (Task 2 `ListNotJson_IsUnknown`, `Timeout_IsUnknown`).
4. Marketplace `khaiusage` pointing to another folder (old install / dev build) → Install re-adds it pointing at this app; Remove never deletes a marketplace that is not a KhaiUSAGE `\mod` folder (Task 2 `Remove_ForeignMarketplace_LeavesIt`).
5. Exact mod payload accepted by the Collector parser (cross-language contract) (Task 1 step C# `ModPayloadSample_IsAccepted`).

---

### Task 1: The mod `khaiusage-feed` (+ Collector contract test)

**Files:**
- Create: `mod/.claude-plugin/marketplace.json` (`{"name":"khaiusage","owner":{"name":"KhaiUSAGE"},"plugins":[{"name":"khaiusage-feed","source":"./khaiusage-feed","description":"..."}]}` — check required fields with `claude plugin validate`)
- Create: `mod/khaiusage-feed/.claude-plugin/plugin.json` (name, version `0.2.0`, description, `license` placeholder agreed later → use `"UNLICENSED"` until owner picks)
- Create: `mod/khaiusage-feed/hooks/hooks.json` (`{ "modules": ["./register.ts"] }`), `hooks/register.ts`, `hooks/feed.ts` (pure helpers), `hooks/register.test.ts`, `README.md`
- Modify: `tests/KhaiUSAGE.Tests/StatusLineParserTests.cs` (contract test)

**Interfaces:**
- Produces (in `hooks/feed.ts`, exported for tests): `buildPayload(rateLimits: readonly { kind: string; percentUsed: number; resetsAt?: string }[]): string | null` (null when no usable window); `collectorPath(pluginRoot: string): string` (Windows join of `pluginRoot\..\..\KhaiUSAGE.Collector.exe`, normalized).
- Produces (in `register.ts`): hooks on `session.start`, `session.measure`, `turn.complete` per Global Constraints.

- [ ] **Step 1: Failing tests** (`register.test.ts`, run with `claude plugin test mod/khaiusage-feed`):
  - `buildPayload` → for `[{kind:'five_hour',percentUsed:60,resetsAt:'2026-12-09T09:20:00.000Z'},{kind:'seven_day',percentUsed:31,resetsAt:'2026-12-15T15:00:00.000Z'},{kind:'spend_limit',percentUsed:5}]` returns exactly `{"rate_limits":{"five_hour":{"used_percentage":60,"resets_at":1796808000},"seven_day":{"used_percentage":31,"resets_at":1797346800}}}`.
  - `buildPayload([])` and only-invalid entries (NaN percent, bad date, missing resetsAt) → `null`.
  - `collectorPath('C:\\X\\mod\\khaiusage-feed')` → `'C:\\X\\KhaiUSAGE.Collector.exe'`.
  - Hook tests with mocked `$.session.usage` / `$.process.run`: `sessionStart_sendsOnce`; `measure_sendsOnlyWhenPayloadChanges`; `measure_ignoresWhenRateLimitsNotChanged`; `turnComplete_throttledTo60s` (mock clock); `neverRunsTwoAtOnce`; `processRunRejects_doesNotThrow_and_nextResultUnchanged`; `missingCollector_logsOnceAndNeverThrows`; `noWindows_noRun`.
- [ ] **Step 2:** run → RED.
- [ ] **Step 3:** implement `feed.ts` + `register.ts`. Use `$.process.run([path], { stdin: payload, timeoutMs: 5000 })`. Detect missing Collector by the rejection of `process.run` (no `$.fs` dependency); log once per session via `$.ui.log(msg, { to: 'debug' })` without payload.
- [ ] **Step 4:** GREEN; `claude plugin validate mod/khaiusage-feed` lists exactly hooks `session.start, session.measure, turn.complete` and calls `$.session.usage, $.process.run, $.ui.log`; `claude plugin validate mod` accepts the marketplace.
- [ ] **Step 5 (C#):** `ModPayloadSample_IsAccepted` in `StatusLineParserTests`: parse the exact payload string from Step 1 → `Ok`, five_hour 60 / resets `DateTimeOffset.FromUnixTimeSeconds(1796808000)`, seven_day 31. Full suite green.

### Task 2: `ClaudeModInstaller` service (CLI driver)

**Files:**
- Create: `src/KhaiUSAGE.App/Services/ClaudeCli.cs` (`ICommandRunner`, `ProcessCommandRunner`, `ClaudeCliLocator`)
- Create: `src/KhaiUSAGE.App/Services/ClaudeModInstaller.cs`
- Create: `tests/KhaiUSAGE.Tests/ClaudeModInstallerTests.cs`, fixtures `tests/KhaiUSAGE.Tests/Fixtures/plugin-list-*.json` (captured from the real `claude plugin list --json` on this machine — read-only command — then trimmed to the fields used; no personal paths beyond the KhaiUSAGE ones)

**Interfaces:**
- Produces:
  - `public sealed record CommandResult(int ExitCode, string StdOut, string StdErr, bool TimedOut)`
  - `public interface ICommandRunner { CommandResult Run(string fileName, IReadOnlyList<string> args, TimeSpan timeout); }`; `ProcessCommandRunner` (no shell; `.cmd` shim → `cmd.exe /c`).
  - `public static class ClaudeCliLocator { string? Find(Func<string,string?> pathLookup, string userProfile); }` (PATH `claude.exe`/`claude.cmd`, then `%USERPROFILE%\.local\bin\claude.exe`).
  - `public enum ModState { ClaudeNotFound, TooOld, ModFilesMissing, NotInstalled, Installed, InstalledElsewhere, Disabled, Unknown }`
  - `public sealed record ModStatus(ModState State, string? ClaudeVersion, string? InstalledFrom, string? Detail)`
  - `public sealed class ClaudeModInstaller(ICommandRunner runner, string? claudePath, string bundledMarketplaceDir)` with `ModStatus GetStatus()`, `IntegrationResult Install()`, `IntegrationResult Reinstall()`, `IntegrationResult Enable()`, `IntegrationResult Remove()`; constants `PluginId = "khaiusage-feed@khaiusage"`, `MarketplaceName = "khaiusage"`, `MinVersion = new Version(2,1,286)`; per-command timeout 60 s (`--version` 15 s).
- Consumes: `IntegrationResult` from `ClaudeIntegration.cs`.

- [ ] **Step 1: Capture real CLI output formats** (read-only): `claude --version`, `claude plugin list --json`, `claude plugin marketplace list --json` (if unsupported, note it and derive marketplace source from `plugin list`'s "read from"/source field). Save trimmed fixtures.
- [ ] **Step 2: Failing tests** (fake runner records calls, returns scripted results):
  - Status: `NoClaude_IsClaudeNotFound`; `Version2_1_200_IsTooOld`; `MissingBundledDir_IsModFilesMissing`; `NotInList_IsNotInstalled`; `InListFromThisDir_IsInstalled`; `InListFromOtherDir_IsInstalledElsewhere`; `InListDisabled_IsDisabled`; `ListNotJson_IsUnknown`; `Timeout_IsUnknown`.
  - Install: command order = `marketplace add "<dir>"` then `install khaiusage-feed@khaiusage --scope user --json`; existing `khaiusage` marketplace pointing elsewhere → `marketplace remove khaiusage` first; any non-zero exit → `Success=false` with stderr/stdout excerpt (≤ 300 chars), no further commands.
  - Remove: `uninstall khaiusage-feed@khaiusage --scope user --json`, then `marketplace remove khaiusage` only if its source path ends with `\mod` and contains `marketplace.json` listing `khaiusage-feed`; `Remove_ForeignMarketplace_LeavesIt`.
  - Enable: `plugin enable khaiusage-feed@khaiusage`.
  - Locator: PATH hit; `.cmd` shim; fallback `.local\bin`; none → null.
- [ ] **Step 3:** RED → implement → GREEN; full suite green.

### Task 3: Settings — new "Claude Code" section, policy warning, wiring

**Files:**
- Modify: `src/KhaiUSAGE.App/Shell/SettingsPresenter.cs` (mod state → text/buttons; restrictions), `src/KhaiUSAGE.App/Views/SettingsWindow.xaml(.cs)`, `src/KhaiUSAGE.App/App.xaml.cs` (construct installer with `AppPaths.AppDirectory\mod`), `src/KhaiUSAGE.App/Services/ClaudeIntegration.cs` (`ManagedPolicyWarning` adds `allowManagedModsOnly`), `src/KhaiUSAGE.App/Shell/AppPaths.cs` (`ModMarketplaceDir`)
- Modify tests: `SettingsPresenterTests.cs`, `ClaudeIntegrationTests.cs`

**Interfaces:**
- Consumes: Task 2 types.
- Produces: `SettingsPresenter.ModText(ModStatus) : string`, `SettingsPresenter.ModButtons(ModStatus, SettingsRestrictions) : (bool Install, bool Reinstall, bool Enable, bool Remove)`.

- [ ] **Step 1: Failing tests:**
  - `ModText` for every `ModState` (exact strings: `ClaudeNotFound` → "Claude Code CLI not found. Install it, or run the two commands in README."; `TooOld` → "Claude Code {v} is too old; mods need 2.1.286 or later."; `ModFilesMissing` → "Mod files not found next to the app. Install the app with scripts/publish.ps1."; `NotInstalled` → "Not installed."; `Installed` → "Installed. Quota updates from every Claude Code session."; `InstalledElsewhere` → "Installed from another folder ({path}). Reinstall to use this copy."; `Disabled` → "Installed but disabled."; `Unknown` → "Couldn't read the plugin list: {detail}").
  - `ModButtons`: matrix per state; all false when `IntegrationAllowed == false` (test mode) or a command is running.
  - `ManagedPolicyWarning` warns for `{"pluginConfigs":{"cc-plugin-sec-default@builtin":{"options":{"allowManagedModsOnly":true}}}}`; not for `false`.
- [ ] **Step 2:** implement presenter + policy; then the window: section shows mod status line, buttons, result line, note "Claude Desktop must be 2.1.286+ (check /status in the Code tab).", after success "Start a new Claude Code session, or run /reload-plugins in open sessions."; legacy block visible only when `ClaudeIntegration.GetState()` is `Connected`/`ConnectedElsewhere`: text "An older KhaiUSAGE status line is still configured." + `Disconnect` (existing logic); Connect button and statusLine install-path warnings removed. CLI calls run off the UI thread (`Task.Run`), buttons disabled meanwhile, result marshalled back.
- [ ] **Step 3:** suite green; Release 0 warnings; smoke launch with `--data-dir <temp>` (mod buttons disabled, legacy block reflects real state read-only).

### Task 4: Publish, docs

**Files:** `scripts/publish.ps1`, `README.md`, `docs/superpowers/specs/2026-12-09-phase2-tray-app-design.md` (§5.1 note: superseded by mod design for new installs)

- [ ] **Step 1:** publish copies `mod\` to `<Destination>\mod\` excluding `*.test.ts`; after publish prints "Open Claude Code sessions: run /reload-plugins". Verify with a temp `-Destination` that `mod\.claude-plugin\marketplace.json` and `mod\khaiusage-feed\hooks\register.ts` exist and no test file is copied.
- [ ] **Step 2:** README: replace statusLine setup with mod setup (Settings → Install mod; manual commands `claude plugin marketplace add "%LOCALAPPDATA%\Programs\KhaiUSAGE\mod"` / `claude plugin install khaiusage-feed@khaiusage --scope user`), what the mod sends, how to remove, legacy Disconnect.
- [ ] **Step 3:** full suite + `claude plugin test mod/khaiusage-feed` + validate green.

### Task 5: Real-machine verification (owner present)

- [ ] Republish (owner exits the app first); Settings → Install mod; `claude plugin list` shows `khaiusage-feed@khaiusage` read from `%LOCALAPPDATA%\Programs\KhaiUSAGE\mod\khaiusage-feed`.
- [ ] Owner starts a new Desktop Code-tab session and works; `usage.json` `updatedAtUtc` advances without any CLI run; icon matches the Desktop tray menu figures.
- [ ] Legacy Disconnect: `statusLine` removed; diff of `settings.json` vs backup shows only the plugin-related keys the CLI added (no `statusLine`).
- [ ] Remove mod → gone from `claude plugin list`; marketplace `khaiusage` removed; reinstall for daily use if owner wants.
- [ ] Update PHASE2-REPORT (new section) with evidence; ask owner to commit.
