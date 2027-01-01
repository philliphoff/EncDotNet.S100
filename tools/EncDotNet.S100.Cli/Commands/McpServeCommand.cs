using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Cli.Infrastructure.Feeds;
using EncDotNet.S100.Cli.Infrastructure.Logging;
using EncDotNet.S100.Collections;
using EncDotNet.S100.Collections.Library;
using EncDotNet.S100.Collections.Persistence;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Mcp;
using EncDotNet.S100.Mcp.Fleet;
using EncDotNet.S100.Mcp.Library;
using EncDotNet.S100.Mcp.MutableTools;
using EncDotNet.S100.Mcp.Tides;
using EncDotNet.S100.Mcp.Tools.Library;
using EncDotNet.S100.Mcp.Watch;
using Spectre.Console;
using Spectre.Console.Cli;

namespace EncDotNet.S100.Cli.Commands;

/// <summary>
/// <c>s100 mcp serve</c> hosts the S-100 MCP tool set over the <b>stdio</b>
/// transport, so an agent that spawns this process can query features, sample
/// coverages, drive a stateful session (palette, time step, headless render)
/// and work with a dataset-collection Library without a GUI viewer. With
/// <c>--transport http</c> it serves the same tools over Streamable HTTP
/// instead (<see cref="McpHttpServer"/>).
/// </summary>
/// <remarks>
/// <para>
/// Datasets to open up front use the input grammar of <c>s100 identify</c>,
/// widened: a positional dataset, exchange set (directory / <c>CATALOG.XML</c>
/// / <c>.zip</c>) or plain folder of datasets, repeated <c>--layer</c> options,
/// and an exchange set given with <c>--from</c>, in any combination. They are
/// loaded into a <see cref="HeadlessMutableCatalog"/>, which parses each
/// dataset once into a resident processor that feeds both the query tools (via
/// a projected read model) and the headless renderer. Further datasets can be
/// added at runtime via <c>open_dataset</c>; the process is the session
/// boundary — spawn another to serve a different set.
/// </para>
/// <para>
/// The Library tools (#792) run over a headless Library kept in a data
/// directory (<c>--data-dir</c>; a temporary one, removed on exit, by
/// default), optionally over an existing <c>collections.json</c>
/// (<c>--collections</c>). <c>--collection</c> adds sources at startup — a
/// local path, a known-source id or a catalogue URL, with <c>#choice,…</c> to
/// include only some of it — skipping any the Library already has. Library
/// items are opened into the same catalog.
/// </para>
/// <para>
/// The server is <b>mutable by default</b>: alongside the read-only query tools
/// it exposes the catalog / presentation / time / render tools
/// (<c>open_dataset</c>, <c>close_dataset</c>, <c>close_all_datasets</c>,
/// <c>set_palette</c>, <c>set_display_category</c>, <c>set_display_mode</c>,
/// <c>set_time_step</c>, <c>set_viewport</c>, <c>render_to_image</c>), backed by
/// an in-process headless Skia session.
/// </para>
/// <para>
/// Over HTTP (#1464), the listening rules are <c>tiles serve</c>'s
/// (<see cref="ServeHost"/>): localhost by default, and a bearer token
/// generated for any other address. Several clients can connect, so by
/// default the tools that reach beyond the served datasets are left out:
/// <c>open_dataset</c> and the close tools (which open any path the server can
/// read) and the Library edit tools (which add sources, fetch catalogue URLs
/// and download). <c>--allow-changes</c> adds them.
/// </para>
/// <para>
/// Over stdio, standard output carries the MCP protocol, so every human-readable message
/// (startup banner, load warnings, errors) is written to standard error. Over
/// HTTP, informational lines (the banner, endpoint and health-check URLs) go
/// to standard output and only warnings and errors to standard error
/// (<see cref="ServeOutput"/>).
/// The server runs until the client disconnects (stdin EOF) or Ctrl-C.
/// </para>
/// </remarks>
internal sealed class McpServeCommand : AsyncCommand<McpServeCommand.Settings>
{
    /// <summary>The default port of <c>--transport http</c>.</summary>
    public const int DefaultHttpPort = 8300;

