using System.Net;
using System.Text.Json;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Mcp.Sonar;
using EncDotNet.S100.Mcp.Tools.Sonar;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;
using ModelContextProtocol.Protocol;

namespace EncDotNet.S100.Mcp.Tests;

/// <summary>The live sonar tools (#2140) over MCP: arguments in, JSON out.</summary>
public class SonarMcpToolsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);

    private static async Task<CallToolResult> CallAsync(string tool, Dictionary<string, object?> arguments)
    {
        await using var server = new S100McpServer(McpTestHelpers.NewCatalog(), new S100McpServerOptions
        {
            BindAddress = IPAddress.Loopback,
            Port = 0,
            AdditionalTools = SonarMcpTools.Create(new Sonar()),
        });
        await server.StartAsync(TestContext.Current.CancellationToken);
        await using var client = await McpTestClient.ConnectAsync(server, TestContext.Current.CancellationToken);
        return await client.CallToolAsync(tool, arguments, cancellationToken: TestContext.Current.CancellationToken);
    }

    private static string Text(CallToolResult result) =>
        result.Content.OfType<TextContentBlock>().Select(t => t.Text).FirstOrDefault() ?? "";

    [Fact]
    public async Task Status_and_findings_take_no_arguments()
    {
        var status = await CallAsync("get_sonar_status", []);
        var findings = await CallAsync("list_sonar_findings", []);

        Assert.False(status.IsError, Text(status));
        using (var json = JsonDocument.Parse(Text(status)))
        {
            Assert.Equal("waiting_for_pings", json.RootElement.GetProperty("status").GetString());
            Assert.Equal("live", json.RootElement.GetProperty("source").GetString());
            Assert.Equal("waiting", json.RootElement.GetProperty("inputs")[0].GetProperty("state").GetString());
            Assert.Equal(49, json.RootElement.GetProperty("bounds").GetProperty("southLatitude").GetDouble());
        }

        Assert.False(findings.IsError, Text(findings));
        using (var json = JsonDocument.Parse(Text(findings)))
        {
            Assert.False(json.RootElement.GetProperty("checked").GetBoolean());
            Assert.Equal(0, json.RootElement.GetProperty("findings").GetArrayLength());
            Assert.Equal(6.5, json.RootElement.GetProperty("draughtMeters").GetDouble());
        }
    }

    [Fact]
    public async Task Sampling_reads_the_position_and_reports_what_is_wrong()
    {
        var seen = await CallAsync("sample_sonar_depth", new() { ["latitude"] = 50.0, ["longitude"] = -1.0 });
        var unseen = await CallAsync("sample_sonar_depth", new() { ["latitude"] = 10.0, ["longitude"] = -1.0 });
        var incomplete = await CallAsync("sample_sonar_depth", new() { ["latitude"] = 50.0 });

        Assert.False(seen.IsError, Text(seen));
        using (var json = JsonDocument.Parse(Text(seen)))
        {
            Assert.Equal(8, json.RootElement.GetProperty("observedDepthMeters").GetDouble());
            Assert.Equal("no_charted_depth", json.RootElement.GetProperty("comparison").GetString());
        }

        Assert.True(unseen.IsError);
        Assert.Contains("no_sonar_depth", Text(unseen), StringComparison.Ordinal);
        Assert.True(incomplete.IsError);
        Assert.Contains("invalid_argument", Text(incomplete), StringComparison.Ordinal);
    }

    /// <summary>A network sonar that saw 8 m north of 49° and then went quiet.</summary>
    private sealed class Sonar : ILiveSonar
    {
        public LiveSonarSnapshot Read() => new()
        {
            Time = Now,
            Status = LiveSonarStatus.WaitingForPings,
            SourceKind = LiveSonarSourceKind.Live,
            Inputs = [new("bow", "Bow sonar", LiveSonarSourceKind.Live, LiveSonarInputState.Waiting)],
            Extent = new BoundingBox(49, -2, 51, 0),
            Draught = Depth.FromMetres(6.5),
        };

        public LiveDepthReading? ReadAt(GeoPosition position) => position.Latitude < 49
            ? null
            : new LiveDepthReading(
                position,
                new DynamicCoverageCellSample(8, 0.2f, 0.9f, Now.AddSeconds(-20), 3, DynamicCoverageVerticalReferenceKind.InstantaneousWaterline, null, 8),
                TimeSpan.FromSeconds(20))
            { TrustedDepth = Depth.FromMetres(8) };
    }
}
