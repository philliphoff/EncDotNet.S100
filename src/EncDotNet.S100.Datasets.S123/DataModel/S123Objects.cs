using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;

namespace EncDotNet.S100.Datasets.S123.DataModel;

/// <summary>
/// An association from an S-123 object to another, by its role name
/// (S-123 Feature Catalogue Edition 2.0.0 roles, such as
/// <c>theTransmissionDetails</c>, <c>theContactDetails</c> or
/// <c>serviceProvider</c>), with the target resolved when it's in the
/// dataset.
/// </summary>
public sealed class S123Association
{
    /// <summary>The role name: the element that carried the <c>xlink:href</c>.</summary>
    public required string Role { get; init; }

    /// <summary>The referenced <c>gml:id</c>.</summary>
    public required string TargetId { get; init; }

    /// <summary>The referenced object, or <c>null</c> when the dataset has no object with <see cref="TargetId"/>.</summary>
    public S123Object? Target { get; internal set; }
}

/// <summary>A feature or information type of an S-123 dataset.</summary>
public abstract class S123Object
{
    /// <summary>The <c>gml:id</c>.</summary>
    public required string Id { get; init; }

    /// <summary>The feature or information type code, e.g. <c>"RadioStation"</c>.</summary>
    public required string Code { get; init; }

    /// <summary>The names (<c>featureName</c>), in encoded order.</summary>
    public IReadOnlyList<S123FeatureName> Names { get; init; } = [];

    /// <summary>The default display name, else the first name, else <c>null</c>.</summary>
    public string? Name => S123AttributeReading.PreferredName(Names);

    /// <summary>The attributes as encoded.</summary>
    public required S100AttributeSet Attributes { get; init; }

    /// <summary>The outgoing associations, in encoded order.</summary>
    public IReadOnlyList<S123Association> Associations { get; init; } = [];

    /// <summary>The resolved targets of the associations with role <paramref name="role"/>.</summary>
    /// <param name="role">The role name, e.g. <c>"theContactDetails"</c>.</param>
    public IReadOnlyList<S123Object> Associated(string role)
    {
        ArgumentNullException.ThrowIfNull(role);
        return [.. Associations.Where(a => a.Role == role).Select(a => a.Target).OfType<S123Object>()];
    }
}

/// <summary>A feature of an S-123 dataset.</summary>
public abstract class S123FeatureRecord : S123Object
{
    /// <summary>The parsed feature this record projects.</summary>
    public required S123Feature Source { get; init; }

    /// <summary>The geometry primitive.</summary>
    public S100GeometryType GeometryType => Source.GeometryType;

    /// <summary>
    /// The operational status (<c>status</c>), such as Permanent or Not in Use,
    /// or <c>null</c> when it isn't given.
    /// </summary>
    public S123ListedValue? Status => S123AttributeReading.Listed(Attributes, "status");
}

/// <summary>
/// A <c>RadioStation</c> (S-123 Feature Catalogue Edition 2.0.0; S-123
/// Edition 2.0.0 §4.2.1 "Radio stations and services").
/// </summary>
public sealed class S123RadioStation : S123FeatureRecord
{
    /// <summary>The position, or <c>null</c> when the station has no point geometry.</summary>
    public GeoPosition? Position => Source.Points.Count > 0 ? Source.Points[0] : null;

    /// <summary>The categories (<c>categoryOfRadioStation</c>), such as Radio Telephone Station or Differential GNSS.</summary>
    public IReadOnlyList<S123ListedValue> Categories { get; init; } = [];

    /// <summary>The estimated range of transmission in nautical miles (<c>estimatedRangeOfTransmission</c>), or <c>null</c>.</summary>
    public double? EstimatedRangeNauticalMiles { get; init; }

    /// <summary>The <c>transmissionContent</c> text, or <c>null</c>.</summary>
    public string? TransmissionContent { get; init; }

    /// <summary>The hours of watch (<c>hoursOfWatch</c>), or <c>null</c>.</summary>
    public string? HoursOfWatch { get; init; }

    /// <summary>Call signs (<c>radiocommunicationIdentifier/callSign</c>).</summary>
    public IReadOnlyList<string> CallSigns { get; init; } = [];

    /// <summary>MMSI codes (<c>radiocommunicationIdentifier/mMSICode</c>).</summary>
    public IReadOnlyList<string> MmsiCodes { get; init; } = [];

