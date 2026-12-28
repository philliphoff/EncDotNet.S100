using System.ComponentModel;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines.Catalog;

namespace EncDotNet.S100.Datasets.Pipelines.Query;

/// <summary>
/// Base type for typed tool errors.
/// </summary>
/// <param name="Code">Stable error code; safe to switch on.</param>
/// <param name="Message">Human-readable message; not localised.</param>
/// <remarks>
/// Tool implementations never throw into their callers. Every failure
/// case is reified as a concrete <see cref="ToolError"/> wrapped in
/// <see cref="ToolResult{T}.Err"/>. This keeps the eventual MCP-error
/// wire format flexible while giving in-process callers a typed
/// surface they can match on.
/// </remarks>
public abstract record ToolError(
    [property: Description("Stable error code; safe to switch on.")] string Code,
    [property: Description("Human-readable error message; not localised.")] string Message)
{
    /// <summary>
    /// The datasets that weren't read and may have changed the outcome, or
    /// <c>null</c> when there are none.
    /// </summary>
    [Description("Datasets the host has open that weren't read and may have changed the outcome; null when there are none.")]
    public UnreadDatasets? DatasetsNotRead { get; init; }
}

/// <summary>
/// A tool argument failed validation (e.g. latitude or longitude
/// outside the valid WGS-84 range). The <paramref name="Parameter"/>
/// names the request property that was rejected and
/// <paramref name="Reason"/> describes why.
/// </summary>
[Description("Raised when a tool argument fails validation (e.g. a latitude or longitude outside the WGS-84 range).")]
public sealed record InvalidArgument(
    [property: Description("Name of the request property that was rejected.")] string Parameter,
    [property: Description("Human-readable description of why the value was rejected; not localised.")] string Reason) : ToolError(
    "invalid_argument",
    $"Invalid argument '{Parameter}': {Reason?.TrimEnd('.')}.");

/// <summary>The named dataset is not present in the catalog snapshot.</summary>
/// <param name="Id">The dataset identifier that could not be resolved.</param>
[Description("Raised when the requested datasetId is not present in the current catalog snapshot.")]
public sealed record DatasetNotFound(
    [property: Description("The dataset identifier that could not be resolved.")] DatasetId Id) : ToolError(
    "dataset_not_found",
    $"Dataset '{Id}' is not present in the catalog.");

/// <summary>The dataset was unloaded after the catalog snapshot was taken but before the read completed.</summary>
/// <param name="Id">The dataset whose coverage handle was disposed mid-read.</param>
[Description("Raised when a coverage handle was disposed between the catalog snapshot and the read; safe to retry once the dataset is reopened.")]
public sealed record DatasetClosedDuringQuery(
    [property: Description("The dataset whose coverage handle was disposed mid-read.")] DatasetId Id) : ToolError(
    "dataset_closed_during_query",
    $"Dataset '{Id}' was closed while the query was in flight; retry once the dataset is reopened.");

/// <summary>No loaded dataset of the requested spec covers the supplied lat/lon.</summary>
/// <param name="Latitude">Requested latitude (decimal degrees, WGS-84).</param>
/// <param name="Longitude">Requested longitude (decimal degrees, WGS-84).</param>
[Description("Raised when no loaded dataset's bounds contain the requested point (decimal degrees, WGS-84).")]
public sealed record NoDatasetCoversPoint(
    [property: Description("Requested latitude in decimal degrees, WGS-84.")] double Latitude,
    [property: Description("Requested longitude in decimal degrees, WGS-84.")] double Longitude) : ToolError(
    "no_dataset_covers_point",
    $"No loaded dataset's bounds contain the point ({Latitude}, {Longitude}).");

/// <summary>The named feature is not present in the named dataset.</summary>
/// <param name="Id">The dataset that was searched.</param>
/// <param name="FeatureId">The feature identifier that could not be located.</param>
[Description("Raised when the requested featureId is not present in the named dataset.")]
public sealed record FeatureNotFound(
    [property: Description("The dataset that was searched.")] DatasetId Id,
    [property: Description("The feature identifier that could not be located.")] string FeatureId) : ToolError(
    "feature_not_found",
    $"Feature '{FeatureId}' is not present in dataset '{Id}'.");

