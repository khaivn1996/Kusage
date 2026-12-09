using System.Text.Json.Serialization;

namespace KhaiUSAGE.Collector;

/// <summary>One quota window (5-hour or 7-day) as reported by Claude Code StatusLine.</summary>
/// <param name="UsedPercentage">Percentage used, 0-100.</param>
/// <param name="ResetsAtUtc">When the provider says the window resets.</param>
/// <param name="ReceivedAtUtc">
/// When the Collector received this value from Claude Code. This is NOT the time the
/// provider computed it: StatusLine repeats the value of the last API response.
/// </param>
internal sealed record QuotaWindow(double UsedPercentage, DateTimeOffset ResetsAtUtc, DateTimeOffset ReceivedAtUtc);

/// <summary>The local snapshot file (usage.json). Holds allowlisted quota fields only.</summary>
internal sealed record UsageSnapshot
{
    public const int CurrentSchemaVersion = 1;
    public const string StatusLineSource = "claude-code-statusline";

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public string Source { get; init; } = StatusLineSource;
    public DateTimeOffset UpdatedAtUtc { get; init; }
    public QuotaWindow? FiveHour { get; init; }
    public QuotaWindow? SevenDay { get; init; }
}

internal enum ParseStatus
{
    /// <summary>At least one valid quota window was found.</summary>
    Ok,
    /// <summary>Valid JSON, but no usable rate_limits (absent, null, or every window invalid).</summary>
    NoQuota,
    /// <summary>Input was empty, too large, or not valid JSON.</summary>
    InvalidInput,
}

internal sealed record ParseResult(ParseStatus Status, QuotaWindow? FiveHour, QuotaWindow? SevenDay)
{
    public static ParseResult Invalid { get; } = new(ParseStatus.InvalidInput, null, null);
    public static ParseResult NoQuota { get; } = new(ParseStatus.NoQuota, null, null);
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true)]
[JsonSerializable(typeof(UsageSnapshot))]
internal sealed partial class SnapshotJsonContext : JsonSerializerContext;
