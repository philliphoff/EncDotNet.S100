using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Mcp.Tools;
using EncDotNet.S100.Mcp.Tools.Fleet;
using EncDotNet.S100.Mcp.Tools.Library;
using EncDotNet.S100.Mcp.Tools.Mutable;
using EncDotNet.S100.Mcp.Tools.Sonar;
using EncDotNet.S100.Mcp.Tools.Tides;
using EncDotNet.S100.Mcp.Tools.Watch;
using ModelContextProtocol;

namespace EncDotNet.S100.Mcp;

/// <summary>
/// The JSON options shared by the MCP tool wrappers: web defaults, compact,
/// nulls omitted, with source-generated metadata for every tool result and
/// <see cref="ToolError"/> (issue #764), chained with the MCP SDK's own
/// resolver for the protocol types.
/// </summary>
/// <remarks>
/// Hosts that add their own tools chain <see cref="TypeInfoResolver"/> after
/// metadata for their own types, so the shared results, errors and parameter
/// types stay resolvable without reflection.
/// </remarks>
public static class McpJson
{
    /// <summary>Metadata for the shared tool results, errors and parameter types, and the MCP protocol types.</summary>
    public static IJsonTypeInfoResolver TypeInfoResolver { get; } = JsonTypeInfoResolver.Combine(
        McpToolsJsonContext.Default.WithAddedModifier(AddSampledValuePolymorphism),
        McpJsonUtilities.DefaultOptions.TypeInfoResolver);

    /// <summary>The shared options.</summary>
    public static JsonSerializerOptions Options { get; } = CreateOptions();

    /// <summary>Serializes <paramref name="value"/> by its run-time type, which must be known to <paramref name="options"/>.</summary>
    internal static string SerializeByRuntimeType<T>(T value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(value, options.GetTypeInfo(value?.GetType() ?? typeof(T)));

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            WriteIndented = false,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            TypeInfoResolver = TypeInfoResolver,
        };
        options.MakeReadOnly();
        return options;
    }

    // SampledValue is declared without polymorphism attributes, so the
    // discriminator is attached here.
    private static void AddSampledValuePolymorphism(JsonTypeInfo typeInfo)
    {
        if (typeInfo.Type != typeof(SampledValue))
            return;

        typeInfo.PolymorphismOptions = new JsonPolymorphismOptions
        {
            TypeDiscriminatorPropertyName = "$kind",
            IgnoreUnrecognizedTypeDiscriminators = true,
            UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FallBackToBaseType,
            DerivedTypes =
            {
                new JsonDerivedType(typeof(DepthSample), "depth"),
                new JsonDerivedType(typeof(WaterLevelSample), "water_level"),
                new JsonDerivedType(typeof(WaterLevelStationSample), "water_level_station"),
                new JsonDerivedType(typeof(SurfaceCurrentSample), "surface_current"),
                new JsonDerivedType(typeof(SurfaceCurrentStationSample), "surface_current_station"),
                // The generic shape: any product without a typed shape of its
                // own (a weather grid, say) samples through it, so its fields
                // reach callers with no change here.
                new JsonDerivedType(typeof(CoverageFieldsSample), "fields"),
            },
        };
    }
}

