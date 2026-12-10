using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using KhaiUSAGE.App.Services;
using Microsoft.Win32;

namespace KhaiUSAGE.App.Shell;

/// <summary>
/// Reads the Windows 11 taskbar state through public Win32 calls and read-only UI Automation.
/// <see cref="Capture"/> must be called from a non-UI thread (UIA calls can block on Explorer) and never throws.
/// Not thread-safe: callers serialize access. Subscribes to no events.
/// </summary>
public sealed class TaskbarProbe : IDisposable
{
    private const string TrayClass = "Shell_TrayWnd";
    private const string AdvancedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

    /// <summary>TaskbarAl / TaskbarDa are re-read at most this often (and on <see cref="InvalidateSettings"/>).</summary>
    internal static readonly TimeSpan SettingsRefreshInterval = TimeSpan.FromSeconds(5);

    private static readonly PropertyCondition StartCondition = new(AutomationElement.AutomationIdProperty, "StartButton");
    private static readonly PropertyCondition WidgetsCondition = new(AutomationElement.AutomationIdProperty, "WidgetsButton");

    private readonly System.Diagnostics.Stopwatch _sinceSettingsRead = new();
    private volatile bool _settingsInvalidated;
    private nint _trayHwnd;
    private Rect _monitor = Rect.Empty;

    // Last SHAppBarMessage answers and the window rect they were read at (re-asked only when that rect changes).
    private bool _hasAppBar;
    private Rect _appBarWindowRect = Rect.Empty;
    private bool _okPos;
    private uint _edge;
    private Rect _taskbarRect = Rect.Empty;
    private int _appBarState;

    private int? _taskbarAl;
    private int? _taskbarDa;
    private AutomationElement? _tray;
    private AutomationElement? _start;
    private AutomationElement? _widgets;

    /// <summary>
    /// One reading. <paramref name="refind"/> = <see cref="RefindKind.Full"/> searches the taskbar's UIA tree again
    /// (2–26 ms, also costs Explorer CPU) and refreshes every cached value; <see cref="RefindKind.Widgets"/> searches
    /// only the WidgetsButton (the cached StartButton is kept); otherwise only cheap reads happen: the taskbar window
    /// rect (SHAppBarMessage, which wakes Explorer, only when that rect changed), DPI, registry every 5 s, and the
    /// cached UIA elements. When to search is decided by the caller (<see cref="RefindSchedule"/>); the probe only
    /// upgrades to a full search for a new taskbar window (Explorer restart), see <see cref="LastRefind"/>. With
    /// <paramref name="minimalWhileWidgetsPresent"/>, while the Widgets button is still there neither the Start
    /// button nor the full-screen state is read (StartLeftPx = null, FullScreen = false): the placement decision
    /// returns WidgetsOn before it needs them.
    /// </summary>
    public TaskbarSnapshot Capture(RefindKind refind, bool minimalWhileWidgetsPresent = false)
    {
        LastRefind = refind;
#if DEBUG
        System.Diagnostics.Debug.Assert(
            SynchronizationContext.Current is not System.Windows.Threading.DispatcherSynchronizationContext,
            "TaskbarProbe.Capture must not run on the UI thread.");
#endif
        try
        {
            return CaptureCore(refind, minimalWhileWidgetsPresent);
        }
        catch (Exception)
        {
            return NotFound();
        }
    }

    /// <summary>Thread-safe: the next capture re-reads the registry (Windows reported a preference change).</summary>
    public void InvalidateSettings() => _settingsInvalidated = true;

    /// <summary>The search the last <see cref="Capture"/> did (or attempted): the requested one, or Full when upgraded.</summary>
    public RefindKind LastRefind { get; private set; }

    /// <summary>
    /// A new taskbar window (Explorer restart) always searches fully; a WidgetsButton-only search needs the cached
    /// taskbar element to search under. Nothing else triggers a search here: the schedule lives in the caller.
    /// </summary>
    internal static RefindKind EffectiveRefind(RefindKind requested, bool newTaskbarWindow, bool trayCached) =>
        newTaskbarWindow || (requested == RefindKind.Widgets && !trayCached) ? RefindKind.Full : requested;

