using System.Windows;
using System.Windows.Threading;
using KhaiUSAGE.App.Services;
using KhaiUSAGE.App.Shell;
using KhaiUSAGE.App.Views;

namespace KhaiUSAGE.Tests;

/// <summary>Logic seams of the taskbar overlay controller, popup anchoring and taskbar theme (no real taskbar needed).</summary>
public class OverlayControllerTests
{
    private static readonly Rect A = new(8, 1032, 172, 48);
    private static readonly Rect B = new(10, 1032, 215, 48);

    private static OverlayState Shown(Rect r) => new(OverlayReason.Shown, r);
    private static OverlayState Hidden(OverlayReason reason) => new(reason, null);

    [Fact]
    public void ShouldApply_SameShownState_False() => Assert.False(OverlayController.ShouldApply(Shown(A), Shown(A)));

    [Fact]
    public void ShouldApply_SameHiddenReason_False() =>
        Assert.False(OverlayController.ShouldApply(Hidden(OverlayReason.WidgetsOn), Hidden(OverlayReason.WidgetsOn)));

    [Fact]
    public void ShouldApply_BoundsMoved_True() => Assert.True(OverlayController.ShouldApply(Shown(A), Shown(B)));

    [Fact]
    public void ShouldApply_ShownToHidden_True() =>
        Assert.True(OverlayController.ShouldApply(Shown(A), Hidden(OverlayReason.NotEnoughRoom)));

    [Fact]
    public void ShouldApply_HiddenToShown_True() =>
        Assert.True(OverlayController.ShouldApply(Hidden(OverlayReason.FullScreen), Shown(A)));

    [Fact]
    public void ShouldApply_HiddenReasonChanged_True() =>
        Assert.True(OverlayController.ShouldApply(Hidden(OverlayReason.WidgetsOn), Hidden(OverlayReason.LeftAligned)));

    [Fact]
    public void ShouldApply_ToError_True() =>
        Assert.True(OverlayController.ShouldApply(Shown(A), Hidden(OverlayReason.Error)));

    [Fact]
    public void ShouldApply_EqualByValue_NotByReference_False() =>
        Assert.False(OverlayController.ShouldApply(Shown(new Rect(8, 1032, 172, 48)), Shown(new Rect(8, 1032, 172, 48))));

    // ---- Cadence (fix round 1): state-based probe interval, time-based refind ----

    [Theory]
    [InlineData(OverlayReason.Shown, 1)]
    [InlineData(OverlayReason.NotEnoughRoom, 1)]
    [InlineData(OverlayReason.FullScreen, 1)]
    [InlineData(OverlayReason.WidgetsOn, 1)]
    [InlineData(OverlayReason.LeftAligned, 5)]
    [InlineData(OverlayReason.AutoHide, 5)]
    [InlineData(OverlayReason.NotAtBottom, 5)]
    [InlineData(OverlayReason.LayoutUnreadable, 5)]
    public void ProbeInterval_ByState(OverlayReason reason, int seconds) =>
        Assert.Equal(TimeSpan.FromSeconds(seconds), OverlayController.ProbeInterval(reason));

    [Theory]
    [InlineData(OverlayReason.TurnedOff)]
    [InlineData(OverlayReason.Error)]
    public void ProbeInterval_TurnedOffOrError_NoProbing(OverlayReason reason) =>
        Assert.Null(OverlayController.ProbeInterval(reason));

    // ---- Final-review fixes: refind kinds, TaskbarDa trigger, probe wait, topmost re-assert ----

    [Theory]
    [InlineData(RefindKind.None, false, true, RefindKind.None)]
    [InlineData(RefindKind.Widgets, false, true, RefindKind.Widgets)]   // while shown: WidgetsButton only, Start kept
    [InlineData(RefindKind.Full, false, true, RefindKind.Full)]
    [InlineData(RefindKind.None, true, true, RefindKind.Full)]          // new taskbar window (Explorer restart)
    [InlineData(RefindKind.Widgets, true, true, RefindKind.Full)]
    [InlineData(RefindKind.Widgets, false, false, RefindKind.Full)]     // no cached taskbar element to search under
    [InlineData(RefindKind.None, false, false, RefindKind.None)]        // nothing cached and nothing due: wait for the schedule
    public void Probe_EffectiveRefind(RefindKind requested, bool newWindow, bool trayCached, RefindKind expected) =>
        Assert.Equal(expected, TaskbarProbe.EffectiveRefind(requested, newWindow, trayCached));

