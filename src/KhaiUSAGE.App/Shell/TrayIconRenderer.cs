using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using KhaiUSAGE.App.Services;

namespace KhaiUSAGE.App.Shell;

/// <summary>Builds the tray icon label, tooltip and bitmap from the 5-hour window view.</summary>
public static class TrayIconRenderer
{
    /// <summary>Windows limits NotifyIcon tooltips to 127 characters.</summary>
    public const int MaxTooltipLength = 127;

    /// <summary>"!" when used ≥ 100 (either display mode), "–" for N/A, otherwise the shown percentage digits.</summary>
    public static string Label(WindowView fiveHour)
    {
        if (fiveHour.UsedPercentage >= 100) return "!";
        if (fiveHour.State == WindowState.NotAvailable) return "–";
        return fiveHour.ValueText.TrimEnd('%');
    }

    /// <summary>
    /// <c>KhaiUSAGE — 5h 17% · 7d 8%</c> in Used mode; <c>KhaiUSAGE — 5h 83% left · 7d 92% left</c> in
    /// Remaining mode. A non-fresh state is appended per window; N/A never gets "left".
    /// </summary>
    public static string Tooltip(WindowView fiveHour, WindowView sevenDay, DisplayMode mode)
    {
        var text = $"KhaiUSAGE — 5h {Part(fiveHour, mode)} · 7d {Part(sevenDay, mode)}";
        return text.Length <= MaxTooltipLength ? text : text[..MaxTooltipLength];
    }

    private static string Part(WindowView v, DisplayMode mode)
    {
        if (v.State == WindowState.NotAvailable) return v.ValueText;
        var value = mode == DisplayMode.Remaining ? v.ValueText + " left" : v.ValueText;
        return v.State switch
        {
            WindowState.Stale => value + " (stale)",
            WindowState.WaitingForUpdate => value + " (waiting for update)",
            WindowState.Aging when v.ReceivedText is { } received => $"{value} ({received.ToLowerInvariant()})",
            _ => value,
        };
    }

    /// <summary>
    /// Draws a rounded square in the severity color with the label in white. The caller owns the
    /// returned icon (it holds its own copy of the HICON) and must dispose it.
    /// </summary>
    public static Icon Render(WindowView fiveHour, int sizePx)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sizePx, 8);

        using var bitmap = new Bitmap(sizePx, sizePx, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(System.Drawing.Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            var fill = ColorTranslator.FromHtml(QuotaPresenter.ColorHex(fiveHour.Severity));
            using (var background = RoundedSquare(sizePx, Math.Max(2f, sizePx / 5f)))
            using (var brush = new SolidBrush(fill))
            {
                g.FillPath(brush, background);
            }

            using var text = LabelPath(Label(fiveHour), sizePx);
            g.FillPath(System.Drawing.Brushes.White, text);
        }

        var hicon = bitmap.GetHicon();
        try
        {
            using var borrowed = System.Drawing.Icon.FromHandle(hicon);
            return (Icon)borrowed.Clone();
        }
        finally
        {
            DestroyIcon(hicon);
        }
    }

    private static GraphicsPath RoundedSquare(int size, float radius)
    {
        var d = radius * 2;
        var max = size - d;
        var path = new GraphicsPath();
        path.AddArc(0, 0, d, d, 180, 90);
        path.AddArc(max, 0, d, d, 270, 90);
        path.AddArc(max, max, d, d, 0, 90);
        path.AddArc(0, max, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>
    /// Text outline centred on its ink bounds. Scaled so a digit fills 62% of the height, or less
    /// when the label would otherwise exceed the width (e.g. "100" in Remaining mode). Using the
    /// digit height as the reference keeps "–" and "!" in proportion with the digits.
    /// </summary>
    private static GraphicsPath LabelPath(string label, int size)
    {
        var path = new GraphicsPath();
        float digitHeight;
        using (var family = CreateFamily())
        {
            path.AddString(label, family, (int)System.Drawing.FontStyle.Bold, size, PointF.Empty, StringFormat.GenericTypographic);
            using var reference = new GraphicsPath();
            reference.AddString("0", family, (int)System.Drawing.FontStyle.Bold, size, PointF.Empty, StringFormat.GenericTypographic);
            digitHeight = reference.GetBounds().Height;
        }

        var bounds = path.GetBounds();
        if (bounds.Width <= 0 || bounds.Height <= 0 || digitHeight <= 0) return path;

        var margin = Math.Max(1f, size / 10f);
        var maxWidth = size - 2 * margin;
        var maxHeight = size * 0.62f;
        var scale = Math.Min(maxWidth / bounds.Width, maxHeight / Math.Max(digitHeight, bounds.Height));

        using var matrix = new Matrix();
        matrix.Translate(size / 2f, size / 2f);
        matrix.Scale(scale, scale);
        matrix.Translate(-(bounds.X + bounds.Width / 2f), -(bounds.Y + bounds.Height / 2f));
        path.Transform(matrix);
        return path;
    }

    private static FontFamily CreateFamily()
    {
        try
        {
            return new FontFamily("Segoe UI");
        }
        catch (ArgumentException)
        {
            return new FontFamily(System.Drawing.Text.GenericFontFamilies.SansSerif);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
