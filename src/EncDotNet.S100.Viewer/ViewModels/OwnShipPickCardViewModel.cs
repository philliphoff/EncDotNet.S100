using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// Object information on own ship (own-ship UX design P8): "Own ship" with a
/// SIMULATED chip, a sentence saying what it is for, its course, speed and
/// size, and Open own ship and Centre.
/// </summary>
internal sealed class OwnShipPickCardViewModel : ViewModelBase
{
    /// <summary>Creates the card.</summary>
    /// <param name="section">The picked own ship.</param>
    /// <param name="openOwnShip">Opens the Own ship panel.</param>
    /// <param name="centre">Centres the chart on own ship.</param>
    public OwnShipPickCardViewModel(OwnShipSection section, Action openOwnShip, Action centre)
    {
        ArgumentNullException.ThrowIfNull(section);
        ArgumentNullException.ThrowIfNull(openOwnShip);
        ArgumentNullException.ThrowIfNull(centre);
        IsSimulated = section.IsSimulated;
        OpenOwnShipCommand = new RelayCommand(openOwnShip);
        CentreCommand = new RelayCommand(centre);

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
}

/// <summary>A label and value on the own-ship card.</summary>
/// <param name="Label">"COG".</param>
/// <param name="Value">"057.0°T".</param>
internal sealed record OwnShipPickCardRow(string Label, string Value);
