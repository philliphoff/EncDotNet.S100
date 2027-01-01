using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Cli.Infrastructure.Logging;
using EncDotNet.S100.Core;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Datasets.Weather;
using Spectre.Console;
using Spectre.Console.Cli;

namespace EncDotNet.S100.Cli.Commands;

/// <summary>
/// <c>s100 identify</c> performs a headless ECDIS-style "pick": it identifies
/// the vector features at a geographic point and samples the coverage
/// products at that point, across one or more dataset layers — the same
/// interaction the viewer offers on a cursor click, but without an open
/// viewer or MCP server.
/// </summary>
/// <remarks>
/// <para>
/// The command builds a headless <see cref="FileDatasetCatalog"/> from the
/// resolved layers and drives the shared pick services
/// (<see cref="IdentifyFeaturesService"/> for vector features, including CAP
/// warning areas, and <see cref="SampleCoverageService"/> for every coverage
/// with a sampler: S-102, S-104, S-111 and the GRIB2 and NetCDF weather grids),
/// so its output matches the MCP <c>identify_features</c> / <c>sample</c>
/// tools exactly. Feature ranking follows ECDIS draw order (point before curve
/// before area); see S-100 Edition 5.2.1 Part 9.
/// </para>
/// <para>
/// Three input grammars mirror <c>s100 render</c>: a single positional dataset,
/// repeated <c>--layer</c> options, or an exchange set (positional directory /
/// <c>CATALOG.XML</c> / <c>.zip</c>, or <c>--from</c>). Datasets whose product
/// specification is unsupported, whose file is missing, or that fail to parse
/// are skipped with a warning on stderr rather than failing the whole pick.
/// </para>
/// </remarks>
internal sealed class IdentifyCommand : Command<IdentifyCommand.Settings>
{
    internal sealed class Settings : ProtectedDataSettings, IDebugSettings
    {
        [CommandArgument(0, "[input]")]
        [Description("Single-dataset form: the dataset to pick. Exchange-set form: a directory containing a CATALOG.XML, a CATALOG.XML file, or a .zip archive whose root holds one.")]
        public string? Input { get; init; }

        [CommandOption("--lat <LATITUDE>")]
        [Description("Pick latitude in decimal degrees, WGS-84 (EPSG:4326). Range -90..90. Required.")]
        public string? Latitude { get; init; }

        [CommandOption("--lon <LONGITUDE>")]
        [Description("Pick longitude in decimal degrees, WGS-84 (EPSG:4326). Range -180..180. Required.")]
        public string? Longitude { get; init; }

        [CommandOption("--layer <PATH>")]
        [Description("Add a dataset as a pick layer (repeatable). Mutually exclusive with the exchange-set form.")]
        public string[] Layers { get => _layers; init => _layers = value; }

        private string[] _layers = [];
        private bool _layerListsRead;

        [CommandOption(LayerListFile.Template)]
        [Description(LayerListFile.Description)]
        public string[] LayersFrom { get; init; } = [];

        [CommandOption("--from|--exchange-set <PATH>")]
        [Description("Pick across every discoverable dataset in an exchange set: a directory containing a CATALOG.XML, a CATALOG.XML file, or a .zip archive whose root holds one. Mutually exclusive with --layer.")]
        public string? ExchangeSet { get; init; }

        [CommandOption("--only <SPECS>")]
        [Description("Exchange-set form only: restrict loading to a comma-separated list of product specifications (e.g. --only S101,S102; hyphenation and case are ignored).")]
        public string? Only { get; init; }

        [CommandOption("--source <SOURCE>")]
        [Description("Also pick from a live data source (repeatable): an id from 's100 sources', optionally with options as id:name=value,name=value. It's started for the area around the pick and given --source-timeout for its first data; one with none by then is left out with a warning. Keys come from environment variables, never this option.")]
        public string[] Sources { get; init; } = [];

        [CommandOption("--source-timeout <SECONDS>")]
        [Description("How long to wait for a --source's first data. Default 30.")]
        [DefaultValue(30.0)]
        public double SourceTimeoutSeconds { get; init; } = 30.0;

