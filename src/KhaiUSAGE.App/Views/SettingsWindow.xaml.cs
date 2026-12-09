using System.ComponentModel;
using System.IO;
using System.Security;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using KhaiUSAGE.App.Services;
using KhaiUSAGE.App.Shell;

namespace KhaiUSAGE.App.Views;

/// <summary>Outcome of the app's Reset data action, shown inline under the button.</summary>
public sealed record ResetDataOutcome(bool Success, string Message);

/// <summary>
/// Settings window: every change is applied live through <c>applySettings</c> (which also saves). Start with
/// Windows and the Claude Code state are read from their sources of truth (registry, settings.json) on open and
/// whenever the window is activated. Wiring only; the text and enablement rules live in <see cref="SettingsPresenter"/>.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly Func<AppSettings, bool> _applySettings;
    private readonly AutoStart _autoStart;
    private readonly ClaudeIntegration _claude;
    private readonly Func<ResetDataOutcome> _resetData;
    private readonly SettingsRestrictions _restrictions;
    private AppSettings _settings;
    private bool _loading;

    /// <param name="applySettings">Applies and saves; returns false when saving failed (the change still applies).</param>
    /// <param name="restrictions">Test mode (<c>--data-dir</c>) disables actions that would change real machine state.</param>
    public SettingsWindow(
        AppSettings settings,
        Func<AppSettings, bool> applySettings,
        AutoStart autoStart,
        ClaudeIntegration claude,
        string claudeSettingsPath,
        Func<ResetDataOutcome> resetData,
        SettingsRestrictions restrictions)
    {
        _settings = settings;
        _applySettings = applySettings;
        _autoStart = autoStart;
        _claude = claude;
        _resetData = resetData;
        _restrictions = restrictions;

        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height;

        _loading = true;
        try
        {
            ThemeSystem.IsChecked = settings.Theme == ThemePreference.System;
            ThemeLight.IsChecked = settings.Theme == ThemePreference.Light;
            ThemeDark.IsChecked = settings.Theme == ThemePreference.Dark;
            DisplayUsed.IsChecked = settings.Display == DisplayMode.Used;
            DisplayRemaining.IsChecked = settings.Display == DisplayMode.Remaining;
            NotificationsCheck.IsChecked = settings.NotificationsEnabled;
            ThresholdsBox.Text = Thresholds.Format(settings.Thresholds);
            ThresholdsBox.IsEnabled = settings.NotificationsEnabled;
        }
        finally
        {
            _loading = false;
        }

        BuildWarningText.Visibility = AppPaths.IsBuildOutput ? Visibility.Visible : Visibility.Collapsed;
        ClaudeSettingsPathText.Text = "File: " + claudeSettingsPath;
        ShowLine(PolicyWarningText, ClaudeIntegration.ManagedPolicyWarning(ClaudeIntegration.ReadManagedSettingsSources()));
        ShowLine(InstallPathWarningText, _claude.PathNote);
        ShowLine(IntegrationNoteText, _restrictions.IntegrationNote);

        RefreshExternalState();
        Activated += (_, _) => Guarded(UnexpectedErrorText, "Settings.Activated", RefreshExternalState);
    }

    /// <summary>Re-reads the registry Run value and Claude Code's settings.json (either may change outside the app).</summary>
    private void RefreshExternalState()
    {
        RefreshAutoStart();
        RefreshIntegration();
    }

    /// <summary>
    /// Catch-all for event handlers: an unexpected exception is written to crash.log and shown on
    /// <paramref name="errorLine"/> instead of taking the whole tray app down.
    /// </summary>
    private static void Guarded(TextBlock errorLine, string context, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            CrashLog.Write(AppPaths.DataDirectory, ex, context, DateTimeOffset.UtcNow);
            ShowLine(errorLine, "Something went wrong: " + ex.Message + " Details were saved to " + CrashLog.FileName + ".");
            errorLine.SetResourceReference(TextBlock.ForegroundProperty, "WarningTextBrush");
        }
    }

    // ---------------------------------------------------------------- appearance / notifications

    private void Commit(AppSettings next)
    {
        if (_loading) return;
        _settings = next;
        var saved = _applySettings(next);
        SaveErrorText.Visibility = saved ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnThemeChecked(object sender, RoutedEventArgs e) =>
        Guarded(UnexpectedErrorText, "Settings.Theme", () => ApplyTheme(sender));

    private void ApplyTheme(object sender)
    {
        var theme = ReferenceEquals(sender, ThemeDark) ? ThemePreference.Dark
            : ReferenceEquals(sender, ThemeLight) ? ThemePreference.Light
            : ThemePreference.System;
        if (theme != _settings.Theme) Commit(_settings with { Theme = theme });
    }

    private void OnDisplayChecked(object sender, RoutedEventArgs e) =>
        Guarded(UnexpectedErrorText, "Settings.Display", () => ApplyDisplay(sender));

    private void ApplyDisplay(object sender)
    {
        var mode = ReferenceEquals(sender, DisplayRemaining) ? DisplayMode.Remaining : DisplayMode.Used;
        if (mode != _settings.Display) Commit(_settings with { Display = mode });
    }

    private void OnNotificationsClick(object sender, RoutedEventArgs e) =>
        Guarded(UnexpectedErrorText, "Settings.Notifications", ApplyNotifications);

    private void ApplyNotifications()
    {
        var enabled = NotificationsCheck.IsChecked == true;
        ThresholdsBox.IsEnabled = enabled;
        if (enabled != _settings.NotificationsEnabled) Commit(_settings with { NotificationsEnabled = enabled });
    }

    private void OnThresholdsChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        ThresholdsHintText.Visibility = Thresholds.TryParse(ThresholdsBox.Text, out _) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnThresholdsLostFocus(object sender, KeyboardFocusChangedEventArgs e) =>
        Guarded(UnexpectedErrorText, "Settings.Thresholds", CommitThresholds);

    private void OnThresholdsKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        Guarded(UnexpectedErrorText, "Settings.Thresholds", CommitThresholds);
    }

    /// <summary>
    /// Thresholds are committed on Enter, focus loss or close, not per keystroke: typing "80" must not briefly
    /// apply a threshold of 8 (which could raise an alert at once). Invalid text keeps the previous thresholds.
    /// </summary>
    private void CommitThresholds()
    {
        if (!Thresholds.TryParse(ThresholdsBox.Text, out var values)) return;
        if (!values.SequenceEqual(_settings.Thresholds)) Commit(_settings with { Thresholds = values });

        var formatted = Thresholds.Format(values);
        if (ThresholdsBox.Text != formatted)
        {
            _loading = true;
            try { ThresholdsBox.Text = formatted; }
            finally { _loading = false; }
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        Guarded(UnexpectedErrorText, "Settings.Closing", CommitThresholds);
        base.OnClosing(e);
    }

    // ---------------------------------------------------------------- start with Windows

    private void RefreshAutoStart()
    {
        StartWithWindowsCheck.IsEnabled = _restrictions.AutoStartAllowed;
        try
        {
            var registered = _autoStart.RegisteredCommand();
            var enabled = _autoStart.IsEnabledFor(AppPaths.AppExe);
            StartWithWindowsCheck.IsChecked = enabled;
            ShowLine(AutoStartNoteText, _restrictions.AutoStartNote ?? SettingsPresenter.AutoStartNote(registered, enabled));
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            StartWithWindowsCheck.IsChecked = false;
            ShowLine(AutoStartErrorText, "Couldn't read the Start with Windows setting: " + ex.Message);
        }
    }

    private void OnStartWithWindowsClick(object sender, RoutedEventArgs e) =>
        Guarded(AutoStartErrorText, "Settings.StartWithWindows", ToggleStartWithWindows);

    private void ToggleStartWithWindows()
    {
        ShowLine(AutoStartErrorText, null);
        if (!_restrictions.AutoStartAllowed)
        {
            RefreshAutoStart();
            return;
        }

        try
        {
            if (StartWithWindowsCheck.IsChecked == true) _autoStart.Enable(AppPaths.AppExe);
            else _autoStart.Disable();
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            ShowLine(AutoStartErrorText, "Couldn't change Start with Windows: " + ex.Message);
        }
        RefreshAutoStart(); // the registry is the source of truth
    }

    // ---------------------------------------------------------------- Claude Code

    private void RefreshIntegration()
    {
        var view = SettingsPresenter.Integration(_claude.GetState());
        IntegrationStatusText.Text = "Status: " + view.StatusText;
        ConnectButton.Content = view.ConnectLabel;
        ConnectButton.IsEnabled = view.CanConnect && _restrictions.IntegrationAllowed;
        DisconnectButton.IsEnabled = view.CanDisconnect && _restrictions.IntegrationAllowed;
    }

    private void OnConnectClick(object sender, RoutedEventArgs e) =>
        Guarded(IntegrationResultText, "Settings.Connect", () =>
        {
            if (_restrictions.IntegrationAllowed) ShowIntegrationResult(_claude.Connect(DateTimeOffset.Now));
        });

    private void OnDisconnectClick(object sender, RoutedEventArgs e) =>
        Guarded(IntegrationResultText, "Settings.Disconnect", () =>
        {
            if (_restrictions.IntegrationAllowed) ShowIntegrationResult(_claude.Disconnect(DateTimeOffset.Now));
        });

    private void ShowIntegrationResult(IntegrationResult result)
    {
        ShowLine(IntegrationResultText, SettingsPresenter.ResultText(result));
        IntegrationResultText.SetResourceReference(TextBlock.ForegroundProperty, result.Success ? "SecondaryTextBrush" : "WarningTextBrush");
        RefreshIntegration();
    }

    // ---------------------------------------------------------------- reset data

    private void OnResetDataClick(object sender, RoutedEventArgs e) =>
        Guarded(ResetResultText, "Settings.ResetData", ResetData);

    private void ResetData()
    {
        var answer = System.Windows.MessageBox.Show(this, SettingsPresenter.ResetDataConfirmation, "KhaiUSAGE",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        var outcome = _resetData();
        ShowLine(ResetResultText, outcome.Message);
        ResetResultText.SetResourceReference(TextBlock.ForegroundProperty, outcome.Success ? "SecondaryTextBrush" : "WarningTextBrush");
    }

    private static void ShowLine(TextBlock block, string? text)
    {
        block.Text = text ?? "";
        block.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }
}
