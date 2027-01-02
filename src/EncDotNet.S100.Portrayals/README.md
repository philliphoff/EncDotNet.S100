# EncDotNet.S100.Portrayals

`EncDotNet.S100.Portrayals` parses S-100 portrayal catalogues (S-100 Part 9):
the symbols, line styles, area fills, colour profiles, rules, viewing groups
and display modes used to draw S-100 data. Reference it when you need to read
a portrayal catalogue or its assets directly. The
[`EncDotNet.S100`](../EncDotNet.S100/README.md) facade uses it for you through
`S100PortrayalCatalogue`.

## Install

```bash
dotnet add package EncDotNet.S100.Portrayals
```

## Example: open a catalogue folder

```csharp
using EncDotNet.S100.Core;
using EncDotNet.S100.Portrayals;

using var provider = await PortrayalCatalogueProvider.OpenAsync(
    FileSystemAssetSource.Create("path/to/PortrayalCatalog"));

PortrayalCatalogue catalogue = provider.Catalogue;
Console.WriteLine($"{catalogue.ProductId} {catalogue.Version}: {catalogue.RuleFiles.Count} rule files");
```

`OpenAsync` reads `portrayal_catalogue.xml` from the source unless you pass
another path. The provider disposes the source when you dispose it.

## Main entry points

- `PortrayalCatalogueProvider` loads a catalogue and fetches the assets it
  references (rule files, symbols, line styles and others) from an
  `IAssetSource`.
- `PortrayalCatalogue` is the parsed model: symbols, line styles, area fills,
  colour profiles, pixmaps, style sheets, rule files, viewing groups, display
  modes, display planes and context parameters.
- `VectorPortrayalCatalogue` is the vector-product catalogue every vector
  product uses (S-101, S-401 and the GML products), whatever its rule
  language. `Rules` lists the catalogue's rule files with the language their
  `fileFormat` declares (S-100 Part 9 §9-13.3.31, case-insensitive; the file
  extension when the value is neither `xslt` nor `lua`). `SelectEngine` picks
  the engine and entry rule through `PortrayalEngineSelector`. It serves
  compiled XSLT rules (with `xsl:include`s resolved case-insensitively and,
  for files the catalogue doesn't list, fetched from `Rules/<sub-path>` or by
  bare file name), Lua sources and context parameters, symbols, line styles,
  area fills and palettes. The class is sealed: `ApplyOverlay` layers a
  `CatalogueOverlay` of replacement or extra rule files over the upstream
  files (which stay byte-identical, and which `ReadRuleFileAsync` and
  `ReadCatalogueDocumentAsync` read), and compiled rules are cached per
  overlay key. An overlay of `portrayal_catalogue.xml`
  (`CatalogueOverlay.Document`) replaces the viewing groups, foundation mode,
  viewing-group layers and display modes (S-100 Part 9 §9-13.3.12 to
  §9-13.3.18) in `Document`, and rebinds the display modes to the viewing
  groups over them; rules and assets still come from the upstream document.
- `PortrayalWorkaround` records an upstream catalogue defect and how the
  library works around it: an id, the reason, the upstream issue, a scope
  (`CatalogueMatch`), the editions it was tested against and one
  `PortrayalHook` (`InputFormHook` H0, `CatalogueOverlayHook` H1,
  `EnginePreludeHook` H2, `DataViewDecoratorHook` H3,
  `ContextParameterOverrideHook` H4, `InstructionTransformHook` H5; see the
  [design note](../../docs/design/encoding-independent-portrayal.md) §6). A
  hook's defect check (`PortrayalDefectChecks` has the common ones: a rule
  file's hash, a missing rule file, text in a rule file, a viewing group the
  rules emit that no display mode shows) decides whether it
  applies, so a workaround switches itself off when upstream fixes the defect,
  on any edition. `PortrayalWorkaroundSet.MatchAsync` matches a list once per
  catalogue load against a `PortrayalWorkaroundContext`; the set reports each
  `PortrayalWorkaroundOutcome` (`Applied`, `DefectAbsent`, `OutOfScope`,
  `CheckFailed`), logs them through `Trace`, an `Activity` event and the
  `s100.portrayal.workaround.count` counter, and gives the overlay, preludes,
  input, decorators, bindings and transforms of the applied ones, with `Key`
  for cache keys.
