# Phase 3 — Taskbar overlay Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Show the 5h/7d quota bars in the left corner of the Windows 11 taskbar (where the weather widget sits), hiding automatically whenever it is not safe, with the tray icon as fallback.

**Architecture:** Pure, tested decision code (`OverlayPlacement`, `OverlayPresenter`) decides *whether/where/what* to show from a `TaskbarSnapshot`; a `TaskbarProbe` builds that snapshot from public Win32 APIs + read-only UI Automation on a background thread; an `OverlayController` drives a borderless, non-activating, topmost WPF `TaskbarOverlayWindow` and keeps it above the taskbar via an out-of-context WinEvent hook.

**Tech Stack:** .NET 10 WPF (+ existing WinForms tray), `System.Windows.Automation` (UIAutomationClient, in-box), P/Invoke to user32/shell32/dwmapi, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-09-phase3-taskbar-overlay-design.md` (approved 09/12/2026).

## Global Constraints

- No DLL injection, no `SetParent` into Explorer windows, no in-process hooks; WinEvent hooks only with `WINEVENT_OUTOFCONTEXT`. Registry: read-only. Never change Windows settings.
- Allowed P/Invoke: `SHAppBarMessage`, `FindWindow(Ex)`, `GetWindowRect`, `SetWindowPos`, `RegisterWindowMessage("TaskbarCreated")`, `SetWinEventHook`/`UnhookWinEvent`, `SHQueryUserNotificationState`, `MonitorFromWindow`, `GetDpiForWindow`, `GetWindowLong(Ptr)`/`SetWindowLong(Ptr)` (own window styles only), `DwmGetWindowAttribute`, existing `DestroyIcon`.
- UI Automation: read-only, never on the UI thread; elements `AutomationId="StartButton"`, `AutomationId="WidgetsButton"` under the `Shell_TrayWnd` UIA element.
- Overlay window: `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`, topmost, `ShowInTaskbar=false`, `ShowActivated=false`, transparent background, never takes keyboard focus.
- Layout (DIP): left margin 8; width 172; height = taskbar height; two rows: label `5h`/`7d`, bar 96×6 rounded, value text; font Segoe UI Variable/Segoe UI ~11 px; bar colors = `QuotaPresenter.ColorHex(severity)`; text color from taskbar theme `HKCU\…\Themes\Personalize\SystemUsesLightTheme` (0 → white text, 1/missing → black text).
- Visible only if: `ShowOnTaskbar` on; taskbar found at bottom of primary monitor; not auto-hide; centered (`TaskbarAl` ≠ 0, missing = centered); no `WidgetsButton` in UIA (registry `TaskbarDa` only if UIA unreadable; missing = on); StartButton.left − taskbar.left ≥ width + 2×8 DIP; notification state not busy/D3D-fullscreen/presentation; not disabled by an error this run.
- Re-evaluation: events (`TaskbarCreated`, display/DPI change, `UserPreferenceChanged`, resume, `EVENT_SYSTEM_FOREGROUND`) + 1 s timer (cached StartButton rect, taskbar rect, notification state, `TaskbarAl`); re-find UIA elements on failure/`TaskbarCreated`/rect or DPI change and every 5 s for `WidgetsButton`. Move/show/hide only when the result changes.
- Hidden-reason strings (exact): `Shown` · `Hidden: turned off.` · `Hidden: the Widgets button is on. Turn it off in Taskbar settings.` · `Hidden: the taskbar is left-aligned.` · `Hidden: taskbar auto-hide is on.` · `Hidden: not enough room left of the Start button.` · `Hidden: a full-screen app is running.` · `Hidden: the taskbar is not at the bottom.` · `Hidden: the taskbar layout couldn't be read (Windows 11 only).` · `Hidden: the taskbar display hit an error (see crash.log). Restart KhaiUSAGE to try again.`
- CPU idle ≤ 0.5%; no new NuGet; `TreatWarningsAsErrors`; English UI.
- **Git: no commits during execution** (owner commits on request).

## Review Focus

1. Opening/closing apps shifts the centered icons (Start moves) → overlay must hide/re-check within ≤ 1 s, never overlap Start (Task 1 `NotEnoughRoom_Hidden` + Task 3 timer cadence).
2. Explorer restart / sleep-resume → overlay re-appears, hook re-registered, no duplicate windows (Task 3 `TaskbarCreated` handling).
3. Clicking the overlay or the taskbar must never steal focus from the user's active window (Task 3 window styles).
4. DPI 125/150% and per-monitor DPI → correct size and position (Task 1 DPI theory).
5. UIA failing/slow or Explorer not running → no crash, no UI freeze, reason "layout couldn't be read" (Task 2 + Task 3).

---

### Task 1: Pure decision + presentation logic, settings field

