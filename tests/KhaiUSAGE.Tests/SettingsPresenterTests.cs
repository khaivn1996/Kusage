using KhaiUSAGE.App.Services;
using KhaiUSAGE.App.Shell;
using KhaiUSAGE.App.Views;

namespace KhaiUSAGE.Tests;

public class SettingsPresenterTests
{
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
    [InlineData(false, false, true, true)]
    [InlineData(false, true, true, true)]
    [InlineData(true, false, false, false)]
    [InlineData(true, true, false, true)]
    public void Restrictions_TestMode(bool dataDirOverridden, bool claudeSettingsOverridden, bool autoStartAllowed, bool integrationAllowed)
    {
        var r = SettingsPresenter.Restrictions(dataDirOverridden, claudeSettingsOverridden);

        Assert.Equal(new SettingsRestrictions(autoStartAllowed, integrationAllowed), r);
        Assert.Equal(autoStartAllowed ? null : SettingsPresenter.TestModeNote, r.AutoStartNote);
        Assert.Equal(integrationAllowed ? null : SettingsPresenter.TestModeNote, r.IntegrationNote);
    }

    [Fact]
    public void Restrictions_FromOptions()
    {
        Assert.Equal(new SettingsRestrictions(true, true), SettingsPresenter.Restrictions(AppOptions.Parse([])));
        Assert.Equal(new SettingsRestrictions(false, false), SettingsPresenter.Restrictions(AppOptions.Parse(["--data-dir", @"C:\t"])));
        Assert.Equal(new SettingsRestrictions(false, true),
            SettingsPresenter.Restrictions(AppOptions.Parse(["--data-dir", @"C:\t", "--claude-settings", @"C:\t\s.json"])));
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
}
