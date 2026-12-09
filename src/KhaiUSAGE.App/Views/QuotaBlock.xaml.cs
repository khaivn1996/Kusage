using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using KhaiUSAGE.App.Services;
using WindowState = KhaiUSAGE.App.Services.WindowState;

namespace KhaiUSAGE.App.Views;

/// <summary>One quota window: title, value, bar, secondary/reset line and a status line.</summary>
public partial class QuotaBlock : System.Windows.Controls.UserControl
{
    public QuotaBlock()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => UpdateVisuals();
    }

    public string Title
    {
        get => TitleText.Text;
        set => TitleText.Text = value;
    }

    public WindowView? View
    {
        get => DataContext as WindowView;
        set => DataContext = value;
    }

    private void UpdateVisuals()
    {
        if (View is not { } v) return;

        var fraction = Math.Clamp(v.BarFraction, 0, 1);
        FillColumn.Width = new GridLength(fraction, GridUnitType.Star);
        RestColumn.Width = new GridLength(1 - fraction, GridUnitType.Star);
        var fill = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(QuotaPresenter.ColorHex(v.Severity));
        Fill.Background = new SolidColorBrush(fill);

        // Old values (stale, or past their reset time) are dimmed so they never read as fresh.
        var dim = v.State is WindowState.Stale or WindowState.WaitingForUpdate or WindowState.NotAvailable;
        ValueLabel.Opacity = dim ? 0.55 : 1.0;

        var status = v.State switch
        {
            WindowState.Stale => "Stale · " + v.ReceivedText,
            _ => v.ReceivedText,
        };
        StatusLine.Text = status ?? "";
        StatusLine.Visibility = string.IsNullOrEmpty(status) ? Visibility.Collapsed : Visibility.Visible;
    }
}