- `ViewingGroupCoverage` finds the viewing groups a Lua catalogue's rules
  emit, by a static scan of the rule files (`ScanLua`), and those no display
  mode of the upstream document shows (`FindUnshownAsync`). Its
  `AddUnshownGroupsToLayer` builds the H1 overlay entry that adds them to a
  viewing-group layer (S-123's `s123.viewing-group-layer`).
- `PortrayalCatalogueReader` parses portrayal catalogue XML from a stream or a
  file path.
- `ColorProfileReader`, `LineStyleReader` and `AreaFillReader` parse individual
  portrayal components.
- `ViewingGroup`, `DisplayMode`, `DisplayPlane` and `ContextParameter` describe
  display configuration.
- `CatalogueLegendBuilder` builds legend rows (`LegendEntry`) from a
  catalogue's own assets, by name, for one palette: colour swatches, point
  symbols (`Symbol`), line styles (`Line`) and area fill patterns (`Fill`,
  for example `DRGARE01`). Pass it resolvers for the kinds of asset you use.
- `PortrayalCatalogueManager` manages the portrayal catalogues for several
  product specifications. `SetPath` and `SetSource` set where a product's
  catalogue comes from. `SetSource(spec, () => source)` registers a catalogue
  that is opened only when first requested, for catalogues that may never be
  needed, such as older bundled editions.
  - It implements `ICatalogueProvider<PortrayalCatalogueProvider>`, including
    `GetCatalogueHashAsync(spec)`. That returns a lowercase hexadecimal
    SHA-256 over the catalogue XML and the bytes of every asset it declares:
    rule files, symbols, line styles, area fills, colour profiles, pixmaps and
    style sheets. Use it as a cache-invalidation key.
  - The hash is computed once per product, when first requested, and cleared
    by `SetPath` and `SetSource`. A failure (`null`) isn't cached, so the next
    call tries again.
  - `SetPath` and `SetSource` then raise `CataloguesChanged` with the
    product's `SpecRef`, so a cache keyed on the catalogue can drop its entry.
    A handler already sees the new catalogue and its new hash.
  - `GetEffectiveCatalogueAsync(spec)` (and the blocking
    `GetEffectiveCatalogue`) returns the `EffectivePortrayalCatalogue` the
    product is drawn with: `Upstream` is the provider's document, `Document`
    the one after the catalogue overlay of the portrayal workarounds that apply
    (the same `VectorPortrayalCatalogue.Document` a dataset processor draws
    with), `Workarounds` the matched set, and `AddedViewingGroups` the groups
    the overlay declares that upstream doesn't, each with the ids of the
    workarounds that add it. List viewing groups, layers and display modes
    from `Document`. The manager builds it with the
    `EffectivePortrayalCatalogueResolver` passed to its constructor
    (`ProductRegistry.ResolveEffectiveCatalogueAsync` in
    `EncDotNet.S100.Datasets.Pipelines`), once per product, and drops it with
    the provider. Without a resolver, `Document` is `Upstream`.

## Chart themes (non-invasive portrayal overlays)

The `EncDotNet.S100.Portrayals.Themes` namespace applies alternative visual
themes as an `IAssetSource` wrapper over any upstream S-101 Portrayal Catalogue
(2.0.0, 2.1.0, or future editions) without modifying bundled upstream assets:

- `PaperChartPortrayalOverlay.Create(upstream)` wraps an S-101 catalogue with
  an IHO S-4 / INT 1 paper-chart portrayal: non-destructive `colorProfile.xml`
  patching for Day, Dusk and Night palettes (preserving any unknown future
  tokens), four stable CSP overrides (`SEABED01`, `DEPARE03`, `DEPCNT03`,
  `UDWHAZ05`), guarded surgical patches on `main.lua` (IHO S-4 B-562
  hydrographic italic typography and B-142 magenta regulatory annotations,
  leaving land and fixed-structure names upright), `LightAllAround.lua`,
  `LightSectored.lua` (INT 1 P41 print-weight sector arcs and dashed limit
  legs), `QUALIN02.lua`, `SLCONS04.lua`, `SeparationZoneOrLine.lua`,
  `TrafficSeparationSchemeBoundary.lua`, `BuiltUpArea.lua`,
  `AnchorageArea.lua`, `CautionArea.lua` and `RESARE04.lua`, INT 1 SVGs for
  solid-magenta teardrop light flares (`LITDEF11`/`LIGHTS11`–`14`), smooth
  wavy magenta submarine cables (`EMCBLSU1`), beaded dash-dot submarine
  pipelines and pipeline area motifs (`PIPSOL05`/`PIPSOL06`,
  `EMPIPSL1`/`EMPIPSL2`, `EMPIPAR1`/`EMPIPAR2`) and translucent
  screened-magenta TSS direction arrows (`TSSLPT51`), suppression of ECDIS `[i]`
  pick-report flags, and automatic print-weight stroke scaling across inherited
  SVGs, `LineStyles/*.xml` and `AreaFills/*.xml` pens (plus italic slant on
  sounding/contour numeral SVGs and INT 1 I10 reduced-scale subscript fractional
  sounding tenths on `SOUNDS50`–`59` and `SOUNDG50`–`59` while keeping
  low-accuracy sounding rings circular).
- `ChartThemeOverlay.Apply(upstream, theme)` wraps `upstream` when `theme` is
  `ChartTheme.PaperChart` and returns `upstream` unchanged for
  `ChartTheme.Ecdis`.

## Code-defined portrayal

Some products have no portrayal catalogue: S-104 Ed 2.0.0 defines no
symbology, and weather grids and CAP warnings aren't S-100 products. The
`EncDotNet.S100.Portrayals.Application` namespace holds the pieces for drawing
them in code, producing the same drawing instructions, palettes and symbols a
catalogue does:

- `ApplicationPalette` holds named colour tokens, each with a Day, Dusk and
  Night value (`PaletteColors`). `GetColorPalette(palette)` returns the
  `ColorPalette` that instruction colour tokens and SVG palette classes
  resolve against.
- `SymbolSet` reads S-100 SVG symbols from a project's embedded resources.
  Its `Provider` is the `Func<string, string?>` symbol provider a sub-layer
  takes.
- `InstructionBuilder` builds point-symbol, text, simple line, complex line
  (`ComplexLine`), solid area and pattern area (`AreaPattern`, such as
  hatching) `DrawingInstruction`s, stamping its viewing group, drawing
  priority, display plane and scale limits on each. `PointAt` and `Path`
  build a symbol at a given position and a line along given coordinates
  (S-100 Part 9 augmented geometry), which draw and pick as the feature they
  name, such as a vessel's course vector. `TextInstructionStyle` describes a
  label's font, colours, halo and offset.
- `ComplexLineStyle` describes a line style with symbols repeated along the
  line: a pen (solid or dashed), the symbols placed in turn every
  `SymbolSpacing` millimetres from `SymbolStart`, and the `Side` they go on,
  optionally alternating (`AlternateSides`). Sizes are millimetres on the
  display, so the spacing on screen is the same at every scale. A symbol is
  drawn with its pivot on the line and its x axis along it, so draw it above
  its x axis for the left side; the right side turns it through 180°.
- `LineStyleSet` serves `ComplexLineStyle`s by name. Its `Provider` is the
  `Func<string, LineStyle?>` line style provider a portrayal result takes.
- `LegendBuilder` builds the rows of a sub-layer's legend (`LegendEntry`) for
  one palette, from the same tokens, symbols and line styles the portrayal
  draws with: colour swatches, outlined areas, point symbols and line
  samples. A viewer shows them under the sub-layer's layer stack entry
  (`VectorSubLayer.Legend`, `CoverageSubLayerBase.Legend`). Pass a
  `LocalizableText` as the label for a row that can be translated.
- `IDynamicFeaturePortrayal` is a code-defined portrayal of a dynamic
  feature source's features: drawing instructions (feature reference = the
  feature id), with the palette and symbols they resolve against. The NDBC
  station-model glyph (`EncDotNet.S100.DynamicSources.Ndbc`) is one; the
  Mapsui renderer is `PortrayedDynamicFeatureRenderer`. `GetPickArea` says
  which part of the screen a glyph covers (`DynamicFeaturePickArea`), so a
  click anywhere on it picks the feature. Without one, only a click close to
  the feature's position does.