    /// <summary>Selective call numbers (<c>radiocommunicationIdentifier/selectiveCallNumber</c>).</summary>
    public IReadOnlyList<string> SelectiveCallNumbers { get; init; } = [];

    /// <summary>Coast station identification codes (<c>radiocommunicationIdentifier/coastStationIdentificationCode</c>).</summary>
    public IReadOnlyList<string> CoastStationIdentificationCodes { get; init; } = [];
}

/// <summary>
/// A service or responsibility area: <c>NAVAREA</c>, <c>METAREA</c>,
/// <c>GMDSSArea</c>, <c>NAVTEXServiceArea</c>, <c>RadioServiceArea</c>,
/// <c>SearchAndRescueRegion</c>, <c>WeatherForecastAndWarningArea</c>,
/// <c>ConnectivitySubscriptionArea</c> or <c>IndeterminateZone</c> (S-123
/// Edition 2.0.0 §4.2.1 "Specific service area types").
/// </summary>
public sealed class S123ServiceArea : S123FeatureRecord
{
    /// <summary>
    /// The area identifier: <c>idNAVAREA</c> (NAVAREA, GMDSS and NAVTEX areas)
    /// or <c>idMETAREA</c> (METAREA, weather forecast areas), or <c>null</c>.
    /// </summary>
    public string? AreaIdentifier { get; init; }

    /// <summary>
    /// The area's category: <c>categoryOfGMDSSArea</c>, <c>typeOfNAVTEXService</c>,
    /// <c>categoryOfForecastOrWarningArea</c> or <c>categoryOfConnectivitySubscription</c>,
    /// or <c>null</c>.
    /// </summary>
    public S123ListedValue? Category { get; init; }

    /// <summary>The NAVTEX transmitter identification character (B1), or <c>null</c>.</summary>
    public string? TransmitterIdentificationCharacter { get; init; }

    /// <summary>The <c>nationality</c>, or <c>null</c>.</summary>
    public string? Nationality { get; init; }
}

/// <summary>
/// Any other S-123 feature: <c>RadioServiceAreaAggregate</c>, the meta
/// features <c>DataCoverage</c> and <c>QualityOfNonBathymetricData</c>, or a
/// code the Feature Catalogue doesn't define.
/// </summary>
public sealed class S123OtherFeature : S123FeatureRecord
{
    /// <summary>Whether <see cref="S123Object.Code"/> is a feature type of the S-123 Feature Catalogue Edition 2.0.0.</summary>
    public bool IsKnownType => S123FeatureTypes.All.Contains(Code);
}

/// <summary>An information type of an S-123 dataset.</summary>
public abstract class S123InformationRecord : S123Object
{
    /// <summary>The parsed information type this record projects.</summary>
    public required S123InformationType Source { get; init; }
}

/// <summary>
/// <c>TransmissionDetails</c>: the frequencies, channels, band and emission
/// of a radio service (S-123 Feature Catalogue Edition 2.0.0).
/// </summary>
public sealed class S123TransmissionDetails : S123InformationRecord
{
    /// <summary>The services (<c>typeOfRadioService</c>), such as DSC or NAVTEX.</summary>
    public IReadOnlyList<S123ListedValue> RadioServices { get; init; } = [];

    /// <summary>The band (<c>frequencyBand</c>), such as VHF, or <c>null</c>.</summary>
    public S123ListedValue? FrequencyBand { get; init; }

    /// <summary>The ITU class of emission (<c>classOfEmission</c>), such as <c>"G1D"</c>, or <c>null</c>.</summary>
    public string? ClassOfEmission { get; init; }

    /// <summary>The <c>communicationStandard</c>, or <c>null</c>.</summary>
    public string? CommunicationStandard { get; init; }

    /// <summary>The channels (<c>radioChannelDetails</c>; at least one, S-123 FC).</summary>
    public IReadOnlyList<S123RadioChannel> Channels { get; init; } = [];
}

/// <summary>
/// <c>BroadcastDetails</c>: what a service broadcasts and when (S-123
/// Feature Catalogue Edition 2.0.0).
/// </summary>
public sealed class S123BroadcastDetails : S123InformationRecord
{
    /// <summary>The broadcast content types (<c>broadcastContent/typeOfBroadcastContent</c>).</summary>
    public IReadOnlyList<S123ListedValue> ContentTypes { get; init; } = [];

    /// <summary>The <c>categoryOfBroadcastCommunication</c>, or <c>null</c>.</summary>
    public S123ListedValue? Category { get; init; }

