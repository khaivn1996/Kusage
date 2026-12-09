using System.Runtime.InteropServices;
using KhaiUSAGE.App.Services;
using KhaiUSAGE.App.Shell;
using KhaiUSAGE.Collector;

namespace KhaiUSAGE.Tests;

public class TrayIconRendererTests
{
    private static readonly TimeZoneInfo Tz = TimeZoneInfo.CreateCustomTimeZone("GMT+7", TimeSpan.FromHours(7), "GMT+7", "GMT+7");
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 0, 41, 0, TimeSpan.Zero);

    private static WindowView Fresh(double used, DisplayMode mode = DisplayMode.Used) =>
        QuotaPresenter.Present(new QuotaWindow(used, Now + TimeSpan.FromHours(2), Now), mode, Now, Tz);

    private static WindowView Stale(double used) =>
        QuotaPresenter.Present(new QuotaWindow(used, Now + TimeSpan.FromHours(2), Now - TimeSpan.FromMinutes(20)), DisplayMode.Used, Now, Tz);

    private static WindowView NotAvailable() => QuotaPresenter.Present(null, DisplayMode.Used, Now, Tz);

    public static TheoryData<string, WindowView, string> LabelCases() => new()
    {
        { "fresh 17", Fresh(17), "17" },
        { "remaining 83", Fresh(17, DisplayMode.Remaining), "83" },
        { "not available", NotAvailable(), "–" },
        { "used 100", Fresh(100), "!" },
        { "remaining mode used 100", Fresh(100, DisplayMode.Remaining), "!" },
        { "stale 40", Stale(40), "40" },
    };

    [Theory]
    [MemberData(nameof(LabelCases))]
    public void Label(string name, WindowView view, string expected)
    {
        Assert.False(string.IsNullOrEmpty(name));
        Assert.Equal(expected, TrayIconRenderer.Label(view));
    }

    [Fact]
    public void Tooltip_Fresh()
    {
        Assert.Equal("KhaiUSAGE — 5h 17% · 7d 8%", TrayIconRenderer.Tooltip(Fresh(17), Fresh(8), DisplayMode.Used));
    }

    [Fact]
    public void Tooltip_Stale5h()
    {
        Assert.Equal("KhaiUSAGE — 5h 17% (stale) · 7d 8%", TrayIconRenderer.Tooltip(Stale(17), Fresh(8), DisplayMode.Used));
    }

    [Fact]
    public void Tooltip_NotAvailable()
    {
        Assert.Equal("KhaiUSAGE — 5h N/A · 7d N/A", TrayIconRenderer.Tooltip(NotAvailable(), NotAvailable(), DisplayMode.Used));
    }

    [Fact]
    public void Tooltip_Remaining_SaysLeft()
    {
        Assert.Equal("KhaiUSAGE — 5h 83% left · 7d 92% left",
            TrayIconRenderer.Tooltip(Fresh(17, DisplayMode.Remaining), Fresh(8, DisplayMode.Remaining), DisplayMode.Remaining));
    }

    [Fact]
    public void Tooltip_Remaining_StaleKeepsStatusAfterLeft()
    {
        var stale = QuotaPresenter.Present(new QuotaWindow(17, Now + TimeSpan.FromHours(2), Now - TimeSpan.FromMinutes(20)), DisplayMode.Remaining, Now, Tz);
        Assert.Equal("KhaiUSAGE — 5h 83% left (stale) · 7d 92% left",
            TrayIconRenderer.Tooltip(stale, Fresh(8, DisplayMode.Remaining), DisplayMode.Remaining));
    }

    [Fact]
    public void Tooltip_Remaining_NotAvailableHasNoLeft()
    {
        var na = QuotaPresenter.Present(null, DisplayMode.Remaining, Now, Tz);
        Assert.Equal("KhaiUSAGE — 5h N/A · 7d N/A", TrayIconRenderer.Tooltip(na, na, DisplayMode.Remaining));
    }

    [Theory]
    [InlineData(DisplayMode.Used)]
    [InlineData(DisplayMode.Remaining)]
    public void Tooltip_LongestCase_FitsNotifyIconLimit(DisplayMode mode)
    {
        var waiting = QuotaPresenter.Present(new QuotaWindow(0, Now - TimeSpan.FromMinutes(1), Now - TimeSpan.FromHours(6)), mode, Now, Tz);
        var stale = QuotaPresenter.Present(new QuotaWindow(0, Now + TimeSpan.FromHours(2), Now - TimeSpan.FromMinutes(20)), mode, Now, Tz);
        var aging = QuotaPresenter.Present(new QuotaWindow(0, Now + TimeSpan.FromHours(2), Now - TimeSpan.FromMinutes(10)), mode, Now, Tz);
        Assert.True(TrayIconRenderer.Tooltip(waiting, waiting, mode).Length <= TrayIconRenderer.MaxTooltipLength);
        Assert.True(TrayIconRenderer.Tooltip(stale, stale, mode).Length <= TrayIconRenderer.MaxTooltipLength);
        Assert.True(TrayIconRenderer.Tooltip(aging, waiting, mode).Length <= TrayIconRenderer.MaxTooltipLength);
    }

    [Theory]
    [InlineData(16)]
    [InlineData(32)]
    public void Render_ReturnsIconOfRequestedSize(int size)
    {
        using var icon = TrayIconRenderer.Render(Fresh(17), size);
        Assert.Equal(size, icon.Width);
        Assert.Equal(size, icon.Height);
    }

    [Fact]
    public void Render_AllStates_DoNotThrow()
    {
        foreach (var view in new[] { Fresh(5), Fresh(65), Fresh(85), Fresh(99), Fresh(100), Stale(40), NotAvailable() })
        {
            using var icon = TrayIconRenderer.Render(view, 20);
            Assert.Equal(20, icon.Width);
        }
    }

    [Fact]
    public void Render_Repeatedly_DoesNotLeakHandles()
    {
        using (TrayIconRenderer.Render(Fresh(17), 16)) { } // warm-up (fonts, GDI+ init)
        var before = HandleCount();
        for (var i = 0; i < 300; i++)
        {
            using var icon = TrayIconRenderer.Render(Fresh(i % 100), 16);
        }
        Assert.InRange(HandleCount() - before, -1000, 30);
    }

    private static int HandleCount()
    {
        var process = GetCurrentProcess();
        return (int)(GetGuiResources(process, 0) + GetGuiResources(process, 1)); // GDI + USER objects
    }

    [DllImport("user32.dll")]
    private static extern uint GetGuiResources(IntPtr hProcess, uint uiFlags);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();
}
