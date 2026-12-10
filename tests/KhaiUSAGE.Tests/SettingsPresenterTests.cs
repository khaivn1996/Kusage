using KhaiUSAGE.App.Services;
using KhaiUSAGE.App.Shell;
using KhaiUSAGE.App.Views;

namespace KhaiUSAGE.Tests;

public class SettingsPresenterTests
{
    [Theory]
    [InlineData(OverlayReason.Shown, "Shown")]
    [InlineData(OverlayReason.TurnedOff, "Hidden: turned off.")]
    [InlineData(OverlayReason.WidgetsOn, "Hidden: the Widgets button is on. Turn it off in Taskbar settings.")]
    [InlineData(OverlayReason.LeftAligned, "Hidden: the taskbar is left-aligned.")]
    [InlineData(OverlayReason.AutoHide, "Hidden: taskbar auto-hide is on.")]
    [InlineData(OverlayReason.NotEnoughRoom, "Hidden: not enough room left of the Start button.")]
    [InlineData(OverlayReason.FullScreen, "Hidden: a full-screen app is running.")]
    [InlineData(OverlayReason.NotAtBottom, "Hidden: the taskbar is not at the bottom.")]
    [InlineData(OverlayReason.LayoutUnreadable, "Hidden: the taskbar layout couldn't be read (Windows 11 only).")]
    [InlineData(OverlayReason.Error, "Hidden: the taskbar display hit an error (see crash.log). Restart KhaiUSAGE to try again.")]
    public void OverlayReasonText_Exact(OverlayReason reason, string text) =>
        Assert.Equal(text, SettingsPresenter.OverlayReasonText(reason));

    [Theory]
    [InlineData(OverlayReason.WidgetsOn, true)]
    [InlineData(OverlayReason.LeftAligned, true)]
    [InlineData(OverlayReason.AutoHide, true)]
    [InlineData(OverlayReason.Shown, false)]
    [InlineData(OverlayReason.TurnedOff, false)]
    [InlineData(OverlayReason.NotEnoughRoom, false)]
    [InlineData(OverlayReason.FullScreen, false)]
    [InlineData(OverlayReason.NotAtBottom, false)]
    [InlineData(OverlayReason.LayoutUnreadable, false)]
    [InlineData(OverlayReason.Error, false)]
    public void ShowOpenTaskbarSettings_OnlyWhenTheUserCanFixIt(OverlayReason reason, bool expected) =>
        Assert.Equal(expected, SettingsPresenter.ShowOpenTaskbarSettings(reason));

    [Theory]
    [InlineData(IntegrationState.NotConnected, "Not connected", "Connect", true, false)]
    [InlineData(IntegrationState.Connected, "Connected", "Connect", false, true)]
    [InlineData(IntegrationState.ConnectedElsewhere, "Connected to another KhaiUSAGE copy — reconnect", "Reconnect", true, true)]
    [InlineData(IntegrationState.OtherStatusLine, "Another status line is configured — KhaiUSAGE will not replace it", "Connect", false, false)]
    [InlineData(IntegrationState.Invalid, "settings.json can't be read or isn't valid JSON", "Connect", false, false)]
    public void Integration_TextAndButtonsPerState(IntegrationState state, string text, string connectLabel, bool canConnect, bool canDisconnect)
    {
        Assert.Equal(new IntegrationView(text, connectLabel, canConnect, canDisconnect), SettingsPresenter.Integration(state));
    }

    [Fact]
    public void Integration_EveryStateIsMapped()
    {
        foreach (var state in Enum.GetValues<IntegrationState>())
            Assert.False(string.IsNullOrEmpty(SettingsPresenter.Integration(state).StatusText));
    }

    [Fact]
    public void ResultText_WithBackup_AddsBackupLine()
    {
        var r = new IntegrationResult(true, "Disconnected from Claude Code.", @"C:\d\backups\claude-settings.20261209-101500.json");
        Assert.Equal("Disconnected from Claude Code." + Environment.NewLine + @"Backup: C:\d\backups\claude-settings.20261209-101500.json",
            SettingsPresenter.ResultText(r));
    }

    [Fact]
    public void ResultText_WithoutBackup_IsMessageOnly()
    {
        Assert.Equal("Already connected to Claude Code.",
            SettingsPresenter.ResultText(new IntegrationResult(true, "Already connected to Claude Code.", null)));
    }

