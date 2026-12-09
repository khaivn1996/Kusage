using KhaiUSAGE.App.Services;
using KhaiUSAGE.Collector;
using Xunit;

namespace KhaiUSAGE.Tests;

public class NotificationPlannerTests
{
    private static readonly DateTimeOffset Now = TestPayloads.Now;
    private static readonly IReadOnlyList<int> Defaults = [80, 95, 100];

    private static QuotaWindow Win(double used, DateTimeOffset? resets = null, DateTimeOffset? received = null) =>
        new(used, resets ?? Now.AddHours(3), received ?? Now);

    private static UsageSnapshot Snap(QuotaWindow? five, QuotaWindow? seven = null) =>
        new() { FiveHour = five, SevenDay = seven, UpdatedAtUtc = Now };

    [Fact]
    public void CrossingThreshold_AlertsOnce()
    {
        var snap = Snap(Win(82));
        var (alerts, state) = NotificationPlanner.Plan(snap, NotifyState.Empty, Defaults, true, Now);

        var alert = Assert.Single(alerts);
        Assert.Equal("5-hour", alert.WindowLabel);
        Assert.Equal(80, alert.Threshold);
        Assert.Equal(82, alert.UsedPercentage);

        var (again, _) = NotificationPlanner.Plan(snap, state, Defaults, true, Now);
        Assert.Empty(again);
    }

    [Fact]
    public void MultipleThresholdsCrossed_SingleAlertForHighest()
    {
        var w = Win(96);
        var (alerts, state) = NotificationPlanner.Plan(Snap(w), NotifyState.Empty, [100, 80, 95], true, Now);

        var alert = Assert.Single(alerts);
        Assert.Equal(95, alert.Threshold);
        var epoch = w.ResetsAtUtc.ToUnixTimeSeconds();
        Assert.Contains($"fiveHour:{epoch}:80", state.SentKeys);
        Assert.Contains($"fiveHour:{epoch}:95", state.SentKeys);
        Assert.DoesNotContain($"fiveHour:{epoch}:100", state.SentKeys);
    }

    [Fact]
    public void NewWindow_AlertsAgain()
    {
        var first = Win(82);
        var (_, state) = NotificationPlanner.Plan(Snap(first), NotifyState.Empty, Defaults, true, Now);

        var later = Now.AddHours(5);
        var next = Win(81, first.ResetsAtUtc.AddHours(5), later);
        var (alerts, _) = NotificationPlanner.Plan(Snap(next), state, Defaults, true, later);

        Assert.Single(alerts);
    }

    /// <summary>The Collector treats resets_at within 5 minutes as the same window; so must alert dedup.</summary>
    [Theory]
    [InlineData(30)]
    [InlineData(-30)]
    [InlineData(300)]
    [InlineData(-300)]
    public void JitteredResetsAt_SameWindow_NoSecondAlert(int jitterSeconds)
    {
        var first = Win(82);
        var (alerts, state) = NotificationPlanner.Plan(Snap(first), NotifyState.Empty, Defaults, true, Now);
        Assert.Single(alerts);

        var jittered = Win(83, first.ResetsAtUtc.AddSeconds(jitterSeconds));
        var (again, state2) = NotificationPlanner.Plan(Snap(jittered), state, Defaults, true, Now);
        Assert.Empty(again);

        // and back again (the key follows the latest reset time too)
        var (third, _) = NotificationPlanner.Plan(Snap(first), state2, Defaults, true, Now);
        Assert.Empty(third);
    }

    [Fact]
    public void JitteredResetsAt_HigherThreshold_StillAlerts()
    {
        var first = Win(82);
        var (_, state) = NotificationPlanner.Plan(Snap(first), NotifyState.Empty, Defaults, true, Now);

        var (alerts, _) = NotificationPlanner.Plan(Snap(Win(96, first.ResetsAtUtc.AddSeconds(30))), state, Defaults, true, Now);

        Assert.Equal(95, Assert.Single(alerts).Threshold);
    }

