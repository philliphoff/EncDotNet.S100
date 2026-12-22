# EncDotNet.S100.Datasets.S123

`EncDotNet.S100.Datasets.S123` reads IHO S-123 Marine Radio Services
Edition 2.0.0 datasets: GML files (S-100 Part 10b) that describe radio
stations, NAVAREAs, METAREAs, NAVTEX and GMDSS sea areas, search and rescue
regions, and the frequencies, broadcast times, service hours and contacts of
their radio services. It parses a dataset, projects it into a typed model,
gathers the radio information of each station or area, and validates it.
Reference it when you need typed access to S-123 data or its validation rules.
To open and render any product, including S-123, use the
[`EncDotNet.S100`](../EncDotNet.S100/README.md) package, which includes this
one.

## Install

```bash
dotnet add package EncDotNet.S100.Datasets.S123
```

## Read a dataset

Open the dataset from a path or a stream, then read its features:

```csharp
using EncDotNet.S100.Datasets.S123;

var dataset = S123Dataset.Open("path/to/dataset.gml");

foreach (var feature in dataset.Features)
    Console.WriteLine($"{feature.FeatureType}: {feature.Id}");
```

For typed access, project it into the typed model and ask for a station's
radio information:

```csharp
using EncDotNet.S100.Datasets.S123.DataModel;

var typed = S123RadioServicesDataset.From(dataset, out var diagnostics);

foreach (var station in typed.RadioStations)
{
    Console.WriteLine($"{station.Name} {string.Join(", ", station.CallSigns)}");

    var radio = typed.RadioInformationFor(station.Id);
    foreach (var transmission in radio?.Transmissions ?? [])
        foreach (var channel in transmission.Channels)
            foreach (var pair in channel.FrequencyPairs)
                Console.WriteLine($"  {string.Join("/", channel.Channels)} {pair.ShoreStationTransmitsHz} Hz");
}
```

## Main types