**Files:**
- Create: `src/KhaiUSAGE.App/Services/OverlayPlacement.cs`, `src/KhaiUSAGE.App/Services/OverlayPresenter.cs`
- Modify: `src/KhaiUSAGE.App/Services/AppSettings.cs` (`ShowOnTaskbar = true`), `src/KhaiUSAGE.App/Shell/SettingsPresenter.cs` (`OverlayReasonText`)
- Test: `tests/KhaiUSAGE.Tests/OverlayPlacementTests.cs`, `OverlayPresenterTests.cs`, extend `AppSettingsTests.cs`, `SettingsPresenterTests.cs`

**Interfaces:**
- Produces:
  - `public enum OverlayReason { Shown, TurnedOff, WidgetsOn, LeftAligned, AutoHide, NotEnoughRoom, FullScreen, NotAtBottom, LayoutUnreadable, Error }`
  - `public sealed record TaskbarSnapshot(bool Found, Rect TaskbarPx, Rect MonitorPx, double DpiScale, bool IsBottom, bool AutoHide, bool? CenteredFromRegistry, bool? WidgetsButtonPresent, bool? WidgetsFromRegistry, double? StartLeftPx, bool FullScreen)` (`Rect` = `System.Windows.Rect`, physical pixels)
  - `public sealed record OverlayState(OverlayReason Reason, Rect? BoundsPx)` (`Visible => Reason == Shown`)
  - `public static class OverlayPlacement { const double WidthDip = 172, MarginDip = 8; OverlayState Evaluate(TaskbarSnapshot s, bool enabled, bool disabledByError); }` — check order: Error → TurnedOff → !Found → NotAtBottom → AutoHide → LeftAligned → WidgetsOn → LayoutUnreadable (StartLeft null) → NotEnoughRoom → FullScreen → Shown. Bounds: `x = taskbar.Left + Margin*scale`, `y = taskbar.Top`, `w = Width*scale`, `h = taskbar.Height`.
  - `public sealed record OverlayRow(string Label, double BarFraction, string BarColorHex, string ValueText, bool Dimmed)`; `public static class OverlayPresenter { IReadOnlyList<OverlayRow> Rows(WindowView fiveHour, WindowView sevenDay); }` (labels `5h`/`7d`; N/A → fraction 0, `–`, grey, dimmed; Stale/Waiting → dimmed, grey bar)
  - `SettingsPresenter.OverlayReasonText(OverlayReason) : string` (exact strings from Global Constraints).

- [ ] **Step 1: Failing tests:** one test per reason (snapshot built from a valid baseline: taskbar 0,1032,1920,48; scale 1.0; Start at 672; no widgets; centered) flipping one input; precedence (Error beats TurnedOff beats …); `WidgetsButtonPresent == null` falls back to `WidgetsFromRegistry`, both null → WidgetsOn; `CenteredFromRegistry == null` → centered; DPI theory 1.0/1.25/1.5 → bounds `(8,1032,172,48)`, `(10,…,215,…)`, `(12,…,258,…)` with taskbar height from snapshot; `StartLeftPx = 188` (exactly 172+2·8 at 1.0, taskbar.Left 0) → Shown, 187 → NotEnoughRoom. Presenter rows for Fresh/Stale/N/A/Remaining mode. Settings: file without `showOnTaskbar` → true; round-trip false. Reason texts exact.
- [ ] **Step 2:** RED → implement → GREEN; full suite green.

### Task 2: `TaskbarProbe` (Win32 + UI Automation, read-only)

**Files:**
- Create: `src/KhaiUSAGE.App/Shell/NativeMethods.cs` (all P/Invoke of this phase, `LibraryImport` where possible), `src/KhaiUSAGE.App/Shell/TaskbarProbe.cs`
- Test: `tests/KhaiUSAGE.Tests/TaskbarProbeTests.cs`

**Interfaces:**
- Consumes: `TaskbarSnapshot` (Task 1).
- Produces: `public sealed class TaskbarProbe : IDisposable { TaskbarSnapshot Capture(bool refindElements); }` — must be called on a non-UI thread; caches `AutomationElement`s for `StartButton`/`WidgetsButton`; any UIA/COM exception → corresponding field `null` (never throws); `FullScreen` from `SHQueryUserNotificationState`; `IsBottom`/`AutoHide` from `SHAppBarMessage(ABM_GETTASKBARPOS / ABM_GETSTATE)`; DPI from `GetDpiForWindow(Shell_TrayWnd)/96`; registry reads read-only.
- Produces (pure, testable): `internal static TaskbarSnapshot Compose(...)` mapping raw readings → snapshot (unit-tested without Windows).

- [ ] **Step 1: Failing tests:** `Compose` cases (ABE_BOTTOM vs others; autohide bit; registry values present/missing; element reads null); a **live read-only integration test** `Capture_OnThisMachine_FindsTaskbar` that skips (returns) when no `Shell_TrayWnd`, otherwise asserts `Found`, `IsBottom`, `StartLeftPx > 0`, runs `Capture` 20× under 500 ms total, and never throws when called from a worker thread.
- [ ] **Step 2:** RED → implement → GREEN; full suite green.

