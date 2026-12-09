using KhaiUSAGE.Collector;
using static KhaiUSAGE.Tests.TestPayloads;

namespace KhaiUSAGE.Tests;

public class SnapshotMergerTests
{
    private static readonly DateTimeOffset Reset5h = DateTimeOffset.FromUnixTimeSeconds(FiveHourResetEpoch);
    private static readonly DateTimeOffset Reset7d = DateTimeOffset.FromUnixTimeSeconds(SevenDayResetEpoch);
    private static readonly DateTimeOffset Earlier = Now.AddMinutes(-3);

    private static QuotaWindow W(double used, DateTimeOffset reset, DateTimeOffset received) => new(used, reset, received);

    private static UsageSnapshot Existing(QuotaWindow? fiveHour, QuotaWindow? sevenDay) =>
        new() { UpdatedAtUtc = Earlier, FiveHour = fiveHour, SevenDay = sevenDay };

    private static ParseResult Incoming(QuotaWindow? fiveHour, QuotaWindow? sevenDay) =>
        new(fiveHour is null && sevenDay is null ? ParseStatus.NoQuota : ParseStatus.Ok, fiveHour, sevenDay);

    [Fact]
    public void NoExisting_TakesIncoming()
    {
        var merged = SnapshotMerger.Merge(null, Incoming(W(10, Reset5h, Now), W(7, Reset7d, Now)), Now);

        Assert.NotNull(merged);
        Assert.Equal(UsageSnapshot.CurrentSchemaVersion, merged.SchemaVersion);
        Assert.Equal(UsageSnapshot.StatusLineSource, merged.Source);
        Assert.Equal(Now, merged.UpdatedAtUtc);
        Assert.Equal(10, merged.FiveHour!.UsedPercentage);
        Assert.Equal(7, merged.SevenDay!.UsedPercentage);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IncomingWithoutQuota_NothingToWrite(bool invalidInput)
    {
        var existing = Existing(W(10, Reset5h, Earlier), null);
        var incoming = invalidInput ? ParseResult.Invalid : ParseResult.NoQuota;

        Assert.Null(SnapshotMerger.Merge(existing, incoming, Now));
    }

    [Fact]
    public void SameWindow_HigherOrEqualUsage_TakesIncoming()
    {
        var existing = Existing(W(10, Reset5h, Earlier), W(7, Reset7d, Earlier));

        var merged = SnapshotMerger.Merge(existing, Incoming(W(13, Reset5h, Now), W(7, Reset7d, Now)), Now);

        Assert.Equal(W(13, Reset5h, Now), merged!.FiveHour);
        Assert.Equal(W(7, Reset7d, Now), merged.SevenDay);
    }

    [Fact]
    public void SameWindow_LowerUsage_FromIdleSession_KeepsExisting()
    {
        var existing = Existing(W(13, Reset5h, Earlier), W(7, Reset7d, Earlier));

        var merged = SnapshotMerger.Merge(existing, Incoming(W(10, Reset5h, Now), W(7, Reset7d, Now)), Now);

        Assert.Equal(W(13, Reset5h, Earlier), merged!.FiveHour);
        Assert.Equal(W(7, Reset7d, Now), merged.SevenDay);
    }

    [Fact]
    public void AllIncomingWindowsStale_NothingToWrite()
    {
        var existing = Existing(W(13, Reset5h, Earlier), W(9, Reset7d, Earlier));

        Assert.Null(SnapshotMerger.Merge(existing, Incoming(W(10, Reset5h, Now), W(7, Reset7d, Now)), Now));
    }

    [Fact]
    public void SameWindow_SmallResetJitter_TreatedAsSameWindow()
    {
        var existing = Existing(W(13, Reset5h, Earlier), null);

        Assert.Null(SnapshotMerger.Merge(existing, Incoming(W(10, Reset5h.AddSeconds(30), Now), null), Now));
    }

    [Fact]
    public void NewerWindow_TakesIncoming_EvenIfLower()
    {
        var existing = Existing(W(95, Reset5h, Earlier), null);
        var nextReset = Reset5h.AddHours(5);

        var merged = SnapshotMerger.Merge(existing, Incoming(W(2, nextReset, Now), null), Now);

        Assert.Equal(W(2, nextReset, Now), merged!.FiveHour);
    }

    [Fact]
    public void OlderWindow_KeepsExisting()
    {
        var nextReset = Reset5h.AddHours(5);
        var existing = Existing(W(2, nextReset, Earlier), null);

        Assert.Null(SnapshotMerger.Merge(existing, Incoming(W(95, Reset5h, Now), null), Now));
    }

    [Fact]
    public void IncomingMissingWindow_KeepsExistingWindow()
    {
        var existing = Existing(W(10, Reset5h, Earlier), W(7, Reset7d, Earlier));

        var merged = SnapshotMerger.Merge(existing, Incoming(W(12, Reset5h, Now), null), Now);

        Assert.Equal(W(12, Reset5h, Now), merged!.FiveHour);
        Assert.Equal(W(7, Reset7d, Earlier), merged.SevenDay);
    }

    [Fact]
    public void ExpiredWindow_IsNotResetToZero()
    {
        // Countdown passed but no new data: keep last value; the app shows "waiting for update".
        var expired = W(80, Now.AddMinutes(-1), Earlier);
        var existing = Existing(expired, null);

        var merged = SnapshotMerger.Merge(existing, Incoming(null, W(7, Reset7d, Now)), Now);

        Assert.Equal(expired, merged!.FiveHour);
    }
}
