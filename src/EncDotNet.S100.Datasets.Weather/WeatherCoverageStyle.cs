using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Interoperability;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Coverage;
using EncDotNet.S100.Portrayals.Application;

namespace EncDotNet.S100.Datasets.Weather;

/// <summary>
/// How a weather layer is drawn from a <see cref="WeatherCoverageSource"/>:
/// a colour fill (<see cref="WeatherLayerKind.Fill"/>), oriented symbols
/// (<see cref="WeatherLayerKind.Symbols"/>) or labelled isolines
/// (<see cref="WeatherLayerKind.Isolines"/>), with its S-98 display
/// plane, its priority within the plane, its opacity and whether it is shown
/// by default.
/// </summary>
/// <remarks>
/// <para>
/// GRIB2 and NetCDF-CF have no portrayal catalogue, so the weather styles are
/// SoundCharts' own, defined in code with the portrayal toolkit
/// (<see cref="WeatherPalette"/>, <see cref="Symbols"/>,
/// <see cref="ContentScope"/>). Being <see cref="ICoverageStyle"/>s, they go
/// through the ordinary coverage pipeline, and both renderers draw them with
/// no weather-specific code (design note weather-sources.md §4).
/// </para>
/// <list type="table">
///   <listheader><term>Style</term><description>Drawn as</description></listheader>
///   <item><term><see cref="WaveHeightStyle"/></term><description>A <c>wave.hs</c> fill. On by default.</description></item>
///   <item><term><see cref="WindBarbStyle"/></term><description>WMO wind barbs from <c>wind.speed</c> and <c>wind.from_direction</c>. On by default.</description></item>
///   <item><term><see cref="WindSpeedStyle"/></term><description>A <c>wind.speed</c> fill in Beaufort bands. Off by default.</description></item>
///   <item><term><see cref="WaveDirectionStyle"/></term><description>Arrows along <c>wave.dir</c>, sized by <c>wave.hs</c>. Off by default.</description></item>
///   <item><term><see cref="PressureIsobarStyle"/></term><description>Isobars every 4 hPa on <c>pressure.msl</c>, labelled. On by default.</description></item>
///   <item><term><see cref="SeaTemperatureStyle"/></term><description>A <c>sea.temperature</c> fill in 1 °C bands. On by default.</description></item>
///   <item><term><see cref="VisibilityStyle"/></term><description>A <c>visibility</c> fill in the three restricted bands; good visibility isn't drawn. On by default.</description></item>
///   <item><term><see cref="FreezingSprayStyle"/></term><description>A freezing spray fill in Overland's four icing classes; no icing isn't drawn. On by default.</description></item>
///   <item><term><see cref="AirTemperatureIsothermStyle"/></term><description>Dashed isotherms every 5 °C on <c>air.temperature</c>, labelled. Off by default.</description></item>
///   <item><term><see cref="PrecipitationStyle"/></term><description>A <c>precipitation.rate</c> fill in rain radar colours from 0.1 mm/h. Off by default.</description></item>
///   <item><term><see cref="PrecipitationAmountStyle"/></term><description>A <c>precipitation.amount</c> fill on the same ramp from 0.2 mm over the step's period. Off by default.</description></item>
///   <item><term><see cref="ThunderstormRiskStyle"/></term><description>A <c>cape</c> fill from 1000 J/kg. Off by default.</description></item>
///   <item><term><see cref="CloudCoverStyle"/></term><description>A grey <c>cloud.cover</c> veil from 25 %, at <see cref="VeilOpacity"/>. Off by default.</description></item>
///   <item><term><see cref="SeaTemperatureIsothermStyle"/></term><description>Isotherms every 2 °C on <c>sea.temperature</c>, labelled. Off by default.</description></item>
///   <item><term><see cref="CurrentArrowStyle"/></term><description>Arrows along <c>current.to_direction</c> in S-111's speed bands. On by default; hidden inside S-111 coverage.</description></item>
/// </list>
/// <para>
/// Layer order (design note §5): fills go on
/// <see cref="S98DisplayPlane.OnDemandSurface"/> at priority
/// <see cref="FillPriority"/>, under the S-104 surface; barbs and arrows go on
/// <see cref="S98DisplayPlane.DynamicArrows"/> at priority
/// <see cref="SymbolPriority"/>, over the S-111 arrows (priority 10);
/// isobars go on <see cref="S98DisplayPlane.OtherChartOverlays"/> at priority
/// <see cref="IsolinePriority"/>, under the observations (100). The
/// sub-layers <see cref="WeatherPortrayal"/> builds carry these.
/// </para>
/// <para>
/// <b>Land.</b> Fills with <see cref="ClipToWater"/> set (wave height, sea surface temperature, visibility, freezing spray, precipitation rate and amount, thunderstorm risk, cloud cover) are
/// clipped to water when an S-101 chart is loaded, by the S-98 rule that
/// clips the S-104 surface (<c>S98DefaultRules.R_101_WX_B_ClipWeatherFillsToWater</c>).
/// Wind isn't clipped: it blows over land too.
/// </para>
/// <para>
/// A style holds the active palette, so give each layer its own instance.
/// It is not meant for concurrent mutation.
/// </para>
/// </remarks>
public abstract class WeatherCoverageStyle : ICoverageStyle
{
    /// <summary>
    /// The version of the weather styles, folded into <see cref="ContentScope"/>.
    /// Bump it whenever the symbols, the palette or the bands change.
    /// </summary>
    public const int StyleVersion = 8;

