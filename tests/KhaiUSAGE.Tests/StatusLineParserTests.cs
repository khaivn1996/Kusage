using KhaiUSAGE.Collector;
using static KhaiUSAGE.Tests.TestPayloads;

namespace KhaiUSAGE.Tests;

public class StatusLineParserTests
{
    private static ParseResult Parse(string json) => StatusLineParser.Parse(Bytes(json), Now);

    [Fact]
    public void ValidPayload_ExtractsBothWindows()
    {
        var r = Parse(Full(fiveHourUsed: 10, sevenDayUsed: 7));

        Assert.Equal(ParseStatus.Ok, r.Status);
        Assert.Equal(new QuotaWindow(10, DateTimeOffset.FromUnixTimeSeconds(FiveHourResetEpoch), Now), r.FiveHour);
        Assert.Equal(new QuotaWindow(7, DateTimeOffset.FromUnixTimeSeconds(SevenDayResetEpoch), Now), r.SevenDay);
    }

    [Fact]
    public void ModPayloadSample_IsAccepted()
    {
        // Contract with mod/khaiusage-feed: the exact stdin its buildPayload test expects.
        var r = Parse(ModPayloadSample);

        Assert.Equal(ParseStatus.Ok, r.Status);
        Assert.Equal(new QuotaWindow(60, DateTimeOffset.FromUnixTimeSeconds(ModFiveHourResetEpoch), Now), r.FiveHour);
        Assert.Equal(new QuotaWindow(31, DateTimeOffset.FromUnixTimeSeconds(SevenDayResetEpoch), Now), r.SevenDay);
    }

    [Fact]
    public void Utf8ByteOrderMark_IsAccepted()
    {
        // Windows PowerShell 5.1 pipes stdin with a UTF-8 BOM.
        byte[] bom = [0xEF, 0xBB, 0xBF];

        var r = StatusLineParser.Parse([.. bom, .. Bytes(Full())], Now);

        Assert.Equal(ParseStatus.Ok, r.Status);
    }

    [Fact]
    public void DecimalPercentage_IsKept()
    {
        var r = Parse(Full(fiveHourUsed: 38.5));

        Assert.Equal(38.5, r.FiveHour!.UsedPercentage);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public void BoundaryPercentages_AreAccepted(double used)
    {
        var r = Parse(Full(fiveHourUsed: used));

        Assert.Equal(used, r.FiveHour!.UsedPercentage);
    }

    [Fact]
    public void MissingRateLimits_ReturnsNoQuota()
    {
        var r = Parse(WithoutRateLimits);

        Assert.Equal(ParseStatus.NoQuota, r.Status);
        Assert.Null(r.FiveHour);
        Assert.Null(r.SevenDay);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("\"x\"")]
    [InlineData("{}")]
    public void RateLimitsNotUsable_ReturnsNoQuota(string rateLimits)
    {
        Assert.Equal(ParseStatus.NoQuota, Parse(WithRateLimits(rateLimits)).Status);
    }

    [Fact]
    public void OnlyFiveHourPresent_SevenDayIsNull()
    {
        var r = Parse(WithRateLimits("{\"five_hour\":" + Window("12", FiveHourResetEpoch.ToString()) + "}"));

        Assert.Equal(ParseStatus.Ok, r.Status);
        Assert.NotNull(r.FiveHour);
        Assert.Null(r.SevenDay);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"10\"")]
    [InlineData("true")]
    [InlineData("-1")]
    [InlineData("100.01")]
    [InlineData("1e400")]
    public void InvalidPercentage_WindowIgnored_NeverZero(string used)
    {
        var r = Parse(WithRateLimits("{\"five_hour\":" + Window(used, FiveHourResetEpoch.ToString()) +
                                     ",\"seven_day\":" + Window("7", SevenDayResetEpoch.ToString()) + "}"));

        Assert.Null(r.FiveHour);
        Assert.NotNull(r.SevenDay);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"2026-12-09T04:20:00Z\"")]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("99999999999999")]
    public void InvalidResetsAt_WindowIgnored(string resetsAt)
    {
        var r = Parse(WithRateLimits("{\"five_hour\":" + Window("10", resetsAt) + "}"));

        Assert.Equal(ParseStatus.NoQuota, r.Status);
        Assert.Null(r.FiveHour);
    }

    [Fact]
    public void FractionalResetsAt_IsFloored()
    {
        var r = Parse(WithRateLimits("{\"five_hour\":" + Window("10", FiveHourResetEpoch + ".9") + "}"));

        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(FiveHourResetEpoch), r.FiveHour!.ResetsAtUtc);
    }

    [Fact]
    public void WindowNotAnObject_Ignored()
    {
        var r = Parse(WithRateLimits("{\"five_hour\":42,\"seven_day\":" + Window("7", SevenDayResetEpoch.ToString()) + "}"));

        Assert.Null(r.FiveHour);
        Assert.NotNull(r.SevenDay);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{\"cwd\":\"C:/SECRET\", broken")]
    [InlineData("[1,2,3]")]
    [InlineData("not json")]
    public void InvalidInput_ReturnsInvalid(string input)
    {
        var r = Parse(input);

        Assert.Equal(ParseStatus.InvalidInput, r.Status);
        Assert.Null(r.FiveHour);
        Assert.Null(r.SevenDay);
    }
}
