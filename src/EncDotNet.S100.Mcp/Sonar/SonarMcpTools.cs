using System.ComponentModel;
using EncDotNet.S100.Mcp.Tools;
using EncDotNet.S100.Mcp.Tools.Sonar;
using ModelContextProtocol.Server;

namespace EncDotNet.S100.Mcp.Sonar;

/// <summary>
/// The live sonar tools a host registers (#2140): <c>get_sonar_status</c>,
/// <c>sample_sonar_depth</c> and <c>list_sonar_findings</c>, over an
/// <see cref="ILiveSonar"/>. They're read-only.
/// </summary>
public static class SonarMcpTools
{
    /// <summary>Creates the sonar tools.</summary>
    /// <param name="sonar">The host's live sonar.</param>
    /// <returns>The tools, in the <c>map</c> toolset.</returns>
    public static IReadOnlyList<McpServerTool> Create(ILiveSonar sonar)
    {
        ArgumentNullException.ThrowIfNull(sonar);
        return McpToolsets.Assign(
            McpToolsets.Map,
            [Create(new GetSonarStatusTool(sonar)), Create(new SampleSonarDepthTool(sonar)), Create(new ListSonarFindingsTool(sonar))]);
    }

    /// <summary>Creates <c>get_sonar_status</c>.</summary>
    /// <param name="inner">The tool.</param>
    public static McpServerTool Create(GetSonarStatusTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = () => McpToolDispatch.Translate(inner.Invoke());
        return Tool(del, GetSonarStatusTool.Name,
            "Reads the live forward-looking sonar: status ('running', or why not), source ('live', 'simulator' for made-up "
            + "pings, or 'recording'), each of the inputs, lastPingAt, the swath's bounds and cell size, and what its depths are measured "
            + "from (verticalReference, verticalDatum, waterLevel). Call it before sample_sonar_depth. Read-only.");
    }

    /// <summary>Creates <c>sample_sonar_depth</c>.</summary>
    /// <param name="inner">The tool.</param>
    public static McpServerTool Create(SampleSonarDepthTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("Latitude, decimal degrees WGS-84.")] double? latitude = null,
            [Description("Longitude, decimal degrees WGS-84.")] double? longitude = null) =>
            McpToolDispatch.Translate(
                PositionArguments.Resolve(latitude, longitude, null, null, ("latitude", "longitude", "lat", "lon"), out var position) is { } bad
                    ? Datasets.Pipelines.Query.ToolResult<SampleSonarDepthResult>.Err(bad)
                    : inner.Invoke(position));
        return Tool(del, SampleSonarDepthTool.Name,
            "Reads the live sonar's observed depth at a place beside the chart's, as the sonar rows of SoundCharts' Object "
            + "information do: the observed depth with what it's measured from, its uncertainty, confidence, whether recent pings "
            + "confirm it and its age; the charted depth and water level as sample gives them; the charted depth plus the water "
            + "level; and differenceMeters (negative where the sonar reads shallower), or in comparison why there's none. The charted "
            + "depth stays the official one. Fails with sonar_off, or no_sonar_depth where the sonar has seen nothing. Read-only.");
    }

    /// <summary>Creates <c>list_sonar_findings</c>.</summary>
    /// <param name="inner">The tool.</param>
    public static McpServerTool Create(ListSonarFindingsTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = () => McpToolDispatch.Translate(inner.Invoke());
        return Tool(del, ListSonarFindingsTool.Name,
            "Lists what the live sonar finds in the water ahead of own ship, as the Sonar panel's Water ahead does: places with "
            + "less than the required under-keel clearance (ukc_breach) and places shallower than the chart (chart_discrepancy), "
            + "each with position, bearing, range, time to reach, observed and charted depth, clearance and difference. No findings "
            + "isn't an all-clear: checked is false when nothing ahead is confirmed, and corridor says how much is. Read-only.");
    }

    private static McpServerTool Tool(Delegate del, string name, string description) =>
        McpServerTool.Create(del, new McpServerToolCreateOptions
        {
            Name = name,
            Description = description,
            SerializerOptions = McpJson.Options,
        });
}