### Task 3: Overlay window, controller, App wiring

**Files:**
- Create: `src/KhaiUSAGE.App/Views/TaskbarOverlayWindow.xaml(.cs)`, `src/KhaiUSAGE.App/Shell/OverlayController.cs`
- Modify: `src/KhaiUSAGE.App/App.xaml.cs` (create controller at startup when `ShowOnTaskbar`; call `controller.Update(rows, tooltip)` inside `UpdateAll`; context-menu commands; cleanup order: controller before tray), `src/KhaiUSAGE.App/Views/UsagePopup.xaml.cs` (optional anchor: `Rect? anchorPx` → bottom-left at anchor's top-left), `TogglePopup(Rect? anchor = null)`
- Test: `tests/KhaiUSAGE.Tests/OverlayControllerTests.cs` (logic seams only), extend `WindowLifetimeTests` (overlay window create/close 40× collectable)

**Interfaces:**
- Consumes: Tasks 1–2.
- Produces: `public sealed class OverlayController : IDisposable` with `OverlayState State`, `event Action<OverlayState>? StateChanged`, `void Update(IReadOnlyList<OverlayRow> rows, string tooltip)`, `void SetEnabled(bool)`, `void Start()`; constructor takes `TaskbarProbe`, `Func<bool> isEnabled`, callbacks `onClick(Rect anchorPx)`, `onOpen`, `onSettings`, `onOfficialUsage`, `onExit`.
- Seam for tests: `internal static bool ShouldApply(OverlayState previous, OverlayState next)` (true only when reason or bounds changed) and the timer/probe running on a background `System.Threading.Timer` with results posted via Dispatcher.

- [ ] **Step 1: Failing tests:** `ShouldApply` matrix; overlay window lifetime collectable; (manual items listed for Task 5).
- [ ] **Step 2: Implement:** window styles set in `SourceInitialized` via `SetWindowLongPtr` (`WS_EX_TOOLWINDOW|WS_EX_NOACTIVATE|WS_EX_TOPMOST`); `SetWindowPos(HWND_TOPMOST, …, SWP_NOACTIVATE)` on apply and on `EVENT_SYSTEM_FOREGROUND` (out-of-context hook, delegate kept alive in a field, unhooked on Dispose); `TaskbarCreated` handled via `HwndSource` hook on the overlay window → force re-find + re-evaluate; display/DPI/preference/resume events → re-evaluate; 1 s timer with re-find rules from Global Constraints; any exception in controller → log via `CrashLog`, set `disabledByError`, hide window, raise `StateChanged(Error)`; WPF `ContextMenu` with Open / Settings… / Open official usage / Exit; click → `onClick(bounds)`; tooltip = tray tooltip text.
- [ ] **Step 3:** suite green; Release 0 warnings; smoke: launch Release with `--data-dir <temp>` + synthetic usage, read the overlay window rect via a read-only UIA/`FindWindow` check (class or title "KhaiUSAGE overlay") and confirm it sits inside the taskbar rect left of Start (Widgets is ON on the owner's machine, so expect **hidden** with reason WidgetsOn — assert that instead, via a debug state file or log line the controller writes only in test mode `--data-dir`).

### Task 4: Settings "Taskbar" section, docs

**Files:**
- Modify: `src/KhaiUSAGE.App/Views/SettingsWindow.xaml(.cs)` (checkbox `Show quota on the taskbar`, live status line subscribed to `StateChanged` (unsubscribe on close), button `Open taskbar settings` → `Process.Start("ms-settings:taskbar")` shown only for WidgetsOn/LeftAligned/AutoHide), `App.xaml.cs` (pass controller to Settings), `README.md` (overlay section + how to turn off Widgets), `docs/superpowers/specs/2026-12-09-phase3-taskbar-overlay-design.md` (nothing unless deviations)
- Test: `SettingsPresenterTests.cs` (button visibility per reason)

- [ ] **Step 1:** failing presenter tests → implement → GREEN; suite green; Release 0 warnings.

### Task 5: Real-machine verification (owner present)

- [ ] Publish (owner exits app first); overlay hidden with "Widgets button is on" while Widgets is on.
- [ ] Owner turns off Widgets → overlay appears ≤ 2 s in the left corner; does not cover Start/icons; values match popup; click toggles popup above it; right-click menu works and closes on outside click; hover tooltip; never steals focus (type in another window while clicking overlay).
- [ ] Open/close several apps → overlay never overlaps Start; left-align taskbar → hidden; auto-hide → hidden; F11 fullscreen video → hidden then back; Explorer restart → back; sleep/resume → back; 125% DPI → correct size; light/dark taskbar theme.
- [ ] Measure: CPU idle over 60 s, RAM delta with overlay on vs off.
- [ ] Report section in PHASE2-REPORT (or new PHASE3-REPORT.md); ask owner to commit.
