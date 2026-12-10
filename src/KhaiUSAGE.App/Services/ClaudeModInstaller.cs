using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace KhaiUSAGE.App.Services;

public enum ModState { ClaudeNotFound, TooOld, ModFilesMissing, NotInstalled, Installed, InstalledElsewhere, Disabled, Unknown }

public sealed record ModStatus(ModState State, string? ClaudeVersion, string? InstalledFrom, string? Detail);

/// <summary>
/// Installs/inspects/removes the KhaiUSAGE Claude Code mod exclusively through the official <c>claude plugin …</c>
/// CLI. Never edits Claude's configuration files. Every command has a timeout and a failed command is never
/// reported as success.
/// </summary>
public sealed partial class ClaudeModInstaller(ICommandRunner runner, string? claudePath, string bundledMarketplaceDir)
{
    public const string PluginName = "khaiusage-feed";
    public const string PluginId = "khaiusage-feed@khaiusage";
    public const string MarketplaceName = "khaiusage";
    public static readonly Version MinVersion = new(2, 1, 286);

    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan VersionTimeout = TimeSpan.FromSeconds(15);
    private const int MaxExcerpt = 300;

    [GeneratedRegex(@"\d+\.\d+\.\d+")]
    private static partial Regex VersionRegex();

    // ---- Status ----

    /// <summary>The Claude Code executable in use (null when none was found).</summary>
    public string? ClaudePath => claudePath;

    public ModStatus GetStatus()
    {
        var pre = Preflight(out var version);
        if (pre is not null) return pre;

        var found = FindPlugin(out var listError);
        if (listError is not null) return Unknown(version, listError);
        if (found is not { } p) return new ModStatus(ModState.NotInstalled, version, null, null);

        var from = GetString(p, "readFromFolder");
        if (from is null)
        {
            // Older CLI builds: fall back to the marketplace's own source directory.
            if (FindMarketplace().Path is { } m) from = Path.Combine(m, PluginName);
        }

        var enabled = !(p.TryGetProperty("enabled", out var en) && en.ValueKind == JsonValueKind.False);
        var here = from is not null && SamePath(from, Path.Combine(bundledMarketplaceDir, PluginName));
        if (!here) return new ModStatus(ModState.InstalledElsewhere, version, from, null);
        return new ModStatus(enabled ? ModState.Installed : ModState.Disabled, version, from, null);
    }

    // ---- Actions ----

    public IntegrationResult Install()
    {
        if (PreflightFailure() is { } f) return f;
        return InstallCore();
    }

    public IntegrationResult Reinstall()
    {
        if (PreflightFailure() is { } f) return f;
        var un = UninstallPlugin();
        if (!un.Success) return un;
        return InstallCore();
    }

    public IntegrationResult Enable()
    {
        if (claudePath is null) return Fail("Claude Code CLI was not found.");
        return Step("Enable", ["plugin", "enable", PluginId, "--scope", "user", "--json"],"The KhaiUSAGE mod is enabled.");
    }

    public IntegrationResult Remove()
    {
        if (claudePath is null) return Fail("Claude Code CLI was not found.");
        var found = FindPlugin(out var listError);
        if (listError is not null) return Fail(listError);
        var alreadyGone = found is null;
        if (!alreadyGone)
        {
            var un = UninstallPlugin();
            if (!un.Success) return un;
        }

        var lookup = FindMarketplace();
        if (lookup.Error is { } lerr)
            return Fail($"The mod plugin was {(alreadyGone ? "already uninstalled" : "uninstalled")}, but the marketplace could not be checked, so it was left in place. {lerr}");

        var removedMarketplace = false;
        if (lookup.Path is { } mp && IsOwnMarketplace(mp))
        {
            var rm = Step("Remove marketplace", ["plugin", "marketplace", "remove", MarketplaceName], "");
            if (!rm.Success) return rm;
            removedMarketplace = true;
        }

        if (alreadyGone)
            return new IntegrationResult(true, removedMarketplace
                ? "The mod plugin was already uninstalled; the KhaiUSAGE marketplace was removed."
                : "The mod plugin was already uninstalled.", null);
        return new IntegrationResult(true, "The KhaiUSAGE mod was removed.", null);
    }