    /// <summary>The opacity of the colour fills: 0.5, so the chart under them stays readable.</summary>
    public const double FillOpacity = 0.5;

    /// <summary>
    /// The opacity of the cloud cover veil (<see cref="CloudCoverStyle"/>):
    /// 0.3, lighter than the other fills, as cloud covers wide areas.
    /// </summary>
    public const double VeilOpacity = 0.3;

    /// <summary>The fills' priority within <see cref="S98DisplayPlane.OnDemandSurface"/>: 0, under the S-104 surface.</summary>
    public const int FillPriority = 0;

    /// <summary>The barbs' and arrows' priority within <see cref="S98DisplayPlane.DynamicArrows"/>: 20, over the S-111 arrows (10).</summary>
    public const int SymbolPriority = 20;

    /// <summary>The isolines' priority within <see cref="S98DisplayPlane.OtherChartOverlays"/>: 90, under the observations (100).</summary>
    public const int IsolinePriority = 90;

    /// <summary>
    /// The weather symbols (wind barbs, the calm circle and the wave arrow),
    /// embedded from the project's <c>Symbols</c> folder. Colours are palette
    /// classes resolved against <see cref="WeatherPalette.Palette"/>.
    /// </summary>
    /// <remarks>
    /// The SVGs are generated by <c>tools/GenerateWeatherSymbols</c> and
    /// checked in. They follow the S-100 SVG conventions: sizes in
    /// millimetres (one user unit is one millimetre), the pivot point at the
    /// origin and the centre of the view box (the arrow renderers centre a
    /// symbol on its cell), and colours by palette class.
    /// </remarks>
    public static SymbolSet Symbols { get; } =
        new(typeof(WeatherCoverageStyle).Assembly, "EncDotNet.S100.Datasets.Weather.Symbols");

    /// <summary>
    /// The weather styles' part of the tile disk-cache content scope: the style
    /// name and <see cref="StyleVersion"/> plus the toolkit version
    /// (<see cref="ApplicationContentScope.For"/>).
    /// </summary>
    public static string ContentScope { get; } = ApplicationContentScope.For("Weather", StyleVersion);

    private PaletteType _activePaletteType = PaletteType.Day;

