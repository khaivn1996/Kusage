using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using KhaiUSAGE.App.Services;
using KhaiUSAGE.App.Shell;
using KhaiUSAGE.App.Views;
using KhaiUSAGE.Collector;
using Microsoft.Win32;

namespace KhaiUSAGE.App;

/// <summary>
/// Tray application lifetime: single instance, settings, theme, snapshot monitoring, tray icon,
/// popup and threshold notifications. All state is touched on the UI thread only.
/// </summary>
public partial class App : System.Windows.Application
{
    private const string OfficialUsageUrl = "https://claude.ai/settings/usage";
    private const string BalloonTitle = "Claude Code quota";
    private static readonly TimeSpan SnapshotDebounce = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan ReevaluateInterval = TimeSpan.FromSeconds(30);

    /// <summary>A click on the tray icon right after the popup closed by losing focus is that same click.</summary>
    private const long ReopenGuardMs = 400;

    /// <summary>How long Reset data waits for the Collector's snapshot lock.</summary>
    private static readonly TimeSpan ResetLockTimeout = TimeSpan.FromSeconds(2);

    /// <summary>How long <c>--exit</c> waits for the running instance to let go of its single-instance mutex.</summary>
    private static readonly TimeSpan ExitRequestTimeout = TimeSpan.FromSeconds(10);

    /// <summary><c>--exit</c> exit code when the running instance did not exit in time (1 = crash, 2 = a setup step failed).</summary>
    private const int ExitTimedOutCode = 3;

    private SingleInstance? _instance;
    private AppSettings _settings = new();
    private AppSettingsStore? _settingsStore;
    private ThemeManager? _theme;
    private SnapshotMonitor? _monitor;
    private TrayIconHost? _tray;
    private OverlayController? _overlay;
    private DispatcherTimer? _reevaluateTimer;
    private NotifyStateStore? _notifyStore;
    private NotifyState _notifyState = NotifyState.Empty;
    private UsagePopup? _popup;
    private SettingsWindow? _settingsWindow;
    private long _popupClosedAtMs = long.MinValue / 2;
    private volatile bool _shuttingDown;
    private bool _cleanedUp;

