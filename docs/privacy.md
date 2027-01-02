# Privacy

SoundCharts has no account, no analytics and no advertising, and it doesn't
upload crash reports. The project runs no server that collects data about you.
This page says what SoundCharts sends to other services, what it keeps on your
computer, and what happens to a feedback report.

SoundCharts is an open-source project, maintained on GitHub by
[philliphoff](https://github.com/philliphoff).

## Feedback reports

**Report Feedback** sends nothing until you choose **Continue on GitHub**. That
opens a page on github.com with your text filled in. **Copy report** and
**Save report…** send nothing.

### What's in a report

The dialog shows all the text, and you can change or delete any of it. The map
area, dataset names, recent warnings and errors and the screenshot are left out
until you select them. For the full list, see
[Report feedback](../src/EncDotNet.S100.Viewer/README.md#report-feedback).

SoundCharts removes folders, server addresses, credentials, e-mail addresses,
positions and MMSIs from errors and logs. It finds them by their form and can
miss some, so read the text before you send it.

### Who can see it

- **GitHub** receives the text when the page opens, before you post it. It's part
  of the page's address, which also stays in your browser's history.
- **Anyone** can read the issue once you post it, along with your GitHub name.
  Search engines and other services can copy it.

GitHub handles your account and your visit under the
[GitHub Privacy Statement](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement).

### Why it's used

Reports are used to answer you and to fix and improve SoundCharts, and for
nothing else. Sending one is your choice. Where data protection law such as the
GDPR applies, the basis for using personal data in a report is the project's
legitimate interest in fixing and improving the software. You can object to
that, and ask for the data to be removed.

A report stays on GitHub as part of the project's public history until it's
deleted.

### Change or delete a report

- To change your report, edit the issue on GitHub. Earlier versions stay in its
  edit history, where you can delete them one by one.
- To have it deleted, comment on the issue and ask. You don't need to give a
  reason. If you can't comment on it, open a new
  [feedback issue](https://github.com/philliphoff/EncDotNet.S100/issues/new?template=feedback.yml)
  with a link to it. Don't repeat the personal data in your request, because
  that's public too.

Deleting an issue removes it from GitHub, but not from everywhere. It can't
recall the notification e-mails GitHub has already sent, or copies that other
people or services have made.

If a report has a password, key or token in it, change that credential first.
Treat it as known from the moment you posted it.

## What SoundCharts sends

Every service you connect to sees your IP address, and what you ask it for. Its
own privacy policy applies.

### Without being asked

SoundCharts asks GitHub for the latest release when it starts, at most once a
day. The request has no information about you or your computer beyond what any
connection shows. To turn it off, choose **Stop checking** in the notification
that announces a new version.

### When you turn a feature on

| Feature | Service | What it receives |
|---|---|---|
| AIS from the internet | aisstream.io or Open Waters, whichever you add | The area of your map, [an area around own ship](#own-ships-position), the MMSIs of vessels in your fleets, and your key or token if you gave one |
| **Online (OpenStreetMap)** basemap | OpenStreetMap | Which map tiles you look at |
| Online charts, catalogues and SECOM services in the Library | The provider you add | Which lists and files you download, and your SECOM identity if the service asks for one |
| Weather | NOAA and the other weather services you add | The area the forecast covers, which comes from your map when you add it |
| Weather buoys | NOAA's National Data Buoy Center | Which stations are in view |
| Remote AIS, fleet, route and position sources | The address you enter | Your sign-in details and requests for its data. An AIS source also gets the areas and MMSIs in the first row |
| Tide and current predictions | GitHub, or NOAA if GitHub can't be reached | A request for the whole station list, not your position |

Sources you add to the Library are checked again when SoundCharts starts.

[Add-ins](addins.md) are separate programs, often by other people. This page
doesn't cover what they send.

### Own ship's position

An AIS service or remote AIS source gets a box centred on own ship, reaching about 27.5
nautical miles each way, when all of these are true:

- You added it.
- Own ship is on and has a position.
- Close-approach alerts are on, which they are unless you turn them off, or a
  route is active.

The box moves after own ship has moved 2.5 nautical miles, so the service can
work out roughly where you are and follow your passage. This happens wherever
the map is. To avoid it, turn off own ship, or use an AIS receiver on board instead
of the service.

### Telemetry you set up

SoundCharts can export logs, traces and metrics to a collector that you choose.
It does so only when you set an OpenTelemetry endpoint. See
[Observability](observability.md#collect-telemetry-from-soundcharts).

## What stays on your computer

| Data | Where |
|---|---|
| Settings, recent files, routes, Library sources, installed permits | `EncDotNet.S100.Viewer` in `%APPDATA%` (Windows), `~/Library/Application Support` (macOS) or `~/.config` (Linux) |
| Logs of recent sessions: five files of 1 MB, and up to three more for a week after a crash | `logs` in the same folder |
| Downloads and caches | `EncDotNet.S100` in `%LOCALAPPDATA%` (Windows), `~/Library/Application Support` (macOS) or `~/.local/share` (Linux) |
| Tiles from the online basemap | `EncDotNet.S100.Viewer/TileCache` in `%LOCALAPPDATA%` (Windows), `~/Library/Application Support` (macOS) or `~/.local/share` (Linux) |
| Crash log, and files saved for a feedback report | `viewer-crash.log` and `SoundChartsFeedback` in the temporary folder |
| AIS keys and sign-in details for sources you add | The system's password store, or the settings file if there isn't one |

**Reset all settings** in **Settings** > **Advanced** deletes the settings,
identities, permits and drawing caches. It keeps routes, Library sources,
downloads, online basemap tiles and logs. To remove everything, quit SoundCharts,
delete the folders above, and delete its entries in the system's password store.

## This website

The soundcharts.app website uses no analytics. It's hosted on GitHub Pages, and
the documentation loads its fonts from Google Fonts, so GitHub and Google
receive your IP address when you read it.
