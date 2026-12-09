using Microsoft.Win32;

namespace KhaiUSAGE.App.Services;

/// <summary>Per-user "start with Windows" registration through the HKCU Run key. No elevation needed.</summary>
public sealed class AutoStart(
    string runKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run",
    string valueName = "KhaiUSAGE")
{
    public string? RegisteredCommand()
    {
        using var key = Registry.CurrentUser.OpenSubKey(runKeyPath, writable: false);
        return key?.GetValue(valueName) as string;
    }

    public bool IsEnabledFor(string exePath) =>
        string.Equals(RegisteredCommand(), Quote(exePath), StringComparison.OrdinalIgnoreCase);

    public void Enable(string exePath)
    {
        using var key = Registry.CurrentUser.CreateSubKey(runKeyPath, writable: true);
        key.SetValue(valueName, Quote(exePath), RegistryValueKind.String);
    }

    public void Disable()
    {
        using var key = Registry.CurrentUser.OpenSubKey(runKeyPath, writable: true);
        key?.DeleteValue(valueName, throwOnMissingValue: false);
    }

    private static string Quote(string exePath) => "\"" + exePath + "\"";
}
