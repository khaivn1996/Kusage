using System.Globalization;
using KhaiUSAGE.Collector;

namespace KhaiUSAGE.App.Services;

public enum WindowState { NotAvailable, WaitingForUpdate, Stale, Aging, Fresh }

public enum Severity { Normal, Moderate, High, Critical, Inactive }

public enum DisplayMode { Used, Remaining }

public sealed record WindowView(
    WindowState State,
    double? UsedPercentage,
    Severity Severity,
    string ValueText,
    string SecondaryText,
    string ResetText,
    string? ReceivedText,
    double BarFraction);

/// <summary>Pure presentation logic: turns a quota window into display state and text.</summary>
public static class QuotaPresenter
{
    public static readonly TimeSpan AgingAfter = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(15);

    public static WindowState GetState(QuotaWindow? w, DateTimeOffset nowUtc)
    {
        if (w is null) return WindowState.NotAvailable;
        if (w.ResetsAtUtc <= nowUtc) return WindowState.WaitingForUpdate;
        var age = nowUtc - w.ReceivedAtUtc;
        if (age > StaleAfter) return WindowState.Stale;
        if (age > AgingAfter) return WindowState.Aging;
        return WindowState.Fresh;
    }

    public static Severity GetSeverity(double used) => used switch
    {
        < 60 => Severity.Normal,
        < 80 => Severity.Moderate,
        < 95 => Severity.High,
        _ => Severity.Critical,
    };

    public static string FormatReset(DateTimeOffset resetsAtUtc, DateTimeOffset nowUtc, TimeZoneInfo tz)
    {
        var diff = resetsAtUtc - nowUtc;
        if (diff <= TimeSpan.Zero) return "Waiting for update";
        if (diff < TimeSpan.FromMinutes(1)) return "Resets in <1m";
        if (diff < TimeSpan.FromHours(24))
        {
            var hours = (int)diff.TotalHours;
            var minutes = diff.Minutes;
            return hours > 0 ? $"Resets in {hours}h {minutes}m" : $"Resets in {minutes}m";
        }
        var local = TimeZoneInfo.ConvertTime(resetsAtUtc, tz);
        return "Resets " + local.ToString("ddd HH:mm", CultureInfo.InvariantCulture);
    }

    public static WindowView Present(QuotaWindow? w, DisplayMode mode, DateTimeOffset nowUtc, TimeZoneInfo tz)
    {
        var state = GetState(w, nowUtc);
        if (w is null)
            return new WindowView(state, null, Severity.Inactive, "N/A", "", "", null, 0);

        var used = Math.Clamp(w.UsedPercentage, 0, 100);
        var remaining = 100 - used;
        var shown = mode == DisplayMode.Used ? used : remaining;
        var other = mode == DisplayMode.Used ? remaining : used;
        var otherLabel = mode == DisplayMode.Used ? "remaining" : "used";

        var severity = state is WindowState.Stale or WindowState.WaitingForUpdate
            ? Severity.Inactive
            : GetSeverity(used);

        var resetText = state == WindowState.WaitingForUpdate
            ? "Waiting for update"
            : FormatReset(w.ResetsAtUtc, nowUtc, tz);

        string? received = state is WindowState.Aging or WindowState.Stale
            ? "Last received " + TimeZoneInfo.ConvertTime(w.ReceivedAtUtc, tz).ToString("HH:mm", CultureInfo.InvariantCulture)
            : null;

        return new WindowView(
            state,
            used,
            severity,
            Percent(shown),
            $"{Percent(other)} {otherLabel}",
            resetText,
            received,
            shown / 100.0);
    }

    public static string ColorHex(Severity s) => s switch
    {
        Severity.Normal => "#22A06B",
        Severity.Moderate => "#DBB044",
        Severity.High => "#EF893E",
        Severity.Critical => "#DF4848",
        _ => "#8A8F98",
    };

    private static string Percent(double v) =>
        Math.Round(v, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture) + "%";
}
