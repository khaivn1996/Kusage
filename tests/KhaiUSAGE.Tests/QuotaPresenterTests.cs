using KhaiUSAGE.App.Services;
using KhaiUSAGE.Collector;

namespace KhaiUSAGE.Tests;

public class QuotaPresenterTests
{
    private static readonly TimeZoneInfo Tz = TimeZoneInfo.CreateCustomTimeZone("GMT+7", TimeSpan.FromHours(7), "GMT+7", "GMT+7");
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 0, 41, 0, TimeSpan.Zero);

    private static QuotaWindow W(double used, TimeSpan resetIn, TimeSpan age) =>
        new(used, Now + resetIn, Now - age);

    [Fact]
    public void NullWindow_IsNotAvailable()
    {
        var v = QuotaPresenter.Present(null, DisplayMode.Used, Now, Tz);
        Assert.Equal(WindowState.NotAvailable, v.State);
        Assert.Equal("N/A", v.ValueText);
        Assert.Equal(Severity.Inactive, v.Severity);
        Assert.Equal(0, v.BarFraction);
        Assert.Equal("", v.ResetText);
    }

    [Fact]
    public void Fresh_UsedMode()
    {
        var v = QuotaPresenter.Present(W(38, TimeSpan.FromMinutes(136), TimeSpan.Zero), DisplayMode.Used, Now, Tz);
        Assert.Equal(WindowState.Fresh, v.State);
        Assert.Equal("38%", v.ValueText);
        Assert.Equal("62% remaining", v.SecondaryText);
        Assert.Equal("Resets in 2h 16m", v.ResetText);
        Assert.Null(v.ReceivedText);
        Assert.Equal(0.38, v.BarFraction, 6);
        Assert.Equal(Severity.Normal, v.Severity);
    }

    [Fact]
    public void RemainingMode_ShowsRemaining_ColorStillByUsed()
    {
        var v = QuotaPresenter.Present(W(85, TimeSpan.FromHours(1), TimeSpan.Zero), DisplayMode.Remaining, Now, Tz);
        Assert.Equal("15%", v.ValueText);
        Assert.Equal("85% used", v.SecondaryText);
        Assert.Equal(Severity.High, v.Severity);
        Assert.Equal(0.15, v.BarFraction, 6);
    }

    [Theory]
    [InlineData(0, Severity.Normal)]
    [InlineData(59.9, Severity.Normal)]
    [InlineData(60, Severity.Moderate)]
    [InlineData(79.9, Severity.Moderate)]
    [InlineData(80, Severity.High)]
    [InlineData(94.9, Severity.High)]
    [InlineData(95, Severity.Critical)]
    [InlineData(100, Severity.Critical)]
    public void Severity_Boundaries(double used, Severity expected) =>
        Assert.Equal(expected, QuotaPresenter.GetSeverity(used));

    [Fact]
    public void Aging_After5Min()
    {
        var v = QuotaPresenter.Present(W(38, TimeSpan.FromHours(1), TimeSpan.FromMinutes(6)), DisplayMode.Used, Now, Tz);
        Assert.Equal(WindowState.Aging, v.State);
        Assert.Equal("Last received 07:35", v.ReceivedText);
    }

    [Fact]
    public void Stale_After15Min()
    {
        var v = QuotaPresenter.Present(W(38, TimeSpan.FromHours(1), TimeSpan.FromMinutes(16)), DisplayMode.Used, Now, Tz);
        Assert.Equal(WindowState.Stale, v.State);
        Assert.Equal(Severity.Inactive, v.Severity);
        Assert.Equal("38%", v.ValueText);
    }

    [Fact]
    public void ResetPassed_IsWaitingForUpdate_KeepsValue()
    {
        var v = QuotaPresenter.Present(W(80, TimeSpan.FromMinutes(-1), TimeSpan.FromMinutes(20)), DisplayMode.Used, Now, Tz);
        Assert.Equal(WindowState.WaitingForUpdate, v.State);
        Assert.Equal("80%", v.ValueText);
        Assert.Equal("Waiting for update", v.ResetText);
        Assert.Equal(Severity.Inactive, v.Severity);
    }

    [Theory]
    [InlineData(16 * 60, "Resets in 16m")]
    [InlineData(30, "Resets in <1m")]
    [InlineData(23 * 3600 + 59 * 60, "Resets in 23h 59m")]
    [InlineData(6 * 86400 + 14 * 3600 + 19 * 60, "Resets Tue 22:00")]
    public void FormatReset_Cases(int seconds, string expected) =>
        Assert.Equal(expected, QuotaPresenter.FormatReset(Now.AddSeconds(seconds), Now, Tz));

    [Fact]
    public void FormatReset_SixDaysAbsolute() =>
        Assert.Equal("Resets Tue 22:00",
            QuotaPresenter.FormatReset(new DateTimeOffset(2026, 12, 15, 15, 0, 0, TimeSpan.Zero), Now, Tz));

    [Fact]
    public void Rounding_AwayFromZero()
    {
        var v = QuotaPresenter.Present(W(38.5, TimeSpan.FromHours(1), TimeSpan.Zero), DisplayMode.Used, Now, Tz);
        Assert.Equal("39%", v.ValueText);
    }
}