    [Theory]
    [InlineData(null, 0, false)]  // first snapshot
    [InlineData(0, 0, false)]
    [InlineData(1, 1, false)]
    [InlineData(0, 1, true)]      // Widgets turned on in Settings: search the WidgetsButton now
    [InlineData(1, 0, true)]
    [InlineData(-1, 1, false)]    // registry unreadable before (null): not a change
    [InlineData(1, -1, false)]
    public void WidgetsSettingChanged_ByTaskbarDa(int? before, int after, bool expected)
    {
        static bool? Da(int v) => v < 0 ? null : v != 0;
        var previous = before is { } b ? Snap(new Rect(0, 1032, 1920, 48), 1.0) with { WidgetsFromRegistry = Da(b) } : null;
        var current = Snap(new Rect(0, 1032, 1920, 48), 1.0) with { WidgetsFromRegistry = Da(after) };
        Assert.Equal(expected, OverlayController.WidgetsSettingChanged(previous, current));
    }

    [Theory]
    [InlineData(1000, 5000, 1000)]   // state cadence first
    [InlineData(5000, 800, 800)]     // a backoff search is due sooner
    [InlineData(1000, 0, 50)]        // overdue: never a busy loop
    public void ProbeWait_MinOfCadenceAndNextSearch(int intervalMs, int untilMs, int expectedMs) =>
        Assert.Equal(TimeSpan.FromMilliseconds(expectedMs),
            OverlayController.ProbeWait(TimeSpan.FromMilliseconds(intervalMs), TimeSpan.FromMilliseconds(untilMs)));

    [Theory]
    [InlineData(true, 100, 100, true)]    // the taskbar was clicked: it may now be above the overlay
    [InlineData(true, 200, 100, false)]   // any other window (e.g. the Snipping Tool overlay) keeps its z-order
    [InlineData(false, 100, 100, false)]  // hidden overlay: nothing to do
    [InlineData(true, 0, 0, false)]       // no taskbar window, no foreground
    public void ShouldReassertTopmost_OnlyWhenTheTaskbarBecomesForeground(bool visible, int foreground, int tray, bool expected) =>
        Assert.Equal(expected, OverlayController.ShouldReassertTopmost(visible, foreground, tray));

    [Fact]
    public void ShouldPost_FirstSnapshot_True() =>
        Assert.True(OverlayController.ShouldPost(null, Snap(new Rect(0, 1032, 1920, 48), 1.0), forceApply: false));

    [Fact]
    public void ShouldPost_SameSnapshotByValue_False() =>
        Assert.False(OverlayController.ShouldPost(Snap(new Rect(0, 1032, 1920, 48), 1.0), Snap(new Rect(0, 1032, 1920, 48), 1.0), forceApply: false));

    [Fact]
    public void ShouldPost_SameSnapshot_ButForceApplyPending_True() =>
        Assert.True(OverlayController.ShouldPost(Snap(new Rect(0, 1032, 1920, 48), 1.0), Snap(new Rect(0, 1032, 1920, 48), 1.0), forceApply: true));

    [Fact]
    public void ShouldPost_Changed_True() =>
        Assert.True(OverlayController.ShouldPost(Snap(new Rect(0, 1032, 1920, 48), 1.0), Snap(new Rect(0, 1032, 1920, 48), 1.0) with { StartLeftPx = 700 }, forceApply: false));

    [Theory]
    [InlineData(OverlayReason.WidgetsOn, true)]          // Start / full-screen are irrelevant while Widgets is on
    [InlineData(OverlayReason.Shown, false)]
    [InlineData(OverlayReason.NotEnoughRoom, false)]
    [InlineData(OverlayReason.FullScreen, false)]
    [InlineData(OverlayReason.LayoutUnreadable, false)]
    public void MinimalProbe_ByLastState(OverlayReason last, bool expected) =>
        Assert.Equal(expected, OverlayController.MinimalProbe(last));

