using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.S123.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.S123.Validation;

/// <summary>
/// The default <see cref="ValidationRuleSet{TModel}"/> for an S-123
/// <see cref="S123RadioServicesDataset"/>. Rule identifiers are
/// <c>S123-R-{clause}</c>, where the clause is the S-123 Edition 2.0.0
/// Product Specification clause the rule checks, or <c>FC</c> for a rule
/// taken from the S-123 Feature Catalogue Edition 2.0.0.
/// </summary>
/// <remarks>
/// These rules check one dataset in isolation. They are not the S-158:123
/// validation checks, which upstream publishes separately.
/// </remarks>
public static class S123RadioServicesRules
{
    /// <summary>
    /// The attributes each feature or information type must carry: the
    /// bindings with a lower multiplicity of 1 in the S-123 Feature Catalogue
    /// Edition 2.0.0 (S-123 Edition 2.0.0 §7.5, "All mandatory attributes are
    /// identified in the Feature Catalogue").
    /// </summary>
    internal static IReadOnlyDictionary<string, string[]> MandatoryAttributes { get; } =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            [S123FeatureTypes.GmdssArea] = ["idNAVAREA", "categoryOfGMDSSArea"],
            [S123FeatureTypes.MetArea] = ["idMETAREA"],
            [S123FeatureTypes.NavArea] = ["idNAVAREA"],
            [S123FeatureTypes.NavtexServiceArea] = ["typeOfNAVTEXService", "idNAVAREA", "transmitterIdentificationCharacter"],
            [S123FeatureTypes.WeatherForecastAndWarningArea] = ["categoryOfForecastOrWarningArea"],
            [S123FeatureTypes.DataCoverage] = ["maximumDisplayScale", "minimumDisplayScale"],
            [S123InformationTypes.BroadcastDetails] = ["broadcastContent"],
            [S123InformationTypes.RadioControlCentre] = ["isMRCC", "acceptAMVER"],
            [S123InformationTypes.ServiceHours] = ["scheduleByDayOfWeek"],
            [S123InformationTypes.TransmissionDetails] = ["radioChannelDetails"],
        };

    /// <summary>
    /// The geometry primitives each feature type permits (S-123 Feature
    /// Catalogue Edition 2.0.0, <c>permittedPrimitives</c>).
    /// </summary>
    internal static IReadOnlyDictionary<string, S100GeometryType[]> PermittedPrimitives { get; } =
        new Dictionary<string, S100GeometryType[]>(StringComparer.Ordinal)
        {
            [S123FeatureTypes.ConnectivitySubscriptionArea] = [S100GeometryType.Surface, S100GeometryType.Point],
            [S123FeatureTypes.GmdssArea] = [S100GeometryType.Surface],
            [S123FeatureTypes.IndeterminateZone] = [S100GeometryType.Surface],
            [S123FeatureTypes.MetArea] = [S100GeometryType.Surface],
            [S123FeatureTypes.NavArea] = [S100GeometryType.Surface],
            [S123FeatureTypes.NavtexServiceArea] = [S100GeometryType.Surface],
            [S123FeatureTypes.RadioServiceArea] = [S100GeometryType.Surface],
            [S123FeatureTypes.RadioStation] = [S100GeometryType.Point],
            [S123FeatureTypes.SearchAndRescueRegion] = [S100GeometryType.Surface],
            [S123FeatureTypes.WeatherForecastAndWarningArea] = [S100GeometryType.Surface],
            [S123FeatureTypes.RadioServiceAreaAggregate] = [S100GeometryType.None],
            [S123FeatureTypes.DataCoverage] = [S100GeometryType.Surface],
            [S123FeatureTypes.QualityOfNonBathymetricData] = [S100GeometryType.Surface],
        };

    /// <summary>
    /// The information type each information association role must reach
    /// (S-123 Feature Catalogue Edition 2.0.0 information bindings).
    /// </summary>
    internal static IReadOnlyDictionary<string, string> InformationRoleTargets { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["theTransmissionDetails"] = S123InformationTypes.TransmissionDetails,
            ["theBroadcastDetails"] = S123InformationTypes.BroadcastDetails,
            ["theContactDetails"] = S123InformationTypes.ContactDetails,
            ["theServiceHours"] = S123InformationTypes.ServiceHours,
            ["coordinatingAuthority"] = S123InformationTypes.Authority,
            ["connectivityServiceProvider"] = S123InformationTypes.Authority,
            ["theControlCentre"] = S123InformationTypes.RadioControlCentre,
            ["theTMAS"] = S123InformationTypes.TelemedicalAssistanceService,
            ["theQoS"] = S123InformationTypes.ConnectivityQualityOfService,
            ["partialWorkingDay"] = S123InformationTypes.NonStandardWorkingDay,
        };

    /// <summary>
    /// <c>S123-R-7.5</c>: every mandatory attribute of a feature or
    /// information type has a value (S-123 Edition 2.0.0 §7.5 and §7.6).
    /// </summary>
    public static IValidationRule<S123RadioServicesDataset> MandatoryAttributesPresent { get; } =
        ValidationRuleBuilder.RuleFor<S123RadioServicesDataset>("S123-R-7.5")
            .WithDescription("Mandatory attributes (lower multiplicity 1 in the Feature Catalogue) must have a value.")
            .WithSeverity(ValidationSeverity.Error)
            .Yield((dataset, _) =>
            {
                var findings = new List<ValidationFinding>();
                foreach (var item in dataset.Features.Cast<S123Object>().Concat(dataset.InformationTypes))
                {
                    if (!MandatoryAttributes.TryGetValue(item.Code, out var codes))
                        continue;
                    foreach (var code in codes)
                    {
                        if (item.Attributes.Contains(code) || item.Attributes.GetComplex(code).Count > 0)
                            continue;
                        findings.Add(new ValidationFinding
                        {
                            RuleId = "S123-R-7.5",
                            Severity = ValidationSeverity.Error,
                            Message = $"{item.Code} '{item.Id}' has no value for mandatory attribute '{code}'.",
                            RelatedFeatureId = item.Id,
                        });
                    }
                }

                return findings;
            })
            .Build();

    /// <summary>
    /// <c>S123-R-4.6</c>: every feature has a geometry of a primitive its
    /// type permits; an aggregate has none (S-123 Edition 2.0.0 §4.6; S-123
    /// Feature Catalogue Edition 2.0.0 <c>permittedPrimitives</c>).
    /// </summary>
    public static IValidationRule<S123RadioServicesDataset> GeometryPrimitivePermitted { get; } =
        ValidationRuleBuilder.RuleFor<S123RadioServicesDataset>("S123-R-4.6")
            .WithDescription("A feature's geometry must be a primitive its feature type permits.")
            .WithSeverity(ValidationSeverity.Error)
            .Yield((dataset, _) =>
            {
                var findings = new List<ValidationFinding>();
                foreach (var feature in dataset.Features)
                {
                    if (!PermittedPrimitives.TryGetValue(feature.Code, out var permitted)
                        || permitted.Contains(feature.GeometryType))
                    {
                        continue;
                    }

                    findings.Add(new ValidationFinding
                    {
                        RuleId = "S123-R-4.6",
                        Severity = ValidationSeverity.Error,
                        Message = feature.GeometryType == S100GeometryType.None
                            ? $"{feature.Code} '{feature.Id}' has no geometry; it needs a {string.Join(" or ", permitted).ToLowerInvariant()}."
                            : $"{feature.Code} '{feature.Id}' is encoded as a {feature.GeometryType.ToString().ToLowerInvariant()}, which its type doesn't permit.",
                        RelatedFeatureId = feature.Id,
                    });
                }

                return findings;
            })
            .Build();

    /// <summary>
    /// <c>S123-R-7.7</c>: <c>gml:id</c> values are unique within the dataset
    /// (S-123 Edition 2.0.0 §7.7).
    /// </summary>
    public static IValidationRule<S123RadioServicesDataset> UniqueIdentifiers { get; } =
        ValidationRuleBuilder.RuleFor<S123RadioServicesDataset>("S123-R-7.7")
            .WithDescription("Feature and information type gml:id values must be unique within the dataset.")
            .WithSeverity(ValidationSeverity.Error)
            .Yield((dataset, _) =>
            {
                var findings = new List<ValidationFinding>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var item in dataset.InformationTypes.Cast<S123Object>().Concat(dataset.Features))
                {
                    if (string.IsNullOrEmpty(item.Id))
                    {
                        findings.Add(new ValidationFinding
                        {
                            RuleId = "S123-R-7.7",
                            Severity = ValidationSeverity.Error,
                            Message = $"A {item.Code} has no gml:id.",
                        });
                    }
                    else if (!seen.Add(item.Id))
                    {
                        findings.Add(new ValidationFinding
                        {
                            RuleId = "S123-R-7.7",
                            Severity = ValidationSeverity.Error,
                            Message = $"Duplicate gml:id '{item.Id}' ({item.Code}).",
                            RelatedFeatureId = item.Id,
                        });
                    }
                }

                return findings;
            })
            .Build();

    /// <summary>
    /// <c>S123-R-7.7-REF</c>: every association references an object in the
    /// dataset by its <c>gml:id</c> (S-123 Edition 2.0.0 §7.7).
    /// </summary>
    public static IValidationRule<S123RadioServicesDataset> ReferencesResolved { get; } =
        ValidationRuleBuilder.RuleFor<S123RadioServicesDataset>("S123-R-7.7-REF")
            .WithDescription("Every association must reference an object in the dataset.")
            .WithSeverity(ValidationSeverity.Error)
            .Yield((dataset, _) => dataset.UnresolvedAssociations.Select(u => new ValidationFinding
            {
                RuleId = "S123-R-7.7-REF",
                Severity = ValidationSeverity.Error,
                Message = $"{u.Source.Code} '{u.Source.Id}' {u.Association.Role} references '{u.Association.TargetId}', which isn't in the dataset.",
                RelatedFeatureId = u.Source.Id,
            }).ToList())
            .Build();

    /// <summary>
    /// <c>S123-R-FC-ROLE</c>: an information association reaches the
    /// information type its role binds (S-123 Feature Catalogue Edition 2.0.0
    /// information bindings, e.g. <c>theTransmissionDetails</c> reaches a
    /// <c>TransmissionDetails</c>).
    /// </summary>
    public static IValidationRule<S123RadioServicesDataset> AssociationTargetsMatchRoles { get; } =
        ValidationRuleBuilder.RuleFor<S123RadioServicesDataset>("S123-R-FC-ROLE")
            .WithDescription("An information association must reach the information type its role binds.")
            .WithSeverity(ValidationSeverity.Warning)
            .Yield((dataset, _) =>
            {
                var findings = new List<ValidationFinding>();
                foreach (var item in dataset.Features.Cast<S123Object>().Concat(dataset.InformationTypes))
                {
                    foreach (var association in item.Associations)
                    {
                        if (association.Target is not { } target
                            || !InformationRoleTargets.TryGetValue(association.Role, out var expected)
                            || target.Code == expected)
                        {
                            continue;
                        }

                        findings.Add(new ValidationFinding
                        {
                            RuleId = "S123-R-FC-ROLE",
                            Severity = ValidationSeverity.Warning,
                            Message = $"{item.Code} '{item.Id}' {association.Role} reaches {target.Code} '{target.Id}'; the Feature Catalogue binds it to {expected}.",
                            RelatedFeatureId = item.Id,
                        });
                    }
                }

                return findings;
            })
            .Build();

    /// <summary>
    /// <c>S123-R-FC-NAVTEX</c>: a NAVTEX transmitter identification character
    /// is a single letter A–Z (S-123 Feature Catalogue Edition 2.0.0,
    /// <c>transmitterIdentificationCharacter</c>: "a single unique letter").
    /// </summary>
    public static IValidationRule<S123RadioServicesDataset> NavtexCharacterIsLetter { get; } =
        ValidationRuleBuilder.RuleFor<S123RadioServicesDataset>("S123-R-FC-NAVTEX")
            .WithDescription("A NAVTEX transmitter identification character must be a single letter A-Z.")
            .WithSeverity(ValidationSeverity.Error)
            .Yield((dataset, _) => dataset.ServiceAreas
                .Where(a => a.TransmitterIdentificationCharacter is { } c
                    && !(c.Length == 1 && c[0] is >= 'A' and <= 'Z'))
                .Select(a => new ValidationFinding
                {
                    RuleId = "S123-R-FC-NAVTEX",
                    Severity = ValidationSeverity.Error,
                    Message = $"{a.Code} '{a.Id}' has transmitter identification character '{a.TransmitterIdentificationCharacter}'; it must be one letter A-Z.",
                    RelatedFeatureId = a.Id,
                }).ToList())
            .Build();

    /// <summary>
    /// <c>S123-R-FC-MMSI</c>: an MMSI is nine digits (S-123 Feature Catalogue
    /// Edition 2.0.0, <c>mMSICode</c>: "a series of nine digits").
    /// </summary>
    public static IValidationRule<S123RadioServicesDataset> MmsiIsNineDigits { get; } =
        ValidationRuleBuilder.RuleFor<S123RadioServicesDataset>("S123-R-FC-MMSI")
            .WithDescription("An MMSI code must be nine digits.")
            .WithSeverity(ValidationSeverity.Warning)
            .Yield((dataset, _) =>
            {
                var codes = dataset.RadioStations.SelectMany(s => s.MmsiCodes.Select(m => (Item: (S123Object)s, Mmsi: m)))
                    .Concat(dataset.InformationTypes.OfType<S123ContactDetails>()
                        .Where(c => c.Mmsi is not null)
                        .Select(c => (Item: (S123Object)c, Mmsi: c.Mmsi ?? string.Empty)));
                return codes
                    .Where(x => !(x.Mmsi.Length == 9 && x.Mmsi.All(char.IsAsciiDigit)))
                    .Select(x => new ValidationFinding
                    {
                        RuleId = "S123-R-FC-MMSI",
                        Severity = ValidationSeverity.Warning,
                        Message = $"{x.Item.Code} '{x.Item.Id}' has MMSI '{x.Mmsi}'; an MMSI is nine digits.",
                        RelatedFeatureId = x.Item.Id,
                    }).ToList();
            })
            .Build();

    /// <summary>
    /// <c>S123-R-7.8</c>: the dataset has a <c>DataCoverage</c> feature
    /// (S-123 Edition 2.0.0 §7.8, "All areas of a dataset must be covered by a
    /// DataCoverage meta feature").
    /// </summary>
    public static IValidationRule<S123RadioServicesDataset> DataCoveragePresent { get; } =
        ValidationRuleBuilder.RuleFor<S123RadioServicesDataset>("S123-R-7.8")
            .WithDescription("The dataset must have a DataCoverage meta feature.")
            .WithSeverity(ValidationSeverity.Warning)
            .Yield((dataset, _) => dataset.Features.Any(f => f.Code == S123FeatureTypes.DataCoverage)
                ? []
                : [new ValidationFinding
                {
                    RuleId = "S123-R-7.8",
                    Severity = ValidationSeverity.Warning,
                    Message = "The dataset has no DataCoverage feature.",
                }])
            .Build();

    /// <summary>
    /// <c>S123-R-4.6-RING</c>: every surface ring is closed and has at least
    /// four positions (S-123 Edition 2.0.0 §4.6.1, "Areas are represented by
    /// a closed loop").
    /// </summary>
    public static IValidationRule<S123RadioServicesDataset> SurfaceRingsClosed { get; } =
        ValidationRuleBuilder.RuleFor<S123RadioServicesDataset>("S123-R-4.6-RING")
            .WithDescription("Surface rings must be closed and have at least four positions.")
            .WithSeverity(ValidationSeverity.Error)
            .Yield((dataset, _) =>
            {
                var findings = new List<ValidationFinding>();
                foreach (var feature in dataset.Features)
                {
                    var source = feature.Source;
                    Check(feature, "exterior ring", source.ExteriorRing);
                    foreach (var ring in source.InteriorRings)
                        Check(feature, "interior ring", ring);
                }

                return findings;

                void Check(S123FeatureRecord feature, string label, IReadOnlyList<GeoPosition> ring)
                {
                    if (ring.Count == 0)
                        return;
                    var closed = ring.Count >= 4
                        && Math.Abs(ring[0].Latitude - ring[^1].Latitude) <= 1e-9
                        && Math.Abs(ring[0].Longitude - ring[^1].Longitude) <= 1e-9;
                    if (closed)
                        return;
                    findings.Add(new ValidationFinding
                    {
                        RuleId = "S123-R-4.6-RING",
                        Severity = ValidationSeverity.Error,
                        Message = $"{feature.Code} '{feature.Id}' {label} isn't closed or has fewer than four positions.",
                        Point = ring[0],
                        RelatedFeatureId = feature.Id,
                    });
                }
            })
            .Build();

    /// <summary>
    /// <c>S123-R-4.5</c>: every position is a valid WGS 84 latitude and
    /// longitude (S-123 Edition 2.0.0 §4.5 and §4.6.3: EPSG:4326).
    /// </summary>
    public static IValidationRule<S123RadioServicesDataset> CoordinatesInRange { get; } =
        ValidationRuleBuilder.RuleFor<S123RadioServicesDataset>("S123-R-4.5")
            .WithDescription("Positions must be valid WGS 84 latitudes and longitudes.")
            .WithSeverity(ValidationSeverity.Error)
            .Yield((dataset, _) =>
            {
                var findings = new List<ValidationFinding>();
                foreach (var feature in dataset.Features)
                {
                    var s = feature.Source;
                    var bad = s.Points
                        .Concat(s.Curves.SelectMany(c => c))
                        .Concat(s.ExteriorRing)
                        .Concat(s.InteriorRings.SelectMany(r => r))
                        .FirstOrDefault(p => p.Latitude is < -90 or > 90 || p.Longitude is < -180 or > 180);
                    if (bad == default)
                        continue;
                    findings.Add(new ValidationFinding
                    {
                        RuleId = "S123-R-4.5",
                        Severity = ValidationSeverity.Error,
                        Message = $"{feature.Code} '{feature.Id}' has a position outside WGS 84 ranges ({bad.Latitude}, {bad.Longitude}).",
                        RelatedFeatureId = feature.Id,
                    });
                }

                return findings;
            })
            .Build();

    /// <summary>
    /// <c>S123-GML-GEOM-REF</c>: every geometry property given by reference
    /// (<c>xlink:href</c>) names a geometry in the dataset (S-100 Part 10b
    /// §10b-10.1.4; S-123 Edition 2.0.0 §4.6.3).
    /// </summary>
    public static IValidationRule<S123RadioServicesDataset> GeometryReferencesResolved { get; } =
        GmlGeometryReferenceRules.UnresolvedReferences<S123RadioServicesDataset>(
            "S-123",
            model => model.Source.UnresolvedGeometryReferences,
            model => model.DatasetIdentifier);

    /// <summary>The default rule set for S-123 datasets.</summary>
    public static ValidationRuleSet<S123RadioServicesDataset> Default { get; } = new(
        MandatoryAttributesPresent,
        GeometryPrimitivePermitted,
        UniqueIdentifiers,
        ReferencesResolved,
        AssociationTargetsMatchRoles,
        NavtexCharacterIsLetter,
        MmsiIsNineDigits,
        DataCoveragePresent,
        SurfaceRingsClosed,
        CoordinatesInRange,
        GeometryReferencesResolved);

    /// <summary>Runs <see cref="Default"/> against <paramref name="dataset"/>.</summary>
    /// <param name="dataset">The typed dataset.</param>
    /// <param name="context">Optional validation context.</param>
    public static ValidationReport Validate(S123RadioServicesDataset dataset, ValidationContext? context = null)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        return Default.Run(dataset, context);
    }
}
