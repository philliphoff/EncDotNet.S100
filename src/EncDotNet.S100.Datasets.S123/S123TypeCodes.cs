namespace EncDotNet.S100.Datasets.S123;

/// <summary>
/// The concrete feature type codes of the S-123 Feature Catalogue Edition
/// 2.0.0 (2026-09-01). The abstract <c>FeatureType</c> and
/// <c>FuzzyAreaAggregate</c> are not listed: they never appear in a dataset.
/// </summary>
public static class S123FeatureTypes
{
    /// <summary>Area of a connectivity (satellite, cellular, ad-hoc) subscription service; surface or point.</summary>
    public const string ConnectivitySubscriptionArea = "ConnectivitySubscriptionArea";

    /// <summary>GMDSS sea area A1–A4 (SOLAS IV/2); surface.</summary>
    public const string GmdssArea = "GMDSSArea";

    /// <summary>Area whose extent is uncertain, aggregated into a fuzzy area; surface.</summary>
    public const string IndeterminateZone = "IndeterminateZone";

    /// <summary>WMO METAREA for meteorological information; surface.</summary>
    public const string MetArea = "METAREA";

    /// <summary>IMO/IHO NAVAREA for navigational warnings; surface.</summary>
    public const string NavArea = "NAVAREA";

    /// <summary>Coverage area of a NAVTEX transmitter; surface.</summary>
    public const string NavtexServiceArea = "NAVTEXServiceArea";

    /// <summary>Area served by a radio service; surface.</summary>
    public const string RadioServiceArea = "RadioServiceArea";

    /// <summary>A radio station; point.</summary>
    public const string RadioStation = "RadioStation";

    /// <summary>Search and rescue region (IAMSAR); surface.</summary>
    public const string SearchAndRescueRegion = "SearchAndRescueRegion";

    /// <summary>Weather forecast or warning area; surface.</summary>
    public const string WeatherForecastAndWarningArea = "WeatherForecastAndWarningArea";

    /// <summary>Aggregate of radio service areas; no geometry.</summary>
    public const string RadioServiceAreaAggregate = "RadioServiceAreaAggregate";

    /// <summary>Meta feature: extent of the data; surface.</summary>
    public const string DataCoverage = "DataCoverage";

    /// <summary>Meta feature: quality of non-bathymetric data; surface.</summary>
    public const string QualityOfNonBathymetricData = "QualityOfNonBathymetricData";

    /// <summary>Every concrete feature type code, in Feature Catalogue order.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        ConnectivitySubscriptionArea, GmdssArea, IndeterminateZone, MetArea, NavArea,
        NavtexServiceArea, RadioServiceArea, RadioStation, SearchAndRescueRegion,
        WeatherForecastAndWarningArea, RadioServiceAreaAggregate, DataCoverage,
        QualityOfNonBathymetricData,
    ];
}

/// <summary>
/// The information type codes of the S-123 Feature Catalogue Edition 2.0.0
/// (2026-09-01). The reader tells information types from features with
/// <see cref="IsInformationType"/>, because S-123 encodes both in one
/// <c>members</c> container.
/// </summary>
public static class S123InformationTypes
{
    /// <summary>Applicability of a regulation, restriction or recommendation to vessels.</summary>
    public const string Applicability = "Applicability";

    /// <summary>An organisation with responsibility for a service.</summary>
    public const string Authority = "Authority";

    /// <summary>What a service broadcasts, and when.</summary>
    public const string BroadcastDetails = "BroadcastDetails";

    /// <summary>Quality of service of a connectivity subscription.</summary>
    public const string ConnectivityQualityOfService = "ConnectivityQualityOfService";

    /// <summary>Call sign, MMSI, telephone, e-mail and other contact details.</summary>
    public const string ContactDetails = "ContactDetails";

    /// <summary>Nautical information (an <c>AbstractRxN</c>).</summary>
    public const string NauticalInformation = "NauticalInformation";

    /// <summary>A day on which the normal service hours don't apply.</summary>
    public const string NonStandardWorkingDay = "NonStandardWorkingDay";

    /// <summary>A rescue co-ordination or radio control centre.</summary>
    public const string RadioControlCentre = "RadioControlCentre";

    /// <summary>Recommendations (an <c>AbstractRxN</c>).</summary>
    public const string Recommendations = "Recommendations";

    /// <summary>Regulations (an <c>AbstractRxN</c>).</summary>
    public const string Regulations = "Regulations";

    /// <summary>Restrictions (an <c>AbstractRxN</c>).</summary>
    public const string Restrictions = "Restrictions";

    /// <summary>The weekly schedule of a service.</summary>
    public const string ServiceHours = "ServiceHours";

    /// <summary>Spatial quality of a geometry.</summary>
    public const string SpatialQuality = "SpatialQuality";

    /// <summary>A telemedical assistance service (TMAS).</summary>
    public const string TelemedicalAssistanceService = "TelemedicalAssistanceService";

    /// <summary>Frequencies, channels, band and class of emission of a radio service.</summary>
    public const string TransmissionDetails = "TransmissionDetails";

    /// <summary>Every concrete information type code, in Feature Catalogue order.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        Applicability, Authority, BroadcastDetails, ConnectivityQualityOfService,
        ContactDetails, NauticalInformation, NonStandardWorkingDay, RadioControlCentre,
        Recommendations, Regulations, Restrictions, ServiceHours, SpatialQuality,
        TelemedicalAssistanceService, TransmissionDetails,
    ];

    // The abstract supertypes are listed too, so a producer that encodes one
    // by mistake still gets an information type, not a feature.
    private static readonly HashSet<string> Codes =
        new([.. All, "InformationType", "AbstractRxN"], StringComparer.Ordinal);

    /// <summary>
    /// Whether <paramref name="code"/> is an S-123 information type code
    /// (S-123 Feature Catalogue Edition 2.0.0).
    /// </summary>
    /// <param name="code">The element's local name.</param>
    public static bool IsInformationType(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        return Codes.Contains(code);
    }
}
