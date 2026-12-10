using System.Windows;
using KhaiUSAGE.App.Services;
using KhaiUSAGE.App.Shell;

namespace KhaiUSAGE.Tests;

/// <summary>
/// The single UIA tree-search policy (final-review fix): forced / first failure / leaving Shown / TaskbarDa change
/// arm a short backoff (1, 2, 5, 10 s) before the steady 30 s; while Shown only the WidgetsButton is searched, every 2 s.
/// </summary>
public class RefindScheduleTests
{
    private static TimeSpan S(double seconds) => TimeSpan.FromTicks((long)Math.Round(seconds * TimeSpan.TicksPerSecond));

    /// <summary>Drives the schedule every 0.5 s like the probe loop; returns (time, kind) of every search.</summary>
    private static List<(double T, RefindKind Kind)> Run(RefindSchedule s, double from, double to, OverlayReason reason, bool readable)
    {
        var searches = new List<(double, RefindKind)>();
        for (var t = from; t <= to + 1e-9; t += 0.5)
        {
            var kind = s.Decide(S(t), reason);
            if (kind == RefindKind.None)
            {
                s.Record(S(t), kind, readable);
                continue;
            }

            searches.Add((t, kind));
            s.Record(S(t), kind, readable);
        }

        return searches;
    }

    private static double[] Fulls(IEnumerable<(double T, RefindKind Kind)> searches) =>
        searches.Where(x => x.Kind == RefindKind.Full).Select(x => x.T).ToArray();

    [Fact]
    public void Start_IsForced_FullSearchFirst() =>
        Assert.Equal(RefindKind.Full, new RefindSchedule().Decide(S(0), OverlayReason.LayoutUnreadable));

    [Fact]
    public void Unreadable_AfterForcedSearch_BacksOff_1_2_5_10_Then30()
    {
        // Explorer restart / login / resume: the taskbar XAML tree may not exist yet.
        var s = new RefindSchedule();
        var searches = Run(s, 0, 80, OverlayReason.LayoutUnreadable, readable: false);
        Assert.Equal([0, 1, 3, 8, 18, 48, 78], Fulls(searches));
        Assert.All(searches, x => Assert.Equal(RefindKind.Full, x.Kind));
    }

    [Fact]
    public void Readable_NotShown_AfterForcedSearch_SameBackoff_ThenOnlyEvery30s_NoWidgetsOnlySearch()
    {
        // Start found but the WidgetsButton not created yet is bounded by the same backoff.
        var s = new RefindSchedule();
        var searches = Run(s, 0, 80, OverlayReason.WidgetsOn, readable: true);
        Assert.Equal([0, 1, 3, 8, 18, 48, 78], Fulls(searches));
        Assert.DoesNotContain(searches, x => x.Kind == RefindKind.Widgets);
    }

    [Fact]
    public void Shown_SearchesOnlyWidgets_Every2s_FullOnlyOnBackoffAndEvery30s()
    {
        var s = new RefindSchedule();
        var searches = Run(s, 0, 80, OverlayReason.Shown, readable: true);
        Assert.Equal([0, 1, 3, 8, 18, 48, 78], Fulls(searches));
        Assert.Contains(searches, x => x.Kind == RefindKind.Widgets);

        // Widgets turned back on is noticed within 2 s: never more than 2 s without a search.
        var times = searches.Select(x => x.T).ToArray();
        for (var i = 1; i < times.Length; i++) Assert.True(times[i] - times[i - 1] <= 2, $"gap {times[i - 1]}→{times[i]}");
        // …and not more often than needed: consecutive Widgets-only searches are exactly 2 s apart.
        for (var i = 1; i < searches.Count; i++)
            if (searches[i].Kind == RefindKind.Widgets) Assert.True(searches[i].T - searches[i - 1].T >= 2 - 1e-9);
    }

    [Fact]
    public void LeavingShown_ArmsBackoff()
    {
        var s = new RefindSchedule();
        Run(s, 0, 100, OverlayReason.Shown, readable: true); // fulls 0,1,3,8,18,48,78 → steady
        var after = Run(s, 100.5, 130, OverlayReason.NotEnoughRoom, readable: true);
        Assert.Equal([101.5, 103.5, 108.5, 118.5], Fulls(after));
    }

    [Fact]
    public void FirstFailedCachedRead_AfterGood_AsksForAnImmediateFullSearch_ThenBacksOff()
    {
        var s = new RefindSchedule();
        Run(s, 0, 60, OverlayReason.Shown, readable: true);

        Assert.Equal(RefindKind.None, s.Decide(S(60.5), OverlayReason.Shown));
        Assert.True(s.Record(S(60.5), RefindKind.None, readable: false));    // retry now (cached element went stale)
        Assert.False(s.Record(S(60.5), RefindKind.Full, readable: false));   // the retry also failed: no second retry

        var after = Run(s, 61, 100, OverlayReason.LayoutUnreadable, readable: false);
        Assert.Equal([61.5, 63.5, 68.5, 78.5], Fulls(after));
    }

    [Fact]
    public void FailedWidgetsOnlySearch_AfterGood_AlsoAsksForImmediateFullSearch()
    {
        var s = new RefindSchedule();
        Run(s, 0, 60, OverlayReason.Shown, readable: true);
        Assert.True(s.Record(S(60.5), RefindKind.Widgets, readable: false));
    }

