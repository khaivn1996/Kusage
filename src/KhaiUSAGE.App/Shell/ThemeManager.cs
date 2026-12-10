using System.Windows;
using KhaiUSAGE.App.Services;
using Microsoft.Win32;

namespace KhaiUSAGE.App.Shell;

/// <summary>
/// Swaps the Light/Dark resource dictionary in the application's merged dictionaries. For
/// <see cref="ThemePreference.System"/> it follows the Windows "app mode" setting and re-applies when
/// Windows reports a preference change. Dispose to unsubscribe from the static SystemEvents.
/// </summary>
public sealed class ThemeManager : IDisposable
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private static readonly Uri LightUri = new("pack://application:,,,/KhaiUSAGE;component/Themes/Light.xaml", UriKind.Absolute);
    private static readonly Uri DarkUri = new("pack://application:,,,/KhaiUSAGE;component/Themes/Dark.xaml", UriKind.Absolute);

    private readonly System.Windows.Application _app;
    private ResourceDictionary? _current;
    private bool _disposed;

    public ThemeManager(System.Windows.Application app)
    {
        _app = app;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    public ThemePreference Preference { get; private set; } = ThemePreference.System;

    public bool IsDark { get; private set; }

    public void Apply(ThemePreference preference)
    {
        Preference = preference;
        ApplyResolved();
    }

    /// <summary>Reads HKCU AppsUseLightTheme; a missing or unreadable value means Light.</summary>
    public static bool SystemUsesLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return key?.GetValue("AppsUseLightTheme") is not int value || value != 0;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            return true;
        }
    }

    /// <summary>
    /// Reads HKCU SystemUsesLightTheme (the taskbar/Start theme, which can differ from the app theme).
    /// Read-only; a missing or unreadable value means Light.
    /// </summary>
    public static bool TaskbarUsesLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey, writable: false);
            return IsLightValue(key?.GetValue("SystemUsesLightTheme"));
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            return true;
        }
    }

    /// <summary>DWORD 0 means dark; anything else (1, missing, wrong type) means light.</summary>
    internal static bool IsLightValue(object? value) => value is not int v || v != 0;

    private void ApplyResolved()
    {
        if (_disposed) return;

        var dark = Preference switch
        {
            ThemePreference.Dark => true,
            ThemePreference.Light => false,
            _ => !SystemUsesLightTheme(),
        };

        if (_current is not null && dark == IsDark) return;

        var next = new ResourceDictionary { Source = dark ? DarkUri : LightUri };
        var merged = _app.Resources.MergedDictionaries;
        if (_current is not null) merged.Remove(_current);
        merged.Add(next);
        _current = next;
        IsDark = dark;
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        // Switching Windows between light and dark raises the General category.
        if (e.Category != UserPreferenceCategory.General || Preference != ThemePreference.System) return;

        var dispatcher = _app.Dispatcher;
        if (_disposed || dispatcher.HasShutdownStarted) return;
        dispatcher.BeginInvoke(ApplyResolved);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
    }
}
