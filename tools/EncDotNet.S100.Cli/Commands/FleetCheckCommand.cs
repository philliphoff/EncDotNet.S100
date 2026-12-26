using System.ComponentModel;
using System.Globalization;
using System.Text;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Cli.Infrastructure.Logging;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Mcp.Tools.Fleet;
using EncDotNet.S100.Navigation;
using Spectre.Console;
using Spectre.Console.Cli;

namespace EncDotNet.S100.Cli.Commands;

/// <summary>
/// <c>s100 fleet check</c> checks what lies ahead of a fleet's vessels on
/// their routes (#2153): areas, S-124 warnings, under-keel clearance and
/// weather, with a <see cref="VoyageRiskEvaluator"/>.
/// </summary>
/// <remarks>
/// The JSON is what the MCP tool <c>check_fleet_risks</c> returns
/// (<see cref="CheckFleetRisksResult"/>). Not for navigation.
/// </remarks>
internal sealed class FleetCheckCommand : AsyncCommand<FleetCheckCommand.Settings>
{
    internal sealed class Settings : ProtectedDataSettings, IDebugSettings
    {
        [CommandOption("--fleet <FILE>")]
        [Description("The fleet: a JSON fleet file or a CSV vessel table, as SoundCharts exports them. Its drafts, clearances and weather limits are used where a route has none.")]
        public string Fleet { get; init; } = "";

        [CommandOption("--routes <DIR>")]
        [Description("A folder of RTZ and S-421 route files, searched recursively. Each is for the vessel it names (IMO number, else MMSI). With several for one vessel, the last to have departed is used, else the next to.")]
        public string Routes { get; init; } = "";

        [CommandOption("--charts <PATH>")]
        [Description("The data to check against (repeatable): dataset files, at most one exchange set and at most one folder of datasets. Weather files and warnings count too.")]
        public string[] Charts { get; init; } = [];

        [CommandOption("--only <SPECS>")]
        [Description("Exchange sets and folders only: restrict loading to a comma-separated list of product specifications (e.g. --only S101,S102,S124).")]
        public string? Only { get; init; }

        [CommandOption("--source <SOURCE>")]
        [Description("An AIS source for the vessels' positions (repeatable), as for 's100 fleet status'. Each vessel is then checked from where it is, now. Without one, or for a vessel that isn't heard, its whole route is checked from its departure.")]
        public string[] Sources { get; init; } = [];

        [CommandOption("--wait <SECONDS>")]
        [Description("With --source: how long to listen, in seconds; it ends sooner once every vessel is live. Default 30.")]
        [DefaultValue(30.0)]
        public double WaitSeconds { get; init; } = 30.0;

        [CommandOption("--fail-on <LEVEL>")]
        [Description("When to exit with code 7, by the worst verdict: 'must-review' (default), 'check' (any verdict but clear), or 'never'.")]
        [DefaultValue("must-review")]
        public string FailOn { get; init; } = "must-review";

        [CommandOption("--format <FORMAT>")]
        [Description("Output format: 'markdown' (default) or 'json'.")]
        [DefaultValue("markdown")]
        public string Format { get; init; } = "markdown";

        [CommandOption("--debug")]
        [Description("Show full stack traces on error, and log at debug, as --verbose does.")]
        public bool Debug { get; init; }

