using System.Collections.Frozen;

using EncDotNet.S100.Core;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.Datasets.Pipelines;

/// <summary>
/// Immutable, renderer-neutral snapshot of the presentation choices shared by
/// every dataset on an S-100 map.
/// </summary>
/// <remarks>
/// <para>
/// The ECDIS snapshot includes the cross-product category, viewing-group and
/// display-plane overrides, and product-specific S-100 Part 9 §11.7 display
/// modes. Collection values are defensively copied so later mutations of the
/// source settings cannot affect an in-flight render.
/// </para>
/// <para>
/// Viewport, time-step, basemap, and output-filter choices remain on
/// <see cref="RenderContext"/> because they vary by dataset or render request.
/// </para>
/// </remarks>
public sealed class MapPresentationState
{
    /// <summary>
    /// The standard Day-palette presentation with default scales, ECDIS
    /// settings, and mariner selections. The viewing groups in
    /// <see cref="EcdisDisplaySettings.DefaultHiddenViewingGroups"/> are
    /// hidden, as in the viewer, so switching to the "All" category does not
    /// cover the chart in the shallow-water and data-quality patterns.
    /// </summary>
    public static MapPresentationState Default { get; } = new(
        PaletteType.Day,
        1.0,
        1.0,
        new EcdisDisplaySettings { HiddenViewingGroups = EcdisDisplaySettings.DefaultHiddenViewingGroups },
        MarinerSettings.Default);

    /// <summary>
    /// Creates an immutable map presentation snapshot.
    /// </summary>
    /// <param name="palette">The S-100 colour palette.</param>
    /// <param name="symbolScale">Global symbol scale factor.</param>
    /// <param name="textScale">Global text scale factor.</param>
    /// <param name="ecdisDisplay">
    /// Cross-product ECDIS settings, including product-specific display modes.
    /// </param>
    /// <param name="mariner">Mariner-configurable portrayal settings.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="ecdisDisplay"/> or <paramref name="mariner"/> is
    /// <c>null</c>.
    /// </exception>
    public MapPresentationState(
        PaletteType palette,
        double symbolScale,
        double textScale,
        EcdisDisplaySettings ecdisDisplay,
        MarinerSettings mariner)
    {
        ArgumentNullException.ThrowIfNull(ecdisDisplay);
        ArgumentNullException.ThrowIfNull(mariner);

        Palette = palette;
        SymbolScale = symbolScale;
        TextScale = textScale;
        EcdisDisplay = Snapshot(ecdisDisplay);
        Mariner = mariner;
    }

    /// <summary>
    /// Copy constructor used by the <c>With*</c> helpers. Replaces only the
    /// fields supplied; unspecified fields carry over from
    /// <paramref name="source"/>. The ECDIS snapshot is only re-taken when a
    /// new <paramref name="ecdisDisplay"/> is supplied — <paramref name="source"/>'s
    /// is already a defensive snapshot — so palette/scale/mariner changes reuse
    /// its frozen collections without copying.
    /// </summary>
    private MapPresentationState(
        MapPresentationState source,
        PaletteType? palette = null,
        double? symbolScale = null,
        double? textScale = null,
        EcdisDisplaySettings? ecdisDisplay = null,
        MarinerSettings? mariner = null)
    {
        Palette = palette ?? source.Palette;
        SymbolScale = symbolScale ?? source.SymbolScale;
        TextScale = textScale ?? source.TextScale;
        EcdisDisplay = ecdisDisplay is null ? source.EcdisDisplay : Snapshot(ecdisDisplay);
        Mariner = mariner ?? source.Mariner;
        DepthAdjustment = source.DepthAdjustment;
        DisplayTimeZone = source.DisplayTimeZone;
        Localize = source.Localize;
        SafetyContourHalo = source.SafetyContourHalo;
        MapId = source.MapId;
    }

    private MapPresentationState(MapPresentationState source, IDepthAdjustment? depthAdjustment)
        : this(source)
    {
        DepthAdjustment = depthAdjustment;
    }

    private MapPresentationState(MapPresentationState source, string? mapId)
        : this(source)
    {
        MapId = mapId;
    }

    private MapPresentationState(MapPresentationState source, TimeZoneInfo displayTimeZone)
        : this(source)
    {
        DisplayTimeZone = displayTimeZone;
    }

    private MapPresentationState(MapPresentationState source, Func<LocalizableText, string>? localize)
        : this(source)
    {
        Localize = localize;
    }

    private MapPresentationState(MapPresentationState source, bool safetyContourHalo)
        : this(source)
    {
        SafetyContourHalo = safetyContourHalo;
    }

