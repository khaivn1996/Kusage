using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using KhaiUSAGE.App.Services;
using KhaiUSAGE.App.Views;
using Microsoft.Win32;

namespace KhaiUSAGE.App.Shell;

/// <summary>
/// Drives the taskbar overlay: probes the taskbar on one background thread (state-based cadence, see
/// <see cref="ProbeInterval"/>; UIA tree searches per <see cref="RefindSchedule"/>; immediate wake-ups on events), evaluates <see cref="OverlayPlacement"/> on the UI thread, and moves/shows/hides the
/// <see cref="TaskbarOverlayWindow"/> only when the result changes. Any failure disables the overlay for this run
/// (in memory only), hides it and reports <see cref="OverlayReason.Error"/>; the tray icon is unaffected.
/// Create, use and dispose on the UI thread.
/// </summary>
public sealed class OverlayController : IDisposable, IOverlayStatus
{
    public const string DebugStateFileName = "overlay-state.txt";

    private static readonly TimeSpan JoinTimeout = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan FastInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan SlowInterval = TimeSpan.FromSeconds(5);

    /// <summary>Lower bound of one probe sleep: an overdue search never turns the loop into a busy loop.</summary>
    private static readonly TimeSpan MinWait = TimeSpan.FromMilliseconds(50);
    private const string TrayClass = "Shell_TrayWnd";

    private readonly TaskbarProbe _probe;
    private readonly Func<bool> _isEnabled;
    private readonly Action<Rect> _onClick;
    private readonly Action _onOpen;
    private readonly Action _onSettings;
    private readonly Action _onOfficialUsage;
    private readonly Action _onExit;
    private readonly Action<Exception, string>? _logError;
    private readonly string? _debugStatePath;
    private readonly Dispatcher _dispatcher;
    private readonly AutoResetEvent _wake = new(false);

    /// <summary>Kept in a field for as long as the WinEvent hook is installed (the native side holds only a pointer).</summary>
    private readonly NativeMethods.WinEventProc _winEventProc;

    private TaskbarOverlayWindow? _window;
    private Thread? _thread;
    private nint _hook;
    private bool _started;
    private bool _systemEventsHooked;
    private bool _enabled = true;
    private bool _disabledByError;
    private bool _hasApplied;
    private IReadOnlyList<OverlayRow>? _rows;
    private string? _tooltip;

    private volatile bool _disposed;
    private volatile bool _probing;
    private volatile bool _forceApply;
    private int _forceRefind;
    private int _captureCount;
    private int _refindCount;

    /// <summary>Published by the UI thread after each applied state; read by the probe thread.</summary>
    private volatile int _intervalMs = (int)FastInterval.TotalMilliseconds;
    private volatile int _lastReason = (int)OverlayReason.LayoutUnreadable;

    /// <param name="probe">Owned: disposed with the controller.</param>
    /// <param name="isEnabled">The ShowOnTaskbar setting; read on the UI thread at every evaluation.</param>
    /// <param name="onClick">Left click; receives the overlay bounds in physical pixels.</param>
    /// <param name="logError">Writes to crash.log; null logs nothing.</param>
    /// <param name="debugStatePath">Test mode only (<c>--data-dir</c>): file rewritten with the state on each change.</param>
    public OverlayController(
        TaskbarProbe probe,
        Func<bool> isEnabled,
        Action<Rect> onClick,
        Action onOpen,
        Action onSettings,
        Action onOfficialUsage,
        Action onExit,
        Action<Exception, string>? logError = null,
        string? debugStatePath = null)
    {
        _probe = probe;
        _isEnabled = isEnabled;
        _onClick = onClick;
        _onOpen = onOpen;
        _onSettings = onSettings;
        _onOfficialUsage = onOfficialUsage;
        _onExit = onExit;
        _logError = logError;
        _debugStatePath = debugStatePath;
        _dispatcher = Dispatcher.CurrentDispatcher;
        _winEventProc = OnWinEvent;
        State = new OverlayState(OverlayReason.LayoutUnreadable, null);
    }

    public OverlayState State { get; private set; }

    /// <summary>Raised on the UI thread whenever <see cref="State"/> changes.</summary>
    public event Action<OverlayState>? StateChanged;

    internal bool IsProbeThreadStopped => _thread is null || !_thread.IsAlive;
    internal bool IsProbing => _probing;