    /// <summary>The last exception written to crash.log: an unhandled dispatcher exception is reported again by the AppDomain.</summary>
    private static Exception? _lastLoggedCrash;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Attached first, so nothing that fails during startup goes unlogged.
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        try
        {
            Start(e.Args);
        }
        catch (Exception ex)
        {
            // Covers option parsing, path configuration and single-instance acquisition too.
            LogCrash(ex, "Startup");
            try { Cleanup(); } catch (Exception cleanupError) { LogCrash(cleanupError, "Startup cleanup"); }
            Shutdown(1);
        }
    }

    private void Start(IReadOnlyList<string> args)
    {
        var options = AppOptions.Parse(args);
        AppPaths.Configure(options);

        // Headless modes: no tray, no windows, no overlay, no single-instance mutex. --exit wins over the setup modes,
        // and --install over --uninstall (the less destructive one when both are given by mistake).
        if (options.Exit)
        {
            _shuttingDown = true;
            var exited = SingleInstance.RequestExit(SingleInstance.SuffixFor(options.DataDirectory), ExitRequestTimeout);
            Shutdown(exited ? 0 : ExitTimedOutCode);
            return;
        }

        if (options.Install || options.Uninstall)
        {
            _shuttingDown = true;
            Shutdown(RunSetup(options));
            return;
        }

        _instance = SingleInstance.TryAcquire(SingleInstance.SuffixFor(options.DataDirectory));
        if (_instance is null)
        {
            _shuttingDown = true;
            Shutdown(0);
            return;
        }

        System.Windows.Forms.Application.EnableVisualStyles();

        var dataDir = AppPaths.DataDirectory;
        _settingsStore = new AppSettingsStore(dataDir);
        _settings = _settingsStore.Load();

        _theme = new ThemeManager(this);
        _theme.Apply(_settings.Theme);

        _notifyStore = new NotifyStateStore(dataDir);
        _notifyState = _notifyStore.Load();

        _monitor = new SnapshotMonitor(dataDir, SnapshotDebounce);
        _monitor.Changed += OnSnapshotChanged;
        try
        {
            _monitor.Start();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Data directory not usable: keep running and show N/A rather than crash.
            Debug.WriteLine("SnapshotMonitor.Start failed: " + ex);
        }

        // Tray callbacks are posted, not run inside the WinForms click handler: exceptions then follow the
        // dispatcher's policy, and Exit does not dispose the context menu from inside its own click handler.
        _tray = new TrayIconHost();
        _tray.ToggleRequested += () => RunOnUi(() => TogglePopup());
        _tray.OpenRequested += () => RunOnUi(() => ShowPopup());
        _tray.SettingsRequested += () => RunOnUi(ShowSettings);
        _tray.OfficialUsageRequested += () => RunOnUi(OpenOfficialUsage);
        _tray.ExitRequested += RequestExit;

        _reevaluateTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = ReevaluateInterval };
        _reevaluateTimer.Tick += (_, _) => OnReevaluateTick();
        _reevaluateTimer.Start();

        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.TimeChanged += OnTimeChanged;

        _instance.ListenForShowRequests(() => RunOnUi(() => ShowPopup()));
        _instance.ListenForExitRequests(RequestExit);

        // After the tray icon exists: the overlay is optional and the tray stays the fallback.
        StartOverlay();

        UpdateAll();
    }

    /// <summary>
    /// Runs <c>--install</c> or <c>--uninstall</c> against the real services and writes the JSON report to
    /// <c>--result</c> (if given). Returns the exit code: the report's (0/2), or 1 after a crash (logged).
    /// </summary>
    private static int RunSetup(AppOptions options)
    {
        var action = options.Install ? "install" : "uninstall";
        try
        {
            var mode = SetupRunner.ModeFor(
                AppPaths.IsDataDirectoryOverridden,
                AppPaths.IsClaudeSettingsOverridden || options.ClaudeSettingsPath is not null);
            var mod = new ModOps(new ClaudeModInstaller(
                new ProcessCommandRunner(),
                ClaudeCliLocator.FindDefault(),
                AppPaths.ModMarketplaceDir));
            var statusLine = new StatusLineOps(
                new ClaudeIntegration(AppPaths.ClaudeSettingsPath, AppPaths.CollectorExe, AppPaths.BackupDirectory));
            var runner = new SetupRunner(
                mod,
                new AutoStartOps(new AutoStart()),
                statusLine,
                Path.Combine(AppPaths.DataDirectory, SetupRunner.MarkerFileName),
                AppPaths.AppExe,
                mode.TestMode,
                () => DateTimeOffset.Now,
                mode.StatusLineWritable,
                mode.MarkerWritable);

            var report = options.Install ? runner.Install() : runner.Uninstall();
            if (options.ResultPath is { } resultPath) SetupReportJson.Write(resultPath, report);
            return report.ExitCode;
        }
        catch (Exception ex)
        {
            LogCrash(ex, "Setup (--" + action + ")");
            return 1;
        }
    }

    /// <summary>
    /// Creates the taskbar overlay (its window exists, hidden, even when the setting is off, so it hears
    /// TaskbarCreated). A failure here is logged and leaves the app running with the tray icon only.
    /// </summary>
    private void StartOverlay()
    {
        try
        {
            var debugStatePath = AppPaths.IsDataDirectoryOverridden
                ? Path.Combine(AppPaths.DataDirectory, OverlayController.DebugStateFileName)
                : null;
            _overlay = new OverlayController(
                new TaskbarProbe(),
                () => _settings.ShowOnTaskbar,
                onClick: anchor => RunOnUi(() => TogglePopup(anchor)),
                onOpen: () => RunOnUi(() => ShowPopup(_overlay?.State.BoundsPx)),
                onSettings: () => RunOnUi(ShowSettings),
                onOfficialUsage: () => RunOnUi(OpenOfficialUsage),
                onExit: RequestExit,
                logError: LogCrash,
                debugStatePath: debugStatePath);
            _overlay.Start();
        }
        catch (Exception ex)
        {
            LogCrash(ex, "Taskbar overlay startup");
            try { _overlay?.Dispose(); } catch (Exception disposeError) { LogCrash(disposeError, "Taskbar overlay startup cleanup"); }
            _overlay = null;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Cleanup();
        base.OnExit(e);
    }

    /// <summary>
    /// Every 30 s: restarts the snapshot monitor if it is not running (its Start failed, or the data directory was
    /// deleted and recreated), then re-evaluates ages, countdowns and alerts.
    /// </summary>
    private void OnReevaluateTick()
    {
        if (_shuttingDown) return;
        _monitor?.Recover();
        UpdateAll();
    }

    /// <summary>Re-renders icon, tooltip and the open popup from the current snapshot, then evaluates alerts.</summary>
    private void UpdateAll()
    {
        if (_shuttingDown || _tray is null || _monitor is null) return;

        var now = DateTimeOffset.UtcNow;
        var tz = TimeZoneInfo.Local;
        var snapshot = _monitor.Current;

        var fiveHour = QuotaPresenter.Present(snapshot?.FiveHour, _settings.Display, now, tz);
        var sevenDay = QuotaPresenter.Present(snapshot?.SevenDay, _settings.Display, now, tz);
        _tray.Update(fiveHour, sevenDay, _settings.Display);
        _overlay?.Update(OverlayPresenter.Rows(fiveHour, sevenDay), TrayIconRenderer.Tooltip(fiveHour, sevenDay, _settings.Display));
        _popup?.Refresh();

        EvaluateNotifications(snapshot, now, tz);
    }

    private void EvaluateNotifications(UsageSnapshot? snapshot, DateTimeOffset now, TimeZoneInfo tz)
    {
        var (alerts, state) = NotificationPlanner.Plan(
            snapshot, _notifyState, _settings.Thresholds, _settings.NotificationsEnabled, now);

        var changed = !state.SentKeys.SetEquals(_notifyState.SentKeys);
        _notifyState = state;

        if (alerts.Count > 0)
        {
            // One balloon per evaluation: a second ShowBalloonTip would replace the first.
            var text = string.Join("\n", alerts.Select(a => string.Create(CultureInfo.InvariantCulture,
                $"{a.WindowLabel} quota at {Math.Round(a.UsedPercentage, MidpointRounding.AwayFromZero)}% — {QuotaPresenter.FormatReset(a.ResetsAtUtc, now, tz)}")));
            var icon = alerts.Any(a => a.Threshold >= 95)
                ? System.Windows.Forms.ToolTipIcon.Warning
                : System.Windows.Forms.ToolTipIcon.Info;
            _tray?.ShowBalloon(BalloonTitle, text, icon);
        }

        if (!changed || _notifyStore is null) return;
        try
        {
            _notifyStore.Save(state);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Kept in memory; at worst an alert repeats after a restart.
            Debug.WriteLine("NotifyStateStore.Save failed: " + ex);
        }
    }

    private PopupData CurrentPopupData() =>
        new(_monitor?.Current, _monitor?.LastReadErrorUtc, _settings.Display);

    /// <param name="anchorPx">Taskbar overlay bounds (physical pixels) to open above; null opens at the cursor.</param>
    private void ShowPopup(Rect? anchorPx = null)
    {
        if (_shuttingDown) return;
        if (_popup is not null)
        {
            _popup.Activate();
            return;
        }

        var popup = new UsagePopup(CurrentPopupData, OpenOfficialUsage, openSettings: ShowSettings, anchorPx: anchorPx);
        popup.Closed += (_, _) =>
        {
            if (ReferenceEquals(_popup, popup)) _popup = null;
            _popupClosedAtMs = Environment.TickCount64;
        };
        _popup = popup;
        popup.Show();
        popup.Activate();
    }

    private void TogglePopup(Rect? anchorPx = null)
    {
        if (_popup is not null)
        {
            _popup.Dismiss();
            return;
        }

        if (Environment.TickCount64 - _popupClosedAtMs < ReopenGuardMs) return;
        ShowPopup(anchorPx);
    }

    /// <summary>Opens the Settings window, or brings the open one to the front (single instance).</summary>
    private void ShowSettings()
    {
        if (_shuttingDown) return;
        if (_settingsWindow is not null)
        {
            if (_settingsWindow.WindowState == System.Windows.WindowState.Minimized)
                _settingsWindow.WindowState = System.Windows.WindowState.Normal;
            _settingsWindow.Activate();
            return;
        }

        var claude = new ClaudeIntegration(AppPaths.ClaudeSettingsPath, AppPaths.CollectorExe, AppPaths.BackupDirectory);
        var modInstaller = new ClaudeModInstaller(
            new ProcessCommandRunner(),
            ClaudeCliLocator.FindDefault(),
            AppPaths.ModMarketplaceDir);
        var restrictions = SettingsPresenter.Restrictions(AppPaths.IsDataDirectoryOverridden, AppPaths.IsClaudeSettingsOverridden);
        // No controller = it failed to start (logged): Settings says so instead of showing no status at all.
        IOverlayStatus overlayStatus = _overlay is not null ? _overlay : FailedOverlayStatus.Instance;
        var window = new SettingsWindow(_settings, ApplySettings, new AutoStart(), claude, modInstaller, AppPaths.ClaudeSettingsPath, ResetData, restrictions, overlayStatus);
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_settingsWindow, window)) _settingsWindow = null;
        };
        _settingsWindow = window;
        window.Show();
        window.Activate();
    }

    /// <summary>Applies a settings change live (theme, icon, tooltip, popup, alerts) and saves it. False when saving failed.</summary>
    private bool ApplySettings(AppSettings next)
    {
        _settings = next;
        _theme?.Apply(next.Theme);
        _overlay?.SetEnabled(next.ShowOnTaskbar);
        UpdateAll();

        if (_settingsStore is null) return false;
        try
        {
            _settingsStore.Save(next);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine("AppSettingsStore.Save failed: " + ex);
            return false;
        }
    }

    /// <summary>
    /// Deletes usage.json (under the Collector's lock) and notify-state.json, then re-reads so the app shows N/A
    /// until Claude Code sends new data. notify-state.json is kept when usage.json could not be deleted, so the
    /// old cycle's alerts are not raised again.
    /// </summary>
    private ResetDataOutcome ResetData()
    {
        bool deleted;
        try
        {
            deleted = new SnapshotStore(AppPaths.DataDirectory).Delete(ResetLockTimeout);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException)
        {
            Debug.WriteLine("SnapshotStore.Delete failed: " + ex);
            deleted = false;
        }

        if (!deleted)
            return new ResetDataOutcome(false, "Couldn't delete usage.json; it may be in use. Nothing was reset. Try again.");

        _notifyStore?.Delete();
        _notifyState = NotifyState.Empty;
        _monitor?.Refresh();
        UpdateAll();
        return new ResetDataOutcome(true, "Local quota data deleted. KhaiUSAGE shows N/A until Claude Code sends new data.");
    }

    private void OpenOfficialUsage()
    {
        try
        {
            Process.Start(new ProcessStartInfo(OfficialUsageUrl) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            Debug.WriteLine("Opening the official usage page failed: " + ex);
        }
    }

    /// <summary>Called on a ThreadPool thread, possibly just after the monitor was disposed.</summary>
    private void OnSnapshotChanged() => RunOnUi(UpdateAll);

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume) return;
        RunOnUi(() =>
        {
            _monitor?.Refresh();
            UpdateAll();
        });
    }

    private void OnTimeChanged(object? sender, EventArgs e) =>
        RunOnUi(() =>
        {
            TimeZoneInfo.ClearCachedData();
            UpdateAll();
        });

    /// <summary>Marshals to the UI thread; drops the call once shutdown has started.</summary>
    private void RunOnUi(Action action)
    {
        if (_shuttingDown) return;
        var dispatcher = Dispatcher;
        if (dispatcher.HasShutdownStarted) return;
        dispatcher.BeginInvoke(() =>
        {
            if (!_shuttingDown) action();
        });
    }

    /// <summary>Posted like the other tray commands, but must run even after the shutting-down flag is set.</summary>
    private void RequestExit()
    {
        var dispatcher = Dispatcher;
        if (dispatcher.HasShutdownStarted) return;
        dispatcher.BeginInvoke(ExitApp);
    }

    private void ExitApp()
    {
        Cleanup();
        Shutdown();
    }

    /// <summary>
    /// Idempotent teardown: flag → hide tray icon → timers → taskbar overlay (thread, WinEvent hook, SystemEvents,
    /// window) → windows → monitor → tray icon → theme/system events → single-instance handles. The icon is hidden before anything that can throw, so a crash leaves no ghost icon.
    /// </summary>
    private void Cleanup()
    {
        if (_cleanedUp) return;
        _cleanedUp = true;
        _shuttingDown = true;

        try
        {
            _tray?.Hide();
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Hiding the tray icon failed: " + ex);
        }

        _reevaluateTimer?.Stop();
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.TimeChanged -= OnTimeChanged;

        // Spec §5.8 says overlay before the tray icon: the icon is only *hidden* above (no ghost icon on a crash);
        // the overlay is disposed here, before the tray is disposed below. Dispose never throws.
        var overlay = _overlay;
        _overlay = null;
        overlay?.Dispose();

        _popup?.Dismiss();
        _popup = null;

        var settingsWindow = _settingsWindow;
        _settingsWindow = null;
        settingsWindow?.Close();

        if (_monitor is not null)
        {
            _monitor.Changed -= OnSnapshotChanged;
            _monitor.Dispose();
        }

        _tray?.Dispose();
        _theme?.Dispose();
        _instance?.Dispose();
    }

    /// <summary>Writes the exception to crash.log once (never throws).</summary>
    private static void LogCrash(Exception exception, string context)
    {
        if (ReferenceEquals(Interlocked.Exchange(ref _lastLoggedCrash, exception), exception)) return;
        CrashLog.Write(AppPaths.DataDirectory, exception, context, DateTimeOffset.UtcNow);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogCrash(e.Exception, "DispatcherUnhandledException");

        // The process is going down: at least remove the tray icon so no ghost icon is left behind.
        try
        {
            Cleanup();
        }
        catch (Exception ex)
        {
            LogCrash(ex, "Cleanup after DispatcherUnhandledException");
        }
    }

    /// <summary>Any thread; the process terminates after this returns.</summary>
    private void OnAppDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        var exception = e.ExceptionObject as Exception
                        ?? new InvalidOperationException("Non-exception object thrown: " + e.ExceptionObject?.GetType().FullName);
        LogCrash(exception, "AppDomain.UnhandledException");

        try
        {
            _tray?.Hide();
        }
        catch (Exception ex)
        {
            LogCrash(ex, "Hiding the tray icon after AppDomain.UnhandledException");
        }
    }

    /// <summary>Unobserved task faults do not end the process; they are only logged.</summary>
    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e) =>
        LogCrash(e.Exception, "TaskScheduler.UnobservedTaskException");
}
