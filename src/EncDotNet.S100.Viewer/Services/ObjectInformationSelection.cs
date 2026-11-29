using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// What Object Information shows (#1397): the selected hit and the open
/// Warning card. The pick report publishes it; the Navigational warnings
/// panel follows the hit (a warning picked on the map is selected in its
/// list), and the warning drawing keeps the open card's warning drawn.
/// Nothing else has to hold the pick report to know.
/// </summary>
internal sealed class ObjectInformationSelection
{
    /// <summary>The hit Object Information shows, or <see langword="null"/>.</summary>
    public PickHit? Hit { get; private set; }

    /// <summary>The hit of the open Warning card, or <see langword="null"/> when none is open.</summary>
    public PickHit? OpenWarning { get; private set; }

    /// <summary>
    /// The map the open Warning card was picked in, or <see langword="null"/>
    /// for a card opened from no map in particular (split map D10, D11).
    /// </summary>
    public MapViewId? OpenWarningMap { get; private set; }

    /// <summary>Raised when <see cref="Hit"/> changes, or Object Information is cleared or shown again.</summary>
    public event EventHandler? HitChanged;

    /// <summary>Raised when <see cref="OpenWarning"/> may have changed.</summary>
    public event EventHandler? OpenWarningChanged;

    /// <summary>Publishes the selected hit (raises <see cref="HitChanged"/> even when it is the same, as a pick shown again is).</summary>
    /// <param name="hit">The hit Object Information shows.</param>
    public void SetHit(PickHit? hit)
    {
        Hit = hit;
        HitChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Publishes the open Warning card's hit and the map it was picked in.</summary>
    /// <param name="openWarning">The hit of the open Warning card, or <see langword="null"/>.</param>
    /// <param name="map">The map the card was picked in, or <see langword="null"/> for none in particular.</param>
    public void SetOpenWarning(PickHit? openWarning, MapViewId? map)
    {
        OpenWarning = openWarning;
        OpenWarningMap = openWarning is null ? null : map;
        OpenWarningChanged?.Invoke(this, EventArgs.Empty);
    }
}