    /// <summary>Minimal read only when asked to and the Widgets button is known to be present.</summary>
    internal static bool MinimalRead(bool minimalWhileWidgetsPresent, bool? widgetsPresent) =>
        minimalWhileWidgetsPresent && widgetsPresent == true;

    /// <summary>Ask Explorer (SHAppBarMessage) only on refind, first read, or when the taskbar window moved/resized.</summary>
    internal static bool AppBarRefreshNeeded(bool refind, bool hasAppBar, Rect windowRect, Rect windowRectAtLastRead) =>
        refind || !hasAppBar || windowRect != windowRectAtLastRead;

    internal static bool SettingsRefreshNeeded(bool refind, bool invalidated, TimeSpan sinceLastRead) =>
        refind || invalidated || sinceLastRead >= SettingsRefreshInterval;

    private static TimeSpan Since(System.Diagnostics.Stopwatch sw) => sw.IsRunning ? sw.Elapsed : TimeSpan.MaxValue;

    private TaskbarSnapshot CaptureCore(RefindKind requested, bool minimalWhileWidgetsPresent)
    {
        var hwnd = NativeMethods.FindWindow(TrayClass, null);
        if (hwnd == 0)
        {
            _trayHwnd = 0;
            return NotFound();
        }

        var newWindow = hwnd != _trayHwnd; // Explorer (re)created the taskbar
        _trayHwnd = hwnd;
        var kind = EffectiveRefind(requested, newWindow, _tray is not null);
        LastRefind = kind;
        var refind = kind == RefindKind.Full;

        var windowRect = NativeMethods.GetWindowRect(hwnd, out var wr) ? ToRect(wr) : Rect.Empty;
        if (AppBarRefreshNeeded(refind, _hasAppBar, windowRect, _appBarWindowRect))
        {
            var data = new NativeMethods.APPBARDATA { cbSize = (uint)Marshal.SizeOf<NativeMethods.APPBARDATA>(), hWnd = hwnd };
            _okPos = NativeMethods.SHAppBarMessage(NativeMethods.ABM_GETTASKBARPOS, ref data) != 0;
            _edge = data.uEdge;
            _taskbarRect = _okPos ? ToRect(data.rc) : Rect.Empty;
            var stateData = new NativeMethods.APPBARDATA { cbSize = data.cbSize, hWnd = hwnd };
            _appBarState = (int)NativeMethods.SHAppBarMessage(NativeMethods.ABM_GETSTATE, ref stateData);
            _monitor = ReadMonitor(hwnd); // same triggers: display change/resume (refind) or the taskbar moved
            _appBarWindowRect = windowRect;
            _hasAppBar = true;
        }

        var dpi = NativeMethods.GetDpiForWindow(hwnd);
        var scale = dpi == 0 ? 1.0 : dpi / 96.0;

        var invalidated = _settingsInvalidated;
        if (SettingsRefreshNeeded(refind, invalidated, Since(_sinceSettingsRead)))
        {
            _settingsInvalidated = false;
            (_taskbarAl, _taskbarDa) = ReadAdvanced();
            _sinceSettingsRead.Restart();
        }

        var (widgetsPresent, startLeft, minimal) = ReadElements(hwnd, kind, minimalWhileWidgetsPresent);

        var fullScreen = false;
        if (!minimal && NativeMethods.SHQueryUserNotificationState(out var quns) == 0)
            fullScreen = quns is NativeMethods.QUNS_BUSY or NativeMethods.QUNS_RUNNING_D3D_FULL_SCREEN or NativeMethods.QUNS_PRESENTATION_MODE;

        return Compose(_okPos, _taskbarRect, _monitor, scale, _edge, _appBarState, _taskbarAl, _taskbarDa,
            widgetsPresent, startLeft, fullScreen);
    }

