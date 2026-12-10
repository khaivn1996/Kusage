using KhaiUSAGE.App.Services;

namespace KhaiUSAGE.App.Shell;

/// <summary>What the Claude Code section shows for an <see cref="IntegrationState"/>.</summary>
public sealed record IntegrationView(string StatusText, string ConnectLabel, bool CanConnect, bool CanDisconnect);

/// <summary>Which Settings actions may touch machine-wide state (HKCU Run key, Claude Code settings.json).</summary>
public sealed record SettingsRestrictions(bool AutoStartAllowed, bool IntegrationAllowed, bool ClaudeSettingsOverridden = false)
{
    public string? AutoStartNote => AutoStartAllowed ? null : SettingsPresenter.TestModeNote;
    public string? IntegrationNote => IntegrationAllowed ? null : SettingsPresenter.TestModeNote;

    /// <summary>
    /// The mod is installed through the real <c>claude</c> CLI, which has no way to be pointed at a test settings
    /// file or data folder, so it is off whenever <c>--data-dir</c> OR <c>--claude-settings</c> is overridden.
    /// </summary>
    public bool ModAllowed => AutoStartAllowed && IntegrationAllowed && !ClaudeSettingsOverridden;
    public string? ModNote => ModAllowed ? null : SettingsPresenter.ModTestModeNote;
}

/// <summary>Pure text and enablement rules for the Settings window (kept out of the view so they can be tested).</summary>
public static class SettingsPresenter
{
    public const string ThresholdsLabel = "Thresholds (% used)";

    public const string TestModeNote = "Disabled in test mode (--data-dir)";

    public const string ModTestModeNote = "Disabled in test mode (--data-dir or --claude-settings): the mod is installed through the real claude CLI";

    /// <summary>
    /// A <c>--data-dir</c> (test) instance never writes the real HKCU Run key, and changes Claude Code settings only
    /// when <c>--claude-settings</c> points it at a separate file (the command it writes has no <c>--data-dir</c>).
    /// </summary>
    public static SettingsRestrictions Restrictions(bool dataDirectoryOverridden, bool claudeSettingsOverridden) =>
        dataDirectoryOverridden
            ? new SettingsRestrictions(AutoStartAllowed: false, IntegrationAllowed: claudeSettingsOverridden, claudeSettingsOverridden)
            : new SettingsRestrictions(AutoStartAllowed: true, IntegrationAllowed: true, claudeSettingsOverridden);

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

    /// <summary>Spec §5.6: the overlay uses the primary monitor's taskbar only.</summary>
    public const string TaskbarPrimaryOnlyNote = "Shown on the main display's taskbar only.";

    /// <summary>Why the taskbar overlay is shown or hidden.</summary>
    public static string OverlayReasonText(OverlayReason reason) => reason switch
    {
        OverlayReason.Shown => "Shown",
        OverlayReason.TurnedOff => "Hidden: turned off.",
        OverlayReason.WidgetsOn => "Hidden: the Widgets button is on. Turn it off in Taskbar settings.",
        OverlayReason.LeftAligned => "Hidden: the taskbar is left-aligned.",
        OverlayReason.AutoHide => "Hidden: taskbar auto-hide is on.",
        OverlayReason.NotEnoughRoom => "Hidden: not enough room left of the Start button.",
        OverlayReason.FullScreen => "Hidden: a full-screen app is running.",
        OverlayReason.NotAtBottom => "Hidden: the taskbar is not at the bottom.",
        OverlayReason.LayoutUnreadable => "Hidden: the taskbar layout couldn't be read (Windows 11 only).",
        _ => "Hidden: the taskbar display hit an error (see crash.log). Restart KhaiUSAGE to try again.",
    };

    /// <summary>The "Open taskbar settings" button: only when the hidden reason is something the user fixes there.</summary>
    public static bool ShowOpenTaskbarSettings(OverlayReason reason) =>
        reason is OverlayReason.WidgetsOn or OverlayReason.LeftAligned or OverlayReason.AutoHide;

    /// <summary>One-line status of the Claude Code mod.</summary>
    public static string ModText(ModStatus status, bool desktopBundled = false) =>
        ModTextCore(status) + (desktopBundled && status.State != ModState.ClaudeNotFound ? " (bundled with Claude Desktop)" : "");

    private static string ModTextCore(ModStatus status) => status.State switch
    {
        ModState.ClaudeNotFound => "Claude Code not found. Open Claude Desktop → Code tab once (it downloads Claude Code), press Refresh, then press Install mod. Or install the Claude Code CLI and run these two commands in a terminal:",
        ModState.TooOld => $"Claude Code {status.ClaudeVersion} is too old; mods need 2.1.286 or later.",
        ModState.ModFilesMissing => "Mod files not found next to the app. Install the app with scripts/publish.ps1.",
        ModState.NotInstalled => "Not installed.",
        ModState.Installed => "Installed. Quota updates from every Claude Code session.",
        ModState.InstalledElsewhere => $"Installed from another folder ({status.InstalledFrom}). Reinstall to use this copy.",
        ModState.Disabled => "Installed but disabled.",
        _ => $"Couldn't talk to the Claude Code CLI: {status.Detail}",
    };

    /// <summary>The two manual install commands, with the real marketplace folder, for a selectable text box.</summary>
    public static string ClaudeNotFoundCommands(string marketplaceDir) =>
        $"claude plugin marketplace add \"{marketplaceDir}\"" + Environment.NewLine +
        $"claude plugin install {ClaudeModInstaller.PluginId} --scope user";

    /// <summary>Which mod buttons are enabled. All off in test mode or while a CLI command is running.</summary>
    public static (bool Install, bool Reinstall, bool Enable, bool Remove) ModButtons(
        ModStatus status, SettingsRestrictions restrictions, bool busy = false)
    {
        if (busy || !restrictions.ModAllowed) return (false, false, false, false);
        return status.State switch
        {
            ModState.NotInstalled => (true, false, false, false),
            ModState.Installed => (false, false, false, true),
            ModState.InstalledElsewhere => (false, true, false, true),
            ModState.Disabled => (false, false, true, true),
            _ => (false, false, false, false),
        };
    }

    /// <summary>The result message, plus the backup file on its own line when one was written.</summary>
    public static string ResultText(IntegrationResult result) =>
        result.BackupPath is { } backup ? result.Message + Environment.NewLine + "Backup: " + backup : result.Message;

    /// <summary>Non-null when the Run value exists but starts a different copy of the app.</summary>
    public static string? AutoStartNote(string? registeredCommand, bool enabledForThisCopy) =>
        registeredCommand is not null && !enabledForThisCopy
            ? "Start with Windows is set for another copy: " + registeredCommand
            : null;
}