    [Theory]
    [InlineData(null, false, null)]
    [InlineData("\"C:\\apps\\KhaiUSAGE.exe\"", true, null)]
    [InlineData("\"C:\\old\\KhaiUSAGE.exe\"", false, "Start with Windows is set for another copy: \"C:\\old\\KhaiUSAGE.exe\"")]
    public void AutoStartNote(string? registered, bool enabledForThisCopy, string? expected)
    {
        Assert.Equal(expected, SettingsPresenter.AutoStartNote(registered, enabledForThisCopy));
    }

    [Fact]
    public void FixedTexts_MatchBrief()
    {
        Assert.Equal("Enter numbers 1–100, e.g. 80, 95, 100", SettingsPresenter.ThresholdsHint);
        Assert.Equal("Running from a build folder. Use scripts/publish.ps1 before connecting or enabling start with Windows.",
            SettingsPresenter.BuildFolderWarning);
        Assert.Equal("Delete local quota data? Use this after switching Claude accounts.", SettingsPresenter.ResetDataConfirmation);
        Assert.Equal("Thresholds (% used)", SettingsPresenter.ThresholdsLabel);
        Assert.Equal("Switched Claude account? Use Reset data in Settings.", UsagePopup.AccountSwitchHint);
        Assert.Equal("Disabled in test mode (--data-dir)", SettingsPresenter.TestModeNote);
    }

    /// <summary>
    /// A <c>--data-dir</c> (test) instance must not change the real HKCU Run key, nor the real Claude Code
    /// settings.json with a command that lacks <c>--data-dir</c>; Connect is allowed only on a <c>--claude-settings</c> file.
    /// </summary>
    [Theory]
    [InlineData(false, false, true, true, true)]
    [InlineData(false, true, true, true, false)]
    [InlineData(true, false, false, false, false)]
    [InlineData(true, true, false, true, false)]
    public void Restrictions_TestMode(bool dataDirOverridden, bool claudeSettingsOverridden, bool autoStartAllowed, bool integrationAllowed, bool modAllowed)
    {
        var r = SettingsPresenter.Restrictions(dataDirOverridden, claudeSettingsOverridden);

        Assert.Equal(new SettingsRestrictions(autoStartAllowed, integrationAllowed, claudeSettingsOverridden), r);
        Assert.Equal(modAllowed, r.ModAllowed);
        Assert.Equal(modAllowed ? null : SettingsPresenter.ModTestModeNote, r.ModNote);
        Assert.Equal(autoStartAllowed ? null : SettingsPresenter.TestModeNote, r.AutoStartNote);
        Assert.Equal(integrationAllowed ? null : SettingsPresenter.TestModeNote, r.IntegrationNote);
    }

    [Fact]
    public void Restrictions_FromOptions()
    {
        Assert.Equal(new SettingsRestrictions(true, true), SettingsPresenter.Restrictions(AppOptions.Parse([])));
        Assert.Equal(new SettingsRestrictions(false, false), SettingsPresenter.Restrictions(AppOptions.Parse(["--data-dir", @"C:\t"])));
        Assert.Equal(new SettingsRestrictions(false, true, true),
            SettingsPresenter.Restrictions(AppOptions.Parse(["--data-dir", @"C:\t", "--claude-settings", @"C:\t\s.json"])));
        Assert.False(SettingsPresenter.Restrictions(AppOptions.Parse(["--claude-settings", @"C:\t\s.json"])).ModAllowed);
    }

    private static readonly TimeZoneInfo Tz = TimeZoneInfo.CreateCustomTimeZone("GMT+7", TimeSpan.FromHours(7), "GMT+7", "GMT+7");
    private static readonly DateTimeOffset ErrorAt = new(2026, 12, 9, 3, 5, 0, TimeSpan.Zero);

    [Fact]
    public void PopupReadError_WithLastGoodSnapshot_SaysShowingLastGoodData()
    {
        Assert.Equal("Couldn't read usage.json at 10:05; showing the last good data.",
            UsagePopup.ReadErrorLine(hasSnapshot: true, ErrorAt, Tz));
    }

    [Fact]
    public void PopupReadError_WithoutSnapshot_DoesNotClaimLastGoodData()
    {
        Assert.Equal("Couldn't read usage.json at 10:05", UsagePopup.ReadErrorLine(hasSnapshot: false, ErrorAt, Tz));
    }

