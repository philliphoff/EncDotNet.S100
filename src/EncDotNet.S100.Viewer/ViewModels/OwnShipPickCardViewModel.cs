using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// Object information on own ship (own-ship UX design P8): "Own ship" with a
/// SIMULATED chip, a sentence saying what it is for, its course, speed and
/// size, and Open own ship and Centre. While own ship started from or
/// shadows an AIS vessel it names the vessel and offers Release (P7).
/// </summary>
internal sealed class OwnShipPickCardViewModel : ViewModelBase
{
    /// <summary>Creates the card.</summary>
    /// <param name="section">The picked own ship.</param>
    /// <param name="openOwnShip">Opens the Own ship panel.</param>
    /// <param name="centre">Centres the chart on own ship.</param>
    /// <param name="vesselLink">Own ship's link to an AIS vessel, or <see langword="null"/> without AIS support.</param>
    public OwnShipPickCardViewModel(OwnShipSection section, Action openOwnShip, Action centre, IOwnShipVesselLink? vesselLink)
    {
        ArgumentNullException.ThrowIfNull(section);
        ArgumentNullException.ThrowIfNull(openOwnShip);
        ArgumentNullException.ThrowIfNull(centre);
        IsSimulated = section.IsSimulated;
        OpenOwnShipCommand = new RelayCommand(openOwnShip);
        CentreCommand = new RelayCommand(centre);
        var vessel = vesselLink?.Status;
        CanRelease = vessel is not null;
        VesselText = vessel is null ? string.Empty : OwnShipText.VesselSource(vessel);
        ReleaseCommand = new RelayCommand(() =>
        {
            vesselLink?.Release();
            CanRelease = false;
            OnPropertyChanged(nameof(CanRelease));
        });

        var rows = new List<OwnShipPickCardRow>();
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

    /// <summary>"Simulated position. Distances and closest approaches are measured from here."</summary>
    public string Sentence => IsSimulated ? Strings.OwnShipCard_SimulatedSentence : Strings.OwnShipCard_Sentence;

    /// <summary>COG, SOG, length and beam.</summary>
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
