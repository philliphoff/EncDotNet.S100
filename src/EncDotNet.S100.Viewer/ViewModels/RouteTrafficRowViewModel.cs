using System.Globalization;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Routing;
using EncDotNet.S100.Viewer.Services.RouteTraffic;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>A vessel in the Routes panel's Traffic ahead.</summary>
internal sealed class RouteTrafficRowViewModel : ViewModelBase
{
    /// <summary>An approach closer in time than this is now.</summary>
    internal static readonly TimeSpan Now = TimeSpan.FromSeconds(30);

    /// <summary>Creates an empty row; <see cref="Update"/> fills it.</summary>
    /// <param name="mmsi">The vessel.</param>
    public RouteTrafficRowViewModel(uint mmsi)
    {
        Mmsi = mmsi;
    }

    /// <summary>The vessel.</summary>
    public uint Mmsi { get; }

    /// <summary>The vessel's name, or its MMSI.</summary>
    public string Title { get; private set; } = string.Empty;

    /// <summary>The leg, and where the vessel comes from.</summary>
    public string Meta { get; private set; } = string.Empty;

    /// <summary>The predicted distance.</summary>
    public string Distance { get; private set; } = string.Empty;

    /// <summary>The predicted time.</summary>
    public string Time { get; private set; } = string.Empty;

    /// <summary>The vessel's type, for the icon's colour.</summary>
    public AisShipTypeClass ShipTypeClass { get; private set; }

    /// <summary>Whether it's the selected vessel.</summary>
    public bool IsSelected { get; private set; }

    /// <summary>The whole row, for a screen reader.</summary>
    public string AccessibleName => string.Join(", ", Title, Meta, Distance, Time);

    /// <summary>Shows a new prediction for the vessel.</summary>
    /// <param name="vessel">The vessel.</param>
    /// <param name="evaluatedAt">When it was predicted.</param>
    /// <param name="timeFormat">The format of <see cref="Time"/>.</param>
    /// <param name="isSelected">Whether it's the selected vessel.</param>
    public void Update(RouteTrafficVessel vessel, DateTimeOffset evaluatedAt, TimeFormat timeFormat, bool isSelected)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        Title = vessel.Name ?? string.Format(
            CultureInfo.CurrentCulture,
            Strings.RouteTraffic_MmsiFormat,
            vessel.Mmsi.ToString("000000000", CultureInfo.InvariantCulture));
        Meta = RouteTrafficViewModel.Leg(MetaFormat(vessel), vessel.Approach.LegIndex);
        Distance = string.Format(
            CultureInfo.CurrentCulture, Strings.RouteTraffic_DistanceFormat, vessel.Approach.Cpa.TotalNauticalMiles);
        Time = vessel.Approach.Tcpa < Now
            ? Strings.RouteTraffic_Now
            : PassageFormatting.FormatEta(vessel.Approach.TimeAtCpa, evaluatedAt, timeFormat);
        ShipTypeClass = vessel.ShipTypeClass;
        IsSelected = isSelected;
        OnPropertyChanged(string.Empty);
    }

    private static string MetaFormat(RouteTrafficVessel vessel) => vessel.IsStationary
        ? Strings.RouteTraffic_StationaryFormat
        : vessel.Approach.ApproachBearing.TotalDegrees switch
        {
            < 22.5 or >= 337.5 => Strings.RouteTraffic_FromAheadFormat,
            < 157.5 => Strings.RouteTraffic_FromStarboardFormat,
            < 202.5 => Strings.RouteTraffic_FromAsternFormat,
            _ => Strings.RouteTraffic_FromPortFormat,
        };
}