    /// <summary>The S-100 colour palette applied across the map.</summary>
    public PaletteType Palette { get; }

    /// <summary>Global symbol scale factor, where <c>1.0</c> is the default.</summary>
    public double SymbolScale { get; }

    /// <summary>Global text scale factor, where <c>1.0</c> is the default.</summary>
    public double TextScale { get; }

    /// <summary>
    /// Cross-product ECDIS settings, including product-specific S-100 Part 9
    /// §11.7 display-mode selections.
    /// </summary>
    public EcdisDisplaySettings EcdisDisplay { get; }

    /// <summary>Mariner-configurable portrayal settings.</summary>
    public MarinerSettings Mariner { get; }

    /// <summary>
    /// The time zone that times drawn on the chart are written in
    /// (<see cref="RenderContext.DisplayTimeZone"/>); UTC unless replaced
    /// with <see cref="WithDisplayTimeZone"/>.
    /// </summary>
    public TimeZoneInfo DisplayTimeZone { get; } = TimeZoneInfo.Utc;

    /// <summary>
    /// Returns a copy of this snapshot with <see cref="DisplayTimeZone"/> replaced.
    /// </summary>
    /// <param name="displayTimeZone">The zone chart times are written in.</param>
    public MapPresentationState WithDisplayTimeZone(TimeZoneInfo displayTimeZone)
    {
        ArgumentNullException.ThrowIfNull(displayTimeZone);
        return new(this, displayTimeZone);
    }

    /// <summary>
    /// Gives the words a library draws on the chart in the user's language
    /// (<see cref="RenderContext.Localize"/>); <see langword="null"/> (the
    /// default) for English.
    /// </summary>
    public Func<LocalizableText, string>? Localize { get; }

    /// <summary>
    /// Returns a copy of this snapshot with <see cref="Localize"/> replaced.
    /// </summary>
    /// <param name="localize">Gives a library's text in the user's language, or <see langword="null"/> for English.</param>
    public MapPresentationState WithLocalize(Func<LocalizableText, string>? localize) => new(this, localize);

    /// <summary>
    /// Returns a copy of this snapshot with <see cref="Palette"/> replaced.
    /// </summary>
    /// <param name="palette">The colour palette to apply.</param>
    public MapPresentationState WithPalette(PaletteType palette) =>
        new(this, palette: palette);

    /// <summary>
    /// Returns a copy of this snapshot with <see cref="SymbolScale"/> replaced.
    /// </summary>
    /// <param name="symbolScale">The global symbol scale factor.</param>
    public MapPresentationState WithSymbolScale(double symbolScale) =>
        new(this, symbolScale: symbolScale);

    /// <summary>
    /// Returns a copy of this snapshot with <see cref="TextScale"/> replaced.
    /// </summary>
    /// <param name="textScale">The global text scale factor.</param>
    public MapPresentationState WithTextScale(double textScale) =>
        new(this, textScale: textScale);

    /// <summary>
    /// Returns a copy of this snapshot with <see cref="EcdisDisplay"/> replaced.
    /// The supplied settings are defensively snapshotted, matching the
    /// constructor.
    /// </summary>
    /// <param name="ecdisDisplay">The ECDIS display settings to apply.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="ecdisDisplay"/> is <c>null</c>.
    /// </exception>
    public MapPresentationState WithEcdisDisplay(EcdisDisplaySettings ecdisDisplay)
    {
        ArgumentNullException.ThrowIfNull(ecdisDisplay);
        return new(this, ecdisDisplay: ecdisDisplay);
    }

    /// <summary>
    /// The water level added to charted depths across the map (S-98
    /// Appendix D), or <see langword="null"/> when depths are portrayed as
    /// charted.
    /// </summary>
    public IDepthAdjustment? DepthAdjustment { get; }

    /// <summary>Returns a copy with a different depth adjustment.</summary>
    /// <param name="depthAdjustment">The adjustment, or <see langword="null"/> for charted depths.</param>
    /// <returns>A new presentation state.</returns>
    public MapPresentationState WithDepthAdjustment(IDepthAdjustment? depthAdjustment) =>
        new(this, depthAdjustment);

    /// <summary>
    /// Whether the chart's safety contour gets a halo
    /// (<see cref="RenderContext.SafetyContourHalo"/>): on while another
    /// product draws contours over the chart, as AML CLB does.
    /// </summary>
    public bool SafetyContourHalo { get; }

