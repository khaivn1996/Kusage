using KhaiUSAGE.App.Services;

namespace KhaiUSAGE.App.Shell;

/// <summary>What <see cref="TaskbarProbe.Capture"/> searches in the taskbar's UI Automation tree.</summary>
public enum RefindKind
{
    /// <summary>Read the cached elements only.</summary>
    None,

    /// <summary>Search the WidgetsButton again; the cached taskbar and StartButton elements are kept.</summary>
    Widgets,

    /// <summary>Search the taskbar, StartButton and WidgetsButton again (and refresh every cached value).</summary>
    Full,
}

/// <summary>
/// The one place that decides when the probe searches the taskbar's UIA tree (each search costs 2–26 ms here and
/// CPU in Explorer). Pure and time-injected; used by the probe thread only.
/// <list type="bullet">
/// <item>A forced search (start, SetEnabled(true), TaskbarCreated, display/DPI change, resume, a new taskbar window)
/// happens right away.</item>
/// <item>A short backoff — full searches 1, 2, 5 and 10 s apart — follows a forced search, leaving Shown, the first
/// failed read after a good one and a TaskbarDa change (<see cref="Arm"/>): after an Explorer restart, login or
/// resume the taskbar's XAML tree (or the WidgetsButton) may appear a few seconds later than the window.</item>
/// <item>Otherwise a full search every 30 s.</item>
/// <item>While Shown only the WidgetsButton is searched, every 2 s: turning Widgets back on creates a new element
/// and must hide the overlay within 2 s. The StartButton is read from the cache (searched again only when that read
/// fails).</item>
/// <item>The first failed read after a good one that used cached elements asks for a full search right away
/// (<see cref="Record"/> returns true), so a stale element does not hide the overlay for a whole step.</item>
/// </list>
/// </summary>
internal sealed class RefindSchedule
{
    internal static readonly TimeSpan[] Backoff =
        [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10)];

    internal static readonly TimeSpan Steady = TimeSpan.FromSeconds(30);
    internal static readonly TimeSpan WidgetsWhileShown = TimeSpan.FromSeconds(2);

    private bool _forced = true; // the first capture searches
    private int _step = Backoff.Length; // index into Backoff; Backoff.Length = steady
    private TimeSpan _anchor; // last full search (or when the backoff was armed)
    private TimeSpan _lastWidgets; // last search that included the WidgetsButton
    private bool _wasReadable = true;
    private bool _wasShown;

    private TimeSpan FullInterval => _step < Backoff.Length ? Backoff[_step] : Steady;

    /// <summary>The next capture does a full search, then the backoff starts.</summary>
    public void Force() => _forced = true;

    /// <summary>
    /// Starts the backoff from <paramref name="now"/> (first full search 1 s later). Already waiting for the first
    /// step: kept as is, so repeated triggers never postpone a search.
    /// </summary>
    public void Arm(TimeSpan now)
    {
        if (_step == 0) return;
        _step = 0;
        _anchor = now;
    }

    /// <summary>The search to do on this capture.</summary>
    public RefindKind Decide(TimeSpan now, OverlayReason lastReason)
    {
        var shown = TrackReason(now, lastReason);
        if (_forced || now - _anchor >= FullInterval) return RefindKind.Full;
        if (shown && now - _lastWidgets >= WidgetsWhileShown) return RefindKind.Widgets;
        return RefindKind.None;
    }

    /// <summary>Time until the next search is due (zero when overdue); the probe sleeps at most this long.</summary>
    public TimeSpan Until(TimeSpan now, OverlayReason lastReason)
    {
        var shown = TrackReason(now, lastReason);
        if (_forced) return TimeSpan.Zero;
        var until = _anchor + FullInterval - now;
        if (shown)
        {
            var widgets = _lastWidgets + WidgetsWhileShown - now;
            if (widgets < until) until = widgets;
        }

        return until < TimeSpan.Zero ? TimeSpan.Zero : until;
    }

    /// <summary>
    /// Records a capture: the search the probe actually did and whether the elements could be read
    /// (<see cref="ElementsRead"/>). True = search fully again right away (first failure after a good read, made
    /// with cached elements); the caller then records that search too.
    /// </summary>
    public bool Record(TimeSpan now, RefindKind performed, bool readable)
    {
        if (performed == RefindKind.Full)
        {
            if (_forced)
            {
                _forced = false;
                _step = 0;
            }
            else if (_step < Backoff.Length)
            {
                _step++;
            }

            _anchor = now;
            _lastWidgets = now;
        }
        else if (performed == RefindKind.Widgets)
        {
            _lastWidgets = now;
        }

        var firstFailure = _wasReadable && !readable;
        _wasReadable = readable;
        if (!firstFailure) return false;
        if (performed != RefindKind.Full)
        {
            _forced = true;
            return true;
        }

        Arm(now); // the full search itself found nothing usable: retry at 1, 2, 5, 10 s
        return false;
    }

    /// <summary>The taskbar was found and the elements the placement needs could be read.</summary>
    internal static bool ElementsRead(TaskbarSnapshot s) =>
        s.Found && (s.WidgetsButtonPresent == true || s.StartLeftPx is not null);

    /// <summary>Leaving Shown arms the backoff (the layout is changing). Returns whether the state is Shown.</summary>
    private bool TrackReason(TimeSpan now, OverlayReason lastReason)
    {
        var shown = lastReason == OverlayReason.Shown;
        if (_wasShown && !shown) Arm(now);
        _wasShown = shown;
        return shown;
    }
}
