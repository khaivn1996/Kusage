using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using KhaiUSAGE.App.Shell;
using KhaiUSAGE.Collector;

namespace KhaiUSAGE.App.Services;

public enum SetupOutcome { Ok, Skipped, Failed }

/// <summary>How a setup run may touch the machine (see <see cref="SetupRunner.ModeFor"/>).</summary>
public readonly record struct SetupMode(bool TestMode, bool StatusLineWritable, bool MarkerWritable);

public sealed record SetupStep(string Name, SetupOutcome Outcome, string Message);

/// <summary>Result of <c>--install</c>/<c>--uninstall</c>, written as JSON for the setup scripts (the exe has no console).</summary>
public sealed record SetupReport(string Action, string Version, IReadOnlyList<SetupStep> Steps)
{
    /// <summary>0 when no step failed, 2 when at least one did (1 is reserved for a crash).</summary>
    public int ExitCode => Steps.Any(s => s.Outcome == SetupOutcome.Failed) ? 2 : 0;
}

/// <summary>Contents of <see cref="SetupRunner.MarkerFileName"/>: written by every <c>--install</c>.</summary>
/// <param name="ModConfigured">
/// True once a setup run found the mod set up in Claude Code (installed by it, or already there); it then stays true,
/// so a mod the user removed later is not installed again. False while Claude Code was missing, too old or the
/// install failed: the next setup run tries again. Null in markers written before this field (read as true).
/// </param>
internal sealed record InstallMarker(string Version, DateTimeOffset LastInstallUtc, bool? ModConfigured = null);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(SetupReport))]
[JsonSerializable(typeof(InstallMarker))]
internal sealed partial class SetupJsonContext : JsonSerializerContext;

public static class SetupReportJson
{
    public static string Serialize(SetupReport report) =>
        JsonSerializer.Serialize(report, SetupJsonContext.Default.SetupReport);

    /// <summary>Writes the report atomically (UTF-8 JSON, no BOM).</summary>
    public static void Write(string path, SetupReport report) =>
        AtomicFile.Write(path, stream => JsonSerializer.Serialize(stream, report, SetupJsonContext.Default.SetupReport));
}

// ---- Thin seams over the real services (faked in tests) ----

public interface IModOps
{
    ModStatus GetStatus();
    IntegrationResult Install();
    IntegrationResult Remove();

    /// <summary>Which Claude Code is used, e.g. "Claude Code CLI"; null when unknown or none was found.</summary>
    string? ClaudeSource => null;
}

public interface IAutoStartOps
{
    string? RegisteredCommand();
    void Enable(string exePath);
    void Disable();
}

public interface IStatusLineOps
{
    IntegrationState GetState();
    IntegrationResult Disconnect(DateTimeOffset now);
}

public sealed class ModOps(ClaudeModInstaller installer) : IModOps
{
    public ModStatus GetStatus() => installer.GetStatus();
    public IntegrationResult Install() => installer.Install();
    public IntegrationResult Remove() => installer.Remove();

    public string? ClaudeSource => installer.ClaudePath is not { } path
        ? null
        : ClaudeCliLocator.IsDesktopBundled(path, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData))
            ? "bundled with Claude Desktop"
            : "Claude Code CLI";
}

public sealed class AutoStartOps(AutoStart autoStart) : IAutoStartOps
{
    public string? RegisteredCommand() => autoStart.RegisteredCommand();
    public void Enable(string exePath) => autoStart.Enable(exePath);
    public void Disable() => autoStart.Disable();
}

public sealed class StatusLineOps(ClaudeIntegration integration) : IStatusLineOps
{
    public IntegrationState GetState() => integration.GetState();
    public IntegrationResult Disconnect(DateTimeOffset now) => integration.Disconnect(now);
}