    internal sealed class Settings : ProtectedDataSettings, IDebugSettings
    {
        [CommandArgument(0, "[input]")]
        [Description("A dataset to serve; an exchange set (a directory containing a CATALOG.XML, a CATALOG.XML file, or a .zip archive whose root holds one); or a plain folder of datasets, searched recursively.")]
        public string? Input { get; init; }

        [CommandOption("--layer <PATH>")]
        [Description("Add a dataset to serve (repeatable).")]
        public string[] Layers { get => _layers; init => _layers = value; }

        private string[] _layers = [];
        private bool _layerListsRead;

        [CommandOption(LayerListFile.Template)]
        [Description(LayerListFile.Description)]
        public string[] LayersFrom { get; init; } = [];

        [CommandOption("--from|--exchange-set <PATH>")]
        [Description("Serve every discoverable dataset in an exchange set: a directory containing a CATALOG.XML, a CATALOG.XML file, or a .zip archive whose root holds one.")]
        public string? ExchangeSet { get; init; }

        [CommandOption("--only <SPECS>")]
        [Description("Exchange sets and folders only: restrict loading to a comma-separated list of product specifications (e.g. --only S101,S102; hyphenation and case are ignored).")]
        public string? Only { get; init; }

        [CommandOption("--collection <SOURCE>")]
        [Description("Add a source to the Library at startup (repeatable): a folder, exchange set, collection manifest or S-128 catalogue path; a known-source id (list_known_sources); or a catalogue URL. Append #choice,choice to include only those choices, e.g. noaa-s111#sfbofs. A source the Library already has is skipped.")]
        public string[] Collections { get; init; } = [];

        [CommandOption("--collections <FILE>")]
        [Description("Use this collections.json as the Library (for example the viewer's); changes are saved to it. Defaults to collections.json in the data directory.")]
        public string? CollectionsFile { get; init; }

        [CommandOption("--data-dir <DIR>")]
        [Description("Keep the Library's index cache, catalogue cache, downloads (and collections.json) here between runs. Defaults to a temporary directory that is removed on exit.")]
        public string? DataDir { get; init; }

        [CommandOption("--tide-catalogue <FILE>")]
        [Description("The tide and current station catalogue for list_stations and predict: a tide-stations JSON file (.json, or .json.gz). Defaults to the offline cache 's100 tides update' writes.")]
        public string? TideCatalogue { get; init; }

        [CommandOption("--tide-predictions")]
        [Description("Fill S-104 and S-111 gaps with predictions from the tide catalogue: sample and check_route use the nearest tide station within 10 km by water where no S-104 covers a point and time, and sample uses the nearest current station within --current-station-reach where no S-111 does. Astronomical tide and tidal current only, not a forecast.")]
        public bool TidePredictions { get; init; }

        [CommandOption("--current-station-reach <METRES>")]
        [Description("With --tide-predictions: how far, by water, a current station's prediction applies (default 2000). Much shorter than a tide station's 10 km: tidal currents change over short distances, most of all either side of a narrows.")]
        public double? CurrentStationReach { get; init; }

        [CommandOption("--transport <TRANSPORT>")]
        [Description("How clients connect: stdio (the client starts s100 and talks over its standard input and output) or http (clients connect to a Streamable HTTP endpoint at /mcp).")]
        [DefaultValue("stdio")]
        public string Transport { get; init; } = "stdio";

        [CommandOption("--host <ADDRESS>")]
        [Description("HTTP only: the address to listen on (default 127.0.0.1). Use 0.0.0.0 to serve other machines.")]
        public string? Host { get; init; }

        [CommandOption("--port <PORT>")]
        [Description("HTTP only: the port to listen on (default 8300; 0 picks a free port).")]
        public int? Port { get; init; }

        [CommandOption("--token <TOKEN>")]
        [Description("HTTP only: the bearer token clients must send in an 'Authorization: Bearer <token>' header. Generated automatically when --host is not a loopback address.")]
        public string? Token { get; init; }

