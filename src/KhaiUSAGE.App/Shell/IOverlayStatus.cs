using KhaiUSAGE.App.Services;

namespace KhaiUSAGE.App.Shell;

/// <summary>The part of <see cref="OverlayController"/> the Settings window reads: the current state and its changes (UI thread).</summary>
public interface IOverlayStatus
{
    OverlayState State { get; }

    event Action<OverlayState>? StateChanged;
}

/// <summary>
/// Shown by Settings when the overlay controller could not even be created: the overlay is off for this run
/// (reason <see cref="OverlayReason.Error"/>, which says to restart). The state never changes.
/// </summary>
public sealed class FailedOverlayStatus : IOverlayStatus
{
    public static readonly FailedOverlayStatus Instance = new();

    private FailedOverlayStatus()
    {
    }

    public OverlayState State { get; } = new(OverlayReason.Error, null);

    public event Action<OverlayState>? StateChanged
    {
        add { }
        remove { }
    }
}
