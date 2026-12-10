using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using KhaiUSAGE.App.Services;
using KhaiUSAGE.App.Shell;

namespace KhaiUSAGE.App.Views;

/// <summary>
/// The two quota bars drawn over the left corner of the taskbar. Borderless, transparent, topmost, never activated
/// (WS_EX_NOACTIVATE) and absent from Alt+Tab (WS_EX_TOOLWINDOW). Positioned in physical pixels with SetWindowPos.
/// Created hidden and kept alive while the app runs so it always receives the "TaskbarCreated" broadcast.
/// Raises events only; <see cref="OverlayController"/> decides what to do. UI thread only.
/// </summary>
public partial class TaskbarOverlayWindow : Window
{
    private const double BarWidth = 96;
    private const double DimmedOpacity = 0.55;

    /// <summary>Broadcast to all top-level windows when Explorer (re)creates the taskbar.</summary>
    private static readonly uint TaskbarCreatedMessage = NativeMethods.RegisterWindowMessage("TaskbarCreated");

    private static readonly System.Windows.Media.Brush HitBrush = Frozen(System.Windows.Media.Color.FromArgb(0x01, 0, 0, 0));
    private static readonly System.Windows.Media.Brush DarkText = Frozen(Colors.White);
    private static readonly System.Windows.Media.Brush LightText = Frozen(Colors.Black);
    private static readonly System.Windows.Media.Brush DarkHover = Frozen(System.Windows.Media.Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));
    private static readonly System.Windows.Media.Brush LightHover = Frozen(System.Windows.Media.Color.FromArgb(0x1A, 0, 0, 0));
    private static readonly System.Windows.Media.Brush DarkTrack = Frozen(System.Windows.Media.Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
    private static readonly System.Windows.Media.Brush LightTrack = Frozen(System.Windows.Media.Color.FromArgb(0x33, 0, 0, 0));

    private readonly System.Windows.Controls.ContextMenu _menu;
    private readonly ClickTracker _click = new();
    private HwndSource? _source;
    private bool _light = true;

    public TaskbarOverlayWindow()
    {
        InitializeComponent();

        _menu = new System.Windows.Controls.ContextMenu { StaysOpen = false, Placement = PlacementMode.MousePoint, PlacementTarget = HitArea };
        _menu.Items.Add(CreateItem("Open", () => OpenRequested?.Invoke(), bold: true));
        _menu.Items.Add(CreateItem("Settings…", () => SettingsRequested?.Invoke()));
        _menu.Items.Add(CreateItem("Open official usage", () => OfficialUsageRequested?.Invoke()));
        _menu.Items.Add(new Separator());
        _menu.Items.Add(CreateItem("Exit", () => ExitRequested?.Invoke()));
        _menu.Opened += OnMenuOpened;
        HitArea.ContextMenu = _menu;

        HitArea.MouseEnter += (_, _) => HitArea.Background = _light ? LightHover : DarkHover;
        HitArea.MouseLeave += (_, _) =>
        {
            HitArea.Background = HitBrush;
            _click.Cancel(); // a press that left the overlay no longer counts
        };
        // A click is a press AND a release on the overlay within the double-click time: capture between the two so
        // a release elsewhere (or a press that started elsewhere) never toggles the popup.
        HitArea.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            _click.Down(Environment.TickCount64);
            HitArea.CaptureMouse();
        };
        HitArea.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            var p = e.GetPosition(HitArea);
            var inside = p.X >= 0 && p.Y >= 0 && p.X < HitArea.ActualWidth && p.Y < HitArea.ActualHeight;
            var click = _click.Up(inside, Environment.TickCount64);
            if (HitArea.IsMouseCaptured) HitArea.ReleaseMouseCapture();
            if (click) Clicked?.Invoke();
        };
        HitArea.LostMouseCapture += (_, _) => _click.Cancel();

        SourceInitialized += OnSourceInitialized;
        Closed += OnClosed;
        SetTaskbarTheme(light: true);
    }

    /// <summary>Left click on the overlay.</summary>
    public event Action? Clicked;
    public event Action? OpenRequested;
    public event Action? SettingsRequested;
    public event Action? OfficialUsageRequested;
    public event Action? ExitRequested;

    /// <summary>Explorer restarted (TaskbarCreated broadcast).</summary>
    public event Action? TaskbarCreated;

    /// <summary>WM_DISPLAYCHANGE or WM_DPICHANGED reached this window.</summary>
    public event Action? DisplayChanged;

    public nint Handle => new WindowInteropHelper(this).Handle;

    /// <summary>Creates the native window without showing it (SourceInitialized runs here).</summary>
    public nint EnsureHandle() => new WindowInteropHelper(this).EnsureHandle();

    public void SetRows(IReadOnlyList<OverlayRow> rows)
    {
        if (rows.Count > 0) ApplyRow(rows[0], Row0, Label0, Fill0, Value0);
        if (rows.Count > 1) ApplyRow(rows[1], Row1, Label1, Fill1, Value1);
    }

    public void SetToolTipText(string text) => HitArea.ToolTip = text;

    /// <summary>Taskbar theme (SystemUsesLightTheme): light → black text, dark → white text.</summary>
    public void SetTaskbarTheme(bool light)
    {
        _light = light;
        Foreground = light ? LightText : DarkText;
        var track = light ? LightTrack : DarkTrack;
        Track0.Background = track;
        Track1.Background = track;
        HitArea.Background = HitArea.IsMouseOver ? (light ? LightHover : DarkHover) : HitBrush;
    }

    /// <summary>Moves/resizes to <paramref name="boundsPx"/> (physical pixels), shows without activating, topmost.</summary>
    public void ShowAt(Rect boundsPx)
    {
        var hwnd = EnsureHandle();
        var (x, y, w, h) = ((int)boundsPx.X, (int)boundsPx.Y, (int)boundsPx.Width, (int)boundsPx.Height);
        NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_TOPMOST, x, y, w, h, NativeMethods.SWP_NOACTIVATE);
        if (!IsVisible) Show(); // ShowActivated=False → SW_SHOWNA
        // Again after Show: a DPI change or WPF's own sizing during Show must not win over the computed bounds.
        NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_TOPMOST, x, y, w, h,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
    }

    /// <summary>Re-asserts the topmost position (the taskbar can come above us when it is clicked).</summary>
    public void BringToTop()
    {
        if (!IsVisible) return;
        NativeMethods.SetWindowPos(Handle, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
    }

    public void HideOverlay()
    {
        _menu.IsOpen = false;
        if (IsVisible) Hide();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = Handle;
        var ex = (long)NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE);
        // Topmost comes from Topmost=True and SetWindowPos(HWND_TOPMOST); WS_EX_TOPMOST cannot be set this way.
        ex |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, (nint)ex);

        _source = HwndSource.FromHwnd(hwnd);
        _source?.AddHook(WndProc);
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (TaskbarCreatedMessage != 0 && (uint)msg == TaskbarCreatedMessage)
            TaskbarCreated?.Invoke();
        else if (msg is NativeMethods.WM_DISPLAYCHANGE or NativeMethods.WM_DPICHANGED)
            DisplayChanged?.Invoke();
        return 0;
    }

    /// <summary>
    /// This process is not in the foreground (the overlay never activates), so the menu would not close on an outside
    /// click. Bringing the menu's own popup window to the foreground fixes that, like a notification-area menu.
    /// </summary>
    private void OnMenuOpened(object sender, RoutedEventArgs e)
    {
        if (PresentationSource.FromVisual(_menu) is HwndSource popup && popup.Handle != 0)
            NativeMethods.SetForegroundWindow(popup.Handle);
        _menu.Focus();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _menu.IsOpen = false;
        _menu.Opened -= OnMenuOpened;
        _source?.RemoveHook(WndProc);
        _source = null;
    }

    private void ApplyRow(OverlayRow row, FrameworkElement panel, TextBlock label, Border fill, TextBlock value)
    {
        label.Text = row.Label;
        fill.Width = BarWidth * Math.Clamp(double.IsFinite(row.BarFraction) ? row.BarFraction : 0, 0, 1);
        fill.Background = BrushFromHex(row.BarColorHex);
        value.Text = row.ValueText;
        panel.Opacity = row.Dimmed ? DimmedOpacity : 1;
    }

    private static System.Windows.Media.Brush BrushFromHex(string hex)
    {
        try
        {
            return Frozen((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex));
        }
        catch (Exception e) when (e is FormatException or NotSupportedException or NullReferenceException)
        {
            return Frozen(Colors.Gray);
        }
    }

    private static System.Windows.Controls.MenuItem CreateItem(string header, Action onClick, bool bold = false)
    {
        // Header as a TextBlock so "_" is never read as an access key.
        var item = new System.Windows.Controls.MenuItem { Header = new TextBlock { Text = header } };
        if (bold) item.FontWeight = FontWeights.Bold;
        item.Click += (_, _) => onClick();
        return item;
    }

    private static SolidColorBrush Frozen(System.Windows.Media.Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

/// <summary>
/// Pairs a left-button press with its release: one click only when both happened on the overlay, at most
/// <see cref="MaxPressMs"/> apart. The time limit covers a press whose release never arrived (capture lost without
/// a message while the app is in the background): it cannot turn a later lone release into a click.
/// </summary>
internal sealed class ClickTracker
{
    private bool _pressed;
    private long _downMs;

    /// <param name="maxPressMs">Longest press that still counts; default: the Windows double-click time.</param>
    public ClickTracker(int? maxPressMs = null) =>
        MaxPressMs = maxPressMs ?? System.Windows.Forms.SystemInformation.DoubleClickTime;

    public int MaxPressMs { get; }

    /// <param name="nowMs">Monotonic milliseconds (<see cref="Environment.TickCount64"/>).</param>
    public void Down(long nowMs)
    {
        _pressed = true;
        _downMs = nowMs;
    }

    /// <summary>True when this release completes a recent press that started on the overlay and ends inside it.</summary>
    public bool Up(bool inside, long nowMs)
    {
        var click = _pressed && inside && nowMs - _downMs <= MaxPressMs;
        _pressed = false;
        return click;
    }

    /// <summary>Mouse capture lost or the pointer left the overlay: the pending press no longer counts.</summary>
    public void Cancel() => _pressed = false;
}
