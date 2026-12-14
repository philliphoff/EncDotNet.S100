using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.Services.Watch;

/// <summary>What the watch-area editor is drawing.</summary>
internal enum WatchDrawMode
{
    /// <summary>Nothing.</summary>
    None,

    /// <summary>A new area: each click adds a corner.</summary>
    NewArea,

    /// <summary>An area's outline: corners move, midpoints add corners.</summary>
    EditArea,

    /// <summary>A new sector inside an area: each click adds a corner.</summary>
    NewSector,
}

/// <summary>
/// One drawing of a watch area or sector (shore watch design note P1, mocks
/// A4 and A5): the outline being drawn, its name, colour and limits, and Done
/// and Cancel. The map tool (<see cref="Tools.WatchAreaDrawTool"/>) changes
/// the outline, the Done / Cancel strip and its popover the rest; Done puts
/// the result in <see cref="WatchAreaState"/>.
/// </summary>
internal sealed class WatchAreaEditor
{
    private readonly WatchAreaState _state;
    private readonly Func<WatchArea, WatchLimits> _suggestLimits;
    private readonly List<GeoPosition> _vertices = [];
    private WatchArea? _original;
    private IReadOnlyList<IReadOnlyList<GeoPosition>> _holes = [];
    private bool _limitsChosen;

    /// <summary>Creates the editor.</summary>
    /// <param name="state">Where Done puts the area.</param>
    /// <param name="suggestLimits">The limits a new area starts at, from the water it covers; Standard when omitted.</param>
    public WatchAreaEditor(WatchAreaState state, Func<WatchArea, WatchLimits>? suggestLimits = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        _state = state;
        _suggestLimits = suggestLimits ?? (_ => WatchLimits.Standard);
    }

    /// <summary>What's being drawn.</summary>
    public WatchDrawMode Mode { get; private set; }

    /// <summary>Whether a drawing is open.</summary>
    public bool IsActive => Mode != WatchDrawMode.None;

    /// <summary>Whether it's an area, which has a name, colour and limits, rather than a sector.</summary>
    public bool IsArea => Mode is WatchDrawMode.NewArea or WatchDrawMode.EditArea;

    /// <summary>Whether clicks on open water add corners.</summary>
    public bool AddsCorners => Mode is WatchDrawMode.NewArea or WatchDrawMode.NewSector;

    /// <summary>The id of the area drawn, or that the sector is drawn in.</summary>
    public string? AreaId { get; private set; }

    /// <summary>The corners, in order; the outline closes from the last to the first.</summary>
    public IReadOnlyList<GeoPosition> Vertices => _vertices;

    /// <summary>The selected corner, which Delete removes, or <see langword="null"/>.</summary>
    public int? SelectedVertex { get; private set; }

    /// <summary>The name.</summary>
    public string Name { get; private set; } = string.Empty;

    /// <summary>The colour; for a sector, its area's.</summary>
    public WatchAreaColour Colour { get; private set; }

    /// <summary>The limits.</summary>
    public WatchLimits Limits { get; private set; } = WatchLimits.Standard;

    /// <summary>
    /// Whether <see cref="Limits"/> came from what the area overlaps, not the
    /// operator, and differ from Standard: the popover says why.
    /// </summary>
    public bool LimitsSuggested { get; private set; }

    /// <summary>Whether the outline has enough corners to be an area.</summary>
    public bool CanFinish => _vertices.Count >= 3;

    /// <summary>Raised after anything here changes.</summary>
    public event EventHandler? Changed;

    /// <summary>Raised when a drawing begins, for the host to switch the map tool on.</summary>
    public event EventHandler? ActivationRequested;

    /// <summary>Raised after Done puts an area in the state, with the area's id.</summary>
    public event EventHandler<string>? Finished;

    /// <summary>Starts a new area, at <paramref name="first"/> when given (Draw watch area here).</summary>
    /// <param name="first">Its first corner, or <see langword="null"/>.</param>
    public void BeginNewArea(GeoPosition? first = null)
    {
        Reset(WatchDrawMode.NewArea);
        AreaId = _state.NewAreaId();
        Name = string.Format(CultureInfo.CurrentCulture, Strings.Watch_NewAreaNameFormat, _state.Current.Entries.Count + 1);
        Colour = _state.NextColour();
        if (first is { } at)
            _vertices.Add(at);
        Begin();
    }

    /// <summary>Reshapes an area. One with several surfaces can't be reshaped: only its first would be.</summary>
    /// <param name="areaId">The area's id.</param>
    /// <returns>Whether the drawing began.</returns>
    public bool BeginEditArea(string areaId)
    {
        if (_state.Current.Find(areaId) is not { Area.Surfaces.Count: 1 } entry)
            return false;
        Reset(WatchDrawMode.EditArea);
        _original = entry.Area;
        AreaId = areaId;
        Name = entry.Area.Name;
        Colour = entry.Colour;
        Limits = entry.Area.Limits;
        _limitsChosen = true;
        var surface = entry.Area.Surfaces[0];
        _vertices.AddRange(Open(surface.ExteriorRing));
        _holes = surface.InteriorRings;
        Begin();
        return true;
    }

    /// <summary>Starts a new sector inside an area.</summary>
    /// <param name="areaId">The area's id.</param>
    /// <returns>Whether the drawing began.</returns>
    public bool BeginNewSector(string areaId)
    {
        if (_state.Current.Find(areaId) is not { } entry)
            return false;
        Reset(WatchDrawMode.NewSector);
        _original = entry.Area;
        AreaId = areaId;
        Name = string.Format(CultureInfo.CurrentCulture, Strings.Watch_NewSectorNameFormat, entry.Area.Sectors.Count + 1);
        Colour = entry.Colour;
        Begin();
        return true;
    }

