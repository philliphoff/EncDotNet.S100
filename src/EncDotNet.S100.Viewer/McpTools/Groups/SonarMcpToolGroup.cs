using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources.Sonar;
using EncDotNet.S100.Mcp;
using EncDotNet.S100.Mcp.Sonar;
using EncDotNet.S100.Mcp.Tools.Sonar;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Services.Sonar;
using ModelContextProtocol.Server;

namespace EncDotNet.S100.Viewer.McpTools.Groups;

/// <summary>The live sonar tools (#2140): what the Sonar panel and Object information's sonar rows show.</summary>
internal sealed class SonarMcpToolGroup : IViewerMcpToolGroup
{
    private readonly ILiveSonar _sonar;

    /// <summary>Creates the group.</summary>
    /// <param name="sonar">SoundCharts' live sonar.</param>
    public SonarMcpToolGroup(ILiveSonar sonar)
    {
        ArgumentNullException.ThrowIfNull(sonar);
        _sonar = sonar;
    }

    /// <inheritdoc />
    public string Toolset => McpToolsets.Map;

    /// <inheritdoc />
    public IEnumerable<McpServerTool> CreateTools() => McpToolsets.AssignDefault(Toolset, SonarMcpTools.Create(_sonar));
}

/// <summary>SoundCharts' forward-looking sonar as the sonar tools read it: the same service the panel, the card and the alerts use.</summary>
internal sealed class ViewerLiveSonar : ILiveSonar
{
    private readonly SonarService _sonar;
    private readonly TimeProvider _time;
    private readonly Func<DateTimeOffset?> _tideCatalogueDate;

    /// <summary>Creates the adapter.</summary>
    /// <param name="sonar">The sonar.</param>
    /// <param name="time">The clock.</param>
    /// <param name="tideCatalogueDate">Reads the date of the tide station data in use. Called on any thread.</param>
    public ViewerLiveSonar(SonarService sonar, TimeProvider time, Func<DateTimeOffset?> tideCatalogueDate)
    {
        ArgumentNullException.ThrowIfNull(sonar);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(tideCatalogueDate);
        _sonar = sonar;
        _time = time;
        _tideCatalogueDate = tideCatalogueDate;
    }

    /// <inheritdoc />
    public LiveSonarSnapshot Read()
    {
        var now = _sonar.Current;
        return new LiveSonarSnapshot
        {
            Time = _time.GetUtcNow(),
            Status = now.Status switch
            {
                SonarStatus.Off => LiveSonarStatus.Off,
                SonarStatus.NoInput => LiveSonarStatus.NoInput,
                SonarStatus.NotPlaced => LiveSonarStatus.NotPlaced,
                SonarStatus.Finished => LiveSonarStatus.Finished,
                SonarStatus.OwnShipOff => LiveSonarStatus.OwnShipOff,
                SonarStatus.NoPosition => LiveSonarStatus.NoPosition,
                SonarStatus.WaitingForPings => LiveSonarStatus.WaitingForPings,
                SonarStatus.InputFailed => LiveSonarStatus.InputFailed,
                SonarStatus.NoCharts => LiveSonarStatus.NoCharts,
                SonarStatus.Running => LiveSonarStatus.Running,
                _ => LiveSonarStatus.Failed,
            },
            SourceKind = Kind(now.SourceKind),
            Inputs =
            [
                .. now.Inputs.Select(static i => new LiveSonarInput(
                    i.Input.Id, i.Input.DisplayName, Kind(i.Input.SourceKind), State(i.State), i.Error, i.LastPing)),
            ],
            RecordingTimeOffset = now.TimeOffset,
            Coverage = now.IsOn ? _sonar.Coverage.Metadata : null,
            Extent = now.IsOn ? _sonar.Coverage.GeographicExtent : null,
            LastPing = now.LastPing,
            WaterLevel = now.WaterLevel,
            Draught = Depth.FromMetres(now.Configuration.Draught),
            RequiredUkc = Depth.FromMetres(now.Configuration.RequiredUkc),
            Report = now.Report,
            TideCatalogueDate = _tideCatalogueDate(),
        };
    }

    /// <inheritdoc />
    public LiveDepthReading? ReadAt(GeoPosition position) => _sonar.ReadAt(position);

    private static LiveSonarSourceKind Kind(SonarSourceKind kind) => kind switch
    {
        SonarSourceKind.Simulated => LiveSonarSourceKind.Simulated,
        SonarSourceKind.Replayed => LiveSonarSourceKind.Replayed,
        _ => LiveSonarSourceKind.Live,
    };

    private static LiveSonarInputState State(SonarInputState state) => state switch
    {
        SonarInputState.Off => LiveSonarInputState.Off,
        SonarInputState.Ready => LiveSonarInputState.Ready,
        SonarInputState.Connecting => LiveSonarInputState.Connecting,
        SonarInputState.Waiting => LiveSonarInputState.Waiting,
        SonarInputState.NotPlaced => LiveSonarInputState.NotPlaced,
        SonarInputState.Receiving => LiveSonarInputState.Receiving,
        SonarInputState.Finished => LiveSonarInputState.Finished,
        _ => LiveSonarInputState.Failed,
    };
}
