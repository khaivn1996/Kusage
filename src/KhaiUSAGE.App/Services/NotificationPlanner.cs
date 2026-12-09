using System.Globalization;
using KhaiUSAGE.Collector;

namespace KhaiUSAGE.App.Services;

public sealed record QuotaAlert(string WindowLabel, int Threshold, double UsedPercentage, DateTimeOffset ResetsAtUtc);

/// <summary>Keys of alerts already sent, formatted "{fiveHour|sevenDay}:{resetsAtEpoch}:{threshold}".</summary>
public sealed record NotifyState(IReadOnlySet<string> SentKeys)
{
    public static NotifyState Empty { get; } = new(new HashSet<string>());
}

/// <summary>
/// Pure logic deciding which threshold alerts to raise; one alert per (window, resetsAt, threshold), where reset
/// times within <see cref="SnapshotMerger.SameWindowTolerance"/> count as the same window.
/// </summary>
public static class NotificationPlanner
{
    public static (IReadOnlyList<QuotaAlert> Alerts, NotifyState State) Plan(
        UsageSnapshot? snapshot,
        NotifyState state,
        IReadOnlyList<int> thresholds,
        bool enabled,
        DateTimeOffset nowUtc)
    {
        if (!enabled) return ([], state);

        var keys = new HashSet<string>(state.SentKeys.Where(k => !IsPast(k, nowUtc)));
        var alerts = new List<QuotaAlert>();
        var sorted = thresholds.Distinct().OrderBy(t => t).ToArray();

        if (snapshot is not null)
        {
            Evaluate("fiveHour", "5-hour", snapshot.FiveHour);
            Evaluate("sevenDay", "Weekly", snapshot.SevenDay);
        }

        return (alerts, new NotifyState(keys));

        void Evaluate(string id, string label, QuotaWindow? w)
        {
            if (QuotaPresenter.GetState(w, nowUtc) is not (WindowState.Fresh or WindowState.Aging)) return;

            var epoch = w!.ResetsAtUtc.ToUnixTimeSeconds();
            int? highest = null;
            var alreadySent = false;
            foreach (var t in sorted)
            {
                if (w.UsedPercentage < t) continue;
                highest = t;
                alreadySent = WasSent(keys, id, epoch, t);
                // Also recorded under the current reset time, so a reset time that keeps drifting stays matched.
                keys.Add(Key(id, epoch, t));
            }

            if (highest is { } h && !alreadySent)
                alerts.Add(new QuotaAlert(label, h, w.UsedPercentage, w.ResetsAtUtc));
        }
    }

    private static string Key(string id, long epoch, int threshold) =>
        string.Create(CultureInfo.InvariantCulture, $"{id}:{epoch}:{threshold}");

    /// <summary>Reset times this close are the same window, exactly as the Collector merges them.</summary>
    private static readonly long SameWindowToleranceSeconds = (long)SnapshotMerger.SameWindowTolerance.TotalSeconds;

    /// <summary>
    /// True when an alert for this window and threshold was already sent for a reset time within the
    /// same-window tolerance: Claude Code's resets_at can jitter by seconds between responses.
    /// </summary>
    private static bool WasSent(HashSet<string> keys, string id, long epoch, int threshold)
    {
        foreach (var key in keys)
        {
            if (TryParse(key, out var keyId, out var keyEpoch, out var keyThreshold)
                && keyId == id && keyThreshold == threshold
                && Math.Abs(keyEpoch - epoch) <= SameWindowToleranceSeconds)
            {
                return true;
            }
        }
        return false;
    }

    private static bool TryParse(string key, out string id, out long epoch, out int threshold)
    {
        var parts = key.Split(':');
        id = parts[0];
        epoch = 0;
        threshold = 0;
        return parts.Length == 3
            && long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out epoch)
            && int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out threshold);
    }

    /// <summary>True for keys whose window already reset, and for unparseable keys.</summary>
    private static bool IsPast(string key, DateTimeOffset nowUtc)
    {
        var parts = key.Split(':');
        return parts.Length != 3
            || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var epoch)
            || epoch < nowUtc.ToUnixTimeSeconds();
    }
}