    /// <summary>Initialises a style.</summary>
    /// <param name="layerKey">The stable sub-layer key, e.g. <c>"weather.wave.height"</c>.</param>
    /// <param name="name">The layer's display name, e.g. <c>"Wave height"</c>.</param>
    /// <param name="kind">Whether it is a fill or symbols.</param>
    /// <param name="valueFieldName">The coverage field the bands are keyed on.</param>
    /// <param name="rotationFieldName">The field the symbols are rotated by; <see langword="null"/> for a fill.</param>
    /// <param name="isVisibleByDefault">Whether the layer is shown until the mariner hides it.</param>
    /// <param name="clipToWater">Whether a fill is clipped to water when an S-101 chart is loaded.</param>
    /// <param name="opacity">The portrayal opacity, or <see langword="null"/> for the kind's own (<see cref="Opacity"/>).</param>
    private protected WeatherCoverageStyle(
        string layerKey,
        LocalizableText name,
        WeatherLayerKind kind,
        string valueFieldName,
        string? rotationFieldName,
        bool isVisibleByDefault,
        bool clipToWater = false,
        double? opacity = null)
    {
        Opacity = opacity ?? (kind == WeatherLayerKind.Fill ? FillOpacity : 1.0);
        ClipToWater = clipToWater;
        LayerKey = layerKey;
        NameText = name;
        Kind = kind;
        ValueFieldName = valueFieldName;
        RotationFieldName = rotationFieldName;
        IsVisibleByDefault = isVisibleByDefault;
    }

    /// <summary>The stable sub-layer key, e.g. <c>"weather.wave.height"</c>.</summary>
    public string LayerKey { get; }

    /// <summary>The layer's display name, e.g. <c>"Wave height"</c>, in English.</summary>
    public string Name => NameText.ToString();

    /// <summary><see cref="Name"/> as a text that can be asked for in another language.</summary>
    public LocalizableText NameText { get; }

    /// <summary>The name of the weather layer with a key, such as "Wave height", or <see langword="null"/> for a key that isn't a weather layer's.</summary>
    /// <param name="layerKey">A layer key: a style's <see cref="LayerKey"/>, or one of the tropical cyclone or surface analysis layers'.</param>
    public static LocalizableText? NameOfLayer(string layerKey) => layerKey switch
    {
        TropicalCycloneStyle.TrackLayerKey => WeatherText.Of("Layer_CycloneTrack"),
        TropicalCycloneStyle.AreasLayerKey => WeatherText.Of("Layer_CycloneAreas"),
        SurfaceAnalysisStyle.LayerKey => WeatherText.Of("Layer_SurfaceAnalysis"),
        _ => CreateAll().FirstOrDefault(style => string.Equals(style.LayerKey, layerKey, StringComparison.Ordinal))?.NameText,
    };

    /// <summary>Whether the style draws a colour fill or oriented symbols.</summary>
    public WeatherLayerKind Kind { get; }

    /// <summary>The coverage field the bands are keyed on, e.g. <c>"wave.hs"</c>.</summary>
    public string ValueFieldName { get; }

    /// <summary>The field the symbols are rotated by, or <see langword="null"/> for a fill.</summary>
    public string? RotationFieldName { get; }

    /// <summary>
    /// Whether the layer is drawn when nothing says otherwise: on for the
    /// wave height fill, wind barbs and isobars; off for the wind speed fill
    /// and wave arrows, which compete with the wave fill and the barbs
    /// (design note §10.1).
    /// </summary>
    public bool IsVisibleByDefault { get; }

    /// <summary>
    /// Whether the layer is drawn under <paramref name="display"/>: its
    /// map-wide switch (<see cref="EcdisDisplaySettings.LayerVisibility"/>,
    /// keyed by <see cref="LayerKey"/>; the viewer's Display controls Weather
    /// section), or <see cref="IsVisibleByDefault"/> when the switch is unset
    /// or there are no display settings (headless rendering).
    /// </summary>
    /// <param name="display">The display settings, or <see langword="null"/>.</param>
    public bool IsDrawnWith(EcdisDisplaySettings? display) =>
        display?.IsLayerVisible(LayerKey, IsVisibleByDefault) ?? IsVisibleByDefault;