/// <summary>
/// The headless <c>--install</c>/<c>--uninstall</c> steps (spec §7.2, §8a). A first install (no marker in the data
/// directory) installs the mod and turns on start with Windows; an upgrade keeps the user's earlier choices. The mod
/// is also installed on a later run while no earlier run managed to set it up (marker <c>modConfigured</c> false).
/// <c>--install</c> never edits Claude's settings.json; <c>--uninstall</c> removes only what KhaiUSAGE added.
/// In test mode (<c>--data-dir</c> or <c>--claude-settings</c>) the mod and the HKCU Run value are never touched.
/// Every step runs even when an earlier one failed; an exception inside a step is reported as that step's failure.
/// </summary>
/// <param name="statusLineWritable">
/// False when Claude's real settings.json must not be changed (a <c>--data-dir</c> run without
/// <c>--claude-settings</c>, like the Settings window): <c>--uninstall</c> then only reports the old statusLine.
/// </param>
/// <param name="markerWritable">
/// False when the marker would land in the real data directory during a test run (<c>--claude-settings</c> without
/// <c>--data-dir</c>): the marker is then read but never written or deleted.
/// </param>
public sealed class SetupRunner(
    IModOps mod,
    IAutoStartOps autoStart,
    IStatusLineOps statusLine,
    string markerPath,
    string exePath,
    bool testMode,
    Func<DateTimeOffset> now,
    bool statusLineWritable = true,
    bool markerWritable = true)
{
    /// <summary>
    /// Test mode when either path is overridden. Claude's settings.json is changed only when it is not the real one
    /// reached from a <c>--data-dir</c> run (same rule as the Settings window); the marker is written only to a
    /// data directory that is not the real one while testing.
    /// </summary>
    public static SetupMode ModeFor(bool dataDirOverridden, bool claudeSettingsOverridden) =>
        new(TestMode: dataDirOverridden || claudeSettingsOverridden,
            StatusLineWritable: !dataDirOverridden || claudeSettingsOverridden,
            MarkerWritable: dataDirOverridden || !claudeSettingsOverridden);

    public const string MarkerFileName = "install-marker.json";

    public const string ModStep = "mod";
    public const string AutoStartStep = "autostart";
    public const string StatusLineStep = "statusline";
    public const string MarkerStep = "marker";

    private const string TestModeMessage = "test mode";
    private const string InstallModHint = "KhaiUSAGE Settings → Claude Code → Install mod";
    private const string ClaudeMissingHint =
        "open Claude Desktop → Code tab once (it downloads Claude Code), then run setup again or use " + InstallModHint;

    public SetupReport Install()
    {
        var marker = ReadMarker(out var first);
        // An old marker without the field, or one that cannot be read, counts as "set up before" (no reinstall).
        var modConfigured = !first && (marker?.ModConfigured ?? true);
        var modPresent = false;
        return new SetupReport("install", AppInfo.Version,
        [
            Run(ModStep, () =>
            {
                var (step, present) = InstallMod(allowInstall: first || !modConfigured);
                modPresent = present;
                return step;
            }),
            Run(AutoStartStep, () => InstallAutoStart(first)),
            Run(StatusLineStep, CheckStatusLine),
            Run(MarkerStep, () => WriteMarker(modConfigured || modPresent)),
        ]);
    }

    public SetupReport Uninstall() =>
        new("uninstall", AppInfo.Version,
        [
            Run(ModStep, RemoveMod),
            Run(StatusLineStep, DisconnectStatusLine),
            Run(AutoStartStep, DisableAutoStart),
            Run(MarkerStep, DeleteMarker),
        ]);

    // ---- Install ----

    /// <summary>The step, and whether the mod is now set up in Claude Code (in any form: on, off or another copy).</summary>
    private (SetupStep Step, bool Present) InstallMod(bool allowInstall)
    {
        if (testMode) return (new(ModStep, SetupOutcome.Skipped, TestModeMessage), false);

        var status = mod.GetStatus();
        switch (status.State)
        {
            case ModState.NotInstalled when allowInstall:
                var step = FromResult(ModStep, mod.Install(), status);
                return (step, step.Outcome == SetupOutcome.Ok);
            case ModState.NotInstalled:
                return (new(ModStep, SetupOutcome.Skipped, "removed earlier; to add it again use " + InstallModHint), false);
            case ModState.Installed:
                return (new(ModStep, SetupOutcome.Ok, "up to date (read in place)" + Using(status)), true);
            case ModState.Disabled:
                return (new(ModStep, SetupOutcome.Skipped, "kept disabled" + Using(status)), true);
            case ModState.InstalledElsewhere:
                return (new(ModStep, SetupOutcome.Skipped,
                    $"installed from another folder ({status.InstalledFrom ?? "unknown"}); left unchanged"), true);
            case ModState.ClaudeNotFound:
                return (new(ModStep, SetupOutcome.Skipped, NotFoundMessage()), false);
            case ModState.TooOld:
                return (new(ModStep, SetupOutcome.Skipped, TooOldMessage(status)), false);
            case ModState.ModFilesMissing:
                return (new(ModStep, SetupOutcome.Failed, status.Detail ?? "the mod files are missing next to the app"), false);
            default:
                return (new(ModStep, SetupOutcome.Failed, status.Detail ?? "could not read the mod status from Claude Code"), false);
        }
    }

    private SetupStep InstallAutoStart(bool first)
    {
        if (testMode) return new(AutoStartStep, SetupOutcome.Skipped, TestModeMessage);
        if (!first && autoStart.RegisteredCommand() is null)
            return new(AutoStartStep, SetupOutcome.Skipped, "was off; kept off");
        autoStart.Enable(exePath);
        return new(AutoStartStep, SetupOutcome.Ok, "starts with Windows");
    }

    /// <summary>Read-only: <c>--install</c> never edits Claude's settings.json (spec §8a).</summary>
    private SetupStep CheckStatusLine() => statusLine.GetState() switch
    {
        IntegrationState.Connected => new(StatusLineStep, SetupOutcome.Skipped,
            "old KhaiUSAGE statusLine still set; open KhaiUSAGE Settings → Claude Code → Disconnect"),
        IntegrationState.ConnectedElsewhere => new(StatusLineStep, SetupOutcome.Ok,
            "none for this copy (a statusLine of another KhaiUSAGE copy is set; left unchanged)"),
        IntegrationState.Invalid => new(StatusLineStep, SetupOutcome.Ok,
            "not checked (Claude's settings.json could not be read)"),
        _ => new(StatusLineStep, SetupOutcome.Ok, "none"),
    };

    /// <summary>The marker, or null when it is absent (<paramref name="first"/>) or cannot be read.</summary>
    private InstallMarker? ReadMarker(out bool first)
    {
        first = !File.Exists(markerPath);
        if (first) return null;
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(markerPath), SetupJsonContext.Default.InstallMarker);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    private SetupStep WriteMarker(bool modConfigured)
    {
        if (!markerWritable) return new(MarkerStep, SetupOutcome.Skipped, TestModeMessage);
        var marker = new InstallMarker(AppInfo.Version, now().ToUniversalTime(), modConfigured);
        AtomicFile.Write(markerPath, stream => JsonSerializer.Serialize(stream, marker, SetupJsonContext.Default.InstallMarker));
        return new(MarkerStep, SetupOutcome.Ok, "written");
    }

    // ---- Uninstall ----

    private SetupStep RemoveMod()
    {
        if (testMode) return new(ModStep, SetupOutcome.Skipped, TestModeMessage);

        var status = mod.GetStatus();
        return status.State switch
        {
            ModState.ClaudeNotFound => new(ModStep, SetupOutcome.Skipped,
                "Claude Code was not found, so the mod could not be checked; if it is still listed, remove it with " +
                $"'claude plugin uninstall {ClaudeModInstaller.PluginId}' and 'claude plugin marketplace remove {ClaudeModInstaller.MarketplaceName}'"),
            ModState.InstalledElsewhere => new(ModStep, SetupOutcome.Skipped,
                $"installed from another folder ({status.InstalledFrom ?? "unknown"}); left unchanged"),
            ModState.NotInstalled => new(ModStep, SetupOutcome.Ok, "not installed"),
            _ => FromResult(ModStep, mod.Remove(), status),
        };
    }

    private SetupStep DisconnectStatusLine()
    {
        var state = statusLine.GetState();
        if (state == IntegrationState.Invalid)
            return new(StatusLineStep, SetupOutcome.Skipped, "not checked (Claude's settings.json could not be read)");
        if (state != IntegrationState.Connected)
        {
            return new(StatusLineStep, SetupOutcome.Ok, state == IntegrationState.ConnectedElsewhere
                ? "none for this copy (a statusLine of another KhaiUSAGE copy is set; left unchanged)"
                : "none");
        }

        if (!statusLineWritable)
            return new(StatusLineStep, SetupOutcome.Skipped, "test mode: old KhaiUSAGE statusLine left in the real settings.json");
        return FromResult(StatusLineStep, statusLine.Disconnect(now()), null);
    }

    private SetupStep DisableAutoStart()
    {
        if (testMode) return new(AutoStartStep, SetupOutcome.Skipped, TestModeMessage);
        autoStart.Disable();
        return new(AutoStartStep, SetupOutcome.Ok, "no longer starts with Windows");
    }

    private SetupStep DeleteMarker()
    {
        if (!markerWritable) return new(MarkerStep, SetupOutcome.Skipped, TestModeMessage);
        File.Delete(markerPath);
        return new(MarkerStep, SetupOutcome.Ok, "removed");
    }

    // ---- Helpers ----

    private static SetupStep Run(string name, Func<SetupStep> step)
    {
        try
        {
            return step();
        }
        catch (Exception ex)
        {
            return new SetupStep(name, SetupOutcome.Failed, ex.Message);
        }
    }

    private SetupStep FromResult(string name, IntegrationResult result, ModStatus? status) =>
        result.Success
            ? new(name, SetupOutcome.Ok, result.Message + (status is null ? "" : Using(status)))
            : new(name, SetupOutcome.Failed, result.Message);

    private string NotFoundMessage() => "Claude Code was not found; " + ClaudeMissingHint;

    private string TooOldMessage(ModStatus status) =>
        $"Claude Code {status.ClaudeVersion} is too old (mods need {ClaudeModInstaller.MinVersion} or newer){Source()}; {ClaudeMissingHint}";

    /// <summary>" — Claude Code 2.1.341 (Claude Code CLI)", or "" when the version is unknown.</summary>
    private string Using(ModStatus status) =>
        status.ClaudeVersion is { } v ? $" — Claude Code {v}{Source()}" : "";

    private string Source() => mod.ClaudeSource is { } s ? $" ({s})" : "";
}