/// <summary>The tool does not (yet) support the requested spec.</summary>
/// <param name="Spec">The product specification carried by the dataset.</param>
/// <param name="Tool">The tool that has no end-to-end implementation for this spec.</param>
[Description("Raised when the tool has no end-to-end implementation for the dataset's product specification.")]
public sealed record SpecNotSupportedForTool(
    [property: Description("The product specification carried by the dataset.")] SpecRef Spec,
    [property: Description("Name of the tool that has no end-to-end implementation for this spec.")] string Tool) : ToolError(
    "spec_not_supported_for_tool",
    $"Spec '{Spec}' is not supported by tool '{Tool}'.");

/// <summary>No bundled Feature Catalogue is available for the requested spec.</summary>
/// <param name="Spec">The product specification whose Feature Catalogue could not be loaded.</param>
/// <param name="AcceptedSpecs">
/// The canonical spec names that <em>do</em> have a bundled Feature
/// Catalogue, so a caller who passed a slightly-off name can self-correct.
/// </param>
[Description("Raised when no bundled Feature Catalogue is available for the requested spec.")]
public sealed record FeatureCatalogueNotAvailable(
    [property: Description("The product specification whose Feature Catalogue could not be loaded.")] SpecRef Spec,
    [property: Description("Canonical spec names that have a bundled Feature Catalogue; pass one of these (the edition suffix is optional and ignored).")] IReadOnlyList<string> AcceptedSpecs) : ToolError(
    "feature_catalogue_not_available",
    BuildMessage(Spec, AcceptedSpecs))
{
    private static string BuildMessage(SpecRef spec, IReadOnlyList<string> acceptedSpecs)
    {
        var message = $"No bundled Feature Catalogue is available for spec '{spec.Name}'.";
        if (acceptedSpecs.Count > 0)
        {
            message += $" Specs with a bundled Feature Catalogue: {string.Join(", ", acceptedSpecs)} (the edition suffix is optional and ignored).";
        }

        return message;
    }
}

/// <summary>The named feature type is not present in the spec's Feature Catalogue.</summary>
/// <param name="Spec">The product specification whose Feature Catalogue was searched.</param>
/// <param name="FeatureType">The feature-type code or name that could not be located.</param>
[Description("Raised when the requested feature type is not present in the spec's Feature Catalogue.")]
public sealed record FeatureTypeNotFound(
    [property: Description("The product specification whose Feature Catalogue was searched.")] SpecRef Spec,
    [property: Description("The feature-type code or name that could not be located.")] string FeatureType) : ToolError(
    "feature_type_not_found",
    $"Feature type '{FeatureType}' is not present in the Feature Catalogue for spec '{Spec}'.");

/// <summary>
/// The requested point falls outside the spatial bounds of every loaded
/// dataset of the requested spec. Distinguished from
/// <see cref="NoDatasetCoversPoint"/> in cases where no dataset of the
/// requested spec is loaded at all — callers may want to retry once a
/// dataset is loaded — by carrying the dataset spec.
/// </summary>
/// <param name="Spec">The product specification that was searched.</param>
/// <param name="Latitude">Requested latitude (decimal degrees, WGS-84).</param>
/// <param name="Longitude">Requested longitude (decimal degrees, WGS-84).</param>
[Description("Raised when the requested point lies outside the bounds of every loaded dataset of the requested spec.")]
public sealed record OutOfBounds(
    [property: Description("The product specification that was searched.")] SpecRef Spec,
    [property: Description("Requested latitude in decimal degrees, WGS-84.")] double Latitude,
    [property: Description("Requested longitude in decimal degrees, WGS-84.")] double Longitude) : ToolError(
    "out_of_bounds",
    $"Point ({Latitude}, {Longitude}) is outside the bounds of every loaded {Spec.Name} dataset.");

/// <summary>
/// The grid cell at the resolved (row, col) and time step carries the
/// spec-defined no-data fill value. The cell index and time step are
/// surfaced in the message so callers can correlate with the source grid.
/// </summary>
/// <param name="Id">The dataset that produced the no-data cell.</param>
/// <param name="Row">Zero-based row index of the resolved cell.</param>
/// <param name="Column">Zero-based column index of the resolved cell.</param>
/// <param name="Time">UTC instant of the selected time step, or null for static products.</param>
[Description("Raised when the resolved grid cell carries the spec-defined no-data fill value (e.g. 1,000,000 in S-102).")]
public sealed record NoDataAtPoint(
    [property: Description("The dataset that produced the no-data cell.")] DatasetId Id,
    [property: Description("Zero-based row index of the resolved cell in the source grid.")] int Row,
    [property: Description("Zero-based column index of the resolved cell in the source grid.")] int Column,
    [property: Description("UTC instant of the selected time step, or null for static products.")] DateTime? Time) : ToolError(
    "no_data_at_point",
    Time is null
        ? $"Cell ({Row}, {Column}) in dataset '{Id}' carries the no-data fill value."
        : $"Cell ({Row}, {Column}) at {Time:O} in dataset '{Id}' carries the no-data fill value.");

