using System.Reflection;

namespace KhaiUSAGE.App.Shell;

/// <summary>Version and build identity of the running app.</summary>
public static class AppInfo
{
    private const int ShortShaLength = 7;

    private static readonly string? InformationalVersion =
        typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

    /// <summary>For example "1.0.0": the version without build metadata.</summary>
    public static string Version { get; } = PlainVersion(InformationalVersion);

    /// <summary>For example "1.0.0 (0123456)".</summary>
    public static string DisplayVersion { get; } = FormatVersion(InformationalVersion);

    /// <summary>Full commit SHA the build was made from, if the SDK recorded one.</summary>
    public static string? CommitSha { get; } = ExtractSha(InformationalVersion);

    public static string PlainVersion(string? informationalVersion)
    {
        if (string.IsNullOrWhiteSpace(informationalVersion)) return "unknown";
        var plus = informationalVersion.IndexOf('+');
        return plus < 0 ? informationalVersion : informationalVersion[..plus];
    }

    public static string FormatVersion(string? informationalVersion)
    {
        if (string.IsNullOrWhiteSpace(informationalVersion)) return "unknown";
        var plus = informationalVersion.IndexOf('+');
        if (plus < 0) return informationalVersion;
        var version = informationalVersion[..plus];
        var sha = informationalVersion[(plus + 1)..];
        if (sha.Length == 0) return version;
        return $"{version} ({(sha.Length > ShortShaLength ? sha[..ShortShaLength] : sha)})";
    }

    private static string? ExtractSha(string? informationalVersion)
    {
        if (informationalVersion is null) return null;
        var plus = informationalVersion.IndexOf('+');
        return plus >= 0 && plus + 1 < informationalVersion.Length ? informationalVersion[(plus + 1)..] : null;
    }
}
