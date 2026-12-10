using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using KhaiUSAGE.App.Services;
using KhaiUSAGE.Collector;

namespace KhaiUSAGE.App.Views;

/// <summary>What the popup shows; pulled from the app on open and every second while open.</summary>
public sealed record PopupData(UsageSnapshot? Snapshot, DateTimeOffset? LastReadErrorUtc, DisplayMode Mode);

/// <summary>
/// Borderless usage popup near the cursor (tray) or just above the taskbar overlay. Created on open and closed (not hidden) when it loses
/// focus or Esc is pressed, so it costs no memory while closed.
/// </summary>
public partial class UsagePopup : Window
{
    private const double ScreenMargin = 8;

    /// <summary>Footer note (spec §5.2): old numbers belong to the previous account until Reset data.</summary>
    public const string AccountSwitchHint = "Switched Claude account? Use Reset data in Settings.";

    private readonly Func<PopupData> _source;
    private readonly Action _openOfficialUsage;
    private readonly Action? _openSettings;
    private readonly DispatcherTimer _timer;
    private readonly System.Drawing.Point _anchorPx;
    private readonly Rect? _overlayAnchorPx;
    private bool _closing;
    private bool _placing;

    /// <param name="openSettings">Null hides the Settings link.</param>
    /// <param name="anchorPx">
    /// Taskbar overlay bounds in physical pixels: the popup then sits with its bottom-left corner at the overlay's
    /// top-left (just above the taskbar). Null keeps the tray behavior (bottom-right corner at the cursor).
    /// </param>
    public UsagePopup(Func<PopupData> source, Action openOfficialUsage, Action? openSettings, Rect? anchorPx = null)
    {
        _source = source;
        _openOfficialUsage = openOfficialUsage;
        _openSettings = openSettings;
        _overlayAnchorPx = anchorPx;
        _anchorPx = anchorPx is { } a
            ? new System.Drawing.Point((int)(a.Left + a.Width / 2), (int)(a.Top + a.Height / 2))
            : System.Windows.Forms.Cursor.Position; // physical pixels (process is per-monitor DPI aware)

        InitializeComponent();
        SettingsLinkHost.Visibility = openSettings is null ? Visibility.Collapsed : Visibility.Visible;

        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Refresh();

        SourceInitialized += (_, _) => PlaceNearAnchor();
        SizeChanged += (_, _) => PlaceNearAnchor();
        DpiChanged += (_, _) => PlaceNearAnchor();
        Loaded += (_, _) => _timer.Start();
        Deactivated += (_, _) => Dismiss();
        Closed += (_, _) => _timer.Stop();

        Refresh();
    }

