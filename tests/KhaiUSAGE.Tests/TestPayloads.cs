using System.Text;

namespace KhaiUSAGE.Tests;

/// <summary>Synthetic StatusLine payloads. No real data. "SECRET_*" markers must never reach disk.</summary>
internal static class TestPayloads
{
    // 2026-12-09T04:20:00Z and 2026-12-15T15:00:00Z
    public const long FiveHourResetEpoch = 1796790000;
    public const long SevenDayResetEpoch = 1797346800;

    public static readonly DateTimeOffset Now = new(2026, 12, 9, 0, 41, 43, TimeSpan.Zero);

    // 2026-12-09T09:20:00Z: the five-hour reset of the mod's buildPayload sample.
    public const long ModFiveHourResetEpoch = 1796808000;

    /// <summary>
    /// Exactly what mod/khaiusage-feed writes to the Collector's stdin for its sample
    /// (hooks/register.test.ts, PAYLOAD_A). Keep the two byte-identical.
    /// </summary>
    public const string ModPayloadSample =
        "{\"rate_limits\":{\"five_hour\":{\"used_percentage\":60,\"resets_at\":1796808000}," +
        "\"seven_day\":{\"used_percentage\":31,\"resets_at\":1797346800}}}";

    public const string SensitiveEnvelope =
        "\"cwd\":\"C:/SECRET_CWD\",\"session_id\":\"SECRET_SESSION\",\"transcript_path\":\"C:/SECRET_TRANSCRIPT.jsonl\"," +
        "\"version\":\"2.1.340\",\"workspace\":{\"current_dir\":\"C:/SECRET_WS\",\"repo\":{\"owner\":\"SECRET_OWNER\",\"name\":\"SECRET_REPO\"}}," +
        "\"cost\":{\"total_cost_usd\":1.23},\"model\":{\"id\":\"SECRET_MODEL\"}";

    public static string WithRateLimits(string rateLimitsJson) =>
        "{" + SensitiveEnvelope + ",\"rate_limits\":" + rateLimitsJson + "}";

    public static string Window(string used, string resetsAt) =>
        "{\"used_percentage\":" + used + ",\"resets_at\":" + resetsAt + "}";

    public static string Full(double fiveHourUsed = 10, double sevenDayUsed = 7,
        long fiveHourReset = FiveHourResetEpoch, long sevenDayReset = SevenDayResetEpoch) =>
        WithRateLimits("{\"five_hour\":" + Window(Num(fiveHourUsed), fiveHourReset.ToString()) +
                       ",\"seven_day\":" + Window(Num(sevenDayUsed), sevenDayReset.ToString()) + "}");

    public static string WithoutRateLimits => "{" + SensitiveEnvelope + "}";

    public static byte[] Bytes(string s) => Encoding.UTF8.GetBytes(s);

    private static string Num(double d) => d.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

internal sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "KhaiUSAGE.Tests", Guid.NewGuid().ToString("N"));

    public TempDir() => Directory.CreateDirectory(Path);

    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