    /// <summary>Diagnostics: probe captures and UIA tree searches since start.</summary>
    internal (int Captures, int Refinds) ProbeCounts => (Volatile.Read(ref _captureCount), Volatile.Read(ref _refindCount));
    internal bool IsOverlayWindowVisible => _window?.IsVisible == true;
    internal IReadOnlyList<OverlayRow>? CurrentRows => _rows;
    internal string? CurrentTooltip => _tooltip;

    /// <summary>Test seam: the error path exactly as a failing controller path takes it.</summary>
    internal void ReportFailure(Exception exception, string context) => Fail(exception, context);

    /// <summary>Test seam: applies a state as if the probe had produced it.</summary>
    internal void ApplyForTest(OverlayState state) => ApplyState(state);

    private bool Enabled => _enabled && _isEnabled();

    /// <summary>True only when the reason or the bounds differ (move/show/hide only on a real change).</summary>
    internal static bool ShouldApply(OverlayState previous, OverlayState next) =>
        previous.Reason != next.Reason || previous.BoundsPx != next.BoundsPx;

    /// <summary>
    /// Probe cadence by the last state: 1 s where the answer can flip quickly (Start moves, full-screen ends, Widgets
    /// turned off); 5 s for settings-like states; null = no probing (TurnedOff, Error).
    /// </summary>
    internal static TimeSpan? ProbeInterval(OverlayReason reason) => reason switch
    {
        OverlayReason.Shown or OverlayReason.NotEnoughRoom or OverlayReason.FullScreen or OverlayReason.WidgetsOn => FastInterval,
        OverlayReason.LeftAligned or OverlayReason.AutoHide or OverlayReason.NotAtBottom or OverlayReason.LayoutUnreadable => SlowInterval,
        _ => null,
    };

    /// <summary>The probe sleeps until the state cadence or the next scheduled UIA search, whichever is sooner.</summary>
    internal static TimeSpan ProbeWait(TimeSpan interval, TimeSpan untilNextSearch)
    {
        var wait = untilNextSearch < interval ? untilNextSearch : interval;
        return wait < MinWait ? MinWait : wait;
    }

    /// <summary>
    /// TaskbarDa (read every 5 s and on a preference change) flipped: Widgets was just turned on or off in Settings,
    /// so the WidgetsButton is searched right away. A value that could not be read (null) is not a change.
    /// </summary>
    internal static bool WidgetsSettingChanged(TaskbarSnapshot? last, TaskbarSnapshot current) =>
        last?.WidgetsFromRegistry is { } before && current.WidgetsFromRegistry is { } after && before != after;

    /// <summary>
    /// Spec §5.5: topmost is re-asserted only when the taskbar itself (<c>Shell_TrayWnd</c>) becomes the foreground
    /// window — clicking it can bring it above the overlay — never for other windows (e.g. the Snipping Tool overlay,
    /// another topmost window), plus after an applied re-evaluation (<see cref="TaskbarOverlayWindow.ShowAt"/>).
    /// </summary>
    internal static bool ShouldReassertTopmost(bool overlayVisible, nint foreground, nint taskbar) =>
        overlayVisible && foreground != 0 && foreground == taskbar;

    /// <summary>The taskbar rect or DPI moved since the last snapshot: the cached elements may be stale.</summary>
    internal static bool LayoutChanged(TaskbarSnapshot? last, TaskbarSnapshot current) =>
        last is not null && (last.TaskbarPx != current.TaskbarPx || !last.DpiScale.Equals(current.DpiScale));

    /// <summary>
    /// While Widgets is on, neither the Start button nor the full-screen state matters (WidgetsOn wins before those
    /// checks), so the probe reads only what can change that answer.
    /// </summary>
    internal static bool MinimalProbe(OverlayReason lastReason) => lastReason == OverlayReason.WidgetsOn;

    /// <summary>
    /// Posts to the UI thread only when the reading changed (snapshots compare by value) or a re-apply is pending:
    /// an unchanged hidden state costs no dispatcher wake-up.
    /// </summary>
    internal static bool ShouldPost(TaskbarSnapshot? lastPosted, TaskbarSnapshot current, bool forceApply) =>
        forceApply || lastPosted is null || !lastPosted.Equals(current);

    internal static string DebugStateText(OverlayState state)
    {
        var bounds = state.BoundsPx is { } b
            ? string.Create(CultureInfo.InvariantCulture, $"{b.X},{b.Y},{b.Width},{b.Height}")
            : "none";
        return $"reason={state.Reason}\nvisible={state.Visible}\nbounds={bounds}\ntext={SettingsPresenter.OverlayReasonText(state.Reason)}\n";
    }

