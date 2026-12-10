using System.ComponentModel;
using System.Diagnostics;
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
/// Windows and the legacy status line are read from their sources of truth (registry, settings.json) on open and
/// whenever the window is activated; the mod status (a CLI call) only on open, after each command and on Refresh. Wiring only; the text and enablement rules live in <see cref="SettingsPresenter"/>.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly Func<AppSettings, bool> _applySettings;
    private readonly AutoStart _autoStart;
    private readonly ClaudeIntegration _claude;
    private readonly ClaudeModInstaller _mod;
    private ModStatus? _modStatus;
    private bool _modBusy;
    private bool _closed;
    private readonly Func<ResetDataOutcome> _resetData;
    private readonly SettingsRestrictions _restrictions;
    private readonly IOverlayStatus? _overlay;
    private AppSettings _settings;
    private bool _loading;

    /// <param name="applySettings">Applies and saves; returns false when saving failed (the change still applies).</param>
    /// <param name="restrictions">Test mode (<c>--data-dir</c>) disables actions that would change real machine state.</param>
    public SettingsWindow(
        AppSettings settings,
        Func<AppSettings, bool> applySettings,
        AutoStart autoStart,
        ClaudeIntegration claude,
        ClaudeModInstaller modInstaller,
        string claudeSettingsPath,
        Func<ResetDataOutcome> resetData,
        SettingsRestrictions restrictions,
        IOverlayStatus? overlay = null)
    {
        _settings = settings;
        _applySettings = applySettings;
        _autoStart = autoStart;
        _claude = claude;
        _mod = modInstaller;
        _resetData = resetData;
        _restrictions = restrictions;
        _overlay = overlay;

        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height;
        VersionText.Text = $"KhaiUSAGE {AppInfo.DisplayVersion}";

        _loading = true;
        try
        {
            ThemeSystem.IsChecked = settings.Theme == ThemePreference.System;
            ThemeLight.IsChecked = settings.Theme == ThemePreference.Light;
            ThemeDark.IsChecked = settings.Theme == ThemePreference.Dark;
            DisplayUsed.IsChecked = settings.Display == DisplayMode.Used;
            DisplayRemaining.IsChecked = settings.Display == DisplayMode.Remaining;
            NotificationsCheck.IsChecked = settings.NotificationsEnabled;
            ShowOnTaskbarCheck.IsChecked = settings.ShowOnTaskbar;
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
        ShowLine(ModNoteText, _restrictions.ModNote);

        RefreshExternalState();
        RefreshModStatus();
        ShowOverlayState(_overlay?.State);
        if (_overlay is not null) _overlay.StateChanged += OnOverlayStateChanged;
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

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        if (_overlay is not null) _overlay.StateChanged -= OnOverlayStateChanged;
        base.OnClosed(e);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        Guarded(UnexpectedErrorText, "Settings.Closing", CommitThresholds);
        base.OnClosing(e);
    }

    // ---------------------------------------------------------------- taskbar

    private void OnShowOnTaskbarClick(object sender, RoutedEventArgs e) =>
        Guarded(UnexpectedErrorText, "Settings.ShowOnTaskbar", () =>
        {
            var enabled = ShowOnTaskbarCheck.IsChecked == true;
            if (enabled != _settings.ShowOnTaskbar) Commit(_settings with { ShowOnTaskbar = enabled });
        });

    /// <summary>Raised on the UI thread by the controller; the controller isolates a throwing handler, Guarded also logs it.</summary>
    private void OnOverlayStateChanged(OverlayState state) =>
        Guarded(UnexpectedErrorText, "Settings.OverlayState", () =>
        {
            if (!_closed) ShowOverlayState(state);
        });

    private void ShowOverlayState(OverlayState? state)
    {
        ShowLine(OverlayStatusText, state is { } s ? SettingsPresenter.OverlayReasonText(s.Reason) : null);
        OpenTaskbarSettingsPanel.Visibility = state is { } t && SettingsPresenter.ShowOpenTaskbarSettings(t.Reason)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void OnOpenTaskbarSettingsClick(object sender, RoutedEventArgs e) =>
        Guarded(UnexpectedErrorText, "Settings.OpenTaskbarSettings", () =>
            Process.Start(new ProcessStartInfo("ms-settings:taskbar") { UseShellExecute = true }));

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

    /// <summary>Legacy statusLine block: a cheap file read, shown only when the old KhaiUSAGE status line is present.</summary>
    private void RefreshIntegration()
    {
        var state = _claude.GetState();
        var legacy = state is IntegrationState.Connected or IntegrationState.ConnectedElsewhere;
        LegacyPanel.Visibility = legacy ? Visibility.Visible : Visibility.Collapsed;
        DisconnectButton.IsEnabled = legacy && _restrictions.IntegrationAllowed;
    }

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

    // ---------------------------------------------------------------- Claude Code mod

    private void OnInstallModClick(object sender, RoutedEventArgs e) => RunModCommand("Settings.InstallMod", _mod.Install, showNextStep: true);
    private void OnReinstallModClick(object sender, RoutedEventArgs e) => RunModCommand("Settings.ReinstallMod", _mod.Reinstall, showNextStep: true);
    private void OnEnableModClick(object sender, RoutedEventArgs e) => RunModCommand("Settings.EnableMod", _mod.Enable, showNextStep: true);
    private void OnRemoveModClick(object sender, RoutedEventArgs e) => RunModCommand("Settings.RemoveMod", _mod.Remove, showNextStep: false);

    private void OnRefreshModClick(object sender, RoutedEventArgs e) =>
        Guarded(UnexpectedErrorText, "Settings.RefreshMod", () => RefreshModStatus());

    private void UpdateModButtons()
    {
        if (_modStatus is { } status)
        {
            var (install, reinstall, enable, remove) = SettingsPresenter.ModButtons(status, _restrictions, _modBusy);
            InstallModButton.IsEnabled = install;
            ReinstallModButton.IsEnabled = reinstall;
            EnableModButton.IsEnabled = enable;
            RemoveModButton.IsEnabled = remove;
        }
        else
        {
            InstallModButton.IsEnabled = ReinstallModButton.IsEnabled = EnableModButton.IsEnabled = RemoveModButton.IsEnabled = false;
        }
        RefreshModLink.IsEnabled = !_modBusy;
        ModWorkingText.Visibility = _modBusy ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Reads the mod status on a background thread (the CLI takes seconds); never on the UI thread.</summary>
    private void RefreshModStatus(bool keepResult = false)
    {
        if (_modBusy) return;
        if (!keepResult)
        {
            // A status read not caused by a command makes the previous command's result stale.
            ShowLine(ModResultText, null);
            ModNextStepText.Visibility = Visibility.Collapsed;
        }
        _modBusy = true;
        UpdateModButtons();
        Task.Run(() =>
        {
            try { return _mod.GetStatus(); }
            catch (Exception ex) { return new ModStatus(ModState.Unknown, null, null, ex.Message); }
        }).ContinueWith(t => PostToUi(() =>
        {
            _modBusy = false;
            _modStatus = t.Result;
            ModStatusText.Text = SettingsPresenter.ModText(t.Result,
                ClaudeCliLocator.IsDesktopBundled(_mod.ClaudePath, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)));
            var notFound = t.Result.State == ModState.ClaudeNotFound;
            ModCommandsBox.Text = notFound ? SettingsPresenter.ClaudeNotFoundCommands(AppPaths.ModMarketplaceDir) : "";
            ModCommandsBox.Visibility = notFound ? Visibility.Visible : Visibility.Collapsed;
            UpdateModButtons();
        }), TaskScheduler.Default);
    }

    /// <summary>
    /// Runs one mod command off the UI thread with every mod button disabled; the result is shown back on the UI
    /// thread, or discarded when the window was closed meanwhile.
    /// </summary>
    private void RunModCommand(string context, Func<IntegrationResult> command, bool showNextStep) =>
        Guarded(UnexpectedErrorText, context, () =>
        {
            if (_modBusy || !_restrictions.ModAllowed) return;
            _modBusy = true;
            ShowLine(ModResultText, null);
            ModNextStepText.Visibility = Visibility.Collapsed;
            UpdateModButtons();
            Task.Run(() =>
            {
                try { return command(); }
                catch (Exception ex)
                {
                    CrashLog.Write(AppPaths.DataDirectory, ex, context, DateTimeOffset.UtcNow);
                    return new IntegrationResult(false, "Something went wrong: " + ex.Message, null);
                }
            }).ContinueWith(t => PostToUi(() =>
            {
                _modBusy = false;
                var result = t.Result;
                ShowLine(ModResultText, SettingsPresenter.ResultText(result));
                ModResultText.SetResourceReference(TextBlock.ForegroundProperty, result.Success ? "SecondaryTextBrush" : "WarningTextBrush");
                ModNextStepText.Visibility = result.Success && showNextStep ? Visibility.Visible : Visibility.Collapsed;
                RefreshIntegration();
                RefreshModStatus(keepResult: true); // re-read the real state after every command
            }), TaskScheduler.Default);
        });

    /// <summary>Marshals a background result to the UI thread; dropped when the window is closed or the app is shutting down.</summary>
    private void PostToUi(Action action)
    {
        var dispatcher = Dispatcher;
        if (_closed || dispatcher.HasShutdownStarted) return;
        try
        {
            dispatcher.BeginInvoke(() =>
            {
                if (_closed) return;
                Guarded(UnexpectedErrorText, "Settings.ModResult", action);
            });
        }
        catch (InvalidOperationException) { /* dispatcher shut down between the check and the call */ }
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