- `VesselPortrayal` is the vessel symbology, for own-ship
  (`VesselPortrayal.OwnShip`) and AIS targets (`VesselPortrayal.Ais`,
  coloured by ship type class): a course vector with an arrowhead and a tick
  across it at each time interval, the past track, and either a disc or,
  while the hull is at least 22 px long on screen, the true-scale outline
  from `DynamicFeature.VesselGeometry` (`DynamicVesselGeometry.Outline`), on
  a halo, with a cross at the antenna. The outline and disc switch by scale denominator, so
  the switch is the same at every latitude, and the outline is drawn as a
  line, as S-52 draws it. The vector and outline are solid while reports
  keep coming, and dashed when the position is an estimate: the target is
  `Coasting` or `Lost`, or `isPrediction` says the map's time is ahead of now.
  A pinned target that has gone `Silent` draws a muted dashed outline or disc
  with no course vector and a compact last-known age label.
  Own-ship is orange (the S-52 orange by day, dimmed at night), with a white
  halo by day and a dark one at dusk and night under its outline and disc. An
  alerting target (`isDangerous`) keeps its colour
  and gets a ring, its name or MMSI, the predicted distance and time, and a
  labelled link between the two predicted positions. A vessel the host marks
  gets a ring in the mark's colour and the mark's label after its name.
  Two vessels that pass close to each other both get a ring and a name, and
  one of them the labelled link: red, or grey when the pair is subdued.
