using System.Windows.Forms;
using KhaiUSAGE.App.Services;

namespace KhaiUSAGE.App.Shell;

/// <summary>
/// Owns the NotifyIcon, its context menu and the rendered icon. Must be used on the UI thread.
/// Dispose hides the icon first so no ghost icon stays in the notification area.
/// </summary>
public sealed class TrayIconHost : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly System.Drawing.Font _boldFont;
    private System.Drawing.Icon? _icon;
    private (string Label, Severity Severity, int Size)? _iconKey;
    private bool _disposed;

    public TrayIconHost()
    {
        _menu = new ContextMenuStrip();
        _boldFont = new System.Drawing.Font(_menu.Font, System.Drawing.FontStyle.Bold);
        var open = new ToolStripMenuItem("Open", null, (_, _) => OpenRequested?.Invoke()) { Font = _boldFont };
        var settings = new ToolStripMenuItem("Settings…", null, (_, _) => SettingsRequested?.Invoke());
        var official = new ToolStripMenuItem("Open official usage", null, (_, _) => OfficialUsageRequested?.Invoke());
        var exit = new ToolStripMenuItem("Exit", null, (_, _) => ExitRequested?.Invoke());
        _menu.Items.AddRange([open, settings, official, new ToolStripSeparator(), exit]);

        _notifyIcon = new NotifyIcon { ContextMenuStrip = _menu, Text = "KhaiUSAGE" };
        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) ToggleRequested?.Invoke();
        };
    }

    public event Action? OpenRequested;
    public event Action? ToggleRequested;
    public event Action? SettingsRequested;
    public event Action? OfficialUsageRequested;
    public event Action? ExitRequested;

    /// <summary>
    /// Updates the tooltip, and re-renders the icon when its label, color or size changed. The
    /// previous icon is disposed after the swap (the shell keeps its own copy).
    /// </summary>
    public void Update(WindowView fiveHour, WindowView sevenDay, DisplayMode mode)
    {
        if (_disposed) return;

        (string Label, Severity Severity, int Size) key =
            (TrayIconRenderer.Label(fiveHour), fiveHour.Severity, SystemInformation.SmallIconSize.Width);
        if (_iconKey != key)
        {
            var next = TrayIconRenderer.Render(fiveHour, key.Size);
            var previous = _icon;
            _notifyIcon.Icon = next;
            _icon = next;
            _iconKey = key;
            previous?.Dispose();
        }

        var tooltip = TrayIconRenderer.Tooltip(fiveHour, sevenDay, mode);
        if (_notifyIcon.Text != tooltip) _notifyIcon.Text = tooltip;
        if (!_notifyIcon.Visible) _notifyIcon.Visible = true;
    }

    public void ShowBalloon(string title, string text, ToolTipIcon icon)
    {
        if (_disposed || !_notifyIcon.Visible) return;
        _notifyIcon.ShowBalloonTip(5000, title, text, icon);
    }

    /// <summary>Removes the icon from the notification area without disposing (first step of crash cleanup).</summary>
    public void Hide()
    {
        if (!_disposed) _notifyIcon.Visible = false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _boldFont.Dispose();
        _icon?.Dispose();
        _icon = null;
    }
}
