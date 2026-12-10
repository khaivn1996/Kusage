using KhaiUSAGE.App.Services;
using KhaiUSAGE.Collector;

namespace KhaiUSAGE.Tests;

public class OverlayPresenterTests
{
    private static readonly TimeZoneInfo Tz = TimeZoneInfo.Utc;
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 0, 41, 0, TimeSpan.Zero);

    private static WindowView V(double used, TimeSpan age, DisplayMode mode = DisplayMode.Used, TimeSpan? resetIn = null) =>
        QuotaPresenter.Present(new QuotaWindow(used, Now + (resetIn ?? TimeSpan.FromHours(2)), Now - age), mode, Now, Tz);

    private static WindowView NA() => QuotaPresenter.Present(null, DisplayMode.Used, Now, Tz);

    [Fact]
    public void Fresh_Rows()
    {
        var rows = OverlayPresenter.Rows(V(38, TimeSpan.Zero), V(85, TimeSpan.Zero));
        Assert.Equal(2, rows.Count);
        Assert.Equal(new OverlayRow("5h", 0.38, QuotaPresenter.ColorHex(Severity.Normal), "38%", false), rows[0]);
        Assert.Equal(new OverlayRow("7d", 0.85, QuotaPresenter.ColorHex(Severity.High), "85%", false), rows[1]);
    }

    [Fact]
    public void Aging_NotDimmed()
    {
        var rows = OverlayPresenter.Rows(V(38, TimeSpan.FromMinutes(6)), V(38, TimeSpan.FromMinutes(6)));
        Assert.False(rows[0].Dimmed);
    }

    [Fact]
    public void Stale_DimmedGrey()
    {
        var rows = OverlayPresenter.Rows(V(38, TimeSpan.FromMinutes(20)), V(38, TimeSpan.Zero));
        Assert.True(rows[0].Dimmed);
        Assert.Equal(QuotaPresenter.ColorHex(Severity.Inactive), rows[0].BarColorHex);
        Assert.Equal("38%", rows[0].ValueText);
        Assert.False(rows[1].Dimmed);
    }

    [Fact]
    public void Waiting_DimmedGrey()
    {
        var rows = OverlayPresenter.Rows(V(80, TimeSpan.Zero, resetIn: TimeSpan.FromMinutes(-1)), V(1, TimeSpan.Zero));
        Assert.True(rows[0].Dimmed);
        Assert.Equal(QuotaPresenter.ColorHex(Severity.Inactive), rows[0].BarColorHex);
    }

    [Fact]
    public void NotAvailable_ZeroDashGreyDimmed()
    {
        var rows = OverlayPresenter.Rows(NA(), NA());
        Assert.Equal(new OverlayRow("5h", 0, QuotaPresenter.ColorHex(Severity.Inactive), "–", true), rows[0]);
        Assert.Equal("7d", rows[1].Label);
    }

    [Fact]
    public void RemainingMode_UsesPresentedValues()
    {
        var rows = OverlayPresenter.Rows(V(85, TimeSpan.Zero, DisplayMode.Remaining), V(40, TimeSpan.Zero, DisplayMode.Remaining));
        Assert.Equal("15%", rows[0].ValueText);
        Assert.Equal(0.15, rows[0].BarFraction, 3);
        Assert.Equal(QuotaPresenter.ColorHex(Severity.High), rows[0].BarColorHex);
        Assert.Equal("60%", rows[1].ValueText);
    }
}
