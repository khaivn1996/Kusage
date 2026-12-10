using System.Windows;
using KhaiUSAGE.App.Services;

namespace KhaiUSAGE.Tests;

public class OverlayPlacementTests
{
    private static TaskbarSnapshot Valid(double scale = 1.0, double startLeft = 672) => new(
        Found: true,
        TaskbarPx: new Rect(0, 1032, 1920, 48),
        MonitorPx: new Rect(0, 0, 1920, 1080),
        DpiScale: scale,
        IsBottom: true,
        AutoHide: false,
        CenteredFromRegistry: true,
        WidgetsButtonPresent: false,
        WidgetsFromRegistry: false,
        StartLeftPx: startLeft,
        FullScreen: false);

    private static OverlayState Eval(TaskbarSnapshot s, bool enabled = true, bool error = false) =>
        OverlayPlacement.Evaluate(s, enabled, error);

    [Fact]
    public void Baseline_IsShown_WithBounds()
    {
        var r = Eval(Valid());
        Assert.Equal(OverlayReason.Shown, r.Reason);
        Assert.True(r.Visible);
        Assert.Equal(new Rect(8, 1032, 172, 48), r.BoundsPx);
    }

    [Fact] public void Error() => Assert.Equal(OverlayReason.Error, Eval(Valid(), error: true).Reason);
    [Fact] public void TurnedOff() => Assert.Equal(OverlayReason.TurnedOff, Eval(Valid(), enabled: false).Reason);
    [Fact] public void NotFound_IsLayoutUnreadable() => Assert.Equal(OverlayReason.LayoutUnreadable, Eval(Valid() with { Found = false }).Reason);
    [Fact] public void NotAtBottom() => Assert.Equal(OverlayReason.NotAtBottom, Eval(Valid() with { IsBottom = false }).Reason);
    [Fact] public void AutoHide() => Assert.Equal(OverlayReason.AutoHide, Eval(Valid() with { AutoHide = true }).Reason);
    [Fact] public void LeftAligned() => Assert.Equal(OverlayReason.LeftAligned, Eval(Valid() with { CenteredFromRegistry = false }).Reason);
    [Fact] public void WidgetsOn_FromUia() => Assert.Equal(OverlayReason.WidgetsOn, Eval(Valid() with { WidgetsButtonPresent = true }).Reason);
    [Fact] public void StartLeftNull_LayoutUnreadable() => Assert.Equal(OverlayReason.LayoutUnreadable, Eval(Valid() with { StartLeftPx = null }).Reason);
    [Fact] public void NotEnoughRoom() => Assert.Equal(OverlayReason.NotEnoughRoom, Eval(Valid(startLeft: 100)).Reason);
    [Fact] public void FullScreen() => Assert.Equal(OverlayReason.FullScreen, Eval(Valid() with { FullScreen = true }).Reason);

    [Fact]
    public void CenteredUnknown_TreatedAsCentered() =>
        Assert.Equal(OverlayReason.Shown, Eval(Valid() with { CenteredFromRegistry = null }).Reason);

    [Fact]
    public void WidgetsUiaNull_FallsBackToRegistry()
    {
        var s = Valid() with { WidgetsButtonPresent = null };
        Assert.Equal(OverlayReason.Shown, Eval(s with { WidgetsFromRegistry = false }).Reason);
        Assert.Equal(OverlayReason.WidgetsOn, Eval(s with { WidgetsFromRegistry = true }).Reason);
    }

    [Fact]
    public void WidgetsBothNull_IsWidgetsOn() =>
        Assert.Equal(OverlayReason.WidgetsOn, Eval(Valid() with { WidgetsButtonPresent = null, WidgetsFromRegistry = null }).Reason);

    [Fact]
    public void WidgetsUiaFalse_WinsOverRegistryTrue() =>
        Assert.Equal(OverlayReason.Shown, Eval(Valid() with { WidgetsButtonPresent = false, WidgetsFromRegistry = true }).Reason);

    [Theory]
    [InlineData(1.0, 8, 172)]
    [InlineData(1.25, 10, 215)]
    [InlineData(1.5, 12, 258)]
    public void Bounds_ScaleWithDpi(double scale, double x, double w)
    {
        var s = Valid(scale, startLeft: 1000) with { TaskbarPx = new Rect(0, 1000, 2560, 60) };
        var r = Eval(s);
        Assert.Equal(OverlayReason.Shown, r.Reason);
        Assert.Equal(new Rect(x, 1000, w, 60), r.BoundsPx);
    }

    [Fact]
    public void Room_Exactly188_Shown_187_NotEnough()
    {
        Assert.Equal(OverlayReason.Shown, Eval(Valid(startLeft: 188)).Reason);
        Assert.Equal(OverlayReason.NotEnoughRoom, Eval(Valid(startLeft: 187)).Reason);
    }

    [Fact]
    public void Room_RelativeToTaskbarLeft()
    {
        var s = Valid(startLeft: 2108) with { TaskbarPx = new Rect(1920, 1032, 1920, 48) };
        Assert.Equal(OverlayReason.Shown, Eval(s).Reason);
        Assert.Equal(OverlayReason.NotEnoughRoom, Eval(s with { StartLeftPx = 2107 }).Reason);
    }

    [Fact]
    public void Precedence()
    {
        var all = Valid(startLeft: 100) with
        {
            Found = false, IsBottom = false, AutoHide = true, CenteredFromRegistry = false,
            WidgetsButtonPresent = true, FullScreen = true,
        };
        Assert.Equal(OverlayReason.Error, Eval(all, enabled: false, error: true).Reason);
        Assert.Equal(OverlayReason.TurnedOff, Eval(all, enabled: false).Reason);
        Assert.Equal(OverlayReason.LayoutUnreadable, Eval(all).Reason); // !Found
        all = all with { Found = true };
        Assert.Equal(OverlayReason.NotAtBottom, Eval(all).Reason);
        all = all with { IsBottom = true };
        Assert.Equal(OverlayReason.AutoHide, Eval(all).Reason);
        all = all with { AutoHide = false };
        Assert.Equal(OverlayReason.LeftAligned, Eval(all).Reason);
        all = all with { CenteredFromRegistry = true };
        Assert.Equal(OverlayReason.WidgetsOn, Eval(all).Reason);
        all = all with { WidgetsButtonPresent = false, WidgetsFromRegistry = false, StartLeftPx = null };
        Assert.Equal(OverlayReason.LayoutUnreadable, Eval(all).Reason);
        all = all with { StartLeftPx = 100 };
        Assert.Equal(OverlayReason.NotEnoughRoom, Eval(all).Reason);
        all = all with { StartLeftPx = 672 };
        Assert.Equal(OverlayReason.FullScreen, Eval(all).Reason);
    }

    [Fact]
    public void HiddenStates_HaveNoBounds() =>
        Assert.Null(Eval(Valid(), enabled: false).BoundsPx);
}