    // ---- Internals ----

    private IntegrationResult InstallCore()
    {
        var lookup = FindMarketplace();
        if (lookup.Error is { } lookupError) return Fail(lookupError);
        var mp = lookup.Path;
        var sameDir = mp is not null && SamePath(mp, bundledMarketplaceDir);
        if (mp is not null && !sameDir)
        {
            if (!IsOwnMarketplace(mp))
                return Fail($"A marketplace named '{MarketplaceName}' is already registered from {mp} and is not a KhaiUSAGE one, so it was left alone. Remove or rename it with 'claude plugin marketplace remove {MarketplaceName}', then install again.");
            var rm = Step("Remove old marketplace", ["plugin", "marketplace", "remove", MarketplaceName], "");
            if (!rm.Success) return rm;
        }

        if (!sameDir)
        {
            var add = Step("Add marketplace", ["plugin", "marketplace", "add", bundledMarketplaceDir], "");
            if (!add.Success) return add;
        }

        return Step("Install", ["plugin", "install", PluginId, "--scope", "user", "--json"],
            "The KhaiUSAGE mod is installed.");
    }

    private IntegrationResult UninstallPlugin() =>
        Step("Uninstall", ["plugin", "uninstall", PluginId, "--scope", "user", "--json"], "");

    private IntegrationResult Step(string label, string[] args, string successMessage)
    {
        var r = Run(args);
        return Failure(r, label) is { } err ? Fail(err) : new IntegrationResult(true, successMessage, null);
    }

    /// <summary>Returns a failure result if the CLI is missing, too old or the mod files are not present.</summary>
    private IntegrationResult? PreflightFailure()
    {
        var pre = Preflight(out _);
        if (pre is null) return null;
        return Fail(pre.State switch
        {
            ModState.ClaudeNotFound => "Claude Code CLI was not found.",
            ModState.TooOld => $"Claude Code {pre.ClaudeVersion} is too old; mods need {MinVersion} or newer.",
            ModState.ModFilesMissing => "The mod files are missing next to the app (run scripts\\publish.ps1).",
            _ => pre.Detail ?? "Could not talk to the Claude Code CLI.",
        });
    }

    /// <summary>Null when the CLI is usable and the bundled mod exists; otherwise the blocking status.</summary>
    private ModStatus? Preflight(out string? version)
    {
        version = null;
        if (claudePath is null) return new ModStatus(ModState.ClaudeNotFound, null, null, null);

        var v = Run(["--version"], VersionTimeout);
        if (Failure(v, "claude --version") is { } verr) return Unknown(null, verr);
        var m = VersionRegex().Match(v.StdOut);
        if (!m.Success || !Version.TryParse(m.Value, out var parsed))
            return Unknown(null, "Could not read the Claude Code version.");
        version = m.Value;

        if (parsed < MinVersion)
            return new ModStatus(ModState.TooOld, version, null, $"Mods need Claude Code {MinVersion} or newer.");
        if (!File.Exists(Path.Combine(bundledMarketplaceDir, ".claude-plugin", "marketplace.json")))
            return new ModStatus(ModState.ModFilesMissing, version, null, null);
        return null;
    }

    private sealed record MarketplaceLookup(string? Path, string? Error);