    /// <summary>
    /// Creates the (hidden) overlay window, installs the foreground WinEvent hook, subscribes to system events and
    /// starts the probe thread. When the setting is off, the window still exists (for TaskbarCreated) but nothing is probed.
    /// </summary>
    public void Start()
    {
        if (_started || _disposed) return;
        _started = true;
        try
        {
            var window = new TaskbarOverlayWindow();
            window.Clicked += OnClicked;
            window.OpenRequested += _onOpen;
            window.SettingsRequested += _onSettings;
            window.OfficialUsageRequested += _onOfficialUsage;
            window.ExitRequested += _onExit;
            window.TaskbarCreated += OnLayoutEvent;
            window.DisplayChanged += OnLayoutEvent;
            window.SetTaskbarTheme(ThemeManager.TaskbarUsesLightTheme());
            if (_rows is not null) window.SetRows(_rows);
            if (_tooltip is not null) window.SetToolTipText(_tooltip);
            _window = window;
            window.EnsureHandle();

            _hook = NativeMethods.SetWinEventHook(
                NativeMethods.EVENT_SYSTEM_FOREGROUND, NativeMethods.EVENT_SYSTEM_FOREGROUND, 0,
                Marshal.GetFunctionPointerForDelegate(_winEventProc), 0, 0,
                NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);

            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            _systemEventsHooked = true;

            _thread = new Thread(ProbeLoop) { IsBackground = true, Name = "KhaiUSAGE taskbar probe" };
            _thread.Start();

            UpdateProbing();
        }
        catch (Exception ex)
        {
            Fail(ex, "Start");
        }
    }

    /// <summary>Content update, called with the tray icon update (same rows and tooltip text).</summary>
    public void Update(IReadOnlyList<OverlayRow> rows, string tooltip)
    {
        if (_disposed || _disabledByError) return;
        try
        {
            if (_rows is null || !rows.SequenceEqual(_rows))
            {
                _rows = rows.ToArray();
                _window?.SetRows(_rows);
            }

            if (tooltip != _tooltip)
            {
                _tooltip = tooltip;
                _window?.SetToolTipText(tooltip);
            }
        }
        catch (Exception ex)
        {
            Fail(ex, "Update");
        }
    }

    /// <summary>
    /// The ShowOnTaskbar setting changed. Off: stop probing and hide (TurnedOff). On: probe again right away.
    /// The overlay is enabled only when both this and the <c>isEnabled</c> callback say so.
    /// </summary>
    public void SetEnabled(bool enabled)
    {
        if (_disposed) return;
        _enabled = enabled;
        if (!_started) return;
        try
        {
            UpdateProbing();
        }
        catch (Exception ex)
        {
            Fail(ex, "SetEnabled");
        }
    }

    private void UpdateProbing()
    {
        if (_disposed || _disabledByError) return;
        if (Enabled)
        {
            Interlocked.Exchange(ref _forceRefind, 1);
            _forceApply = true;
            _probing = true;
            _wake.Set();
        }
        else
        {
            _probing = false;
            ApplyState(new OverlayState(OverlayReason.TurnedOff, null));
        }
    }

