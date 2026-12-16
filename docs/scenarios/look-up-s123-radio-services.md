# Look up radio services in S-123

This guide opens an S-123 Marine Radio Services dataset in SoundCharts and
shows how to read a radio station's or service area's frequencies, schedules
and contacts, then how to read the same information in code.

## Prerequisites

- SoundCharts. See [Getting started](../getting-started.md#desktop-app).
- An S-123 Edition 2.0.0 dataset (`.gml`). The repository includes synthetic
  test files in
  [`tests/datasets/S123/`](https://github.com/philliphoff/EncDotNet.S100/tree/main/tests/datasets/S123);
  `radio_services.gml` holds every S-123 feature type.

## Steps

1. Choose **File** > **Open Dataset...** and select the `.gml` file, or drag
   it onto the window.
2. Select the **Display Settings** button at the top right of the map and,
   under **Display base**, choose **Other** or **All**. The S-123 portrayal
   catalogue puts everything it draws in viewing groups of the Other
   category, so the **Standard** display shows nothing. Radio stations then
   appear as a radio mast symbol with their sector limits, and service areas
   (NAVAREA, METAREA, NAVTEX and GMDSS sea areas, search and rescue regions)
   as dashed brown outlines with their names.
3. Turn on pick mode: press <kbd>I</kbd>, select the **Pick mode** button at
   the top right of the map, or choose **View** > **Appearance** >
   **Pick Mode**.
4. Click a radio station or a service area. The **OBJECT INFORMATION** panel
   shows a **RADIO** card with up to three groups:
   - **Frequencies and channels**: each frequency in kHz or MHz with its
     channel, band, radio services, class of emission and hours of watch.
   - **Schedules**: service hours by day of the week, broadcast times and
     hours of watch.
   - **Contacts**: the station's call sign and MMSI, and the contacts of the
     coast radio station, rescue coordination centre or authority it
     references, with telephone numbers, e-mail addresses and web links.

   The feature's own attributes follow the card. A feature that references no
   radio information, such as a data coverage area, has no card.

## Result

You can see the radio stations and service areas on the map and read each
one's radio information in the panel.

## If nothing appears

Check the display category (step 2). If the map is still empty, check which product the file was detected as:

```bash
s100 info path/to/radio.gml
```

The **Specification** row should show `S-123`. A file in the old
`http://www.iho.int/S123/gml/1.0` namespace that declares another product in
its `productIdentifier` (the official S-122 sample does) is opened as that
product.

## Validate from the command line

```bash
s100 validate path/to/radio.gml
```

The rules are listed in the
[Datasets.S123 README](../../src/EncDotNet.S100.Datasets.S123/README.md#validate).

## Read radio services in code

Open the dataset, project it into the typed model and ask for a feature's
radio information:

```csharp
using EncDotNet.S100.Datasets.S123;
using EncDotNet.S100.Datasets.S123.DataModel;

var dataset = S123Dataset.Open("radio_services.gml");
var typed = S123RadioServicesDataset.From(dataset, out _);

foreach (var station in typed.RadioStations)
{
    var radio = typed.RadioInformationFor(station.Id);
    if (radio is null)
        continue;

    Console.WriteLine(station.Name);
    foreach (var transmission in radio.Transmissions)
        foreach (var channel in transmission.Channels)
            Console.WriteLine($"  {transmission.Name}: channels {string.Join(", ", channel.Channels)}");
    foreach (var contact in radio.Contacts)
        Console.WriteLine($"  Contact: {contact.DisplayName}");
}
```

For the typed records and the rules for gathering radio information, see the
[Datasets.S123 README](../../src/EncDotNet.S100.Datasets.S123/README.md).