    [Theory]
    [InlineData(false, true, false)]  // not asked: full read
    [InlineData(true, true, true)]    // Widgets still there: skip Start and the full-screen query
    [InlineData(true, false, false)]  // Widgets gone: Start is needed now
    [InlineData(true, null, false)]   // unknown: full read
    public void Probe_MinimalRead(bool minimalWhileWidgets, bool? widgetsPresent, bool expected) =>
        Assert.Equal(expected, TaskbarProbe.MinimalRead(minimalWhileWidgets, widgetsPresent));

    private static readonly Rect Win = new(0, 1032, 1920, 48);

    [Theory]
    [InlineData(true, true, false)]   // refind (start, TaskbarCreated, display change…)
    [InlineData(false, false, false)] // never read yet
    [InlineData(false, true, true)]   // window moved/resized → edge/auto-hide may have changed
    [InlineData(false, true, false, true)] // unchanged: no message to Explorer
    public void Probe_AppBarRefreshNeeded(bool refind, bool hasAppBar, bool moved, bool expectNo = false)
    {
        var now = moved ? new Rect(0, 1020, 1920, 60) : Win;
        Assert.Equal(!expectNo, TaskbarProbe.AppBarRefreshNeeded(refind, hasAppBar, now, Win));
    }

    [Theory]
    [InlineData(false, false, 4999, false)]
    [InlineData(false, false, 5000, true)]  // registry re-read every 5 s
    [InlineData(false, true, 0, true)]      // UserPreferenceChanged
    [InlineData(true, false, 0, true)]      // refind
    public void Probe_SettingsRefreshNeeded(bool refind, bool invalidated, int sinceMs, bool expected) =>
        Assert.Equal(expected, TaskbarProbe.SettingsRefreshNeeded(refind, invalidated, TimeSpan.FromMilliseconds(sinceMs)));

    [Fact]
    public void SkippedStart_StillEvaluatesWidgetsOn()
    {
        var s = Snap(new Rect(0, 1032, 1920, 48), 1.0) with { WidgetsButtonPresent = true, StartLeftPx = null };
        Assert.Equal(OverlayReason.WidgetsOn, OverlayPlacement.Evaluate(s, enabled: true, disabledByError: false).Reason);
    }

    // ---- Click pairing: toggle only when pressed AND released on the overlay ----

    [Fact]
    public void ClickTracker_DownThenUpInside_Clicks()
    {
        var t = new ClickTracker(maxPressMs: 500);
        t.Down(1000);
        Assert.True(t.Up(inside: true, 1200));
    }

    [Fact]
    public void ClickTracker_UpWithoutDown_NoClick() => Assert.False(new ClickTracker(500).Up(inside: true, 1000));

    [Fact]
    public void ClickTracker_ReleasedOutside_NoClick()
    {
        var t = new ClickTracker(500);
        t.Down(1000);
        Assert.False(t.Up(inside: false, 1100));
    }

    [Fact]
    public void ClickTracker_CaptureLostOrMouseLeft_NoClick_AndResets()
    {
        var t = new ClickTracker(500);
        t.Down(1000);
        t.Cancel();
        Assert.False(t.Up(inside: true, 1100));
        t.Down(2000);
        Assert.True(t.Up(inside: true, 2100));
        Assert.False(t.Up(inside: true, 2150)); // one click per press
    }

    [Fact]
    public void ClickTracker_ReleaseWithinDoubleClickTime_Clicks()
    {
        var t = new ClickTracker(500);
        t.Down(1000);
        Assert.True(t.Up(inside: true, 1500));
    }

    [Fact]
    public void ClickTracker_StalePress_LaterThanDoubleClickTime_NoClick()
    {
        // A press whose release never arrived (capture lost without messages while in the background) must not
        // turn a later lone release into a click.
        var t = new ClickTracker(500);
        t.Down(1000);
        Assert.False(t.Up(inside: true, 1501));
        Assert.False(t.Up(inside: true, 1600));
    }

    [Fact]
    public void ClickTracker_Default_UsesWindowsDoubleClickTime() =>
        Assert.Equal(System.Windows.Forms.SystemInformation.DoubleClickTime, new ClickTracker().MaxPressMs);

    // ---- Settings when the controller could not start ----

