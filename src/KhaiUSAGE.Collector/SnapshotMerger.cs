namespace KhaiUSAGE.Collector;

/// <summary>
/// Decides what to persist when a new StatusLine payload arrives.
/// Several Claude Code sessions may run at once and each repeats the quota from its own
/// last API response, so an idle session can report older numbers. Rules per window:
///  - incoming absent/invalid      → keep existing (never invent 0%);
///  - incoming is a later window   → take incoming;
///  - incoming is an earlier window→ keep existing;
///  - same window                  → take incoming only if usage did not go down
///    (assumption: usage is non-decreasing inside one window).
/// Returns null when nothing new should be written.
/// </summary>
internal static class SnapshotMerger
{
    /// <summary>Reset times closer than this are treated as the same window.</summary>
    internal static readonly TimeSpan SameWindowTolerance = TimeSpan.FromMinutes(5);

    public static UsageSnapshot? Merge(UsageSnapshot? existing, ParseResult incoming, DateTimeOffset nowUtc)
    {
        if (incoming.Status != ParseStatus.Ok) return null;

        var (fiveHour, tookFive) = MergeWindow(existing?.FiveHour, incoming.FiveHour);
        var (sevenDay, tookSeven) = MergeWindow(existing?.SevenDay, incoming.SevenDay);

        if (!tookFive && !tookSeven) return null;

        return new UsageSnapshot { UpdatedAtUtc = nowUtc, FiveHour = fiveHour, SevenDay = sevenDay };
    }

    private static (QuotaWindow? Result, bool TookIncoming) MergeWindow(QuotaWindow? existing, QuotaWindow? incoming)
    {
        if (incoming is null) return (existing, false);
        if (existing is null) return (incoming, true);

        var delta = incoming.ResetsAtUtc - existing.ResetsAtUtc;
        if (delta > SameWindowTolerance) return (incoming, true);
        if (delta < -SameWindowTolerance) return (existing, false);

        return incoming.UsedPercentage >= existing.UsedPercentage ? (incoming, true) : (existing, false);
    }
}
