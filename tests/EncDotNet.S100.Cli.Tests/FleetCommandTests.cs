using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Routes.Rtz;
using EncDotNet.S100.Testing.Scenarios;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace EncDotNet.S100.Cli.Tests;

/// <summary>
/// <c>s100 fleet status</c>, <c>s100 fleet check</c> and the fleet tools of
/// <c>s100 mcp serve</c> (#2153), over a synthetic NMEA recording and the
/// warnings-on-route scenario.
/// </summary>
[Collection(ConsoleCollection.Name)]
public sealed class FleetCommandTests : IDisposable
{
    private const int AuroraImo = 9074729;
    private const uint AuroraMmsi = 366100100;
    private const uint HawkMmsi = 366200200;
    private const int BareImo = 9168831;

    private readonly string _root = Directory.CreateTempSubdirectory("s100-fleet-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Status_lists_every_vessel_and_binds_an_imo_number_to_its_mmsi()
    {
        var recording = Recording(
            Aivdm.Static(AuroraMmsi, AuroraImo, "MV AURORA", draughtMetres: 9),
            Aivdm.Position(AuroraMmsi, 47.65, -122.4, 10, 90));

        var (exit, stdout, _) = Run("fleet", "status", "--fleet", Fleet(), "--source", "ais.aisstream:NmeaInput=" + recording, "--wait", "3", "--format", "json");

        Assert.Equal(0, exit);
        var json = JsonNode.Parse(stdout)!;
        Assert.Equal(["nmea"], json["sources"]!.AsArray().Select(s => s!.GetValue<string>()));
        var fleet = Assert.Single(json["fleets"]!.AsArray())!;
        Assert.Equal((1, 2), (fleet["live"]!.GetValue<int>(), fleet["unheard"]!.GetValue<int>()));
        var aurora = Vessel(fleet, "imo:9074729");
        Assert.Equal(("live", AuroraMmsi, "MV AURORA"), (aurora["presence"]!.GetValue<string>(), aurora["mmsi"]!.GetValue<uint>(), aurora["name"]!.GetValue<string>()));
        Assert.NotEqual("unbound", aurora["binding"]!.GetValue<string>());
        Assert.Equal(47.65, aurora["position"]!["latitude"]!.GetValue<double>(), 4);
        Assert.Equal(10, aurora["speedKnots"]!.GetValue<double>(), 1);
        Assert.Contains("draught_mismatch", Flags(aurora));
        Assert.Equal(["unheard"], Flags(Vessel(fleet, "mmsi:366200200")));
        Assert.Equal(["no_mmsi", "unheard"], Flags(Vessel(fleet, "imo:9168831")));
    }

    [Fact]
    public void Status_as_a_table_names_the_vessels_and_warns_about_what_it_cannot_follow()
    {
        var recording = Recording(Aivdm.Position(HawkMmsi, 47.62, -122.4, 9, 0));

        var (exit, stdout, stderr) = Run("fleet", "status", "--fleet", Fleet(), "--source", "ais.aisstream:NmeaInput=" + recording, "--wait", "2");

        Assert.Equal(0, exit);
        Assert.Contains("1 live, 0 stale, 0 silent, 2 unheard", stdout, StringComparison.Ordinal);
        Assert.Contains("│ HARBOUR HAWK │", stdout, StringComparison.Ordinal);
        Assert.Contains("No MMSI known for MV AURORA, imo:9168831: no static data", stderr, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("nmea.weather", "not an AIS source")]
    [InlineData("ais.aisstream:ApiKey=secret", "ENCDOTNET_AIS_STREAM_KEY")]
    [InlineData("ais.aisstream:NmeaInput=/no/such/recording.nmea", "not found")]
    public void Status_refuses_a_source_it_cannot_use(string source, string reason)
    {
        var (exit, _, stderr) = Run("fleet", "status", "--fleet", Fleet(), "--source", source, "--wait", "0");

        Assert.Equal(2, exit);
        Assert.Contains(reason, stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void Status_refuses_a_file_that_is_not_a_fleet()
    {
        var path = Path.Combine(_root, "broken.json");
        File.WriteAllText(path, "{ not json");

        var (exit, _, stderr) = Run("fleet", "status", "--fleet", path, "--source", "ais.openwaters");

        Assert.Equal(2, exit);
        Assert.Contains("Not a readable fleet file", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void Status_with_compliance_reports_active_chart_violations_in_json_and_table()
    {
        var warningDataset = ActiveWarningDataset();

        // Place HARBOUR HAWK inside the unbounded S-124 warning surface (51.05..51.12 N, 1.20..1.40 E).
        var recording = Recording(Aivdm.Position(HawkMmsi, 51.085, 1.300, 10, 90));

        var (jsonExit, jsonStdout, _) = Run(
            "fleet", "status",
            "--fleet", Fleet(),
            "--source", "ais.aisstream:NmeaInput=" + recording,
            "--compliance",
            "--dataset", warningDataset,
            "--wait", "3",
            "--format", "json");

        Assert.Equal(0, jsonExit);
        var json = JsonNode.Parse(jsonStdout)!;
        var compliance = json["compliance"];
        Assert.NotNull(compliance);
        Assert.True(compliance!["monitoring"]!.GetValue<bool>());
        Assert.True(compliance["count"]!.GetValue<int>() >= 1);
        var violation = compliance["violations"]!.AsArray().First()!;
        Assert.Equal("navigational_warning", Text(violation, "rule"));
        Assert.Equal("HARBOUR HAWK", Text(violation["vessel"]!, "name"));

        var (tableExit, tableStdout, _) = Run(
            "fleet", "status",
            "--fleet", Fleet(),
            "--source", "ais.aisstream:NmeaInput=" + recording,
            "--compliance",
            "-d", warningDataset,
            "--wait", "3");

        Assert.Equal(0, tableExit);
        Assert.Contains("Compliance", tableStdout, StringComparison.Ordinal);
        Assert.Contains("1 active violation(s)", tableStdout, StringComparison.Ordinal);
        Assert.Contains("navigational_warning", tableStdout, StringComparison.Ordinal);
    }

    [Fact]
    public void Status_validates_compliance_and_dataset_flags()
    {
        var (missingChartsExit, _, _) = Run(
            "fleet", "status", "--fleet", Fleet(), "--source", "ais.openwaters", "--compliance");
        Assert.NotEqual(0, missingChartsExit);

        var missingChartsValidation = new Commands.FleetStatusCommand.Settings
        {
            Fleet = Fleet(),
            Sources = ["ais.openwaters"],
            Compliance = true,
        }.Validate();
        Assert.False(missingChartsValidation.Successful);
        Assert.Contains("--compliance requires", missingChartsValidation.Message, StringComparison.Ordinal);

        var (chartsWithoutFlagExit, _, _) = Run(
            "fleet", "status", "--fleet", Fleet(), "--source", "ais.openwaters", "--charts", "dummy.gml");
        Assert.NotEqual(0, chartsWithoutFlagExit);

        var chartsWithoutFlagValidation = new Commands.FleetStatusCommand.Settings
        {
            Fleet = Fleet(),
            Sources = ["ais.openwaters"],
            Datasets = ["dummy.gml"],
        }.Validate();
        Assert.False(chartsWithoutFlagValidation.Successful);
        Assert.Contains("applies only with --compliance", chartsWithoutFlagValidation.Message, StringComparison.Ordinal);
    }

    private string ActiveWarningDataset()
    {
        var path = Path.Combine(_root, "active_warning.gml");
        File.WriteAllText(path, """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <S124:Dataset xmlns:gml="http://www.opengis.net/gml/3.2" xmlns:S124="http://www.iho.int/S124/gml/2.0" xmlns:S100="http://www.iho.int/s100gml/5.0" xmlns:xlink="http://www.w3.org/1999/xlink" gml:id="ZZ.S124.TEST.1">
                <S100:DatasetIdentificationInformation>
                    <S100:encodingSpecification>S-100 Part 10b</S100:encodingSpecification>
                    <S100:encodingSpecificationEdition>1.0</S100:encodingSpecificationEdition>
                    <S100:productIdentifier>S-124</S100:productIdentifier>
                    <S100:productEdition>2.0.0</S100:productEdition>
                    <S100:applicationProfile>1</S100:applicationProfile>
                    <S100:datasetFileIdentifier>active_warning.gml</S100:datasetFileIdentifier>
                    <S100:datasetTitle>Dover Exclusion Zone</S100:datasetTitle>
                    <S100:datasetReferenceDate>2026-01-01</S100:datasetReferenceDate>
                    <S100:datasetLanguage>eng</S100:datasetLanguage>
                    <S100:datasetTopicCategory>oceans</S100:datasetTopicCategory>
                    <S100:datasetPurpose>base</S100:datasetPurpose>
                    <S100:updateNumber>0</S100:updateNumber>
                </S100:DatasetIdentificationInformation>
                <S124:members>
                    <S124:NavwarnPreamble gml:id="ZZ.S124.TEST.1.0">
                        <S124:generalArea>
                            <S124:locationName><S124:language>eng</S124:language><S124:text>English Channel</S124:text></S124:locationName>
                        </S124:generalArea>
                        <S124:messageSeriesIdentifier>
                            <S124:agencyResponsibleForProduction>Test</S124:agencyResponsibleForProduction>
                            <S124:nameOfSeries>NAVAREA I</S124:nameOfSeries>
                            <S124:nationality>Zz</S124:nationality>
                            <S124:warningNumber>217</S124:warningNumber>
                            <S124:warningType code="4">NAVAREA Navigational Warning</S124:warningType>
                            <S124:year>2026</S124:year>
                        </S124:messageSeriesIdentifier>
                        <S124:navwarnTitle><S124:language>eng</S124:language><S124:text>Live firing exclusion</S124:text></S124:navwarnTitle>
                        <S124:intService>true</S124:intService>
                        <S124:navwarnTypeGeneral code="11">Military</S124:navwarnTypeGeneral>
                        <S124:publicationTime>2026-01-01T00:00:00Z</S124:publicationTime>
                    </S124:NavwarnPreamble>
                    <S124:NavwarnPart gml:id="ZZ.S124.TEST.1.1">
                        <S124:warningInformation>
                            <S124:information><S124:language>eng</S124:language><S124:text>EXCLUSION ZONE IN FORCE.</S124:text></S124:information>
                            <S124:navwarnTypeDetails code="111">Exclusion Zone</S124:navwarnTypeDetails>
                        </S124:warningInformation>
                        <S124:header xlink:href="#ZZ.S124.TEST.1.0"/>
                        <S124:geometry>
                            <S100:surfaceProperty>
                                <S100:Polygon gml:id="ZZ.S124.TEST.1.1.poly" srsName="https://www.opengis.net/def/crs/EPSG/0/4326" srsDimension="2">
                                    <gml:exterior>
                                        <gml:LinearRing>
                                            <gml:posList>51.0500 1.2000 51.0500 1.4000 51.1200 1.4000 51.1200 1.2000 51.0500 1.2000</gml:posList>
                                        </gml:LinearRing>
                                    </gml:exterior>
                                </S100:Polygon>
                            </S100:surfaceProperty>
                        </S124:geometry>
                    </S124:NavwarnPart>
                </S124:members>
            </S124:Dataset>
            """);
        return path;
    }

    [Fact]
    public void Check_finds_the_warnings_on_a_vessels_whole_route()
    {
        var (charts, routes, _) = Scenario();

        var (exit, stdout, stderr) = Run("fleet", "check", "--fleet", Fleet(), "--routes", routes, "--charts", charts, "--format", "json");

        Assert.Equal(7, exit);
        var vessels = JsonNode.Parse(stdout)!["vessels"]!.AsArray();
        Assert.Equal(3, vessels.Count);
        var aurora = vessels[0]!;
        Assert.Equal(("imo:9074729", "checked", "route_start"), (Text(aurora, "vessel"), Text(aurora, "state"), Text(aurora, "checkedFrom")));
        Assert.Contains(aurora["findings"]!.AsArray(), f => Text(f!, "code") == "s124.on_route");
        // Its route has no draft, so the profile's is used.
        Assert.NotEqual("draft_missing", aurora["checks"]!.AsArray().Single(c => Text(c!, "name") == "clearance")!["reason"]?.GetValue<string>());
        Assert.All(vessels.Skip(1), v => Assert.Equal("no_voyage", Text(v!, "state")));
        Assert.Contains("isn't in the fleet", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_starts_from_a_vessels_live_position()
    {
        var (charts, routes, route) = Scenario();
        var middle = Between(route.Plan.Legs[^1].Points[0], route.Plan.Legs[^1].Points[^1]);
        var recording = Recording(
            Aivdm.Static(AuroraMmsi, AuroraImo, "MV AURORA", draughtMetres: 7),
            Aivdm.Position(AuroraMmsi, middle.Latitude, middle.Longitude, 10, 90));

        var (_, stdout, _) = Run(
            "fleet", "check", "--fleet", Fleet(), "--routes", routes, "--charts", charts, "--format", "json",
            "--source", "ais.aisstream:NmeaInput=" + recording, "--wait", "3", "--fail-on", "never");

        var aurora = JsonNode.Parse(stdout)!["vessels"]![0]!;
        Assert.Equal("position", Text(aurora, "checkedFrom"));
        Assert.Equal(route.Plan.Legs.Count - 1, aurora["firstLegIndex"]!.GetValue<int>());
    }

    [Fact]
    public void Check_writes_markdown_by_default()
    {
        var (charts, routes, _) = Scenario();

        var (exit, stdout, _) = Run("fleet", "check", "--fleet", Fleet(), "--routes", routes, "--charts", charts, "--fail-on", "never");

        Assert.Equal(0, exit);
        Assert.StartsWith("# Fleet check\n", stdout, StringComparison.Ordinal);
        Assert.Contains("## MV AURORA", stdout, StringComparison.Ordinal);
        Assert.Contains("`s124.on_route`", stdout, StringComparison.Ordinal);
        Assert.Contains("| No route |", stdout, StringComparison.Ordinal);
        Assert.Contains("Not for navigation", stdout, StringComparison.Ordinal);
    }

    [Fact]
    public void Of_several_routes_a_vessel_is_on_the_last_that_departed()
    {
        var now = new DateTimeOffset(2026, 6, 10, 0, 0, 0, TimeSpan.Zero);
        var folder = Directory.CreateDirectory(Path.Combine(_root, "several")).FullName;
        WriteRoute(Path.Combine(folder, "a.rtz"), [new(47, -122), new(47.1, -122)], now.AddDays(-9), AuroraImo);
        WriteRoute(Path.Combine(folder, "b.rtz"), [new(47, -122), new(47.1, -122)], now.AddDays(-1), AuroraImo);
        WriteRoute(Path.Combine(folder, "c.rtz"), [new(47, -122), new(47.1, -122)], now.AddDays(3), AuroraImo);
        var warnings = new List<string>();

        var routes = FleetFiles.MatchRoutes(folder, FleetFiles.Read(Fleet()), now, warnings);

        Assert.Equal("b.rtz", Path.GetFileName(Assert.Single(routes).Value.Path));
        Assert.Equal(2, warnings.Count);
    }

    [Fact]
    public async Task Mcp_serve_follows_and_checks_the_fleet()
    {
        var host = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "s100.exe" : "s100");
        Assert.SkipUnless(File.Exists(host), $"CLI host not found: {host}");
        var (charts, _, route) = Scenario();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        await using var client = await McpClient.CreateAsync(
            new StdioClientTransport(new StdioClientTransportOptions
            {
                Name = "s100-mcp-serve-fleet",
                Command = host,
                Arguments = ["mcp", "serve", charts, "--fleet", Fleet(), "--toolsets", "fleet"],
            }),
            cancellationToken: cts.Token);

        async Task<JsonNode> Call(string tool, Dictionary<string, object?> arguments)
        {
            var result = await client.CallToolAsync(tool, arguments, cancellationToken: cts.Token);
            var text = result.Content.OfType<TextContentBlock>().First().Text;
            Assert.False(result.IsError ?? false, text);
            return JsonNode.Parse(text)!;
        }

        var status = await Call("get_fleet_status", []);
        Assert.Empty(status["sources"]!.AsArray());
        Assert.Equal(3, status["fleets"]![0]!["unheard"]!.GetValue<int>());

        var assigned = await Call("assign_voyage", new() { ["vessel"] = "MV AURORA", ["route"] = route.Path });
        Assert.Equal("signal_lost", Text(assigned["voyage"]!, "status"));

        var alerts = await Call("get_fleet_alerts", new() { ["unacknowledgedOnly"] = true });
        var alert = Assert.Single(alerts["alerts"]!.AsArray())!;
        Assert.Equal("voyage_signal_lost", Text(alert, "kind"));
        var statusWithAlert = await Call("get_fleet_status", []);
        Assert.Equal(1, statusWithAlert["fleets"]![0]!["activeAlertCount"]!.GetValue<int>());
        Assert.Equal(1, statusWithAlert["fleets"]![0]!["unacknowledgedAlertCount"]!.GetValue<int>());

        var ack = await Call("acknowledge_fleet_alert", new() { ["alertId"] = Text(alert, "alertId") });
        Assert.True(ack["acknowledged"]!.GetValue<bool>());
        Assert.Empty((await Call("get_fleet_alerts", new() { ["unacknowledgedOnly"] = true }))["alerts"]!.AsArray());

        var first = await Call("check_fleet_risks", new() { ["vessel"] = "9074729" });
        Assert.Null(first["vessels"]![0]!["changes"]);
        Assert.Contains(first["vessels"]![0]!["findings"]!.AsArray(), f => Text(f!, "code") == "s124.on_route");
        var second = await Call("check_fleet_risks", new() { ["vessel"] = "9074729" });
        Assert.Empty(second["vessels"]![0]!["changes"]!["added"]!.AsArray());

        var fleet = await Call("upsert_fleet", new() { ["name"] = "Ferries", ["vessels"] = new[] { new { mmsi = 366300300u, name = "WALLA" } } });
        Assert.True(fleet["created"]!.GetValue<bool>());
        Assert.Equal(2, (await Call("list_fleets", []))["fleets"]!.AsArray().Count);
    }

    private string Fleet()
    {
        var path = Path.Combine(_root, "pacific.csv");
        File.WriteAllText(path,
            "imo,mmsi,name,callSign,lengthM,beamM,draftM,squatM,requiredUkcM,airDraftM,requiredAirGapM,maxWindKn,maxWaveM,notes\n"
            + $"{AuroraImo},,MV AURORA,,,,7,,1,,,,,\n"
            + $",{HawkMmsi},HARBOUR HAWK,,,,,,,,,,,\n"
            + $"{BareImo},,,,,,,,,,,,,\n");
        return path;
    }

    private string Recording(params string[][] messages)
    {
        var path = Path.Combine(_root, "ais.nmea");
        File.WriteAllLines(path, messages.SelectMany(m => m));
        return path;
    }

    /// <summary>The scenario's datasets, and a folder with its route for MV AURORA and one for a stranger.</summary>
    private (string Charts, string Routes, RouteFile Route) Scenario()
    {
        var charts = Path.Combine(_root, "charts");
        var generated = ScenarioGenerator.Generate(SyntheticScenarios.WarningsOnRoute(), charts);
        var source = RouteFileReader.Read(generated.Datasets.Single(d => Path.GetFileNameWithoutExtension(d.RelativePath) == "421ZZ00WARN").FullPath);
        var points = source.Plan.Legs.Select(l => l.Points[0]).Append(source.Plan.Legs[^1].Points[^1]).ToList();
        var routes = Directory.CreateDirectory(Path.Combine(_root, "routes")).FullName;
        var path = Path.Combine(routes, "aurora.rtz");
        WriteRoute(path, points, source.Departure!.Value, AuroraImo);
        WriteRoute(Path.Combine(routes, "stranger.rtz"), points, source.Departure!.Value, 9319466);
        return (charts, routes, RouteFileReader.Read(path));
    }

    private static void WriteRoute(string path, IReadOnlyList<GeoPosition> points, DateTimeOffset departure, int imo) =>
        RtzWriter.Write(new RtzRoute
        {
            Version = RtzVersions.Latest,
            Info = new RtzRouteInfo { RouteName = Path.GetFileNameWithoutExtension(path), VesselImo = imo.ToString(CultureInfo.InvariantCulture) },
            Waypoints = [.. points.Select((p, i) => new RtzWaypoint { Id = i + 1, Position = p })],
            Schedules =
            [
                new RtzSchedule
                {
                    Id = 1,
                    Name = "Plan",
                    Manual = new RtzScheduleTable
                    {
                        Elements = [.. points.Select((_, i) => new RtzScheduleElement { WaypointId = i + 1, Etd = i == 0 ? departure : null, Speed = i == 0 ? null : 10 })],
                    },
                },
            ],
        }, path);

    private static GeoPosition Between(GeoPosition a, GeoPosition b) =>
        new((a.Latitude + b.Latitude) / 2, (a.Longitude + b.Longitude) / 2);

    private static JsonNode Vessel(JsonNode fleet, string key) =>
        fleet["vessels"]!.AsArray().Single(v => Text(v!, "key") == key)!;

    private static string[] Flags(JsonNode vessel) => [.. vessel["flags"]!.AsArray().Select(f => f!.GetValue<string>())];

    private static string Text(JsonNode node, string name) => node[name]!.GetValue<string>();

    private static (int Exit, string Stdout, string Stderr) Run(params string[] args)
    {
        var (originalOut, originalError) = (Console.Out, Console.Error);
        var (stdout, stderr) = (new StringWriter(), new StringWriter());
        Console.SetOut(stdout);
        Console.SetError(stderr);
        try
        {
            return (CliApp.Build().Run(args), stdout.ToString(), stderr.ToString());
        }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }
    }

    /// <summary>Writes AIS messages as AIVDM sentences (ITU-R M.1371-5 Annex 8, NMEA 0183 six-bit armouring).</summary>
    private static class Aivdm
    {
        public static string[] Position(uint mmsi, double latitude, double longitude, double knots, double course) =>
            Sentences(Bits(1, 6) + Bits(0, 2) + Bits(mmsi, 30) + Bits(0, 4) + Bits(-128, 8) + Bits((long)(knots * 10), 10) + Bits(1, 1)
                + Bits((long)Math.Round(longitude * 600000), 28) + Bits((long)Math.Round(latitude * 600000), 27)
                + Bits((long)(course * 10), 12) + Bits((long)course, 9) + Bits(60, 6) + Bits(0, 2 + 3 + 1 + 19));

        public static string[] Static(uint mmsi, int imo, string name, double draughtMetres) =>
            Sentences(Bits(5, 6) + Bits(0, 2) + Bits(mmsi, 30) + Bits(0, 2) + Bits(imo, 30) + SixBit("", 7) + SixBit(name, 20)
                + Bits(70, 8) + Bits(0, 30) + Bits(1, 4) + Bits(0, 20) + Bits((long)(draughtMetres * 10), 8) + SixBit("SEATTLE", 20) + Bits(0, 2));

        private static string Bits(long value, int width)
        {
            var text = new StringBuilder(width);
            for (var i = width - 1; i >= 0; i--)
                text.Append(((value >> i) & 1) == 1 ? '1' : '0');
            return text.ToString();
        }

        private static string SixBit(string text, int length) =>
            string.Concat(text.PadRight(length, '@').Select(c => Bits(c >= 64 ? c - 64 : c, 6)));

        private static string[] Sentences(string bits)
        {
            var padding = (6 - (bits.Length % 6)) % 6;
            bits += new string('0', padding);
            var payload = string.Concat(Enumerable.Range(0, bits.Length / 6)
                .Select(i => Convert.ToInt32(bits.Substring(i * 6, 6), 2))
                .Select(v => (char)(v < 40 ? v + 48 : v + 56)));
            var parts = payload.Chunk(56).Select(c => new string(c)).ToList();
            var id = parts.Count > 1 ? "1" : "";
            return [.. parts.Select((part, i) =>
            {
                var body = $"AIVDM,{parts.Count},{i + 1},{id},A,{part},{(i == parts.Count - 1 ? padding : 0)}";
                return $"!{body}*{body.Aggregate(0, (sum, c) => sum ^ c):X2}";
            })];
        }
    }
}