    [Fact]
    public void FailedOverlayStatus_ReportsError_AndAcceptsSubscribers()
    {
        IOverlayStatus status = FailedOverlayStatus.Instance;
        Assert.Equal(OverlayReason.Error, status.State.Reason);
        Assert.False(status.State.Visible);
        Action<OverlayState> handler = _ => { };
        status.StateChanged += handler;
        status.StateChanged -= handler;
        Assert.Equal(SettingsPresenter.OverlayReasonText(OverlayReason.Error), SettingsPresenter.OverlayReasonText(status.State.Reason));
    }

    private static TaskbarSnapshot Snap(Rect taskbar, double scale) =>
        new(true, taskbar, new Rect(0, 0, 1920, 1080), scale, true, false, true, false, null, 672, false);

    [Fact]
    public void LayoutChanged_NoPrevious_False() =>
        Assert.False(OverlayController.LayoutChanged(null, Snap(new Rect(0, 1032, 1920, 48), 1.0)));

    [Fact]
    public void LayoutChanged_Same_False() =>
        Assert.False(OverlayController.LayoutChanged(Snap(new Rect(0, 1032, 1920, 48), 1.0), Snap(new Rect(0, 1032, 1920, 48), 1.0)));

    [Fact]
    public void LayoutChanged_TaskbarRect_True() =>
        Assert.True(OverlayController.LayoutChanged(Snap(new Rect(0, 1032, 1920, 48), 1.0), Snap(new Rect(0, 1020, 1920, 60), 1.0)));

    [Fact]
    public void LayoutChanged_Dpi_True() =>
        Assert.True(OverlayController.LayoutChanged(Snap(new Rect(0, 1032, 1920, 48), 1.0), Snap(new Rect(0, 1032, 1920, 48), 1.25)));

    [Fact]
    public void DebugStateText_Shown_HasReasonAndBounds()
    {
        var text = OverlayController.DebugStateText(Shown(A));
        Assert.Contains("reason=Shown", text);
        Assert.Contains("visible=True", text);
        Assert.Contains("bounds=8,1032,172,48", text);
        Assert.Contains("text=Shown", text);
    }

    [Fact]
    public void DebugStateText_Hidden_HasReasonTextAndNoBounds()
    {
        var text = OverlayController.DebugStateText(Hidden(OverlayReason.WidgetsOn));
        Assert.Contains("reason=WidgetsOn", text);
        Assert.Contains("visible=False", text);
        Assert.Contains("bounds=none", text);
        Assert.Contains("text=" + SettingsPresenter.OverlayReasonText(OverlayReason.WidgetsOn), text);
    }

    // ---- Popup anchored above the overlay (physical pixels) ----

    private static readonly Rect Work = new(0, 0, 1920, 1032);

    [Fact]
    public void AnchoredTopLeft_BottomLeftAtAnchorTopLeft()
    {
        var p = UsagePopup.AnchoredTopLeft(A, Work, 340, 300);
        Assert.Equal(new System.Windows.Point(8, 1032 - 300), p);
    }

    [Fact]
    public void AnchoredTopLeft_ClampedToWorkAreaRight()
    {
        var p = UsagePopup.AnchoredTopLeft(new Rect(1800, 1032, 172, 48), Work, 340, 300);
        Assert.Equal(1920 - 340, p.X);
    }

    [Fact]
    public void AnchoredTopLeft_ClampedToWorkAreaLeft()
    {
        var p = UsagePopup.AnchoredTopLeft(new Rect(-50, 1032, 172, 48), Work, 340, 300);
        Assert.Equal(0, p.X);
    }

    [Fact]
    public void AnchoredTopLeft_TallerThanRoom_ClampedToWorkTop()
    {
        var p = UsagePopup.AnchoredTopLeft(new Rect(8, 200, 172, 48), Work, 340, 300);
        Assert.Equal(0, p.Y);
    }

    [Fact]
    public void AnchoredTopLeft_AnchorBelowWorkArea_BottomAtWorkBottom()
    {
        // Overlay sits on the taskbar, which is outside the work area: the popup ends at the work area's bottom.
        var p = UsagePopup.AnchoredTopLeft(new Rect(8, 1040, 172, 40), Work, 340, 300);
        Assert.Equal(1032 - 300, p.Y);
    }