        [CommandOption("--no-token")]
        [Description("HTTP only: serve without a token even on a non-loopback address.")]
        public bool NoToken { get; init; }

        [CommandOption("--source <SOURCE>")]
        [Description("Add a live data source at startup (repeatable): an id from 's100 sources', optionally with options as id:name=value,name=value, such as nmea.weather:Input=udp:10110. It runs once set_viewport narrows the view to its range. Keys come from environment variables, never this option.")]
        public string[] Sources { get; init; } = [];

        [CommandOption("--fleet <FILE>")]
        [Description("Load a fleet at startup for the fleet tools (repeatable): a JSON fleet file or a CSV vessel table, as SoundCharts exports them. The file isn't changed.")]
        public string[] Fleets { get; init; } = [];

        [CommandOption("--fleet-source <SOURCE>")]
        [Description("Follow the fleets over an AIS source (repeatable): ais.openwaters, ais.aisstream, or ais.aisstream:NmeaInput=udp:10110 for a receiver. Online feeds are asked only for the fleets' MMSIs, wherever they are. Keys come from environment variables, never this option.")]
        public string[] FleetSources { get; init; } = [];

        [CommandOption("--fleet-routes <DIR>")]
        [Description("Put the vessels of --fleet on their routes at startup: a folder of RTZ and S-421 files, each for the vessel it names (IMO number, else MMSI).")]
        public string? FleetRoutes { get; init; }

        [CommandOption("--live-feeds")]
        [Description("Also add the live feeds subscribed to in the Library (--collections on SoundCharts' collections.json), such as NDBC observations or AIS targets, with their saved settings. Keys come from environment variables. Off by default: the server then fetches from the network or opens an NMEA port only when an add_data_source call asks it to.")]
        public bool LiveFeeds { get; init; }

        [CommandOption("--allow-changes")]
        [Description("HTTP only: also serve the tools that open and close datasets by path and change the Library (add, refresh and remove sources, download and open items, set a SECOM identity). Over stdio they're always served.")]
        public bool AllowChanges { get; init; }

        [CommandOption("--toolsets <NAMES>")]
        [Description("Serve only these toolsets, comma-separated, so a client's context holds only the tools its task needs: query, datasets, presentation, routes, tides, library, watch, fleet (passage, warnings, display, map, ui and diagnostics are SoundCharts' own), or a profile: route-planning, visual-check. Default: all.")]
        public string? Toolsets { get; init; }

        /// <summary>The toolsets <see cref="Toolsets"/> selects; <c>null</c> for all. Valid after <see cref="Validate"/>.</summary>
        public IReadOnlyList<string>? SelectedToolsets =>
            McpToolsets.TryParse(Toolsets ?? McpToolsets.AllName, out var toolsets, out _) ? toolsets : null;

        [CommandOption(CatalogueVersionOption.Template)]
        [Description(CatalogueVersionOption.Description + " set_catalogue_version changes it for the session.")]
        [DefaultValue(CatalogueVersionOption.Default)]
        public string CatalogueVersion { get; init; } = CatalogueVersionOption.Default;

        [CommandOption(ChartThemeOption.Template)]
        [Description(ChartThemeOption.Description + " set_chart_theme changes it for the session.")]
        [DefaultValue(ChartThemeOption.Default)]
        public string ChartTheme { get; init; } = ChartThemeOption.Default;

        [CommandOption(LuaEngineOption.Template)]
        [Description(LuaEngineOption.Description)]
        [DefaultValue(LuaEngineOption.Default)]
        public string LuaEngine { get; init; } = LuaEngineOption.Default;

        [CommandOption("--debug")]
        [Description("Show full stack traces on error, and log at debug, as --verbose does.")]
        public bool Debug { get; init; }

        internal override LogDestination LogDestination => IsHttp ? LogDestination.Server : LogDestination.ProtocolServer;

        /// <summary>True for <c>--transport http</c>.</summary>
        public bool IsHttp => string.Equals(Transport, "http", StringComparison.OrdinalIgnoreCase);

        /// <summary>The HTTP listening address, <c>127.0.0.1</c> unless given.</summary>
        public string HttpHost => Host ?? "127.0.0.1";