        [CommandOption("--radius <METERS>")]
        [Description("Search tolerance for point/curve features in metres; area features use exact containment and ignore it. Clamped to [0, 100000]. Default 50.")]
        [DefaultValue(50.0)]
        public double RadiusMeters { get; init; } = 50.0;

        [CommandOption("--spec <SPEC>")]
        [Description("Restrict the pick to a single product specification or format (e.g. --spec S-124, --spec grib2; hyphenation and case are ignored).")]
        public string? Spec { get; init; }

        [CommandOption("--time <ISO8601>")]
        [Description("UTC ISO-8601 instant selecting a time step for time-varying coverages (S-104, S-111, GRIB2, NetCDF); ignored for S-102. When omitted the first available step is used.")]
        public string? Time { get; init; }

        [CommandOption("--max-results <N>")]
        [Description("Maximum ranked feature matches to return; clamped to [1, 200]. Default 20.")]
        [DefaultValue(20)]
        public int MaxResults { get; init; } = 20;

        [CommandOption("--attributes")]
        [Description("Include each identified feature's full attribute payload (via describe_feature). Vector specs without a describer are reported without attributes.")]
        [DefaultValue(false)]
        public bool Attributes { get; init; }

        [CommandOption("--format <FORMAT>")]
        [Description("Output format: 'table' (default, human-readable) or 'json'.")]
        [DefaultValue("table")]
        public string Format { get; init; } = "table";

        [CommandOption("--debug")]
        [Description("Show full stack traces on error, and log at debug, as --verbose does.")]
        public bool Debug { get; init; }

        public override ValidationResult Validate()
        {
            if (!_layerListsRead)
            {
                var lists = LayerListFile.Expand(ref _layers, LayersFrom);
                if (!lists.Successful)
                    return lists;
                _layerListsRead = true;
            }

            if (ProtectedDataOptions.Validate(this) is { Successful: false } protectedDataError)
                return protectedDataError;

            if (string.IsNullOrWhiteSpace(Latitude) || string.IsNullOrWhiteSpace(Longitude))
                return ValidationResult.Error("Both --lat and --lon are required.");

            if (!TryParseCoordinate(Latitude, out var lat) || lat < -90.0 || lat > 90.0)
                return ValidationResult.Error("--lat must be a number in the range -90..90.");

            if (!TryParseCoordinate(Longitude, out var lon) || lon < -180.0 || lon > 180.0)
                return ValidationResult.Error("--lon must be a number in the range -180..180.");

            var hasLayers = Layers.Length > 0;
            var hasExchangeSet = !string.IsNullOrWhiteSpace(ExchangeSet);
            var hasInput = !string.IsNullOrWhiteSpace(Input);

            if (hasLayers && hasExchangeSet)
                return ValidationResult.Error("--layer/--layers-from and --from are mutually exclusive.");

            if (hasInput && (hasLayers || hasExchangeSet))
                return ValidationResult.Error("A positional dataset cannot be combined with --layer, --layers-from or --from.");

            if (!hasLayers && !hasExchangeSet && !hasInput && Sources.Length == 0)
                return ValidationResult.Error("Provide a dataset, one or more --layer or --layers-from options, an exchange set (--from or positional), or a --source.");

            if (!double.IsFinite(SourceTimeoutSeconds) || SourceTimeoutSeconds < 0)
                return ValidationResult.Error("--source-timeout must be a number of seconds, 0 or more.");

            if (!string.IsNullOrWhiteSpace(Only)
                && !hasExchangeSet
                && !(hasInput && ExchangeSetInput.LooksLikeExchangeSet(Input!)))
            {
                return ValidationResult.Error("--only applies only to the exchange-set form (--from or a positional exchange set).");
            }

            if (!double.IsFinite(RadiusMeters))
                return ValidationResult.Error("--radius must be a finite number.");

            if (!string.Equals(Format, "table", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(Format, "json", StringComparison.OrdinalIgnoreCase))
            {
                return ValidationResult.Error("--format must be 'table' or 'json'.");
            }

            return ValidationResult.Success();
        }
    }