/// <summary>
/// The tool understands the requested spec but cannot yet handle this
/// specific shape of dataset (e.g. S-104 data coding format other than 2).
/// Distinguished from <see cref="SpecNotSupportedForTool"/> in that the
/// spec itself is supported — only this particular variant isn't yet.
/// </summary>
/// <param name="Spec">The product specification carried by the dataset.</param>
/// <param name="Tool">The tool that supports the spec but not this particular variant.</param>
/// <param name="Reason">Single-sentence reason explaining what is not yet wired.</param>
[Description("Raised when the spec is supported by the tool, but this specific dataset shape is not yet wired (e.g. S-104 data coding format other than 2).")]
public sealed record NotSupportedYet(
    [property: Description("The product specification carried by the dataset.")] SpecRef Spec,
    [property: Description("Name of the tool that supports the spec but not this particular variant.")] string Tool,
    [property: Description("Single-sentence reason explaining what is not yet wired.")] string Reason) : ToolError(
    "not_supported_yet",
    $"Spec '{Spec}' is supported by tool '{Tool}', but: {Reason}.");

/// <summary>
/// A supplied geometry is structurally invalid (e.g. an unclosed
/// polygon ring, a polyline with fewer than two vertices, a bounding
/// box whose north edge is south of its south edge, or an
/// antimeridian-crossing bounding box where <c>west &gt; east</c>).
/// Distinguished from <see cref="InvalidArgument"/> in that a single
/// scalar is well-formed but the *composite* shape is not.
/// </summary>
public sealed record GeometryInvalid(
    [property: Description("Name of the request parameter that carried the invalid geometry.")] string Parameter,
    [property: Description("Human-readable reason the geometry was rejected (e.g. \"polygon has fewer than 4 vertices\", \"north < south\").")] string Reason) : ToolError(
    "geometry_invalid",
    $"Geometry in '{Parameter}' is invalid: {Reason}.");

/// <summary>
/// The requested time lies outside the time range of every dataset that
/// covers the point, so no value can be sampled. Raised for a single
/// instant outside every candidate's range (unless the caller opted into
/// nearest-step sampling), and for a <c>TimeQuery</c> Range or Series
/// window that does not overlap any candidate's data at all. The details
/// name the candidate whose range comes closest and list every candidate's
/// range, so the caller can re-ask deliberately or tell the user the data
/// doesn't reach that far.
/// </summary>
/// <param name="Parameter">Name of the request parameter that carried the out-of-range time (<c>time</c> or <c>times</c>).</param>
/// <param name="RequestedTime">The requested instant (UTC ISO-8601); null for windowed queries.</param>
/// <param name="WindowStart">Inclusive start of the requested window (UTC ISO-8601); equals <paramref name="RequestedTime"/> for an instant.</param>
/// <param name="WindowEnd">Inclusive end of the requested window (UTC ISO-8601); equals <paramref name="RequestedTime"/> for an instant.</param>
/// <param name="DatasetId">The candidate dataset whose range lies nearest the requested time.</param>
/// <param name="ValidFrom">First time step of that dataset (UTC ISO-8601).</param>
/// <param name="ValidTo">Last time step of that dataset (UTC ISO-8601).</param>
/// <param name="NearestStep">The available step closest to the request (UTC ISO-8601).</param>
/// <param name="Run">Issue time of that dataset (its model run), when the dataset declares one.</param>
/// <param name="Candidates">Every dataset covering the point, with its time range.</param>
[Description("Raised when the requested time (an instant, or a whole Range/Series window) lies outside the time range of every dataset covering the point.")]
public sealed record TimeOutOfRange(
    [property: Description("Name of the request parameter that carried the out-of-range time (\"time\" or \"times\").")] string Parameter,
    [property: Description("The requested instant, UTC ISO-8601; null for windowed (range/series) queries.")] DateTimeOffset? RequestedTime,
    [property: Description("Inclusive start of the requested window, UTC ISO-8601 (the requested instant for single-instant queries).")] DateTimeOffset WindowStart,
    [property: Description("Inclusive end of the requested window, UTC ISO-8601 (the requested instant for single-instant queries).")] DateTimeOffset WindowEnd,
    [property: Description("The candidate dataset whose time range lies nearest the request.")] DatasetId DatasetId,
    [property: Description("First time step of that dataset, UTC ISO-8601.")] DateTimeOffset ValidFrom,
    [property: Description("Last time step of that dataset, UTC ISO-8601.")] DateTimeOffset ValidTo,
    [property: Description("The available time step closest to the request, UTC ISO-8601; re-ask at this time (or pass outOfRange=\"nearest\") to sample it.")] DateTimeOffset NearestStep,
    [property: Description("Issue time (model run) of that dataset, UTC ISO-8601; null when the dataset does not declare one.")] DateTimeOffset? Run,
    [property: Description("Every dataset covering the point, with its time range.")] IReadOnlyList<DatasetTimeRange> Candidates) : ToolError(
    "time_out_of_range",
    RequestedTime is { } t
        ? $"Requested time {t:o} is outside the time range of every dataset covering the point; nearest is '{DatasetId}' ({ValidFrom:o} .. {ValidTo:o}), nearest step {NearestStep:o}."
        : $"Time query in '{Parameter}' [{WindowStart:o} .. {WindowEnd:o}] does not overlap the time range of any dataset covering the point; nearest is '{DatasetId}' ({ValidFrom:o} .. {ValidTo:o}).");