- `VesselPortrayalOptions` sets the length of the course vectors (six minutes
  by default, zero for none), the time between their ticks
  (`CourseVectorTickInterval`: by default the shortest of 1, 2, 5, 10, 15, 30
  or 60 minutes that puts at most ten on a vector, zero for none), which vessels have a past track
  (`VesselPastTracks`, plus `ExtraTrackFeatureIds` to keep trails on for
  additional targets such as fleet members in `SelectedAndAlerts` mode),
  optional background-traffic dimming (`Emphasize`, dimming non-matching
  non-alert targets and suppressing their non-alert labels), the clock a silent
  vessel's age is taken at (`Time`), the alert texts
  (`VesselAlertText`) and the marked
  vessels (`Marks`, a `VesselMarkProvider` that returns a `VesselMark`: one
  of the `VesselMarkColour` values, none of which is the alert red or amber,
  and a short label). `VesselPortrayal.MarkColourToken` names a mark colour's
  palette token, so a host can show the same colour elsewhere. `Approaches`
  returns a vessel's `VesselApproach`es with other vessels; while one is
  selected, the vessel's course vector ends at the closest approach.
  `VesselPortrayal.With` returns a portrayal with other options. A vector
  always reaches where the vessel will be after the whole time, however fast
  it is.
- `ApplicationContentScope.For(style, version)` is the style's part of the
  tile disk-cache content scope: the style name and version plus the toolkit
  assembly's version. A code-defined style has no catalogue files to hash, so
  bump its version when its symbols or colours change.

```csharp
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Portrayals.Application;

var palette = new ApplicationPalette("Weather", new Dictionary<string, PaletteColors>
{
    ["WXINK"] = PaletteColors.FromHex(day: "#0F5E73", dusk: "#9FD3DE", night: "#3E7C88"),
});
var symbols = new SymbolSet(typeof(MyStyle).Assembly, "My.Product.Symbols");
var stations = new InstructionBuilder { ViewingGroup = 31050, DrawingPriority = 15 };

var instruction = stations.Point("station:42", "WXSTATION");
ColorPalette night = palette.GetColorPalette(PaletteType.Night);
string scope = ApplicationContentScope.For("Weather", version: 1);

// A line with a triangle every 9 mm on its left, starting 4 mm in.
var cold = new ComplexLineStyle
{
    Name = "WXCOLD",
    ColorToken = "WXINK",
    Width = 0.7,
    Symbols = ["WXTRIANGLE"],
};
var lineStyles = new LineStyleSet([cold]);
var front = stations.ComplexLine("front:7", cold.Name);

// The matching legend row, in the Night palette.
var legend = new LegendBuilder(palette, PaletteType.Night, symbols.Provider);
LegendEntry row = legend.Line(cold, "Cold front");
```

Pass `symbols.Provider` and `lineStyles.Provider` as the portrayal result's
`SymbolProvider` and `LineStyleProvider`, and set the sub-layer's `Legend`
again whenever the palette changes.

`S104CoverageStyle` in
[`EncDotNet.S100.Datasets.S104`](../EncDotNet.S100.Datasets.S104/README.md#portrayal)
is built this way.

## See also

- [Custom catalogues and validation](../../docs/catalogues-and-validation.md):
  use your own portrayal catalogue with the facade.
- [`EncDotNet.S100.Specifications`](../EncDotNet.S100.Specifications/README.md):
  the official catalogues bundled with the library.
