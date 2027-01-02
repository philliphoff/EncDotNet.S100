using EncDotNet.S100.Cli.Commands;
using EncDotNet.S100.Cli.Infrastructure.Logging;
using Spectre.Console;
using Spectre.Console.Cli;
using Spectre.Console.Cli.Help;

namespace EncDotNet.S100.Cli.Infrastructure;

/// <summary>
/// Builds the configured <see cref="CommandApp"/> for the <c>s100</c> CLI.
/// Shared by the executable entry point and the test suite.
/// </summary>
internal static class CliApp
{
    public static CommandApp Build(
        string? applicationVersion = null,
        IAnsiConsole? console = null,
        IHelpProvider? helpProvider = null,
        LoggingInterceptor? logging = null)
    {
        var app = new CommandApp();
        app.Configure(config =>
        {
            config.SetInterceptor(logging ?? new LoggingInterceptor());

            config.SetApplicationName("s100");
            config.SetApplicationVersion(
                applicationVersion ?? CliVersionInfo.FromAssembly(typeof(CliApp).Assembly).InformationalVersion);
            // Without a terminal the detected width can be -1, which
            // truncates every line to "…" (issue #1692).
            if (console is not null)
            {
                config.ConfigureConsole(CliConsoleWidth.Ensure(console));
            }
            else
            {
                CliConsoleWidth.Ensure(AnsiConsole.Console);
            }
            config.SetHelpProvider(helpProvider ?? new S100HelpProvider(config.Settings));

            config.AddCommand<RenderCommand>("render")
                .WithDescription("Render one S-100 dataset — or composite several (with --layer, or an entire exchange set) — to an image (PNG, JPEG, WebP) or PDF, optionally framed as a nautical paper-chart sheet (--sheet).")
                .WithExample("render", "dataset.h5", "out.png")
                .WithExample("render", "enc.000", "sheet.pdf", "--chart-theme", "paper", "--sheet", "--dpi", "300")
                .WithExample("render", "warnings.gml", "out.png", "--width", "2048", "--height", "1536")
                .WithExample("render", "currents.h5", "out.png", "--time-step", "2", "--palette", "night")
                .WithExample("render", "--layer", "enc.000", "--layer", "bathy.h5", "--layer", "warnings.gml", "chart.png")
                .WithExample("render", "--layer", "enc.000", "--layer", "bathy.h5", "-o", "chart.png", "--bbox", "-1.5,50.0,-1.0,50.5")
                .WithExample("render", "exchange-set/", "chart.png")
                .WithExample("render", "--exchange-set", "exchange-set.zip", "-o", "chart.png", "--only", "S101,S102");

            config.AddBranch("tiles", tiles =>
            {
                tiles.SetDescription("Make and serve XYZ Web-Mercator raster tiles of S-100 datasets for web maps.");

                tiles.AddCommand<TilesExportCommand>("export")
                    .WithDescription("Render one or more S-100 datasets as an XYZ Web-Mercator raster tile pyramid (a {z}/{x}/{y} directory, a PMTiles archive or an MBTiles database) for web maps such as MapLibre, Leaflet and OpenLayers.")
                    .WithExample("tiles", "export", "enc.000", "-o", "tiles/")
                    .WithExample("tiles", "export", "enc.000", "-o", "chart.pmtiles", "--min-zoom", "10", "--max-zoom", "15")
                    .WithExample("tiles", "export", "--layer", "enc.000", "--layer", "bathy.h5", "-o", "chart.pmtiles", "--tile-size", "512")
                    .WithExample("tiles", "export", "exchange-set/", "-o", "tiles/", "--format", "webp", "--skip-empty")
                    .WithExample("tiles", "export", "enc.000", "-o", "chart.mbtiles", "--max-zoom", "16")
                    .WithExample("tiles", "export", "--from", "exchange-set.zip", "-o", "chart.pmtiles", "--bbox", "-1.5,50.0,-1.0,50.5", "--palette", "night");

                tiles.AddCommand<TilesServeCommand>("serve")
                    .WithDescription("Serve XYZ raster tiles with a TileJSON document, as a tile source for local web maps: a built tile set (a {z}/{x}/{y} directory, a PMTiles archive or an MBTiles database), or datasets rendered on demand in the day, dusk and night palettes and, for S-104/S-111, at the time step a ?t= query parameter names.")
                    .WithExample("tiles", "serve", "chart.pmtiles")
                    .WithExample("tiles", "serve", "chart.mbtiles", "--port", "9000")
                    .WithExample("tiles", "serve", "tiles/", "--host", "0.0.0.0")
                    .WithExample("tiles", "serve", "enc.000")
                    .WithExample("tiles", "serve", "--layer", "enc.000", "--layer", "bathy.h5", "--palette", "night")
                    .WithExample("tiles", "serve", "exchange-set/", "--only", "S101", "--max-zoom", "16")
                    .WithExample("tiles", "serve", "exchange-set/", "--cache-dir", "tile-cache")
                    .WithExample("tiles", "serve", "--layer", "enc.000", "--layer", "currents.h5");
            });

            config.AddBranch("route", route =>
            {
                route.SetDescription("Check routes against S-100 data.");

                route.AddCommand<RouteCheckCommand>("check")
                    .WithDescription("Check an RTZ or S-421 route against datasets headlessly: land, drying ground, the safety contour, charted dangers, restricted and protected areas, S-124 warnings, chart coverage and, with a draft, under-keel clearance. Exits with code 7 on Must review findings, for CI.")
                    .WithExample("route", "check", "route.rtz", "exchange-set/")
                    .WithExample("route", "check", "route.gml", "enc.000", "bathy.h5", "warnings.gml", "--draft", "7", "--required-ukc", "1")
                    .WithExample("route", "check", "route.rtz", "exchange-set.zip", "--safety-contour", "10", "--safety-depth", "10", "--corridor", "100")
                    .WithExample("route", "check", "route.gml", "exchange-set/", "--departure", "2026-03-01T06:00Z", "--speed", "8", "--format", "json");
            });

            config.AddBranch("fleet", fleet =>
            {
                fleet.SetDescription("Follow a fleet of vessels over AIS and check what lies ahead of them.");

                fleet.AddCommand<FleetStatusCommand>("status")
                    .WithDescription("Listen to AIS and report every vessel of a fleet: live, stale, silent or unheard, its position, speed and course, and the MMSI its IMO number has.")
                    .WithExample("fleet", "status", "--fleet", "fleet.json", "--source", "ais.openwaters")
                    .WithExample("fleet", "status", "--fleet", "fleet.csv", "--source", "ais.aisstream:NmeaInput=udp:10110", "--wait", "60", "--format", "json");

                fleet.AddCommand<FleetCheckCommand>("check")
                    .WithDescription("Check what lies ahead of a fleet's vessels on their routes: areas, S-124 warnings, under-keel clearance and weather. Exits with code 7 on Must review findings, for CI.")
                    .WithExample("fleet", "check", "--fleet", "fleet.json", "--routes", "routes/", "--charts", "exchange-set/")
                    .WithExample("fleet", "check", "--fleet", "fleet.json", "--routes", "routes/", "--charts", "exchange-set/", "--charts", "wind.grib2", "--source", "ais.openwaters", "--format", "json");
            });

            config.AddBranch("tides", tides =>
            {
                tides.SetDescription("Predict tides and tidal currents offline from harmonic constituents (NOAA CO-OPS stations). Astronomical tide and current only, not a forecast; not for navigation.");

                tides.AddCommand<TidesStationsCommand>("stations")
                    .WithDescription("List tide stations near a point, nearest first, with their kind (harmonic or subordinate), reference station and datums.")
                    .WithExample("tides", "stations", "--near", "47.6,-122.34")
                    .WithExample("tides", "stations", "--near", "47.6,-122.34", "--radius", "20nm", "--limit", "5", "--format", "json");

                tides.AddCommand<TidesPredictCommand>("predict")
                    .WithDescription("Predict the tide at a station: heights at a step, or the highs and lows, as a table, CSV, JSON or an S-104 dataset.")
                    .WithExample("tides", "predict", "9447130")
                    .WithExample("tides", "predict", "Seattle", "--from", "2026-11-13T12:00", "--to", "2026-11-13T18:00", "--step", "10m")
                    .WithExample("tides", "predict", "9447130", "--highs-lows", "--from", "2026-11-13", "--to", "2026-11-20")
                    .WithExample("tides", "predict", "--near", "47.6,-122.34", "--datum", "LAT", "--format", "csv")
                    .WithExample("tides", "predict", "9447130", "--from", "2026-11-13", "--to", "2026-11-20", "--step", "6m", "--format", "s104", "-o", "seattle.h5");

                tides.AddBranch("currents", currents =>
                {
                    currents.SetDescription("Predict tidal currents offline from harmonic constituents (NOAA CO-OPS current stations). Astronomical current only, not a forecast; not for navigation.");

                    currents.AddCommand<TidesCurrentStationsCommand>("stations")
                        .WithDescription("List tidal current stations near a point, nearest first, with their kind, reference station, depth and flood and ebb directions.")
                        .WithExample("tides", "currents", "stations", "--near", "48.406,-122.643")
                        .WithExample("tides", "currents", "stations", "--near", "37.82,-122.46", "--radius", "5nm", "--format", "json");

                    currents.AddCommand<TidesCurrentPredictCommand>("predict")
                        .WithDescription("Predict the tidal current at a current station: speed and direction at a step, or the slacks and maxima, as a table, CSV, JSON or an S-111 dataset.")
                        .WithExample("tides", "currents", "predict", "PUG1701_33")
                        .WithExample("tides", "currents", "predict", "Deception Pass", "--events", "--from", "2026-11-13", "--to", "2026-11-14")
                        .WithExample("tides", "currents", "predict", "--near", "37.82,-122.46", "--step", "10m", "--format", "csv")
                        .WithExample("tides", "currents", "predict", "PUG1701_33", "--from", "2026-11-13", "--to", "2026-11-20", "--step", "10m", "--format", "s111", "-o", "deception-pass.h5");
                });

                tides.AddCommand<TidesUpdateCommand>("update")
                    .WithDescription("Download NOAA CO-OPS's tide and current stations into the offline catalogue, from the EncDotNet.S100 mirror (one file) or NOAA itself (about 10 minutes), or check whether there's newer data.")
                    .WithExample("tides", "update")
                    .WithExample("tides", "update", "--check")
                    .WithExample("tides", "update", "--from", "noaa");

                tides.AddCommand<TidesPublishCommand>("publish")
                    .WithDescription("Prepare a tide station catalogue for a mirror: check it against the published one, keep the published file when the data hasn't changed, and write the catalogue and its manifest into a folder to upload. Exits with code 9 when the catalogue fails the check.")
                    .WithExample("tides", "publish", "out/", "--catalogue", "candidate.json.gz", "--previous", "published/", "--crawled")
                    .WithExample("tides", "publish", "out/", "--catalogue", "published/tide-stations.json.gz", "--previous", "published/", "--summary", "summary.md");
            });

            config.AddCommand<ValidateCommand>("validate")
                .WithDescription("Validate an S-100 dataset against its product specification's normative rule pack, or verify and check an exchange set (S-100 Part 15 signatures and the S-158:100 exchange-set checks, or S-57 / S-63 CATALOG.031 CRCs and S-58). --list-checks reports how much of each IHO check catalogue the rule packs implement.")
                .WithExample("validate", "warnings.gml")
                .WithExample("validate", "route.gml", "--strict")
                .WithExample("validate", "chart.000", "--suppress", "S158-101-101_1251,S158-100-100_0030")
                .WithExample("validate", "currents.h5", "--format", "json")
                .WithExample("validate", "chart.000", "depths.h5", "waterlevels.h5")
                .WithExample("validate", "exchangeset/CATALOG.XML")
                .WithExample("validate", "exchangeset.zip", "--format", "json")
                .WithExample("validate", "s57set/CATALOG.031")
                .WithExample("validate", "--list-checks");

            config.AddCommand<InfoCommand>("info")
                .WithDescription("Show the detected spec, edition, and available time steps for a dataset.")
                .WithExample("info", "dataset.h5");

            config.AddCommand<IdentifyCommand>("identify")
                .WithDescription("Headless ECDIS-style pick: identify vector features and sample coverage values at a lat/lon across one or more dataset layers.")
                .WithExample("identify", "warnings.gml", "--lat", "50.1", "--lon", "-1.3")
                .WithExample("identify", "--layer", "enc.000", "--layer", "bathy.h5", "--lat", "50.1", "--lon", "-1.3")
                .WithExample("identify", "--from", "exchange-set.zip", "--lat", "50.1", "--lon", "-1.3", "--format", "json");

            config.AddCommand<HealthCommand>("health")
                .WithDescription("Ask a running tiles serve or feed serve on this machine for its /healthz health check; exits 0 when it answers, for container health checks.")
                .WithExample("health")
                .WithExample("health", "--port", "8100");

            config.AddCommand<SourcesCommand>("sources")
                .WithDescription("List the live data sources --source and MCP's add_data_source take (NDBC observations, NMEA own-ship weather, AIS targets), with their options and what each needs.")
                .WithExample("sources");

            config.AddCommand<ListSpecsCommand>("list-specs")
                .WithDescription("List supported product specifications and headless-render capability.")
                .WithExample("list-specs");

            config.AddBranch("s57", s57 =>
            {
                s57.SetDescription("S-57 (IHO S-57 / ENC) specific operations.");

                s57.AddCommand<S57ConvertCommand>("convert")
                    .WithDescription("Convert an S-57 base cell to an S-101 dataset, or an inland ENC cell to an S-401 dataset (ISO/IEC 8211).")
                    .WithExample("s57", "convert", "-o", "my-s101-dataset.000", "my-s57-dataset.000")
                    .WithExample("s57", "convert", "-o", "my-s401-dataset.000", "my-inland-s57-dataset.000")
                    .WithExample("s57", "convert", "--target", "s101", "-o", "my-s101-dataset.000", "my-inland-s57-dataset.000");
            });

            config.AddBranch("s101", s101 =>
            {
                s101.SetDescription("S-101 (IHO S-101 ENC) specific operations.");

                s101.AddCommand<S101ConvertCommand>("convert")
                    .WithDescription("Convert an S-101 base dataset to an S-57 base cell, following S-65 Annex C, for testing and for tools that read only S-57. The output is not a production ENC.")
                    .WithExample("s101", "convert", "--to", "s57", "-o", "XX5CELL1.000", "101XX00CELL1.000")
                    .WithExample("s101", "convert", "--to", "s57", "-o", "XX5CELL1.000", "101XX00CELL1.000", "--report", "report.json")
                    .WithExample("s101", "convert", "--to", "s57", "--exchange-set", "--cell-name", "XX5CELL1", "-o", "s57set", "101XX00CELL1.000")
                    .WithExample("s101", "convert", "--to", "s57", "--no-optional-inform", "--inform-length", "truncate", "-o", "XX5CELL1.000", "101XX00CELL1.000");
            });

            config.AddBranch("s102", s102 =>
            {
                s102.SetDescription("S-102 (IHO S-102 Bathymetric Surface) specific operations.");

                s102.AddCommand<S102ConvertCommand>("convert")
                    .WithDescription("Convert gridded bathymetry (a single-resolution BAG, one band of a GeoTIFF, an ESRI ASCII grid or XYZ points) to an S-102 Edition 3.0.0 dataset. The sign, horizontal CRS and vertical datum come from the source or the options, never a guess.")
                    .WithExample("s102", "convert", "-o", "102US00SURVEY.h5", "survey.bag")
                    .WithExample("s102", "convert", "--vertical-datum", "12", "-o", "102US00SURVEY.h5", "survey.bag")
                    .WithExample("s102", "convert", "--horizontal-crs", "32618", "--bbox", "-75.6,38.9,-75.5,39.0", "-o", "102US00SURVEY.h5", "survey.bag")
                    .WithExample("s102", "convert", "--positive", "up", "--vertical-datum", "MLLW", "-o", "102US00GRID.h5", "survey.tif")
                    .WithExample("s102", "convert", "--positive", "up", "--vertical-datum", "MLLW", "--band", "1", "-o", "102US00GRID.h5", "elevation-uncertainty.tif");
            });

            config.AddBranch("s104", s104 =>
            {
                s104.SetDescription("S-104 (IHO S-104 water level) specific operations.");

                s104.AddCommand<S104ConvertCommand>("convert")
                    .WithDescription("Convert water level on a regular latitude/longitude grid in a NetCDF-CF model file to an S-104 regular-grid dataset (data coding format 2). --vertical-datum is required and isn't guessed; heights are written as given, or moved by a constant --datum-offset or a --datum-offset-grid interpolated at each node. Model output: not for navigation.")
                    .WithExample("s104", "convert", "zos.nc", "-o", "104ZZ00ZOS.h5", "--vertical-datum", "MSL")
                    .WithExample("s104", "convert", "model.nc", "-o", "out.h5", "--vertical-datum", "3", "--variable", "zeta", "--bbox", "-1.5,50.0,-1.0,50.5")
                    .WithExample("s104", "convert", "model.nc", "-o", "out.h5", "--vertical-datum", "MSL", "--from", "2026-11-13T00:00Z", "--to", "2026-11-14T00:00Z", "--step", "1h")
                    .WithExample("s104", "convert", "zos.nc", "-o", "104ZZ00ZOS.h5", "--vertical-datum", "LAT", "--datum-offset", "1.2")
                    .WithExample("s104", "convert", "zos.nc", "-o", "104ZZ00ZOS.h5", "--vertical-datum", "LAT", "--datum-offset-grid", "msl_above_lat.nc");
            });

            config.AddBranch("s111", s111 =>
            {
                s111.SetDescription("S-111 (IHO S-111 surface currents) specific operations.");

                s111.AddCommand<S111ConvertCommand>("convert")
                    .WithDescription("Convert surface currents in a NetCDF-CF model file to S-111: a regular latitude/longitude grid as data coding format 2, a curvilinear grid (ROMS) or unstructured mesh (FVCOM, UGRID) as data coding format 3 at the model's own points, without interpolation. Speeds become knots; directions are degrees true toward which the current flows. The level is never guessed. Model output: not for navigation.")
                    .WithExample("s111", "convert", "uv.nc", "-o", "111ZZ00UV.h5")
                    .WithExample("s111", "convert", "model.nc", "-o", "out.h5", "--u-variable", "water_u", "--v-variable", "water_v", "--depth", "0", "--bbox", "-1.5,50.0,-1.0,50.5")
                    .WithExample("s111", "convert", "radar.nc", "-o", "out.h5", "--data-dynamicity", "1", "--from", "2026-11-13T00:00Z", "--to", "2026-11-14T00:00Z", "--step", "1h")
                    .WithExample("s111", "convert", "mesh_surface.nc", "-o", "out.h5", "--depth", "0", "--bbox", "-71.0,41.0,-70.0,42.0");
            });

            config.AddBranch("nis", nis =>
            {
                nis.SetDescription("Esri ArcGIS Maritime S-57 Nautical Information System (NIS) operations.");

                nis.AddCommand<NisConvertCommand>("convert")
                    .WithDescription("Convert one cell of an S-57 Nautical Information System (NIS) in a file geodatabase to an S-57 base cell or exchange set, or to an S-101 dataset, for testing, previewing and tools that read S-57 or S-101. The output is not a production ENC.")
                    .WithExample("nis", "convert", "--list", "TUTORIAL_NIS.gdb")
                    .WithExample("nis", "convert", "--to", "s57", "--cell", "US5CA98M", "-o", "US5CA98M.000", "TUTORIAL_NIS.gdb")
                    .WithExample("nis", "convert", "--to", "s57", "--cell", "US5CA98M.005", "-o", "US5CA98M.000", "--report", "report.json", "TUTORIAL_NIS.gdb")
                    .WithExample("nis", "convert", "--to", "s57", "--cell", "US5NY1DM", "--exchange-set", "-o", "s57set", "TUTORIAL_NIS.gdb")
                    .WithExample("nis", "convert", "--to", "s101", "--cell", "US5CA98M", "-o", "101US00US5CA98M.000", "TUTORIAL_NIS.gdb");
            });

            config.AddBranch("reference", reference =>
            {
                reference.SetDescription("Build and export the chart reference from the catalogues.");

                reference.AddCommand<ReferenceProbeCommand>("probe")
                    .WithDescription("Run each feature type's portrayal rule over the values it reads and write what each combination draws, and why, next to the bundled portrayal catalogue (content/S101/pc/rule-probes.json), keyed by the catalogue hashes. Run it when a bundled catalogue changes.")
                    .WithExample("reference", "probe", "--spec", "S-101")
                    .WithExample("reference", "probe", "--spec", "S-101", "--feature-type", "LateralBeacon", "-o", "beacon.json");

                reference.AddCommand<ReferenceExportCommand>("export")
                    .WithDescription("Write a product's chart reference as a static HTML site that works offline: an index with a search box, and a page per feature type, symbol, line style, area fill, attribute and display setting, with glyphs in the chosen palette and, when the rules have been probed, the variant tables.")
                    .WithExample("reference", "export", "--spec", "S-101", "--palette", "day", "--out", "s101-reference")
                    .WithExample("reference", "export", "--spec", "S-101", "--palette", "night", "--no-probes", "--out", "s101-night");
            });

            config.AddBranch("feed", feed =>
            {
                feed.SetDescription("Publish datasets to other machines as an S-100 feed.");

                feed.AddCommand<FeedServeCommand>("serve")
                    .WithDescription("Serve a folder, exchange set or dataset as an S-100 feed over HTTP; add the printed URL in another machine's viewer (Library → Online Catalogue → Add URL).")
                    .WithExample("feed", "serve", "charts/")
                    .WithExample("feed", "serve", "exchange-set.zip", "--port", "9000")
                    .WithExample("feed", "serve", "charts/", "--host", "0.0.0.0");

                feed.AddCommand<FeedExportCommand>("export")
                    .WithDescription("Write a folder, exchange set or dataset as a static S-100 feed (feed.json plus one zip per dataset) for any web host; re-running updates it incrementally.")
                    .WithExample("feed", "export", "charts/", "--out", "site/charts")
                    .WithExample("feed", "export", "exchange-set.zip", "-o", "export", "--title", "Harbour survey");
            });

            config.AddBranch("addin", addin =>
            {
                addin.SetDescription("Check, try and package SoundCharts add-ins.");

                addin.AddCommand<AddinValidateCommand>("validate")
                    .WithDescription("Check an add-in folder as SoundCharts would: read addin.json, start the add-in, complete the handshake and the health check, and compare what the add-in says about itself with addin.json. Prints the fingerprint SoundCharts shows for review.")
                    .WithExample("addin", "validate", "bin/Debug/net10.0")
                    .WithExample("addin", "validate", "addins/", "--format", "json");

                addin.AddCommand<AddinProbeCommand>("probe")
                    .WithDescription("Connect to an add-in, a local folder or a running add-in's address, subscribe to one capability (AIS, position, sonar or alerts) with the given options, and write each message that arrives to standard output as a line of JSON.")
                    .WithExample("addin", "probe", "bin/Debug/net10.0")
                    .WithExample("addin", "probe", "bin/Debug/net10.0", "--capability", "ais", "--bbox", "-122.6,47.4,-122.2,47.8", "--count", "10")
                    .WithExample("addin", "probe", "http://127.0.0.1:5000", "--option", "Interval=00:00:01");

                addin.AddCommand<AddinPackCommand>("pack")
                    .WithDescription("Publish an add-in project as a folder ready to copy into an add-ins folder, with its addin.json, and optionally a zip of it (dotnet publish -p:AddinPack=true).")
                    .WithExample("addin", "pack")
                    .WithExample("addin", "pack", "MyAddin.csproj", "--zip")
                    .WithExample("addin", "pack", "-r", "win-x64", "--self-contained", "-o", "dist");
            });

            config.AddBranch("mcp", mcp =>
            {
                mcp.SetDescription("Model Context Protocol (MCP) server operations.");

                mcp.AddCommand<McpServeCommand>("serve")
                    .WithDescription("Serve the S-100 MCP tools over stdio, or over HTTP with --transport http, with a headless session and a dataset-collection Library, so an agent can query, sample, render and fetch data without a GUI.")
                    .WithExample("mcp", "serve", "dataset.h5")
                    .WithExample("mcp", "serve", "--layer", "enc.000", "--layer", "bathy.h5")
                    .WithExample("mcp", "serve", "--from", "exchange-set.zip", "--only", "S101,S102")
                    .WithExample("mcp", "serve", "charts/")
                    .WithExample("mcp", "serve", "--collection", "noaa-s111#sfbofs", "--data-dir", "s100-data")
                    .WithExample("mcp", "serve", "--collection", "charts.s100collection.json")
                    .WithExample("mcp", "serve", "charts/", "--transport", "http", "--host", "0.0.0.0");
            });
        });
        return app;
    }
}