    [Fact]
    public void AnchoredTopLeft_OffsetWorkArea()
    {
        // Secondary monitor to the left (negative coordinates).
        var work = new Rect(-1920, 0, 1920, 1032);
        var p = UsagePopup.AnchoredTopLeft(new Rect(-1912, 1032, 172, 48), work, 340, 300);
        Assert.Equal(new System.Windows.Point(-1912, 732), p);
    }

    // ---- Taskbar theme (SystemUsesLightTheme) ----

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void TaskbarLightValue_Dword(int value, bool expected) => Assert.Equal(expected, ThemeManager.IsLightValue(value));

    [Fact]
    public void TaskbarLightValue_MissingOrWrongType_IsLight()
    {
        Assert.True(ThemeManager.IsLightValue(null));
        Assert.True(ThemeManager.IsLightValue("0"));
    }

    // ---- Live, read-only: start and dispose the real controller on an STA thread ----

    [Fact]
    public void Controller_StartThenDispose_ReachesAStateWithoutError()
    {
        var errors = new List<string>();
        var (state, threadStopped, raised) = WpfSta.Run(() =>
        {
            var controller = new OverlayController(
                new TaskbarProbe(), () => true,
                _ => { }, () => { }, () => { }, () => { }, () => { },
                logError: (e, context) => errors.Add(context + ": " + e));
            var changes = 0;
            controller.StateChanged += _ => changes++;
            controller.Start();
            controller.Update(OverlayPresenter.Rows(NotAvailable(), NotAvailable()), "KhaiUSAGE — 5h N/A · 7d N/A");

            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (changes == 0 && DateTime.UtcNow < deadline) WpfSta.Pump(TimeSpan.FromMilliseconds(50));

            var s = controller.State;
            controller.Dispose();
            controller.Dispose(); // idempotent
            return (s, controller.IsProbeThreadStopped, changes);
        });

        Assert.Empty(errors);
        Assert.True(raised > 0, "StateChanged was never raised");
        Assert.NotEqual(OverlayReason.Error, state.Reason);
        Assert.NotEqual(OverlayReason.TurnedOff, state.Reason);
        Assert.True(threadStopped);
    }

    [Fact]
    public void Controller_Disabled_ReportsTurnedOff_AndSetEnabledStartsProbing()
    {
        var errors = new List<string>();
        var enabled = false;
        var (first, second) = WpfSta.Run(() =>
        {
            var controller = new OverlayController(
                new TaskbarProbe(), () => enabled,
                _ => { }, () => { }, () => { }, () => { }, () => { },
                logError: (e, context) => errors.Add(context + ": " + e));
            controller.Start();
            WpfSta.Pump(TimeSpan.FromMilliseconds(200));
            var a = controller.State;

            enabled = true;
            controller.SetEnabled(true);
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (controller.State.Reason == OverlayReason.TurnedOff && DateTime.UtcNow < deadline)
                WpfSta.Pump(TimeSpan.FromMilliseconds(50));
            var b = controller.State;
            controller.Dispose();
            return (a, b);
        });

        Assert.Empty(errors);
        Assert.Equal(OverlayReason.TurnedOff, first.Reason);
        Assert.NotEqual(OverlayReason.TurnedOff, second.Reason);
        Assert.NotEqual(OverlayReason.Error, second.Reason);
    }

    [Fact]
    public void OverlayWindow_ShowAt_PlacesAtPhysicalBounds_NoActivateToolWindow_ThenHides()
    {
        var (rect, exStyle, shown, hiddenAfter) = WpfSta.Run(() =>
        {
            var window = new TaskbarOverlayWindow();
            window.ShowAt(new Rect(100, 120, 172, 48));
            WpfSta.Pump(TimeSpan.FromMilliseconds(100));
            NativeMethods.GetWindowRect(window.Handle, out var r);
            var ex = (long)NativeMethods.GetWindowLongPtr(window.Handle, NativeMethods.GWL_EXSTYLE);
            var visible = window.IsVisible;
            window.HideOverlay();
            var hidden = !window.IsVisible;
            window.Close();
            return (r, ex, visible, hidden);
        });

        Assert.True(shown);
        Assert.True(hiddenAfter);
        Assert.Equal((100, 120, 272, 168), (rect.Left, rect.Top, rect.Right, rect.Bottom));
        Assert.NotEqual(0, exStyle & NativeMethods.WS_EX_NOACTIVATE);
        Assert.NotEqual(0, exStyle & NativeMethods.WS_EX_TOOLWINDOW);
        Assert.NotEqual(0, exStyle & NativeMethods.WS_EX_TOPMOST);
    }