    /// <summary>
    /// Whether the fill is clipped to water when an S-101 chart is loaded
    /// (<see cref="Pipelines.Portrayal.GridCoverageSubLayer.ClipToWater"/>):
    /// set for wave height, not for wind.
    /// </summary>
    public bool ClipToWater { get; }

    /// <summary>
    /// The S-98 display plane: <see cref="S98DisplayPlane.OnDemandSurface"/>
    /// for a fill, <see cref="S98DisplayPlane.DynamicArrows"/> for symbols and
    /// <see cref="S98DisplayPlane.OtherChartOverlays"/> for isolines.
    /// </summary>
    public S98DisplayPlane Plane => Kind switch
    {
        WeatherLayerKind.Fill => S98DisplayPlane.OnDemandSurface,
        WeatherLayerKind.Isolines => S98DisplayPlane.OtherChartOverlays,
        _ => S98DisplayPlane.DynamicArrows,
    };

    /// <summary>
    /// The priority within <see cref="Plane"/>: <see cref="FillPriority"/> for
    /// a fill, <see cref="SymbolPriority"/> for symbols and
    /// <see cref="IsolinePriority"/> for isolines.
    /// </summary>
    public int WithinPlanePriority => Kind switch
    {
        WeatherLayerKind.Fill => FillPriority,
        WeatherLayerKind.Isolines => IsolinePriority,
        _ => SymbolPriority,
    };

    /// <summary>
    /// The portrayal opacity: <see cref="FillOpacity"/> for a fill
    /// (<see cref="VeilOpacity"/> for the cloud cover veil), 1 for symbols and
    /// isolines. Renderers multiply it with any user opacity.
    /// </summary>
    public double Opacity { get; }

    /// <summary>
    /// Gets the active colour palette: <see cref="WeatherPalette.Palette"/>'s
    /// colours for the palette last passed to <see cref="SwitchPaletteAsync"/>
    /// (Day until then).
    /// </summary>
    public ColorPalette ActivePalette => WeatherPalette.Palette.GetColorPalette(_activePaletteType);

    /// <summary>The palette last passed to <see cref="SwitchPaletteAsync"/>; Day until then.</summary>
    public PaletteType ActivePaletteType => _activePaletteType;

    /// <summary>
    /// The contours of an isoline style, resolved against the active palette
    /// (<see cref="PressureIsobarStyle"/>); empty for a fill or symbols.
    /// </summary>
    public virtual IReadOnlyList<ContourStyle> Contours => [];