    /// <summary>Returns a copy with <see cref="SafetyContourHalo"/> replaced.</summary>
    /// <param name="safetyContourHalo">Whether the safety contour gets a halo.</param>
    /// <returns>A new presentation state, or this one when it is unchanged.</returns>
    public MapPresentationState WithSafetyContourHalo(bool safetyContourHalo) =>
        safetyContourHalo == SafetyContourHalo ? this : new(this, safetyContourHalo);

    /// <summary>
    /// The host's id of the map this presentation is for
    /// (<see cref="RenderContext.MapId"/>), or <see langword="null"/> for a
    /// presentation shared by every map.
    /// </summary>
    public string? MapId { get; }

    /// <summary>Returns a copy with <see cref="MapId"/> replaced.</summary>
    /// <param name="mapId">The map's id, or <see langword="null"/> for none.</param>
    /// <returns>A new presentation state, or this one when it is unchanged.</returns>
    public MapPresentationState WithMapId(string? mapId) =>
        string.Equals(mapId, MapId, StringComparison.Ordinal) ? this : new(this, mapId);

    /// <summary>
    /// Returns a copy of this snapshot with <see cref="Mariner"/> replaced.
    /// </summary>
    /// <param name="mariner">The mariner-configurable portrayal settings.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="mariner"/> is <c>null</c>.
    /// </exception>
    public MapPresentationState WithMariner(MarinerSettings mariner)
    {
        ArgumentNullException.ThrowIfNull(mariner);
        return new(this, mariner: mariner);
    }

    /// <summary>
    /// Applies this map-wide snapshot to a dataset-specific render context.
    /// </summary>
    /// <param name="context">
    /// The context carrying dataset- or request-specific choices to preserve.
    /// </param>
    /// <param name="portrayalSpec">
    /// The specification whose portrayal catalogue processes the dataset.
    /// </param>
    /// <returns>
    /// A copy of <paramref name="context"/> containing this presentation and the
    /// product-specific display mode selected for
    /// <paramref name="portrayalSpec"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="context"/> is <c>null</c>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="portrayalSpec"/> is unset.
    /// </exception>
    public RenderContext ApplyTo(RenderContext context, SpecRef portrayalSpec)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(
            portrayalSpec.Name, nameof(portrayalSpec));

        var applied = context with
        {
            Palette = Palette,
            SymbolScale = SymbolScale,
            TextScale = TextScale,
            EcdisDisplay = EcdisDisplay,
            Mariner = Mariner,
            DepthAdjustment = DepthAdjustment,
            DisplayTimeZone = DisplayTimeZone,
            Localize = Localize,
            SafetyContourHalo = SafetyContourHalo,
            MapId = MapId,
        };

        var displayModeId = EcdisDisplay.ActiveDisplayModes.GetValueOrDefault(
            portrayalSpec.Name);
        return string.IsNullOrEmpty(displayModeId)
            ? applied
            : applied with { DisplayModeId = displayModeId };
    }

    /// <summary>
    /// Creates the render context for a processor and applies this map-wide
    /// presentation snapshot.
    /// </summary>
    /// <param name="processor">
    /// The processor whose portrayal specification selects the per-spec
    /// display settings.
    /// </param>
    /// <param name="timeStep">
    /// The selected sample for a time-aware product, or <see langword="null"/>
    /// for an unset map clock. Static products ignore it.
    /// </param>
    /// <returns>
    /// A render context carrying this presentation and the requested time step.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="processor"/> is <c>null</c>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// The processor's portrayal specification is unset.
    /// </exception>
    public RenderContext CreateRenderContext(
        IDatasetProcessor processor,
        DateTime? timeStep = null)
    {
        ArgumentNullException.ThrowIfNull(processor);

        return ApplyTo(
            new RenderContext { TimeStep = timeStep },
            processor.PortrayalSpec);
    }

    private static EcdisDisplaySettings Snapshot(EcdisDisplaySettings settings)
    {
        var hiddenViewingGroups = settings.HiddenViewingGroups.ToFrozenDictionary(
            pair => pair.Key,
            pair => (IReadOnlySet<int>)pair.Value.ToFrozenSet(),
            StringComparer.OrdinalIgnoreCase);

        return settings with
        {
            HiddenViewingGroups = hiddenViewingGroups,
            HiddenDisplayPlanes = settings.HiddenDisplayPlanes.ToFrozenSet(),
            ActiveDisplayModes = settings.ActiveDisplayModes.ToFrozenDictionary(
                StringComparer.OrdinalIgnoreCase),
            LayerVisibility = settings.LayerVisibility.ToFrozenDictionary(StringComparer.Ordinal),
            LayerOptions = settings.LayerOptions.ToFrozenDictionary(StringComparer.Ordinal),
        };
    }
}