    // ---- Error path (fix round 1) ----

    [Fact]
    public void Fail_SetsErrorOnce_HidesWindow_StopsProbing_AndIsSticky()
    {
        var errors = new List<string>();
        var r = WpfSta.Run(() =>
        {
            var controller = new OverlayController(
                new TaskbarProbe(), () => false, // disabled: the probe stays parked, only the test drives the state
                _ => { }, () => { }, () => { }, () => { }, () => { },
                logError: (e, context) => errors.Add(context));
            var raised = new List<OverlayReason>();
            controller.StateChanged += s => raised.Add(s.Reason);
            controller.Start();
            controller.ApplyForTest(new OverlayState(OverlayReason.Shown, new Rect(100, 120, 172, 48)));
            WpfSta.Pump(TimeSpan.FromMilliseconds(50));
            var shownBefore = controller.IsOverlayWindowVisible;

            controller.ReportFailure(new InvalidOperationException("boom"), "Test");
            WpfSta.Pump(TimeSpan.FromMilliseconds(50));
            var afterFail = (controller.State.Reason, controller.IsOverlayWindowVisible, controller.IsProbing);

            controller.ReportFailure(new InvalidOperationException("boom 2"), "Test");
            controller.SetEnabled(true);
            var rows = OverlayPresenter.Rows(NotAvailable(), NotAvailable());
            controller.Update(rows, "ignored");
            WpfSta.Pump(TimeSpan.FromMilliseconds(100));
            var final = (controller.State.Reason, controller.IsProbing, controller.CurrentRows, controller.CurrentTooltip);
            controller.Dispose();
            return (shownBefore, afterFail, final, raised);
        });

        Assert.True(r.shownBefore);
        Assert.Equal((OverlayReason.Error, false, false), r.afterFail);
        Assert.Equal(OverlayReason.Error, r.final.Item1);
        Assert.False(r.final.Item2);                       // SetEnabled(true) does not clear the error
        Assert.Null(r.final.Item3);                        // Update ignored after the error
        Assert.Null(r.final.Item4);
        Assert.Equal(1, r.raised.Count(x => x == OverlayReason.Error)); // raised once
        Assert.Equal(2, errors.Count(e => e.Contains("Test")));          // both failures logged
    }

    [Fact]
    public void StateChangedSubscriberThrows_IsLogged_DoesNotDisableOverlay()
    {
        var errors = new List<string>();
        var state = WpfSta.Run(() =>
        {
            var controller = new OverlayController(
                new TaskbarProbe(), () => false,
                _ => { }, () => { }, () => { }, () => { }, () => { },
                logError: (e, context) => errors.Add(context));
            controller.StateChanged += _ => throw new InvalidOperationException("subscriber bug");
            controller.Start(); // raises TurnedOff → subscriber throws
            controller.ApplyForTest(new OverlayState(OverlayReason.Shown, new Rect(100, 120, 172, 48)));
            var s = controller.State;
            controller.Dispose();
            return s;
        });

        Assert.Equal(OverlayReason.Shown, state.Reason);
        Assert.NotEmpty(errors);
        Assert.All(errors, e => Assert.Contains("StateChanged", e));
    }

    private static WindowView NotAvailable() =>
        QuotaPresenter.Present(null, DisplayMode.Used, DateTimeOffset.UtcNow, TimeZoneInfo.Utc);
}

/// <summary>Runs a body on a fresh STA thread with a WPF dispatcher.</summary>
internal static class WpfSta
{
    public static T Run<T>(Func<T> body)
    {
        T result = default!;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { result = body(); }
            catch (Exception e) { error = e; }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw new InvalidOperationException("STA body failed", error);
        return result;
    }

    /// <summary>Pumps the current dispatcher for about <paramref name="duration"/>.</summary>
    public static void Pump(TimeSpan duration)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = duration };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
}