    public override int Execute(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        TryParseCoordinate(settings.Latitude, out var latitude);
        TryParseCoordinate(settings.Longitude, out var longitude);

        DateTimeOffset? time = null;
        if (!string.IsNullOrWhiteSpace(settings.Time))
        {
            if (!DateTimeOffset.TryParse(
                    settings.Time, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
            {
                AnsiConsole.MarkupLineInterpolated($"[red]Invalid --time value:[/] {settings.Time}");
                return 2;
            }
            time = parsed;
        }

        SpecRef? specFilter = null;
        if (!string.IsNullOrWhiteSpace(settings.Spec))
        {
            specFilter = new SpecRef(NormalizeSpec(settings.Spec), default);
        }

        IDisposable? exchangeSetResolution = null;
        var warnings = new List<string>();
        try
        {
            var askedForFiles = !string.IsNullOrWhiteSpace(settings.Input) || settings.Layers.Length > 0
                || !string.IsNullOrWhiteSpace(settings.ExchangeSet);
            using var keys = ProtectedDataKeys.Load(settings);
            var inputs = askedForFiles
                ? DatasetInputResolver.Resolve(
                    settings.Input, settings.Layers, settings.ExchangeSet, settings.Only,
                    warnings, out exchangeSetResolution, keys: keys)
                : [];
            if (askedForFiles && inputs.Count == 0)
            {
                CliLog.Warn(LogCategories.Datasets, warnings);
                AnsiConsole.MarkupLine("[red]No datasets could be resolved for the pick.[/]");
                return 2;
            }

            var files = FileDatasetCatalog.Build(inputs, new ProjNetCrsTransformFactory());
            warnings.AddRange(files.Warnings);

            // Data source design note D9: live sources, started for the area
            // around the pick and left out if they've nothing in time.
            using var sources = StartSources(settings, latitude, longitude, warnings, out var sourceError);
            if (sourceError is not null)
            {
                AnsiConsole.MarkupLineInterpolated($"[red]{sourceError}[/]");
                return 2;
            }
            var catalog = new StaticDatasetCatalog([.. files.Datasets, .. sources?.Datasets ?? []]);
            CliLog.Warn(LogCategories.Datasets, warnings);

            if (catalog.Datasets.Count == 0)
            {
                AnsiConsole.MarkupLine("[red]No datasets loaded successfully for the pick.[/]");
                return 2;
            }

            var identify = new IdentifyFeaturesService(catalog);
            var identifyResult = identify.InvokeAsync(new IdentifyFeaturesRequest(
                latitude, longitude, specFilter,
                Math.Clamp(settings.RadiusMeters, 0.0, 100_000.0),
                Math.Clamp(settings.MaxResults, 1, 200)))
                .GetAwaiter().GetResult();

            if (!identifyResult.TryGetValue(out var features))
            {
                identifyResult.TryGetError(out var error);
                AnsiConsole.MarkupLineInterpolated($"[red]identify failed:[/] {error?.Message}");
                return 1;
            }

            var samples = SampleCoverages(catalog, latitude, longitude, time, specFilter);
            var describer = settings.Attributes ? new DescribeFeatureService(catalog) : null;

            var notices = Notices(features, samples);
            if (string.Equals(settings.Format, "json", StringComparison.OrdinalIgnoreCase))
            {
                WriteJson(features, samples, warnings, notices, describer);
            }
            else
            {
                WriteTable(features, samples, notices, describer);
            }

            return 0;
        }
        catch (Exception ex)
        {
            AnsiConsole.MarkupLineInterpolated($"[red]Error:[/] {CodedError.From(ex)}");
            if (settings.Debug)
                AnsiConsole.WriteException(ex);
            return 1;
        }
        finally
        {
            exchangeSetResolution?.Dispose();
        }
    }

    // The area a --source runs for: the pick, padded to at least 5 km.
    private static OneShotSources? StartSources(Settings settings, double latitude, double longitude, List<string> warnings, out string? error)
    {
        error = null;
        if (settings.Sources.Length == 0)
            return null;
        var padMetres = Math.Max(Math.Clamp(settings.RadiusMeters, 0.0, 100_000.0), 5_000.0);
        var latPad = padMetres / 111_320.0;
        var lonPad = latPad / Math.Max(Math.Cos(latitude * Math.PI / 180.0), 0.01);
        var area = new EncDotNet.S100.Datasets.Pipelines.Portrayal.GeographicBounds(
            Math.Max(longitude - lonPad, -180), Math.Max(latitude - latPad, -90),
            Math.Min(longitude + lonPad, 180), Math.Min(latitude + latPad, 90));
        var (sources, problem) = OneShotSources.StartAsync(
                settings.Sources,
                EncDotNet.S100.Datasets.Pipelines.SourceRegistry.CreateDefault(),
                area,
                TimeSpan.FromSeconds(settings.SourceTimeoutSeconds))
            .GetAwaiter().GetResult();
        if (problem is not null)
        {
            error = problem;
            return null;
        }
        warnings.AddRange(sources!.Warnings);
        return sources;
    }

    /// <summary>
    /// Samples the coverage datasets in the catalog at the pick point (every
    /// dataset whose payload is an <see cref="ICoverageSampler"/>: S-102,
    /// S-104, S-111, GRIB2, NetCDF), honouring an optional spec filter.
    /// Coverage datasets are grouped by specification and
    /// <see cref="SampleCoverageService"/> is invoked once per spec, so the
    /// result holds at most one sample per specification (the service selects
    /// the covering dataset for that spec).
    /// </summary>
    internal static List<CoverageSample> SampleCoverages(
        IDatasetCatalog catalog,
        double latitude,
        double longitude,
        DateTimeOffset? time,
        SpecRef? specFilter)
    {
        var results = new List<CoverageSample>();
        var service = new SampleCoverageService(catalog, new ProjNetCrsTransformFactory());

        var coverageSpecs = catalog.Datasets
            .Where(d => d.Data is ICoverageSampler)
            .Select(d => d.Spec.Name)
            .Distinct(StringComparer.Ordinal)
            .Where(name => specFilter is null || string.Equals(name, specFilter.Value.Name, StringComparison.Ordinal))
            .ToList();

        foreach (var specName in coverageSpecs)
        {
            var result = service.InvokeAsync(new SampleCoverageRequest(
                new SpecRef(specName, default), latitude, longitude, time))
                .GetAwaiter().GetResult();

            if (result.TryGetValue(out var sample))
                results.Add(new CoverageSample(specName, sample));
        }

        return results;
    }

    /// <summary>A coverage sample and the specification it came from.</summary>
    internal sealed record CoverageSample(string Spec, SampleCoverageResult Result);

    /// <summary>
    /// The not-for-navigation notices of the products in the result that
    /// aren't S-100 (weather grids and CAP warnings), each once, in the order
    /// they appear: the registration's own notice, else the weather one.
    /// </summary>
    internal static List<string> Notices(
        IdentifyFeaturesResult features,
        IReadOnlyList<CoverageSample> samples)
    {
        var registry = ProductRegistry.Default;
        var specs = features.Features.Select(f => f.Spec.Name)
            .Concat(samples.Select(s => s.Spec))
            .Distinct(StringComparer.Ordinal);
        var notices = new List<string>();
        foreach (var spec in specs)
        {
            if (registry.IsS100(spec))
                continue;
            var notice = registry.TryResolve(spec, out var registration) && registration.PickReportNotice is { Length: > 0 } own
                ? own
                : WeatherGridProcessorBase.NotForNavigationNotice;
            if (!notices.Contains(notice))
                notices.Add(notice);
        }

        return notices;
    }

    private static void WriteTable(
        IdentifyFeaturesResult features,
        IReadOnlyList<CoverageSample> samples,
        IReadOnlyList<string> notices,
        DescribeFeatureService? describer)
    {
        AnsiConsole.MarkupLineInterpolated(
            $"[bold]Pick[/] lat {features.Point.Latitude.ToString("0.######", CultureInfo.InvariantCulture)}, lon {features.Point.Longitude.ToString("0.######", CultureInfo.InvariantCulture)}");
        foreach (var notice in notices)
            AnsiConsole.MarkupLineInterpolated($"[yellow]{notice}[/]");

        if (features.Features.Count == 0)
        {
            AnsiConsole.MarkupLine("[grey]No vector features at this point.[/]");
        }
        else
        {
            var table = new Table().Border(TableBorder.Rounded).Title("Features");
            table.AddColumn("#");
            table.AddColumn("Dataset");
            table.AddColumn("Spec");
            table.AddColumn("Type");
            table.AddColumn("Geometry");
            table.AddColumn("Containment");
            table.AddColumn("Distance (m)");
            table.AddColumn("Feature ID");

            var rank = 1;
            foreach (var f in features.Features)
            {
                table.AddRow(
                    rank.ToString(CultureInfo.InvariantCulture),
                    Markup.Escape(f.DatasetId.Value),
                    Markup.Escape(f.Spec.Name),
                    Markup.Escape(f.FeatureType),
                    Markup.Escape(f.Geometry),
                    Markup.Escape(f.Containment),
                    f.DistanceMeters is { } d ? d.ToString("0.#", CultureInfo.InvariantCulture) : "-",
                    Markup.Escape(f.FeatureId));
                rank++;
            }

            AnsiConsole.Write(table);

            foreach (var f in features.Features)
            {
                if (f.ReferencedTexts is { Count: > 0 })
                {
                    foreach (var text in f.ReferencedTexts)
                    {
                        AnsiConsole.MarkupLineInterpolated(
                            $"[grey]  {f.FeatureId} → {text.FileName}:[/] {Truncate(text.Text, 200)}");
                    }
                }

                if (describer is not null)
                {
                    var attrs = TryDescribeAttributes(describer, f.DatasetId, f.FeatureId);
                    if (attrs is not null)
                    {
                        AnsiConsole.MarkupLineInterpolated(
                            $"[grey]  {f.FeatureId} attributes:[/] {Truncate(attrs.Value.GetRawText(), 400)}");
                    }
                }
            }

            if (features.Truncated)
            {
                AnsiConsole.MarkupLineInterpolated(
                    $"[grey]Showing {features.Features.Count} of {features.TotalMatched} matched features.[/]");
            }
        }

        if (samples.Count == 0)
        {
            AnsiConsole.MarkupLine("[grey]No coverage samples at this point.[/]");
            return;
        }

        var sampleTable = new Table().Border(TableBorder.Rounded).Title("Coverage samples");
        sampleTable.AddColumn("Spec");
        sampleTable.AddColumn("Dataset");
        sampleTable.AddColumn("Value");
        foreach (var (spec, s) in samples)
        {
            sampleTable.AddRow(
                Markup.Escape(spec),
                Markup.Escape(s.DatasetId.Value),
                Markup.Escape(DescribeSample(s.Value)));
        }

        AnsiConsole.Write(sampleTable);
    }

    private static void WriteJson(
        IdentifyFeaturesResult features,
        IReadOnlyList<CoverageSample> samples,
        IReadOnlyList<string> warnings,
        IReadOnlyList<string> notices,
        DescribeFeatureService? describer)
    {
        var root = new JsonObject
        {
            ["point"] = new JsonObject
            {
                ["latitude"] = features.Point.Latitude,
                ["longitude"] = features.Point.Longitude,
            },
            ["totalMatched"] = features.TotalMatched,
            ["truncated"] = features.Truncated,
        };

        var featureArray = new JsonArray();
        foreach (var f in features.Features)
        {
            var node = new JsonObject
            {
                ["datasetId"] = f.DatasetId.Value,
                ["spec"] = f.Spec.Name,
                ["featureId"] = f.FeatureId,
                ["featureType"] = f.FeatureType,
                ["geometry"] = f.Geometry,
                ["containment"] = f.Containment,
                ["distanceMeters"] = f.DistanceMeters,
            };

            if (f.ReferencedTexts is { Count: > 0 })
            {
                var texts = new JsonArray();
                foreach (var text in f.ReferencedTexts)
                {
                    texts.Add((JsonNode)new JsonObject
                    {
                        ["fileName"] = text.FileName,
                        ["text"] = text.Text,
                    });
                }
                node["referencedTexts"] = texts;
            }

            if (describer is not null)
            {
                var attrs = TryDescribeAttributes(describer, f.DatasetId, f.FeatureId);
                if (attrs is not null)
                    node["attributes"] = JsonNode.Parse(attrs.Value.GetRawText());
            }

            featureArray.Add((JsonNode)node);
        }

        root["features"] = featureArray;

        var sampleArray = new JsonArray();
        foreach (var (spec, s) in samples)
        {
            sampleArray.Add((JsonNode)new JsonObject
            {
                ["spec"] = spec,
                ["datasetId"] = s.DatasetId.Value,
                ["latitude"] = s.Latitude,
                ["longitude"] = s.Longitude,
                ["value"] = SampleToJson(s.Value),
            });
        }

        root["samples"] = sampleArray;

        if (notices.Count > 0)
        {
            var noticeArray = new JsonArray();
            foreach (var notice in notices)
                noticeArray.Add((JsonNode)notice);
            root["notices"] = noticeArray;
        }

        if (warnings.Count > 0)
        {
            var warningArray = new JsonArray();
            foreach (var warning in warnings)
                warningArray.Add((JsonNode)warning);
            root["warnings"] = warningArray;
        }

        Console.WriteLine(root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    internal static JsonElement? TryDescribeAttributes(
        DescribeFeatureService describer,
        DatasetId datasetId,
        string featureId)
    {
        var result = describer.InvokeAsync(new DescribeFeatureRequest(datasetId, featureId))
            .GetAwaiter().GetResult();
        return result.TryGetValue(out var described) ? described.Attributes : null;
    }

    internal static JsonObject SampleToJson(SampledValue value) => value switch
    {
        DepthSample d => new JsonObject
        {
            ["kind"] = "depth",
            ["depthMeters"] = d.DepthMeters,
            ["uncertaintyMeters"] = d.UncertaintyMeters,
        },
        WaterLevelSample w => new JsonObject
        {
            ["kind"] = "waterLevel",
            ["waterLevelHeight"] = w.WaterLevelHeight,
            ["trend"] = w.Trend,
            ["sampleTime"] = w.SampleTime,
            ["cellCentreLatitude"] = w.CellCentreLatitude,
            ["cellCentreLongitude"] = w.CellCentreLongitude,
        },
        WaterLevelStationSample w => new JsonObject
        {
            ["kind"] = "waterLevelStation",
            ["stationId"] = w.StationId,
            ["stationDistanceMetres"] = w.StationDistanceMetres,
            ["waterLevelHeight"] = w.WaterLevelHeight,
            ["trend"] = w.Trend,
            ["sampleTime"] = w.SampleTime,
        },
        SurfaceCurrentSample c => new JsonObject
        {
            ["kind"] = "surfaceCurrent",
            ["speedMetresPerSecond"] = c.SpeedMetresPerSecond,
            ["speedKnots"] = c.SpeedKnots,
            ["directionDegreesTrue"] = c.DirectionDegreesTrue,
            ["sampleTime"] = c.SampleTime,
            ["cellCentreLatitude"] = c.CellCentreLatitude,
            ["cellCentreLongitude"] = c.CellCentreLongitude,
        },
        SurfaceCurrentStationSample c => new JsonObject
        {
            ["kind"] = "surfaceCurrentStation",
            ["stationId"] = c.StationId,
            ["stationDistanceMetres"] = c.StationDistanceMetres,
            ["speedMetresPerSecond"] = c.SpeedMetresPerSecond,
            ["speedKnots"] = c.SpeedKnots,
            ["directionDegreesTrue"] = c.DirectionDegreesTrue,
            ["sampleTime"] = c.SampleTime,
        },
        CoverageFieldsSample f => FieldsToJson(f),
        _ => new JsonObject { ["kind"] = "unknown" },
    };

    // The generic sample (GRIB2, NetCDF): each field with its quantity and
    // unit, as the sample tool returns it, under the "fields" kind.
    private static JsonObject FieldsToJson(CoverageFieldsSample sample)
    {
        var fields = new JsonArray();
        foreach (var field in sample.Fields)
        {
            fields.Add((JsonNode)new JsonObject
            {
                ["name"] = field.Name,
                ["quantity"] = field.Quantity,
                ["unit"] = field.Unit,
                ["value"] = field.Value,
                ["text"] = field.Text,
                ["period"] = field.Period is { } period
                    ? new JsonObject { ["start"] = period.Start, ["end"] = period.End, ["statistic"] = period.Statistic }
                    : null,
            });
        }

        return new JsonObject
        {
            ["kind"] = "fields",
            ["fields"] = fields,
            ["sampleTime"] = sample.SampleTime,
            ["cellCentreLatitude"] = sample.CellCentreLatitude,
            ["cellCentreLongitude"] = sample.CellCentreLongitude,
            ["stationId"] = sample.StationId,
        };
    }

    internal static string DescribeSample(SampledValue value) => value switch
    {
        DepthSample d => $"depth {d.DepthMeters.ToString("0.##", CultureInfo.InvariantCulture)} m"
            + (d.UncertaintyMeters is { } u ? $" ±{u.ToString("0.##", CultureInfo.InvariantCulture)} m" : string.Empty),
        WaterLevelSample w => $"water level {w.WaterLevelHeight.ToString("0.##", CultureInfo.InvariantCulture)} m ({w.Trend}) @ {w.SampleTime:yyyy-MM-dd HH:mm}Z",
        WaterLevelStationSample w => $"water level {w.WaterLevelHeight.ToString("0.##", CultureInfo.InvariantCulture)} m ({w.Trend}) station {w.StationId} @ {w.SampleTime:yyyy-MM-dd HH:mm}Z",
        SurfaceCurrentSample c => $"current {c.SpeedKnots.ToString("0.##", CultureInfo.InvariantCulture)} kn @ {c.DirectionDegreesTrue.ToString("0.#", CultureInfo.InvariantCulture)}° @ {c.SampleTime:yyyy-MM-dd HH:mm}Z",
        SurfaceCurrentStationSample c => $"current {c.SpeedKnots.ToString("0.##", CultureInfo.InvariantCulture)} kn @ {c.DirectionDegreesTrue.ToString("0.#", CultureInfo.InvariantCulture)}° station {c.StationId} @ {c.SampleTime:yyyy-MM-dd HH:mm}Z",
        CoverageFieldsSample f => DescribeFields(f),
        _ => "unknown",
    };

    // "wave.hs 1.23 m, wind.speed.kn 14.2 kn, ... @ 2026-10-25 03:00Z": the
    // fields that have a value, in the product's order.
    private static string DescribeFields(CoverageFieldsSample sample)
    {
        var parts = sample.Fields
            .Where(f => f.Value is not null || f.Text is not null)
            .Select(f => f.Value is { } v
                ? $"{f.Name} {v.ToString("0.##", CultureInfo.InvariantCulture)}{(f.Unit is { } u ? " " + u : string.Empty)}{Period(f.Period)}"
                : $"{f.Name} {f.Text}");
        var text = string.Join(", ", parts);
        return sample.SampleTime is { } t ? $"{text} @ {t:yyyy-MM-dd HH:mm}Z" : text;
    }

    // " (3 h to 12:00Z)": the period a total or maximum is over.
    private static string Period(SampledPeriod? period) => period is { } p
        ? $" ({WeatherInterval.DescribeLength(p.End - p.Start)} to {p.End:HH:mm}Z)"
        : string.Empty;

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength] + "…";

    private static bool TryParseCoordinate(string? value, out double result) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out result)
            && double.IsFinite(result);

    /// <summary>
    /// Normalises a spec token to the canonical form used by
    /// <see cref="SpecRef.Name"/> (e.g. <c>s124</c> / <c>S-124</c> → <c>S-124</c>,
    /// <c>netcdf</c> → <c>NetCDF</c>).
    /// </summary>
    private static string NormalizeSpec(string spec)
    {
        if (SpecName.TryNormalize(spec, out var canonical))
            return canonical;
        var trimmed = spec.Trim().ToUpperInvariant();
        if (trimmed.StartsWith("S-", StringComparison.Ordinal))
            return trimmed;
        if (trimmed.StartsWith("S", StringComparison.Ordinal) && trimmed.Length > 1)
            return "S-" + trimmed[1..];
        return trimmed;
    }
}
