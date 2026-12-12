namespace EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

/// <summary>
/// The vessel selected in the Vessels panel. The panel sets it; the map reads
/// it to draw that vessel's past track.
/// </summary>
internal sealed class SelectedVessel
{
    /// <summary>The vessel, or <see langword="null"/> when none is selected.</summary>
    public uint? Mmsi { get; private set; }

    /// <summary>Raised after <see cref="Mmsi"/> changes, on the UI thread.</summary>
    public event EventHandler? Changed;

    /// <summary>Selects a vessel. Call it on the UI thread.</summary>
    /// <param name="mmsi">The vessel, or <see langword="null"/> for none.</param>
    public void Select(uint? mmsi)
    {
        if (Mmsi == mmsi)
            return;
        Mmsi = mmsi;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