    [Fact]
    public void ResetsAtBeyondTolerance_IsANewWindow_AlertsAgain()
    {
        var first = Win(82);
        var (_, state) = NotificationPlanner.Plan(Snap(first), NotifyState.Empty, Defaults, true, Now);

        var (alerts, _) = NotificationPlanner.Plan(Snap(Win(82, first.ResetsAtUtc.AddSeconds(301))), state, Defaults, true, Now);

        Assert.Single(alerts);
    }

    [Fact]
    public void JitteredResetsAt_OtherWindowKey_DoesNotSuppress()
    {
        var resets = Now.AddHours(3);
        var initial = new NotifyState(new HashSet<string> { $"sevenDay:{resets.ToUnixTimeSeconds()}:80" });

        var (alerts, _) = NotificationPlanner.Plan(Snap(Win(82, resets.AddSeconds(30))), initial, Defaults, true, Now);

        Assert.Single(alerts);
    }

    [Fact]
    public void StaleOrWaiting_NoAlert()
    {
        var stale = Win(99, received: Now.AddMinutes(-16));
        var (a1, _) = NotificationPlanner.Plan(Snap(stale), NotifyState.Empty, Defaults, true, Now);
        Assert.Empty(a1);

        var waiting = Win(99, resets: Now.AddMinutes(-1));
        var (a2, _) = NotificationPlanner.Plan(Snap(waiting), NotifyState.Empty, Defaults, true, Now);
        Assert.Empty(a2);
    }

    [Fact]
    public void Disabled_NoAlert_StateUnchanged()
    {
        var initial = new NotifyState(new HashSet<string> { "fiveHour:1:80" });
        var (alerts, state) = NotificationPlanner.Plan(Snap(Win(99)), initial, Defaults, false, Now);

        Assert.Empty(alerts);
        Assert.Same(initial, state);
    }

    [Fact]
    public void BothWindows_IndependentAlerts()
    {
        var snap = Snap(Win(81), Win(96, Now.AddDays(3)));
        var (alerts, _) = NotificationPlanner.Plan(snap, NotifyState.Empty, Defaults, true, Now);

        Assert.Equal(2, alerts.Count);
        Assert.Contains(alerts, a => a.WindowLabel == "5-hour" && a.Threshold == 80);
        Assert.Contains(alerts, a => a.WindowLabel == "Weekly" && a.Threshold == 95);
    }

    [Fact]
    public void PrunesKeysOfPastWindows()
    {
        var past = Now.AddHours(-1).ToUnixTimeSeconds();
        var future = Now.AddHours(1).ToUnixTimeSeconds();
        var initial = new NotifyState(new HashSet<string> { $"fiveHour:{past}:80", $"sevenDay:{future}:95" });

        var (_, state) = NotificationPlanner.Plan(Snap(null), initial, Defaults, true, Now);

        Assert.DoesNotContain($"fiveHour:{past}:80", state.SentKeys);
        Assert.Contains($"sevenDay:{future}:95", state.SentKeys);
    }

    [Fact]
    public void StateRoundTrip_PreventsRepeatAfterRestart()
    {
        using var dir = new TempDir();
        var store = new NotifyStateStore(dir.Path);
        var snap = Snap(Win(82));

        var (first, state) = NotificationPlanner.Plan(snap, store.Load(), Defaults, true, Now);
        Assert.Single(first);
        store.Save(state);

        var (second, _) = NotificationPlanner.Plan(snap, new NotifyStateStore(dir.Path).Load(), Defaults, true, Now);
        Assert.Empty(second);
    }

    [Fact]
    public void CorruptStateFile_LoadsEmpty()
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, "notify-state.json"), "{ not json");

        var state = new NotifyStateStore(dir.Path).Load();

        Assert.Empty(state.SentKeys);
    }

    [Fact]
    public void Delete_MissingFile_DoesNotThrow_AndRemovesExisting()
    {
        using var dir = new TempDir();
        var store = new NotifyStateStore(dir.Path);
        store.Delete();

        store.Save(new NotifyState(new HashSet<string> { "fiveHour:1:80" }));
        Assert.True(File.Exists(Path.Combine(dir.Path, "notify-state.json")));
        store.Delete();
        Assert.False(File.Exists(Path.Combine(dir.Path, "notify-state.json")));
    }
}
