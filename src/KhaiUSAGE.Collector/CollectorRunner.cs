namespace KhaiUSAGE.Collector;

internal static class CollectorRunner
{
    public const int MaxInputBytes = 1024 * 1024;
    public const string NoDataLine = "KhaiUSAGE: no quota data";
    public const string ErrorLine = "KhaiUSAGE: error";

    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(2);

    /// <summary>Process one StatusLine payload. Returns the single line to print. Never throws.</summary>
    public static string Run(ReadOnlySpan<byte> input, string dataDirectory, DateTimeOffset nowUtc) =>
        Run(input, dataDirectory, nowUtc, LockTimeout);

    /// <summary>
    /// As <see cref="Run(ReadOnlySpan{byte}, string, DateTimeOffset)"/> with an explicit wait for the snapshot lock.
    /// If the lock is not acquired in time nothing is written and <see cref="ErrorLine"/> is returned.
    /// </summary>
    internal static string Run(ReadOnlySpan<byte> input, string dataDirectory, DateTimeOffset nowUtc, TimeSpan lockTimeout)
    {
        try
        {
            var parsed = input.Length > MaxInputBytes
                ? ParseResult.Invalid
                : StatusLineParser.Parse(input, nowUtc);

            var store = new SnapshotStore(dataDirectory);
            var onDisk = parsed.Status == ParseStatus.Ok
                ? store.Update(existing => SnapshotMerger.Merge(existing, parsed, nowUtc), lockTimeout)
                : store.TryRead();

            return Format(onDisk);
        }
        catch (Exception)
        {
            // Never break Claude Code's status line; never echo exception text (it may contain input).
            return ErrorLine;
        }
    }

    internal static string Format(UsageSnapshot? snapshot)
    {
        if (snapshot is null || (snapshot.FiveHour is null && snapshot.SevenDay is null)) return NoDataLine;
        return $"5h {Percent(snapshot.FiveHour)} | 7d {Percent(snapshot.SevenDay)}";
    }

    private static string Percent(QuotaWindow? w) =>
        w is null ? "?" : $"{Math.Round(w.UsedPercentage, MidpointRounding.AwayFromZero):0}%";
}