    /// <summary>Thread-safe: wakes the probe thread now (optionally re-finding the UIA elements).</summary>
    private void RequestEvaluate(bool refind)
    {
        if (_disposed || !_probing) return;
        if (refind) Interlocked.Exchange(ref _forceRefind, 1);
        try
        {
            _wake.Set();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>The single probe loop: never overlaps, never touches WPF; results are posted to the dispatcher.</summary>
    private void ProbeLoop()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var schedule = new RefindSchedule();
        TaskbarSnapshot? last = null;
        TaskbarSnapshot? lastPosted = null;
        while (true)
        {
            try
            {
                var wait = _probing
                    ? ProbeWait(TimeSpan.FromMilliseconds(_intervalMs), schedule.Until(clock.Elapsed, (OverlayReason)_lastReason))
                    : Timeout.InfiniteTimeSpan;
                _wake.WaitOne(wait);
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            if (_disposed) return;
            if (!_probing) continue;

            try
            {
                var reason = (OverlayReason)_lastReason;
                if (Interlocked.Exchange(ref _forceRefind, 0) == 1) schedule.Force();
                var minimal = MinimalProbe(reason);
                var snapshot = CaptureScheduled(schedule, clock, schedule.Decide(clock.Elapsed, reason), minimal);
                if (_probe.LastRefind != RefindKind.Full && LayoutChanged(last, snapshot))
                {
                    schedule.Force(); // taskbar moved/resized or DPI changed: the cached elements may be stale
                    snapshot = CaptureScheduled(schedule, clock, RefindKind.Full, minimal);
                }
                else if (WidgetsSettingChanged(last, snapshot))
                {
                    if (_probe.LastRefind == RefindKind.None)
                        snapshot = CaptureScheduled(schedule, clock, RefindKind.Widgets, minimal);
                    schedule.Arm(clock.Elapsed); // the button may be created (or removed) a moment later
                }

                last = snapshot;
                if (_disposed) return;
                if (!ShouldPost(lastPosted, snapshot, _forceApply)) continue;
                lastPosted = snapshot;
                Post(() => OnSnapshot(snapshot));
            }
            catch (Exception ex)
            {
                Post(() => Fail(ex, "Probe"));
                return;
            }
        }
    }

    /// <summary>
    /// One capture with the given search, recorded in the schedule. A full search the probe did on its own (new
    /// taskbar window) counts as forced; a first failed read made with cached elements is retried fully at once.
    /// </summary>
    private TaskbarSnapshot CaptureScheduled(RefindSchedule schedule, System.Diagnostics.Stopwatch clock, RefindKind kind, bool minimal)
    {
        var snapshot = CaptureCounted(kind, minimal);
        if (_probe.LastRefind == RefindKind.Full && kind != RefindKind.Full) schedule.Force();
        if (schedule.Record(clock.Elapsed, _probe.LastRefind, RefindSchedule.ElementsRead(snapshot)))
        {
            snapshot = CaptureCounted(RefindKind.Full, minimal);
            schedule.Record(clock.Elapsed, _probe.LastRefind, RefindSchedule.ElementsRead(snapshot));
        }

        return snapshot;
    }

    private TaskbarSnapshot CaptureCounted(RefindKind kind, bool minimal)
    {
        var snapshot = _probe.Capture(kind, minimal);
        Interlocked.Increment(ref _captureCount);
        if (_probe.LastRefind != RefindKind.None) Interlocked.Increment(ref _refindCount);
        return snapshot;
    }

    private void Post(Action action)
    {
        if (_disposed || _dispatcher.HasShutdownStarted) return;
        _dispatcher.BeginInvoke(() =>
        {
            if (!_disposed) action();
        });
    }

    private void OnSnapshot(TaskbarSnapshot snapshot)
    {
        if (_disposed || _disabledByError) return;
        try
        {
            ApplyState(OverlayPlacement.Evaluate(snapshot, Enabled, _disabledByError));
        }
        catch (Exception ex)
        {
            Fail(ex, "Apply");
        }
    }

    private void ApplyState(OverlayState next)
    {
        var changed = !_hasApplied || ShouldApply(State, next);
        if (!changed && !_forceApply) return;
        _hasApplied = true;
        _forceApply = false;
        State = next;
        _lastReason = (int)next.Reason;
        if (ProbeInterval(next.Reason) is { } interval) _intervalMs = (int)interval.TotalMilliseconds;

        if (next.Visible && next.BoundsPx is { } bounds) _window?.ShowAt(bounds);
        else _window?.HideOverlay();

        if (!changed) return; // re-applied after a layout event; nothing new to report
        WriteDebugState(next);
        RaiseStateChanged(next);
    }

    /// <summary>A subscriber's exception is its own bug: logged, never treated as an overlay failure.</summary>
    private void RaiseStateChanged(OverlayState state)
    {
        var handlers = StateChanged;
        if (handlers is null) return;
        foreach (var handler in handlers.GetInvocationList().Cast<Action<OverlayState>>())
        {
            try
            {
                handler(state);
            }
            catch (Exception ex)
            {
                try { _logError?.Invoke(ex, "Taskbar overlay: StateChanged handler"); } catch (Exception) { }
            }
        }
    }

    /// <summary>Logs, disables the overlay for this run (memory only), hides it and reports Error. Never throws.</summary>
    private void Fail(Exception exception, string context)
    {
        try
        {
            _logError?.Invoke(exception, "Taskbar overlay: " + context);
        }
        catch (Exception)
        {
            // Logging must not fail the fallback.
        }

        if (_disabledByError || _disposed) return;
        _disabledByError = true;
        _probing = false;

        try
        {
            _window?.HideOverlay();
        }
        catch (Exception)
        {
            // Best effort: the window may be the thing that failed.
        }

        State = new OverlayState(OverlayReason.Error, null);
        _lastReason = (int)OverlayReason.Error;
        _hasApplied = true;
        WriteDebugState(State);
        RaiseStateChanged(State);
    }

    private void WriteDebugState(OverlayState state)
    {
        if (_debugStatePath is null) return;
        try
        {
            File.WriteAllText(_debugStatePath, DebugStateText(state));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            System.Diagnostics.Debug.WriteLine("Writing the overlay debug state failed: " + ex.Message);
        }
    }

    private void OnClicked()
    {
        if (State is { Visible: true, BoundsPx: { } bounds }) _onClick(bounds);
    }

    /// <summary>UI thread (TaskbarCreated / WM_DISPLAYCHANGE / WM_DPICHANGED on the overlay window).</summary>
    private void OnLayoutEvent()
    {
        _forceApply = true;
        RequestEvaluate(refind: true);
    }

    /// <summary>
    /// EVENT_SYSTEM_FOREGROUND, out of context: runs on the UI thread (the installing thread) — keep it cheap.
    /// Clicking the taskbar can bring it above the overlay (see <see cref="ShouldReassertTopmost"/>); a full-screen
    /// app shows up here first.
    /// </summary>
    private void OnWinEvent(nint hook, uint eventType, nint hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (_disposed || _disabledByError) return;
        try
        {
            if (State.Visible && ShouldReassertTopmost(true, hwnd, NativeMethods.FindWindow(TrayClass, null)))
                _window?.BringToTop();
            RequestEvaluate(refind: false);
        }
        catch (Exception ex)
        {
            Fail(ex, "Foreground hook");
        }
    }

    /// <summary>
    /// SystemEvents handlers are invoked through the SynchronizationContext captured at subscription, i.e. on the UI
    /// thread here; they only use thread-safe members anyway.
    /// </summary>
    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        _forceApply = true;
        RequestEvaluate(refind: true);
    }

    /// <summary>Re-reads the taskbar theme and re-evaluates (alignment may have changed). UI thread (see above).</summary>
    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (_dispatcher.CheckAccess()) RefreshTheme();
        else Post(RefreshTheme); // only if no UI SynchronizationContext was captured at subscription
        _probe.InvalidateSettings(); // thread-safe flag: TaskbarAl/TaskbarDa re-read on the next capture
        RequestEvaluate(refind: false);
    }