        public override ValidationResult Validate()
        {
            if (string.IsNullOrWhiteSpace(Fleet))
                return ValidationResult.Error("--fleet is required.");
            if (string.IsNullOrWhiteSpace(Routes))
                return ValidationResult.Error("--routes is required.");
            if (!Directory.Exists(Routes))
                return ValidationResult.Error($"--routes: no such folder: {Routes}");
            if (Charts.Length == 0)
                return ValidationResult.Error("--charts is required.");
            if (ProtectedDataOptions.Validate(this) is { Successful: false } protectedDataError)
                return protectedDataError;
            if (!(WaitSeconds >= 0 && WaitSeconds <= FleetStatusCommand.LongestWaitSeconds))
                return ValidationResult.Error($"--wait must be from 0 to {FleetStatusCommand.LongestWaitSeconds} seconds.");
            if (RouteCheckCommand.ParseFailLevel(FailOn) is null)
                return ValidationResult.Error("--fail-on must be 'must-review', 'check' or 'never'.");
            if (Format.ToLowerInvariant() is not ("markdown" or "json"))
                return ValidationResult.Error("--format must be 'markdown' or 'json'.");
            return ValidationResult.Success();
        }
    }

    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        var warnings = new List<string>();
        IDisposable? resolution = null;
        try
        {
            var fleets = FleetFiles.Read(settings.Fleet);
            var routes = FleetFiles.MatchRoutes(settings.Routes, fleets, DateTimeOffset.UtcNow, warnings);
            WriteWarnings(warnings, LogCategories.Fleet);
            if (routes.Count == 0)
            {
                Console.Error.WriteLine($"No route in {settings.Routes} is for a vessel of the fleet.");
                return 2;
            }

            // The routes may sit in the folder of charts; they aren't data to check against.
            using var keys = ProtectedDataKeys.Load(settings);
            if (!RouteCheckCommand.TryResolveDatasets(
                    settings.Charts, settings.Only, [.. routes.Values.Select(r => r.Path)], warnings, out var inputs, out resolution, out var inputError, keys))
            {
                WriteWarnings(warnings);
                Console.Error.WriteLine(inputError);
                return 2;
            }

            WriteWarnings(warnings);
            var transforms = new ProjNetCrsTransformFactory();
            var catalog = FileDatasetCatalog.Build(inputs, transforms, LuaEngineFactory.Create());
            warnings.AddRange(catalog.Warnings);
            WriteWarnings(warnings);
            if (catalog.Datasets.Count == 0)
            {
                Console.Error.WriteLine("No datasets could be loaded to check the fleet against.");
                return 2;
            }

            string? problem = null;
            var ais = settings.Sources.Length == 0 ? null : FleetAis.TryCreate(settings.Sources, out problem, CliLog.Loggers);
            if (problem is not null)
            {
                Console.Error.WriteLine(problem);
                return 2;
            }

            var sources = new RouteCheckSourceCache(transforms);
            await using var fleet = new HeadlessFleet(ais, () => sources.Get(catalog.Datasets));
            fleet.Add(fleets);
            foreach (var (vessel, route) in routes)
            {
                if (!fleet.Assign(vessel, route))
                    CliLog.Warn(LogCategories.Fleet, $"Skipped {route.Path}: the route has no leg.");
            }

            var now = await fleet.ListenAsync(TimeSpan.FromSeconds(settings.WaitSeconds), cancellationToken).ConfigureAwait(false);
            CliLog.Warn(LogCategories.Fleet, fleet.AisWarnings(now));

            var vessels = now.Fleets.SelectMany(f => f.Members).Select(m => m.Profile.Key).Distinct().ToList();
            var risks = await fleet.CheckRisksAsync(vessels, cancellationToken).ConfigureAwait(false);
            var result = FleetDtos.Risks(risks, fleet.Read(), includeInfo: false);
            if (string.Equals(settings.Format, "json", StringComparison.OrdinalIgnoreCase))
                Console.Out.WriteLine(McpResultJson.Serialize(result));
            else
                Console.Out.Write(ToMarkdown(result));

            if (risks.Any(r => r.State == FleetRiskState.Failed))
                return 1;
            var level = RouteCheckCommand.ParseFailLevel(settings.FailOn)!.Value;
            return risks.Any(r => r.Delta is { } delta && RouteCheckCommand.Fails(level, delta.CurrentVerdict.Kind))
                ? RouteCheckCommand.FindingsExitCode
                : 0;
        }
        catch (FleetFileException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 2;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AnsiConsole.MarkupLineInterpolated($"[red]Error:[/] {ex.Message}");
            if (settings.Debug)
                AnsiConsole.WriteException(ex);
            return 1;
        }
        finally
        {
            resolution?.Dispose();
        }
    }

    /// <summary>The result as Markdown: a table of the vessels, then each one's findings.</summary>
    /// <param name="result">The result.</param>
    internal static string ToMarkdown(CheckFleetRisksResult result)
    {
        var text = new StringBuilder();
        text.Append("# Fleet check\n\n| Vessel | Route | Checked from | Verdict | Must review | Check |\n|---|---|---|---|---:|---:|\n");
        foreach (var v in result.Vessels)
        {
            text.Append(CultureInfo.InvariantCulture,
                $"| {Escape(v.VesselName)} | {Escape(RouteOf(v))} | {FromOf(v)} | {Escape(v.Verdict?.Title ?? StateOf(v))} | {v.Summary?.MustReview.ToString(CultureInfo.InvariantCulture) ?? "-"} | {v.Summary?.Check.ToString(CultureInfo.InvariantCulture) ?? "-"} |\n");
        }

        foreach (var v in result.Vessels.Where(v => v.State == "checked"))
        {
            text.Append(CultureInfo.InvariantCulture, $"\n## {Escape(v.VesselName)}\n\n");
            foreach (var (group, label) in new[] { ("must_review", "Must review"), ("check", "Check") })
            {
                foreach (var f in v.Findings!.Where(f => f.Group == group))
                    text.Append(CultureInfo.InvariantCulture, $"- **{label}:** {Escape(f.Title)}. {Escape(f.Meta)} (`{f.Code}`)\n");
            }

            if (v.Findings!.Count == 0)
                text.Append("No findings to review.\n");
            foreach (var check in v.Checks!.Where(c => c.State != "ran"))
                text.Append(CultureInfo.InvariantCulture, $"- Not fully checked: {check.Name}, {check.State} ({check.Reason})\n");
        }

        text.Append(CultureInfo.InvariantCulture, $"\n{result.Disclaimer}\n");
        return text.ToString();
    }

    private static string RouteOf(FleetVesselRiskDto v) => v.RouteName ?? (v.RouteId is { } id ? Path.GetFileName(id) : "-");

    private static string FromOf(FleetVesselRiskDto v) => v.CheckedFrom switch
    {
        "position" => $"its position, leg {(v.FirstLegIndex ?? 0) + 1}",
        "route_start" => "the route's start",
        _ => "-",
    };

    private static string StateOf(FleetVesselRiskDto v) => v.State switch
    {
        "no_voyage" => "No route",
        "arrived" => "Arrived",
        "failed" => $"Failed: {v.Error}",
        _ => "Not checked",
    };

    private static string Escape(string text) =>
        text.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("|", "\\|", StringComparison.Ordinal)
            .Replace("*", "\\*", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .ReplaceLineEndings(" ");

    private static void WriteWarnings(List<string> warnings, string category = LogCategories.Datasets)
    {
        CliLog.Warn(category, warnings);
        warnings.Clear();
    }
}
