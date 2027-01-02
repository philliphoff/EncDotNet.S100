# SoundCharts

SoundCharts is the desktop viewer for IHO S-100 data. It loads any mix of the
supported products onto one interactive map, aligned in time, and lets you
browse collections of charts, identify features, check validation findings and
plan routes. It runs on macOS (Apple silicon), Windows and Linux, needs no
native HDF5 libraries and uses no commercial S-52 assets. The project is
`EncDotNet.S100.Viewer`; it's built on Avalonia 12 and Mapsui 5 and uses the
EncDotNet.S100 libraries for all product-specific work. The website is
[soundcharts.app](https://soundcharts.app).

This page is the SoundCharts user guide. Notes for people working on the viewer
itself are in [For contributors](#for-contributors) at the end.

## Install

Each [GitHub release](https://github.com/philliphoff/EncDotNet.S100/releases)
has self-contained builds, so you don't need to install .NET:

| Platform | Asset |
|---|---|
| macOS (Apple silicon) | A signed and notarized `.dmg`, and the `.app` as a `.tar.gz` |
| Windows (x64, Arm64) | `.zip` |
| Linux (x64, Arm64) | `.tar.gz` |

For the install steps on each platform, see
[Getting started](../../docs/getting-started.md#desktop-app).

### Nightly builds

Nightly builds of SoundCharts are published from `main` to the
[`nightly` prerelease](https://github.com/philliphoff/EncDotNet.S100/releases/tag/nightly)
when `main` has changed since the last one. Use them to try a fix or feature
before it's released. They're unsupported: they pass CI but get no other
testing, and they can have bugs or unfinished features.

The assets are signed like a release's and keep the same names, so their links
always get the newest nightly: `SoundCharts-nightly.dmg` and
`SoundCharts-nightly-osx-arm64.tar.gz` for macOS,
`SoundCharts-nightly-win-x64.zip` and `SoundCharts-nightly-win-arm64.zip` for
Windows, and `SoundCharts-nightly-linux-x64.tar.gz` and
`SoundCharts-nightly-linux-arm64.tar.gz` for Linux.

- **About** shows a **Nightly build** badge next to the version, such as
  `0.25.2-nightly.20261022`: the next patch release plus the build date.
- A nightly still tells you when a newer stable release ships. It never offers
  another nightly.
- Nightly and stable builds share the same settings, Library and other app
  data, so each reads what the other saved. On macOS they're also the same
  app, so a nightly replaces the installed SoundCharts.
- To go back to a stable build, install the
  [latest release](https://github.com/philliphoff/EncDotNet.S100/releases/latest)
  over the nightly.

### Linux runtime prerequisites

The Linux archives bundle the .NET runtime and SkiaSharp's native
`libSkiaSharp.so`. The bundled Skia is the self-contained build, so Skia itself
doesn't need the system fontconfig or FreeType. The archives don't bundle the
system libraries that the .NET runtime and the Avalonia X11 windowing stack
load from the operating system. Desktop distributions usually have them;
minimal, server and container images usually don't. On Debian or Ubuntu:

```bash
sudo apt-get update
sudo apt-get install -y \
  libicu74 \
  fontconfig fonts-dejavu-core \
  libx11-6 libice6 libsm6 libxext6 libxrender1 libxi6 libxcursor1 libxrandr2 \
  libgl1 libegl1
```

On Debian 12 or older Ubuntu releases, install the matching ICU package
instead of `libicu74`, such as `libicu72` or `libicu70`.

| Group | Packages | Why |
|---|---|---|
| Globalization | `libicu` | .NET needs ICU at startup. Without it, the app stops with `Couldn't find a valid ICU package`. |
| Fonts | `fontconfig` and a font package, such as `fonts-dejavu-core` | Text and labels. Skia loads without fontconfig, but with no fonts installed, labels are blank. |
| Chinese, Japanese and Korean text | `fonts-noto-cjk` | Optional. Without a font that has them, these characters are drawn as empty boxes. Skia looks in `/usr/share/fonts` only. |
| Windowing (X11) | `libx11-6 libice6 libsm6 libxext6 libxrender1 libxi6 libxcursor1 libxrandr2` | Avalonia creates its window through X11. |
| GPU / GL | `libgl1 libegl1` | OpenGL and EGL acceleration. SoundCharts falls back to software rendering if they don't work, but the loader still resolves them. |

You also need a display server: X11, or Wayland through XWayland.
SoundCharts is a GUI application and has no headless mode.

### Run from source

From the repository root, with the .NET SDK installed:

```bash
dotnet run --project src/EncDotNet.S100.Viewer
```

## Supported products

| Standard | Subject | Encoding | Portrayal | Validation rules |
|---|---|---|---|---|
| **S-101** | Electronic Navigational Charts | ISO 8211 | Lua (S-100 Part 9A) | Yes |
| **S-102** | Bathymetric Surfaces | HDF5 | Coverage | Yes |
| **S-104** | Water Level Information | HDF5 | SoundCharts' own: S-104 defines none ([details](../EncDotNet.S100.Datasets.S104/README.md#portrayal)) | Yes |
| **S-111** | Surface Currents | HDF5 | Arrow symbols | Yes |
| **S-122** | Marine Protected Areas | GML | Lua | Yes |
| **S-124** | Navigational Warnings | GML | XSLT | Yes |
| **S-125** | Marine Aids to Navigation | GML | XSLT | Yes |
| **S-127** | Marine Resources and Services | GML | Lua | Yes |
| **S-128** | Catalogue of Nautical Products | GML | XSLT | Yes |
| **S-129** | Under Keel Clearance Management | GML | XSLT | Yes |
| **S-131** | Marine Harbour Infrastructure | GML | Lua | Yes |
| **S-201** | Aids to Navigation Information (IALA) | GML | XSLT | Yes |
| **S-411** | Sea Ice Information | GML | XSLT | Yes |
| **S-412** (draft) | Marine Weather Warnings | GML | XSLT | Yes |
| **S-421** | Route Plans | GML | XSLT | Yes |
| **S-401** (IEHG) | Inland ENC | ISO 8211 | Lua (Part 9A) | No |
| **S-57** (legacy) | Electronic Navigational Charts (Edition 3.1) | ISO 8211 | Through S-101 | Through S-101 |

SoundCharts also reads weather data that isn't S-100 and isn't for navigation,
and draws it with its own styles: GRIB2 and NetCDF-CF forecast grids, CAP and
NWS GeoJSON warnings, NHC tropical cyclone advisories and WPC coded surface
bulletins (`CODSUS`). See [Show weather](#show-weather).

You can load any combination of these at once. Time-varying products are drawn
at the same view time.

## Open data

Use the **File** menu, or drag files and folders onto the window:

- **File** > **Open Dataset...** opens one dataset file.
- **File** > **Open Exchange Set...** opens an exchange-set folder.
- **File** > **Open Exchange Set (ZIP)...** opens a zipped S-100 exchange set.

SoundCharts accepts the following.

| What | How to open it | What loads |
|---|---|---|
| S-100 exchange set | A folder that contains `CATALOG.XML`, or a `.zip` of one | Every dataset the catalogue lists. Some products, such as the JCOMM/IHO S-411 sample sets, spell the file `catalogue.xml`; that works too. |
| S-57 (or S-63) exchange set | A folder that contains `CATALOG.031`, or the `CATALOG.031` file itself | Every base cell the catalogue lists, with each cell's sequential updates (`.001`, `.002` and so on) from the set applied. |
| Folder of ENC cells | A folder of base cells (`.000`) with no `CATALOG.031` or `CATALOG.XML` | Every base cell, detected as S-57 or S-101 one by one, with the update files next to each cell applied. |
| Single dataset | A `.h5` file (S-102, S-104, S-111), a `.gml` file (any GML product) or a `.000` cell (S-101 or S-57) | The dataset. A `.000` cell also picks up the `.001`, `.002` and later updates next to it. |
| Weather file | A GRIB2 file (with or without an extension), a NetCDF `.nc` file, a CAP alert or Atom feed, NWS alerts GeoJSON, a WPC coded surface bulletin, or an NHC advisory's forecast `.zip` | The forecast, warnings, analysis or storm. Choose the **Weather Data (GRIB2, NetCDF, CAP, CODSUS)** file type, or **All files** for a file with no extension. |
| GRIB2 run folder | A folder of one model run's GRIB2 files, one per forecast hour | One dataset with every forecast hour. |

Zipped S-57 exchange sets aren't supported. This matches the `s100 validate`
command, which also reads S-57 exchange sets from a folder.

An S-57 or S-100 exchange set shows a signature and integrity badge on its row
in the **Datasets** panel.

If you drop a folder that isn't an exchange set or a folder of cells, such as a
folder that holds many exchange sets, the **Add to Library** dialog opens
instead. See [Browse collections in the Library](#browse-collections-in-the-library).

When you open a folder of cells, SoundCharts frames the map on the folder
before the cells finish loading. It reads each S-101 cell's extent once and
caches it, so later opens don't read the cells again. S-57 cells have no quick
way to read their extent, so the map frames them when they load.

### Protected exchange sets

A protected exchange set's datasets are encrypted under S-100 Part 15. To open
one, SoundCharts needs a system ID and a permit made for that system. Set up both
in **Settings** > **Keys & certificates** > **Protected data**.

**To add your system:**

1. Select **Add system…**.
2. Enter the system's **Hardware ID**, 32 hexadecimal digits. If you have its
   **User permit** too, enter it, so that SoundCharts can tell which permits are
   for this system. If you have only the user permit and the manufacturer's key,
   select **User permit and manufacturer key** instead.
3. Enter a name, then select **Add system**.

SoundCharts can't create a system ID: chart suppliers accept only IDs from
manufacturers registered with the scheme administrator. It keeps the hardware ID
in Windows Credential Manager, the macOS Keychain or the Linux Secret Service, and
doesn't show it again. It doesn't keep the manufacturer key.

**To add a permit:**

1. Keep the supplier's `PERMIT.XML` and `PERMIT.SIGN` in the same folder.
2. Select **Add permit…** and choose either file, or drop one on the map.
3. Check who issued the permit and what it opens, then select **Add permit**.

You don't need to add a permit that's beside an exchange set's `CATALOG.XML`.
SoundCharts uses it for that exchange set.

A permit works only when its signature is intact and it's signed under a scheme
administrator that's on in the **Scheme administrators** tab. The IHO's is on by
default. An expired permit still opens the datasets issued before it expired.

Then open the exchange set as usual, from the **File** menu or the **Library**.
A dataset that can't be opened, for example because its permit is for another
edition, is left out. A notification says why and, when you can fix it, has a
button that takes you there, such as **Add permit…**. Under the message is an
[error code](../../docs/error-codes.md), such as `SND2102`, with a **Help** link
that opens a page about it. The rest of the exchange
set opens. To see later what's closed and why, select the exchange set in the
**Datasets** panel and read **Protection**.

After you add a system or a permit, or turn on a scheme administrator, a
notification offers **Open again** for each exchange set with closed datasets
that may open now. SoundCharts doesn't open them until you select it.

When you open an exchange set with a permit that expires within 30 days, a
notification says so, once for each permit until you restart SoundCharts.

On a computer without a secret store, such as a Linux machine without a Secret
Service, set the hardware ID for one run in the `S100_HARDWARE_ID` environment
variable. Keep the ID in a file that only you can read, so that it doesn't end up
in your command history:

```bash
S100_HARDWARE_ID="$(cat hardware-id.txt)" dotnet run --project src/EncDotNet.S100.Viewer
```

SoundCharts decrypts datasets in memory. It doesn't write them, or drawings made
from them, to its disk caches, so they take as long to draw each time you open
them. A picture or file that you export still holds what it shows.

### S-57 cells

SoundCharts detects S-57 base cells from their ISO 8211 header and translates
them to the S-101 model, so they're drawn by the S-101 portrayal. This is a
best-effort translation, not an S-52 implementation. For details, see
[S-57 to S-101 translation](../../docs/s57-to-s101.md).

### Large exchange sets

When an S-57 exchange set has more than 50 cells, SoundCharts doesn't read
every cell when you open it:

- Every cell is listed in the **Datasets** panel straight away, dimmed, and
  its footprint is outlined on the map.
- A cell is read and drawn when it comes into view at a scale that suits its
  usage band.
- Cells that leave the view are unloaded, least recently used first, once a
  memory budget is reached.
- **Check route** also reads the cells along the route, wherever the map is, so
  its findings cover the whole route. A long route takes a moment the first
  time. A finding names any cells that couldn't be read.

This keeps the window responsive and bounds memory use however large the set
is.

The list of cells in a set's `CATALOG.031` is cached between sessions. When
you open the same set again, SoundCharts uses the cached list and doesn't parse
the catalogue. If the catalogue file changes (its modified time or size), the
cache entry is replaced. Cell contents are always read from disk, so the cache
never shows out-of-date chart data.

### Reopen recent files

**File** > **Open Recent** lists the last 10 datasets and exchange sets you
opened, including folders and ZIPs. A dropped `CATALOG.031` is remembered as
its folder. An exchange set reopens with the same progress display as a new
open, and entries that no longer exist on disk are skipped. **Clear Recently
Opened** empties the list.

## Browse collections in the Library

The **Library** panel keeps *collections* of exchange sets and datasets, such
as all the ENCs for one region or a folder of trial data. Adding a source to a
collection indexes what it contains without loading anything: product, name
and title, edition and update, issue date, usage band and coverage. The index
is cached, so the Library is ready at the next start and refreshes in the
background. A source that hasn't changed costs only a quick check.

Local sources are referenced where they are. SoundCharts never copies them,
and removing a collection never deletes data.

For the design, see
[Dataset collections](../../docs/design/dataset-collections.md).

### Add a source

Choose **Add** in the **Library** panel, choose **File** > **Add to Library**,
or drop a folder, `.zip`, `CATALOG` file or collection manifest onto the
panel. The menu groups sources by where the data is.

**On this computer:**

- **Folder…** scans a folder recursively for S-100 (`CATALOG.XML`) and S-57
  (`CATALOG.031`) exchange sets, zipped exchange sets and loose datasets.
- **Exchange set or ZIP…** adds one exchange set.
- **S-128 catalogue…** adds an S-128 Catalogue of Nautical Products.
- **Collection manifest…** adds named groups of local folders from a
  `.s100collection.json` file. See
  [Local collection manifests](../../docs/local-collection-manifest.md).

**Online:** **Browse online sources…** opens the **Add online source**
wizard. See [Add an online source](#add-an-online-source).

**Another computer:** **Connect to a shared feed…** adds datasets served by
`s100` on another computer. See [Shared feeds](#shared-feeds).

### Add an online source

The **Add online source** wizard has three steps, or four for a SECOM service
(see [SECOM services](#secom-services)). The step header shows what you chose
in each step you've completed. **Back** and the step header go back without
losing your choices, and each catalogue is read only once. On the first step
the footer repeats your selection.

1. **Source**: choose from a curated directory, grouped by region. Search
   by name, provider or country. The directory includes NOAA ENC; USACE Inland
   ENC rivers and buoy overlay; NOAA S-102 bathymetry and S-104 and S-111
   forecasts; S-124 navigational warnings from Canada over SECOM; community
   inland ENC lists for Europe and Brazil; and weather services (see
   [Weather services](#weather-services)). The chosen catalogue shows
   chips for what it provides (**Coverage outlines**, **Bounding boxes** or
   **No coverage until downloaded**; editions; sizes), its URL and a link to
   its terms.
2. **What to include**: choose **Everything** or **Only what I select**. You
   can select NOAA ENC cells by state, Coast Guard district or region; USACE
   cells by river; and community list entries by download, with a filter box.
   Cell counts and download sizes show where the catalogue gives them. Your
   selections are kept if you switch to **Everything** or to another catalogue
   and back. The catalogue's date is shown, and flagged when it's over a year
   old.
3. **Add to**: add to a **New collection** or an **Existing collection**. A
   new collection's name follows your selection until you type your own. The
   step reviews what's added, what the map shows and whether new editions are
   detected.

To add a catalogue that isn't in the directory, choose **Add a catalogue by
URL**, paste the URL and choose **Check & add**. SoundCharts reads the start of
the document and recognizes NOAA ENC, USACE Inland ENC and chartcatalogs lists
by their root element, and [S-100 feeds](../../docs/s100-feed-format.md) by
their `format` property. The catalogue is listed under **Custom**, saved in
`catalogues.json` next to `collections.json`, and you can remove it again.

#### SECOM services

SoundCharts reads S-100 data from SECOM (IEC 63173-2) services:

- **Show SECOM services from the MCP service registry** lists the S-100 data
  services in the MCP service registry by product. Provisional registrations
  carry a **Pilot** chip.
- You can also paste a service endpoint, such as
  `https://s124.ccg-gcc.gc.ca/api/secom`. A URL that answers the SECOM
  `Capability` request is recognized.

When you choose a service, SoundCharts checks whether it can read it, for
example **Readable without a certificate**, **Readable with your
certificate**, **Needs a certificate**, **Needs a signed request**, **Server
certificate not trusted** or **Not reachable**, with the reason. A service
that needs a certificate or a signed request uses your MCP identity; see
[Keys and certificates](#keys-and-certificates).

**What to include** lists the service's products with object counts. A service
with more than 5,000 objects is cut off with a warning. Objects have no
outline until they're downloaded. Each downloaded object's signature is
checked, and the result shows in its details.

- **Keep a copy of every object, synced on each refresh** downloads every
  object and deletes copies the service no longer lists or has cancelled. It's
  on by default when the selection is under 100 MB. The source's status line
  shows "Synced N of M" and the time, or why it couldn't sync. A copy that's
  open in the **Datasets** panel is kept until you close it.
- **Only objects in the current map view** narrows the source to the map view
  at the time you tick it, and the counts update. Use it for large services.

#### NOAA forecasts

The NOAA S-104 and S-111 catalogues list forecast models. In the wizard you
choose the **Models** and how to **Download as**: **Tiles**, which use the
S-102 grid and can load as you pan, or **One file per model**, which covers the
model's whole water body. Forecast sources show their runs; **Check for new
runs** (or **Refresh**) looks for a newer run, and **Update** downloads it and
replaces the run you have. Runs past their forecast window are tagged
**Expired**.

#### Weather services

The directory's **Worldwide** and **United States** groups list weather
services. They aren't S-100 data and aren't for navigation:

- **GFS-Wave wave forecast** and **GFS wind and pressure** from the NOMADS
  GRIB filter, cut to the map view when you open the wizard. The GFS source
  also offers visibility, air and surface temperature, precipitation,
  thunderstorm risk (CAPE) and cloud cover.
- The same two models from NOAA's GFS bucket on AWS, for the whole globe. Only
  the chosen parameters are read from each forecast hour's file, by byte range.
- **NWS marine weather alerts** in force for the marine zones in the map view,
  from `api.weather.gov`.
- **Tropical cyclones — NHC**: the latest advisory of every storm NHC is
  issuing advisories for.
- **Surface analysis — WPC**: the latest coded surface analysis and forecast
  bulletins.
- **WAVEWATCH III global waves** from NOAA's ERDDAP, as a NetCDF subset of the
  map view.
- **Sea surface temperature — NOAA ERDDAP**: the latest daily analysis for the
  map view.
- **Surface currents, altimetry — NOAA AOML ERDDAP** and **Surface currents,
  HF radar — NOAA ERDDAP**: the latest analysed and observed currents.
- **Surface currents, forecast — HYCOM**: the HYCOM global current forecast,
  from its subset service.

[Get the data](../../docs/weather.md#get-the-data) describes each source.

In **What to include**, the **Parameters** (or **Datasets**) and **Forecast
days** tabs start with the service's defaults ticked, and the step shows the
latest run and the area. Each refresh lists the latest run as one item, which
downloads as one file: the forecast hours appended into one GRIB2 file, the
NetCDF subset, or the alerts as GeoJSON. A newer run replaces the one you have.

A run more than 12 hours old is tagged **Stale**. Its details offer **Load
latest run**, which checks the source again, downloads its newest run and
loads it. **Pin this run** keeps the downloaded run when a newer one is
downloaded. The pinned run is listed beside the latest and tagged **Pinned**,
and **Unpin this run** deletes it.

Each item's details show the source's credit, such as "NOAA/NCEP GFS-Wave
(WAVEWATCH III) · Public domain". The credit follows the loaded dataset into
the **Datasets** panel and its pick reports.

A local folder that holds one model run as several GRIB2 files (one per
forecast hour, as NOMADS and AWS publish them) is listed and loads as one
dataset.

### Browse the tree

The tree lists collections and their sources:

- Each node shows a short tag for its kind and its dataset count. The tags are
  `DIR` (folder), `ZIP`, `JSON` (collection manifest), `WEB` (online
  catalogue), `AWS` (a catalogue on AWS Open Data), `LIST` (community list),
  `FEED` (shared feed), `SECOM` and `S-128`.
- A second status line appears only when there's something to say: indexing,
  a download in progress, problems, a shared feed's reachability, or the
  **Session** collection's pin hint.
- **Rename…**, **Refresh**, **Copy URL** and **Remove from library** are in
  the node's context menu and in the **More actions** (···) menu.
- **Show on map** (in a source's or collection's context menu) keeps its local
  datasets loading as you pan. It follows the source: datasets the source gains
  open after each refresh, and ones it loses close. It's remembered across
  restarts, and synced SECOM services have it on by default. All of a source's
  datasets share one row in the **Datasets** panel, however many folders they
  come from.
- **Keep downloaded** (in an online source's context menu, or **Keep
  everything downloaded and current, on each refresh** when you add it)
  downloads what the source lists after every refresh: missing items, newer
  editions and updates, and a forecast's latest run. At most 100 MB downloads
  at a time; beyond that, the status line says how much is needed. Datasets
  you downloaded yourself are never deleted. Only SECOM services also remove
  objects they no longer list.

S-128 datasets you load appear in a temporary **Session (loaded S-128)**
collection. **Keep in library** makes one permanent.

### Find datasets in the list

The list below the tree shows the selected node's datasets:

- **Filter box**: filter by name, title or product. The count shows inside the
  box. To include cancelled datasets, choose **Include cancelled** from its
  filter menu.
- **State segments**: narrow the list to **Local**, **Online** or **Updates**,
  each with its count.
- **Availability**: each row starts with a short line drawn the same way as
  the dataset's outline on the map, so the list is also the map's legend.

  | Line | State | Meaning |
  |---|---|---|
  | Solid green | **Local** | On disk |
  | Dashed blue | **Online** | Can be downloaded |
  | Dotted grey | **Listed** | Known only from a catalogue |
  | Dashed red | **Missing** | The file has moved |

- **Tags** after the name: a newer edition online ("Ed 46 available"),
  **Loaded**, **On pan**, **Queued**, **Failed · retry** (select it to retry),
  and **Package** or **Unpacked** for community list entries.
- **Details pane**: groups the metadata under **Product**, **Coverage** and
  **Source**. Its **Download**, **Zoom to** and **Load** (or **Load after
  download**) buttons are in the order you'd use them. Select a shortened
  download link to copy the full link.

### See coverage on the map

While the **Library** panel is showing, the listed datasets' coverage is
outlined on the map without loading them. The outlines follow the list,
including its filters. The **Show dataset coverage on the map** toggle turns
them off.

- Outlines use the line styles in the table above. The selected dataset is
  drawn in the accent color with a light fill.
- ENC cells show in a two-band window: the usage band that suits the current
  scale, plus the next finer one. You see what zooming in will reveal, without
  coarse cells piling up.
- Point-sized items, such as most S-124 warnings, show as small rings that
  you can select.
- Coverage near the antimeridian, such as the Aleutians and the western
  Pacific, is drawn on the correct side of ±180°.

To find every Library dataset that covers a spot, select the map outside
**Pick Mode**. A banner says how many there are, for example "3 datasets cover
this point · 1 / 3". The most detailed one is selected, and **Next ›** (or
selecting the spot again) steps through the others. **Zoom to** in the details
pane frames a dataset.

### Load datasets from the Library

- Double-click a dataset, or choose **Load** in the details pane, to load it
  now.
- **On pan** in the bar under the list registers every listed local dataset to
  load as it comes into view, for example a whole collection, or everything
  under a spot you selected.

Loading from the Library uses the same on-demand loading as
[large exchange sets](#large-exchange-sets). S-57 cells load according to
their usage band, and S-100 datasets according to their coarsest display
scale. Datasets from one exchange set share one header in the **Datasets**
panel, and reuse it if the set is already open. Online, missing and
catalogue-only items are skipped.

### Download datasets

You can download from NOAA, USACE, community lists, shared feeds and SECOM
services:

- **One dataset**: choose **Download** in the details pane. **Load after
  download** also loads it.
- **Many at once**: the bar under the list says what it acts on, for example
  "6 to download · 16.4 MB" and "Filtered set · 2 already local".
  **Download 6** downloads them, at most three at a time.
- **Progress** shows in the bar, in each downloading row (with **Cancel**), on
  the tree node and in a notification. **Cancel** in the bar stops the batch.
- A failed or interrupted download never replaces a good copy.
- A downloaded dataset is **Local** and loads like any other.
- When the catalogue lists a newer edition or update than you downloaded, the
  row is tagged with it, for example "Ed 46 available", and appears under
  **Updates**. Downloading again replaces your copy.

Downloads go to one managed folder per provider: `downloads/noaa-enc/`,
`downloads/usace-ienc/`, `downloads/community/<list>/<entry>/`,
`downloads/feeds/` and `downloads/secom/`. These aren't caches, so **Clear
caches** keeps them.

#### USACE Inland ENC

The rivers catalogue lists USACE's river cells grouped by river, with cell
counts and sizes, and adds the rivers you choose as a collection. USACE
publishes no coverage polygons, so cells show as bounding boxes. Each cell is
described by its reach and river miles, for example "Pittsburgh, PA →
Allegheny Lock No. 8 (Allegheny, mi 1–46)".

#### Community inland ENC lists

These are CC0 lists maintained by the
[chartcatalogs](https://github.com/chartcatalogs/catalogs) project, one per
authority (Austria, Brazil, EuRIS, France, the Netherlands and others).

- Each entry is a download, which can hold one cell or a whole exchange set.
  The lists give no coverage, editions or sizes, so an entry has no outline
  until it's downloaded.
- Before you download it, an entry is listed by its description and tagged
  **Package**.
- After you download it, the source re-indexes and the entry becomes a group
  tagged **Unpacked**. Its datasets are listed under it with their outlines,
  editions and updates, and a notification says how many it held.
- A cell is tagged **Update available** when the list publishes a newer
  download than the one you have.

#### Shared feeds

A shared feed serves datasets from another computer:

1. On the computer with the data, run:

   ```bash
   s100 feed serve <folder> --host 0.0.0.0
   ```

   `--host 0.0.0.0` lets other computers reach it.

2. In SoundCharts, choose **Add** > **Connect to a shared feed…** and paste the
   URL that the command prints.

The feed is named after the serving computer, and its tree node says whether
that computer is reachable. The access token in the URL is never shown in
full; **Copy URL** copies it. You can choose which products to include (S-57,
S-101, S-102 and so on), with counts and sizes. Datasets show their real
coverage before you download them. Each download goes to its own folder under
`downloads/feeds/` and loads straight away. SoundCharts checks the feed again
at most once a minute, so datasets added on the serving computer appear after
a refresh.

### Where the Library stores data

Collections are stored in `collections.json`, next to `settings.json` (or under
`--data-dir`). Indexes and downloaded catalogues are caches that SoundCharts
can rebuild.

## Manage loaded datasets

The **Datasets** panel has two tabs above an inspector:

- **EXCHANGE SETS** nests each dataset under the exchange set it came from.
  Each exchange-set row shows a member count, the set's signature badge, a
  show/hide toggle for every dataset in the set, and a close button that
  unloads the whole set. Loose files don't appear on this tab.
- **DATASETS** lists every loaded dataset in render order. Each row has a
  visibility toggle and an opacity control. Change the order by dragging, with
  the up and down buttons, or from the context menu (**Bring to front**,
  **Send to back**, **Move up**, **Move down**). The context menu also has
  **Isolate (hide others)**. Toolbar buttons show every dataset, hide every
  dataset, and reset every opacity to 100%.

The inspector shows the selected item. For a dataset, it has **DATASET**,
**LAYERS** and **VALIDATION** tabs. The line under its name says how much it
holds (features, or grid size and number of times), whether it's not for
navigation and, when the chart shows nothing from it, why. For an exchange set,
it shows the set's producer, issue date, dataset count, signature and source
path. You can drag the divider between the tabs and the inspector, and its
position is saved.
The panel opens on **EXCHANGE SETS** unless only loose datasets are loaded.

Double-click a dataset row to load it, if needed, and zoom the map to its
extent. This is the quickest way to find one member of a widely spread
exchange set, including one that's [out of scale](#out-of-scale-outlines).

Some S-111 and S-104 exchange sets contain several variants of the same
product for the same cell. For example, the Rotterdam (NL) S-111 set publishes
the same grid as separate neap and spring, and depth-band, products under one
dataset name. Their arrows would draw on top of each other and look like
several time steps at once. SoundCharts shows the first variant and loads the
others hidden; their rows are dimmed. Turn one on from the list to compare
variants.

## Navigate the map

The map fills the center of the window. Pan and zoom with the mouse wheel,
trackpad or touch. The map toolbar has **Zoom In**, **Zoom Out** and **Zoom to
Extent** buttons, and you can drag the compass rose to rotate the map. A scale
bar at the bottom uses your **Distance Units** setting.

The map is drawn in Web Mercator (EPSG:3857). Coverage grids in UTM
coordinate reference systems, which are common for S-102, are reprojected as
they're drawn.

### Show only the chart

To give the chart the whole window, choose **View** > **Appearance** >
**Chart Only** (⇧⌘F on macOS, Ctrl+Shift+F on Windows and Linux). The
activity bar, side and bottom panels, the Time HUD, the status bar and, on
Windows and Linux, the menu bar are hidden. The map's own controls stay. When
something is time-aware, the map's time stamp stays in place of the Time HUD,
so the chart still says what time it shows.

The panels are hidden, not closed. Asking for one, such as **View** >
**Appearance** > **Timeline**, picking a feature, or following a link to a
panel, shows it without leaving **Chart Only**. To leave, press the shortcut
again or Esc, or select **Show panels** at the top of the map's buttons. Esc
first ends an active map tool, such as **Measure**. The layout you had comes
back, and **Chart Only** isn't remembered between sessions.

To use the whole screen, combine it with full screen: **View** > **Enter Full
Screen** (⌃⌘F) on macOS, or **View** > **Full Screen** (F11) on Windows and
Linux.

### Split the map

Show two maps side by side, each panned and zoomed on its own, with the
**Split map** button in the title bar, its menu, or **View** > **Split Map**
(⌘\ on macOS, Ctrl+\ elsewhere). The new map opens where the map was
looking, showing the same datasets at the same time.

Each map shows its own subset of the loaded datasets, so one map can show
S-57 and the other S-101 over the same harbour. While the map is split, the
eye on each Datasets row, exchange-set header and Layer stack row becomes one
number chip per map: a filled chip means the dataset is shown in that map, and
a half-filled chip on an exchange-set header means some of its cells are.
Click a chip to show or hide the dataset in that map; Alt-click
(Option-click on macOS) shows it in that map only. From the keyboard, the
row's menu has **Show in**, with each map, **Only Map 1** or **Only Map 2**,
and **Every map**. A received route keeps its one eye, which shows or hides it
in every map. Each map's header says how many datasets it shows, such as
**2 of 4 datasets**; click it for that map's checklist, with one row per
exchange set (on, off or mixed) and then the loose datasets, ending with
**Open Datasets**. A dataset hidden in one map stays loaded, and
the other map, route checks and UKC still use it. The Legend and DEPTHS follow
the active map. A pick on a feature that one map hides is drawn there as a
ghost, and Object information says where it's hidden. Opacity, draw order and
the display settings are the same in both maps.

While the map is split, each map has a header with its number, such as
**Map 2**, and a close button; closing either map keeps the other. **Close
other maps** in the button's menu, or the button again, keeps the map you
last used and closes the rest. The map you last pressed, scrolled, zoomed or
used a tool in is the active one: its header is white with an accent line,
and the Legend, the tools and the map keys follow it. The status bar's
position, scale, overscale and DEPTHS describe the map under the pointer, or
the active map when the pointer isn't over a map; a badge such as **Map 2**
says which.

To name a map, such as **S-57** or **Low water**, double-click its name in
the header, or choose **Rename map…** in the **Split map** button's menu to
rename the active map. Type the name and press Enter; Esc keeps the old name,
and an empty name goes back to the number. Names are saved with the split.

Each map is at least 320 pixels wide. When the window is too narrow for
both, the map you aren't using folds to a strip with its number; click the
strip to switch. To fold a map yourself, drag the splitter on past where
the map stops shrinking; it stays a strip until you click it. Object information and the Legend open over the maps while
the map is split. The split and each map's view come back the next time you
start SoundCharts.

Each map has its own time. While the map is split, each header shows it in a
chip: the time, **Live**, or **Live +6 h** for a map following now at an
offset. **LW** or **HW** is added within ten minutes of a low or high water at
the tide station in that map's view. The chip's menu has **Go live**, **Same
time as Map 1**, **Next low water** and **Next high water** at that station
(with the time and height), and **Pick a time…**, which opens the Timeline.
Each one makes that map active and moves it alone, so one map can show low
water and the other high water while their times stay linked. A map that
isn't in real time, because it's pinned or Live at an offset, shows *Display
Not Real Time* when date-dependent data is loaded (S-98 §12.8.2).

The Timeline has a cursor for each map while the map is split (see
[Timeline](#timeline)). With **Link times** on, the default, moving any map's
time moves the others by the same amount, so each keeps its offset from the
active map; the Time HUD shows that offset. The maps' times aren't saved: a
restored split opens every map at the start-up time, with the times linked
and no offsets.

Each map draws the predicted tide and current stations at its own time, so
a low-water map and a high-water map show different heights. The panels that
describe what you're working in read the active map's time and change when
you make another map active: the Library's **Valid at view time** filter,
the Navigational warnings panel's **View time** filter, the Legend's "No data
at …" and each Datasets row's layer time. A route without a departure is
checked at the active map's time, so it's checked again when you make active
a map at another time; with the times linked at no offset it never is.
**Follow passage** moves the map that was active when you turned it on (the
link moves the others), and turns off when that map closes or its time is set
any other way.

A pick is reported at the time of the map it was made in: water level,
current and depth values, and the tide, current and warning cards. Object
information's **Other maps** rows give each other map's time and, for a value
that changes with time, the value then, such as **Map 2 · 14:18 · 3.3 m** or
**Map 2 · 08:06 · Not in force**. A map at a time the picked feature isn't
drawn at shows the pick as a ghost that says when: **Not in force at 08:06**
for a navigational warning part, **No data at 08:06** for a dataset with no
sample then. An open Warning card keeps its part drawn only in the map it was
picked in.

An agent can split, drive and link the maps over MCP: `list_maps`,
`set_split_map`, `set_active_map`, `set_map_link` and `set_map_name`, and a
`map` argument on the map tools. `set_dataset_state` with `map` shows or hides
a dataset in one map, and `list_maps` and `list_datasets` report what each map
draws. `set_view_time` and `step_time` take `map` too, `set_view_time` takes
the `tide` jumps, `set_time_link` links the times or sets offsets, and
`list_maps` and `get_timeline_state` report each map's time. See the
[MCP server](../../docs/mcp-server.md#split-map-tools) page.

### Basemap

Choose the basemap in **Settings** > **Chart display** > **Basemap**:

- **Offline (Natural Earth)**, the default, draws the bundled public-domain
  Natural Earth 1:10m land with no network access. It uses a level of detail
  that matches the zoom, for the tiles in view only.
- **Online (OpenStreetMap)** draws OpenStreetMap tiles and caches them on disk.
- **None** draws only the chart's water background.

Use **None** or **Offline** to work offline.

The offline basemap repeats one world to the east and west, and chart data
does the same: each dataset is drawn in its own longitude range and one world
either side, wherever those copies are in view. So a dataset stored in a
0…360° range (such as the NIC Arctic S-411) or one that runs continuously
across ±180° (such as the US NWS S-411 sea-ice product, about 175°E to 225°E)
shows on both sides of 0° and ±180°, over matching land. Picks, the pick
highlight, extent outlines, the overscale pattern and validation findings
follow the copies. **Zoom to Extent** still frames the dataset's own range.

Limits:

- Zoomed out past about two worlds, the basemap can extend past the data's
  last copy.
- The **Single surface** scene mode (**Settings** > **Advanced** > **Scene
  mode**) draws only the dataset's own range.
- OpenStreetMap tiles aren't repeated. A dataset that extends east of +180°
  has no online tiles under that part; use the offline basemap for such
  datasets.

### Out-of-scale outlines

An S-101 dataset stops drawing when you zoom out past its smallest display
scale. If an exchange set covers far-apart areas, framing all of it can zoom
out so far that every member disappears. So while a loaded, visible dataset is
out of scale, SoundCharts draws a thin dotted accent-colored border around its
extent. Zoom in on the border, or double-click the dataset's row in the
**Datasets** panel, to see it. Zooming back in hides the border.

Turn the borders off with **Settings** > **Chart display** > **Out-of-scale
dataset outlines** (on by default). They don't appear when **Ignore scale
minimum** is on, because datasets then never drop out.

### Overscale indication

When you zoom in past a chart's finest compilation scale, the status bar shows
**OVERSCALE** with the overscale factor. Select it to see each overscaled cell
in view. A cell counts only where it is drawn: a coarser cell wholly under finer
cells in view isn't listed. S-57 cells use their own compilation scale (`CSCL`),
since an S-57 exchange set's catalogue has none. With **Settings** > **Chart display** > **Overscale indication** on,
the overscaled area also has the S-52 vertical-line pattern as a caution.

### Depth basis indication

Whenever an S-101, S-57 or S-102 dataset is loaded and active, the status bar
shows **DEPTHS** next to **OVERSCALE**. It says what the depths, depth shading
and safety contour on the chart are relative to:

- **Charted**: charted depths, relative to each dataset's vertical datum.
- **Charted · water level not applied**: an active S-104 dataset covers the
  view, but its water level isn't added to the chart. The pill is highlighted
  and has an information icon.
- **+ water level 14:20**: the chart adds the S-104 water level at that time
  (see [Water level adjustment](#water-level-adjustment)). It says **· part of
  view** when the adjusted area doesn't cover every depth in view, and
  **· datum unconfirmed** when a vertical datum isn't declared and the water
  level is applied anyway. It ends with **· updating** while the map is still
  re-drawing its depths for a newer time: the time shown is the one drawn so
  far. A map re-draws one water level at a time; if its time moves during a
  re-draw, it draws the latest time when that one finishes.
- **Charted · no water level at 14:20** or **Charted · datum mismatch**:
  adjustment is on, but no water level applies in view at that time, or every
  depth source in view is on another datum. The pill has a caution icon.

While the [forward-looking sonar](#forward-looking-sonar) is on, the pill also
names it and what its depths are measured from, such as
**· Simulated sonar from waterline**, even with no chart loaded.

### Water level adjustment

In **Settings** > **Chart display** > **Mariner Settings**, **Water level
adjustment** set to **At view time** adds the S-104 water level at the
Timeline's view time to the charted depths (S-98 Appendix D). The S-102
depth shading and its safety contour, and the S-101 depth areas, depth
contours, soundings and dangers, follow the tide as you move the Timeline.
Adjusted soundings show the adjusted figure with a small ◆ after it, and
contour labels show the adjusted depth. An S-101 area or contour gets the
lowest water level over its part inside the adjusted area, rounded down to
0.1 m; one that crosses the edge is split there, so the part outside stays
charted. Selecting an adjusted feature shows its water level and adjusted
values.

Bridge spans, overhead cables and pipes and other overhead features get the
water level above their clearance datum subtracted from their vertical
clearance, rounded up to 0.1 m, where that datum is the S-104 datum or its
separation from the sounding datum is given. Their labels show the adjusted
clearance with ◆, and a span whose adjusted clearance falls to the **Safety
Height** gains the hazard alert. The **DEPTHS** flyout says how many
clearances in view are adjusted and why the rest aren't. Where S-102 is drawn, its safety contour is the main one and the
S-101 safety contour is drawn thin and grey under it. A dash-dot teal line marks the edge of the area that has a water
level (S-104 grid nodes and 10 km around each station); outside it the chart
is charted.

Water level on a different vertical datum from the depths is never applied:
those depths stay charted and the **DEPTHS** flyout says why ("Not adjusted:
… on Mean Lower Low Water, water level on Lowest Astronomical Tide"). When a
datum isn't declared, water level isn't applied either unless you turn on
**Apply anyway when datum is not declared**. The **Depth** card follows the
same setting.

With the map split, each map adds the water level at its own time, so one
map can show the depths at low water and the other at high water. The setting
is one for both maps. **DEPTHS** describes the active map, and each map draws
the edge of its own adjusted area.

While the Timeline is dragged, the chart keeps the last water level it drew
and the pill names that time until the new one lands. Translated S-57 cells
are drawn as charted. Alert highlights still follow the charted safety
contour (#1272).

On a narrow window the value shortens to **Charted · not applied**, then
**Charted** with the information icon. It never cuts off part of a word. The
full text stays in the tooltip.

Select the pill to see:

- **Depths on the chart**: the vertical datum of the depth sources in view
  (or "Several datums in view", with the datasets on each) and the sources
  themselves.
- **Water level**: each S-104 dataset in view, with its kind (grid or
  station), run and time range, or "No S-104 water level loaded."
- **Where water level is applied**: the chart (when adjustment is on), the
  Depth card and the route check. With adjustment on, the water level section
  also says whether the datums agree and lists any depth source that isn't
  adjusted.

### Tide station list

**Use tide predictions where there's no S-104** and the **Tide stations ·
predicted** and **Current stations · predicted** live feeds predict from
NOAA CO-OPS's station list, `tide-stations.json.gz` next to `settings.json`
(or under `--data-dir` or `S100_DATA_DIR`). SoundCharts ships a copy of the
list, taken from the mirror when it was built, and uses it when there's no
list yet or the one there is older, so predictions work on first launch with
no network. A build without the copy downloads the list the first time one
of them is turned on. The line under the setting shows the list's date and
counts with **Download** or **Refresh**.

The list comes from the EncDotNet.S100 mirror of NOAA's catalogue: one file
of about 1.2 MB, checked against the mirror's manifest, in a few seconds.
When the mirror can't be reached, or its file is damaged or in a newer
format, SoundCharts downloads the list from NOAA itself, which takes about
10 minutes and shows its progress. **Refresh** never replaces the list with
an older one: when the mirror has nothing newer, it keeps the list and says
"The station list is up to date." The stale notice says when the mirror, or
NOAA when the mirror can't be reached, has newer data; the mirror can be up
to a week behind NOAA.

To use another mirror, set `TideStationMirrorUrl` in `settings.json` to the
address of its `tide-stations.manifest.json`. An empty value downloads from
NOAA only. There's no setting for it in **Settings**.

## Control the layer stack

The **Layer stack** panel lists every visible layer in its S-98 display
plane, grouped within each plane by S-98 priority. The planes include **Base
chart (under)**, **Bathymetry**, **On-demand surface**, **Base chart (over)**,
**Other chart overlays**, **Cautions and warnings**, **Dynamic arrows**,
**Mariner overlay**, **Vessels** (AIS targets) and **ECDIS alerts**. **Show empty planes** shows planes
with no layers. The basemap is always at the bottom, and map tools (the
measure tool and validation findings) are always at the top.

Rows include:

- A row for each loaded dataset, named after the dataset.
- Sub-layer rows when a product draws more than one layer, such as S-111
  currents, which draws an arrow layer.
- A row for each live overlay, such as **Own ship** (under **Dynamic
  arrows**). Live feeds, such as predicted tide and current stations, are
  datasets: subscribe to them in the Library's **Live feeds**.
- A colour legend under each weather fill (wave height, wind speed): a swatch
  and a label for each band, such as **2–2.5 m** or **Force 3, 7–10 kn**, in
  the palette the map is drawn in. An overlay drawn with symbols or styled
  lines can carry a legend too, with a small picture of each symbol, line or
  outlined area beside its label. Legends appear only in this panel, not on
  the map.

Each dataset row has an **Active** toggle. When it's off, the dataset is taken
out of the cross-product stack: it no longer takes part in S-98 rules or
picking. Visibility, in the **Datasets** panel, only hides it.

The S-98 interoperability rules decide the order across products, not the
order you loaded them in. For example, when an S-101 ENC and an S-102
bathymetric surface cover the same area, the bathymetry goes on a plane drawn
beneath the chart. See
[S-98 interoperability](../../docs/design/s98-interoperability.md).

## Change the display

Use the **View** pill on the map toolbar to choose a whole picture at once
(see [Choose a view](#choose-a-view)). For single settings, use the **Display
Settings** button on the map toolbar or the **Display controls** panel:

- **Display category**: **Display Base**, **Standard**, **Other Information**
  or **All**. Changing it redraws every vector dataset.
- **Display planes**: **Under Radar** and **Over Radar** toggles (S-100 Part 9
  §11.6).
- **Overlays** › **Navigational warnings** (Display controls panel): on by
  default and kept after a restart. Off, the map draws no S-124 warning at
  all, whatever its status, and no warning pick highlight (S-98 Edition 2.0.0
  §6.1.1, §12.12.2). Each warning dataset's own visibility in **Datasets**
  keeps its state. See [Which warnings the map draws](#which-warnings-the-map-draws).
- **Text**: toggles for the three S-101 text viewing groups, **Important
  Text**, **Other Text** and **All other chart text**.
- **Palette**: **Day**, **Dusk** or **Night**, the three S-100 Part 9 mariner
  palettes. Coverage products (S-102, S-104, S-111) switch palette too. You can
  also set it with **Settings** > **Appearance** > **Color Profile**.
- **Ice display mode** (S-411): shown when an S-411 dataset is loaded. Choose
  **Concentration**, **Stage of development** or **Navigational ice** (S-100
  Part 9 §11.7). This is separate from the display category.
  **Navigational ice** is provisional: it's derived from total concentration,
  not a POLARIS or RIO navigational-risk calculation, and its tooltip says so.
- **Show warnings not yet in force** (S-124): shown when an S-124 dataset is
  loaded; off by default and kept after a restart. When it is on, the map
  also draws a navigational warning from its publication time until it comes
  into force. It has no effect while the **Navigational warnings** switch is
  off. See [Which warnings the map draws](#which-warnings-the-map-draws).
- **Weather** (Display controls panel; GRIB2 and NetCDF): shown when a weather
  dataset is loaded. Three switches apply to every weather dataset and are kept
  after a restart: **Isobars** (on by default; drawn wherever the data has
  mean sea level pressure), **Wind speed fill** and **Wave arrows** (both off
  by default, because they compete with the wave height fill and the wind
  barbs). The wave height fill and wind barbs are always drawn. A layer that's
  switched off isn't drawn or listed in the **Layer stack**; when it's on, each
  dataset's own sub-layer eye in the **Datasets** panel can still hide it there.

The **Display controls** panel also lists each loaded vector product's viewing
groups, so you can hide or show particular symbol families:

- Labels come from the product's portrayal catalogue. Where those names aren't
  usable, such as the bare numeric IDs in S-127 and S-421, SoundCharts uses
  its own labels.
- For S-101, the viewing groups are grouped into sections such as depths, aids
  to navigation, alert highlights and mariner selectors. Groups without a
  section are under **Other**.
- Three S-101 mariner selectors are hidden by default, even in **All**, to
  keep the chart readable and panning smooth: the shallow water pattern
  (90000), survey accuracy and quality (90010), and the low-accuracy marker
  (90011). Turn them on in this panel.
- The list comes from the catalogue the product is drawn with, including
  groups a portrayal workaround adds. Those are named like **Viewing group
  31020** and marked **Added by workaround** with the workaround's id (for
  S-123, `s123.viewing-group-layer`). Hiding one hides what the rules draw in
  it. The **Text** toolbar and **Chart reference** read the same catalogue.
- **Reset overrides** clears hidden viewing groups for one product, and
  **Reset all overrides** clears them for every product.

All of these choices are saved between sessions.

### Choose a view

A view is a named display combination: which products are in the picture and
how they're shown. The **View** pill on the map toolbar shows the current one,
for example **View: Pilotage ▾**. Choose another from its menu, or from the
**View** section at the top of the **Display controls** panel.

| View | Products | Display |
|---|---|---|
| **Charted only** | S-101 (and S-57 and S-401 cells) | **Standard**. Important text on, other text off. |
| **Chart + bathymetry** | S-101, S-102 | As **Charted only**. |
| **Pilotage** | S-101, S-102, S-104, S-111, S-124, S-125, S-201 | **Standard**. S-104 isolines off and stations on, S-111 arrows on and station arrows off, weather layers off. |
| **Passage planning** | Every product but S-111 and weather | **Other Information**. S-104 isolines on. |
| **Everything loaded** | Every product | Leaves the display settings as they are. |

The first three are listed under **Build up the picture**, in order: the chart,
then bathymetry, then water level, currents, warnings and aids to navigation.
Use them to bring in one product at a time. A new installation starts in
**Everything loaded**, which shows everything you load.

A view changes these settings:

- Products it leaves out are made inactive, not only hidden, so they're out of
  the S-98 rules and picking. For example, **Charted only** makes S-102
  inactive, so the ENC's own depth areas and contours draw again. Their
  **Datasets** rows say **Not in Charted only**, and so does the tooltip of
  their **Active** toggle in the **Layer stack**. Products it includes are made
  active, and keep their visibility.
- The display category, the viewing groups it names, product display modes,
  the **Weather** switches, and sub-layers such as S-104 isolines.

A view never changes your mariner settings (safety contour and depths), the
**Navigational warnings** switch, display planes, the palette, own ship, AIS
or routes. Route checks and the depth readout still use every loaded dataset.

The menu lists each view's products. A product that isn't loaded is dimmed,
and choosing the view doesn't load it. If you load it later, it comes in active
or inactive as the current view says.

When you change a setting the view covers, it stays selected and shows
**(modified)**, for example **View: Pilotage (modified) ▾**. The **Display
controls** panel says what changed, such as **Changed: Display category
Standard → All.** **Reapply** puts the view's settings back. Settings a view
doesn't cover, and a dataset's eye in **Datasets**, never mark it modified.

To keep the current picture, choose **Save as…** and give it a name. Your
views are listed under **My views**, where you can rename or delete them.
The save form lists what's saved and what isn't. **Manage…** in the pill's menu
opens the **Display controls** panel. Your views and the current view are
saved between sessions.

### Mariner settings

**Settings** > **Chart display** > **Mariner Settings** sets the S-101 and
S-102 portrayal parameters (S-100 Part 9 §4.2). Changes redraw every loaded
dataset.

- **Depth Unit**
- **Safety Contour**, **Safety Depth**, **Shallow Contour** and **Deep
  Contour**
- **Safety Height**: bridge spans whose vertical clearance is missing or at
  or below this raise a navigation hazard alert (S-101 2.1.0 and later;
  default 20 m). It's in metres, or in feet for any other depth unit. Route
  checks use the route's own **Air draft** plus **Required air gap** from
  the Passage card instead: a span at or below it is under **Must review**,
  and without an air draft every span is listed to check, with *Add an air
  draft to check bridge spans* above the findings.
- **Four-shade depth scheme**
- **Highlight shallow-water dangers**
- **Plain boundaries**
- **Simplified symbols**
- **Full light lines**
- **Radar overlay mode**
- **Ignore scale minimum**
- **Preferred Languages**: the languages for chart text, most preferred
  first. A feature's text is in the first listed language it has, or the
  chart's default. The list starts with the system language. Rows move with
  their arrow buttons or Alt+Up and Alt+Down, and Delete removes one (the last
  row stays). **Add a language…** takes a language name or an ISO 639-2 code;
  a bibliographic code such as `fre` is stored as its terminology code, `fra`.
  Charts drawn with S-101 2.0.0, and S-401 inland charts, use only the first
  language. A single **National Language** saved by an earlier version becomes
  a one-row list.

**Weather on a route** sets the limits [Check route](#check-a-route) compares
a loaded GRIB2 or NetCDF forecast with: **Wind limit (kn)** and **Wave height
limit**, in metres or, for any other depth unit, feet. Both are off (empty) by
default; an RTZ route's own `vesselMaxWind` and `vesselMaxWave` are used where
a limit is off. They're kept with the mariner settings, not with a route, and
changing one re-runs an open route check without redrawing the chart.

**Tropical cyclones on a route** sets how Check route tests a route against a
loaded NHC advisory: **Check against** (the 34, 50 or 64 kt radius; 34 kt by
default; the cone is always tested), **Report closest approach** (on by
default) and **Must review inside** (64, 50 or 34 kt, or Never; 50 kt by
default, and never outside **Check against**). A line under them spells out
which findings are Must review and which are Check. They're kept with the
mariner settings, and a change re-runs an open route check.

## Identify features

Turn on **Pick Mode** (the cross-hair button on the map toolbar, **View** >
**Appearance** > **Pick Mode**, or the **I** key) and select a feature. The
**Object information** panel opens on the right with:

- **LOCATION**: the latitude and longitude of the point, in degrees and
  decimal minutes. The copy button copies it as signed decimal degrees.
- A hit list of every feature at the point. Select a row to show its details.
- The selected feature's class, identifier, source dataset and type name.
  For S-101, the caption under the name ends with the catalogue edition that
  drew it ("drawn with 2.1.0"), and **Copy identity** includes it. When
  conversion gave the feature another type, a line says what the chart
  encodes: "This 2.0.0 chart encodes it as Swept Area." A value the chart's
  edition has but the drawing edition doesn't is shown muted and in italics,
  "Value Dredging Area from 2.0.0 isn't in 2.1.0", not left out.
- Its attributes, decoded. Feature catalogue codes such as `CATPLE` are shown
  by name ("Category of pile"), and enumerated values by their labels. You can
  collapse complex attributes.
- Links that open the feature, or each attribute, in the
  [S-100 Feature Catalogue eXaminer](https://s100examiner.com/) in your
  browser. They appear only for products the eXaminer hosts. Turn them off, or
  point them at a mirror, in **Settings** > **Integrations** > **S-100 Feature
  Catalogue eXaminer**. The **Feature catalogues** panel has the same link for
  each catalogue.
- **REFERENCES**: every `xlink:href` the feature carries. Select one to show
  the referenced feature. This is useful for S-125 aid-to-navigation status
  and S-421 route topology.
- A time-series chart for a fixed-station observation (S-104 and S-111
  stations, data coding format 8).
- A **Depth** card where depth data is available: the **Charted depth** from
  S-102 bathymetry or S-101 depth areas, dredged areas or soundings, and the
  **Water level** from S-104 when it covers the point. The headline is the
  **ADJUSTED DEPTH AT SELECTED TIME** (charted depth plus water level), with
  an **Adjusted depth** chart over time. With no water-level data, the
  headline is **CHARTED DEPTH · WATER LEVEL NOT APPLIED**. A line under the
  card's title says "The chart shows charted depths", so you can tell how the
  value relates to what the chart draws. When the charted depth's vertical
  datum (S-102 `verticalDatum`, or the S-101 `SoundingDatum` at the point)
  can't be confirmed to match the water level's, the card says "Datums not
  reconciled — absolute baseline approximate".
- A **Warning card** for an S-124 navigational warning part. Its header has
  the series and number (such as "NAVAREA X 106/26"), the warning type, and
  whether the warning is **In force**, **Not yet in force** or **Ended** at
  the view time (now, when the Timeline is Live). When another warning ended
  it, a line says why: "Cancelled by NAVAREA X 104/26", or "Cancelled —
  not in in-force bulletin NAVAREA X 110/26" when the latest in-force
  bulletin for its series, published after it, doesn't list it (S-124
  §9.2.1, S-98 §12.12). Below that are its
  validity, in your Local/UTC setting, its area, and the issue date-time
  group as the message writes it. The full message text follows in a
  monospaced block, so telex columns line up. You can select the text, and
  **Copy** copies it. A part with text in several languages has a tab per
  language, with your UI language first; your choice holds for the session.
  Messages over 22 lines stop at 20 until you select **Show all**. A warning
  number in the text, such as "106/26" in a weekly "warnings in force"
  bulletin, is a link when that warning is in the **Navigational warnings**
  list: select it to open that warning, as selecting its row does. A series
  name just before the number ("AUSCOAST 314/26"), or the nearest one above
  it, says which series it belongs to; otherwise the card's own series, or
  the only listed warning with that number. Numbers not in the list, and the
  card's own number, stay plain text. **Zoom to** centres the map on a part
  with a location at a scale that fits it. The attribute rows fold into
  **Attributes** beneath the card, closed until you open them.
- **TEXT**: long text lifted out of the attribute table into cards with the
  same body as the Warning card, so it isn't cut off at the value column. An
  S-101 referenced text file (`TXTDSC` / `NTXTDS`) shows its first line and
  file name as the header. Any other text value with a line break or over 120
  characters, such as S-122 or S-127 regulation text, shows the attribute's
  name, and its row leaves the table. The text is set proportional, as prose,
  unless it is laid out in columns with runs of spaces. Texts over 22 lines
  stop at 20 until you select **Show all**; **Copy** copies the whole text,
  and **Examiner** opens the attribute in the eXaminer.
- **NOT FOR NAVIGATION** in the footer of each Warning card and text card
  whose dataset's exchange-set catalogue marks it `notForNavigation`. Hover
  over it for "The data provider marks this data as not for navigation". A
  file opened without a catalogue shows no label.
- When several warnings are at the point, each gets a Warning card in place
  of the hit list: points first, then lines, then areas, each by number. A
  closed card still shows the number, type and status. One card is open at a
  time, and its warning is highlighted on the map; select another card's
  header to open it instead. Pointing at a card previews its warning on the
  map with the same highlight. Other features at the point follow as rows
  below the cards.
- An **EGG CODE** diagram for an S-411 sea-ice or lake-ice area. The WMO /
  SIGRID-3 egg shows the total concentration at the top of the oval, with the
  partial concentration, stage of development and form of ice rows beneath it.
  A single ice type leaves out the partial row, and open water has no oval.
  Thinner fourth and fifth ice classes are to the right of their row, outside
  the oval, and snow depth is a caption beneath it. Hover over a value to see
  its feature catalogue meaning (such as "Grey Ice") and its role in the egg.

To pick once without Pick Mode, Cmd-click (macOS) or Ctrl-click (Windows and
Linux), or press and hold for about half a second.

Coverage products (S-102, S-104, S-111) can be picked too. A pick that misses
every vector feature reports the grid value at that point: depth and
uncertainty, water level and trend, or current speed and direction.

S-104 Edition 2.0.0 defines no portrayal, so the S-104 station gauges and
surface isolines are SoundCharts' own symbology, not IHO's. The panel says
"SoundCharts portrayal: S-104 Ed 2.0.0 defines no symbology" under an S-104
station or grid cell, and so does the dataset's **Dataset** tab in the
Datasets panel. [S-104 portrayal](../EncDotNet.S100.Datasets.S104/README.md#portrayal) explains what the gauges and isolines
show.

The pick is highlighted on the map so you can find it after you pan or zoom
away. A ring with a center dot marks the point. When the feature has geometry,
its outline is drawn too: an area outline with a light fill, a line, or a ring
around a point. The highlight uses your accent color, follows the light or dark
theme, and clears when you close the pick. An MCP agent that calls
`pick_features` with `select: true` shows the same panel and highlight, so an
agent can show you exactly what it picked. See
[MCP server](../../docs/mcp-server.md).

### Search for features

The **Search** panel finds features across every loaded dataset by ID, feature
type or dataset. Select a result to show the feature in the **Object
information** panel. This works even when datasets reuse `gml:id` values for
different features.

### Look up symbols in the chart reference

The **Chart reference** panel (**Help › Chart reference**, Ctrl+Shift+K)
lists every feature type or symbol of a product's catalogues, grouped by
Chart 1 section, each with its glyph, its S-57 acronym or code and its display
category. Choose the product, search by name, acronym or code, and switch
between **Features** and **Symbols**. Select a row to read its entry in the
**Reference** tab of the right dock, beside Object information and the Legend.

The Reference tab shows one entry at a time, sized for the dock, with the
glyph large and at the size the chart draws it, in millimetres:

- a **feature type** has its definition, its S-100 code and S-57 acronym, its
  display categories by geometry or case, its Chart 1 section, how many of its
  features are drawn in view with **Find** to ring them on the map, and
  **How it is drawn**: a table of what its rule draws for each combination of
  values. The two attributes that change the symbol most are the rows and
  columns (Lateral Beacon's beacon shape × colour), any other attribute that
  changes it is a filter, and each cell is the drawn glyph, a term. A
  **Simplified / Paper chart** switch shows the other style without changing
  the chart setting. Opened from a pick with **Open in reference** or F1, the
  filters start on the feature's values and its cell is ringed. The table
  comes from the rule probe results committed with the catalogue; a table
  whose probe stopped at its cap says "Partial: the first 512 combinations".
  Products whose rules are XSLT show **Drawn with** instead: each symbol with
  the conditions that choose it in words, as does a user-added catalogue
  while its rules are probed in the background ("Working out variants…").
  Drawn with lists the symbols drawn in the **Simplified symbols** style in
  use and folds the other style's under **Paper chart symbols (n)** or
  **Simplified symbols (n)**, following the setting while the entry is open.
  Symbols drawn by shared rules, such as a topmark or a light, are links
  under the table, and the catalogue's fallback **?** has its own line;
- a **symbol**, line style or area fill shows Day, Dusk and Night side by side,
  its description, the display setting that chooses it, its family, where it
  came from (the S-52 Presentation Library, or new in S-101) and the feature
  types that use it, each with its cases;
- an **attribute** lists its values with their definitions, and the feature
  types whose symbol it changes. Opened from a pick, or from a feature type's
  entry, each value also shows the symbol that feature type gets with it,
  Simplified and Paper chart, and a pick's own value is highlighted;
- a **display setting** gives its default and current state, with **Change in
  Display settings**, before/after pairs by feature type (off then on, or
  either side of a depth such as the safety contour, the first six with
  **Show all**), and the feature types it changes. A depth's pair is
  captioned by the attribute that differs between its two glyphs, below the
  setting then above it, with the value the setting was probed at:
  "Surrounding Depth 29.9 m → 30.1 m, with Safety contour 30 m". The probe
  holds each depth setting at its own value (`RuleProbeSet.SettingValues`:
  Safety contour 30 m, Safety depth 40 m, Deep contour 50 m), so an entry
  shows only the pairs either side of that setting's value. The pairs aren't
  moved to the value set now, since that may pass another depth setting's.

The value symbols and pairs come from the rule probe results committed with
the S-101 catalogue (`ChartReferenceIndex.Probes`). Each glyph is a term for
its symbol. Without probe results the entries list values and feature types
alone.

Every name in an entry is a **term**, with a dotted underline, and so are the
attribute, value and setting names in Drawn with ("Colour is red"). Rest the
pointer on a term, or tab to it, for half a second to see a peek: its kind,
name, glyph and definition, **Open in reference**, and the S-100 eXaminer
link when eXaminer links are on. Space pins the peek so Tab reaches its links;
Escape closes it. Click a term to open its entry. The Legend tab's catalogue
key rows and the mariner settings' names in **Settings › Chart** are terms
too, as are the Legend rows of a product's own legend that name a feature
type, symbol, line style or area fill (an S-124 warning's), and the feature
type of each Feature search hit, whose context menu also has **Open in
reference**. Right-click the map (or Shift+F10) for **Look up in
reference**: it opens the feature type under the pointer, or lists each one
when there are several. Names the reference doesn't hold stay plain.

Every name in an entry links to its own entry. **Back** and **Forward**
(Alt+Left, Alt+Right) and the breadcrumb above the entry retrace the trail;
Object information keeps its pick, one tab away. Before anything is opened,
the tab says where to choose an entry. MCP's `open_chart_reference` opens an
entry by key or `soundcharts://reference/{spec}/{kind}/{code}` link.

Turn on **In view** to list only what the chart draws in the map view at the
current scale: the symbols the Legend tab's key counts, the line styles and
area fills drawn, and the feature types of the features drawn. Hovering a line
style or fill rings the curves and areas drawn with it. The list follows the map when it stops moving. Rest
the pointer on a row, or move keyboard focus to it, to ring its features on
the map, as the Legend tab does. When a product's Legend key lists only some
of the symbols drawn ("12 of 54 symbols drawn in view"), **Show all in Chart
reference** opens the panel at that product's symbols with In view on.

**Open as page**, beside the product, shows the reference over the map as a
grid of tiles by Chart 1 section, with the selected entry on the right, in
the same entry view as the Reference tab. Its
**Day / Dusk / Night** and **Simplified / Paper chart** switches preview the
glyphs without changing the chart. Close the page to return to the panel,
with the same product, search and selection.

### Find navigational warnings

The **Navigational warnings** panel, beside **Library** in the activity bar,
lists every S-124 warning part in the loaded datasets, including parts with no
location. Nothing is drawn for those, so this list is the only way to reach
them. Parts are grouped by series and source, with the newest number first;
choose **Published** in the sort menu to put the most recently published
first, or **Classification** to list on-chart warnings first, then off-chart,
then information ones. Rows show the number, the warning type, and the area
and validity. A text-only part shows a document glyph and "No location".

- The summary line counts the warnings in force and the text-only ones. Select
  the text-only count to list only those; select it again to show all.
- Search by number, type or area.
- **View time** (the default) reads each warning's status at the Timeline's
  view time, so the list matches the map; **Now** reads it at the current
  time. Warnings not in force then fall into a dimmed **Not in force** group
  at the bottom, closed until you open it, with "Ended" or "Starts" and the
  date, or why another warning ended it ("Not in bulletin NAVAREA X
  110/26", "Cancelled by NAVAREA X 104/26"). Cancellations and in-force bulletins count here, in
  the summary and in the rail badge, as they do on the Warning card and in
  route checks.
- When you watch areas (see [Watch areas](#watch-areas)), the area box below
  the search lists them. Choose one to list only the warnings in or crossing
  it; the summary then reads "1 of 3 in force in Charleston Harbor". Text-only
  parts are in no area. **Show warnings in all areas** (the cross beside the
  box) clears it, and opening a warning outside the area from the map clears
  it too.
- When a series' latest in-force bulletin lists warnings that aren't loaded,
  its group says so: "Listed in NAVAREA X 110/26 but not received: 103/26,
  107/26" (S-124 §9.2.2).

Select a row to open its Warning card in **Object information**. When the part
has a location and is in force, the map centres on it and highlights it. A
part that isn't in force opens its card but leaves the map where it is, and a
text-only part shows a note over the map saying nothing is drawn for it. With
no S-124 datasets loaded, the panel offers **Open Library**.

#### Classify warnings on chart, off chart or information

S-98 Edition 2.0.0 §12.12.2 asks that you can classify each warning's
relevance to your intended route:

- **On chart** (the default): relevant to the route, drawn while it is in
  force.
- **Off chart**: not relevant to the route, for example a danger in water too
  shallow for the ship to reach. Not drawn.
- **Information**: relevant to the route, for information. Not drawn.

Each row ends with a glyph for its classification: a faint map for on chart,
and an amber crossed eye (off chart) or "i" (information) otherwise. Select
the glyph to change it. The Warning card has the same choice under
**Classification**. The classification covers every part of the warning and
is kept after a restart and a refresh. It is keyed by series and number with
the year, so a cancellation or a replacement warning, which has its own
number, starts on chart. Off-chart and information warnings stay in the list
and are never removed. Route checks still report them, with the
classification at the end of the finding's details. For now the
classification is the same for every route, not per route.

#### Which warnings the map draws

The map draws a warning only while it is in force at the view time, as S-98
Edition 2.0.0 §12.12 asks of an ECDIS, so the map and the list agree:

- Above every other rule, the **Navigational warnings** switch in **Display
  controls** › **Overlays** turns all warning drawing off (S-98 §6.1.1,
  §12.12.2): no parts, affected areas, texts or pick highlight, not even for
  the open Warning card. The panel then says "Not drawn: Navigational
  warnings are off in Display controls", with **Turn on** to draw them again.
  The list, the Warning cards, opening a warning from the list, links and
  route checks keep working; picking on the map finds no warning.

- An ended or cancelled warning is never drawn. Cancelled includes a passed
  cancellation date, a cancellation warning, and a warning missing from the
  latest in-force bulletin for its series.
- A warning classified **Off chart** or **Information** isn't drawn, nor are
  its affected areas and texts, until you classify it **On chart** again.
- A warning not yet in force is drawn only when **Show warnings not yet in
  force** is on (in the map's **Display Settings**), from its publication
  time until it starts.
- Each part of a warning is judged on its own dates, so a part that has ended
  disappears while the warning's other parts stay. Its affected area and text
  go with it.
- The warning on an open Warning card stays drawn, whatever its status or
  classification, so
  **Zoom to** and the highlight show where it is. It goes when the card
  closes.
- A warning that isn't drawn can't be picked on the map; find it in the list.

The **Not in force** group says "Not drawn on the chart", or "Ended ones
aren't drawn" with the setting on, and a row the map still draws ends with
"Drawn". These notes follow the view time, so they show while the panel reads
status at **View time**.

When the view time is pinned and S-124 data is loaded, the time stamp at the
top left of the map starts with "Display Not Real Time" and names the view
time, and it stays on the map while the time is pinned (S-98 §12.7.2).

#### How fresh the list is

Most warnings come from SECOM services (AMSA, KHRA and others) or online
feeds that the Library syncs. For those, each group header names the source
and when it last answered, such as "AMSA · 07:40", in your Local/UTC
preference; with several sources, a series appears once per source. Warnings
from a file you opened directly keep the issuing authority in the header.

- **Refresh**, beside the sort menu, asks every source of the listed warnings
  again, through the Library's refresh and sync. It is off when the warnings
  only come from files.
- When a source's latest refresh fails, its group starts with "AMSA hasn't
  answered since 07:40. You're seeing the warnings received then." and
  **Retry**, and the header reads "AMSA · 07:40, stale".
- **NEW** marks a newly received warning until you open its card, or until
  24 hours have passed since it was received, whichever comes first (S-98
  Ed 2.0.0 §12.12.1). Opening the card, from the list, the map or a link, is
  what counts as displaying it; panning past a drawn warning doesn't. A later
  refresh doesn't clear NEW, and NEW expires on its own, without a refresh.
  The summary adds "N new", and the Warnings button in the activity bar shows
  the count. "Received" means the warning first appeared in a refresh of its
  source. A source seen for the first time sets the baseline, so nothing in
  it is new until it refreshes again. A warning published well before the
  previous refresh isn't new, even when its dataset loads later. Files opened
  directly are never new. Receive times and opened warnings are kept in
  `navigational-warnings.json` in the data folder, so they survive a restart.
- **NEW options** (the filter button beside **Refresh**) narrow which new
  warnings show NEW: **Received within** a number of hours, and **Within** a
  number of nautical miles of own ship (while it's shown) or the active
  route. Both are off by default, so every new warning shows NEW. A warning
  with no location, or nothing to measure from, isn't filtered. A dot on the
  button shows that a filter is on.
- **Mark new since**, in the same options, is for a watch handover: it marks
  every warning received in the last 1, 4, 8, 12 or 24 hours NEW again, for
  the next 24 hours or until you open it.

## Work with time-varying data

S-104 water levels, S-111 surface currents and S-411 sea ice have timestamps.
SoundCharts draws every time-varying dataset at one *view time*.

### Time HUD

When a time-varying dataset is loaded, the time HUD appears at the bottom
center of the map. It shows:

- The mode: **Live** follows the current time; **Pinned** stays at a time you
  chose. Live is the default.
- The view time and how far it is from now.
- **Previous step** and **Next step** buttons, and **Live** to go back to now.
- **Open timeline**, which opens the timeline in place of the HUD. The **T**
  key does the same.

Select the time, then use the left and right arrow keys to step. In a window
less than 900 pixels wide, the timeline isn't available and the HUD is the only
time control.

Times use your **Settings** > **General** > **Time Format** choice: **Local
time** (your computer's time zone) or **UTC**.

### Timeline

The **Timeline** shows the data each layer has over time:

- Each layer has its own lane. **Collapse to strip** shows one combined strip,
  and **Show lanes** goes back.
- While the map is split, each lane label carries the number chips of the
  maps that draw that layer. A lane the active map doesn't draw is faded but
  keeps its place, so switching maps doesn't move the lanes. **In map view**
  follows the active map.
- Highlighted ranges have data. Long stretches with no data are compressed to
  a short gap marked with its length, so clusters of data far apart in time
  stay easy to reach.
- **In map view** lists only the layers in the map view, and they set the axis.
  Layers outside the map view are counted; select the count to list them.
- **Show online** also shows data the Library knows about: dashed for online,
  outlined for data on disk. Select a band to **Get**, **Load** or **Reveal in
  Library**.
- Drag on the timeline to set the view time. Every time-varying dataset
  redraws at its sample nearest that time.
- While the map is split, each map has its own cursor on the axis, flagged
  with its number and time, such as **2 14:18**. The active map's is the
  solid one; drag another map's cursor to move that map (with **Link times**
  on, the others move with it) and make it active. Alt-drag (Option-drag)
  moves that map alone and keeps its new offset. **Link times**, next to the
  step buttons, links and unlinks the maps' times, and shows the offset
  between two maps, such as **Link times · +6 h 12 m**. From the keyboard, a
  cursor moves with the arrow keys (Alt for alone) and Enter makes its map
  active. Stepping and **Now** act on the active map.
- The **Time window** presets set the visible range: **Now ± 6 h**, **Today**,
  **Next 48 h**, **This run**, **All loaded** and **In view**.
- The step menu sets what **Previous step** and **Next step** move by. **BY
  TIME** offers **10 min**, **1 h**, **6 h** and **1 day**. **BY DATA** offers
  one layer's samples, **Dataset or run boundary**, and **Data, skipping
  gaps**.
- **‹ Previous data** and **Next data ›** jump to the nearest data, skipping
  gaps.

When some layers have no data at the view time, a message says how many, and
selecting it lists them.

| Key | Action |
|---|---|
| Left arrow / right arrow | Previous or next step |
| Shift + left / right | A larger step |
| Option (Alt) + left / right | Previous or next data, skipping gaps |
| Home / End | Start or end of the axis |
| N | Go live (now) |
| + / − | Zoom the timeline in or out |
| 0 | Show all loaded data |
| T | Open the timeline |

The timeline keys work when the map or the timeline has focus.

## Validate datasets

Every product with validation rules in [Supported products](#supported-products)
is checked against rules from its IHO product specification when it loads. The
**Validation** tab in the bottom dock lists the selected dataset's findings.
Open it with **View** > **Validation**, with **Show findings** in the
**Datasets** panel's inspector, or by selecting a dataset row's findings badge.

The inspector's **Validation** line gives the counts in words, such as
"101 critical, 3 warnings". When there are no findings it says why: the dataset
is clean, it isn't loaded yet, it's being checked, the check failed (the
**Logs** tab has details), or its product has no rules, as for S-401.

- A dataset's row shows its number of Critical findings or, when nothing is
  Critical, its number of Error findings. Warnings, Info findings and findings
  a standard says to expect don't show on the row. The dataset draws as normal.
- The tab shows one row per kind of finding: the same rule, severity, object
  class and attribute. A row gives the rule's description, the class and
  attribute, the rule ID and the count. Rows are ordered Critical, Error,
  Warning, Info, then expected findings. Select the chevron, or press Right, to
  list a kind's findings; Left closes it.
- The severity buttons in the toolbar show or hide each severity. The search
  box matches text, and also takes `rule:S58-507`, `class:LNDRGN` and
  `attribute:CATLND`; put `-` in front of one to hide those findings. A row's
  menu adds these for you (**Show only S58-507**, **Hide S58-507**,
  **Hide LNDRGN**). While anything is hidden, a line under the toolbar says how
  many findings are shown, with **Clear filters**.
- Selecting a row opens its details on the right: the message, the feature,
  class, attribute, position and the check it comes from. Selecting doesn't
  move the map, so you can step through findings with the arrow keys. Press
  Enter, double-click, or select **Zoom to** (**Zoom to all** for a kind) to
  zoom the map to it. The map zooms no closer than the cell's compilation
  scale.
- Findings with a location are marked on the map, colored by severity. While
  the **Validation** tab is shown, the map marks only the findings that pass
  the filters, and the selected finding or kind gets larger markers.
- Select a marker on the map to open the **Validation** tab at that finding.
  If the filters hide it, they're cleared. Select the same spot again to step
  through the findings under it.
- **Copy all** copies the findings shown, and Ctrl+C (⌘C) copies the selected
  finding or kind, as tab-separated text with a header row.
- Below 900 pixels wide the bottom dock is hidden. The inspector still gives the
  counts, and **Show findings** is unavailable until the window is wider.

S-57 datasets are checked against the IHO S-58 checks on the S-57 cell itself
(rule IDs `S58-<check>`), such as the `DSID` and `DSPM` fields, the chain-node
topology, the skin of the earth and the attributes each object class needs.

## Measure and plan routes

**Measure Mode** (the measure button on the map toolbar, **View** >
**Appearance** > **Measure Mode**, or Cmd+M on macOS) measures rhumb-line
distance and bearing. Select points on the map; double-click or press Enter to
finish. The status bar shows each leg and the total.

**Cross Section Mode** (the cross section button on the map toolbar, **View** >
**Appearance** > **Cross Section Mode**, or Ctrl+D, ⌘D on macOS) draws the
depth along a line. Select A, then B. The **Cross section** tab shows the
seabed, the water level at the view time, the keel and the needed depth, and
the navigable width: the longest single stretch that's deep enough. A tide curve
beside it shows the level and width over the day; drag it to move the view time,
or enter a **Needed width** to list when the line is that wide. The needed
depth is the active route's draft, squat and required UKC, or **Safety Depth**.
The tab also says when the chart beside it shows another time or leaves out the
water level; **Show on chart** turns **Water level adjustment** on.
See [Depth cross sections](../../docs/cross-section.md).

Routes are ordered waypoints joined by legs. They stay on the map and are saved
between sessions. An agent can also create and change them over the
[MCP server](#connect-ai-agents-over-mcp).

To edit a route, turn on edit mode: **Edit** at the bottom of the **Routes**
panel, the route button on the map toolbar, **View** > **Appearance** >
**Route Edit Mode**, or Ctrl+E (⌘E on macOS). Then:

- Select the water to add a waypoint at the end.
- Drag a waypoint to move it.
- Select a leg, or the ⊕ handle at its midpoint, to insert a waypoint that
  splits it. Drag the handle to place the new waypoint.
- Right-click a waypoint, or select it and press Delete, to remove it.
  Backspace removes the last waypoint.
- Turn **Edit** off, or press Esc or Ctrl+E again, when you're done.

While you edit, the route is drawn on a casing (white, or black on the Dusk
and Night palettes), other routes are dimmed, and a chip at the top left of the
map lists the gestures. Leg labels (`2,5 NM · 320°`) run along each leg and are
hidden on legs too short to fit them. Select a leg's row in the **Routes** panel
to highlight it on the map; its label always shows.

The status bar shows the latest leg's distance and bearing and the route total.

Every change to a route can be undone: Ctrl+Z (⌘Z) undoes and Ctrl+Shift+Z
(⇧⌘Z) redoes, or use the buttons under the route's name. Each route keeps its
own history, which includes changes an agent made. The route shortcuts don't
apply while you're typing in a text field.

The **Routes** panel lists your routes. **Add** creates a route. Each route's
menu has **Rename**, **Reverse** and **Remove**. Under the active route's name
are **Undo**, **Redo**, **Zoom to route** and **Reverse**. The route's
waypoints and legs are listed with each leg's distance, initial bearing and
geometry. Type a waypoint's name, or type or paste its position, and press
Enter; positions are in degrees and minutes (`50°46.024'N 001°15.558'W`), and
decimal degrees work too. A waypoint's menu has **Insert waypoint after** and
**Delete waypoint**.

A route needs only waypoints. The **Passage** card under the route's name holds
optional values for the whole route: **Draft · squat**, **Speed** (over ground,
in knots), **Departure** (empty uses the view time), **Required UKC** (static),
**Air draft** and **Required air gap** (static), **Vessel** (name, MMSI, IMO, call sign, length and beam) and **Cross-track**
(one value for both sides, or `port / stbd`, in metres). A set field has a
solid border; an empty one is dashed and reads **+ Add**. Type a value and
press Enter, or clear a field to unset it. Draft, squat, UKC, air draft and
air gap use the depth unit from Mariner Settings (feet for any unit other than metres). On a new
route the card is one line; click it to open it.

Every leg inherits the passage values. Click a leg to open its detail and give
it its own speed, draft, cross-track or required UKC: an overridden field has a
blue label and a **Reset** link, and an inherited one is dashed and shows the
passage value. A leg with an override shows a blue dot and its values in the
list. The detail also switches the leg between a **Rhumb** line (loxodrome, the
ECDIS default) and a **Great circle** (geodesic), drawn as a curve, and adds a
**Note**. Safety contour and depth come from Mariner Settings, not the route.

With a speed, the route shows times. Each leg shows how long it takes, in the
list and on its map label (`2.5 NM · 320° · 12 min`), each waypoint shows its
ETA, and the line under the route's name shows the time under way and the
arrival (`9 WP · 24.1 NM · 2 h 10 min · arrives 09:21`). ETAs run from the
**Departure**; with no departure they run from the Timeline's view time (or
now, with no time-aware data loaded), move with it, and say "from view time".
Times follow your Local/UTC setting. If a leg has no speed, the ETAs stop
there and the route's line says so. The speed is the speed over ground you
enter; S-111 currents aren't applied.

**From measurement** copies the current Measure Mode path into a new route and
switches to Route Edit Mode.

The active route is emphasized on the map, and other routes are drawn more
faintly. The route model follows the S-421 route schema (route, waypoints and
legs).

Routes are saved in `routes.json` in the SoundCharts data folder, next to
`settings.json` (or under `--data-dir` or `S100_DATA_DIR`). Only values you set
are written: a route with only waypoints has no passage values, and a leg
stores a value only when it overrides the route's passage. Changes from the
editor or from an agent are saved shortly after you make them, and again when
you quit. An `--ephemeral` run loads saved routes but never writes them.

### Check a route

**Check route**, next to **Edit**, needs a route with at least two waypoints.
It checks the active route against the loaded data: land and drying ground,
chart coverage, water shallower than the **Safety Contour** and charted
dangers (from [Mariner settings](#mariner-settings)), restricted and S-122
protected areas, and S-124 navigational warnings, judged at each point's ETA.
With a GRIB2 or NetCDF forecast loaded and a wind or wave limit set (**Weather
on a route** in [Mariner settings](#mariner-settings), or the RTZ route's own),
it also compares the forecast wind and significant wave height at each
point's ETA with the limits. With a draft, on the passage or on every leg, it also checks under-keel
clearance at each point's ETA: UKC = charted depth + water level − draft −
squat, against the **Required UKC** (0 m when unset). Charted depth comes from
loaded S-102, or from S-101 where there's no S-102 (lower confidence); water
level comes from loaded S-104. [Route checks and under-keel
clearance](../../docs/route-checks.md) explains every finding, its thresholds
and confidence. While it's on:

- **The map** washes the chart and colours the route by state at ETA:
  - Meets your settings, Tight (within 0.5 m of the required UKC) and Below
    your UKC setting. The Below state is drawn wider.
  - Lower confidence keeps its state's colour and is drawn dashed: the depth
    is from a chart cell (S-101, S-401 or S-57) rather than S-102, or the
    depth and water-level datums can't be confirmed to agree.
  - No data is grey and dotted.

  Route findings use the same tones: Must review in the Below red, Check in
  the Tight amber and Info in grey. Red is used only for Below your UKC
  setting and Must review. On the Night palette every state is dimmed to about
  a tenth of white's brightness, and the editing line is a fixed dim blue
  instead of your accent colour.

  A legend sits at the bottom left. A ring and a pill mark the minimum UKC,
  and a ghost vessel marks the cursor.
- **The panel** shows a verdict card instead of the waypoint list. The card has
  the verdict, the minimum UKC, where and when it occurs, and the sources.
  The verdict follows the clearance; a line under it explains lower
  confidence, such as "Vertical datums unconfirmed: depth and water level may
  not share a reference". Its
  window line lists the departures that meet your settings, such as
  "Departures 05:35–06:40 meet your settings". When the current departure is
  outside them, **Depart {HH:MM}** moves it to the nearest one that meets
  them.
  Below it, **Legs** lists each leg with its times and a min-UKC chip;
  hovering a leg moves the cursor to it.
  **Findings** lists what to look at, grouped **MUST REVIEW**, **CHECK** and
  **INFO**: each stretch below your UKC setting, depths from a chart
  cell only, naming its product ("Charted depth from S-57 only"), water-level gaps (such as data ending before arrival), expired S-111
  runs, which aren't used in ETAs, and the route check's findings, such as
  land, dangers and areas the route crosses and warnings on it, and the
  stretches where wind or waves are above your limits ("Wind above 25 kn for
  3 h", with the time window) or the forecast doesn't reach ("Wind not
  checked: forecast ends before arrival"). Weather findings are always
  **CHECK**: forecast model data is advisory. A tag names the check behind
  each one, and a **Weather** chip filters to the weather findings. Clicking a finding zooms the map to it, outlines it dashed in its tone
  with a "Zoomed to finding" chip, and moves the profile cursor there. On the
  map, a small dot marks each finding, red for MUST REVIEW, amber for CHECK
  and grey for INFO.

  While a weather forecast is loaded, the card has a **Weather** row: "No
  limits set", "Within your limits", "1 above limits" or "Forecast ends
  before arrival". With a tropical cyclone advisory loaded, it also counts the
  storm's findings and gives the closest approach, as in "2 must review · 2 to
  check · CPA 12 NM". Its tooltip names the limits in use and where each comes
  from (Settings or the route), and the cyclone settings ("34 kt radius and
  cone · Must review inside 50 kt"). Clicking it filters **Findings** to
  weather. On the map, the storm at the ETA of the closest approach is drawn
  as its class letter in a dashed ring, joined to the route by a dashed line,
  and the legend gains a **Weather** group.

  Without a draft there's no clearance: the verdict card is titled from the
  findings, such as "2 items to review", and says "Add a draft to check
  clearance" in place of the minimum UKC and leg chips. The route checks
  still run.
- **Object Information** folds to an edge tab, and clicking the tab opens it
  again.

- **The bottom dock** opens on **Clearance**, a tab next to **Timeline**. It
  shows the clearance profile along the route, against distance or ETA:
  - the seabed, hatched where it comes from S-101
  - the required-UKC band
  - the water level and the keel; where the keel is in the band or below it,
    the gap is shaded
  - leg boundaries, a strip of states and the minimum UKC

  Next to the profile, a readout shows the charted depth, water level, draft
  and UKC at the cursor, each with its source: cell, station and time step.
  **Sources** lists every dataset, datum and gap behind the result. Hovering
  the profile moves the ghost vessel, and hovering the route on the map moves
  the profile's cursor.

  Under the profile, the **Departure** band sweeps departures every 5 minutes
  across the loaded S-104 time range. Departures that meet your settings are
  green, those below your UKC setting are red, and those that arrive after the
  S-104 data ends are hatched. A knob marks the current departure. Drag the
  band, or press Left and Right, to set the departure: the check recomputes as
  you drag, and one drag is one undo step. Over a forecast longer than about
  three days, the band's step widens so it stays quick.

- **The Timeline** shows two lanes above the product groups while the
  passage has ETAs (a speed on every leg). **Passage** is a bar from
  departure to arrival with a tick at the minimum UKC in the verdict colour.
  **Departure window** shows the same runs as the Clearance band, with a tick
  at the departure; drag it to set the departure. **Follow passage**, next to
  the Pinned/Live readout, pins the view time to the ETA at the Clearance
  cursor (or at the minimum UKC), so S-104 and S-111 show what the ship meets
  there. Turning it on sets the route's departure first if it has none, so
  the passage doesn't move with the view time. Choosing another time on the
  Timeline, or going live, turns it off. While the map is split it moves the
  map that was active when you turned it on, and turns off when that map
  closes. Expired forecast runs keep their
  **Expired** tag on their lanes; S-111 currents aren't used in ETAs.

The route's colours follow the chart palette. Day draws it on a white
casing. Dusk and Night use a black casing and dimmer colours, and on Night the
editing line and waypoints lose most of their accent colour so they don't
glare. Every state keeps at least 3:1 contrast against its casing on Dusk and
Night, and red is used only for Below your UKC setting, which is also drawn
wider. The Clearance profile uses the same colours for the chrome theme in use.

Editing recomputes live: the route draws grey and dashed, and the verdict
dims, until the new result arrives. Turning **Check route** off restores the
map and the docks. The result is an aid for exploring the data, not for
navigation.

To run the same checks without SoundCharts, for example in CI, use
[`s100 route check`](../../docs/cli.md#route-check).

### Import and export routes

**Import route…**, at the top of the **Routes** panel, opens an S-421 or RTZ
route file (RTZ versions 1.0, 1.1 and 1.2). An S-421 file also opens as a
dataset from the Datasets or Library panel, or by drag and drop. The route
opens as a **received** route:

- It's read-only and isn't saved with your own routes. Its row says
  "received", and names its format, route ID and edition.
- An S-421 route can be drawn with its own S-421 portrayal (**Native**) or
  with the route tools (**Planning**). An RTZ route has no portrayal of its
  own, so it's drawn in Planning mode. **Check route** always draws Planning.
- **Your check settings** (draft, squat, required UKC, air draft, air gap
  and departure) can
  change. They're kept on this computer for the route, not written into it.
  Speed and cross-track limits stay as the file gives them.
- Opening the same route again selects it; a newer edition replaces it. An
  open RTZ route reopens after a restart while its file still exists.

To edit a received route, choose **Copy to edit** (it replaces **Edit**, or
it's in the route's menu). The copy is your own route, with a new route ID
that references the source's route ID and edition. What SoundCharts' route
can't hold, such as further schedules or extensions, is kept and written back
when you export the copy in the same format.

**Export…**, in a route's menu, writes any route as RTZ (1.2, 1.1 or 1.0) or
S-421. A received route exported unchanged keeps its route ID, edition and
status. **Also write my check settings** adds your draft, required UKC and
departure; they're left out otherwise. See [Route file
formats](../../docs/route-checks.md#route-file-formats) for what each format
holds.

## Show weather

Weather data isn't S-100 data and isn't for navigation; SoundCharts says so in
the **Datasets** panel and in every pick report. Open a weather file, or load
it from the Library ([Weather services](#weather-services)). The **Weather**
section of **Display controls** switches the optional layers (isobars, wind
speed fill, wave arrows, isotherms, currents, air temperature, precipitation,
thunderstorm risk, cloud cover, and the wind radii, past track and forecast
times of tropical cyclones), and the **Timeline** steps through the forecast.
A route check compares forecast wind and waves with your limits and tests the
route against tropical cyclones; see [Check a route](#check-a-route).

[Show wind and waves on the chart](../../docs/weather.md) covers every layer,
the colours, where to get the data and what isn't supported.

## Show buoy observations

**NDBC observations** shows the latest observations from NOAA National
Data Buoy Center buoys and C-MAN stations. It's a live feed: in the **Library**, choose **Add** and then, under
**Live feeds**, **NDBC observations** (or **Add a live feed** when the
**Datasets** panel is empty). That subscribes to it in a **Live feeds**
collection and puts it on the map. It's listed with your datasets, and you
show and hide it the same way; its place in the drawing order comes from
the layer order, so it has no move buttons. Removing its row takes it off
the map until SoundCharts next starts; to unsubscribe, remove it from the
Library. If you had the old **NDBC buoy
observations** Layer stack row turned on, it's added for you.

A live feed's row is labelled with what it shows (**Observations**) and says
what it's doing in place of a file's product name:

- **Waiting for zoom (below 25°)**: the view is too wide, so nothing is
  fetched.
- **Paused while hidden**: the row is hidden.
- **Waiting for data**, then **Live · updated 3 min ago**.
- **No new data for 42 min**: nothing new for longer than the feed expects
  (30 minutes for NDBC), shown in the warning colour.
- **Not connecting**, or **Not updating · last data 2 h ago**: its last
  attempts failed; the tooltip has the error.

- Each station is a ring with a wind barb pointing into the wind (pennants
  50 kn, full barbs 10 kn, half barbs 5 kn) and, for buoys, the significant
  wave height, such as **1.1 m**, at 1:2,000,000 and larger.
- Observations older than 3 hours are grey; those older than 12 hours are
  removed.
- Select a station to see all its values with units in the **Pick report**:
  wind and gust in knots and m/s, wave height, periods and direction,
  pressure and its tendency, air, water and dew-point temperatures,
  visibility and tide, with the observation time and its age.
- SoundCharts fetches only the stations in the map view (plus a small
  margin), only while the source is shown and the view is narrower than 25°, and
  each station at most every 10 minutes, NDBC's update interval. Stations
  that fail are retried less often, up to every 2 hours.

Not for navigation. See the
[DynamicSources.Ndbc README](../EncDotNet.S100.DynamicSources.Ndbc/README.md).

## Show own-ship wind from NMEA instruments

**Own-ship wind and weather (NMEA)** shows the ship's own wind and water
temperature from its NMEA 0183 instruments. In the **Library**, choose
**Add** and then, under **Live feeds**, **Own-ship weather (NMEA)**; select
it in the **Live feeds** collection and set its **NMEA input**:

| Value | Input |
| --- | --- |
| `udp` or `udp:10110` | UDP broadcasts on that port (10110 by default), as most multiplexers and Signal K servers send them |
| `udp://192.168.1.5:10110` | UDP on one local address |
| `tcp://plotter.local:10110` | A TCP NMEA server; reconnects when the connection drops |
| A file path | A recording, replayed at the times it was made (or at 10 lines a second when it has no times), over and over |

It's then listed in the **Datasets** panel, where you show, hide or remove
it like a dataset. Setting the `SOUNDCHARTS_NMEA_INPUT` environment variable
to an input before starting SoundCharts also adds it for that run, as
before.

- A small ring with a wind barb sits up and to the right of the own-ship
  symbol, with the true wind (such as **200° 14 kn**) and the water
  temperature beside it. The barb points into the wind: pennants 50 kn,
  full barbs 10 kn, half barbs 5 kn.
- True wind comes from the instruments' `MWD` when they send it, otherwise
  it's worked out from the relative wind, the heading and the speed and
  course over the ground, so it compares with forecasts and buoys.
- When there's no heading or no speed, the relative wind is shown instead,
  grey and labelled **Rel. wind**.
- Select it to see the true wind and how it was worked out, the relative
  wind, heading, water and air temperature and pressure in the
  **Pick report**.
- While the own-ship overlay is shown, the glyph follows it. While it's
  hidden, the glyph goes where the instruments' GPS (`RMC`) puts the vessel.
  The simulated own ship's heading and speed are only used when the
  instruments send none.

Not for navigation. See the
[DynamicSources.Nmea README](../EncDotNet.S100.DynamicSources.Nmea/README.md).

## Own ship and AIS vessels

### Know when the map isn't live

Every map shows **Not happening now** under its scale bar while something on it
isn't real or current, followed by what that is:

| Label | Why |
|---|---|
| **Clock stopped**, **Clock at 4×**, **Clock moved** | The clock that vessels, alerts, own ship, routes, forecasts and warnings follow isn't the real time. |
| **AIS simulated**, **AIS recorded** | An AIS input in use is simulated or plays back a recording, even if another is live. |
| **Own ship simulated**, **Own ship recorded** | Own ship is steered at the helm, or its position input isn't live. Until a position input's first fix, own ship is still where the helm left it. |
| **Sonar simulated**, **Sonar recorded** | The sonar's depths are made up or recorded. |

Click the label to see each input by name. It goes when the cause goes, and
can't be dismissed before that. "Display Not Real Time" is separate: it says
that you chose to view another time.

### Show the simulated own ship

SoundCharts can show an own-ship position. It's simulated: a dead-reckoning
model, which you steer from the **Own ship** panel, the `set_own_ship` MCP tool or
the `--own-ship-*` options. The first time, it starts in the Solent at course
090° T and 9.7 kn. A future GPS or NMEA source can replace it without renderer changes;
see [Dynamic feature sources](../../docs/design/dynamic-feature-source.md) and
[Steerable own ship](../../docs/design/steerable-own-ship.md).

Because the position is simulated, it's off by default. Turn it on with the
**Own ship** button on the map's right rail, or with **Settings** >
**Vessels** > **Own Vessel** > **Show simulated own-ship position**: they're the
same switch, and the change takes effect straight away. While it's off, SoundCharts publishes no own-ship
position. The own-ship row in the **Dynamic arrows** plane of the **Layer
stack** panel is the same switch: turning one on or off turns the other.

If own ship's position isn't in the view when you turn it on, SoundCharts puts
it at the centre of the view, held, on course 000°, and says so in a
notification with **Open own ship** and **Undo**.

SoundCharts saves own ship's position, ordered course, engine order, turn rate
and source as they change. At the next start own ship is back where it was,
held: **Resume** gets it under way at its last engine order.

When it's on and has a position, SoundCharts opens with the map centered on the
own ship at harbor scale, instead of the whole world. `--bbox` or `--center`
and `--zoom` on the command line take precedence.

The own-ship symbol depends on the zoom:

- **Zoomed in** (the vessel is at least about 6 mm on screen): a true-scale
  hull outline, a cross at the GPS antenna position (the consistent common
  reference point, CCRP), and a heading line with an arrowhead.
- **Zoomed out**: a colored disc with the heading line and arrowhead.

Set the vessel's size and antenna position in **Settings** > **Vessels** >
**Own Vessel**: **Length (m)**, **Beam (m)**, **Antenna from bow (m)** and
**Antenna from port side (m)**. These match IEC 62388 and the AIS Type 5
dimensions A to D. Changes take effect straight away. See
[Own-ship symbology](../../docs/design/own-ship-symbology.md).

### Steer with the Own ship panel

The **Own ship** panel in the activity bar steers the simulated own ship. It's
always there: while own ship is off, it says so and offers **Show own ship**.
The **SIMULATED** chip says the position isn't real. The **⋯** menu has
**Vessel dimensions…**, which opens **Settings** > **Vessels**, and **Copy
position**.

- **Source**: **Simulated** steers own ship here. **AIS vessel** is chosen when
  own ship started from or shadows a vessel, and names it: **Started from**
  or **Shadowing** and the vessel's name. **Shadow it** and **Start from it**
  switch between the two. While shadowing, the helm and **Track** are greyed,
  and a lost vessel shows **Lost N min ago, dead-reckoning**. Choose
  **Simulated** or **Release** to let the vessel go. **Position input** isn't
  available yet.
- **Steer by**: **Heading** steers to the set heading and engine order.
  **Track** follows the active route; see
  [Follow a route by Track](#follow-a-route-by-track). Starting from or
  shadowing a vessel switches back to **Heading**.
- **Heading dial**: a head-up card under a fixed lubber line, with the heading
  now below it. Drag the orange bug round the card to set the heading, or type
  a heading in the centre and press Enter (Esc puts it back). With the dial
  focused, Left and Right change the set heading by 1°, and with Shift by 10°.
  **‹ 10**, **‹ 1**, **1 ›** and **10 ›** change it to port and starboard.
- **Engine telegraph**: **STOP**, **D SLOW**, **SLOW**, **HALF** and **FULL**
  ahead. **−0.5** and **+0.5** trim the ordered speed. The panel shows the
  order, any trim, and the speed over ground now, which ramps toward the
  order. **STOP** holds own ship where it is; **Resume** returns to the order
  you left.
- **Turn**: **Gentle**, **Standard** and **Hard** set how fast own ship turns
  toward the set heading. The bar shows the rate of turn now, in degrees per
  minute, to port or starboard.
- **Position**: own ship's position. **Pick on map** puts own ship where you
  next click the chart; Esc cancels. **Move to** puts it at the centre of the
  view, the start of the active route, the selected waypoint or the selected
  vessel.
- **Centre** centres the chart on own ship. **Follow** keeps it in view: the
  chart re-centres when own ship leaves the middle third.

Set the speeds of the engine orders (3, 6, 9 and 12 kn to start with) and the
rates of the turn presets (60, 180 and 600 °/min) in **Settings** > **Vessels**
> **Own Vessel**.

While own ship is on, the status bar shows a cell with its glyph, **SIM**,
**TRK** or **AIS**, and its course and speed, such as **057° 9.0 kn**, or
**STOP 045°** while it's held. In Track it shows the cross-track error, such as
**XTE 0.03 S** (S to starboard of the leg, P to port). Its tooltip adds the
position and the order, and in Track the route and the next waypoint. Choose it to open
the **Own ship** panel. In a narrow window the cell shows only the glyph and the
tag.

Picking own ship shows **Simulated position** with the **SIMULATED** chip, its
course, speed and size, and **Open own ship** and **Centre**.

### Follow a route by Track

Own ship can follow a route like an autopilot in Track. Start it in any of
these ways:

- In the **Own ship** panel, choose **Steer by** > **Track**. It follows the
  active route.
- Right-click own ship on the map and choose **Follow route…**.
- In the **Routes** panel, open a route's **⋯** menu and choose **Own ship
  follows this route**. The route becomes the active route.

If own ship is within the cross-track limit of the nearest leg (0.25 NM where
the route sets none), it joins at the nearest point ahead. Otherwise the panel
says how far off it is and asks: **Join at nearest point** steers back to the
route at up to 60° to the leg, **Start at WP 1** puts own ship at the first
waypoint on the first leg's course, and **Cancel** keeps steering by heading.

In Track:

- Own ship goes at each leg's passage speed, or the route's when the leg sets
  none, or the speed it was ordered when neither does. It turns onto the next
  leg at the turn rate, starting before the waypoint so it rolls out on the
  leg.
- The heading dial, keypad, engine telegraph and trim are locked: the set
  heading follows the leg and the telegraph the leg's speed. On the map, the
  arrow keys and Space do nothing, the course-vector handle is hidden, and
  **Steer own ship toward here** isn't offered. Dragging the hull or **Put own
  ship here** still moves own ship, and it steers back to the route from there.
- The turn bar shows the cross-track error within the leg's limit. The panel
  shows the route, **XTE**, the next waypoint and the distance and time to it.
- Editing the route changes what own ship follows. Removing it hands back to
  heading.
- At the last waypoint own ship stops there, held, and steers by heading again.
  **Resume** gets it under way at the last leg's order.

Choose **Steer by** > **Heading**, or **Steer by heading** on own ship's
context menu, to take control at the present heading and speed. A course or
speed ordered through the `set_own_ship` MCP tool also takes control.

The MCP tools follow the panel: `get_own_ship` reads own ship's state,
`set_own_ship` steers it (with `routeId` and `join` to follow a route),
`show_own_ship` turns it on or off, and `helm_vessel` and `release_vessel`
start from, shadow and let go of an AIS vessel. See
[MCP server](../../docs/mcp-server.md).

Because own ship is on the route, [Traffic ahead](#see-the-traffic-ahead-on-a-route)
reports while it follows it. Own ship's Track is saved with the rest of its
state: at the next start it comes back held on the same route, still in Track,
with the helm locked and the cross-track error showing. **Resume** sets off
along the route from the nearest point ahead, or asks how to join when own ship
is outside the cross-track limit. If the route is gone, own ship comes back
steering by heading. A route from a dataset that the Library loads after
start-up is followed once it arrives, unless own ship has been given another
order by then.

### Place and steer own ship on the map

Own ship is selected first, then edited, so a stray click can't move it.

1. Click own ship to select it. It gets a ring, a square handle on the hull, a
   round handle at the tip of the course vector and a small **SIM** tag.
2. Drag the hull to move own ship. Course and speed stay as they were.
3. Drag the round handle to set course and speed together: the direction is
   the course, and the length is the speed times the course vector time
   (**Vessel display** in the **Vessels** panel; 6 minutes while vectors are
   off). A label beside the pointer shows them, such as `045° · 6.5 kn`. Hold
   Shift to snap to 5° and 0.5 kn. From a hold, this gets own ship under way.
4. Click the empty map, or press Esc, to deselect it.

While own ship is selected and the map has focus:

| Key | Does |
|---|---|
| ← / → | Ordered course 1° to port or starboard; with Shift, 10° |
| ↑ / ↓ | Engine order up or down a detent, such as **SLOW** to **HALF**; with Shift, trim the ordered speed 0.5 kn |
| Space | **Hold**, or **Resume** |
| Ctrl+Z (⌘Z) | Undo the last move or course or speed change made on the map |
| Esc | Deselect own ship |

While own ship follows a route by Track, the steering keys do nothing: choose
**Steer by heading** to take control.

While own ship shadows an AIS vessel, including while it waits for the vessel
or dead-reckons after losing it, the map doesn't move or steer it, because the
vessel's next report would put it back. Own ship can be selected, but the
round handle is hidden, the hull doesn't drag, the arrow keys, Space and
Ctrl+Z (⌘Z) do nothing, and the context menu on the chart offers nothing for
own ship. On own ship it offers **Centre**, **Follow**, **Release** and the
vessel's name, and **Open own ship**. The own-ship popover hides **Hold** and
says **Shadowing** and the vessel's name. Release the vessel to take control.

Right-click the map (or press Shift+F10) for own ship's commands:

- On the chart, with own ship on: **Put own ship here** (course and speed stay)
  and **Steer own ship toward here** (orders the course toward that point).
- With own ship off: **Show own ship here**, which turns it on there, held.
- On own ship: **Hold** or **Resume**, **Centre**, **Follow**, **Follow
  route…** (follows the active route by Track) and **Open own ship**, which
  opens the **Own ship** panel. In Track, **Steer by heading** replaces **Hold**
  and **Follow route…**, and **Steer own ship toward here** isn't offered.

The chevron at the corner of the right rail's **Own ship** button opens a
popover. It says own ship is **SIMULATED**, shows the ordered course and speed
(or the speed **Resume** returns to while held), and has **Hold** or
**Resume**, **Centre**, **Follow**, **Open own ship** and **Hide** (**Show own
ship** while it's off).

**Centre** centres the map on own ship once, at the same scale. **Follow**
keeps it in view: the map re-centres on own ship when it leaves the middle
third of the view. Panning the map turns **Follow** off.

### Show AIS vessels

**AIS targets** shows live vessels. They're a live feed, like NDBC
observations, and can combine several inputs: your own receiver,
[Open Waters](https://openwaters.io/ais/), [aisstream.io](https://aisstream.io)
or a service that speaks its protocol, another computer and add-ins.

1. In the **Library**, choose **Add** and then, under **Live feeds**,
   **AIS targets**. In an empty Library, choose **Add a live feed** instead.
   They're added to the map, and their inputs are shown.
2. Choose where the data comes from:
   - **Receiver on this network**: NMEA 0183. Enter `udp:10110` to listen on a
     port, `tcp://192.168.1.20:10110` to connect to a receiver, or the path of
     a recording to replay.
   - **Open Waters**: an internet feed that needs no key. Without a token it
     covers up to 100 square degrees, so it runs in views up to 10° wide. A
     token, entered as **Open Waters token**, raises that. While an Open Waters
     input is on, the AIS targets layer and its vessels' details credit Open
     Waters, as its terms ask.
   - **aisstream.io**: an internet feed. Enter your API key. To use another
     service that speaks its protocol, enter its address as **Endpoint**, such
     as `wss://ais.openwaters.io/v0/stream`; the key is then optional, and the
     input is named after the service's host. aisstream.io stops issuing keys
     and shuts down on 31 December 2026.
   - **Remote endpoint**: another computer that serves AIS to SoundCharts, such
     as `https://boat-pi.local:7443`. **Test connection** asks what it offers,
     without sending any keys, and shows its options.
   - **Add-in on this computer**: a program in the add-ins folder.
3. To add another, choose **Add input**.

AIS targets are listed with your datasets under **Vessels**, and added again
the next time SoundCharts starts, until you remove them from the Library. They
draw above the chart, in the **Vessels** plane.

#### Manage AIS inputs

Select **AIS targets** in the Library's **Live feeds** collection to see the
inputs. Each row says what its input is doing, such as **Receiving**,
**Waiting for zoom** or **Not connecting** with the time to the next try.
Select a row for its details, such as the last message and what went wrong.

- All inputs that are on contribute. When two report the same vessel within 3
  seconds, the higher one is used. Drag a row by its handle to move it, or
  press Alt+Up or Alt+Down.
- Switch an input off to disconnect it. An add-in that's off doesn't run.
- A row's menu has **Edit…** and **Remove**. Removing an input deletes its
  settings and saved keys from this computer. To stop using an add-in, switch
  it off, or delete its folder first and then remove it.
- Changes apply straight away, and only to the input you change.

Keys and passwords are saved in the computer's secret store: Credential Manager
on Windows, the Keychain on macOS, or the Secret Service (libsecret, through
`secret-tool`) on Linux. The settings file has only a reference to them. On a
computer without a secret store they can't be saved; set the
`ENCDOTNET_AIS_STREAM_KEY` environment variable for the aisstream.io key, or
`ENCDOTNET_OPENWATERS_TOKEN` for the Open Waters token. Those variables take
precedence over a saved key. `ENCDOTNET_AIS_NMEA_INPUT` gives
the address of a receiver whose own address is empty.

A remote endpoint must use `https`, with a certificate this computer trusts.
`http` works only with `localhost`. If you change the address, enter its keys
again: the saved ones aren't sent to a new address.

SoundCharts looks for new add-ins when it starts and when you choose
**Add-in on this computer**. An add-in that stops is restarted a few times;
after that its row says **Stopped**, with the error and **Start again**.

Internet feeds aren't connected until you zoom in: the map view's latitude and
longitude spans must both be at or below **Runs in views narrower than
(degrees)** in their settings, 50° by default for aisstream.io and 10° for
Open Waters. With both on, the wider limit applies, and Open Waters gets the
area around the middle of the view that its limit allows. Its subscription follows the view
as you pan and zoom. While you're zoomed out it stops following the view, and
the targets you have stay. If the own ship is on and either
[close approach alerts](#close-approach-alerts) are on or a route is active, it
still follows the water around the own ship. Set it to 0 to connect whatever
the view. The other inputs don't wait for zoom. See
[AIS zoom-gated subscription](../../docs/design/ais-zoom-gated-subscription.md).

Select a target to see its closest approach, motion, inputs, identity and
size in the **Object information** panel, as the **Vessels** panel shows them.

On the map:

- Course vectors, for AIS targets and own ship, are off or reach where the
  vessel will be in 6, 12 or 30 minutes at its present course and speed.
- A vessel's vector and outline are solid while its reports keep coming. They
  are dashed when its position is an estimate: it has stopped reporting, or the
  map's time is ahead of now.
- Past tracks are drawn for the vessel selected in the **Vessels** panel and
  for vessels with a close approach alert, unless you choose all or none.
- A vessel with a close approach alert keeps its ship-type color and gets a red
  ring, its name or MMSI, and the predicted distance and time, such as "0.20 NM
  in 8 min". A dashed link joins where the two vessels are predicted to be at
  their closest. Acknowledging or muting the alert doesn't change this. Where
  labels overlap, the vessel with less time left keeps its label.

### See the traffic ahead on a route

While own ship is on the active route and moving, **Traffic ahead** in the
**Routes** panel lists the AIS vessels predicted to pass close to it along the
route in the next 30 minutes. Close is the distance limit of the close approach
alerts. Each vessel has its leg, the side it comes from, the distance and the
time. Select one to see it and the passing point on the map, where an amber link
joins the two predicted positions.

- The prediction starts from own ship's position, follows the rest of the route
  at its present speed, not the planned speeds, and assumes the other vessels
  hold course and speed. It's updated every 3 seconds.
- Own ship is on the route within the leg's cross-track limit on that side, or
  within 0.25 NM where none is set.
- Own ship's own transponder and the vessel it's following are left out, and so
  are vessels at anchor, moored or stopped unless the alerts include them.
- Only vessels that SoundCharts has received are included. While own ship is on
  and a route is active, the inputs are asked for the water within 25 NM of own
  ship as well as the map view, so you can pan away.
- When there's nothing to predict from, it says why: own ship is off, no AIS
  input is receiving, own ship isn't under way, or it isn't on this route. When
  no vessel is close, it says how many were checked.

It isn't part of the [route check](#check-a-route): it adds no findings, doesn't
change the verdict and shows no notification.

When a fleet vessel is selected in the **Vessels** panel and the active route
is the one [assigned to it](#assign-a-route-to-a-fleet-vessel), Traffic ahead
predicts along that vessel's route from its position instead, at its speed over
ground, and says so under the list. Own ship doesn't need to be on.

### The Vessels panel

The **Vessels** panel lists the AIS targets over the detail of the selected
one. Its activity-bar icon appears only while AIS targets are added.

- **Find a vessel**: search for part of a name or MMSI, or choose **All**,
  **Under way** or **Close** (vessels with a close approach alert). Each has
  its count, which ignores the search.
- **Sort** by **Distance**, **Closest approach** or **Name**. Closest approach
  lists the alerts first, soonest first, then approaching vessels by the
  distance they come within, then the rest by range.
- **Rows** show the name, or the MMSI when the vessel hasn't sent one, and its
  type, range and bearing. On the right is the predicted closest approach and
  the time until then, or why there's none: **At anchor**, **Moving away**, or
  **Over 30 min** when it's further ahead than SoundCharts predicts.
- **Alerts** have a bar and an icon: a triangle when new, a check when
  acknowledged, and a crossed-out bell when muted.
- **A vessel that stops reporting** shows as **Estimated**, then as **Signal
  lost**, with when it was last heard, and then leaves the list. One with an
  alert stays until the alert goes.
- **Tags** are chips after the name. The tag button next to the search lists
  only vessels with one tag.

While the pointer or the keyboard focus is in the list, values change but rows
keep their place. The panel says **Order held** and how many vessels would
move; **Update order** moves them. Otherwise the order changes at most every
five seconds.

Click a vessel, or press Enter, to center the map on it at the current zoom.
The arrow keys select vessels without moving the map. The detail has these
sections, each once there's something in it:

- **Encounter**: the closest approach, the time, whether the vessel passes
  ahead or astern, the geometry (such as **Crossing from starboard**), and the
  range and bearing. It assumes that both vessels hold course and speed, and
  doesn't say who gives way.
- **Motion**, **Identity**, **Voyage** and **Dimensions**, from its AIS reports.
- **Heard from**: the inputs that receive the vessel, how long ago, and which
  one is used.

**Acknowledge** stops the messages about an alert unless the predicted
distance halves. **Mute…** stops them for 30 minutes, 1 hour or 2 hours. You
can drag the divider between the list and the detail; its position is saved.

Own ship is above the list. While it's off, there are no ranges or closest
approaches and the list is sorted by name; **Show own ship** turns it on. The
bottom of the panel says how many inputs are receiving, or names one that
isn't connecting, with a link to the inputs in the Library.

The **Vessel display** button next to the search sets the length of course
vectors, which vessels draw their past track and how long it is, and the close
approach limits. **Edit limits…** opens **Settings** > **Vessels**.

### Manage fleets

Organise vessels you follow regularly into named fleets in the **Vessels**
panel. Fleet vessels stay in the list even while they aren't reporting over
AIS, carry their own draft, clearance and weather limits for underway route
checks, and match by IMO number so they survive flag and MMSI changes.

#### Create, edit and import fleets

Open the fleet scope selector at the top of the **Vessels** panel:

- Choose **New fleet…** to create a fleet with a **Fleet name**, an optional
  **Short label** for map badges and row chips, and a **Colour** (**Teal**,
  **Blue**, **Sky**, **Violet**, **Olive** or **Slate**).
- Choose **Import fleet…** (or **Fleet actions** > **Import CSV or JSON…**) to
  load fleets from a JSON fleet manifest or a CSV vessel table (see
  [Fleet files](../../docs/cli.md#fleet-files)).
- While a single editable fleet is selected, open **Fleet actions** (`⋯`) to
  **Export JSON…**, **Export CSV…**, **Rename or change colour…** or
  **Delete fleet**. When **All fleets** is selected, **Export JSON…** exports
  every fleet into one manifest.

#### Add vessels and edit operational profiles

A fleet vessel needs a valid 7-digit IMO number, an MMSI, or both (IMO is
preferred):

- With a single editable fleet selected, choose **Add vessel** (`+`) in the
  fleet toolbar strip to add a vessel by **IMO number**, **MMSI**, optional
  **Vessel name**, **Draft (m)** and **Air draft (m)** — even before it has
  been heard on AIS.
- On any vessel in the **Vessels** panel detail, choose **Add to fleet…** (or
  **Fleet profile…** once it belongs to a fleet) to edit its **Fleets**
  membership (or type a **New fleet name**), **IMO number**, **MMSI**,
  **Vessel name**, **Call sign**, **Draft (m)**, **Air draft (m)**,
  **Required UKC (m)**, **Max wind (kn)**, **Max wave (m)** and **Notes**, or
  choose **Remove from fleets**.

The vessel detail shows these values under **Fleet profile**, and underway
route checks use them wherever an assigned route leaves a limit unset.

#### Scope the Vessels panel and map

Use the fleet scope selector at the top of the **Vessels** panel to switch
between **All traffic**, **All fleets**, or one fleet. While a fleet scope is
active, the fleet toolbar strip shows:

- a presence rollup (`live`, `stale`, `silent` and `waiting`);
- **Zoom to fleet**, which fits the map to the fleet's known vessel positions;
- **Dim other traffic**, which mutes non-fleet AIS vessels on the map so fleet
  vessels stand out.

Fleet vessels are pinned on active AIS feeds and shown with their fleet badge
colour on the map and in list rows.

#### IMO auto-binding, reflagging, silence and draft discrepancies

- **IMO auto-binding and reflagging:** if you add a vessel with an IMO number
  and no MMSI, SoundCharts shows **Waiting for IMO binding** until an AIS
  static report with that IMO number arrives, then binds it automatically
  (**Bound to MMSI … by IMO**). If a vessel already bound to an MMSI is later
  heard under a different MMSI with the same IMO number, SoundCharts rebinds
  it and notes **MMSI changed … → …** in the vessel detail.
- **Last-known persistence:** SoundCharts saves each fleet vessel's last known
  position, course, speed and time across restarts. A vessel that stops
  reporting stays in the fleet list as **Silent** with its **Last known**
  position and silence duration; one never heard shows **Waiting for AIS**.
- **Draft discrepancies:** when a vessel's AIS-reported static draught differs
  from its saved **Profile draft** by 0.5 m or more, the detail flags the
  difference (**Profile … m · AIS reports … m**).

### Assign a route to a fleet vessel

A vessel in one of your fleets can be given a route to follow. SoundCharts then
compares its AIS reports with the route every 5 seconds and shows how the
voyage is going.

To assign a route, select the vessel in the **Vessels** panel. Under
**Assigned route** in its detail, choose **Assign route** and pick one of the
open routes. From the **Routes** panel, open a route's **⋯** menu, choose
**Assign to fleet vessel** and tick the vessel; untick it to take the route
away. A vessel follows one route at a time, and a route can have several
vessels.

When you open a received route (RTZ or S-421) whose vessel IMO number or MMSI
matches a fleet vessel, SoundCharts asks whether to assign it. The IMO number
is matched first.

The detail shows the route, a status, the next waypoint and the distance to go
(**WP 5 of 11 · 142 NM to go**), and the estimated arrival with the planned one
when the route has a departure time. **Show route** makes it the active route
and zooms to it; **Change route** and **Unassign** do what they say. The status
is one of:

- **Not started**: the vessel hasn't reached the first leg.
- **On track**, with how far ahead or behind the schedule the ETA is, such as
  **On track · ETA +15 min**.
- **Delayed** and by how long, when the ETA is more than 30 minutes late.
- **Off track** and the distance and side, such as **Off track 0.4 NM stbd**,
  after 30 seconds outside the leg's cross-track limit (0.25 NM where none is
  set). **Diverted** after 2 minutes more than 2 NM off.
- **Arrived** within 0.5 NM of the last waypoint, or **Signal lost** after 15
  minutes without a report.

Rows in the Vessels panel show the same status under the vessel, and the Routes
panel lists the vessels on each route. On the map, the selected fleet vessel's
route is drawn highlighted, and a vessel that is off track or diverted has a
dashed line to the nearest point of its route, labelled with its name and
distance.

While a vessel follows its route, SoundCharts also runs the
[route check](../../docs/how-a-route-check-works.md) on the rest of its
passage, from its position and speed and with the draft and limits in its fleet
profile. It checks again every 10 minutes, and sooner when navigational
warnings, weather or other loaded data change, when the schedule slips by more
than 15 minutes or when the vessel's profile changes, but at most every 30
seconds. The row and the detail then say what lies ahead, such as
**2 new S-124 warnings · Gale on leg 6**. A finding is new until you review it;
what was there when SoundCharts began following the voyage, or loaded in the
two minutes after, isn't.

Choose **Review findings** in the detail to open the route's **Findings** list
for the passage that remains. The **Routes** panel names the vessel, and the
time and leg the check starts from; distances count from the vessel, and the
legs keep the route's own numbers. Choose **Check whole route** to go back to
the full route.

Assignments are saved and come back when SoundCharts restarts. A received
route is found again by its file; until it's open the detail says **Route not
open**. Closing or deleting a route, or removing the vessel from every fleet,
ends the assignment.

### Fleet alerts

SoundCharts raises proactive notifications when a managed fleet vessel diverts
or strays from its assigned route, loses signal under way, picks up new or
worsened passage risks, or changes MMSI under the same IMO number.

All unacknowledged fleet alerts share one persistent notification, ordered
worst severity first (listing up to three alerts before showing **+N more in
Vessels**):

- For a single alert, choose **Acknowledge**, **Mute…** (30 minutes, 1 hour or
  2 hours), **Show on chart** (when the vessel has a position), or
  **Review findings** (for voyage risk alerts).
- For two or three alerts, choose **Acknowledge all** or **Open Vessels**. For
  more than three, choose **Open Vessels** to review them in the **Vessels**
  panel.
- Closing the notification doesn't acknowledge anything; it returns only when
  another alert is raised or an existing alert escalates (for example higher
  severity, unseen risk findings or a new MMSI rebind).

The **Vessels** icon badge in the activity bar counts unacknowledged fleet
alerts alongside close approach alerts. Alerts clear automatically when the
underlying condition resolves, and vessels that are already silent on startup
don't trigger a flood of silence alerts.

Configure which conditions alert in **Settings** > **Vessels** > **Fleet
alerts**:

- **Master switch:** turns all proactive fleet and voyage alerts on or off
  (on by default).
- **On by default:** **Voyage diverted**, **Voyage off track**, **Voyage
  signal lost**, **New voyage risks**, **Worsened voyage risks** and **MMSI
  rebound**.
- **Off by default (opt-in):** **Voyage delayed**, **Draft discrepancy**,
  **Vessel silent** and **Voyage arrived**.

### External fleet sources

SoundCharts can sync read-only fleets, vessel profiles and planned voyage
routes from external systems that serve the `fleet.provider.v1` gRPC
capability (see [Add-ins](../../docs/addins.md) and
[Fleet and voyage monitoring](../../docs/fleet-monitoring.md#receive-fleets-from-fleetproviderv1)).

1. Open **Fleet sources…** from the fleet scope selector or from **Fleet
   actions** (`⋯`) in the **Vessels** panel.
2. Choose how to connect a source:
   - **Add add-in:** pick a local `fleet.provider.v1` add-in from your add-ins
     folder, set an optional **Display name** and its options, and **Save**.
     Use **Find add-ins** to rescan or **Open folder** to open the add-ins
     folder. New or changed local add-ins show **Review** before SoundCharts
     starts them.
   - **Add remote endpoint:** enter an `https://` endpoint URL (`http://localhost`
     is allowed for local testing), choose **Test** to inspect its capabilities
     and options without sending secrets, fill in any options, and **Save**.
     Secret options are stored in the operating system's secret store.
3. Each configured source shows its state (**Disconnected**, **Connecting…**,
   **Syncing…**, **Synced** or **Error**), fleet and vessel counts, and last
   synced time. Use the switch to enable or disable it, **Sync now** to request
   an immediate refresh, **Edit** to change its settings, or **Remove** to
   delete the source and its synced fleets.

Fleets supplied by a fleet source are read-only and show a **Synced** badge in
the fleet toolbar strip (rename, delete, add vessel and profile edits are
disabled). If a source disconnects or returns an error, SoundCharts keeps its
last synced fleets available offline with an **Offline** badge until the
source reconnects. When a provider supplies voyage routes (structured
waypoints, RTZ or S-421), SoundCharts attaches them to the matching fleet
vessels and runs the same adherence and underway risk checks as for manually
assigned routes.

### Tag vessels and add notes

A vessel can carry tags: **Dangerous cargo** (DG), **Watch**, **Deep
draught**, **Pilot required**, **Tow**, and tags you make. A tagged vessel is
ringed on the map in its first tag's colour, with its tags after its name
(such as "NORDIC STAR  DG · Pilot"). Tag colours are never the red or amber
of an alert.

1. Select the vessel in the **Vessels** panel, or pick it on the map.
2. Choose **Edit tags and note…** in its detail.
3. Check the tags, or type a name under them and choose **Add** to make one.
4. Write a **Note** if you like. It shows in the detail, in **Object
   information**, and when the pointer rests on the vessel's row.
5. Choose when they **Expires**: **End of shift**, **12 hours** or **Never**,
   then **Save**.

Some tags are automatic, from what the vessel sends over AIS: **Dangerous
cargo** from a ship type with a hazard category (such as 81), **Deep draught**
from a reported draught of 12 m or more, and **Tow** from ship type 31 or 32
or a towing navigation status. The editor says where each came from; uncheck
one to turn it off for that vessel. To turn one off for every vessel, set the
deep draught, or change when a shift ends (06:00 and 18:00 by default), use
**Settings › Vessels › Tags**.

Tags and notes are kept by MMSI and saved between sessions until they expire.

### Close approach alerts

SoundCharts tells you when an AIS vessel is predicted to pass close to the own
ship. It works with the simulated own ship, and says so in the notification.

> [!IMPORTANT]
> This is a planning aid, not a collision-avoidance system. Only vessels that
> send AIS are included.

Alerts need **AIS targets** and the own ship. While both are on, SoundCharts
also asks for vessels within about 25 NM of the own ship, wherever the map is.

A notification names the vessel, the predicted distance and the time to it. New
alerts share one notification, which lists up to three vessels.

- **Acknowledge** quiets an alert until it clears. It's new again if the
  predicted distance halves.
- **Mute…** quiets one vessel for 30 minutes, 1 hour or 2 hours.
- **Show on chart** selects the vessel and centers the map on it.
- Closing the notification doesn't acknowledge anything. It comes back only for
  another new alert.

Acknowledged and muted vessels are still counted. Neither choice is kept after
a restart. If a vessel stops reporting, its alert stays with the last
prediction until you acknowledge it or 3 minutes after the predicted closest
approach.

While AIS targets are added, **TRAFFIC** in the status bar shows the number of
close approaches and how many are new, **None within limits**, or why nothing
is watched, such as **Not watching: own ship off**. Click it to open the
**Vessels** panel, or to turn on the own ship or alerts when that's the reason.
The **Vessels** icon in the activity bar shows the number of new alerts.

Set the limits in **Settings** > **Vessels** > **Close approach alerts**:

| Preset | Predicted to pass within | In the next |
|---|---|---|
| **Harbour** | 0.2 NM | 6 min |
| **Standard** (default) | 0.5 NM | 15 min |
| **Coastal** | 1 NM | 20 min |

Changing a number selects **Custom**, which is kept when you choose a preset.
**Include vessels crossing ahead** also alerts for vessels that cross the own
ship's bow within the distance. **Include vessels at anchor, moored or
stopped** is off by default. For the design, see
[AIS inputs, vessels and close approaches](../../docs/design/ais-traffic-ux.md).

### Watch areas

A shore watch looks after areas rather than one ship. The **Watch** panel
(the radar icon in the activity bar) shows while AIS targets are added. Its
tabs are **Encounters**, **Reports**, **Anchored** and **Areas**; a tab shows a
count only when it has something.

To watch an area, do one of these:

- **Pick one on the chart.** Turn on Pick, click a VTS area, a ship reporting
  area or an anchorage, and choose **Watch this area** in **Object
  information**. The area takes the feature's name and outline, and the row
  says which chart it came from. **Stop watching** in the same place removes
  it.
- **Draw one.** Choose **New area** in the panel, or, while the panel is open,
  right-click the map and choose **Draw watch area here**. Click to add
  corners, then double-click, press Enter or choose **Done**. Esc or
  **Cancel** stops without saving. The strip at the top of the map sets the
  **Name**, **Colour** and **Limits**.

Each row in **Areas** has:

- **Limits**: **Harbour**, **Standard**, **Coastal** or **Custom**, the CPA
  and TCPA an encounter in the area needs. A drawn area over an anchorage or
  fairway on the chart starts at **Harbour**.
- **My sectors**: the area's sectors, each with a check box. Tick the sectors
  you cover; the others are drawn in grey and aren't counted. With none
  ticked, the whole area counts. **Draw a sector** adds one inside the area.
- **Reporting lines**: the lines vessels report on (see
  [Reporting lines and reports](#reporting-lines-and-reports)).
- How many navigational warnings are in force in it, at the **Navigational
  warnings** panel's time (**Now** or **View time**): "2 navigational warnings
  in force here". Select the line to open that panel filtered to the area.
  Watch doesn't list warnings itself.
- Buttons to zoom the map to the area, to **Edit** its corners (drag a corner
  to move it, drag a midpoint to add one, Delete removes the selected
  corner), and to stop watching it.

Watch areas are drawn on every map as thin outlines in their colour, with
their names along the inside of the top edge and their sectors dashed inside.
The colours stay clear of the vessel tag colours and of alert red and amber in
Day, Dusk and Night. **Watch areas** in the layer stack's mariner overlay
plane hides them from the map without forgetting them.

Areas, sectors, limits, reporting lines and **My sectors** are saved in your settings and come
back when SoundCharts starts. SoundCharts asks the AIS sources for vessels in
every watch area, at any zoom, as it does for the map's view. For the design,
see [Shore watch (VTS)](../../docs/design/vts-watch-ux.md).

### Encounters between vessels

The **Encounters** tab of the **Watch** panel lists pairs of vessels predicted
to pass within an area's limits of each other. It needs a watch area and
**AIS targets**, not the own ship.

**MY SECTORS** lists the pairs in your sectors, soonest first. **OTHER
SECTORS** lists the rest in grey; they aren't counted and don't make
notifications. The vessel in your sector is named first. A row shows how the
vessels meet (meeting head-on, crossing or overtaking), the sector or area, the
predicted distance and the time to it. SoundCharts doesn't say which vessel
gives way.

Select a row to see both vessels, the place and the limits that apply, and to:

- **Acknowledge** or **Mute…** the pair, as for the own ship's alerts.
- **Ignore this pair…** until a vessel leaves the area, or for 30 minutes,
  1 hour or 2 hours. Use it for two vessels working together.
- **Show on chart** to center the map on the closest approach. Double-clicking
  the row does the same.

On the map, both vessels are ringed and a line joins their predicted positions
with the distance and time. While a row is selected, both course vectors end at
the closest approach.

Tugs, pilot vessels, port tenders and vessels towing are quiet near vessels of
other types. To change that, uncheck **Keep tugs, pilots and tows quiet** in
**Areas**. Quiet and ignored pairs are counted at the bottom
of the tab; choose **Show** to list them, and **Stop ignoring** to let a pair
alert again.

New encounters share the close approach notification with the own ship's
alerts. The **Watch** icon counts them, and the **Vessels** icon counts the own
ship's. **TRAFFIC** shows **Watch clear**, the number of encounters, or both
counts while the own ship is on; its tooltip lists them by sector.

### Reporting lines and reports

A vessel that crosses a reporting line must report to the watch. A new area
takes the calling-in points in it from the loaded charts: a charted line as it
is, and a charted point as a line through it, half a nautical mile each side.
If you load the chart later, choose **Find on charts** in **Areas**. **Draw a
line** adds your own: click two or more points, then press Enter or choose
**Done**.

Each line in **Areas** shows who must report and when a report is overdue. The
gear button opens its settings:

- **Name**.
- **Overdue after (min)**: 5 minutes unless you change it.
- **All vessels must report**. Clear it to choose vessels by length or by
  ship type. A charted point that names vessel or cargo categories starts with
  the matching ship types.
- **Move on the map**: drag the line's points. A line charted as a line can't
  be moved.

The **Reports** tab lists the vessels that crossed a line. **DUE** has those in
your sectors, overdue first, with the line, the direction, the time and the
VHF channel and call sign to expect. Choose **Reported** or **Not required**;
the report moves to **ANSWERED**, where **Change** gives the other answer.
**OTHER SECTORS** lists the rest in grey; they aren't counted.

On the map, each line has the chart's calling-in symbol in its middle. It's
grey when nothing is due, amber with a count when a report is, and red when
one is overdue. A line made from a point is dashed, with a handle at each end.

Overdue reports are counted on the **Watch** icon and in **TRAFFIC**, which is
amber when nothing else needs you. They don't make a notification.

**TRAFFIC LOG** keeps every crossing, area entry and exit, and answer until
SoundCharts closes. The tab shows the latest 50 entries; **Export CSV…** saves
them all, with times in UTC.

### Vessels at anchor

The **Anchored** tab lists the vessels at anchor in your watch areas: those
that report At anchor, and those that stay under 0.5 kn for 5 minutes away from
a charted berth. SoundCharts takes where a vessel was when that began as its
anchor position, and draws a **swing circle** around it: the vessel's length
plus 0.1 NM.

| State | When | Notification |
|---|---|---|
| **Dragging** | Outside its swing circle for 1 minute. | Yes |
| **Alert** | Anchored in a fairway or a traffic separation scheme, outside any anchorage. | Yes |
| **Notice** | Outside every charted anchorage, where the area has one. | No |
| **At anchor** | Otherwise. | No |

**MY SECTORS** lists the vessels in your sectors, dragging first. **OTHER
SECTORS** lists the rest in grey; they aren't counted and don't make
notifications. The anchorages, fairways and berths come from the loaded S-101
and S-57 charts.

Select a row to see when the vessel anchored, its circle and where it is now,
and to:

- **Acknowledge** its alert. It comes back if the vessel stops dragging and
  starts again.
- **Edit swing circle…**: set the radius, choose **Use length + 0.1 NM** to set
  it back, or choose **Move circle to vessel** once the anchor holds in a new
  place. Both last until the vessel gets under way or SoundCharts closes.
- **Show on chart** to center the map on the vessel. Double-clicking the row
  does the same.

On the map, each circle is dashed with an anchor in its middle, red while the
vessel drags. Uncheck **Show swing circles on the map** to keep only those of
dragging vessels and of the selected one.

Dragging vessels and vessels anchored in a fairway share the close approach
notification, and are counted on the **Watch** icon and in **TRAFFIC**. They
can't be muted.

### Start from or shadow an AIS vessel

Own ship can use a live AIS vessel in two ways. Select a vessel and choose
one in the **Object information** panel or the **Vessels** panel's detail
pane:

- **Start from this vessel** copies the vessel's position, course, speed and
  dimensions once. Own ship then sails on its own and you steer it: later
  reports from the vessel don't move it.
- **Shadow this vessel** puts own ship on the vessel. Each new report moves
  own ship to the vessel's position, course and speed, until you release it.
  The status bar shows **AIS**, and the helm is greyed because the reports
  steer.

While own ship starts from or shadows a vessel:

- The vessel is hidden from the AIS overlay, the **Vessels** list and traffic
  alerts, so it isn't drawn twice and own ship doesn't alert against itself.
- The **Own ship** row shows **Started from** or **Shadowing** and the
  vessel's name, or **Waiting for** and the vessel's name until its first
  report arrives.
- A shadowed vessel that stops reporting is lost after 1 minute if its last
  report had it moving faster than 2 kn, else after 6 minutes. AIS vessels
  under way report every 2 to 30 seconds, and slow, anchored or moored ones
  every 3 minutes. Own ship then dead-reckons on the vessel's last course and
  speed, and the **Own ship** panel says **Lost N min ago, dead-reckoning**.
  When the vessel reports again, own ship goes back onto it.
- **Release** lets go of the vessel. It is in the **Own ship** panel's
  **Source**, in **Object information** on own ship, on own ship in the
  **Vessels** panel, and in the map's context menu on own ship (**Release**
  and the vessel's name). Choosing **Simulated** or turning own ship off does
  the same. Own ship stays simulated at its current position, course and
  speed, at the dimensions in **Settings** > **Vessels**, and the vessel shows
  again.
- The choice is saved. At the next start own ship is back where it was, held,
  and the vessel stays hidden. A vessel own ship started from isn't copied
  again; a shadowed vessel's next report moves own ship onto it.

See [Steerable own ship](../../docs/design/steerable-own-ship.md).

### Forward-looking sonar

The **Sonar** panel draws what a forward-looking sonar sees of the seabed ahead
of own ship, and checks the water ahead. Its depths are shown beside the charted
ones and never replace them.

- Turn **Forward-looking sonar** on. Pings come from a simulator over the loaded
  charts, from sonars on the network, from an add-in, or from a recording. **INPUTS** shows what
  each one is doing and has its switch, and **Set up inputs…** opens **Settings**
  > **Vessels** > **Sonar inputs** to add and change them. Own ship must be on,
  except for a recording.
- All live inputs that are on add to one swath. Simulators and recordings are
  used on their own.
- **Swath shows** draws observed depths, their difference from the chart, or
  nothing. Every pane of a split map draws the same swath, under the chart's
  lines and symbols.
- **WATER AHEAD** says how much of the water ahead the sonar has seen and what it
  found there. Too little water, or a seabed more than 1 m shallower than the
  chart, also raises an alert with the bearing, range and depths.
- Selecting a place in the swath shows **Observed sonar depth** in **Object
  information**, with the charted depth, the difference, the confidence and the
  age.
- **Add shoal ahead** puts a simulated shoal in front of own ship, to try the
  alerts.

Sonar support hasn't been tested with sonar hardware, and no manufacturer's
protocol is decoded. See [Forward-looking sonar](../../docs/live-sonar.md).

### Pick vessels and other live features

Select (or, on touch, press and hold) an own-ship or AIS symbol to identify it.
The **Object information** panel shows a **DYNAMIC FEATURES** section above the
dataset hits, with the source, the kind of feature, when it was last updated,
its position, course, heading and speed where known, and all its attributes.
One selection shows everything under the pointer. An AIS target shows the
**Vessels** panel's detail and buttons instead of its attributes, and **Show in
Vessels** selects it there. The hit radius is 12 device pixels, the size of the
AIS symbol's outer disc. See
[Dynamic source pick](../../docs/design/dynamic-source-pick.md).

## Manage catalogues

Each product is drawn with a feature catalogue and a portrayal catalogue. The
**Catalogues** panel (the open-book icon in the activity bar) lists every
product the viewer knows, with both its catalogues on one row: "Feature 2.0.0
· Portrayal 2.0.0" and how many of its datasets are loaded. Tags show only
what isn't the default: *Custom*, *Command line*, *Not built in*, a problem
count in red, or *Missing* in amber. Rows select and highlight like the
other lists in the viewer. Filter by product or name, or use the pills: **All**,
**Loaded**, **Changed** (anything not built in) and **Problems**, which shows
only while there are some. The activity's badge counts the products with a
problem.

Select a product to see, for each catalogue, its version, where it comes from
(*Built-in*, *Custom*, *Custom, this session* or *Command line, this session*),
its path, and what it overrides. A catalogue that failed to load says why and
what draws instead, with **Show in Logs**.

- **Add catalogue…** takes a feature catalogue XML file, a portrayal
  catalogue's `portrayal_catalogue.xml` (for its folder) or a portrayal
  catalogue ZIP package. It reads the product and kind from the content, then
  shows what it replaces and how many loaded datasets are redrawn. Clear
  **Keep using it after restart** to use it for this session only. A
  catalogue for a product the viewer doesn't include adds the product.
- A row's **⋯** menu has **Replace feature catalogue…** and **Replace
  portrayal catalogue…** (the same, with the product fixed), **Revert to
  built-in**, **Show in Finder** (Explorer on Windows), **Open in Chart
  reference** and **Open in eXaminer** ("published edition" when the feature
  catalogue in use is custom).
- A custom catalogue's details have **Reload**, to read it from disk again
  after an edit, **Revert to built-in** and **Show in Finder**. A product
  that isn't built in has **Remove product**, and while it has no portrayal
  catalogue, **Add portrayal catalogue…**.

Every change applies at once: the product's loaded datasets are redrawn and a
notification says so, with **Undo**. Catalogues given with
`--feature-catalogue` and `--portrayal-catalogue` show as *Command line, this
session*; restart without the flag to stop using one.

### Catalogue editions

A product bundled at more than one edition (today S-101, at 2.1.0 and 2.0.0)
has an **Edition** group at the top of its details. Its chooser decides which
bundled edition draws the product's charts:

- **Latest (2.1.0)**, the default: every chart is drawn with the newest
  edition, and charts made for an older one are converted when they load.
- **Match each chart's edition**: each chart is drawn with the edition it
  was made for. A chart made for an edition the viewer doesn't include, or
  that declares none, uses the latest. The row is tagged *Matches charts*.
- Under **Always use**, a version: every chart is drawn with it. The row is
  tagged *Pinned* and the details have **Use latest**. A chart made for a
  newer edition is drawn as-is, so its row's second line stands out.

Under the chooser, **Included** lists the bundled editions and **In use**
says which of them draw the loaded datasets and how many were converted. A
choice applies once the chooser has been still for 300 ms, so moving through
its items with the arrow keys redraws once. It redraws the product's
datasets and is kept after restart, with **Undo** in its notification. A pinned edition that a later
version of the viewer no longer includes is kept, tagged *Pin unavailable*,
and charts are drawn with the latest until you choose again.

The **Chart reference** follows the chooser: it describes the pinned
edition when one is pinned, and the latest otherwise, including under
**Match each chart's edition**. It has no edition picker of its own.

`--catalogue-version <VERSION>` (`latest`, `match` or a bundled version)
sets the edition for this session only: the chooser is disabled and the row
is tagged *Command line*. A custom or command-line catalogue still draws
instead of the bundled edition for its kind.

A dataset's row shows its edition after the product: "S-101 · 2.1.0", or
"S-101 · 2.0.0 chart, drawn with 2.1.0" when it was converted. An S-57 cell's
row reads "S-57 · drawn with S-101 2.1.0": S-57 cells are translated to the
latest S-101 edition's types, so the Edition setting doesn't change them. The Dataset
tab of the inspector has an **Edition** field, the edition the dataset
declares, and **Drawn with** names the edition that drew it, with a line when
it was converted. That line and the row's tooltip say how many of the chart's
values the newer edition doesn't have and leaves out ("3 values that 2.1.0 no
longer has are left out."); the count is taken off the UI thread while the
cell loads. Over MCP, `set_catalogue_version` does the same as the
chooser. See the design note
[Catalogue versions UX](../../docs/design/catalogue-versions-ux.md).

## Settings

Open **Settings** from the gear icon in the activity bar. Settings are grouped
into categories:

| Category | What it contains |
|---|---|
| **General** | **Language**, **Distance Units** and **Time Format**. See [UI language](#ui-language). |
| **Appearance** | **Accent Color**, **Chrome Theme**, **Color Profile** (Day, Dusk or Night), **Symbol Scale** and **Text Scale**. |
| **Chart display** | **Map** (**Basemap**, **Out-of-scale dataset outlines**, **Overscale indication**) and **Mariner Settings**. |
| **Vessels** | **Own Vessel**, **Close approach alerts** and **AIS Overlay**. |
| **Integrations** | **MCP Server** and **S-100 Feature Catalogue eXaminer**. |
| **Advanced** | **Base-plane rendering** (scene mode, performance profile and tile cache tuning) and **Maintenance**. |
| **Keys & certificates** | **Identities**, **Trusted authorities** and **System IDs**. |

**Advanced** > **Maintenance** has **Clear caches**, which deletes the on-disk
render caches and keeps your settings, and **Reset all settings**, which
returns SoundCharts to a just-installed state. Both restart SoundCharts.

### UI language

SoundCharts' own text follows the system's language, or the one chosen in
**Settings** > **General** > **Language**. A change applies after a restart,
which **Restart now** does. To try a language for one run, start SoundCharts
with [`--language <TAG>`](#options).

| Language | Tag |
|---|---|
| English | `en` |
| Chinese (Simplified) | `zh-Hans` |
| Czech | `cs` |
| Danish | `da` |
| Dutch | `nl` |
| Finnish | `fi` |
| French | `fr` |
| German | `de` |
| Greek | `el` |
| Italian | `it` |
| Japanese | `ja` |
| Korean | `ko` |
| Norwegian Bokmål | `nb` |
| Polish | `pl` |
| Portuguese (Brazil) | `pt-BR` |
| Spanish | `es` |
| Swedish | `sv` |
| Turkish | `tr` |

> [!IMPORTANT]
> The translations are made by machine, with Claude, and no person has reviewed
> them. If a warning, a setting or a unit doesn't make sense, check it in
> English. To correct one, see [Translations](../../docs/translations.md).

A system in any other language gets English.
A regional form is shown in its main language (`fr-CA` in French). Norwegian
systems set to `no` or Nynorsk (`nn`) are shown in Bokmål (`nb`), until there's
a Nynorsk translation. Other Portuguese systems are shown in Brazilian
Portuguese (`pt-BR`) in the same way.

Some text is in English in every language:

- the technical reason after an error, and a few other messages from the libraries
- names and descriptions from the S-100 feature and portrayal catalogues, such
  as those of features, attributes and symbols
- text with no translation yet

The setting doesn't change:

- chart text, which follows **Settings** > **Chart display** >
  **Preferred Languages**. **System language** in that list stays the operating
  system's language.
- numbers and dates, which follow the system's format.
- what MCP tools and the logs return, which is in English. See
  [Language of the output](../../docs/mcp-server.md#language-of-the-output) for
  the tools that report what's on screen.

The files behind a language are `Resources/Strings.<language>.resx` and
`LibraryText.<language>.resx` beside `LibraryText.resx` in
`EncDotNet.S100.Collections`. The build lists the language in Settings, and the
publish workflow declares it in the macOS app, so that it can also be chosen in
macOS System Settings. Record the state of each translation with the
[Translations tool](../../tools/EncDotNet.S100.Translations/README.md), which
also lists what's left to translate.

The built-in online catalogues and live sources are saved under their English
names and translated when they're shown, by `KnownSourceText` and
`LocalizedText.OfSource`. A name the user gave is shown as it is.
The Validation tab's titles are translated the same way, by `RuleTitles`,
and by `FindingMessages` the findings' messages and the warning about swapped
latitude and longitude; rule ids aren't.
A vessel alert's sentence is translated when it's shown, from
`LocalizableSummary`. Fleet alerts compare the English `Summary` to tell a new
danger from one the user dismissed, so never put translated text there.
`DatasetEntry.DisplayName` identifies a dataset to the MCP tools and stays in
English; views bind `ShownName`.

A tool that returns text from `Strings` reads it inside `Strings.InEnglish`, which
makes the text again from its facts. Text that's kept after its facts are gone,
such as why a catalogue failed to load, is a `KeptText`, in both languages. Only
read inside `InEnglish`: anything stored there would stay in English on screen.

### Keys and certificates

**Settings** > **Keys & certificates** holds what SoundCharts uses to prove who
you are and to decide whom to trust:

- **Identities**: MCP client certificates and their private keys, from the MCP
  management portal. **Import identity…** reads a `.p12` file or a PEM
  certificate and key, shows what the certificate says (MRN, vessel
  attributes, issuer, the authority it chains to, validity and key) and asks
  for a name. The identity in use is presented to SECOM services that ask for a
  certificate. A row warns when its certificate ends within 30 days, has ended
  or was revoked; the same warning appears next to the category name. A revoked
  identity that's in use stops being used straight away. Each identity has a
  reference ID (`sc-ident:…`) that the `set_secom_identity` MCP tool accepts.
- **Trusted authorities**: the built-in MCP root, which you can turn off but
  not remove, and roots you add from PEM files with **Add from file…**.
- **Protected data**: the system IDs and permits that open protected (S-100
  Part 15) datasets. See [Protected exchange sets](#protected-exchange-sets).

Private keys are kept in the platform key store: the Keychain on macOS, the
Windows certificate store on Windows, and on Linux .NET's certificate store
under `~/.dotnet/corefx/cryptography/x509stores`, which only file permissions
protect. `--ephemeral` runs keep them in memory. The `--secom-identity`
command-line option overrides the identity for its run, shown as a **From
command line** row. **Reset all settings** also deletes stored identities'
keys.

### What's saved between sessions

Settings are stored as JSON in `settings.json`, in an `EncDotNet.S100.Viewer`
folder in your per-user application-data folder. Saved settings include:

- Recent files.
- Panel layout: which panels are open in each dock, and divider positions.
- The main window's size, position and maximized state. The first time,
  SoundCharts opens at 80% of the primary screen's working area, centered, or
  maximized on screens smaller than 1366×768. After that it restores the last
  placement. If that placement is no longer visible, for example because its
  monitor was unplugged, the window moves to the primary screen. `--ephemeral`
  runs, and runs that turn on MCP from the command line, use a fixed 1100×700
  window and leave the saved placement alone.
- Palette and display category.
- Your saved views and the current view.
- Hidden viewing groups, display-plane toggles and the ice display mode.
- Mariner settings, depth and distance units.
- Whether own ship is on, its position, ordered course and speed, turn rate,
  vessel dimensions and any AIS vessel it started from.
- Close approach alert limits.
- The forward-looking sonar's settings and inputs, and whether it's on. Simulated shoals and
  the swath aren't saved.
- Tags and notes on vessels until they expire, tags you made, and which tags
  are automatic.
- The basemap and the base-plane rendering settings.
- Update-check preferences.
- Whether the MCP server is on, and its port.
- References to imported identities and the identity in use, trusted
  authorities you added and built-in roots you turned off. Never a private key
  or password.

Routes are saved separately in `routes.json`, and Library collections in
`collections.json`. SoundCharts migrates settings files from older versions;
values it doesn't find use their defaults.

## Logs

The **Logs** tab in the bottom dock, next to **Timeline**, lists the last
1,000 messages SoundCharts logged, newest at the bottom. Open it with
**Help** > **Show logs** or by choosing **Logs** in the dock's tab strip; it
never opens by itself. While it's hidden, its tab shows how many warnings and
errors arrived since you last looked.

- Each row shows the time, level, area (such as **Library**, **SECOM**,
  **Updates**, **AIS** or **Datasets**) and message. An identical message
  repeated in a row shows once, with a count such as **×3**.
- Select a row to see its full message, logger category and any exception.
- The level filter hides Debug messages by default. **Verbose** also records
  Debug messages; it changes only what the panel and feedback reports get,
  not the `--verbose` log level or what goes to an OpenTelemetry collector.
  Messages from the libraries under the MCP server and HTTP clients show
  only when they're warnings or errors, so their request-by-request messages
  don't fill the list.
- Type in the search box to show only messages that contain the text.
- The list follows new messages while it's scrolled to the bottom. Scroll
  up, select a message or click in the search box, and the list stays where
  it is while messages keep arriving below, even when the oldest ones drop
  off. A **↓ 12 new** button at the bottom of the list shows how many
  arrived; click it, or press `End`, to jump to the newest and follow again.
- Keys, while the Logs tab has focus: `Cmd+F` (`Ctrl+F`) goes to the search
  box, `Esc` clears the selection and then the search, `Cmd+C` (`Ctrl+C`)
  copies the selected message, `End` follows new messages again, and `↑`/`↓`
  move the selection.
- **Copy** copies the messages shown, **Clear** empties the list and **Send
  feedback** opens the **Report Feedback** dialog, where you can include the
  recent warnings and errors.

Log messages are in English. The list stays in memory and is empty the next
time you start SoundCharts. Recent sessions' logs are also kept in files, for
[crash recovery](#crash-recovery); use `--log-file` to choose a file of your own.

## Report feedback

To report a problem, choose **Help** > **Report Feedback…** or the feedback
button in the title bar, next to the theme toggle. To report an error that has a
[code](../../docs/error-codes.md), choose **Report** next to the code in its
notification, which adds the code to the report. The **Report Feedback** dialog:

- Says that your feedback becomes a public GitHub issue, and what's sent there.
  **How your report is handled** opens the [privacy page](../../docs/privacy.md).
- Asks whether it's a **Problem**, an **Idea** or a **Question**.
- Has a box for **Your feedback** and one for **Technical details**. Change or
  delete anything in them: what you see is what's sent.

An idea or a question has only the SoundCharts version in **Technical details**.
For a problem it also has:

- The code of the error you chose **Report** for.
- The operating system, architecture, .NET version, language and graphics
  backend.
- The products loaded, with the number of datasets of each, and any catalogue
  that isn't built in or didn't load.
- The latest unhandled error, with its [code](../../docs/error-codes.md) if it
  has one, and the versions and last crash-log entry of
  [crashes](#crash-recovery) found at start-up.

These are left out until you select them. You can change the text of each:

| Option | What it adds | Where it goes |
|---|---|---|
| **Include the map area** | The bounds of the map, rounded to tenths of a degree | GitHub page |
| **Include the names of the datasets** | Each dataset's product and name, and whether it's hidden | GitHub page |
| **Include recent warnings and errors** | Up to 200 warnings and errors from the [logs](#logs), and up to 200 from a session that crashed | Text file |
| **Include this screenshot of the application** | The application window or, if that fails, the map. It can show your position, routes, vessel names and licensed charts. Also available for an idea or a question | Picture file |

SoundCharts removes folders, server addresses, credentials, e-mail addresses,
positions and MMSIs from errors and logs. A file's own name stays. It finds them
by their form, so a bare server name, for example, can get through: read the
text before you send it.

Choose how to send the report:

- **Continue on GitHub** opens a filled-in issue page in your browser. You post
  it there, and then anyone can read it.
- **Copy report** copies the text to the clipboard, and **Save report…** saves
  it to a text file with any screenshot next to it. Nothing is sent, and you
  don't need a GitHub account.

GitHub receives the filled-in text as part of the page's address, before you
post the issue, and the address stays in your browser's history. The address is
kept under 3,500 characters, because GitHub refuses longer ones. If a text is
too long, the page gets the start of it. If that's your message, SoundCharts
also copies all of it to the clipboard, so that you can paste it over the text
in the form.

SoundCharts uploads no files. If you included logs or a screenshot, or a text
was shortened, it saves them to the `SoundChartsFeedback` folder in your temp
folder and shows them in your file manager. Otherwise it saves nothing. Attach
them to the issue if anyone may see what's in them. The screenshot is also
copied to the clipboard: paste it with Cmd+V or Ctrl+V. If GitHub reports
"failed to upload image.png", drag the `…-screenshot.png` file into the form's
**Screenshot** field instead.

## About and updates

**Help** > **About SoundCharts** (on macOS, **About SoundCharts** in the
application menu) shows the version, the build's full version with commit and
build date, and whether a newer release is available.

- The version comes from the release tag the build was made from. Local and
  development builds report `0.0.0-dev` and show that update checks aren't
  available.
- The dialog checks the
  [latest GitHub release](https://github.com/philliphoff/EncDotNet.S100/releases)
  and shows either **You're up to date** or **Update available** with the
  version, release highlights, publish date and download size. The check
  doesn't block the dialog, and fails quietly when you're offline. **Check
  now** checks again.
- **Update now** opens the release page so you can download the build for your
  platform. SoundCharts doesn't update itself. **Release notes** opens the
  full notes on GitHub.
- **Skip** stops notifications for that release only. The About dialog still
  shows it, so you can install it later, and later releases are still
  announced.

After start-up, a notification announces a new release you haven't skipped.
**View release** opens GitHub, **Remind me later** dismisses it until the next
check, **Skip this version** skips that release, and **Stop checking** turns
off automatic checks. Automatic checks run at most once a day. Offline
failures, skipped releases and development builds stay silent at start-up.

To test the update check against the real GitHub API from a development build,
set `S100_UPDATE_FORCE=1` before you start SoundCharts. Don't set it in shipped
builds.

### Crash recovery

Some crashes end the process before SoundCharts can record them, such as a
native fault in the GPU or SkiaSharp stack, `Environment.FailFast`, a stack
overflow, an out-of-memory kill or `kill -9`. To catch these, SoundCharts
writes a marker file for each running process (`viewer-session-{pid}.lock`,
in a `crash-markers` folder next to your settings) and deletes it when it
quits normally. At the next start, a marker whose process isn't running means
that session ended abnormally:

- A **Viewer recovered from an unexpected shutdown** notification appears,
  with a **Send feedback** button.
- The version of each session that crashed and the newest entry in
  `viewer-crash.log` are added to the feedback report's technical details. They
  stay there when another error happens later.
- The warnings and errors in the most recent crashed session's log (from the
  rolling logs in the `logs` folder next to your settings, at most 5 files of
  1 MB) are added if you select **Include recent warnings and errors**.

Markers are per process, so this works when you run several copies of
SoundCharts side by side: one copy's normal exit never removes another's crash
evidence. SoundCharts checks whether a process is alive by its ID and start
time, on Windows, macOS and Linux, so a reused process ID isn't mistaken for a
running session. Until a crash has been reported, another copy that keeps
running and logging doesn't delete the crashed session's newest log file,
even past the 5-file limit, so the next launch can still attach its end. At
most 3 such files are kept, and none older than 7 days. `--ephemeral` runs
don't write markers or rolling logs.

Automated runs are often force-quit on purpose, so crash detection is off for
runs started with `--ephemeral`, any `--mcp` option or `--no-crash-notice`.
Those runs don't show the notification, don't write a marker, and leave any
marker from an earlier normal run alone, so a real crash is still reported the
next time you start SoundCharts normally.

## Connect AI agents over MCP

SoundCharts can host a Model Context Protocol (MCP) server that gives AI agents
access to the loaded datasets. It's off by default, listens on `127.0.0.1`
only, and has no authentication. Turn it on with **Settings** >
**Integrations** > **MCP Server** > **Enable MCP server**. The status bar
shows the port and the number of connected clients.

Besides the standard tools, such as `list_datasets`, `describe_feature`,
`sample` and `pick_features`, SoundCharts adds tools that control the
running app:

| Tools | What they do |
|---|---|
| `render_to_image`, `capture_app_screenshot` | Capture the map, or the whole window including panels and the status bar, as a PNG. |
| `await_render_idle` | Wait until the map has finished drawing, so a capture that follows is complete. |
| `get_render_stats` | Report the cost of the last frame: duration, interval and draw calls by style. |
| `set_viewport`, `set_palette`, `set_display_category`, `set_display_mode`, `set_time_step` | Change the map view, palette, display category, display mode (such as the S-411 ice display mode, S-100 Part 9 §11.7) and time step. |
| `set_own_ship` | Position and steer the simulated own ship (`lat`, `lon`, `cog`, `sog`, `heading`, hold and resume), whether or not it's shown. |
| `open_dataset`, `close_dataset`, `close_all_datasets` | Load a file or exchange set the same way the **File** menu does, and report its ID, bounding box and load time, or for a [large exchange set](#large-exchange-sets) how many cells are read on demand; unload datasets by ID. |
| `create_route`, `list_routes`, `get_route`, `delete_route`, `append_waypoint`, `insert_waypoint`, `move_waypoint`, `delete_waypoint`, `set_leg_attributes`, `set_route_info`, `get_passage`, `set_passage`, `undo_route_edit`, `redo_route_edit`, `set_route_edit_mode`, `select_route_item`, `set_passage_card` | Build and edit routes, shown live in the **Routes** panel. Edits are undoable, with the viewer's own edits. |
| `list_panels`, `set_panel` | List the dock panels and their state, and show or hide a panel by ID (such as `Datasets`, `LayerStack`, `PickReport` or `Timeline`). |
| `list_maps`, `set_split_map`, `set_active_map`, `set_map_link`, `set_map_name` | Split the map, list the panes with their views and the datasets each draws, make one active, link their views and name them. The map tools, `get_legend` and `get_depth_basis` take a `map` id to act on a pane other than the active one, and `set_dataset_state` takes one to show or hide a dataset in that pane only. |

The [MCP server](../../docs/mcp-server.md) page has the full tool list, which
tools change state, and an agent walkthrough.

## Automation / agent control

Command-line options start SoundCharts with datasets in a known state, turn on
MCP, and keep a run away from your saved profile:

```bash
mkdir -p /tmp/run
dotnet run --project src/EncDotNet.S100.Viewer -- \
  --ephemeral --mcp --mcp-port-file /tmp/run/mcp.url \
  --bbox 47.5,-122.5,47.7,-122.1 --palette Night \
  --log-file /tmp/run/viewer.log -v \
  path/to/dataset.h5
```

The command line only starts and isolates the process and sets the initial
view. To control a running instance (capture images, change the palette,
category, time, view or own ship, and open or close datasets), use the
[MCP tools](#connect-ai-agents-over-mcp). There is no MCP tool to quit. To end
a run, stop the process from the operating system; SoundCharts ignores
`SIGTERM`, so use `kill -9 <pid>`.

### Options

| Option | Purpose |
|---|---|
| `[datasets]` | One or more dataset files to open. |
| `--mcp` | Start the MCP server for this run, whatever the saved setting. |
| `--mcp-port <PORT>` | MCP port. `0`, the default, picks a free port. Implies `--mcp`. |
| `--mcp-bind <ADDRESS>` | MCP bind address. Use a loopback address. Implies `--mcp`. |
| `--mcp-port-file <PATH>` | Write the MCP endpoint URI to this file once the server is listening. Implies `--mcp`. |
| `--mcp-test-hooks` | Add test-only MCP tools, such as `set_test_clock`, which moves, freezes or speeds up the app's current time. Implies `--mcp`. |
| `--mcp-toolsets <names>` | Serve only these MCP toolsets for this run, such as `route-planning` or `query,routes,map`, overriding Settings. See [Choose toolsets](../../docs/mcp-server.md#choose-toolsets). Implies `--mcp`. |
| `--secom-identity <PATH>` | Present this MCP client certificate (PKCS#12, or PEM with its key) to SECOM services for this run, instead of the identity chosen in **Settings** > **Keys & certificates**. The password, if any, comes from `SOUNDCHARTS_SECOM_IDENTITY_PASSWORD`. |
| `--settings <PATH>` | Use this settings file instead of the per-user one. |
| `--data-dir <PATH>` | Put the settings file and all caches under this folder. You can also set `S100_DATA_DIR`. |
| `--cache-dir <PATH>` | Put only the render caches (portrayal instructions, pattern clips and tiles) under this folder, leaving settings and the Library where they are. You can also set `S100_CACHE_DIR`. `S100_VECTOR_TILE_DISK_DIR` still gives the tile cache a folder of its own (tiles go in its `tiles` subfolder). Performance runs use it to start from empty caches. |
| `--ephemeral` | Use throwaway settings that are never saved. Can't be combined with `--settings`. |
| `--addin-dir <PATH>` | Also look for add-ins in this folder, for this run only: a folder with an `addin.json`, or a folder of add-in folders. An add-in here replaces an installed one with the same id. Repeat it for more folders. See [Add-ins](../../docs/addins.md). |
| `--allow-addin <ID>` | Allow the add-in with this id for this run, without asking and without saving the decision. Repeat it for more add-ins. |
| `--center <LAT,LON>` | Center the map on this position. Needs `--zoom`. |
| `--zoom <LEVEL>` | Web Mercator zoom level, 0 to 24, for `--center`. |
| `--bbox <S,W,N,E>` | Zoom to this WGS-84 bounding box. Can't be combined with `--center` and `--zoom`. |
| `--palette <PALETTE>` | `Day`, `Dusk` or `Night`. |
| `--display-category <CATEGORY>` | `DisplayBase`, `Standard`, `OtherInformation` or `All`. |
| `--basemap <MODE>` | `None`, `Offline` or `Online`. The older values `true` and `false` mean `Online` and `None`. |
| `--time-step <STEP>` | Go to this time step: a zero-based index or an ISO 8601 UTC timestamp. |
| `--sonar-input <SPEC>` | Turn on the [forward-looking sonar](#forward-looking-sonar) with this input for this run only: `simulator`, `udp:PORT`, `tcp://HOST:PORT`, `nmea:udp:PORT`, `nmea:tcp://HOST:PORT`, `recording:PATH` or `https://HOST:PORT`. |
| `--own-ship-pos <LAT,LON>` | Turn on the simulated own ship and place it here. It keeps its speed, so after a restart it stays held unless you also pass `--own-ship-sog`. |
| `--own-ship-cog <DEG>` | Own-ship course over ground, in degrees true, from 0 up to (but not including) 360. Without `--own-ship-pos` it is an ordered course that own ship turns toward. |
| `--own-ship-sog <MS>` | Own-ship speed over ground, in metres per second, 0 or more. |
| `--log-file <PATH>` | Append structured logs to this file. |
| `--crash-log <PATH>` | Write the crash log here instead of `viewer-crash.log` in the system temp folder. |
| `--no-crash-notice` | Turn off crash detection for this run: no **Viewer recovered from an unexpected shutdown** notification, and no crash marker left behind. `--ephemeral` and every `--mcp` option already do this, so you only need it for other scripted runs. See [Crash recovery](#crash-recovery). |
| `-v`, `--verbose` | Log at Debug level. |
| `--language <TAG>` | Show the UI in this language for this run only, such as `en`, whatever **Settings** > **General** > **Language** says. It must be a language SoundCharts is translated into, or `qps-ploc` for development: a made-up language that is accented, about 40% longer and in brackets. Text that stays plain English there isn't localizable, and text without its closing bracket is cut off. |
| `--demo-notifications` | Show sample notifications at start-up, to check how they look. For development. |

### MCP

Because a port of `0` isn't known in advance, use `--mcp-port-file` to find
it. The endpoint is also written to standard output as `[MCP] listening on …`.
A run that sets MCP options on the command line never saves the port to
`settings.json`.

### Isolate a run

`--settings <PATH>` uses another settings file. `--ephemeral` uses a throwaway
settings file that's never written, so command-line overrides and MCP ports
can't change your profile, and parallel runs don't collide.

`--data-dir <PATH>` moves everything SoundCharts writes under one folder: the
settings file, crash markers, and the disk caches (pattern clipping,
portrayal instructions, warm tiles, dataset metadata and the S-57 catalogue
cache). Point it at an empty folder for a fresh instance that you can delete
with one `rm -rf`, or fill the folder first to start with prepared settings or
caches. With `--data-dir`:

- `--settings <PATH>` still moves only the settings file; caches stay under the
  data folder.
- `--ephemeral` loads the folder's settings without saving them.
- An explicit `S100_VECTOR_TILE_DISK_DIR` still sets the tile cache location.

**Settings** > **Advanced** > **Maintenance** clears the same locations while
SoundCharts is running.

### Set the initial view

`--center` with `--zoom`, or `--bbox`, frames the map after the datasets load.
Either one turns off the automatic zoom to the data's extent, so the framing is
the same on every run.

`--palette`, `--display-category` and `--time-step` set the initial display
for this run only; saved values are unchanged. To change them while
SoundCharts is running, use the `set_palette`, `set_display_category` and
`set_time_step` MCP tools.

`--basemap` sets the basemap for the run. Use `None` or `Offline` to work
offline, or to measure dataset rendering without basemap tile activity.

The `--own-ship-*` options apply after the datasets load. `--own-ship-pos`
also turns the own ship on. To move or steer it later, use `set_own_ship`.

### Capture images

Image capture uses MCP, not command-line options. `render_to_image` captures
the map, at any size and pixel density, from a copy of the live map.
`capture_app_screenshot` captures the whole window. Call `await_render_idle`
first so the capture shows a finished frame. The old `--screenshot`,
`--exit-after-screenshot`, `--close-after-screenshot`, `--full-window` and
`--window-size` options have been removed; call `open_dataset`,
`set_viewport`, `await_render_idle` and `render_to_image` instead.

### Example: drive SoundCharts from an agent

1. Start SoundCharts with an isolated profile and a free MCP port, and record
   the endpoint:

   ```bash
   mkdir -p /tmp/run
   dotnet run --project src/EncDotNet.S100.Viewer -- \
     --ephemeral --mcp --mcp-port-file /tmp/run/mcp.url \
     --bbox 47.5,-122.5,47.7,-122.1 \
     path/to/dataset.h5
   ```

2. Wait for `/tmp/run/mcp.url` to appear, and read the endpoint URI from it,
   or from the `[MCP] listening on …` line in standard output.
3. Connect an MCP client to the endpoint. Call `list_datasets`,
   `describe_feature` or `sample` to inspect features and values.
4. To capture an image, call `await_render_idle`, then `render_to_image` for
   the map or `capture_app_screenshot` for the window.
5. When you're done, call `close_all_datasets`, then stop the process with
   `kill -9 <pid>`.

## For contributors

This section is for people working on SoundCharts itself. SoundCharts is one
consumer of the EncDotNet.S100 libraries: the libraries do the
specification-aware work, and the viewer is mainly composition and Avalonia
views.

### Map host and dataset session

The live `MapsuiMapHost` is viewer composition, not a service contract.
Consumers depend on focused interfaces for layer bands, viewport and
navigation, coordinate conversion, snapshot rendering or redraw invalidation.
Late-bound services use typed `ICapabilityAccessor<TCapability>` instances, so
no consumer depends on the whole map host.

- Layer ordering and ownership are in the reusable `MapsuiLayerBands`
  component, and viewport behavior is delegated to `MapsuiMapNavigator`. Both
  work on `Mapsui.Map` without Avalonia.
- The optional `EncDotNet.S100.Renderers.Mapsui.Avalonia` adapter owns
  live-control attachment, dispatcher use, invalidation, coordinate conversion
  and framework capture.
- The viewer keeps automatic zoom after load, capability readiness,
  diagnostics, MCP and feedback policy, render-context construction and host
  lifecycle.
- `MapsuiDatasetLayerSession` owns time registration, product-specific
  snapping and gating, refresh cancellation and render serialization. The
  viewer's timeline is a projection of its time snapshot.

The session reports its render lifecycle and refresh failures as events
(`DatasetRenderStarted`, `DatasetRenderCompleted`, `DatasetRenderFailed`,
`LayersChanged`, `TimeRangeChanged`, `CurrentTimeChanged`). The viewer treats
them as host policy: it projects layer and time state, and logs refresh
failures. `DatasetRenderFailed` is best-effort and written to `Console.Error`,
not shown as a notification. The notifications and localized strings for the
load lifecycle stay in the viewer's own load path.

Loaded rows in the **Datasets** panel project the renderer-neutral
`MapDataset` and `MapDatasetSubLayer` snapshots; commands, localized labels,
selection and exchange-set registration stay in the viewer. Palette, ECDIS,
scale and mariner inputs are combined into the current `MapPresentationState`
before rendering and passed through
`IMapPresentationController.SetPresentationAsync`. `MapsuiDatasetLayerSession`
owns processor-to-layer rendering, replacement and removal, S-98
cross-product order and suppression, active, visible, opacity and sub-layer
state, scale windows, overlap suppression, time-aware registration and gating,
render cancellation, and coalesced time and presentation refreshes.
`MapPresentationState` creates product render contexts for the session.

The view time is per map (split map step 3, #1797). `TimelineRange` projects
the primary session's loaded range, samples, coverage and timed datasets into
the Timeline, plus whether open-ended tide predictions give the view time a
meaning. `MapTimes` keeps each map's time, its mode (Live or Pinned) and its
Live offset, and the time link between maps: linked moves keep fixed offsets,
and one map can be set alone (`SetTimeAlone`). It seeds a new pane from the
active one, drops a closed pane, and runs the one-minute Live tick. Consumers
read an `IViewTime` kind: `ActiveViewTime` (the Timeline, Library, Legend,
DEPTHS and warnings panel), `PickedViewTime` (Object information's charts
and cards) or `MapViewTime` for one map.

Each map's session draws its own map's time (#1798). `MapSessionSet` records a
time per map (`SetCurrentTime(map, time)`, `RefreshTimeAsync(map, …)`), and a
session added later catches up to its map's seeded time before it renders. The
loader re-renders only the map whose time moved, so scrubbing an unlinked pane
leaves the others alone, and the Timeline's drawing progress follows the
active map. `DateDependentDrawingService` and
`NavigationalWarningDrawingService` judge each map at its own time and write
that map's `DatasetEntry.PortrayalTimeIn` (S-98 §12.8.1) and
`HiddenFeaturesIn` (S-98 §12.12); `MapDatasetFor(map)` folds them into the
map's session, and a change in one map re-sets and re-renders that map only.
`NavigationalWarningDrawingService.IsDrawn` and `DrawTime` take the map they
answer for.

Each map's depths are adjusted at its own time (#1799, S-98 Appendix D).
`ChartWaterLevelAdjustmentService` keeps one request per map, built from that
map's time (`Requested(map)`, `RequestChanged(map)`), and what each map has
drawn (`MarkApplied(map, …)`, `CurrentIn(map)`); `Current` is the active
map's, which **DEPTHS** reads. A new pane starts with a copy of the pane it
opens from. `ViewerPresentationCoordinator` passes each request to
`IMapDepthAdjustmentController.SetDepthAdjustmentAsync(map, …)`, which the
loader implements: `MapSessionSet` records the adjustment per map
(`SetDepthAdjustment`), renders every session with the presentation carrying
its own map's adjustment, and re-draws only that map's depth layers. The
loader's presentation carries no adjustment. `AdjustedAreaBoundaryController`
draws each pane's edge from that pane's applied state, and
`DepthBasisService.EvaluateFor(map, …)` reads another map at its own time.

Readers of the active map's time (#1803) take `ActiveViewTime`, whose
`Changed` fires on a switch to a map at another time: the Library's at-time
filter, the warnings panel, `LayerTimeCoordinator`, the Legend (which
rebuilds its "No data at …" header on it) and `RoutesService.ViewTime`, so a
route without a departure is re-checked only when the new active map's time
differs. `FollowPassageService` records the map active when it's turned on
(`FollowedMap`) and sets that map's time. Predicted tide and current stations
are `ITimeDependentDynamicSource`s: `DateDependentDrawingService` gives their
live entries each map's `PortrayalTimeIn` (re-set on a move to another
minute), and `DynamicSourceProcessor` draws `FeaturesAt(portrayal time, map
id)`, so each session draws its own map's values. The map id comes from
`MapSessionSet`, which gives each session a presentation with its map's
`MapId`; `TideStationsOverlay` gives both sources every map's own viewport
from `IMapViewportSet`, so each pane draws the stations in its own view
(#1836). `CurrentFeatures` (picks, Legend, MCP) stays at the active map's
time and view.

`MapTimeViewModel` is one pane's time (#1801): the header chip's text and
**LW**/**HW** tag, its menu (`BuildMenu`; the tide jumps use
`ITidePredictionsInView.StationFor` and `ITidePredictor.FindExtremes`), and the
pane's stamp. A map is in real time only when it's Live at a zero offset.

### Viewer coordinator boundary

`DatasetLoaderService` is a thin viewer coordinator. The reusable dataset
render lifecycle (processor-to-layer rendering, replacement, ordering, visible
and active state, S-98 composition, time gating, render-context construction,
render serialization and cancellation, and processor ownership) lives in
`MapsuiDatasetLayerSession` and `DatasetProcessorOwner`, in
`EncDotNet.S100.Renderers.Mapsui` and `EncDotNet.S100.Datasets.Pipelines`. The
coordinator's render methods (`RenderAndReplaceAsync`, `ReplaceLayersAsync`,
`SetPresentationAsync`, and the per-map time refresh) are thin wrappers over that
session. The coordinator still owns viewer host policy:

- **Load orchestration**: product detection (`ResolveSpecOrWarn`), portrayal
  catalogue prompts (`HasRequiredCatalogueOrWarn`), processor construction
  (`CreateProcessorAsync`), and load-generation guarding for concurrent loads
  and reloads.
- **UI defaults**: policies applied after registration
  (`ApplyPostRegistrationPolicies`): collapsing duplicate coverage, hiding
  S-104 gridded surfaces by default, surfacing S-101 update reports, and
  registering S-128 catalogues.
- **Notifications**: progress, success, cancel and error notifications and
  their localized strings (`CreateLoadProgressNotification`, `DriveTerminal`),
  plus recent files and the optional zoom after load.
- **View-model projection**: mapping the session's renderer-neutral
  `MapDataset` and sub-layer snapshots onto viewer `DatasetEntry` view-models
  with localized names and `INotifyPropertyChanged` (`ProjectSessionState`).
  This belongs in the viewer, not in the UI-framework-free session.

### Lazy loading and caches

The on-demand loading of [large exchange sets](#large-exchange-sets) is in
`Services/LazyLoading/` (`ExchangeSetLazyLoadCoordinator`, `LazyCellGate`,
`LruEvictionPolicy`, `CellUsageBand`). Cells are selected by viewport
intersection and a usage-band-to-scale gate, and loaded through a gate with
bounded concurrency. The 50-cell threshold is
`ExchangeSetLazyLoadCoordinator.CellThreshold`. Cells are registered in one
batch with
`DatasetsViewModel.AddRangeFromExchangeSet(IReadOnlyList<ExchangeSetCellRegistration>)`,
backed by `BulkObservableCollection`, so thousands of cells raise one
collection notification instead of one each. `DatasetsViewModel.RemoveEntries` removes
cells that haven't been read in one batch too.

A Library source of downloaded cells is one exchange set per cell.
`IExchangeSetService.OpenSubsetsDeferredAsync` opens all of its sets and then
registers their cells in one batch, so the source also raises one notification.

The **By source** tree in the Datasets panel is a `VirtualizingTreeView`. It
builds only the rows on screen under each source. Use it, not `TreeView` with a
virtualizing panel, for a tree with hundreds of rows under a node: Avalonia's
`TreeView` can lose or change the selection when rows are reused.

A coarse cell whose part of the view is covered by finer cells loads after
them, not alongside them (`LoadTier.Covered`, #1265). The finer cells count
only when the catalogue gives their coverage polygons
(`DatasetEntry.CatalogueCoverage`, for example from the NOAA product
catalogue), they're shown at full opacity, and they draw at the current scale
or are loading as visible cells. `CoveredCellGate` does the coverage test,
ignoring slivers under a pixel wide. The covered cell still loads once the
visible loads and tiles are done, and the queue is ranked again after each
load, so a finer cell that doesn't draw at this scale promotes it back.

Route checks, the voyage checks, the cross section, `host.environment.v1` and the
MCP tools that ask about a place need cells no map may have shown. They call
`CatalogAreaReader`, which adds up what couldn't be read over several requests.
Behind it, `IDatasetCatalog.ReadAreaAsync`
has the coordinator read the cells of an area that haven't been read since the
set was opened (`LoadTier.Requested`): after the cells in view, before
speculative loads, whatever their usage band, and at most
`LazyLoadOptions.MaxAreaCells` for one request. Moving the map doesn't cancel
them. `ViewerDatasetCatalog` keeps a cell's data after it's unloaded, so an
unloaded cell isn't read again. Nearly all of a loaded cell's memory is what
draws it, so a request keeps only `LazyLoadOptions.RequestedRetention` of the
cells no map wants loaded, and unloads the rest as it goes. A cell that fails is reported, and is tried
again only when it comes into view. `IDatasetCatalog.ListUnread` names the cells
not read yet, for an answer about the whole catalog.

These still use only the cells read so far: the Watch panel's drawn areas and
**Find on charts**, the grounds and fairways that anchor alerts are judged by,
and the sonar's chart comparison.

The S-57 catalogue descriptor cache is `Services/Caching/DiskS57CatalogCache`,
stored under `caches/S57CatalogCache` and keyed by the `CATALOG.031` file's
modified time and size. The Library's index and catalogue caches are
`CollectionIndexCache` and `CollectionFeedCache`.

### Related libraries and design notes

Start with the library that does the work you're changing:

- Pipeline framework and shared types:
  [EncDotNet.S100.Core](../EncDotNet.S100.Core/README.md)
- Per-product processors and the S-98 interoperability rules:
  [EncDotNet.S100.Datasets.Pipelines](../EncDotNet.S100.Datasets.Pipelines/README.md)
- Per-product readers and validation rules: the `EncDotNet.S100.Datasets.S*`
  projects
- Vector, coverage and dynamic-feature renderers:
  [EncDotNet.S100.Renderers.Mapsui](../EncDotNet.S100.Renderers.Mapsui/README.md)
- Optional Avalonia live-control adapter:
  [EncDotNet.S100.Renderers.Mapsui.Avalonia](../EncDotNet.S100.Renderers.Mapsui.Avalonia/README.md)
- MCP server:
  [EncDotNet.S100.Mcp.Tools](../EncDotNet.S100.Mcp.Tools/README.md) and
  [EncDotNet.S100.Mcp](../EncDotNet.S100.Mcp/README.md)

Design notes for features that cross several projects:

- [Dynamic feature sources](../../docs/design/dynamic-feature-source.md)
- [Own-ship symbology](../../docs/design/own-ship-symbology.md)
- [S-98 interoperability](../../docs/design/s98-interoperability.md)

The `.resx` string convention and the tooltip, accessibility,
splitter and panel rules for viewer UI are in
[`.claude/rules/viewer.md`](https://github.com/philliphoff/EncDotNet.S100/blob/main/.claude/rules/viewer.md).
The app icon and installer art are described in
[Branding assets](Branding/README.md).