        /// <summary>The HTTP port, <see cref="DefaultHttpPort"/> unless given.</summary>
        public int HttpPort => Port ?? DefaultHttpPort;

        public override ValidationResult Validate()
        {
            if (!_layerListsRead)
            {
                var lists = LayerListFile.Expand(ref _layers, LayersFrom);
                if (!lists.Successful)
                    return lists;
                _layerListsRead = true;
            }

            var hasExchangeSet = !string.IsNullOrWhiteSpace(ExchangeSet);
            var hasInput = !string.IsNullOrWhiteSpace(Input);

            if (!string.IsNullOrWhiteSpace(Only)
                && !hasExchangeSet
                && !(hasInput && (ExchangeSetInput.LooksLikeExchangeSet(Input!) || Directory.Exists(Input))))
            {
                return ValidationResult.Error("--only applies only to exchange sets (--from or positional) and positional folders.");
            }

            if (ProtectedDataOptions.Validate(this) is { Successful: false } protectedDataError)
                return protectedDataError;

            if (Collections.Any(string.IsNullOrWhiteSpace))
                return ValidationResult.Error("--collection needs a path, known-source id or URL.");

            if (CurrentStationReach is { } reach && !(reach > 0 && double.IsFinite(reach)))
                return ValidationResult.Error("--current-station-reach must be a positive number of metres.");
            if (CurrentStationReach is not null && !TidePredictions)
                return ValidationResult.Error("--current-station-reach applies only with --tide-predictions.");
            if (FleetRoutes is not null && Fleets.Length == 0)
                return ValidationResult.Error("--fleet-routes needs --fleet.");
            if (FleetRoutes is not null && !Directory.Exists(FleetRoutes))
                return ValidationResult.Error($"--fleet-routes: no such folder: {FleetRoutes}");
            if (LuaEngineOption.Validate(LuaEngine) is { Successful: false } luaEngineError)
                return luaEngineError;
            if (CatalogueVersionOption.Validate(CatalogueVersion) is { Successful: false } catalogueVersionError)
                return catalogueVersionError;
            if (ChartThemeOption.Validate(ChartTheme) is { Successful: false } chartThemeError)
                return chartThemeError;
            if (Toolsets is not null && !McpToolsets.TryParse(Toolsets, out _, out var toolsetError))
                return ValidationResult.Error($"--toolsets: {toolsetError}");

            if (!IsHttp && !string.Equals(Transport, "stdio", StringComparison.OrdinalIgnoreCase))
                return ValidationResult.Error("--transport must be stdio or http.");

            if (!IsHttp)
            {
                if (Host is not null || Port is not null || Token is not null || NoToken || AllowChanges)
                    return ValidationResult.Error("--host, --port, --token, --no-token and --allow-changes apply only with --transport http.");
                return ValidationResult.Success();
            }

            return ServeHost.Validate(HttpHost, HttpPort, Token, NoToken);
        }
    }

    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        // Over stdio, stdout is the MCP protocol channel, so every message goes
        // to stderr. Over HTTP, information goes to stdout and only warnings and
        // errors to stderr, which container platforms log as errors (#1942).
        var output = settings.IsHttp ? ServeOutput.ForHttp() : ServeOutput.ForStdioProtocol();
        using var loggers = CliLog.Loggers;
        IDisposable? exchangeSetResolution = null;
        var warnings = new List<string>();
        var temporaryDataDir = settings.DataDir is null
            ? Path.Combine(Path.GetTempPath(), "s100-mcp-" + Guid.NewGuid().ToString("N"))
            : null;
        try
        {
            // For the whole session: open_dataset opens protected exchange sets with them too.
            using var keys = ProtectedDataKeys.Load(settings);
            var inputs = DatasetInputResolver.Resolve(
                settings.Input, settings.Layers, settings.ExchangeSet, settings.Only,
                warnings, out exchangeSetResolution, keys: keys);

            CliLog.Warn(LogCategories.Datasets, warnings);

            var askedForDatasets = !string.IsNullOrWhiteSpace(settings.Input) || settings.Layers.Length > 0
                || !string.IsNullOrWhiteSpace(settings.ExchangeSet);
            if (askedForDatasets && inputs.Count == 0)
            {
                output.Problem("No datasets could be resolved to serve.");
                return 2;
            }

            // The mutable catalog is the single source of truth for the session:
            // it holds each dataset both as a projected LoadedDataset (read tools)
            // and an open render handle (headless renderer), and is what
            // open_dataset / close_dataset and the Library's loads mutate.
            using var processors = BundledDatasetProcessorFactory.Create(
                LuaEngineOption.Resolve(settings.LuaEngine),
                CatalogueVersionOption.Resolve(settings.CatalogueVersion),
                ChartThemeOption.Resolve(settings.ChartTheme));
            using var catalog = new HeadlessMutableCatalog(new ProjNetCrsTransformFactory(), processors, keys);

            // Ownership of any opened exchange set transfers to the catalog, which
            // keeps it open for the whole session (datasets may re-read from it).
            var toSeed = exchangeSetResolution;
            exchangeSetResolution = null;
            catalog.Seed(inputs, toSeed);

            if (askedForDatasets && catalog.Datasets.Count == 0)
            {
                output.Problem("No datasets loaded successfully to serve.");
                return 2;
            }

            // The Library (#792): sources indexed into the data directory, their
            // items downloaded there and opened into the catalog above.
            using var opener = new CatalogLibraryOpener(catalog);
            var root = Path.GetFullPath(settings.DataDir ?? temporaryDataDir!);
            var paths = settings.CollectionsFile is { } collectionsFile
                ? new LibraryDataPaths(root) { CollectionsFile = Path.GetFullPath(collectionsFile) }
                : new LibraryDataPaths(root);
            using var services = LibraryServices.Create(
                paths,
                LibraryMetadata,
                new LibraryServicesOptions
                {
                    IsInUse = opener.IsInUse,
                    LoggerFactory = loggers,
                    // Alerts sources ask api.weather.gov for the marine zones in an area (#1075).
                    MarineZones = area => EncDotNet.S100.Datasets.Cap.MarineZoneLayer.Default.CodesIn(area.South, area.West, area.North, area.East),
                });
            services.Library.Initialize();
            var operations = new LibraryOperations(services.Library, services.Downloads, new LibraryLoader(opener));
            var adder = new LibrarySourceAdder(services.Readers, userCatalogues: null, new EncDotNet.S100.Collections.KnownSources.CatalogueUrlRecognizer(services.ProbeCatalogue), TimeProvider.System);
            var library = new HeadlessLibrary(
                operations, services.Sync, userCatalogues: null, health: null, TimeProvider.System, services.Readers, services.ProbeCatalogue);

            foreach (var collection in settings.Collections)
            {
                if (!await AddCollectionAsync(collection, adder, services.Library, output).ConfigureAwait(false))
                    return 2;
            }

            // Mutable-by-default: the served tool set includes the mutating
            // catalog / presentation / time / render tools, backed by an
            // in-process headless session over the catalog above, and the
            // Library tools.
            //
            // Over HTTP without --allow-changes, the tools that open any path the
            // server can read, or that change the Library (and so fetch URLs and
            // download), are left out.
            var allowChanges = !settings.IsHttp || settings.AllowChanges;
            using var session = new HeadlessS100Session(catalog);
            // Data source design note D9: live sources, run for the session's viewport.
            using var liveSources = new HeadlessLiveSources(
                EncDotNet.S100.Datasets.Pipelines.SourceRegistry.CreateDefault(), catalog, session, loggers);
            foreach (var text in settings.Sources)
            {
                if (SourceArgument.TryParse(text, out var parseError) is not { } source)
                {
                    output.Problem(parseError ?? $"--source {text}: not a source.");
                    return 2;
                }
                var added = liveSources.Add(source.Id, source.Options);
                if (added.TryGetError(out var error))
                {
                    output.Problem($"--source {text}: {error!.Message}");
                    return 2;
                }
            }
            if (settings.LiveFeeds)
            {
                var feeds = services.Library.Collections
                    .SelectMany(c => c.Sources)
                    .Select(s => s.Definition)
                    .OfType<EncDotNet.S100.Collections.LiveFeedSource>()
                    .Select(f => (f.RegistrationId, f.Options));
                var added = liveSources.AddFeeds(feeds, line => CliLog.Warn(LogCategories.Sources, line));
                output.Info($"Added {added} live feed(s) from the Library; they run once set_viewport narrows the view to their range.");
            }
            var additionalTools = S100MutableTools.Create(
                presentation: new StaticCapabilityAccessor<IPresentationController>(session),
                time: new StaticCapabilityAccessor<ITimeController>(session),
                renderer: new StaticCapabilityAccessor<IImageRenderer>(session),
                catalog: allowChanges ? catalog : null,
                viewport: new StaticCapabilityAccessor<IViewportController>(session),
                // Adding a source fetches from the network or opens a port, like opening a path.
                liveSources: allowChanges ? liveSources : null,
                catalogueEditions: new StaticCapabilityAccessor<ICatalogueEditionController>(
                    new HeadlessCatalogueEditions(processors.CatalogueEditions, catalog)),
                chartTheme: new StaticCapabilityAccessor<IChartThemeController>(
                    new HeadlessChartThemeController(processors, catalog)))
                .Concat(LibraryMcpTools.Create(
                    library,
                    allowChanges ? library : null,
                    new EncDotNet.S100.Collections.Secom.SecomServiceDirectory(services.SecomRegistry),
                    services.SecomTrust))
                // Tide predictions (#1452), from the offline station catalogue.
                .Concat(TideMcpTools.Create(TideCli.Source(TideCli.CataloguePath(settings.TideCatalogue)), TimeProvider.System))
                .ToList();

            var collections = services.Library.Collections.Count(c => !c.IsSession);
            var mode = settings.IsHttp ? "over HTTP" : "over stdio";
            var changes = allowChanges ? "changes allowed" : "no dataset or Library changes; --allow-changes allows them";
            output.Info(
                $"s100 mcp serve: serving {catalog.Datasets.Count} dataset(s) and a Library of {collections} collection(s) {mode} ({changes}). Ctrl-C to stop.");
            if (settings.SelectedToolsets is { } selectedToolsets)
                output.Info($"Toolsets: {string.Join(", ", selectedToolsets)}.");
            output.Info(temporaryDataDir is null
                ? $"Library data: {root}"
                : $"Library data: {root} (temporary; pass --data-dir to keep it)");

            // Tide and current predictions fill S-104 and S-111 gaps only when asked for, as in SoundCharts (D1).
            RouteCheckSourceCache? routeCheckSources = null;
            if (settings.TidePredictions)
            {
                var tidePath = TideCli.CataloguePath(settings.TideCatalogue);
                var stations = await TideCli.Source(tidePath).GetAsync(cancellationToken).ConfigureAwait(false);
                if (stations is null)
                {
                    output.Problem($"--tide-predictions: no tide station catalogue. {TideCli.MissingHint(tidePath)}");
                    return 2;
                }

                routeCheckSources = new RouteCheckSourceCache(
                    new ProjNetCrsTransformFactory(), new RouteCheckSourceOptions
                    {
                        TidePredictions = stations,
                        MaxCurrentStationDistanceMeters = settings.CurrentStationReach ?? RouteCheckSourceOptions.Default.MaxCurrentStationDistanceMeters,
                    });
                output.Info($"Tide predictions fill S-104 gaps: {stations.Stations.Count} stations from {tidePath}.");
                if (stations.CurrentStations.Count > 0)
                    output.Info($"Current predictions fill S-111 gaps: {stations.CurrentStations.Count} current stations, each within {routeCheckSources.Options.MaxCurrentStationDistanceMeters:0} m by water.");
            }

            // Fleets (#2153), followed over their own AIS sources and checked against the catalog.
            var fleetSources = routeCheckSources ?? new RouteCheckSourceCache(new ProjNetCrsTransformFactory());
            string? fleetProblem = null;
            var fleetAis = settings.FleetSources.Length == 0 ? null : FleetAis.TryCreate(settings.FleetSources, out fleetProblem, loggers);
            if (fleetProblem is not null)
            {
                output.Problem(fleetProblem.Replace("--source", "--fleet-source", StringComparison.Ordinal));
                return 2;
            }

            await using var fleet = new HeadlessFleet(fleetAis, () => fleetSources.Get(catalog.Datasets));
            try
            {
                foreach (var file in settings.Fleets)
                    fleet.Add(FleetFiles.Read(file));
            }
            catch (FleetFileException ex)
            {
                output.Problem($"--fleet: {ex.Message}");
                return 2;
            }

            if (settings.FleetRoutes is { } fleetRoutes)
            {
                var skipped = new List<string>();
                foreach (var (vessel, route) in FleetFiles.MatchRoutes(fleetRoutes, fleet.Fleets, DateTimeOffset.UtcNow, skipped))
                    fleet.Assign(vessel, route);
                CliLog.Warn(LogCategories.Fleet, skipped);
            }

            additionalTools.AddRange(FleetMcpTools.Create(fleet, allowChanges));

            // Chart-driven compliance tools (#2221): zones come from the loaded dataset catalog
            // even with zero AIS feeds; violations evaluate live fleet/AIS traffic when active.
            var compliance = new HeadlessComplianceHost(catalog, fleet, time: TimeProvider.System);
            additionalTools.AddRange(WatchMcpTools.Create(watch: null, tagging: null, compliance: compliance));

            if (settings.IsHttp)
                return await ServeHttpAsync(settings, catalog, additionalTools, routeCheckSources, output, loggers, cancellationToken).ConfigureAwait(false);

            await S100McpStdioHost.RunAsync(catalog, additionalTools, routeCheckSources, settings.SelectedToolsets, loggers, cancellationToken);
            return 0;
        }
        catch (Exception ex)
        {
            output.Problem($"Error: {ex.Message}");
            if (settings.Debug)
                output.Problem(ex.ToString());
            return 1;
        }
        finally
        {
            // Keep any opened exchange set open for the whole
            // serving session: S-101/S-57 fileReference text is resolved lazily
            // from the dataset directory on describe_feature calls.
            exchangeSetResolution?.Dispose();
            if (temporaryDataDir is not null)
                TryDelete(temporaryDataDir);
        }
    }

    /// <summary>Serves the tools over Streamable HTTP until Ctrl-C or SIGTERM.</summary>
    private static async Task<int> ServeHttpAsync(
        Settings settings,
        HeadlessMutableCatalog catalog,
        IReadOnlyList<ModelContextProtocol.Server.McpServerTool> additionalTools,
        RouteCheckSourceCache? routeCheckSources,
        ServeOutput output,
        CliLoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var address = System.Net.IPAddress.Parse(settings.HttpHost);
        var token = ServeHost.ResolveToken(settings.Token, settings.NoToken, address);
        loggers.Redact(token);
        var tools = McpToolsets.Select(
            S100McpTools.Create(catalog, routeCheckSources: routeCheckSources).Concat(additionalTools),
            settings.SelectedToolsets);

        await using var server = await McpHttpServer.StartAsync(tools, address, settings.HttpPort, token, cancellationToken, loggers).ConfigureAwait(false);
        var shownAddresses = ServeHost.DisplayAddresses(address);
        foreach (var shown in shownAddresses)
            output.Info($"MCP endpoint: {McpHttpServer.EndpointUri(shown, server.Port)}");
        // A token given with --token isn't echoed, so it stays out of logs.
        output.Info(token is null
            ? "No token: any client that can reach the endpoint can use it."
            : settings.Token is null
                ? $"Bearer token: {token} (send 'Authorization: Bearer {token}')"
                : "Clients must send the --token value as 'Authorization: Bearer <token>'.");
        output.Info($"Health check: {new Uri(ServeHost.BaseUri(shownAddresses[0], server.Port, null), ServeHost.HealthPath.TrimStart('/'))}");

        await server.WaitForShutdownAsync(cancellationToken).ConfigureAwait(false);
        return 0;
    }

    /// <summary>
    /// Adds the <c>--collection</c> source <paramref name="value"/> to the
    /// Library in a new collection, unless the Library already has it.
    /// </summary>
    /// <param name="value">The <c>--collection</c> value.</param>
    /// <param name="adder">Drafts the source.</param>
    /// <param name="library">The Library to add it to.</param>
    /// <param name="output">Where the outcome is reported.</param>
    /// <returns>False (after saying why as a problem) when it cannot be added.</returns>
    internal static async Task<bool> AddCollectionAsync(string value, LibrarySourceAdder adder, CollectionLibrary library, ServeOutput output)
    {
        var (draft, error) = await adder.DraftAsync(CollectionRequest(value)).ConfigureAwait(false);
        if (error is not null)
        {
            output.Problem($"--collection {value}: {error.Message}");
            return false;
        }

        if (!draft!.CanBuild)
        {
            output.Problem($"--collection {value}: nothing to add; check the choices after '#'.");
            return false;
        }

        var name = draft.SuggestedName;
        var candidate = Canonical(draft.Build(name));
        if (library.Collections.SelectMany(c => c.Sources).Any(s => Canonical(s.Definition) == candidate))
        {
            output.Info($"--collection {value}: already in the Library.");
            return true;
        }

        draft.AddTo(library, collectionName: name);
        output.Info($"--collection {value}: added as '{name}'.");
        return true;
    }

    /// <summary>
    /// The add request for a <c>--collection</c> value: an http(s) URL, an
    /// existing (or path-like) local path, or else a known-source id, with
    /// <c>#choice,…</c> after it.
    /// </summary>
    internal static AddSourceRequest CollectionRequest(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        var source = value.Trim();
        IReadOnlyList<string>? choices = null;
        var hash = source.LastIndexOf('#');
        if (hash > 0 && !File.Exists(source) && !Directory.Exists(source))
        {
            choices = source[(hash + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            source = source[..hash];
        }

        string? known = null, path = null, url = null;
        if (Uri.TryCreate(source, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
            url = source;
        else if (File.Exists(source) || Directory.Exists(source) || LooksLikePath(source))
            path = source;
        else
            known = source;

        return new AddSourceRequest(known, path, url, null, choices is { Count: > 0 } ? choices : null, null, null, null, null, null, Preview: false);
    }

    /// <summary>
    /// The Library's probe of a local dataset: S-101 and S-57 as a feed reads
    /// them, and the weather formats (a GRIB2 run folder, NetCDF, CAP) through
    /// their registrations, so a folder of downloaded model runs lists them (#1075).
    /// </summary>
    internal static EncDotNet.S100.Core.DatasetMetadata? LibraryMetadata(string path, CancellationToken cancellationToken)
    {
        if (FeedPublisher.TryReadMetadata(path, cancellationToken) is { } metadata)
            return metadata;
        var registry = EncDotNet.S100.Datasets.Pipelines.ProductRegistry.Default;
        try
        {
            return EncDotNet.S100.Datasets.Pipelines.DatasetPipelineFactory.DetectProductSpec(path, registry) is { } spec
                && registry.TryResolve(spec, out var registration)
                && !registration.IsS100
                && registration.ReadMetadata is { } read
                    ? read(path)
                    : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    private static bool LooksLikePath(string value) =>
        value.StartsWith('.') || value.StartsWith('~') || Path.IsPathRooted(value)
        || value.Contains(Path.DirectorySeparatorChar, StringComparison.Ordinal)
        || value.Contains(Path.AltDirectorySeparatorChar, StringComparison.Ordinal);

    /// <summary>A source as stored, without its id: two sources that read the same are the same source.</summary>
    private static string Canonical(CollectionSource source) =>
        JsonSerializer.Serialize(source with { Id = Guid.Empty },
            (JsonTypeInfo<CollectionSource>)CollectionJson.StoreOptions.GetTypeInfo(typeof(CollectionSource)));

    private static void TryDelete(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CliLog.Warn(LogCategories.Sources, $"Could not remove the temporary Library data in {directory}: {ex.Message}");
        }
    }
}
