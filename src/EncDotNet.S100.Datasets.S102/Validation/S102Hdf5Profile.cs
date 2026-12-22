using EncDotNet.S100.Hdf5;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.S102.Validation;

/// <summary>
/// What S-102 Ed 3.0.0 §10.2 says about the HDF5 encoding, for the generic
/// S-158:100 Part 10c checks (<see cref="S158Part100Hdf5Rules"/>).
/// </summary>
public static class S102Hdf5Profile
{
    private const Hdf5TypeClass Text = Hdf5TypeClass.String;
    private const Hdf5TypeClass Integer = Hdf5TypeClass.Integer;
    private const Hdf5TypeClass Float = Hdf5TypeClass.Float;
    private const Hdf5TypeClass Enumeration = Hdf5TypeClass.Enumeration;

    private const double FillValue = 1_000_000;

    // Table 10-4; QualityOfBathymetryCoverage has the same attributes (§10.2.8).
    private static readonly Hdf5AttributeRule[] ContainerAttributes =
    [
        new("dimension", Integer) { Size = 1, IsSigned = false, IsMandatory = true, AllowedValues = [2] },
        new("commonPointRule", Enumeration) { IsMandatory = true, AllowedValues = [2] },
        new("horizontalPositionUncertainty", Float) { Size = 4, IsMandatory = true, Minimum = 0, UnknownValue = -1 },
        new("verticalUncertainty", Float) { Size = 4, IsMandatory = true, Minimum = 0, UnknownValue = -1 },
        new("numInstances", Integer) { Size = 1, IsSigned = false, IsMandatory = true, Minimum = 1 },
        new("sequencingRule.type", Enumeration) { IsMandatory = true, AllowedValues = [1] },
        new("interpolationType", Enumeration) { IsMandatory = true, AllowedValues = [1] },
        new("dataOffsetCode", Enumeration) { IsMandatory = true, AllowedValues = [5] },
    ];

    // Table 10-6; QualityOfBathymetryCoverage.01 has the same attributes (§10.2.9).
    private static readonly Hdf5AttributeRule[] InstanceAttributes =
    [
        new("westBoundLongitude", Float) { Size = 4 },
        new("eastBoundLongitude", Float) { Size = 4 },
        new("southBoundLatitude", Float) { Size = 4 },
        new("northBoundLatitude", Float) { Size = 4 },
        new("numGRP", Integer) { Size = 1, IsSigned = false, IsMandatory = true, AllowedValues = [1] },
        new("gridOriginLongitude", Float) { Size = 8, IsMandatory = true },
        new("gridOriginLatitude", Float) { Size = 8, IsMandatory = true },
        new("gridSpacingLongitudinal", Float) { Size = 8, IsMandatory = true },
        new("gridSpacingLatitudinal", Float) { Size = 8, IsMandatory = true },
        new("numPointsLongitudinal", Integer) { Size = 4, IsSigned = false, IsMandatory = true },
        new("numPointsLatitudinal", Integer) { Size = 4, IsSigned = false, IsMandatory = true },
        new("verticalDatum", Integer) { Size = 2, IsSigned = false },
        // An enumeration in Table 10-2, an 8-bit integer in Table 10-6.
        new("verticalDatumReference", Integer) { Size = 1, IsSigned = false, AcceptsEnumeration = true, AllowedValues = [1] },
    ];

    /// <summary>The profile of S-102 Ed 3.0.0.</summary>
    public static Hdf5ProductProfile Default { get; } = new()
    {
        Product = "S-102",
        Edition = new Version(3, 0),
        // Table 10-2.
        RootAttributes =
        [
            new("horizontalCRS", Integer) { Size = 4, IsMandatory = true },
            new("westBoundLongitude", Float) { Size = 4, IsMandatory = true, Minimum = -180, Maximum = 180 },
            new("eastBoundLongitude", Float) { Size = 4, IsMandatory = true, Minimum = -180, Maximum = 180 },
            new("southBoundLatitude", Float) { Size = 4, IsMandatory = true, Minimum = -90, Maximum = 90 },
            new("northBoundLatitude", Float) { Size = 4, IsMandatory = true, Minimum = -90, Maximum = 90 },
            new("verticalCS", Integer) { Size = 4, IsMandatory = true, AllowedValues = [6498] },
            new("verticalCoordinateBase", Enumeration) { IsMandatory = true, AllowedValues = [2] },
            new("verticalDatumReference", Enumeration) { IsMandatory = true, AllowedValues = [1] },
            new("verticalDatum", Integer) { Size = 2, IsSigned = false, IsMandatory = true },
        ],
        IsHorizontalCrsAllowed = S102HorizontalCrs.IsAllowed,
        AllowedHorizontalCrs = S102HorizontalCrs.AllowedDescription,
        VerticalDatums = [.. Enumerable.Range(1, 30).Select(d => (long)d), 44],
        Features =
        [
            new()
            {
                Code = "BathymetryCoverage",
                DataCodingFormats = [2],
                // Table 10-3.
                Attributes =
                [
                    new("depth", Float, IsMandatory: true) { FillValue = FillValue, Lower = -14, Upper = 11050 },
                    new("uncertainty", Float, IsMandatory: false) { FillValue = FillValue, Lower = 0 },
                ],
                ContainerAttributes = ContainerAttributes,
                InstanceAttributes = InstanceAttributes,
                // Table 10-7.
                ValuesGroupAttributes =
                [
                    new("minimumDepth", Float) { Size = 4, IsMandatory = true },
                    new("maximumDepth", Float) { Size = 4, IsMandatory = true },
                    new("minimumUncertainty", Float) { Size = 4, IsMandatory = true, Minimum = 0 },
                    new("maximumUncertainty", Float) { Size = 4, IsMandatory = true, Minimum = 0 },
                    new("timePoint", Text) { IsMandatory = true, RequiredText = "00010101T000000Z" },
                ],
                OrderedAttributes = [("minimumDepth", "maximumDepth"), ("minimumUncertainty", "maximumUncertainty")],
            },
            new()
            {
                Code = "QualityOfBathymetryCoverage",
                DataCodingFormats = [9],
                HasPlainValues = true,
                Attributes = [new("iD", Integer, IsMandatory: true) { FillValue = 0, Lower = 1 }],
                ContainerAttributes = ContainerAttributes,
                InstanceAttributes = InstanceAttributes,
                // Table 10-8.
                FeatureAttributeTableColumns =
                [
                    "dataAssessment",
                    "featuresDetected.leastDepthOfDetectedFeaturesMeasured",
                    "featuresDetected.significantFeaturesDetected",
                    "featuresDetected.sizeOfFeaturesDetected",
                    "featureSizeVar",
                    "fullSeafloorCoverageAchieved",
                    "bathyCoverage",
                    "zoneOfConfidence.horizontalPositionUncertainty.uncertaintyFixed",
                    "zoneOfConfidence.horizontalPositionUncertainty.uncertaintyVariableFactor",
                    "surveyDateRange.dateStart",
                    "surveyDateRange.dateEnd",
                    "sourceSurveyID",
                    "surveyAuthority",
                    "typeOfBathymetricEstimationUncertainty",
                ],
            },
        ],
    };
}
