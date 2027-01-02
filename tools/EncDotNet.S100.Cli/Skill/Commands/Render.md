#### Agent guidance

Choose exactly one input form:

1. `render <dataset> <output>` for one dataset.
2. Repeated `--layer <path>` (or a `--layers-from <file>` list) plus an
   output for an explicit composite.
3. A positional exchange set, or `--from`/`--exchange-set`, for automatic
   exchange-set discovery.

The S-98 authority determines cross-product display-plane order; repeated
`--layer` order is only a within-plane tiebreak. Composite forms do not apply
S-101 sequential updates. Unsupported or missing exchange-set
members, and protected ones no permit opens, are skipped with warnings.

Use `--bbox` or the `--center` plus `--scale` pair for an explicit
single-dataset or composite viewport. Gridded S-102, S-104, and S-111 products
sample only the intersecting region; projected grids transform the WGS-84
request into their native CRS before sampling. Positioned S-104 DCF1/8 and
S-111 DCF1/3/8 station/node datasets render point glyphs using their exact
time axis. Viewport options are rejected
for display-list JSON because `--format json` describes vector portrayal
instructions, not pixels.

`--source <id>` (composite forms only, with `--bbox` or `--center`/`--scale`)
draws a live data source from `s100 sources` above the datasets. It waits up to
`--source-timeout` seconds for first data and is left out with a stderr warning
if none arrives. Keys come only from environment variables.

On Linux, Chinese, Japanese and Korean text needs a font that has it under
`/usr/share/fonts` (for example `fonts-noto-cjk`); otherwise it is drawn as
empty boxes.

Use `info` first to discover time-step indices and S-411 display modes.
`ice-navigational` is only a provisional visual preview and is not a
POLARIS/RIO risk calculation.

`--catalogue-version` chooses which bundled S-101 catalogue edition draws the
chart: `latest` (default; older charts are converted forward), `match` (the
chart's own major.minor when bundled) or a bundled version such as `2.0.0`
(drawn as-is). When it isn't `latest`, a `Drawn with S-101 <edition> (...)`
line reports the choice. A version that isn't bundled fails validation with
the bundled versions listed, newest first.

`--chart-theme` selects the visual portrayal theme for S-101 and S-57 charts:
`ecdis` (default) or `paper` (IHO S-4 / INT 1 paper-chart overlay layered over
the active S-101 portrayal catalogue without modifying bundled assets).

`--sheet` wraps the rendered chart in a traditional IHO S-4 / INT 1 nautical
paper-chart surround: a double-line graduated latitude/longitude neatline border
with DMS labels, a dual-ring magenta compass rose, a linear scale bar in
nautical miles and metres/kilometres, and a framed title and metadata block.
Metadata (title, chart number, edition, sounding datum, and `MagneticVariation`
features) is read from the dataset automatically and can be overridden with
`--title` and `--magnetic-variation <degrees>`. Use `--dpi <dpi>` (default 150)
for physical scale calculation and PDF page dimensions, and `--no-compass-rose`,
`--no-scale-bar`, or `--no-title-block` to omit individual surround elements.
`--format pdf` (or a `.pdf` output path) writes a single-page PDF document,
either standalone or as a vector chart sheet with `--sheet`. `--sheet` is
rejected with `--format json`.
