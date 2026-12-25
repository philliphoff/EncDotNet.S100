using System.ComponentModel;
using System.Globalization;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Cli.Infrastructure.Logging;
using EncDotNet.S100.Mcp.Tools.Fleet;
using Spectre.Console;
using Spectre.Console.Cli;

namespace EncDotNet.S100.Cli.Commands;

/// <summary>
/// <c>s100 fleet status</c> listens to AIS for a while and reports every
/// vessel of a fleet, heard or not (#2153).
/// </summary>
/// <remarks>
/// The JSON is what the MCP tool <c>get_fleet_status</c> returns
/// (<see cref="FleetStatusResult"/>).
/// </remarks>
internal sealed class FleetStatusCommand : AsyncCommand<FleetStatusCommand.Settings>
{
    /// <summary>The longest wait <c>--wait</c> takes, in seconds.</summary>
    internal const double LongestWaitSeconds = 3600;

    internal sealed class Settings : CliSettings, IDebugSettings
    {
        [CommandOption("--fleet <FILE>")]
        [Description("The fleet: a JSON fleet file or a CSV vessel table, as SoundCharts exports them.")]
        public string Fleet { get; init; } = "";

        [CommandOption("--source <SOURCE>")]
        [Description("The AIS source to listen to (repeatable): ais.openwaters, ais.aisstream, or ais.aisstream:NmeaInput=udp:10110 for a receiver (tcp://HOST:PORT and an NMEA recording's path work too). Online feeds are asked only for the fleet's MMSIs, wherever they are. Keys come from environment variables, never this option.")]
        public string[] Sources { get; init; } = [];

        [CommandOption("--wait <SECONDS>")]
        [Description("How long to listen, in seconds; it ends sooner once every vessel is live. Default 30. A vessel at anchor reports only every 3 minutes.")]
        [DefaultValue(30.0)]
        public double WaitSeconds { get; init; } = 30.0;

        [CommandOption("--format <FORMAT>")]
        [Description("Output format: 'table' (default) or 'json'.")]
        [DefaultValue("table")]
        public string Format { get; init; } = "table";

        [CommandOption("--debug")]
        [Description("Show full stack traces on error, and log at debug, as --verbose does.")]
        public bool Debug { get; init; }

        public override ValidationResult Validate()
        {
            if (string.IsNullOrWhiteSpace(Fleet))
                return ValidationResult.Error("--fleet is required.");
            if (Sources.Length == 0)
                return ValidationResult.Error($"--source is required: {FleetAis.Hint}.");
            if (!(WaitSeconds >= 0 && WaitSeconds <= LongestWaitSeconds))
                return ValidationResult.Error($"--wait must be from 0 to {LongestWaitSeconds} seconds.");
            if (Format.ToLowerInvariant() is not ("table" or "json"))
                return ValidationResult.Error("--format must be 'table' or 'json'.");
            return ValidationResult.Success();
        }
    }

    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        try
        {
            var fleets = FleetFiles.Read(settings.Fleet);
            if (FleetAis.TryCreate(settings.Sources, out var problem, CliLog.Loggers) is not { } ais)
            {
                Console.Error.WriteLine(problem);
                return 2;
            }

            await using var fleet = new HeadlessFleet(ais);
            fleet.Add(fleets);
            var now = await fleet.ListenAsync(TimeSpan.FromSeconds(settings.WaitSeconds), cancellationToken).ConfigureAwait(false);
            foreach (var warning in fleet.AisWarnings(now))
                CliLog.Warn(LogCategories.Fleet, warning);

            var status = new FleetStatusResult(now.Time, now.Sources, [.. now.Fleets.Select(f => FleetDtos.Status(f, now))]);
            if (string.Equals(settings.Format, "json", StringComparison.OrdinalIgnoreCase))
                Console.Out.WriteLine(McpResultJson.Serialize(status));
            else
                WriteTable(status);
            return 0;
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
    }

    private static void WriteTable(FleetStatusResult status)
    {
        // Through Console.Out as it is now, so redirected output (and tests) see it.
        var console = CliConsoleWidth.Create(Console.Out);
        foreach (var fleet in status.Fleets)
        {
            console.MarkupLineInterpolated($"[bold]{fleet.Name}[/] at {Time(status.Time)}: {fleet.Live} live, {fleet.Stale} stale, {fleet.Silent} silent, {fleet.Unheard} unheard");
            // Two lines a cell, so a vessel's row fits 80 columns unbroken.
            var table = new Table().Border(TableBorder.Rounded);
            foreach (var column in new[] { "Vessel", "Identity", "Status", "Last known" })
                table.AddColumn(new TableColumn(column).NoWrap());
            foreach (var v in fleet.Vessels)
            {
                table.AddRow(
                    Markup.Escape(v.Name),
                    $"IMO {v.Imo?.ToString(CultureInfo.InvariantCulture) ?? "-"}\nMMSI {v.Mmsi?.ToString(CultureInfo.InvariantCulture) ?? "-"}",
                    v.LastSeenAt is null || v.SilentForMinutes is not { } minutes ? v.Presence : $"{v.Presence}\n{Age(minutes)} ago",
                    v.Position is { } p
                        ? string.Create(CultureInfo.InvariantCulture, $"{p.Latitude:0.0000}, {p.Longitude:0.0000}\n") + Motion(v)
                        : "-");
            }

            console.Write(table);
            foreach (var v in fleet.Vessels)
            {
                foreach (var note in Notes(v))
                    console.MarkupLineInterpolated($"{v.Name}: {note}");
            }
        }
    }

    private static string Motion(FleetMemberDto v)
    {
        var speed = v.SpeedKnots is { } knots ? string.Create(CultureInfo.InvariantCulture, $"{knots:0.0} kn") : null;
        var course = v.CourseDegrees is { } degrees ? string.Create(CultureInfo.InvariantCulture, $"{degrees:000}°") : null;
        return string.Join(", ", new[] { speed, course }.OfType<string>());
    }

    private static string Age(double minutes) => minutes switch
    {
        < 1 => "under 1 min",
        < 120 => string.Create(CultureInfo.InvariantCulture, $"{minutes:0} min"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{minutes / 60:0} h"),
    };

    private static IEnumerable<string> Notes(FleetMemberDto v)
    {
        if (v.Flags.Contains("mmsi_changed") && v.BindingChange is { } change)
            yield return $"MMSI changed from {change.PreviousMmsi?.ToString(CultureInfo.InvariantCulture) ?? "none"}";
        if (v.Flags.Contains("no_mmsi"))
            yield return "no MMSI known";
        if (v.Flags.Contains("draught_mismatch"))
            yield return string.Create(CultureInfo.InvariantCulture, $"reports a draught of {v.ReportedDraughtMetres:0.0} m, profile {v.ProfileDraftMetres:0.0} m");
    }

    private static string Time(DateTimeOffset time) => time.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