    public void Refresh()
    {
        if (_closing) return;

        var data = _source();
        var now = DateTimeOffset.UtcNow;
        var tz = TimeZoneInfo.Local;

        FiveHourBlock.View = QuotaPresenter.Present(data.Snapshot?.FiveHour, data.Mode, now, tz);
        SevenDayBlock.View = QuotaPresenter.Present(data.Snapshot?.SevenDay, data.Mode, now, tz);

        LastUpdatedText.Text = data.Snapshot is { } s
            ? "Last updated: " + LocalTime(s.UpdatedAtUtc, tz, "HH:mm:ss")
            : "No data yet";

        if (data.LastReadErrorUtc is { } error)
        {
            ReadErrorText.Text = ReadErrorLine(data.Snapshot is not null, error, tz);
            ReadErrorText.Visibility = Visibility.Visible;
        }
        else
        {
            ReadErrorText.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>Only claims "last good data" when there is a good snapshot to show.</summary>
    public static string ReadErrorLine(bool hasSnapshot, DateTimeOffset errorUtc, TimeZoneInfo tz) =>
        hasSnapshot
            ? "Couldn't read usage.json at " + LocalTime(errorUtc, tz, "HH:mm") + "; showing the last good data."
            : "Couldn't read usage.json at " + LocalTime(errorUtc, tz, "HH:mm");

    private static string LocalTime(DateTimeOffset utc, TimeZoneInfo tz, string format) =>
        TimeZoneInfo.ConvertTime(utc, tz).ToString(format, CultureInfo.InvariantCulture);

    protected override void OnKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Dismiss();
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        _closing = true;
        base.OnClosing(e);
    }

    /// <summary>Closes once; safe to call while already closing (Deactivated also fires then, and Close() would throw).</summary>
    public void Dismiss()
    {
        if (_closing) return;
        _closing = true;
        Close();
    }

    private void OnOfficialUsageClick(object sender, RoutedEventArgs e)
    {
        Dismiss();
        _openOfficialUsage();
    }

    private void OnSettingsClick(object sender, RoutedEventArgs e)
    {
        Dismiss();
        _openSettings?.Invoke();
    }

    /// <summary>
    /// Top-left corner (physical pixels) for a popup of <paramref name="widthPx"/>×<paramref name="heightPx"/> whose
    /// bottom-left corner sits at the anchor's top-left, kept inside <paramref name="workPx"/> (which excludes the
    /// taskbar, so the popup never covers it).
    /// </summary>
    internal static System.Windows.Point AnchoredTopLeft(Rect anchorPx, Rect workPx, double widthPx, double heightPx)
    {
        var left = Math.Clamp(anchorPx.Left, workPx.Left, Math.Max(workPx.Left, workPx.Right - widthPx));
        var top = Math.Clamp(anchorPx.Top - heightPx, workPx.Top, Math.Max(workPx.Top, workPx.Bottom - heightPx));
        return new System.Windows.Point(left, top);
    }

    /// <summary>
    /// With an overlay anchor, see <see cref="AnchoredTopLeft"/>. Otherwise puts the popup's bottom-right corner at the cursor, clamped to the work area of the screen
    /// under the cursor. Screen coordinates are physical pixels; they are converted to this window's
    /// DIPs with its current DPI (re-run on DpiChanged when the window lands on another monitor).
    /// </summary>
    private void PlaceNearAnchor()
    {
        if (_placing || PresentationSource.FromVisual(this)?.CompositionTarget is not { } target) return;

        _placing = true;
        try
        {
            var fromDevice = target.TransformFromDevice;
            var work = System.Windows.Forms.Screen.FromPoint(_anchorPx).WorkingArea;
            var workTopLeft = fromDevice.Transform(new System.Windows.Point(work.Left, work.Top));
            var workBottomRight = fromDevice.Transform(new System.Windows.Point(work.Right, work.Bottom));
            var cursor = fromDevice.Transform(new System.Windows.Point(_anchorPx.X, _anchorPx.Y));

            var width = ActualWidth > 0 ? ActualWidth : Width;
            var height = ActualHeight > 0 ? ActualHeight : DesiredSize.Height;

            if (_overlayAnchorPx is { } overlay)
            {
                // Work in physical pixels, then convert this window's top-left back to DIPs.
                var sizePx = target.TransformToDevice.Transform(new System.Windows.Point(width, height));
                var topLeftPx = AnchoredTopLeft(overlay, new Rect(work.Left, work.Top, work.Width, work.Height), sizePx.X, sizePx.Y);
                var topLeft = fromDevice.Transform(topLeftPx);
                Left = topLeft.X;
                Top = topLeft.Y;
                return;
            }

            var minLeft = workTopLeft.X + ScreenMargin;
            var minTop = workTopLeft.Y + ScreenMargin;
            var maxLeft = Math.Max(minLeft, workBottomRight.X - width - ScreenMargin);
            var maxTop = Math.Max(minTop, workBottomRight.Y - height - ScreenMargin);

            Left = Math.Clamp(cursor.X - width, minLeft, maxLeft);
            Top = Math.Clamp(cursor.Y - height, minTop, maxTop);
        }
        finally
        {
            _placing = false;
        }
    }
}
