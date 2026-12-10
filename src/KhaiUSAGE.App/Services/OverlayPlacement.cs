using System.Windows;

namespace KhaiUSAGE.App.Services;

public enum OverlayReason
{
    Shown,
    TurnedOff,
    WidgetsOn,
    LeftAligned,
    AutoHide,
    NotEnoughRoom,
    FullScreen,
    NotAtBottom,
    LayoutUnreadable,
    Error,
}

/// <summary>Everything the placement decision needs, in physical pixels. Nullable members mean "could not be read".</summary>
public sealed record TaskbarSnapshot(
    bool Found,
    Rect TaskbarPx,
    Rect MonitorPx,
    double DpiScale,
    bool IsBottom,
    bool AutoHide,
    bool? CenteredFromRegistry,
    bool? WidgetsButtonPresent,
    bool? WidgetsFromRegistry,
    double? StartLeftPx,
    bool FullScreen);

public sealed record OverlayState(OverlayReason Reason, Rect? BoundsPx)
{
    public bool Visible => Reason == OverlayReason.Shown;
}

/// <summary>Pure decision: may the taskbar overlay be shown, and where (physical pixels).</summary>
public static class OverlayPlacement
{
    public const double WidthDip = 172;
    public const double MarginDip = 8;

    public static OverlayState Evaluate(TaskbarSnapshot s, bool enabled, bool disabledByError)
    {
        if (disabledByError) return Hidden(OverlayReason.Error);
        if (!enabled) return Hidden(OverlayReason.TurnedOff);
        if (!s.Found) return Hidden(OverlayReason.LayoutUnreadable);
        if (!s.IsBottom) return Hidden(OverlayReason.NotAtBottom);
        if (s.AutoHide) return Hidden(OverlayReason.AutoHide);
        if (s.CenteredFromRegistry == false) return Hidden(OverlayReason.LeftAligned);

        // UI Automation is authoritative; the registry is only a fallback; unknown counts as "Widgets on".
        if (s.WidgetsButtonPresent ?? s.WidgetsFromRegistry ?? true) return Hidden(OverlayReason.WidgetsOn);

        if (s.StartLeftPx is not { } startLeft) return Hidden(OverlayReason.LayoutUnreadable);

        var scale = s.DpiScale;
        var needed = (WidthDip + 2 * MarginDip) * scale;
        if (startLeft - s.TaskbarPx.Left < needed - 1e-6) return Hidden(OverlayReason.NotEnoughRoom);
        if (s.FullScreen) return Hidden(OverlayReason.FullScreen);

        var bounds = new Rect(
            Math.Round(s.TaskbarPx.Left + MarginDip * scale),
            Math.Round(s.TaskbarPx.Top),
            Math.Round(WidthDip * scale),
            Math.Round(s.TaskbarPx.Height));
        return new OverlayState(OverlayReason.Shown, bounds);
    }

    private static OverlayState Hidden(OverlayReason reason) => new(reason, null);
}
