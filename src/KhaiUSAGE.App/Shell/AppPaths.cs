using System.IO;
using KhaiUSAGE.App.Services;

namespace KhaiUSAGE.App.Shell;

/// <summary>Well-known locations of the running app and its data.</summary>
public static class AppPaths
{
    public static string DefaultDataDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KhaiUSAGE");

    /// <summary>%LOCALAPPDATA%\KhaiUSAGE, unless overridden at startup by <c>--data-dir</c>.</summary>
    public static string DataDirectory { get; private set; } = DefaultDataDirectory;

    /// <summary>True when <c>--data-dir</c> replaced the default data directory.</summary>
    public static bool IsDataDirectoryOverridden { get; private set; }

    /// <summary>Where Connect/Disconnect back up Claude Code's settings.json.</summary>
    public static string BackupDirectory => Path.Combine(DataDirectory, "backups");

    private static string? _claudeSettingsOverride;

    /// <summary>Claude Code's user settings.json, unless overridden at startup by <c>--claude-settings</c> (testing only).</summary>
    public static string ClaudeSettingsPath => _claudeSettingsOverride ?? ClaudeIntegration.DefaultSettingsPath();

    /// <summary>True when <c>--claude-settings</c> replaced Claude Code's real settings.json.</summary>
    public static bool IsClaudeSettingsOverridden => _claudeSettingsOverride is not null;

    public static string CollectorExe => Path.Combine(AppContext.BaseDirectory, "KhaiUSAGE.Collector.exe");

    /// <summary>The bundled Claude Code mod marketplace, next to the app (scripts/publish.ps1 copies it there).</summary>
    public static string ModMarketplaceDir => Path.Combine(AppContext.BaseDirectory, "mod");

    public static string AppExe => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "KhaiUSAGE.exe");

    /// <summary>True when running from a <c>bin\Debug\</c> or <c>bin\Release\</c> build folder.</summary>
    public static bool IsBuildOutput => IsBuildPath(AppContext.BaseDirectory);

    internal static bool IsBuildPath(string path) =>
        path.Contains(@"\bin\Debug\", StringComparison.OrdinalIgnoreCase)
        || path.Contains(@"\bin\Release\", StringComparison.OrdinalIgnoreCase);

    /// <summary>Applies command-line overrides. Called once at startup, before any path is used.</summary>
    internal static void Configure(AppOptions options)
    {
        if (options.DataDirectory is { } dir)
        {
            DataDirectory = Path.GetFullPath(dir);
            IsDataDirectoryOverridden = true;
        }

        if (options.ClaudeSettingsPath is { } claudeSettings)
            _claudeSettingsOverride = Path.GetFullPath(claudeSettings);
    }
}