    [Fact]
    public void ModText_DesktopBundled_AppendsSource()
    {
        var text = SettingsPresenter.ModText(new ModStatus(ModState.NotInstalled, null, null, null), desktopBundled: true);
        Assert.Equal("Not installed. (bundled with Claude Desktop)", text);
    }

    [Theory]
    [InlineData(ModState.ClaudeNotFound, null, null, "Claude Code not found. Open Claude Desktop → Code tab once (it downloads Claude Code), press Refresh, then press Install mod. Or install the Claude Code CLI and run these two commands in a terminal:")]
    [InlineData(ModState.TooOld, "2.1.100", null, "Claude Code 2.1.100 is too old; mods need 2.1.286 or later.")]
    [InlineData(ModState.ModFilesMissing, null, null, "Mod files not found next to the app. Install the app with scripts/publish.ps1.")]
    [InlineData(ModState.NotInstalled, null, null, "Not installed.")]
    [InlineData(ModState.Installed, null, null, "Installed. Quota updates from every Claude Code session.")]
    [InlineData(ModState.InstalledElsewhere, null, @"C:\other\mod", @"Installed from another folder (C:\other\mod). Reinstall to use this copy.")]
    [InlineData(ModState.Disabled, null, null, "Installed but disabled.")]
    [InlineData(ModState.Unknown, null, null, "Couldn't talk to the Claude Code CLI: boom")]
    public void ModText_PerState(ModState state, string? version, string? from, string expected)
    {
        var detail = state == ModState.Unknown ? "boom" : null;
        Assert.Equal(expected, SettingsPresenter.ModText(new ModStatus(state, version, from, detail)));
    }

    [Theory]
    [InlineData(ModState.ClaudeNotFound, false, false, false, false)]
    [InlineData(ModState.TooOld, false, false, false, false)]
    [InlineData(ModState.ModFilesMissing, false, false, false, false)]
    [InlineData(ModState.NotInstalled, true, false, false, false)]
    [InlineData(ModState.Installed, false, false, false, true)]
    [InlineData(ModState.InstalledElsewhere, false, true, false, true)]
    [InlineData(ModState.Disabled, false, false, true, true)]
    [InlineData(ModState.Unknown, false, false, false, false)]
    public void ModButtons_Matrix(ModState state, bool install, bool reinstall, bool enable, bool remove)
    {
        var buttons = SettingsPresenter.ModButtons(new ModStatus(state, "2.1.340", null, null), new SettingsRestrictions(true, true));
        Assert.Equal((install, reinstall, enable, remove), buttons);
    }

    [Fact]
    public void ModButtons_AllOff_WhenOnlyClaudeSettingsOverridden()
    {
        var r = SettingsPresenter.Restrictions(dataDirectoryOverridden: false, claudeSettingsOverridden: true);
        foreach (var state in Enum.GetValues<ModState>())
            Assert.Equal((false, false, false, false), SettingsPresenter.ModButtons(new ModStatus(state, null, null, null), r));
    }

    [Fact]
    public void ClaudeNotFoundCommands_UseTheRealMarketplacePath()
    {
        var text = SettingsPresenter.ClaudeNotFoundCommands(@"C:\Apps\KhaiUSAGE\mod");
        Assert.Equal(
            "claude plugin marketplace add \"C:\\Apps\\KhaiUSAGE\\mod\"" + Environment.NewLine +
            "claude plugin install khaiusage-feed@khaiusage --scope user", text);
    }

    [Theory]
    [InlineData(true, false)]   // integration not allowed
    [InlineData(false, true)]   // --data-dir without --claude-settings
    [InlineData(false, false)]
    public void ModButtons_AllOff_InTestMode(bool autoStart, bool integration)
    {
        foreach (var state in Enum.GetValues<ModState>())
            Assert.Equal((false, false, false, false),
                SettingsPresenter.ModButtons(new ModStatus(state, null, null, null), new SettingsRestrictions(autoStart, integration)));
    }

    [Fact]
    public void ModButtons_AllOff_WhileCommandRuns()
    {
        foreach (var state in Enum.GetValues<ModState>())
            Assert.Equal((false, false, false, false),
                SettingsPresenter.ModButtons(new ModStatus(state, null, null, null), new SettingsRestrictions(true, true), busy: true));
    }

    [Fact]
    public void TaskbarPrimaryOnlyNote_Text() =>
        Assert.Equal("Shown on the main display's taskbar only.", SettingsPresenter.TaskbarPrimaryOnlyNote);
}