    private void RefreshTheme()
    {
        if (_disposed || _disabledByError) return;
        try
        {
            _window?.SetTaskbarTheme(ThemeManager.TaskbarUsesLightTheme());
        }
        catch (Exception ex)
        {
            Fail(ex, "Theme");
        }
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume) return;
        _forceApply = true;
        RequestEvaluate(refind: true);
    }

    /// <summary>
    /// Stops the probe thread, unhooks the WinEvent hook, unsubscribes the static SystemEvents and closes the window.
    /// Idempotent; never throws. Call before the tray icon is disposed.
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _probing = false;

        try { _wake.Set(); } catch (ObjectDisposedException) { }

        if (_hook != 0)
        {
            try { NativeMethods.UnhookWinEvent(_hook); } catch (Exception) { }
            _hook = 0;
        }

        if (_systemEventsHooked)
        {
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            _systemEventsHooked = false;
        }

        var window = _window;
        _window = null;
        if (window is not null)
        {
            window.Clicked -= OnClicked;
            window.OpenRequested -= _onOpen;
            window.SettingsRequested -= _onSettings;
            window.OfficialUsageRequested -= _onOfficialUsage;
            window.ExitRequested -= _onExit;
            window.TaskbarCreated -= OnLayoutEvent;
            window.DisplayChanged -= OnLayoutEvent;
            try
            {
                window.Close();
            }
            catch (Exception ex)
            {
                try { _logError?.Invoke(ex, "Taskbar overlay: Close"); } catch (Exception) { }
            }
        }

        // A UIA call that hangs must not hang shutdown: the thread is a background thread and checks _disposed.
        if (_thread is null || _thread.Join(JoinTimeout))
        {
            _probe.Dispose();
            _wake.Dispose();
        }
    }
}
