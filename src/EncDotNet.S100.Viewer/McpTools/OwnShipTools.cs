using System.ComponentModel;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

namespace EncDotNet.S100.Viewer.McpTools;

/// <summary>
/// <c>get_own_ship</c>: reads own ship's state as the Own ship panel shows
/// it (own-ship UX design P10). Read-only.
/// </summary>
internal sealed class GetOwnShipTool
{
    /// <summary>Public tool name as exposed over MCP.</summary>
    public const string Name = "get_own_ship";

    private readonly OwnShipMcpServices _services;

    /// <summary>Creates the tool.</summary>
    public GetOwnShipTool(OwnShipMcpServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
    }

    /// <summary>Executes the tool.</summary>
    public async Task<ToolResult<OwnShipStateDto>> InvokeAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        OwnShipStateDto? state = null;
        await _services.Dispatch(() => state = _services.Snapshot()).ConfigureAwait(false);
        return ToolResult<OwnShipStateDto>.Ok(state!);
    }
}

/// <summary>Request for <see cref="ShowOwnShipTool"/>.</summary>
/// <param name="Visible">Turns own ship on or off.</param>
/// <param name="AtCentre">Places own ship at the centre of the active map's view, held.</param>
/// <param name="CentreMap">Centres the active map on own ship.</param>
internal sealed record ShowOwnShipRequest(
    [property: Description("true turns own ship on, false turns it off.")] bool Visible,
    [property: Description("true places own ship at the centre of the active map's view, held.")] bool? AtCentre = null,
    [property: Description("true centres the active map on own ship.")] bool? CentreMap = null);

/// <summary>
/// <c>show_own_ship</c>: turns own ship on or off, as the right rail's Own
/// ship button does, optionally placing it at the centre of the view (held,
/// as when it is turned on off-screen, own-ship UX design P1) or centring
/// the map on it (the context menu's Centre).
/// </summary>
internal sealed class ShowOwnShipTool
{
    /// <summary>Public tool name as exposed over MCP.</summary>
    public const string Name = "show_own_ship";

    private readonly OwnShipMcpServices _services;

    /// <summary>Creates the tool.</summary>
    public ShowOwnShipTool(OwnShipMcpServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
    }

    /// <summary>Executes the tool.</summary>
    public async Task<ToolResult<OwnShipStateDto>> InvokeAsync(
        ShowOwnShipRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (!request.Visible && request.AtCentre == true)
            return ToolResult<OwnShipStateDto>.Err(new InvalidArgument("atCentre", "atCentre applies only with visible: true"));
        if (!request.Visible && request.CentreMap == true)
            return ToolResult<OwnShipStateDto>.Err(new InvalidArgument("centreMap", "centreMap applies only with visible: true"));

        ToolError? error = null;
        OwnShipStateDto? state = null;
        await _services.Dispatch(() =>
        {
            if (request.AtCentre == true)
            {
                if (_services.SourceController is { IsPositionInput: true })
                {
                    error = new OwnShipPositionInputActive();
                    return;
                }
                if (_services.VesselLink.Status is { Mode: HelmVesselMode.Shadow } shadowed)
                {
                    error = new OwnShipShadowing(shadowed.Mmsi);
                    return;
                }
                if (_services.View() is not { } view)
                {
                    error = new MapNotReady("there is no map view to centre own ship in");
                    return;
                }
                // Placed before it's turned on, so turning on finds it in view
                // and doesn't place it again (OwnShipPlacement).
                var (lat, lon) = OwnShipPlacement.Centre(view);
                _services.Helm.SetState(lat, lon);
                _services.Helm.Hold();
            }
            if (_services.IsShown() != request.Visible)
                _services.Show(request.Visible);
            if (request.CentreMap == true)
                _services.Centre();
            state = _services.Snapshot();
        }).ConfigureAwait(false);

        return error is not null
            ? ToolResult<OwnShipStateDto>.Err(error)
            : ToolResult<OwnShipStateDto>.Ok(state!);
    }
}

/// <summary>Request for <see cref="HelmVesselTool"/>.</summary>
/// <param name="Mmsi">The AIS vessel.</param>
/// <param name="Mode">start_from or shadow.</param>
internal sealed record HelmVesselRequest(
    [property: Description("The AIS vessel's MMSI.")] long Mmsi,
    [property: Description("'start_from' or 'shadow'.")] string Mode);

/// <summary>
/// <c>helm_vessel</c>: starts own ship from an AIS vessel or shadows it, as
/// the Vessels panel's Start from / Shadow do (own-ship UX design P7). Turns
/// own ship on.
/// </summary>
internal sealed class HelmVesselTool
{
    /// <summary>Public tool name as exposed over MCP.</summary>
    public const string Name = "helm_vessel";

    /// <summary>The largest MMSI (nine digits, ITU-R M.585).</summary>
    internal const long MaxMmsi = 999_999_999;

    private readonly OwnShipMcpServices _services;

    /// <summary>Creates the tool.</summary>
    public HelmVesselTool(OwnShipMcpServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
    }

    /// <summary>Executes the tool.</summary>
    public async Task<ToolResult<HelmVesselResultDto>> InvokeAsync(
        HelmVesselRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (request.Mmsi is <= 0 or > MaxMmsi)
            return ToolResult<HelmVesselResultDto>.Err(new InvalidArgument("mmsi", $"value {request.Mmsi} is not an MMSI (1–{MaxMmsi})"));
        if (OwnShipMcpNames.ParseMode(request.Mode ?? string.Empty) is not { } mode)
            return ToolResult<HelmVesselResultDto>.Err(new InvalidArgument("mode", $"'{request.Mode}' is not one of start_from, shadow"));

        HelmVesselResultDto? result = null;
        await _services.Dispatch(() =>
        {
            var outcome = _services.VesselLink.Engage((uint)request.Mmsi, mode);
            result = new HelmVesselResultDto(outcome == PirateFollowOutcome.ArmedWaiting, _services.Snapshot());
        }).ConfigureAwait(false);
        return ToolResult<HelmVesselResultDto>.Ok(result!);
    }
}

/// <summary>
/// <c>release_vessel</c>: lets go of the AIS vessel own ship started from or
/// shadows, as the panel's Release does. Own ship stays simulated where it
/// is. A no-op when no vessel is linked.
/// </summary>
internal sealed class ReleaseVesselTool
{
    /// <summary>Public tool name as exposed over MCP.</summary>
    public const string Name = "release_vessel";

    private readonly OwnShipMcpServices _services;

    /// <summary>Creates the tool.</summary>
    public ReleaseVesselTool(OwnShipMcpServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
    }

    /// <summary>Executes the tool.</summary>
    public async Task<ToolResult<OwnShipStateDto>> InvokeAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        OwnShipStateDto? state = null;
        await _services.Dispatch(() =>
        {
            _services.VesselLink.Release();
            state = _services.Snapshot();
        }).ConfigureAwait(false);
        return ToolResult<OwnShipStateDto>.Ok(state!);
    }
}