    /// <summary>Adds a corner after the last.</summary>
    /// <param name="position">Where.</param>
    public void AddVertex(GeoPosition position)
    {
        if (!IsActive)
            return;
        _vertices.Add(position);
        SelectedVertex = _vertices.Count - 1;
        Suggest();
        OnChanged();
    }

    /// <summary>Adds a corner at <paramref name="index"/>, such as at a midpoint, and selects it.</summary>
    /// <param name="index">Where in the list, 0 to <see cref="Vertices"/>'s count.</param>
    /// <param name="position">Where on the chart.</param>
    public void InsertVertex(int index, GeoPosition position)
    {
        if (!IsActive || index < 0 || index > _vertices.Count)
            return;
        _vertices.Insert(index, position);
        SelectedVertex = index;
        OnChanged();
    }

    /// <summary>Moves a corner.</summary>
    /// <param name="index">The corner.</param>
    /// <param name="position">Where to.</param>
    public void MoveVertex(int index, GeoPosition position)
    {
        if (!IsActive || index < 0 || index >= _vertices.Count)
            return;
        _vertices[index] = position;
        OnChanged();
    }

    /// <summary>Removes a corner, while three stay when reshaping.</summary>
    /// <param name="index">The corner.</param>
    /// <returns>Whether it was removed.</returns>
    public bool RemoveVertex(int index)
    {
        if (!IsActive || index < 0 || index >= _vertices.Count || (!AddsCorners && _vertices.Count <= 3))
            return false;
        _vertices.RemoveAt(index);
        SelectedVertex = null;
        Suggest();
        OnChanged();
        return true;
    }

    /// <summary>Selects a corner, or none.</summary>
    /// <param name="index">The corner, or <see langword="null"/>.</param>
    public void Select(int? index)
    {
        if (SelectedVertex == index)
            return;
        SelectedVertex = index is { } i && i >= 0 && i < _vertices.Count ? i : null;
        OnChanged();
    }

    /// <summary>Renames what's drawn.</summary>
    /// <param name="name">The name.</param>
    public void SetName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (Name == name)
            return;
        Name = name;
        OnChanged();
    }

    /// <summary>Recolours the area drawn.</summary>
    /// <param name="colour">The colour.</param>
    public void SetColour(WatchAreaColour colour)
    {
        if (!IsArea || Colour == colour)
            return;
        Colour = colour;
        OnChanged();
    }

    /// <summary>Sets the area's limits; they no longer follow what it overlaps.</summary>
    /// <param name="limits">The limits.</param>
    public void SetLimits(WatchLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        _limitsChosen = true;
        if (Limits == limits && !LimitsSuggested)
            return;
        Limits = limits;
        LimitsSuggested = false;
        OnChanged();
    }

    /// <summary>Done: puts the area or sector in the watch and closes the drawing.</summary>
    /// <returns>Whether there was enough to put; with fewer than three corners the drawing stays open.</returns>
    public bool Finish()
    {
        if (!IsActive || !CanFinish || AreaId is not { } areaId)
            return false;

        WatchArea area;
        WatchAreaColour colour;
        try
        {
            (area, colour) = Build(areaId);
        }
        catch (ArgumentException)
        {
            return false;
        }

        Reset(WatchDrawMode.None);
        _state.Put(area, colour);
        OnChanged();
        Finished?.Invoke(this, areaId);
        return true;
    }

    /// <summary>Cancel: closes the drawing and changes nothing.</summary>
    public void Cancel()
    {
        if (!IsActive)
            return;
        Reset(WatchDrawMode.None);
        OnChanged();
    }

    private (WatchArea Area, WatchAreaColour Colour) Build(string areaId)
    {
        var ring = (IReadOnlyList<GeoPosition>)[.. _vertices];
        var name = string.IsNullOrWhiteSpace(Name) ? AreaId ?? string.Empty : Name.Trim();
        switch (Mode)
        {
            case WatchDrawMode.NewSector when _state.Current.Find(areaId) is { } entry:
                var sector = new WatchSector(WatchAreaState.NewSectorId(entry.Area), name, ring);
                return (new WatchArea(entry.Area) { Sectors = [.. entry.Area.Sectors, sector] }, entry.Colour);

            case WatchDrawMode.EditArea when _original is { } original:
                var reshaped = new WatchArea(areaId, name, [new SurfacePart(ring, _holes)]);
                return (new WatchArea(reshaped) { Sectors = original.Sectors, Limits = Limits, Source = original.Source }, Colour);

            default:
                return (new WatchArea(areaId, name, ring) { Limits = Limits }, Colour);
        }
    }

    private void Suggest()
    {
        if (Mode != WatchDrawMode.NewArea || _limitsChosen || _vertices.Count < 3)
            return;
        try
        {
            Limits = _suggestLimits(new WatchArea("draft", Name, [.. _vertices]));
        }
        catch (ArgumentException)
        {
            Limits = WatchLimits.Standard;
        }

        LimitsSuggested = Limits.Preset != WatchLimitsPreset.Standard;
    }

    private void Reset(WatchDrawMode mode)
    {
        Mode = mode;
        AreaId = null;
        _vertices.Clear();
        _holes = [];
        _original = null;
        SelectedVertex = null;
        Name = string.Empty;
        Limits = WatchLimits.Standard;
        LimitsSuggested = false;
        _limitsChosen = false;
    }

    private void Begin()
    {
        OnChanged();
        ActivationRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);

    // A ring's last corner repeats its first; the editor keeps each once.
    private static IEnumerable<GeoPosition> Open(IReadOnlyList<GeoPosition> ring) =>
        ring.Count > 3 && ring[0] == ring[^1] ? ring.Take(ring.Count - 1) : ring;
}
