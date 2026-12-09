using System.Text.Json;

namespace KhaiUSAGE.Collector;

/// <summary>
/// Extracts the allowlisted quota fields from the Claude Code StatusLine JSON.
/// Every other field (paths, repo, session, cost, model...) is ignored and never copied.
/// </summary>
internal static class StatusLineParser
{
    // Accept reset times between 2020-01-01 and 2100-01-01 (Unix epoch seconds).
    private const long MinResetEpoch = 1_577_836_800;
    private const long MaxResetEpoch = 4_102_444_800;

    private static readonly JsonDocumentOptions Options = new() { MaxDepth = 64 };

    private static ReadOnlySpan<byte> Utf8Bom => [0xEF, 0xBB, 0xBF];

    public static ParseResult Parse(ReadOnlySpan<byte> utf8Json, DateTimeOffset receivedAtUtc)
    {
        // Some Windows shells (e.g. Windows PowerShell 5.1) prefix stdin with a UTF-8 BOM.
        if (utf8Json.StartsWith(Utf8Bom)) utf8Json = utf8Json[Utf8Bom.Length..];

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(utf8Json.ToArray(), Options);
        }
        catch (JsonException)
        {
            return ParseResult.Invalid;
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return ParseResult.Invalid;

            if (!root.TryGetProperty("rate_limits", out var rateLimits) || rateLimits.ValueKind != JsonValueKind.Object)
                return ParseResult.NoQuota;

            var fiveHour = ReadWindow(rateLimits, "five_hour", receivedAtUtc);
            var sevenDay = ReadWindow(rateLimits, "seven_day", receivedAtUtc);

            return fiveHour is null && sevenDay is null
                ? ParseResult.NoQuota
                : new ParseResult(ParseStatus.Ok, fiveHour, sevenDay);
        }
    }

    private static QuotaWindow? ReadWindow(JsonElement rateLimits, string name, DateTimeOffset receivedAtUtc)
    {
        if (!rateLimits.TryGetProperty(name, out var window) || window.ValueKind != JsonValueKind.Object) return null;

        if (!window.TryGetProperty("used_percentage", out var usedEl)
            || usedEl.ValueKind != JsonValueKind.Number
            || !usedEl.TryGetDouble(out var used)
            || !double.IsFinite(used)
            || used is < 0 or > 100)
            return null;

        if (!window.TryGetProperty("resets_at", out var resetEl)
            || resetEl.ValueKind != JsonValueKind.Number
            || !resetEl.TryGetDouble(out var resetRaw)
            || !double.IsFinite(resetRaw))
            return null;

        var resetEpoch = Math.Floor(resetRaw);
        if (resetEpoch is < MinResetEpoch or > MaxResetEpoch) return null;

        return new QuotaWindow(used, DateTimeOffset.FromUnixTimeSeconds((long)resetEpoch), receivedAtUtc);
    }
}