    /// <summary>A failed read returns null; the caller's schedule decides when to search again.</summary>
    private (bool? WidgetsPresent, double? StartLeft, bool Minimal) ReadElements(nint hwnd, RefindKind kind, bool minimalWhileWidgetsPresent)
    {
        try
        {
            if (kind == RefindKind.Full) Refind(hwnd);
            else if (kind == RefindKind.Widgets && _tray is not null) _widgets = _tray.FindFirst(TreeScope.Descendants, WidgetsCondition);

            var widgets = ReadWidgets();
            if (MinimalRead(minimalWhileWidgetsPresent, widgets)) return (widgets, null, true);
            return (widgets, ReadLeft(_start), false);
        }
        catch (Exception e) when (e is COMException or ElementNotAvailableException or InvalidOperationException
                                      or ArgumentException or System.ComponentModel.Win32Exception)
        {
            _tray = _start = _widgets = null;
            return (null, null, false);
        }
    }

    /// <summary>Widgets turned off: the cached element dies or loses its rect, so no tree search is needed.</summary>
    private bool? ReadWidgets()
    {
        bool? widgets = _tray is null ? null : _widgets is not null && IsAlive(_widgets);
        if (_widgets is not null && widgets == false) _widgets = null;
        return widgets;
    }

    /// <summary>
    /// The taskbar element comes straight from its HWND: no enumeration of top-level windows (which would send
    /// WM_GETOBJECT to every window, ours included, and can block on a hung one).
    /// </summary>
    private void Refind(nint hwnd)
    {
        _tray = _start = _widgets = null;
        _tray = AutomationElement.FromHandle(hwnd);
        if (_tray is null) return;
        _start = _tray.FindFirst(TreeScope.Descendants, StartCondition);
        _widgets = _tray.FindFirst(TreeScope.Descendants, WidgetsCondition);
    }

    private static Rect ReadMonitor(nint hwnd)
    {
        var monitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        if (monitor == 0) return Rect.Empty;
        var info = new NativeMethods.MONITORINFO { cbSize = (uint)Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        return NativeMethods.GetMonitorInfo(monitor, ref info) ? ToRect(info.rcMonitor) : Rect.Empty;
    }

    private static double? ReadLeft(AutomationElement? e)
    {
        if (e is null) return null;
        try
        {
            var r = e.Current.BoundingRectangle;
            return r.IsEmpty ? null : r.Left;
        }
        catch (Exception ex) when (ex is COMException or ElementNotAvailableException or InvalidOperationException)
        {
            return null;
        }
    }

    private static bool IsAlive(AutomationElement e)
    {
        try { return !e.Current.BoundingRectangle.IsEmpty; }
        catch (Exception ex) when (ex is COMException or ElementNotAvailableException or InvalidOperationException) { return false; }
    }

    /// <summary>TaskbarAl and TaskbarDa with one (read-only) key open per tick.</summary>
    private static (int? TaskbarAl, int? TaskbarDa) ReadAdvanced()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(AdvancedKey, writable: false);
            if (key is null) return (null, null);
            return (key.GetValue("TaskbarAl") is int al ? al : null, key.GetValue("TaskbarDa") is int da ? da : null);
        }
        catch (Exception) { return (null, null); }
    }

    private static Rect ToRect(NativeMethods.RECT r) => new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);

    private static TaskbarSnapshot NotFound() =>
        new(false, Rect.Empty, Rect.Empty, 1.0, false, false, null, null, null, null, false);

    /// <summary>Pure mapping of raw readings to a snapshot.</summary>
    internal static TaskbarSnapshot Compose(
        bool found, Rect taskbarPx, Rect monitorPx, double dpiScale, uint edge, int appBarState,
        int? taskbarAl, int? taskbarDa, bool? widgetsButtonPresent, double? startLeftPx, bool fullScreen) =>
        new(
            found,
            taskbarPx,
            monitorPx,
            dpiScale,
            edge == NativeMethods.ABE_BOTTOM,
            (appBarState & NativeMethods.ABS_AUTOHIDE) != 0,
            taskbarAl is null ? true : taskbarAl != 0,
            widgetsButtonPresent,
            taskbarDa is null ? null : taskbarDa != 0,
            startLeftPx,
            fullScreen);

    public void Dispose()
    {
        _tray = _start = _widgets = null;
        _trayHwnd = 0;
        _hasAppBar = false;
    }
}