    /// <summary>
    /// Reads <c>claude plugin list --json</c> and returns our plugin's entry (null = not installed).
    /// <paramref name="error"/> is set (and null returned) when the command failed, timed out or returned non-JSON.
    /// </summary>
    private JsonElement? FindPlugin(out string? error)
    {
        error = null;
        var list = Run(["plugin", "list", "--json"]);
        if (Failure(list, "plugin list") is { } listError) { error = listError; return null; }
        try
        {
            using var doc = JsonDocument.Parse(list.StdOut);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                error = "Unexpected output from 'claude plugin list --json'.";
                return null;
            }
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object && GetString(item, "id") == PluginId) return item.Clone();
            }
            return null;
        }
        catch (JsonException)
        {
            error = "Could not parse the output of 'claude plugin list --json'.";
            return null;
        }
    }

    /// <summary>Directory of the registered <c>khaiusage</c> marketplace; Path null when absent, Error set when the lookup itself failed.</summary>
    private MarketplaceLookup FindMarketplace()
    {
        var r = Run(["plugin", "marketplace", "list", "--json"]);
        if (Failure(r, "marketplace list") is { } err) return new MarketplaceLookup(null, err);
        try
        {
            using var doc = JsonDocument.Parse(r.StdOut);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return new MarketplaceLookup(null, "Unexpected output from 'claude plugin marketplace list --json'.");
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object || GetString(item, "name") != MarketplaceName) continue;
                return new MarketplaceLookup(GetString(item, "path") ?? GetString(item, "installLocation"), null);
            }
            return new MarketplaceLookup(null, null);
        }
        catch (JsonException) { return new MarketplaceLookup(null, "Could not parse the output of 'claude plugin marketplace list --json'."); }
    }

    /// <summary>True only for a KhaiUSAGE-shipped marketplace: dir named "mod" whose marketplace.json lists the plugin.</summary>
    private static bool IsOwnMarketplace(string dir)
    {
        try
        {
            var trimmed = dir.TrimEnd('\\', '/');
            if (!trimmed.EndsWith(@"\mod", StringComparison.OrdinalIgnoreCase) &&
                !trimmed.EndsWith("/mod", StringComparison.OrdinalIgnoreCase)) return false;
            var file = Path.Combine(dir, ".claude-plugin", "marketplace.json");
            if (!File.Exists(file)) return false;
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            if (!doc.RootElement.TryGetProperty("plugins", out var plugins) || plugins.ValueKind != JsonValueKind.Array) return false;
            foreach (var p in plugins.EnumerateArray())
                if (p.ValueKind == JsonValueKind.Object && GetString(p, "name") == PluginName) return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException) { }
        return false;
    }

    private CommandResult Run(IReadOnlyList<string> args, TimeSpan? timeout = null) =>
        runner.Run(claudePath!, args, timeout ?? CommandTimeout);

    /// <summary>Null on success; otherwise a user-facing description of the failure.</summary>
    private static string? Failure(CommandResult r, string label)
    {
        if (r.TimedOut) return $"'{label}' timed out.";
        if (r.ExitCode == 0) return null;
        var excerpt = Excerpt(string.IsNullOrWhiteSpace(r.StdErr) ? r.StdOut : r.StdErr);
        return excerpt.Length == 0 ? $"'{label}' failed (exit code {r.ExitCode})." : $"'{label}' failed: {excerpt}";
    }

    private static string Excerpt(string text)
    {
        var sb = new StringBuilder(text.Length);
        var space = false;
        foreach (var ch in text.Trim())
        {
            if (char.IsWhiteSpace(ch) || char.IsControl(ch)) { space = true; continue; }
            if (space && sb.Length > 0) sb.Append(' ');
            space = false;
            sb.Append(ch);
        }
        return sb.Length <= MaxExcerpt ? sb.ToString() : sb.ToString(0, MaxExcerpt) + "…";
    }

    private static IntegrationResult Fail(string message) => new(false, message, null);

    private static ModStatus Unknown(string? version, string detail) => new(ModState.Unknown, version, null, detail);

    private static string? GetString(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool SamePath(string a, string b)
    {
        try
        {
            return string.Equals(
                Path.GetFullPath(a).TrimEnd('\\', '/'),
                Path.GetFullPath(b).TrimEnd('\\', '/'),
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }
}
