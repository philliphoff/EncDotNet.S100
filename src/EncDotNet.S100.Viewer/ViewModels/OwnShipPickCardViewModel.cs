using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// Object information on own ship (own-ship UX design P8): "Own ship" with a
/// SIMULATED or LIVE/STALE chip, live fix source and accuracy when active, a
/// sentence saying what it is for, its course, speed and size, and Open own
/// ship and Centre. While own ship started from or shadows an AIS vessel it
/// names the vessel and offers Release (P7).
/// </summary>
internal sealed class OwnShipPickCardViewModel : ViewModelBase
{
    /// <summary>Creates the card.</summary>
    /// <param name="section">The picked own ship.</param>
    /// <param name="openOwnShip">Opens the Own ship panel.</param>
    /// <param name="centre">Centres the chart on own ship.</param>
    /// <param name="vesselLink">Own ship's link to an AIS vessel, or <see langword="null"/> without AIS support.</param>
    /// <param name="timeProvider">Clock used to compute fix age; defaults to <see cref="TimeProvider.System"/>.</param>
    public OwnShipPickCardViewModel(
        OwnShipSection section,
        Action openOwnShip,
        Action centre,
        IOwnShipVesselLink? vesselLink,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(section);
        ArgumentNullException.ThrowIfNull(openOwnShip);
        ArgumentNullException.ThrowIfNull(centre);
        IsSimulated = section.IsSimulated;
        IsStale = !section.IsSimulated && section.IsStale;
        LiveChipText = IsStale ? Strings.OwnShip_StaleChip : Strings.OwnShip_LiveChip;
        LiveSourceText = section.IsSimulated
            ? string.Empty
            : !string.IsNullOrWhiteSpace(section.SourceName)
                ? string.Format(
                    CultureInfo.CurrentCulture,
                    section.IsStale ? Strings.OwnShipCard_StaleSourceFormat : Strings.OwnShipCard_LiveSourceFormat,
                    section.SourceName)
                : section.IsStale ? Strings.OwnShipCard_StaleSourceDefault : Strings.OwnShipCard_LiveSourceDefault;

        OpenOwnShipCommand = new RelayCommand(openOwnShip);
        CentreCommand = new RelayCommand(centre);
        var vessel = section.IsSimulated ? vesselLink?.Status : null;
        CanRelease = vessel is not null;
        VesselText = vessel is null ? string.Empty : OwnShipText.VesselSource(vessel);
        ReleaseCommand = new RelayCommand(() =>
        {
            vesselLink?.Release();
            CanRelease = false;
            OnPropertyChanged(nameof(CanRelease));
        });

        var now = (timeProvider ?? TimeProvider.System).GetUtcNow();
        var rows = new List<OwnShipPickCardRow>();
        if (!section.IsSimulated)
        {
            if (OwnShipText.FixQuality(section.FixQuality) is { } quality)
                rows.Add(new(Strings.OwnShipCard_FixQuality, quality));
            if (section.HorizontalAccuracyMetres is { } accuracy)
                rows.Add(new(Strings.OwnShipCard_Accuracy, OwnShipText.Accuracy(accuracy)));
            if (section.FixReceivedAtUtc is { } receivedAt)
                rows.Add(new(Strings.OwnShipCard_FixAge, OwnShipText.FixAge(receivedAt, now)));
            if (section.SatellitesInUse is { } sats && sats > 0)
                rows.Add(new(Strings.OwnShipCard_Satellites, sats.ToString(CultureInfo.InvariantCulture)));
            if (section.Hdop is { } hdop && double.IsFinite(hdop) && hdop > 0.0)
                rows.Add(new(Strings.OwnShipCard_Hdop, hdop.ToString("0.0", CultureInfo.CurrentCulture)));
        }
        if (section.CourseOverGroundDegrees is { } cog)
            rows.Add(new(Strings.OwnShipCard_Cog, string.Format(CultureInfo.CurrentCulture, Strings.OwnShipCard_BearingFormat, cog)));
        if (section.SpeedOverGroundKnots is { } sog)
            rows.Add(new(Strings.OwnShipCard_Sog, OwnShipText.Knots(sog)));
        if (section.LengthMetres is { } length)
            rows.Add(new(Strings.OwnShipCard_Length, string.Format(CultureInfo.CurrentCulture, Strings.OwnShipCard_MetresFormat, length)));
        if (section.BeamMetres is { } beam)
            rows.Add(new(Strings.OwnShipCard_Beam, string.Format(CultureInfo.CurrentCulture, Strings.OwnShipCard_MetresFormat, beam)));
        Rows = rows;
    }

    /// <summary>Whether the position is simulated: the SIMULATED chip and sentence show.</summary>
    public bool IsSimulated { get; }

    /// <summary>Whether the live fix is stale or frozen on fix loss.</summary>
    public bool IsStale { get; }

    /// <summary>"LIVE" or "STALE" when own ship is driven by a live position input.</summary>
    public string LiveChipText { get; }

    /// <summary>"Live from Boat NMEA", "Stale fix from Boat NMEA", or empty while simulated.</summary>
    public string LiveSourceText { get; }

    /// <summary>Whether <see cref="LiveSourceText"/> is shown.</summary>
    public bool HasLiveSourceText => LiveSourceText.Length > 0;

    /// <summary>"Simulated position. Distances and closest approaches are measured from here." or live wording.</summary>
    public string Sentence => IsSimulated ? Strings.OwnShipCard_SimulatedSentence : Strings.OwnShipCard_Sentence;

    /// <summary>Live fix metadata (when live), COG, SOG, length and beam.</summary>
    public IReadOnlyList<OwnShipPickCardRow> Rows { get; }

    /// <summary>Opens the Own ship panel.</summary>
    public ICommand OpenOwnShipCommand { get; }

    /// <summary>Centres the chart on own ship.</summary>
    public ICommand CentreCommand { get; }

    /// <summary>Whether own ship started from or shadows an AIS vessel, so Release shows.</summary>
    public bool CanRelease { get; private set; }

    /// <summary>"Shadowing NORTHERN PETREL" or "Started from NORTHERN PETREL", or empty.</summary>
    public string VesselText { get; }

    /// <summary>Lets go of the vessel; own ship stays simulated where it is.</summary>
    public ICommand ReleaseCommand { get; }
}

/// <summary>A label and value on the own-ship card.</summary>
/// <param name="Label">"COG".</param>
/// <param name="Value">"057.0°T".</param>
internal sealed record OwnShipPickCardRow(string Label, string Value);
