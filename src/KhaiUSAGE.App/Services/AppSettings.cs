using System.Globalization;
using System.IO;
using KhaiUSAGE.Collector;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KhaiUSAGE.App.Services;

public enum ThemePreference { System, Light, Dark }

public sealed record AppSettings
{
    public int SchemaVersion { get; init; } = 1;
    public ThemePreference Theme { get; init; } = ThemePreference.System;
    public DisplayMode Display { get; init; } = DisplayMode.Used;
    public bool NotificationsEnabled { get; init; } = true;
    public int[] Thresholds { get; init; } = [80, 95, 100];
    // set (not init): the source-generated deserializer sets every init-only property, so a key missing from an older settings.json would become false.
    public bool ShowOnTaskbar { get; set; } = true;
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class AppSettingsJsonContext : JsonSerializerContext;

/// <summary>Persists user settings in settings.json with atomic writes.</summary>
public sealed class AppSettingsStore(string directory)
{
    public const string FileName = "settings.json";
    private const int CurrentSchemaVersion = 1;

    public string FilePath => Path.Combine(directory, FileName);

    public AppSettings Load()
    {
        try
        {
            using var stream = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var s = JsonSerializer.Deserialize(stream, AppSettingsJsonContext.Default.AppSettings);
            if (s is null || s.SchemaVersion != CurrentSchemaVersion
                || !Enum.IsDefined(s.Theme) || !Enum.IsDefined(s.Display))
                return new AppSettings();

            var thresholds = s.Thresholds is { } t && Thresholds.TryNormalize(t, out var n) ? n : new AppSettings().Thresholds;
            return s with { Thresholds = thresholds };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings s) =>
        AtomicFile.Write(FilePath, stream =>
            JsonSerializer.Serialize(stream, s with { SchemaVersion = CurrentSchemaVersion }, AppSettingsJsonContext.Default.AppSettings));
}

/// <summary>Parsing and formatting of alert thresholds (integers 1..100).</summary>
public static class Thresholds
{
    /// <summary>Accepts comma- and/or whitespace-separated integers; result is distinct and sorted.</summary>
    public static bool TryParse(string text, out int[] values)
    {
        values = [];
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Split([',', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var list = new List<int>(parts.Length);
        foreach (var p in parts)
        {
            if (!int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out var v)) return false;
            list.Add(v);
        }
        return TryNormalize(list, out values);
    }

    public static string Format(IEnumerable<int> values) =>
        string.Join(", ", values.Select(v => v.ToString(CultureInfo.InvariantCulture)));

    internal static bool TryNormalize(IEnumerable<int> input, out int[] values)
    {
        var arr = input.Distinct().Order().ToArray();
        if (arr.Length == 0 || arr[0] < 1 || arr[^1] > 100)
        {
            values = [];
            return false;
        }
        values = arr;
        return true;
    }
}
