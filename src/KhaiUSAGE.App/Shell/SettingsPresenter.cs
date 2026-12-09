using KhaiUSAGE.App.Services;

namespace KhaiUSAGE.App.Shell;

/// <summary>What the Claude Code section shows for an <see cref="IntegrationState"/>.</summary>
public sealed record IntegrationView(string StatusText, string ConnectLabel, bool CanConnect, bool CanDisconnect);

/// <summary>Which Settings actions may touch machine-wide state (HKCU Run key, Claude Code settings.json).</summary>
public sealed record SettingsRestrictions(bool AutoStartAllowed, bool IntegrationAllowed)
{
    public string? AutoStartNote => AutoStartAllowed ? null : SettingsPresenter.TestModeNote;
    public string? IntegrationNote => IntegrationAllowed ? null : SettingsPresenter.TestModeNote;
}

/// <summary>Pure text and enablement rules for the Settings window (kept out of the view so they can be tested).</summary>
public static class SettingsPresenter
{
    public const string ThresholdsLabel = "Thresholds (% used)";

    public const string TestModeNote = "Disabled in test mode (--data-dir)";

    /// <summary>
    /// A <c>--data-dir</c> (test) instance never writes the real HKCU Run key, and changes Claude Code settings only
    /// when <c>--claude-settings</c> points it at a separate file (the command it writes has no <c>--data-dir</c>).
    /// </summary>
    public static SettingsRestrictions Restrictions(bool dataDirectoryOverridden, bool claudeSettingsOverridden) =>
        dataDirectoryOverridden
            ? new SettingsRestrictions(AutoStartAllowed: false, IntegrationAllowed: claudeSettingsOverridden)
            : new SettingsRestrictions(AutoStartAllowed: true, IntegrationAllowed: true);

    public static SettingsRestrictions Restrictions(AppOptions options) =>
        Restrictions(options.DataDirectory is not null, options.ClaudeSettingsPath is not null);

    public const string ThresholdsHint = "Enter numbers 1–100, e.g. 80, 95, 100";

    public const string BuildFolderWarning =
        "Running from a build folder. Use scripts/publish.ps1 before connecting or enabling start with Windows.";

    public const string ResetDataConfirmation = "Delete local quota data? Use this after switching Claude accounts.";

    /// <summary>Connect only from NotConnected/ConnectedElsewhere; Disconnect only from Connected/ConnectedElsewhere (spec §5.1).</summary>
    public static IntegrationView Integration(IntegrationState state) => state switch
    {
        IntegrationState.NotConnected => new("Not connected", "Connect", CanConnect: true, CanDisconnect: false),
        IntegrationState.Connected => new("Connected", "Connect", CanConnect: false, CanDisconnect: true),
        IntegrationState.ConnectedElsewhere => new("Connected to another KhaiUSAGE copy — reconnect", "Reconnect", CanConnect: true, CanDisconnect: true),
        IntegrationState.OtherStatusLine => new("Another status line is configured — KhaiUSAGE will not replace it", "Connect", CanConnect: false, CanDisconnect: false),
        _ => new("settings.json can't be read or isn't valid JSON", "Connect", CanConnect: false, CanDisconnect: false),
    };

    /// <summary>The result message, plus the backup file on its own line when one was written.</summary>
    public static string ResultText(IntegrationResult result) =>
        result.BackupPath is { } backup ? result.Message + Environment.NewLine + "Backup: " + backup : result.Message;

    /// <summary>Non-null when the Run value exists but starts a different copy of the app.</summary>
    public static string? AutoStartNote(string? registeredCommand, bool enabledForThisCopy) =>
        registeredCommand is not null && !enabledForThisCopy
            ? "Start with Windows is set for another copy: " + registeredCommand
            : null;
}
