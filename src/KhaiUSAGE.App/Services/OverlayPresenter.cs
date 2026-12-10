namespace KhaiUSAGE.App.Services;

public sealed record OverlayRow(string Label, double BarFraction, string BarColorHex, string ValueText, bool Dimmed);

/// <summary>Pure presentation of the two taskbar overlay rows from already-presented quota windows.</summary>
public static class OverlayPresenter
{
    public static IReadOnlyList<OverlayRow> Rows(WindowView fiveHour, WindowView sevenDay) =>
        [Row("5h", fiveHour), Row("7d", sevenDay)];

    private static OverlayRow Row(string label, WindowView v)
    {
        var grey = QuotaPresenter.ColorHex(Severity.Inactive);
        return v.State switch
        {
            WindowState.NotAvailable => new OverlayRow(label, 0, grey, "–", true),
            WindowState.Stale or WindowState.WaitingForUpdate =>
                new OverlayRow(label, v.BarFraction, grey, v.ValueText, true),
            _ => new OverlayRow(label, v.BarFraction, QuotaPresenter.ColorHex(v.Severity), v.ValueText, false),
        };
    }
}
