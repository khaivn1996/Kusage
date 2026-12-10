using System.IO;
using KhaiUSAGE.App.Services;
using Xunit;

namespace KhaiUSAGE.Tests;

public class AppSettingsTests
{
    private static readonly int[] DefaultThresholds = [80, 95, 100];

    [Fact]
    public void MissingFile_ReturnsDefaults()
    {
        using var dir = new TempDir();
        var s = new AppSettingsStore(dir.Path).Load();
        Assert.Equal(ThemePreference.System, s.Theme);
        Assert.Equal(DisplayMode.Used, s.Display);
        Assert.True(s.NotificationsEnabled);
        Assert.Equal(DefaultThresholds, s.Thresholds);
    }

    [Fact]
    public void CorruptFile_ReturnsDefaults()
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, "settings.json"), "{ not json");
        var s = new AppSettingsStore(dir.Path).Load();
        Assert.Equal(ThemePreference.System, s.Theme);
        Assert.Equal(DefaultThresholds, s.Thresholds);
    }

    [Fact]
    public void SaveLoad_RoundTrips()
    {
        using var dir = new TempDir();
        var store = new AppSettingsStore(Path.Combine(dir.Path, "sub"));
        store.Save(new AppSettings { Theme = ThemePreference.Dark, Display = DisplayMode.Remaining, NotificationsEnabled = false, Thresholds = [90, 70] });
        var s = store.Load();
        Assert.Equal(ThemePreference.Dark, s.Theme);
        Assert.Equal(DisplayMode.Remaining, s.Display);
        Assert.False(s.NotificationsEnabled);
        Assert.Equal(new[] { 70, 90 }, s.Thresholds);
        Assert.Contains("\"dark\"", File.ReadAllText(store.FilePath), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SaveTwice_Overwrites()
    {
        using var dir = new TempDir();
        var store = new AppSettingsStore(dir.Path);
        store.Save(new AppSettings { Theme = ThemePreference.Dark });
        store.Save(new AppSettings { Theme = ThemePreference.Light });
        Assert.Equal(ThemePreference.Light, store.Load().Theme);
    }

    [Theory]
    [InlineData("[0, 150]")]
    [InlineData("[]")]
    [InlineData("[80, 101]")]
    public void InvalidThresholdsInFile_FallBackToDefault(string json)
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, "settings.json"),
            "{\"schemaVersion\":1,\"theme\":\"dark\",\"display\":\"remaining\",\"notificationsEnabled\":false,\"thresholds\":" + json + "}");
        var s = new AppSettingsStore(dir.Path).Load();
        Assert.Equal(DefaultThresholds, s.Thresholds);
        Assert.Equal(ThemePreference.Dark, s.Theme);
        Assert.Equal(DisplayMode.Remaining, s.Display);
        Assert.False(s.NotificationsEnabled);
    }

    [Theory]
    [InlineData("{\"schemaVersion\":2,\"theme\":\"dark\",\"thresholds\":[70]}")]
    [InlineData("{\"schemaVersion\":1,\"theme\":\"purple\",\"thresholds\":[70]}")]
    public void UnknownEnumOrSchema_FallsBackToAllDefaults(string json)
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, "settings.json"), json);
        var s = new AppSettingsStore(dir.Path).Load();
        Assert.Equal(ThemePreference.System, s.Theme);
        Assert.Equal(DefaultThresholds, s.Thresholds);
    }

    [Fact]
    public void ThresholdsInFile_AreNormalized()
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, "settings.json"), "{\"schemaVersion\":1,\"thresholds\":[95,80,80]}");
        Assert.Equal(new[] { 80, 95 }, new AppSettingsStore(dir.Path).Load().Thresholds);
    }

    [Theory]
    [InlineData("80, 95, 100", new[] { 80, 95, 100 })]
    [InlineData("95,80", new[] { 80, 95 })]
    [InlineData("80,80", new[] { 80 })]
    [InlineData("  80  95 ,100 ", new[] { 80, 95, 100 })]
    public void TryParse_Valid(string text, int[] expected)
    {
        Assert.True(Thresholds.TryParse(text, out var values));
        Assert.Equal(expected, values);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("101")]
    [InlineData("80, x")]
    public void TryParse_Invalid(string text)
    {
        Assert.False(Thresholds.TryParse(text, out var values));
        Assert.Empty(values);
    }

    [Fact]
    public void Format_JoinsWithCommaSpace() =>
        Assert.Equal("80, 95, 100", Thresholds.Format([80, 95, 100]));

    [Fact]
    public void ShowOnTaskbar_DefaultsTrue_WhenMissingFromFile()
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, "settings.json"), "{ \"schemaVersion\": 1, \"theme\": \"dark\" }");
        var s = new AppSettingsStore(dir.Path).Load();
        Assert.True(s.ShowOnTaskbar);
        Assert.Equal(ThemePreference.Dark, s.Theme);
    }

    [Fact]
    public void Load_EmptyObject_ReturnsDefaults()
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, "settings.json"), "{}");
        var s = new AppSettingsStore(dir.Path).Load();
        var d = new AppSettings();
        Assert.Equal(d.SchemaVersion, s.SchemaVersion);
        Assert.Equal(d.Theme, s.Theme);
        Assert.Equal(d.Display, s.Display);
        Assert.Equal(d.NotificationsEnabled, s.NotificationsEnabled);
        Assert.Equal(d.Thresholds, s.Thresholds);
        Assert.Equal(d.ShowOnTaskbar, s.ShowOnTaskbar);
    }

    [Theory]
    [InlineData("theme")]
    [InlineData("display")]
    [InlineData("notificationsEnabled")]
    [InlineData("thresholds")]
    [InlineData("showOnTaskbar")]
    public void Load_MissingKey_UsesDefault(string missing)
    {
        var fields = new Dictionary<string, string>
        {
            ["theme"] = "\"dark\"",
            ["display"] = "\"remaining\"",
            ["notificationsEnabled"] = "false",
            ["thresholds"] = "[70,90]",
            ["showOnTaskbar"] = "false",
        };
        fields.Remove(missing);
        var json = "{\"schemaVersion\":1," + string.Join(",", fields.Select(kv => $"\"{kv.Key}\":{kv.Value}")) + "}";
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, "settings.json"), json);

        var s = new AppSettingsStore(dir.Path).Load();
        var d = new AppSettings();
        Assert.Equal(missing == "theme" ? d.Theme : ThemePreference.Dark, s.Theme);
        Assert.Equal(missing == "display" ? d.Display : DisplayMode.Remaining, s.Display);
        Assert.Equal(missing == "notificationsEnabled" ? d.NotificationsEnabled : false, s.NotificationsEnabled);
        Assert.Equal(missing == "thresholds" ? d.Thresholds : new[] { 70, 90 }, s.Thresholds);
        Assert.Equal(missing == "showOnTaskbar" ? d.ShowOnTaskbar : false, s.ShowOnTaskbar);
    }

    [Fact]
    public void Load_UnknownKeys_Ignored()
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, "settings.json"),
            "{\"schemaVersion\":1,\"theme\":\"dark\",\"futureKey\":{\"a\":1},\"another\":[1,2]}");
        var s = new AppSettingsStore(dir.Path).Load();
        Assert.Equal(ThemePreference.Dark, s.Theme);
        Assert.True(s.NotificationsEnabled);
    }

    [Fact]
    public void Load_NullThresholds_UsesDefault()
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, "settings.json"),
            "{\"schemaVersion\":1,\"theme\":\"dark\",\"thresholds\":null}");
        var s = new AppSettingsStore(dir.Path).Load();
        Assert.Equal(DefaultThresholds, s.Thresholds);
        Assert.Equal(ThemePreference.Dark, s.Theme);
    }

    [Fact]
    public void ShowOnTaskbar_False_RoundTrips()
    {
        using var dir = new TempDir();
        var store = new AppSettingsStore(dir.Path);
        store.Save(new AppSettings { ShowOnTaskbar = false });
        Assert.False(store.Load().ShowOnTaskbar);
    }
}