/// <summary>Source-generated metadata for the MCP tool results, errors and parameters.</summary>
// Read-only tool results.
[JsonSerializable(typeof(ListDatasetsResult))]
[JsonSerializable(typeof(DescribeFeatureResult))]
[JsonSerializable(typeof(DescribeFeatureTypeResult))]
[JsonSerializable(typeof(SampleCoverageResult))]
[JsonSerializable(typeof(IdentifyFeaturesResult))]
[JsonSerializable(typeof(NearestFeaturesResult))]
[JsonSerializable(typeof(QueryFeaturesResult))]
[JsonSerializable(typeof(SearchFeaturesResult))]
[JsonSerializable(typeof(ChartedDepthSampleResult))]
[JsonSerializable(typeof(SampleProfileResult))]
[JsonSerializable(typeof(SampleCrossSectionResult))]
[JsonSerializable(typeof(ListSpecsResult))]
[JsonSerializable(typeof(ListTimeStepsResult))]
[JsonSerializable(typeof(CheckRouteResult))]
[JsonSerializable(typeof(CheckRouteRequest))]
// Mutating tool results.
[JsonSerializable(typeof(OpenDatasetResult))]
[JsonSerializable(typeof(ListDataSourcesResult))]
[JsonSerializable(typeof(AddDataSourceResult))]
[JsonSerializable(typeof(CloseDatasetResult))]
[JsonSerializable(typeof(CloseAllDatasetsResult))]
[JsonSerializable(typeof(SetPaletteResult))]
[JsonSerializable(typeof(SetDisplayCategoryResult))]
[JsonSerializable(typeof(SetDisplayModeResult))]
[JsonSerializable(typeof(SetTimeStepResult))]
[JsonSerializable(typeof(SetViewportResult))]
[JsonSerializable(typeof(RenderToImageResult))]
// Library tool results (#792).
[JsonSerializable(typeof(LibrarySourcesDto))]
[JsonSerializable(typeof(LibraryItemPage))]
[JsonSerializable(typeof(LibraryItemDetail))]
[JsonSerializable(typeof(KnownSourcesDto))]
[JsonSerializable(typeof(SecomServicesDto))]
[JsonSerializable(typeof(AddSourceResult))]
[JsonSerializable(typeof(RefreshResult))]
[JsonSerializable(typeof(LibraryActionResult))]
[JsonSerializable(typeof(RemoveSourceResult))]
[JsonSerializable(typeof(SetSourceOptionsResult))]
[JsonSerializable(typeof(LibraryIdleResult))]
// Shore watch tool results (#2051) and chart compliance tools (#2221).
[JsonSerializable(typeof(ListWatchAreasResult))]
[JsonSerializable(typeof(AddWatchAreaResult))]
[JsonSerializable(typeof(ListEncountersResult))]
[JsonSerializable(typeof(ListReportsResult))]
[JsonSerializable(typeof(AnswerReportResult))]
[JsonSerializable(typeof(ListAnchoredResult))]
[JsonSerializable(typeof(TagVesselResult))]
[JsonSerializable(typeof(ComplianceViolationsResultDto))]
[JsonSerializable(typeof(ComplianceZonesResultDto))]
[JsonSerializable(typeof(ComplianceRulesDto))]
[JsonSerializable(typeof(SetComplianceRulesRequest))]
[JsonSerializable(typeof(ComplianceViolationDto))]
[JsonSerializable(typeof(ComplianceZoneDto))]
[JsonSerializable(typeof(ComplianceSpeedLimitDto))]
[JsonSerializable(typeof(ComplianceDateRangeDto))]
// Fleet and voyage tool results, and the vessel they take (#2153).
[JsonSerializable(typeof(ListFleetsResult))]
[JsonSerializable(typeof(UpsertFleetResult))]
[JsonSerializable(typeof(AddFleetVesselResult))]
[JsonSerializable(typeof(FleetStatusResult))]
[JsonSerializable(typeof(AssignVoyageResult))]
[JsonSerializable(typeof(GetVoyageStatusResult))]
[JsonSerializable(typeof(CheckFleetRisksResult))]
[JsonSerializable(typeof(GetFleetAlertsResult))]
[JsonSerializable(typeof(AcknowledgeFleetAlertResult))]
[JsonSerializable(typeof(FleetVesselArgument))]
[JsonSerializable(typeof(FleetVesselArgument[]))]
// Live sonar tool results (#2140).
[JsonSerializable(typeof(GetSonarStatusResult))]
[JsonSerializable(typeof(SampleSonarDepthResult))]
[JsonSerializable(typeof(ListSonarFindingsResult))]
// Tide prediction tool results (#1452).
[JsonSerializable(typeof(ListTideStationsResult))]
[JsonSerializable(typeof(PredictTideResult))]
// Tidal current prediction tool results (#1454).
[JsonSerializable(typeof(ListCurrentStationsResult))]
[JsonSerializable(typeof(PredictCurrentResult))]
// Sampled values, written polymorphically.
[JsonSerializable(typeof(DepthSample))]
[JsonSerializable(typeof(WaterLevelSample))]
[JsonSerializable(typeof(WaterLevelStationSample))]
[JsonSerializable(typeof(SurfaceCurrentSample))]
[JsonSerializable(typeof(SurfaceCurrentStationSample))]
[JsonSerializable(typeof(CoverageFieldsSample))]
// plan_route (#1560, #1969, #1970, #1971, #1982).
[JsonSerializable(typeof(PlanRouteRequest))]
[JsonSerializable(typeof(PlanRouteAvoidZone))]
[JsonSerializable(typeof(PlanRouteResult))]
[JsonSerializable(typeof(PlanRouteWaterLevel))]
[JsonSerializable(typeof(PlanRouteBlockage))]
[JsonSerializable(typeof(PlanRouteAlternative))]
[JsonSerializable(typeof(PlanRouteWindowSummary))]
// repair_route (#1984).
[JsonSerializable(typeof(RepairRouteRequest))]
[JsonSerializable(typeof(RepairRouteResult))]
[JsonSerializable(typeof(RepairRouteLegResult))]
// Errors, written by their concrete type.
[JsonSerializable(typeof(InvalidArgument))]
[JsonSerializable(typeof(DatasetNotFound))]
[JsonSerializable(typeof(DatasetClosedDuringQuery))]
[JsonSerializable(typeof(NoDatasetCoversPoint))]
[JsonSerializable(typeof(FeatureNotFound))]
[JsonSerializable(typeof(SpecNotSupportedForTool))]
[JsonSerializable(typeof(FeatureCatalogueNotAvailable))]
[JsonSerializable(typeof(FeatureTypeNotFound))]
[JsonSerializable(typeof(OutOfBounds))]
[JsonSerializable(typeof(NoDataAtPoint))]
[JsonSerializable(typeof(NotSupportedYet))]
[JsonSerializable(typeof(GeometryInvalid))]
[JsonSerializable(typeof(TimeOutOfRange))]
[JsonSerializable(typeof(HostNotReady))]
[JsonSerializable(typeof(MapNotFound))]
[JsonSerializable(typeof(DatasetLoadFailed))]
[JsonSerializable(typeof(LibrarySourceNotFound))]
[JsonSerializable(typeof(LibraryItemNotFound))]
[JsonSerializable(typeof(LibraryChangeRejected))]
[JsonSerializable(typeof(WatchFeatureNotFound))]
[JsonSerializable(typeof(ReportNotFound))]
[JsonSerializable(typeof(FleetNotFound))]
[JsonSerializable(typeof(FleetVesselNotFound))]
[JsonSerializable(typeof(FleetAlertNotFound))]
[JsonSerializable(typeof(SonarOff))]
[JsonSerializable(typeof(NoSonarDepth))]
[JsonSerializable(typeof(TideCatalogueNotAvailable))]
[JsonSerializable(typeof(TideStationNotFound))]
[JsonSerializable(typeof(NoTideStationNear))]
[JsonSerializable(typeof(TideDatumNotAvailable))]
[JsonSerializable(typeof(CurrentStationNotFound))]
[JsonSerializable(typeof(NoCurrentStationNear))]
[JsonSerializable(typeof(CurrentStationNotPredictable))]
[JsonSerializable(typeof(NoStationWithinReach))]
[JsonSerializable(typeof(NoRoutePlanned))]
// Tool parameter types the SDK binds.
[JsonSerializable(typeof(JsonElement))]
[JsonSerializable(typeof(JsonElement?))]
[JsonSerializable(typeof(DateTimeOffset?))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(bool?))]
[JsonSerializable(typeof(int?))]
[JsonSerializable(typeof(double?))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(double))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(long?))]
[JsonSerializable(typeof(long))]
[JsonSerializable(typeof(string[]))]
internal sealed partial class McpToolsJsonContext : JsonSerializerContext;