    /// <summary>The broadcast languages (<c>language</c>).</summary>
    public IReadOnlyList<string> Languages { get; init; } = [];

    /// <summary>The transmission times (<c>timesOfTransmission</c>).</summary>
    public IReadOnlyList<S123TransmissionTimes> TransmissionTimes { get; init; } = [];

    /// <summary>The weekly times (<c>timeIntervalsByDayOfWeek</c>).</summary>
    public IReadOnlyList<S123TimeIntervals> Intervals { get; init; } = [];
}

/// <summary>
/// <c>ContactDetails</c>: call name and sign, MMSI, telecommunications and
/// online resources (S-123 Feature Catalogue Edition 2.0.0).
/// </summary>
public sealed class S123ContactDetails : S123InformationRecord
{
    /// <summary>The <c>callName</c>, or <c>null</c>.</summary>
    public string? CallName { get; init; }

    /// <summary>The <c>callSign</c>, or <c>null</c>.</summary>
    public string? CallSign { get; init; }

    /// <summary>The <c>mMSICode</c>, or <c>null</c>.</summary>
    public string? Mmsi { get; init; }

    /// <summary>The <c>communicationChannel</c> values.</summary>
    public IReadOnlyList<string> Channels { get; init; } = [];

    /// <summary>The <c>contactInstructions</c>, or <c>null</c>.</summary>
    public string? Instructions { get; init; }

    /// <summary>The <c>telecommunications</c>.</summary>
    public IReadOnlyList<S123Telecommunication> Telecommunications { get; init; } = [];

    /// <summary>The <c>onlineResource</c> values.</summary>
    public IReadOnlyList<S123OnlineResource> OnlineResources { get; init; } = [];
}

/// <summary><c>ServiceHours</c>: the weekly schedule of a service (S-123 Feature Catalogue Edition 2.0.0).</summary>
public sealed class S123ServiceHours : S123InformationRecord
{
    /// <summary>The schedules (<c>scheduleByDayOfWeek</c>; at least one, S-123 FC).</summary>
    public IReadOnlyList<S123Schedule> Schedules { get; init; } = [];
}

/// <summary>
/// <c>RadioControlCentre</c>: a rescue co-ordination or radio control centre
/// (S-123 Feature Catalogue Edition 2.0.0; S-123 Edition 2.0.0 §4.2.1 "SAR and
/// Telemedical Assistance Service").
/// </summary>
public sealed class S123RadioControlCentre : S123InformationRecord
{
    /// <summary>Whether the centre is an MRCC (<c>isMRCC</c>, mandatory), or <c>null</c> when not encoded.</summary>
    public bool? IsMrcc { get; init; }

    /// <summary>Whether the centre accepts AMVER reports (<c>acceptAMVER</c>, mandatory), or <c>null</c> when not encoded.</summary>
    public bool? AcceptsAmver { get; init; }

    /// <summary>The <c>hoursOfWatch</c>, or <c>null</c>.</summary>
    public string? HoursOfWatch { get; init; }
}

/// <summary><c>Authority</c>: a responsible organisation (S-123 Feature Catalogue Edition 2.0.0).</summary>
public sealed class S123Authority : S123InformationRecord
{
    /// <summary>The <c>categoryOfAuthority</c>, or <c>null</c>.</summary>
    public S123ListedValue? Category { get; init; }
}

/// <summary>
/// <c>TelemedicalAssistanceService</c>: medical advice by radio (S-123 Feature
/// Catalogue Edition 2.0.0).
/// </summary>
public sealed class S123TelemedicalAssistanceService : S123InformationRecord
{
    /// <summary>The <c>contactInstructions</c>, or <c>null</c>.</summary>
    public string? Instructions { get; init; }

    /// <summary>The <c>languageInformation</c>, or <c>null</c>.</summary>
    public string? LanguageInformation { get; init; }

    /// <summary>The <c>telecommunications</c>.</summary>
    public IReadOnlyList<S123Telecommunication> Telecommunications { get; init; } = [];

    /// <summary>The <c>onlineResource</c> values.</summary>
    public IReadOnlyList<S123OnlineResource> OnlineResources { get; init; } = [];
}

/// <summary>
/// Any other information type: <c>Applicability</c>, the <c>AbstractRxN</c>
/// family, <c>NonStandardWorkingDay</c>, <c>ConnectivityQualityOfService</c>,
/// <c>SpatialQuality</c>, or a code the Feature Catalogue doesn't define.
/// </summary>
public sealed class S123OtherInformation : S123InformationRecord;