    /// <summary>
    /// The label of one of <see cref="Contours"/>, e.g. <c>"1012"</c> for an
    /// isobar. The default is the value in the invariant culture.
    /// </summary>
    /// <param name="contour">A contour of this style.</param>
    public virtual string FormatContourLabel(ContourStyle contour)
    {
        ArgumentNullException.ThrowIfNull(contour);
        return contour.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <inheritdoc/>
    public ValueTask SwitchPaletteAsync(PaletteType type, CancellationToken cancellationToken = default)
    {
        _activePaletteType = type;
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// The colour bands of a fill, resolved against the active palette, or
    /// <see langword="null"/> for a symbol style.
    /// </summary>
    /// <param name="settings">Unused: the weather bands don't depend on mariner settings.</param>
    public virtual CoverageColorScheme? ResolveColorScheme(MarinerSettings settings) => null;

    /// <summary>The symbol bands of a symbol style, or <see langword="null"/> for a fill.</summary>
    /// <param name="settings">Unused: the weather bands don't depend on mariner settings.</param>
    public virtual CoverageSymbolScheme? ResolveSymbolScheme(MarinerSettings settings) => null;

    /// <summary>
    /// Whether <paramref name="source"/> carries the fields this style reads
    /// (<see cref="ValueFieldName"/> and, for symbols, <see cref="RotationFieldName"/>),
    /// stored or derived.
    /// </summary>
    /// <param name="source">The coverage source.</param>
    public bool AppliesTo(WeatherCoverageSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return source.FieldNames.Contains(ValueFieldName, StringComparer.Ordinal)
            && (RotationFieldName is null || source.FieldNames.Contains(RotationFieldName, StringComparer.Ordinal));
    }

    /// <summary>
    /// New instances of every weather style, in layer-stack order: the sea
    /// surface temperature, wave height and wind speed fills, the cloud cover
    /// veil, the visibility, thunderstorm risk, precipitation amount and rate and freezing
    /// spray fills, the sea and air isotherms and pressure isobars, then the current arrows, wind barbs and wave
    /// arrows.
    /// </summary>
    public static IReadOnlyList<WeatherCoverageStyle> CreateAll() =>
    [
        new SeaTemperatureStyle(), new WaveHeightStyle(), new WindSpeedStyle(),
        new CloudCoverStyle(), new VisibilityStyle(), new ThunderstormRiskStyle(), new PrecipitationAmountStyle(), new PrecipitationStyle(), new FreezingSprayStyle(),
        new SeaTemperatureIsothermStyle(), new AirTemperatureIsothermStyle(), new PressureIsobarStyle(),
        new CurrentArrowStyle(), new WindBarbStyle(), new WaveDirectionStyle(),
    ];

    /// <summary>
    /// New instances of the styles that apply to <paramref name="source"/>
    /// (<see cref="AppliesTo"/>), in the order of <see cref="CreateAll"/>.
    /// </summary>
    /// <param name="source">The coverage source.</param>
    public static IReadOnlyList<WeatherCoverageStyle> CreateFor(WeatherCoverageSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return CreateAll().Where(style => style.AppliesTo(source)).ToArray();
    }

    /// <summary>
    /// Builds a colour scheme on <see cref="ValueFieldName"/> from bands whose
    /// colours are tokens of <see cref="WeatherPalette.Palette"/>.
    /// </summary>
    private protected CoverageColorScheme BuildColorScheme(IReadOnlyList<WeatherBand> bands)
    {
        var palette = ActivePalette;
        var colorBands = new ColorBand[bands.Count];
        for (int i = 0; i < bands.Count; i++)
        {
            var band = bands[i];
            colorBands[i] = new ColorBand
            {
                MinValue = band.Minimum,
                MaxValue = band.Maximum,
                Color = palette.Resolve(band.Token),
                LabelText = band.LabelText,
            };
        }

        return new CoverageColorScheme { FieldName = ValueFieldName, Bands = colorBands };
    }
}

/// <summary>How a <see cref="WeatherCoverageStyle"/> draws its layer.</summary>
public enum WeatherLayerKind
{
    /// <summary>A colour fill: a <c>GridCoverageSubLayer</c>.</summary>
    Fill,

    /// <summary>Oriented symbols: an <c>ArrowCoverageSubLayer</c>.</summary>
    Symbols,

    /// <summary>Labelled isolines traced from <see cref="WeatherCoverageStyle.Contours"/>: an <c>IsolineCoverageSubLayer</c>.</summary>
    Isolines,
}

/// <summary>
/// One colour band of a weather fill: a value range in the field's stored
/// unit, the palette token of its colour and a legend label.
/// </summary>
/// <param name="Minimum">The lower bound, inclusive, in the field's stored unit.</param>
/// <param name="Maximum">The upper bound, exclusive, in the field's stored unit.</param>
/// <param name="Token">The colour token in <see cref="WeatherPalette.Palette"/>.</param>
/// <param name="LabelText">The legend label, as a text that can be asked for in another language, in the unit the band is defined in (e.g. knots).</param>
public readonly record struct WeatherBand(float Minimum, float Maximum, string Token, LocalizableText LabelText)
{
    /// <summary><see cref="LabelText"/> in English.</summary>
    public string Label => LabelText.ToString();
}
