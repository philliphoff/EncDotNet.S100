namespace EncDotNet.S100.Portrayals.Application;

/// <summary>Which vessels a <see cref="VesselPortrayal"/> draws the past track of.</summary>
public enum VesselPastTracks
{
    /// <summary>Every vessel.</summary>
    All,

    /// <summary>The selected vessel and those with a close approach alert.</summary>
    SelectedAndAlerts,

    /// <summary>No vessel.</summary>
    None,
}
