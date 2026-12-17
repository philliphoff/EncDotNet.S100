using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.ViewModels.Watch;

namespace EncDotNet.S100.Viewer.Services.Watch;

/// <summary>An anchored vessel as the map draws it.</summary>
/// <param name="Id">The vessel.</param>
/// <param name="Anchor">Where its anchor is taken to lie.</param>
/// <param name="Vessel">Where it last reported.</param>
/// <param name="Radius">The radius of its swing circle.</param>
/// <param name="IsDragging">Whether it's dragging in the operator's sectors, so it's drawn in the alert colour.</param>
/// <param name="IsSelected">Whether it's the selected vessel.</param>
/// <param name="Label">"Dragging · 0.06 NM out", or <see langword="null"/>.</param>
internal sealed record DrawnAnchor(
    TargetId Id, GeoPosition Anchor, GeoPosition Vessel, Length Radius, bool IsDragging, bool IsSelected, string? Label);

/// <summary>
/// The swing circles the map draws (shore watch design note P5): of every
/// vessel in the Anchored tab or, with the circles turned off, of those
/// dragging. The selected one's always shows. <see cref="Drawn"/> is replaced
/// only when what's drawn changes.
/// </summary>
internal sealed class WatchAnchorDrawing : IDisposable
{
    private readonly WatchAnchorService _anchors;
    private readonly WatchAreaState _areas;
    private readonly SelectedVessel _selected;

    /// <summary>Creates the drawing. Call it on the UI thread.</summary>
    /// <param name="anchors">The vessels at anchor.</param>
    /// <param name="areas">The watch areas, with whether the circles show.</param>
    /// <param name="selected">The selected vessel.</param>
    public WatchAnchorDrawing(WatchAnchorService anchors, WatchAreaState areas, SelectedVessel selected)
    {
        ArgumentNullException.ThrowIfNull(anchors);
        ArgumentNullException.ThrowIfNull(areas);
        ArgumentNullException.ThrowIfNull(selected);
        _anchors = anchors;
        _areas = areas;
        _selected = selected;
        _anchors.Changed += OnChanged;
        _areas.Changed += OnChanged;
        _selected.Changed += OnChanged;
        Update();
    }

    /// <summary>What's drawn.</summary>
    public IReadOnlyList<DrawnAnchor> Drawn { get; private set; } = [];

    /// <summary>Raised after <see cref="Drawn"/> is replaced, on the UI thread.</summary>
    public event EventHandler? Changed;

    private void OnChanged(object? sender, EventArgs e) => Update();

    private void Update()
    {
        var watch = _areas.Current;
        DrawnAnchor[] drawn = [.. _anchors.Current.Vessels
            .Select(ToDrawn)
            .Where(d => d.IsSelected || (watch.ShowOnMap && (watch.ShowSwingCircles || d.IsDragging)))];
        if (drawn.SequenceEqual(Drawn))
            return;
        Drawn = drawn;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private DrawnAnchor ToDrawn(WatchAnchor anchor)
    {
        var vessel = anchor.Vessel;
        return new DrawnAnchor(
            vessel.Id,
            vessel.AnchorPosition,
            vessel.Report.Position,
            vessel.SwingRadius,
            vessel.IsDragging && anchor.IsMine,
            _selected.Mmsi is { } mmsi && WatchVessels.MmsiOf(vessel.Id) == mmsi,
            vessel.IsDragging ? VesselText.Format(Strings.Watch_Anchor_MapLabelFormat, WatchAnchorText.Distance(vessel)) : null);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _anchors.Changed -= OnChanged;
        _areas.Changed -= OnChanged;
        _selected.Changed -= OnChanged;
    }
}
