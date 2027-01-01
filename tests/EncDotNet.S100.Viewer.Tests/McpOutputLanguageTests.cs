using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using EncDotNet.S100.Collections.Library;
using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Viewer.McpTools;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Routing;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.PassageCheck;
using EncDotNet.S100.Viewer.Services.Watch;
using EncDotNet.S100.Viewer.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// What the MCP tools return while SoundCharts runs in another language
/// (#2253): English, except the tools that mirror the screen and the names
/// saved as the user's own data. The app's own text stays translated.
/// </summary>
/// <remarks>The pseudo-language puts "[", "]" and "~" around every translated string, so what's left in English shows.</remarks>
[Collection(nameof(ProductRegistryDefaultCollection))]
public sealed partial class McpOutputLanguageTests : IDisposable
{
    /// <summary>The tools that report what's on screen, in the language it's shown in (docs/mcp-server.md, "Language of the output").</summary>
    private static readonly string[] ScreenTools = ["ui_tree", "list_notifications"];

    private readonly CultureInfo _before = Strings.Culture;
    private readonly CultureInfo _threadBefore = CultureInfo.CurrentUICulture;
    private readonly string _data = Directory.CreateTempSubdirectory("mcp-language-").FullName;

    public McpOutputLanguageTests()
    {
        App.StartupOptions = new ViewerCommandSettings { DataDir = _data };
        Strings.Culture = CultureInfo.GetCultureInfo("qps-ploc");
        CultureInfo.CurrentUICulture = Strings.Culture;
    }

    public void Dispose()
    {
        App.StartupOptions = null;
        Strings.Culture = _before;
        CultureInfo.CurrentUICulture = _threadBefore;
        try { Directory.Delete(_data, recursive: true); }
        catch (IOException) { }
    }

    [GeneratedRegex(@"~\]")]
    private static partial Regex Translated();

    private static IEnumerable<string> TranslatedIn(JsonNode? node, string path = "") => node switch
    {
        JsonObject o => o.SelectMany(p => TranslatedIn(p.Value, $"{path}.{p.Key}")),
        JsonArray a => a.SelectMany(x => TranslatedIn(x, path + "[]")),
        JsonValue v when v.TryGetValue(out string? text) && Translated().IsMatch(text) => [$"{path} = {text}"],
        _ => [],
    };

    private static void AssertEnglish<T>(T dto) => Assert.Empty(TranslatedIn(JsonSerializer.SerializeToNode(dto)));

    // Every tool of the running app that only reads and needs no arguments.
    [AvaloniaFact]
    public async Task The_tools_that_read_the_apps_state_answer_in_English()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var services = Assert.IsType<ServiceProvider>(App.ConfigureServices());
        var settings = services.GetRequiredService<ViewerSettings>();
        settings.McpEnabled = true;
        settings.McpPort = 0;
        settings.McpConfiguredFromCommandLine = true;
        var routes = services.GetRequiredService<RoutesService>();
        var route = routes.Routes.CreateRoute("Fixture");
        route.AppendWaypoint(new GeoPosition(0, 0));
        route.AppendWaypoint(new GeoPosition(0, 0.02));
        route.SetPassageValue(RoutePassageField.Draft, 11);
        route.SetPassageValue(RoutePassageField.Speed, 6);
        var check = services.GetRequiredService<PassageCheckService>();
        routes.Routes.SetActiveRoute(route);
        routes.IsCheckModeActive = true;
        await check.WhenIdle().WaitAsync(TimeSpan.FromSeconds(60), ct);
        var host = services.GetRequiredService<McpServerHost>();
        await host.Apply(ct);

