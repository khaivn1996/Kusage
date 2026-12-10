using System.Diagnostics;
using System.Windows;
using KhaiUSAGE.App.Shell;
using Xunit;

namespace KhaiUSAGE.Tests;

public sealed class TaskbarProbeTests
{
    private static readonly Rect Bar = new(0, 1032, 1920, 48);
    private static readonly Rect Mon = new(0, 0, 1920, 1080);

    private static KhaiUSAGE.App.Services.TaskbarSnapshot Make(
        uint edge = 3, int state = 0, int? al = null, int? da = null,
        bool? widgets = null, double? start = 672, bool fullScreen = false, bool found = true) =>
        TaskbarProbe.Compose(found, Bar, Mon, 1.25, edge, state, al, da, widgets, start, fullScreen);

    [Fact]
    public void Compose_Bottom_IsBottom() => Assert.True(Make(edge: 3).IsBottom);

    [Theory]
    [InlineData(0u)]
    [InlineData(1u)]
    [InlineData(2u)]
    public void Compose_OtherEdges_NotBottom(uint edge) => Assert.False(Make(edge: edge).IsBottom);

    [Fact]
    public void Compose_AutoHideBit()
    {
        Assert.True(Make(state: 1).AutoHide);
        Assert.True(Make(state: 3).AutoHide);
        Assert.False(Make(state: 0).AutoHide);
        Assert.False(Make(state: 2).AutoHide);
    }

    [Fact]
    public void Compose_TaskbarAl_MissingIsCentered_ZeroIsLeft_OneIsCentered()
    {
        Assert.True(Make(al: null).CenteredFromRegistry);
        Assert.False(Make(al: 0).CenteredFromRegistry);
        Assert.True(Make(al: 1).CenteredFromRegistry);
    }

    [Fact]
    public void Compose_TaskbarDa_Mapping()
    {
        Assert.Null(Make(da: null).WidgetsFromRegistry);
        Assert.True(Make(da: 1).WidgetsFromRegistry);
        Assert.False(Make(da: 0).WidgetsFromRegistry);
    }

    [Fact]
    public void Compose_NullElementReads_StayNull()
    {
        var s = Make(widgets: null, start: null);
        Assert.Null(s.WidgetsButtonPresent);
        Assert.Null(s.StartLeftPx);
    }

    [Fact]
    public void Compose_PassesThroughValues()
    {
        var s = Make(widgets: true, start: 700, fullScreen: true);
        Assert.True(s.Found);
        Assert.Equal(Bar, s.TaskbarPx);
        Assert.Equal(Mon, s.MonitorPx);
        Assert.Equal(1.25, s.DpiScale);
        Assert.True(s.WidgetsButtonPresent);
        Assert.Equal(700, s.StartLeftPx);
        Assert.True(s.FullScreen);
    }

    [Fact]
    public async Task Capture_OnThisMachine_FindsTaskbar()
    {
        if (NativeMethods.FindWindow("Shell_TrayWnd", null) == 0) return; // no shell on this machine

        using var probe = new TaskbarProbe();
        // Warm-up/refind on a worker thread: must not throw.
        var first = await Task.Run(() => probe.Capture(RefindKind.Full));
        Assert.True(first.Found);
        Assert.True(first.IsBottom);
        Assert.True(first.StartLeftPx > 0);

        var sw = Stopwatch.StartNew();
        var last = first;
        for (var i = 0; i < 20; i++)
            last = await Task.Run(() => probe.Capture(RefindKind.None));
        sw.Stop();
        Assert.True(sw.ElapsedMilliseconds < 500, $"20 captures took {sw.ElapsedMilliseconds} ms");
        Assert.True(last.Found);
        Console.WriteLine($"SNAPSHOT {last} ; 20x={sw.ElapsedMilliseconds}ms");
    }

    [Fact]
    public async Task Capture_OnThisMachine_ReportsTheSearchItDid()
    {
        if (NativeMethods.FindWindow("Shell_TrayWnd", null) == 0) return; // no shell on this machine

        using var probe = new TaskbarProbe();
        var kinds = await Task.Run(() =>
        {
            probe.Capture(RefindKind.None); // first capture: new taskbar window → full search anyway
            var first = probe.LastRefind;
            var widgetsOnly = probe.Capture(RefindKind.Widgets);
            var second = probe.LastRefind;
            probe.Capture(RefindKind.None);
            return (first, second, widgetsOnly, third: probe.LastRefind);
        });

        Assert.Equal(RefindKind.Full, kinds.first);
        Assert.Equal(RefindKind.Widgets, kinds.second);
        Assert.Equal(RefindKind.None, kinds.third);
        Assert.True(kinds.widgetsOnly.Found);
        Assert.NotNull(kinds.widgetsOnly.WidgetsButtonPresent);
        if (kinds.widgetsOnly.WidgetsButtonPresent == false) Assert.True(kinds.widgetsOnly.StartLeftPx > 0); // cached Start kept
    }
}
