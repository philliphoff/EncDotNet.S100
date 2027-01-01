using System.ComponentModel;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Liveness;
using ModelContextProtocol.Server;

namespace EncDotNet.S100.Viewer.McpTools;

/// <summary>Result of <c>get_live_status</c>.</summary>
[Description("Whether the situation shown is happening now, with the clock and every AIS, position and sonar source in use.")]
internal sealed record LiveStatusDto(
    [property: Description("True when the clock tells the real time and every source in use is live. While false, each map shows 'Not happening now'.")] bool Live,
    [property: Description("What isn't live, as the map's label says it; empty when live.")] IReadOnlyList<string> Reasons,
    [property: Description("The clock that vessels, alerts, own ship, routes, forecasts and warnings follow.")] LiveClockDto Clock,
    [property: Description("The sources in use, live or not.")] IReadOnlyList<LiveSourceDto> Sources);

/// <summary>The operational clock.</summary>
[Description("The operational clock compared with the real time.")]
internal sealed record LiveClockDto(
    [property: Description("The clock's now, UTC ISO-8601.")] DateTimeOffset Now,
    [property: Description("True when it tells the real time.")] bool RealTime,
    [property: Description("True when it is stopped.")] bool Paused,
    [property: Description("How fast it runs when it isn't stopped; 1 is real pace.")] double Rate,
    [property: Description("How far it is ahead of the real time, in seconds; negative when behind.")] double OffsetSeconds);

/// <summary>A source in use.</summary>
[Description("An AIS, position or sonar source in use.")]
internal sealed record LiveSourceDto(
    [property: Description("What it supplies: 'ais', 'own_ship' or 'sonar'.")] string Role,
    [property: Description("The input's name, or null for the own-ship simulator.")] string? Name,
    [property: Description("'live', 'simulated' or 'replayed'.")] string Kind);

/// <summary>Reads whether the situation shown is happening now (MCP <c>get_live_status</c>, #2236).</summary>
internal sealed class GetLiveStatusTool(LiveStatusService service)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "get_live_status";

    private readonly LiveStatusService _service = service ?? throw new ArgumentNullException(nameof(service));

    /// <summary>Reads the state.</summary>
    public ToolResult<LiveStatusDto> Invoke()
    {
        var status = _service.Current;
        return ToolResult<LiveStatusDto>.Ok(new LiveStatusDto(
            status.IsLive,
            Strings.InEnglish(() => LiveStatusText.Short(status)),
            new LiveClockDto(status.Clock.Now, status.Clock.IsRealTime, status.Clock.IsPaused, status.Clock.Rate, status.Clock.Offset.TotalSeconds),
            [.. status.Sources.Select(static s => new LiveSourceDto(RoleName(s.Role), s.Name, OwnShipMcpNames.SourceKind(s.Kind)))]));
    }

    /// <summary>Creates the MCP server tool.</summary>
    public McpServerTool ToServerTool()
    {
        var del = (CancellationToken ct = default) => McpAdapterShared.DispatchAsync(() => Task.FromResult(Invoke()));
        return McpServerTool.Create(del, new McpServerToolCreateOptions
        {
            Name = Name,
            Description = "Says whether the situation the viewer shows is happening now: false in 'live' when the clock was moved, "
                + "paused or set to another speed, or when an AIS, position or sonar source in use is simulated or plays back a "
                + "recording. Lists the reasons as each map's 'Not happening now' label gives them, the clock, and every source in "
                + "use with its kind. Check it before you treat vessels, alerts or depths as real. The Timeline's view time doesn't "
                + "count (get_timeline_state has it). Read-only; viewer-injected tool.",
            SerializerOptions = McpAdapterShared.Options,
        });
    }

    private static string RoleName(LiveSourceRole role) => role switch
    {
        LiveSourceRole.Ais => "ais",
        LiveSourceRole.OwnShip => "own_ship",
        _ => "sonar",
    };
}