| Type | Description |
|---|---|
| `S123Dataset` | The parsed dataset: features and information types, the declared product identifier and edition, title and axis order. `Open` takes a path or a stream. `ReadMetadata` returns the declared product specification and the WGS 84 extent without running portrayal. |
| `S123Feature` | A feature with geometry, attributes (`S100AttributeSet`) and xlink references (`GmlReference`). |
| `S123InformationType` | An information type with attributes and xlink references. |
| `S123FeatureTypes`, `S123InformationTypes` | The type codes of the S-123 Feature Catalogue Edition 2.0.0. |
| `S123RadioServicesDataset` | The typed model, in the `DataModel` namespace. See [Typed data model](#typed-data-model). |
| `S123RadioInformation` | The radio information of one feature. See [Radio information](#radio-information). |
| `S123RadioServicesRules` | The validation rule set. See [Validate](#validate). |
| `S123PortrayalWorkarounds` | The portrayal workarounds of the bundled catalogue. See [Portrayal](#portrayal). |

## Reading rules

- Features and information types share one `<S123:members>` container
  (S-123 PS §4.2; S-100 Part 10b). `<member>` and `<imember>` wrappers are
  read too.
- Every element in an application-schema namespace inside a member container
  is an object. Information types are told apart by the closed set in
  `S123InformationTypes`; everything else is a feature, so unknown feature
  types are kept.
- Positions are latitude, longitude in WGS 84 (S-123 PS §4.5, §7.2). The axis
  order is checked once per dataset against `gml:boundedBy`.

## Typed data model

`S123RadioServicesDataset.From` projects an `S123Dataset` into typed records
and resolves every information association. It throws only when the dataset
has no features and no information types.

| Typed record | Source types | Notes |
|---|---|---|
| `S123RadioStation` | `RadioStation` | `Position`, `Categories`, `CallSigns`, `MmsiCodes`, `HoursOfWatch`, `EstimatedRangeNauticalMiles`. |
| `S123ServiceArea` | `GMDSSArea`, `METAREA`, `NAVAREA`, `NAVTEXServiceArea`, `RadioServiceArea`, `ConnectivitySubscriptionArea`, `SearchAndRescueRegion`, `WeatherForecastAndWarningArea` | `AreaIdentifier`, `Category`, `TransmitterIdentificationCharacter`, `Nationality`. |
| `S123OtherFeature` | Any other feature type | `IsKnownType` says whether the FC defines it. |
| `S123TransmissionDetails` | `TransmissionDetails` | Radio services, band, class of emission and `S123RadioChannel` entries (channels, frequency pairs in hertz, hours of watch). |
| `S123BroadcastDetails` | `BroadcastDetails` | Content, languages and transmission times. |
| `S123ServiceHours` | `ServiceHours` | Schedules by day of week. |
| `S123ContactDetails` | `ContactDetails` | Call sign, MMSI, channels, telecommunications and online resources. |
| `S123RadioControlCentre` | `RadioControlCentre` | `IsMrcc`, `AcceptsAmver`, `HoursOfWatch`. |
| `S123Authority` | `Authority` | |
| `S123TelemedicalAssistanceService` | `TelemedicalAssistanceService` | |
| `S123OtherInformation` | Any other information type | |

Every record has `Id`, `Code`, `Names` and `Name`, `Attributes` and
`Associations` (`Role`, `TargetId`, `Target`). `Associated(role)` returns the
resolved targets of a role.

### Diagnostics

| Code | Severity | Meaning |
|---|---|---|
| `xlink.unresolved` | Warning | An `xlink:href` target isn't in the dataset. |
| `s123.id.duplicate` | Warning | Two objects share a `gml:id`; the first wins. |

## Radio information

`S123RadioInformation.For(feature)` (or `RadioInformationFor(id)` on the
typed model) follows the feature's information associations, and theirs, up
to `MaxDepth` (3) levels, and collects the transmissions, broadcasts, service
hours, contacts, rescue coordination centres, authorities and telemedical
services it reaches (S-123 PS §4.2.1). It doesn't follow feature
associations. A contact reached through an authority or a rescue centre
records that object as its `Owner`.

The pipeline turns this into a `RadioServiceSection`, which SoundCharts shows
as the radio card in Object Information.

## Validate

```csharp
using EncDotNet.S100.Datasets.S123.Validation;

var report = S123RadioServicesRules.Validate(typed);
```

| Rule | Severity | Checks |
|---|---|---|
| `S123-R-7.5` | Error | Mandatory attributes of the feature catalogue are present (S-123 PS §7.5). |
| `S123-R-4.6` | Error | Each feature uses a geometry primitive its type permits (§4.6). |
| `S123-R-4.6-RING` | Error | Surface rings are closed and have at least four positions (§4.6). |
| `S123-R-7.7` | Error | Every object has a unique `gml:id` (§7.7). |
| `S123-R-FC-ROLE` | Warning | An association role points at an information type the FC allows for it. |
| `S123-R-FC-NAVTEX` | Error | A NAVTEX transmitter identification character is one letter A–Z. |
| `S123-R-FC-MMSI` | Warning | An MMSI has nine digits. |
| `S123-R-7.8` | Warning | The dataset has a `DataCoverage` feature (§7.8). |
| `S123-GML-GEOM-REF` | Error | Every geometry reference resolves. |
| `S158-100-100_nnnn` | Critical, Error or Warning | The generic GML checks of IHO S-158:100 Part 10b, listed in the [Core README](../EncDotNet.S100.Core/README.md#gml-encoding-checks). |

The generic checks replace rules this pack had: `S123-R-4.5` is now
`S158-100-100_0183` and `S123-R-7.7-REF` is now `S158-100-100_0172` and
`S158-100-100_0178`. When the `S123DatasetProcessor` runs the pack, a role that
reaches the wrong type is also `S158-100-100_0176`, if the reference has an
`xlink:title`.

## Portrayal

The bundled S-123 Edition 2.0.0 portrayal catalogue is Lua (S-100 Part 9A).
`S123DatasetProcessor` in `EncDotNet.S100.Datasets.Pipelines` runs it through
the generic GML Lua host. The catalogue's provenance and known defects are in
[`content/S123/README.md`](../EncDotNet.S100.Specifications/content/S123/README.md).

`S123PortrayalWorkarounds` holds the product's portrayal workarounds, which
`PortrayalProfiles.S123` registers:

| Workaround | Hook | What it does |
|---|---|---|
| `s123.viewing-group-layer` (`ViewingGroupLayer`) | H1, overlay of `portrayal_catalogue.xml` | Adds the viewing groups the rules draw in (11, 32, 21010, 31020, 90020, 90021, 90022) to the catalogue's single viewing-group layer, which every display mode lists, so S-123 draws the same in Display Base, Standard, Other and All (S-100 Part 9 §9-11.1.3, §9-13.3.16, §9-13.3.18). Applies while a group the rules emit is in no display mode. Upstream: [iho-ohi/S-123-Product-Specification-Development#45](https://github.com/iho-ohi/S-123-Product-Specification-Development/issues/45). |