/// <summary>A candidate dataset's time range, as listed in <see cref="TimeOutOfRange.Candidates"/>.</summary>
/// <param name="DatasetId">The candidate dataset.</param>
/// <param name="ValidFrom">Its first time step (UTC).</param>
/// <param name="ValidTo">Its last time step (UTC).</param>
/// <param name="Run">Its issue time (model run), when declared.</param>
public sealed record DatasetTimeRange(
    [property: Description("The candidate dataset.")] DatasetId DatasetId,
    [property: Description("First time step of the dataset, UTC ISO-8601.")] DateTimeOffset ValidFrom,
    [property: Description("Last time step of the dataset, UTC ISO-8601.")] DateTimeOffset ValidTo,
    [property: Description("Issue time (model run) of the dataset, UTC ISO-8601; null when not declared.")] DateTimeOffset? Run);

/// <summary>
/// A host capability required by a mutating tool is not yet initialised
/// (e.g. the render surface or the dataset loader). The renderer-neutral
/// analog of a host's internal "not ready" state, surfaced to callers so they
/// can retry once the host has finished starting up.
/// </summary>
[Description("Raised when a host capability required by a mutating tool is not yet initialised; safe to retry once the host is ready.")]
public sealed record HostNotReady(
    [property: Description("Human-readable name of the capability or subsystem that is not ready.")] string What) : ToolError(
    "host_not_ready",
    $"Not ready: {What}.");

/// <summary>
/// A dataset path was recognised but produced no portrayable dataset — for
/// example an exchange set that contained no datasets the host can portray, or
/// a file that loaded but yielded nothing. Distinguished from
/// <see cref="InvalidArgument"/> in that the argument was well-formed and the
/// path existed; the load itself produced no usable result.
/// </summary>
[Description("Raised when a recognised dataset path produced no portrayable dataset (e.g. an empty or unsupported exchange set).")]
public sealed record DatasetLoadFailed(
    [property: Description("Human-readable reason the load produced no portrayable dataset; not localised.")] string Reason) : ToolError(
    "dataset_load_failed",
    $"Load failed: {Reason}.");

/// <summary>
/// The <c>map</c> argument names no map of the host: a viewer whose map is
/// split into panes knows each pane's map by an id such as <c>map-2</c>, and a
/// host with one map takes no map id.
/// </summary>
/// <param name="Map">The map id that could not be resolved.</param>
/// <param name="Maps">The host's map ids; empty when it has one map and takes no id.</param>
[Description("Raised when the map argument names no map of the host. list_maps lists the map ids; a host with one map takes no map id.")]
public sealed record MapNotFound(
    [property: Description("The map id that could not be resolved.")] string Map,
    [property: Description("The host's map ids; empty when the host has one map and takes no map id.")] IReadOnlyList<string> Maps) : ToolError(
    "map_not_found",
    Maps.Count == 0
        ? $"Map '{Map}' not found: this host has one map; omit map."
        : $"Map '{Map}' not found; the maps are {string.Join(", ", Maps)}.");