        await using var client = await McpClient.CreateAsync(
            new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = host.Server!.Endpoint!,
                TransportMode = HttpTransportMode.StreamableHttp,
            }),
            cancellationToken: ct);
        // Their timers look up the charts in the container, so they stop first:
        // before the client closes, which is before the container does.
        using var compliance = services.GetRequiredService<WatchComplianceService>();
        using var anchors = services.GetRequiredService<WatchAnchorService>();
        var answered = new List<string>();
        var translated = new List<string>();
        foreach (var tool in await client.ListToolsAsync(cancellationToken: ct))
        {
            if (!(tool.Name.StartsWith("get_", StringComparison.Ordinal) || tool.Name.StartsWith("list_", StringComparison.Ordinal))
                || ScreenTools.Contains(tool.Name)
                || tool.Name == "list_secom_services" // asks a service registry on the internet
                || (tool.JsonSchema.TryGetProperty("required", out var required) && required.GetArrayLength() > 0))
            {
                continue;
            }

            var result = await client.CallToolAsync(tool.Name, cancellationToken: ct);
            if (result.IsError != true)
                answered.Add(tool.Name);
            foreach (var text in result.Content.OfType<ModelContextProtocol.Protocol.TextContentBlock>())
            {
                // A log line can quote what was shown at the time.
                if (tool.Name != "get_recent_logs")
                    translated.AddRange(TranslatedIn(Parse(text.Text)).Select(t => tool.Name + " " + t));
            }
        }

        // The tool that changes the chart theme, and the catalogues in use with it.
        var theme = await client.CallToolAsync("set_chart_theme", new Dictionary<string, object?> { ["chartTheme"] = "paper" }, cancellationToken: ct);
        var catalogues = await client.CallToolAsync("list_catalogues", cancellationToken: ct);
        Assert.Equal("paper", SplitMapMcpTestKit.Json(theme)["chartTheme"]!.GetValue<string>());
        translated.AddRange(TranslatedIn(SplitMapMcpTestKit.Json(theme)).Concat(TranslatedIn(SplitMapMcpTestKit.Json(catalogues))));

        Assert.Empty(translated);
        string[] expected = ["get_check_state", "get_findings", "get_live_status", "list_catalogues", "list_display_combinations", "list_library_sources"];
        Assert.Empty(expected.Except(answered));
        Assert.Matches(Translated(), Strings.RouteCheck_CrossesLand);

        static JsonNode? Parse(string text)
        {
            try { return JsonNode.Parse(text); }
            catch (JsonException) { return JsonValue.Create(text); }
        }
    }

    [Fact]
    public async Task A_route_checks_state_clearance_and_findings_are_in_English_and_the_app_s_stay_translated()
    {
        var f = new PassageCheckFixture();
        using var findings = new RouteFindingsService(f.Check, f.Routes, f.Catalog, viewport: null, mariner: null, timeFormat: null, warnings: null);
        var clearance = new ClearanceViewModel(f.Check, mariner: null, timeFormat: null, theme: null);
        PassageCheckFixture.Serially(() => f.Routes.IsCheckModeActive = true);
        await f.Check.WhenIdle();
        PassageCheckFixture.Serially(() => f.Check.SetCursor(3 * 1852));

        PassageCheckFixture.Serially(() =>
        {
            Assert.NotEmpty(findings.Findings);
            Assert.All(findings.Findings, x => Assert.Matches(Translated(), x.Title));
            Assert.Matches(Translated(), clearance.StateText);
            Assert.NotEmpty(clearance.SourceGroups);

            var shown = ClearanceTools.State(clearance);
            AssertEnglish(shown);
            Assert.NotNull(shown.Depth);
            Assert.NotEmpty(shown.Sources);
            AssertEnglish(PassageCheckToolBase.State(f.Routes, f.Check, findings));
            Assert.All(findings.EnglishFindings, x => Assert.DoesNotMatch(Translated(), x.Title + x.Meta));
            Assert.Equal(findings.Findings.Select(x => x.Id), findings.EnglishFindings.Select(x => x.Id));

            Assert.All(findings.Findings, x => Assert.Matches(Translated(), x.Title));
            Assert.Matches(Translated(), clearance.StateText);
            Assert.Matches(Translated(), clearance.SourceGroups[0].Title);
        });
    }

    [Fact]
    public void A_catalogue_that_can_t_be_used_says_why_in_both_languages_with_its_code()
    {
        var missing = CatalogueSpecDetection.Detect(Path.Combine(_data, "missing.xml"));

        Assert.Matches(Translated(), missing.Reason!);
        Assert.DoesNotMatch(Translated(), missing.Refusal!.English);
        Assert.Contains(FileErrors.NotFound.Id, missing.Refusal.English, StringComparison.Ordinal);
        Assert.Contains(FileErrors.NotFound.Id, missing.Reason!, StringComparison.Ordinal);
    }

    [Fact]
    public void Text_is_read_in_English_only_inside_the_call()
    {
        var ui = Strings.Culture;

        var (text, library, nested) = Strings.InEnglish(() => (Strings.RouteCheck_CrossesLand, LibraryText.Find("Library_Tag_Queued"), Strings.InUiLanguage(() => Strings.RouteCheck_CrossesLand)));

        Assert.DoesNotMatch(Translated(), text);
        Assert.DoesNotMatch(Translated(), library!);
        Assert.Matches(Translated(), nested);
        Assert.Throws<InvalidOperationException>(() => Strings.InEnglish<string>(() => throw new InvalidOperationException()));
        Assert.Same(ui, Strings.Culture);
        Assert.Same(ui, CultureInfo.CurrentUICulture);
        Assert.Matches(Translated(), Strings.RouteCheck_CrossesLand);
    }

    [Fact]
    public async Task Another_thread_reads_the_app_s_language_meanwhile()
    {
        var other = await Strings.InEnglish(() => Task.Run(() => Strings.RouteCheck_CrossesLand));

        Assert.Matches(Translated(), other);
    }

    [Fact]
    public void Kept_text_is_made_once_in_each_language()
    {
        var kept = KeptText.Of(() => Strings.RouteCheck_CrossesLand);

        Assert.Equal(Strings.RouteCheck_CrossesLand, kept.Shown);
        Assert.Equal(Strings.InEnglish(() => Strings.RouteCheck_CrossesLand), kept.English);
    }
}
