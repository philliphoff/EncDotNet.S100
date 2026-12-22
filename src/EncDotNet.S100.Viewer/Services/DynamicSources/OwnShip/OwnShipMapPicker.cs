using EncDotNet.S100.Viewer.Tools;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

/// <summary>
/// Starts and ends "Pick on map" for own ship (own-ship UX design P4) on the
/// map's tools: one click on the chart puts own ship there, Esc or a second
/// press of the button cancels.
/// </summary>
internal interface IOwnShipMapPicker
{
    /// <summary>Whether the chart is waiting for the click.</summary>
    bool IsActive { get; }

    /// <summary>Raised when <see cref="IsActive"/> changes.</summary>
    event EventHandler? Changed;

    /// <summary>Starts waiting for a click on the chart.</summary>
    void Start();

    /// <summary>Stops waiting, leaving own ship where it is.</summary>
    void Cancel();
}

/// <summary>
/// <see cref="IOwnShipMapPicker"/> over the map's
/// <see cref="MapToolController"/>, with <see cref="OwnShipPlaceTool"/>.
/// </summary>
internal sealed class OwnShipMapPicker : IOwnShipMapPicker
{
    private readonly MapToolController _tools;

    /// <summary>Creates the picker and registers its tool.</summary>
    /// <param name="tools">The map's tools.</param>
    /// <param name="helm">Puts own ship at the clicked position.</param>
    public OwnShipMapPicker(MapToolController tools, IOwnShipHelm helm)
    {
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(helm);
        _tools = tools;
        _tools.Register(new OwnShipPlaceTool(position =>
        {
            helm.SetState(position.Latitude, position.Longitude);
            Cancel();
        }));
        var wasActive = IsActive;
        _tools.ActiveToolChanged += _ =>
        {
            if (wasActive == IsActive)
                return;
            wasActive = IsActive;
            Changed?.Invoke(this, EventArgs.Empty);
        };
    }

    /// <inheritdoc />
    public bool IsActive => _tools.IsActive(OwnShipPlaceTool.ToolId);

    /// <inheritdoc />
    public event EventHandler? Changed;

    /// <inheritdoc />
    public void Start() => _tools.Activate(OwnShipPlaceTool.ToolId);

    /// <inheritdoc />
    public void Cancel()
    {
        if (IsActive)
            _tools.Activate(null);
    }
}