    [Fact]
    public void FailedFullSearch_AfterGood_ArmsBackoff_WithoutImmediateRetry()
    {
        var s = new RefindSchedule();
        Run(s, 0, 47.5, OverlayReason.WidgetsOn, readable: true);
        Assert.Equal(RefindKind.Full, s.Decide(S(48), OverlayReason.WidgetsOn));
        Assert.False(s.Record(S(48), RefindKind.Full, readable: false));
        var after = Run(s, 48.5, 70, OverlayReason.LayoutUnreadable, readable: false);
        Assert.Equal([49, 51, 56, 66], Fulls(after));
    }

    [Fact]
    public void ConsecutiveFailures_DoNotRestartTheBackoff()
    {
        var s = new RefindSchedule();
        Assert.False(s.Record(S(0), RefindKind.Full, readable: false));
        Assert.False(s.Record(S(0.5), RefindKind.None, readable: false)); // still failing: no retry request
    }

    [Fact]
    public void RecoveredThenFailedAgain_RearmsBackoff()
    {
        var s = new RefindSchedule();
        Run(s, 0, 20, OverlayReason.LayoutUnreadable, readable: false);
        Run(s, 20.5, 60, OverlayReason.Shown, readable: true);
        Assert.True(s.Record(S(60.5), RefindKind.None, readable: false));
    }

    [Fact]
    public void Force_InSteadyState_FullNow_ThenBackoff()
    {
        var s = new RefindSchedule();
        Run(s, 0, 60, OverlayReason.WidgetsOn, readable: true);
        s.Force();
        var after = Run(s, 60.5, 90, OverlayReason.WidgetsOn, readable: true);
        Assert.Equal([60.5, 61.5, 63.5, 68.5, 78.5], Fulls(after));
    }

    [Fact]
    public void Arm_TaskbarDaChanged_BackoffFromNow()
    {
        var s = new RefindSchedule();
        Run(s, 0, 60, OverlayReason.WidgetsOn, readable: true);
        s.Arm(S(60));
        var after = Run(s, 60.5, 80, OverlayReason.WidgetsOn, readable: true);
        Assert.Equal([61, 63, 68, 78], Fulls(after));
    }

    // ---- Wait until the next search (the probe loop sleeps min(state interval, this)) ----

    [Fact]
    public void Until_DuringBackoff_IsTheRemainingStep()
    {
        var s = new RefindSchedule();
        s.Decide(S(0), OverlayReason.LayoutUnreadable);
        s.Record(S(0), RefindKind.Full, readable: false);
        Assert.Equal(S(0.8), s.Until(S(0.2), OverlayReason.LayoutUnreadable));
    }

    [Fact]
    public void Until_Shown_AtMost2s()
    {
        var s = new RefindSchedule();
        Run(s, 0, 60, OverlayReason.Shown, readable: true);
        Assert.True(s.Until(S(60), OverlayReason.Shown) <= S(2));
    }

    [Fact]
    public void Until_Steady_NotShown_UpTo30s()
    {
        var s = new RefindSchedule();
        Run(s, 0, 48, OverlayReason.WidgetsOn, readable: true); // last full at 48
        Assert.Equal(S(29), s.Until(S(49), OverlayReason.WidgetsOn));
    }

    [Fact]
    public void Until_JustLeftShown_ArmsAndWaits1s()
    {
        var s = new RefindSchedule();
        Run(s, 0, 60, OverlayReason.Shown, readable: true);
        Assert.Equal(S(1), s.Until(S(60.2), OverlayReason.FullScreen));
        Assert.Equal(RefindKind.Full, s.Decide(S(61.2), OverlayReason.FullScreen));
    }

    [Fact]
    public void Until_Overdue_IsZero()
    {
        var s = new RefindSchedule();
        Assert.Equal(TimeSpan.Zero, s.Until(S(5), OverlayReason.LayoutUnreadable)); // forced at start
    }

    // ---- What counts as a successful element read ----

    private static TaskbarSnapshot Snap(bool found = true, bool? widgets = false, double? start = 672) =>
        new(found, new Rect(0, 1032, 1920, 48), new Rect(0, 0, 1920, 1080), 1.0, true, false, true, widgets, false, start, false);

    [Fact]
    public void ElementsRead_StartReadable_True() => Assert.True(RefindSchedule.ElementsRead(Snap()));

    [Fact]
    public void ElementsRead_WidgetsPresent_WithoutStart_True() =>
        Assert.True(RefindSchedule.ElementsRead(Snap(widgets: true, start: null))); // minimal read while WidgetsOn

    [Fact]
    public void ElementsRead_NoStart_NoWidgets_False() => Assert.False(RefindSchedule.ElementsRead(Snap(start: null)));

    [Fact]
    public void ElementsRead_UiaUnavailable_False() => Assert.False(RefindSchedule.ElementsRead(Snap(widgets: null, start: null)));

    [Fact]
    public void ElementsRead_TaskbarNotFound_False() => Assert.False(RefindSchedule.ElementsRead(Snap(found: false)));
}
