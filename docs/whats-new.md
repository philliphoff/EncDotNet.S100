# What's new

This page lists notable changes to the libraries, tools and documentation, by
month. For package versions and release assets, see
[GitHub releases](https://github.com/philliphoff/EncDotNet.S100/releases).

## January 2027

- **Report an error from its notification, and a privacy page.** A notification
  about an error with a code, such as `SND2102`, now has a **Report** link next
  to **Help**. It opens **Report Feedback** with the code filled in. The new
  [Privacy](privacy.md) page says what SoundCharts sends to other services, what
  it keeps on your computer, who can see a feedback report and how to have one
  deleted. **How your report is handled** in the **Report Feedback** dialog and
  **Privacy** in **About SoundCharts** open it.
- **A new Report Feedback dialog that shares less.** Say whether it's a
  problem, an idea or a question, and change any text before it's sent. An idea
  or a question carries only the SoundCharts version. The map area, dataset
  names, recent warnings and errors and the screenshot are left out until you
  select them. Folders, server addresses, credentials and positions are removed
  from errors and logs. **Continue on GitHub** opens a filled-in page, with a
  link short enough for GitHub to accept, and the dialog says that the issue
  will be public. Without a GitHub account, use **Copy report** or **Save
  report…**. The ZIP file and its `diagnostics.json` are gone.
- **Vessel alerts and more in your language.** SoundCharts can now translate
  the sentence that says why a vessel alert fired, such as "Land ahead at 420 m",
  and why a chart's updates weren't all applied, why an HDF5 file can't be
  opened, what's wrong with a collection manifest, and the field names and
  signature results in the Library's details. When an alert fires, repeats or
  clears hasn't changed, and nor has the English wording. `s100`, MCP, add-ins
  and the traffic log stay in English. In the libraries,
  `LiveUkcFinding.LocalizableSummary` and `ComplianceViolation.LocalizableSummary`
  give an alert's sentence as a `LocalizableText`. `S57UpdateMessage.Text`,
  `S101UpdateMessage.Text`, `CollectionManifestProblem.Message` and the result of
  `DatasetPipelineFactory.DescribeUnrecognizedDataset` are now `LocalizableText`s:
  call `ToString()` for the English.
- **Every product's validation messages in your language.** SoundCharts can now
  translate what a finding says is wrong for every product, for an exchange set
  and for datasets that are checked together, and the warning about swapped
  latitude and longitude in the dataset list. Names, codes and values from the
  data stay as they are, and the English wording hasn't changed. `s100` and MCP
  stay in English. In the libraries, `ValidationFinding.Create` makes a finding
  from a `ValidationMessage`, and `ValidationMessage.Join` and `AnyOf` put a list
  in one. `AxisOrderAssessment.BuildMessage`, `GmlUnresolvedGeometryReference.Reason`,
  `GridGeoreferencing.CheckPosition` and the `failureMessage` of
  `ValidationRuleBuilder` are now `ValidationMessage`s, and `CheckPosition` no
  longer takes a `longitudeNote`.
- **S-57 validation messages in your language.** SoundCharts can now translate
  what an S-57 finding says is wrong, as it does for S-101. Object class and
  attribute codes stay as they are. Some messages read a little differently, so
  that each is a whole sentence: a wrong topmark or light colour, for example, is
  now given by its `COLOUR` code with the colour it should be. In the libraries,
  `S58EncodingProblem.Detail` is now `Message`, a whole sentence, and
  `S58ExchangeSet.CatalogueFormatProblems` is a list of `ValidationMessage`.
- **S-101 validation messages in your language.** SoundCharts can now translate
  what an S-101 finding says is wrong. Names, codes and values from the chart stay
  as they are, the details also give the message in English, and search finds
  both. Some messages read a little differently, so that each is a whole sentence:
  a list of attributes, for example, now follows a colon. `s100` and MCP stay in
  English. In the libraries, a rule's `ValidationFinding.LocalizableMessage` keeps
  the sentence and its values apart, and `FindingMessages.Of` gives the message in
  a language.
- **A title for every validation rule, in your language.** All 550 S-57 rules now
  have a short title that says what should be true of the data, such as
  "Depth contours don't cross each other". Before, 530 of them showed only an
  example message in the **Validation** tab. SoundCharts can now translate the
  titles of the rules of every product. The rule's code, such as **S58-77**,
  stays as it is and is shown with the title, and the details also give the title
  in English. Search finds the code and both titles. `s100` and MCP are in
  English. In the libraries, `RuleTitles.Of`
  gives the title of a `ValidationRuleInfo` in a language.
- **Route restrictions and rule conditions in your language.** In a route
  check's findings, SoundCharts can now translate what an area forbids or limits,
  such as "entry prohibited", what kind of area it is, and the kind of buoy,
  beacon or structure near the route. In **Chart reference** and **Why this
  symbol**, it can translate the words around a rule's conditions, such as
  "is less than" and "is not given". The names of attributes, values and
  settings there come from the official catalogue and stay as they are. `s100`
  and MCP stay in English. The **Chart reference** now joins cases that differ
  only by a setting being on or off in every language, not only in English. In
  the libraries, `RouteFindingText` has the words for the codes, and
  `RuleConditionText` takes a `RuleConditionWording` for the language.
- **MCP and `s100` answer in English in every language.** When SoundCharts ran
  in another language, some MCP tools returned translated text, such as the
  Library's status lines, route findings, clearance readings, legends, panel
  names and the reason a catalogue failed to load. They now return it in
  English, and SoundCharts itself stays in your language. `ui_tree`,
  `list_notifications` and screenshots still show what's on screen. On a system
  in another language, `s100` also printed some Library text translated; it's
  now all in English. In the libraries, `LibraryText.InEnglish` reads the
  Library's text in English. See
  [Language of the output](mcp-server.md#language-of-the-output).
- **Online catalogues, live sources and MCP toolsets in your language.** When
  you add to the **Library**, SoundCharts can now translate the names, notes and
  regions of the built-in online catalogues, and the forecast models, parameters
  and datasets to choose from. The names and settings of live sources, such as
  **NDBC observations**, and what each MCP toolset in **Settings** >
  **Integrations** does can be translated too. The names of organisations,
  services and models stay as they are, and so do names you gave yourself.
  Searching the catalogues finds both the translated and the English names.
  `s100` and MCP stay in English. In the libraries, `KnownSourceText` and
  `SourceText` have the words.
- **Legends and map labels in your language.** SoundCharts can now translate the
  rows, captions and group names it words itself in the **Legend** tab: weather
  layers, tropical cyclones, fronts and surface analyses, bathymetry, water
  levels, currents, ice and navigational warnings. Long rows now wrap instead of
  being cut off. On the map, it can translate a tropical cyclone's label, the
  age of a surface analysis and how long ago a vessel was last heard. Names from
  an official catalogue, units, and the **H** and **L** of pressure centres stay
  as they are, and `s100` and MCP stay in English. In the libraries,
  `LegendEntry.LabelText`, `LegendCaptionText` and `LegendTitleText` hold the
  texts beside their English, and `RenderContext.Localize` sets the language of
  what's drawn. The names in `TropicalCycloneStyle`, `SurfaceAnalysisStyle` and
  the weather styles are now `LocalizableText`: call `ToString()` for English.
- **Object information in your language.** SoundCharts can now translate the rows
  and names it words itself in **Object Information**: weather, storms, fronts,
  warnings, water levels, currents, adjusted clearances, radio schedules, weather
  buoys and your own instruments. The names of vertical datums can be translated
  everywhere in the app. Long names and values now wrap instead of being cut
  off. Names from an official catalogue and the text of a
  warning stay as they are, and `s100`, MCP and the logs stay in English. In the
  libraries, `LocalizableText` is a text in English that you can ask for in
  another language. `PickAttribute`, `FeatureInfo` and `DynamicFeatureProperty` have one
  for each name and value they word, and `VerticalDatums.GetText` gives a datum's
  name.
- **Display controls in your language.** SoundCharts can now translate the
  labels of the viewing groups in **Display controls**, the warning that a
  dataset was made for another edition, and the notes on portrayal workarounds
  in the dataset inspector. Labels too long for the panel now wrap instead of
  being cut off. Names that come from an official catalogue stay as they are.

## December 2026

- **Error codes for connections and add-ins.** When a live source, a download, an
  online catalogue or an add-in fails, SoundCharts now says why in its own
  language, with a code from `SND3001` to `SND3107`. `s100`, MCP and the logs give
  the same code in English. See [Error codes](error-codes.md). In the libraries,
  `ConnectionErrors.From` gives a failed connection a code, `AddinErrors` has the
  add-ins' codes, and connection statuses hold a `CodedError` instead of a
  message. A failed `import_route` over MCP is now always in English.
- **Error codes for files.** When a file can't be opened or saved, SoundCharts
  now says why in its own language, with a code and a **Help** link. `s100` and
  the logs give the same code. Files have `SND1001` to `SND1013`, and anything
  unexpected is `SND9001`. See [Error codes](error-codes.md). In the libraries,
  `CodedError.From` gives any exception a code, and a file that no product
  recognises throws `UnrecognizedDatasetException`.
- **Error codes for protected data.** When a permit or a protected dataset can't
  be used, SoundCharts, `s100` and the logs give a code from `SND2101` to
  `SND2109` that's the same in every language. In SoundCharts it has a **Help**
  link. See [Error codes](error-codes.md). In the libraries,
  `DatasetPermitException` and `DatasetDecryptionException` have an `ErrorCode`,
  and their messages start with it. `ErrorCode.GetMessage` gives the reason in a
  language you ask for.
- **Proactive fleet and voyage alerts.** `FleetAlertMonitor` in
  `EncDotNet.S100.Tracking` raises deduplicated alerts for diverted, off-track
  and signal-lost voyages, new or worsened underway passage risks, and IMO
  MMSI rebinds by default, plus opt-in alerts for schedule delays, draft
  discrepancies, vessels going silent and voyage arrivals — without flooding
  for vessels already silent on startup. SoundCharts shows new fleet alerts in
  one coalesced notification with **Acknowledge**, **Mute…**, **Show on chart**
  and **Review findings**, counts them on the **Vessels** badge, and lets you
  toggle each kind in **Settings** > **Vessels** > **Fleet alerts**. Over MCP,
  `get_fleet_alerts` and `acknowledge_fleet_alert` read and acknowledge active
  alerts, and `get_fleet_status` includes per-fleet and per-vessel alert
  counts. See [Fleet and voyage monitoring](fleet-monitoring.md),
  [Fleet alerts](../src/EncDotNet.S100.Viewer/README.md#fleet-alerts) and
  [Fleet tools](mcp-server.md#fleet-tools).
- **External fleet sync (`fleet.provider.v1`).** Connect local fleet add-ins or
  remote HTTPS fleet endpoints in SoundCharts' **Vessels** panel via **Fleet
  sources…** to sync read-only fleets, vessel profiles and planned voyage
  routes. Synced fleets stay available offline with an **Offline** badge when a
  source disconnects. For hosts and add-in authors, `EncDotNet.S100.Addins.Fleet`
  (`AddinFleetFeed`) and `EncDotNet.S100.Addins.Sdk.Fleet`
  (`FleetProvider<TOptions>`) implement the protocol, `dotnet new s100-addin
  --capability fleet` scaffolds a fleet provider, and `s100 addin probe
  --capability fleet` inspects one from the command line. See
  [External fleet sources](../src/EncDotNet.S100.Viewer/README.md#external-fleet-sources)
  and [Create an add-in](create-an-addin.md#serve-the-fleet-capability).
- **Fleet host service (`host.fleet.v1`).** Local add-ins can declare
  `host.fleet.v1` (`builder.UseHostServices(services => services.Fleet())`) and
  read managed fleets, vessel presence, voyage adherence, underway passage risk
  and active fleet alerts through `IHostContext.Fleet`. Combine it with
  `alerts.provider.v1` to build custom fleet monitors or webhook forwarders, as
  in `tools/EncDotNet.S100.Addins.FleetWatch.Sample`. See
  [Add-ins](addins.md#host-services) and
  [Add-in protocol](addin-protocol.md#hostfleetv1).
- **SoundCharts is available in more languages.** Its own text follows the
  system's language, or the one chosen in **Settings** > **General** >
  **Language**: Chinese (Simplified), Czech, Danish, Dutch, English, Finnish,
  French, German, Greek, Italian, Japanese, Korean, Norwegian Bokmål, Polish,
  Portuguese (Brazil), Spanish, Swedish or Turkish. The new `--language` option sets it for one run. The translations are
  made by machine, with Claude, and no person has reviewed them. Messages from
  the libraries, and names from the S-100 catalogues, are still in English. The
  language of names on the chart is a separate setting, **Preferred Languages**.
  See [UI language](../src/EncDotNet.S100.Viewer/README.md#ui-language), and
  [Translations](translations.md) to correct a translation or add a language.
- **Opening a file says so in your language.** SoundCharts' notification names
  the file that opened and, when the chart shows nothing from it, says why, such
  as no warning in force at the time shown. The line under a dataset's name in
  the **Datasets** panel is shorter and translated. In the libraries, the English
  `Info` text of `VectorPortrayalResult`, `CoveragePortrayalResult`,
  `MapsuiDatasetResult`, `MapsuiMapDatasetSnapshot`, `StoredCellScene` and
  `AmlDrawing` is removed. Use `Summary` (`PortrayalSummary`), which holds the
  facts; an `AmlDrawing` has the counts and `UndrawnClasses`.
- **Chinese, Japanese and Korean text shows on Linux.** With a font that has the
  characters installed, such as `fonts-noto-cjk`, chart labels and SoundCharts'
  own text use it; they were drawn as empty boxes. On every platform, labels
  drawn in such a font are now centred and spaced by their real size. In the
  libraries, see `FontFallback` and `FallbackText`. The `s100` container image
  includes such a font, Noto Sans CJK, which adds about 19 MB to it. See
  [Fonts for Chinese, Japanese and Korean text](cli.md#fonts-for-chinese-japanese-and-korean-text).
- **Chinese, Japanese and Korean text shows in more places.** Names of watch
  areas and routes, the outlines of AML cells, SoundCharts' graphs and the legends
  of `s100 tiles serve` draw it too; it could be missing or show as boxes. On
  macOS, Japanese chart names and text are drawn in one font, instead of a
  Chinese one for kanji and a Japanese one for kana.
- **S-101 charts draw everything a feature repeats.** Only the first of an
  S-101 feature's names, light sectors or seabed materials was drawn. All of
  them are now, so names in the preferred language, every sector of a light and
  seabeds such as `S Sh` appear. The colours of a topmark no longer count as the
  mark's own: a north cardinal mark could be drawn with the black, yellow and
  black bands of an east one. S-101 updates to nested attributes are applied as
  S-100 Part 10a §10a-5.1.2 describes, and S-101 files written by
  `s100 s57 convert` number repeated attributes. In the libraries,
  `S101Attribute.Index` is the position among repeats, and
  `S101FeatureView.ComplexAttributes`, which nothing used, is removed.
- **National names on S-57 charts are drawn.** Choosing a language other than
  English in **Preferred Languages**, or with `--national-language`, now draws
  the national names of S-57 cells, such as Chinese ones; they stayed in
  English. S-57 doesn't record the language, so it's inferred from the producing
  agency where that settles it. Otherwise the name is used for any language
  other than English. S-101 text labelled `und` is treated the same way. Object
  Information lists both names and leads with the one you prefer, and now shows
  an S-57 feature's notes. `s100 s57 convert` has a new `--national-language`,
  and S-101 files it writes keep text outside ASCII, which became `?`. In the
  libraries, see `S57NationalLanguage` and `PreferredLanguages.BestMatch`. See
  [National names and texts](s57-to-s101.md#national-names-and-texts).
- **Three-digit soundings are readable again.** With the S-101 2.1.0 catalogue,
  added in 0.32.0, soundings such as 10.3 m and 123 m were drawn with the first
  digit on top of the second, so 10.3 could be read as 8.3. This affected S-101
  and S-57 charts. `DrawingInstructionParser` now keeps `LocalOffset`,
  `Rotation`, `ScaleFactor` and text alignment until a rule changes them, as
  S-100 Part 9a §9a-11.2.2 requires. A few other symbols and labels that follow
  an offset label in the same feature move with it.
- **`open_dataset` opens large S-57 exchange sets.** In SoundCharts, the MCP
  tool reported an exchange set of more than 50 cells as failed, although it had
  opened. It now succeeds: `deferred` counts the cells still to be read, and
  `note` says they're read on demand. Opening a large set whose catalogue lists
  only missing files now fails, instead of listing cells that can't be read.
  `close_dataset` and `close_all_datasets` also close cells that haven't been
  read. Closing a set of thousands of cells, there or in the **Datasets** panel,
  takes seconds instead of minutes. In the libraries,
  `IMutableDatasetCatalog.Remove` and `RemoveAll` return the datasets removed.
  See [Session tools](mcp-server.md#session-tools).
- **The `s100` CLI rejects options it doesn't have.** A misspelt or made-up
  option was ignored; now the command stops and suggests the closest one. A
  script that passed such an option needs it removed. `--symbol-scale` and
  `--text-scale` must be greater than 0. See
  [Text or symbols too small](cli.md#text-or-symbols-too-small).
- **Check route names S-57 and S-401 cells in its footer.** The verdict card
  said "no data loaded for this route" when the route's only charts were S-57 or
  S-401 cells, although the check used them.
- **Depths from S-57 and S-401 cells are named as such.** Check route, its
  findings and **Clearance** tab, the depth in Object Information, `check_route`
  and `s100 route check` called them S-101. In the libraries,
  `ChartedDepth.Product`, `PassageSources.FallbackProducts` and
  `ClearanceDetails.DepthProducts` carry the product, and
  `RouteFindingFormatter.ChartedDepthFromFormat` replaces `ChartedDepthFromS101`.
- **Restricted, caution and other areas from S-57 and S-401 cells are named as
  such** in route check findings, which called them S-101. `product` in a
  `check_route` area finding's details can now be `S-57` or `S-401`. In the
  libraries, `RouteArea.ProductName` and `AreaDetails.ProductName` carry it.
- **Check route covers the whole route in a large exchange set.** In an exchange
  set of more than 50 cells, **Check route** and the MCP tool `check_route` saw
  only the cells the map had shown, so they could miss land, wrecks and shoals
  elsewhere on the route. They now read the cells along the route first. The new
  finding `data.datasets_not_read` names cells that couldn't be read. In the
  libraries, see `IDatasetCatalog.ReadAreaAsync`, `RouteReadArea` and
  `RouteCheckSettings.UnreadDatasets`. See
  [Route checks](route-checks.md#land-drying-ground-and-coverage).
- **More answers cover cells the map hasn't shown.** In an exchange set of more
  than 50 cells, the cross section, the checks of the fleet's voyages and the
  MCP tools `plan_route`, `repair_route`, `get_navigability_grid`, `sample`,
  `sample_cross_section`, `identify_features`, `query_features`,
  `search_features`, `nearest_features`, `list_datasets` and `add_watch_area`
  also used only the cells the map had shown. They now read the cells they need
  first. The cross section notes how many cells on the line couldn't be read,
  and the tools return `datasetsNotRead`. An add-in's `SampleDepthAsync` for
  several points now returns a `SampleDepthResponse`, with `Samples` and
  `DatasetsNotRead`. In the libraries, see `CatalogAreaReader`,
  `IDatasetCatalog.ListUnread` and `RoutePlanRequest.ReadArea`. See
  [Datasets that haven't been read](mcp-server.md#datasets-that-havent-been-read).
- **NMEA recordings replay at the times they were made.** An AIS or position
  input that is a file sends each line when it was received, from the times in
  its tag blocks, its `RMC` and `ZDA` sentences or its AIS base station reports.
  A recording without times still plays at 10 lines a second. In the libraries,
  `NmeaRecording` gives a recording's start, end and line times, and
  `NmeaReplayOptions` has `UseRecordedTimes` and `Start`. See
  [Replay a recording at its own times](../src/EncDotNet.S100.Nmea/README.md#replay-a-recording-at-its-own-times).
- **Removing a live source says what happens to what it reported.**
  `AggregatedAisFeatureSource.RemoveProviderAsync` and
  `AggregatedPositionProvider.RemoveProviderAsync` have a required `forget`
  parameter: `true` takes the provider's vessels, or its last fix, away at once,
  so a recording's don't stay beside live data; `false` is what they did before.
  `AggregatedAisFeatureSource.ForgetVessels` clears every vessel and keeps the
  providers. See [AIS tracking](ais-tracking.md).
- A looping recording of a single line pauses before it starts again, instead of
  repeating without a break.
- **Moving, pausing or speeding up the clock no longer affects the network.**
  Live sources poll, time out and reconnect at real pace, using the new
  `GetRealTime()` extension. `RetryAt` in `AisConnectionStatus` and
  `PositionConnectionStatus` is in real time.
- **Systems and permits in SoundCharts' settings.** **Settings** > **Keys &
  certificates** > **Protected data** keeps the system IDs and permits that open
  protected exchange sets, so a permit no longer has to be inside the exchange
  set. A system ID is kept in the operating system's secret store. Permits are
  checked when you add them and each time they're used, and the list says when
  one is about to expire. When a dataset stays closed, the notification has a
  button that leads to the fix, the exchange set's **Protection** line in the
  **Datasets** panel keeps the reason, and **Open again** opens the dataset once
  its system or permit is there. In the libraries, `TrustAnchorOptions.VerificationTime`
  checks certificates as of a given time, and
  `PermitSignatureVerificationResult.TrustedRoot` is the root that a permit's
  signer chains to. See
  [Protected exchange sets](../src/EncDotNet.S100.Viewer/README.md#protected-exchange-sets).
- **SoundCharts says when the map isn't showing what happens now.** While the
  operational clock is moved, paused or at another speed, or an AIS, position or
  sonar source in use is simulated or a recording, every map shows **Not
  happening now** and what isn't live. It also shows for own ship steered at the
  helm. Click it for the reasons; it can't be dismissed. The new MCP tool
  `get_live_status` returns the same state and lists the sources in use. Close
  approach alerts, the Vessels panel, Traffic ahead and `get_own_ship` now also
  treat a simulated position input as simulated. For add-ins, `host.ownship.v1`
  has a new mode, `OWN_SHIP_FIX_MODE_REPLAYED`, and a simulated position input is
  `OWN_SHIP_FIX_MODE_SIMULATED`. In the libraries, `HostOwnShipFix.Kind` (required)
  replaces `IsSimulated`. See
  [Know when the map isn't live](../src/EncDotNet.S100.Viewer/README.md#know-when-the-map-isnt-live).
- **AIS and position inputs say when they aren't live.** In SoundCharts, a
  recording (`file://`) and a simulated input are marked in the lists of AIS and
  position inputs, and the MCP tool `get_own_ship` returns the position input's
  `kind`. An add-in declares it with `SourceKind`, or `source_kind` in its
  capabilities. In the libraries, `DynamicSourceKind` (`Live`, `Simulated` or
  `Replayed`) replaces `SonarSourceKind` and is required on `AisSourceMetadata`
  and `PositionSourceMetadata`; `INmeaLineSource` has a new `IsLive`. See
  [Dynamic feature sources](../src/EncDotNet.S100.Core/README.md#dynamic-feature-sources).
- **A clock that can be moved, paused and sped up.** In the libraries,
  `AdjustableTimeProvider` in `EncDotNet.S100.Timing` is a `TimeProvider` whose
  timers follow it, for replays and tests, and `VesselPortrayalOptions.Time` is
  the clock a silent vessel's age is taken at. In SoundCharts, vessels, alerts,
  own ship, routes and forecasts follow one operational clock, and
  certificates, downloads and notifications always keep real time. The
  test-only MCP tool `set_test_clock` can now set the clock's speed, and own
  ship follows it. See
  [Adjustable clock](../src/EncDotNet.S100.Core/README.md#adjustable-clock).
- **Route findings use SoundCharts' own wording throughout.** Some route-check
  text, such as hazards in the corridor and areas whose indication is off, came
  from the library and couldn't be translated.
- **Predicted tide and current stations are easier to pick.** In SoundCharts, a
  click anywhere on a station's gauge or current arrow picks it, not only a
  click close to the station's position. In the libraries,
  `IDynamicFeaturePortrayal.GetPickArea` gives a live feature's glyph its pick
  area.
- **Permits from several data servers.** `PermitStore` merges authenticated
  S-100 Part 15 permit files for one or more systems, and reports permits that
  expire within 30 days. `PermitKeyProvider` uses any permit that allows a
  dataset instead of only the first that matches, and reads catalogues that list
  a file name twice. A wrong hardware ID is now detected for every ISO 8211, GML
  and HDF5 dataset, and `ProtectionFailure` says why protected data can't be
  read. `IDatasetKeyProvider.GetCellKeys` replaces `TryGetCellKey`, and
  `DecryptingAssetSource` takes the exchange catalogue instead of `decompress`.
  See [Reading protected exchange sets](protected-exchange-sets.md#use-several-permit-files).
- **SoundCharts opens protected exchange sets.** SoundCharts decrypts S-100
  Part 15 datasets in memory with the exchange set's own permit and the hardware
  ID in the `S100_HARDWARE_ID` environment variable. A dataset that can't be
  opened is left out with the reason, and nothing decrypted is written to
  SoundCharts' disk caches. In the libraries,
  `PermitSignatureVerifier.AuthenticateExchangeSetAsync` authenticates the permit
  an exchange set carries, and `IAssetSource.IsDecrypted` says whether a file is
  decrypted as it's read. See
  [Protected exchange sets](../src/EncDotNet.S100.Viewer/README.md#protected-exchange-sets).
- **`s100` opens protected exchange sets.** With `--hardware-id-file` and
  `--permit`, `render`, `tiles`, `identify`, `validate`, `route check`,
  `fleet check` and `mcp serve` decrypt S-100 Part 15 datasets in memory. A
  dataset that can't be opened is skipped with the reason. In the libraries,
  `ExchangeSet.IsReadable` says whether a dataset can be read unencrypted, and
  the exchange-set validation checks use it. See
  [Protected exchange sets](cli.md#protected-exchange-sets).
- **`s100` reads ZIP exchange sets in place.** `render`, `identify`,
  `route check`, `fleet check`, `tiles` and `mcp serve` no longer extract a
  `.zip` exchange set to a temporary folder. `tiles serve` names a dataset in a
  ZIP by the archive's path followed by the entry's, so with
  `--manage-datasets` it stays removed, or in its layer, when the archive is
  reloaded. A catalogue entry that points outside its exchange
  set is reported as missing. In the libraries, `FileDatasetInput.SourceFile`
  and `IDatasetProcessorFactory.CreateProcessor` open a dataset from an
  `IAssetSource`. See [`render`](cli.md#render).
- **Logging options on every `s100` command.** `--log-level`, `--verbose` and
  `--log-format` work on every command, not only the serve commands. Warnings,
  such as a dataset that's left out, are log entries on standard error: they
  start with `warn:` and a category, and `--log-level error` hides them. The
  `convert` and `feed export` warnings used to go to standard output. `--debug`
  also logs at `debug`, and portrayal and Lua diagnostics are in the
  `S100.Diagnostics` category. See [Logs](cli.md#logs).
- **Log and request metrics export from `s100`.** With
  `OTEL_EXPORTER_OTLP_ENDPOINT` set, `s100` exports its log over OTLP too, at the
  level the log options set and with access tokens masked. The serve commands
  export ASP.NET Core's `http.server.request.duration` and
  `http.server.active_requests` metrics. See [Telemetry](cli.md#telemetry).
- **Request logs for the serve commands.** `s100 tiles serve`, `feed serve` and
  `mcp serve --transport http` log each HTTP request, and the web server's
  warnings and errors. `--log-level`, `--verbose` and `--log-format`, or
  `S100_LOG_LEVEL` and `S100_LOG_FORMAT`, set what's logged and as text or JSON.
  Access tokens are always masked. Client IP addresses are left out unless you
  pass `--log-level S100.Http.ClientAddress=information`; `feed serve` used to
  print them for each download. `tiles serve` and `feed serve` no longer show a
  `--token` value in the URLs they print. In the libraries,
  `S100McpStdioHost.RunAsync` takes an `ILoggerFactory`. See
  [Logs](cli.md#logs).
- **Checks of datasets used together.** `s100 validate` takes several dataset
  files and checks them against each other with IHO S-158:98 Ed 1.0.0, and does
  the same for the datasets of an exchange set. It reports different vertical
  datums, overlapping datasets, and S-102, S-104 and S-111 values that disagree
  with the ENC, and lists the checks the data don't allow under **Not checked**.
  An exchange set that used to pass can now fail; `--suppress "S158-98-*"` leaves
  the checks out. In the libraries, use `S158Part98Rules` and
  `S158Part98ExchangeSetRules`. See [validate](cli.md#validate) and
  [Validate datasets together](validation.md#validate-datasets-together).
- **S-158:100 checks for S-102, S-104 and S-111 files.** `s100 validate` and
  the dataset processors now check the HDF5 file itself against the IHO
  S-158:100 Ed 1.0.0 checks on S-100 Part 10c: 60 of 66, with 44 of the 45
  Critical ones. They cover datatypes, groups, attributes, `Group_F`, grids,
  values and times, for every data coding format. `S158Part100Hdf5Rules` in
  `EncDotNet.S100.Core` holds them, and `s100 validate --list-checks` has a row
  for them. They replace the matching `S102-R-*`, `S104-R-*`, `S104-STATION-*`,
  `S111-R-*` and `S111-STATION-*` rules, often as Critical where those were
  Warnings or Errors; the S-102, S-104 and S-111 package READMEs map the ids.
  `S102DatasetRules.Default` is gone: call `S102DatasetRules.ValidateFile`.
  Station files are now written with `timeIntervalIndex` and without a zero
  `timeRecordInterval`, and S-104 ones with `axisNames`.
  `Hdf5WriteGroup.RemoveDataset` takes a dataset out of a file being built.
- **Routes for fleet vessels in SoundCharts.** Assign an open route to a fleet
  vessel from its detail in the **Vessels** panel or from the route's menu in
  the **Routes** panel, or accept the offer when a received route names a fleet
  vessel. SoundCharts shows whether it's on track, off track, delayed or
  arrived, with the next waypoint, the distance to go and the ETA, draws a line
  from a vessel off its route back to it, and can show Traffic ahead along the
  vessel's route. See
  [Assign a route to a fleet vessel](../src/EncDotNet.S100.Viewer/README.md#assign-a-route-to-a-fleet-vessel).
- **What lies ahead of fleet vessels in SoundCharts.** The rest of each assigned
  vessel's passage is checked as it sails, and again when warnings, weather or
  the schedule change. Its row and detail in the **Vessels** panel say what's
  new and what's worst, and **Review findings** opens the findings from the
  vessel's position on. In `EncDotNet.S100.Navigation`,
  `PassagePlan.FirstLegIndex` and `RouteFinding.WithLegOffset` give a remaining
  passage's findings the full route's leg numbers.
- **Fleets from the command line and over MCP.** `s100 fleet status` listens to
  AIS and reports every vessel of a fleet, heard or not, and `s100 fleet check`
  checks what lies ahead of the vessels on their routes, for reports and CI. The
  new MCP tools `list_fleets`, `upsert_fleet`, `add_fleet_vessel`,
  `get_fleet_status`, `assign_voyage`, `get_voyage_status` and
  `check_fleet_risks` do the same in SoundCharts and in `s100 mcp serve`, which
  takes `--fleet`, `--fleet-source` and `--fleet-routes`. See
  [fleet status](cli.md#fleet-status) and
  [Fleet tools](mcp-server.md#fleet-tools). In the libraries, `FleetPassages`
  gives what a fleet vessel has left of its route, and
  `AggregatedAisFeatureSource.GetStaticVoyageData` what vessels say about
  themselves.
- **Chart Only in SoundCharts.** **View** > **Appearance** > **Chart Only**
  (⇧⌘F, or Ctrl+Shift+F) hides the activity bar, panels, Time HUD and status
  bar so the chart takes the whole window. Panels you ask for still open. With
  full screen (**View** > **Full Screen**, F11, on Windows and Linux) the chart
  takes the whole screen. See
  [Show only the chart](../src/EncDotNet.S100.Viewer/README.md#show-only-the-chart).
- **Easier-to-read vessels, picked anywhere on the hull.** A vessel drawn with
  its true-scale outline is picked by a click anywhere inside the hull, not
  only near its antenna. The outline and course vector are bolder, the outline
  has a halo, and a course vector has a tick at each minute (or 2, 5, 10 ...
  on a longer vector) showing where the vessel will be by then.
- **MCP identify and pick find live feeds in SoundCharts.** `identify_features`
  and `pick_features` now return AIS targets, NDBC observations and predicted
  tide stations, as `s100 mcp serve` already did, and match a vessel anywhere
  inside its drawn hull.
- **AIS targets are picked where they're drawn.** A click, and MCP identify
  at the map's time, hit a vessel at the position the map estimates for it,
  not at its last report, so a vessel drawn as an estimate is easy to pick.
- **No not-for-navigation line in Object Information.** SoundCharts no longer
  starts Object Information with "Weather model data, not for navigation." (or
  a product's own line) for data that isn't S-100, such as weather, CAP
  warnings and AIS; the Library and dataset labels already say so.
  `s100 identify`, `s100 info` and MCP results keep the notice.
- **Add-in SDK for .NET.** `EncDotNet.S100.Addins.Sdk` handles what every
  out-of-process add-in repeats: the socket and `READY` handshake, the
  `AddinHost` lifecycle service, logging and shutdown. An add-in's options
  are a `partial record`, and a source generator writes their schema,
  defaults, binding and checks. See [Create an add-in](create-an-addin.md),
  and [Add-ins](addins.md) for how SoundCharts finds, reviews and starts them.
- **Add-in capability packages and tests.** `EncDotNet.S100.Addins.Sdk.Ais`,
  `.Position` and `.Sonar` give an add-in a provider base class per
  capability: it reports records, and the package applies the host's filters,
  batches, checks and sends statuses. `EncDotNet.S100.Addins.Sdk.Testing` runs
  an add-in in a test, or starts it as SoundCharts does, and has a conformance
  suite per capability that works with an add-in in any language.
  [Add-in protocol](addin-protocol.md) lists the rules they check.
- **Add-in build, publish and template.** Building an add-in with the SDK
  writes its `addin.json` from the add-in itself, so the file can't disagree
  with it. `dotnet publish -p:AddinPack=true` gives a folder, and optionally a
  zip, to copy into SoundCharts' add-ins folder; publishing unchanged sources
  again gives the same files, so SoundCharts doesn't ask for a new review.
  `dotnet new s100-addin` from `EncDotNet.S100.Addins.Templates` creates an
  AIS, position or sonar add-in. See [Create an add-in](create-an-addin.md).
- **Add-in developer tools.** `s100 addin validate` checks an add-in folder as
  SoundCharts would, `s100 addin probe` prints what an add-in sends as JSON
  lines, and `s100 addin pack` publishes one; see [`s100 addin`](cli.md#addin-validate).
  SoundCharts' `--addin-dir` adds a folder of add-ins for one run, so with
  `--allow-addin` it runs an add-in's build output without a review after each
  build, and the template has launch profiles for it. See
  [Run it in SoundCharts while you work](create-an-addin.md#run-it-in-soundcharts-while-you-work).
- **Add-ins can read from SoundCharts.** An add-in lists the host services it reads
  in `addin.json` (`hostServices`), SoundCharts shows them in the review, and
  the add-in calls them over a second socket. `host.ownship.v1` gives own
  ship's position, course, speed and the vessel's dimensions;
  `host.environment.v1` gives every depth at given points, from S-102, the
  charts and the sonar, with the water level; and `host.view.v1` gives the
  area, scale and time each map shows. See [Host services](addins.md#host-services) and the
  [add-in protocol](addin-protocol.md#host-services).
- **Alerts from add-ins.** An add-in that offers `alerts.provider.v1` raises
  alarms, warnings and cautions, which SoundCharts shows as notifications once
  **Raise alerts** is on for it in **Settings** > **Add-ins**. Acknowledging
  or closing a notification tells the add-in. `s100 addin probe --capability
  alerts` prints what an alerts add-in sends. See
  [Capabilities](addins.md#capabilities).
- **Host context and alerts in the add-in SDK.** A .NET add-in declares the
  host services it reads with `UseHostServices` and reads own ship, the
  charted depths and the maps through `IHostContext`, which says when a
  service isn't granted. `HostDepths.Choose` picks the depth SoundCharts uses.
  `EncDotNet.S100.Addins.Sdk.Alerts` serves `alerts.provider.v1` with
  `AlertProvider<TOptions>`, and `dotnet new s100-addin --capability alerts`
  makes a depth alarm. `Sdk.Testing` adds `FakeHostServices` and
  `AlertsProviderConformance`. See
  [Read from SoundCharts](create-an-addin.md#read-from-soundcharts).
- **Forward-looking sonar in SoundCharts.** The new **Sonar** panel draws a live
  swath of the seabed ahead of own ship, or how it differs from the chart, and
  warns of too little water or an uncharted shoal ahead. **Object information**
  shows the observed depth beside the charted one, and the **DEPTHS** pill says
  what live depths are measured from. A simulator lets you try it without
  hardware. In the library, `LookAheadEvaluator.ReadAt` compares the sonar with
  the chart at one place. See [Forward-looking sonar](live-sonar.md).
- **Several sonars, and recordings.** **Settings** > **Vessels** has a list of
  sonar inputs: sonars and echo sounders on the network, recordings and the
  simulator, each with its own transducer position and clock correction. All
  live ones that are on add to one swath. See
  [Connect a sonar](live-sonar.md#connect-a-sonar).
- **Sonar add-ins.** A program that reads a manufacturer's sonar can send its
  pings to SoundCharts as an add-in, on the same computer or another, through
  the new `sonar.provider.v1` service. See
  [Use an add-in](live-sonar.md#use-an-add-in) and
  [EncDotNet.S100.Addins.Sonar](../src/EncDotNet.S100.Addins.Sonar/README.md).
- **Sonar tools for agents.** SoundCharts' MCP server has `get_sonar_status`,
  `sample_sonar_depth` and `list_sonar_findings`. They give what the **Sonar**
  panel and **Object information** show. See
  [Sonar tools](mcp-server.md#sonar-tools).
- **The Cross section tab says when the chart differs.** While the chart is
  still being redrawn for a new time, the tab shows the time it's at, such as
  `Chart still shows 09:40`. With **Water level adjustment** off, **Show on
  chart** adds the water level to the chart too. In a split map, the tab names
  the map it's for. See
  [When the chart shows something else](cross-section.md#when-the-chart-shows-something-else).
- **Tide curve in the Cross section tab.** A curve beside the section shows the
  water level over the day, with high and low water, and the navigable width
  under it. Drag it to move the view time. Enter a **Needed width** to list when
  the line is at least that wide and go to the next such time. In the library,
  `CrossSection.EvaluatePeriod` and `FindNextAtLeast` give the same. See
  [Use the tide curve](cross-section.md#use-the-tide-curve).
- **Depth cross sections in SoundCharts.** The new **Cross section** map tool
  (Ctrl+D, or ⌘D on macOS) draws a line between two points. Its tab shows the
  seabed, the water surface at the view time, the keel and the needed depth
  along the line, with the navigable width: the longest single stretch that's
  deep enough. The needed depth comes from the active route, or from **Safety
  Depth**. The MCP tools `set_cross_section`, `get_cross_section` and
  `clear_cross_section` do the same. See
  [Depth cross sections](cross-section.md).
- **Cross sections over MCP.** The new `sample_cross_section` tool, in
  SoundCharts and `s100 mcp serve`, returns the depth along a line between two
  positions and how wide the water is at a needed depth, at one time or over a
  period, with the gaps and charted dangers that limit it. See
  [Sample a cross section](mcp-server.md#sample-a-cross-section).
- **AIS subscriptions start explicitly.** `IAisMessageSource.Subscribe` now
  returns an idle `IAisSubscription`; call its new `Start()` once the event
  handlers are attached. Drivers previously began reading in `Subscribe`, so a
  fast input such as a local NMEA stream could raise its first reports before
  any handler was attached, and those reports were lost.
  `AisDynamicFeatureSource` and `AggregatedAisFeatureSource` start their
  subscriptions themselves; a custom driver must implement `Start()` and open
  its transport there.
- **Position subscriptions start explicitly.** `IPositionSource.Subscribe`
  likewise returns an idle `IPositionSubscription` with a new `Start()`, so the
  first fixes from a fast NMEA, gpsd, add-in or device location source are no
  longer raised before a handler is attached. `AggregatedPositionProvider` and
  the default `GetCurrentPositionAsync` start their subscriptions themselves.
  `NmeaPositionSource` and `GpsdPositionSource` no longer override
  `GetCurrentPositionAsync`; call it through `IPositionSource`.
- **S-57 to S-101 conversion passes more S-158 checks.** Four Critical
  findings that `s100 validate` reported on converted cells are fixed. A wreck
  with both `VALSOU` and `CATWRK` keeps only the sounding, or the category when
  the sounding is empty (S-65 Annex B §6.2.1); because S-57 cells are drawn from
  the translation, such a wreck now draws by its depth whatever its category.
  Text on meta features such as `QualityOfBathymetricData` goes in the feature's
  own `information` attribute. Only the first value of a `COLPAT` list is kept.
  Nodes and edges that no converted feature uses are left out, counted by the
  new `S57TranslationDiagnostics.UnusedSpatialRecordsRemoved`. See
  [Known fidelity gaps](s57-to-s101.md#known-fidelity-gaps).
- **Portrayal workarounds.** Fixes for defects in upstream portrayal
  catalogues are now named `PortrayalWorkaround`s registered on a product's
  portrayal profile, each acting through one hook: the XSLT input, a
  catalogue overlay, a Lua prelude, a data-view decorator, a context-parameter
  override or an instruction transform. A workaround applies only while its
  defect is present, so it switches itself off when an upstream catalogue
  fixes the defect. The existing S-101, S-401, S-128, S-201, S-411 and S-412
  fixes moved onto it; the S-129 fallback fill was retired because the bundled
  catalogue no longer needs it. Case-insensitive rule includes and the
  undeclared-include fallback are now defaults for every catalogue. In
  SoundCharts the dataset inspector's **Workarounds** line lists the ones
  applied, and the MCP `select_dataset` tool returns them as `workarounds`.
  See the [encoding-independent portrayal design note](design/encoding-independent-portrayal.md#61-existing-workarounds-mapped-to-hooks).
- **S-123 draws in every display category.** The bundled S-123 2.0.0
  portrayal catalogue's display modes leave out every viewing group its rules
  draw in, so S-123 drew only under **All**. The `s123.viewing-group-layer`
  workaround overlays `portrayal_catalogue.xml` to add those groups to the
  catalogue's single viewing-group layer, so S-123 draws the same in Display
  Base, Standard, Other and All. A catalogue overlay (hook H1) can now replace
  a catalogue's viewing groups, layers and display modes, for Lua as well as
  XSLT catalogues; `ViewingGroupCoverage` finds the groups a Lua catalogue's
  rules emit that no display mode shows. See the
  [Datasets.S123 README](../src/EncDotNet.S100.Datasets.S123/README.md#portrayal).
- **Display controls list the viewing groups S-123 draws in.** SoundCharts'
  **Display controls** panel, **Text** toolbar and **Chart reference** read
  viewing groups and display modes from the catalogue a product is drawn with,
  workaround overlays applied, not the upstream file. With S-123 loaded the
  panel lists 31020, 32, 21010 and 90020–90022 beside 11 and 38010, marks the
  added ones **Added by workaround s123.viewing-group-layer**, and hiding one
  hides it on the chart; Chart reference places them in Display Base,
  Standard and Other. `PortrayalCatalogueManager.GetEffectiveCatalogueAsync`
  returns that catalogue (`EffectivePortrayalCatalogue`) when the manager is
  built with `ProductRegistry.ResolveEffectiveCatalogueAsync`, and
  `ChartReferenceIndex.BuildAsync` takes its document. `s100 reference export`
  uses it too.
- **S-57 cells convert to S-101 2.1.0, and now say so.** `s100 s57 convert`
  and `S57ToS101Translator` have written S-101 2.1.0 content since 0.32.0 but
  still declared Edition 2.0.0. Validation checks a dataset against the
  edition it declares, so converted cells with tidal streams, currents or
  swept areas got Critical S-158 findings (`S158-100-100_0001`, `_0004`,
  `_0100`). The output now declares the edition of the bundled catalogue it
  follows (`S57TranslationTarget.S101.Edition`). Convert cells again if you
  converted them with 0.32.0. See
  [Bringing S-57 into the pipeline](s57-to-s101.md#convert-a-cell-to-s-101).
- **S-123 Marine Radio Services.** The new `EncDotNet.S100.Datasets.S123`
  package reads S-123 Edition 2.0.0 GML: radio stations, NAVAREAs, METAREAs,
  NAVTEX and GMDSS sea areas, search and rescue regions and the information
  types that carry their frequencies, broadcast times, service hours and
  contacts. `S123RadioServicesDataset` resolves the information associations
  and `RadioInformationFor` gathers a feature's radio information;
  `S123RadioServicesRules` validates the dataset (S-123 PS §4.5, §4.6, §7.5,
  §7.7, §7.8). The IHO feature and Lua portrayal catalogues 2.0.0 are bundled
  and drawn by the generic GML Lua host. S-123 is detected by its
  `productIdentifier` before its namespace, so the official S-122 sample,
  which uses the old S-123 namespace, still opens as S-122. In SoundCharts,
  Object Information shows a **RADIO** card with frequencies, schedules and
  contacts, from the new `RadioServiceSection` pick section. See
  [Look up radio services in S-123](scenarios/look-up-s123-radio-services.md).
- **Low-accuracy S-101 linework and symbols.** Since S-101 moved to the
  generic Lua host, a curve or point whose `SpatialQuality` has a
  `qualityOfHorizontalMeasurement` other than 1, 10 or 11 draws as low
  accuracy, as S-52 has it: dashed depth contours and safety-contour edges,
  `LOWACC21` coastline and land-area edges, and the `LOWACC01` symbol on
  obstructions and wrecks. Before, the host returned no information
  associations for spatial records and these drew as surveyed. A rule that
  asks for one association role also no longer sees the feature's other roles,
  so a light on a structure no longer takes the structure's text placement.
  Of the 36 distinct S-164 2.0.0 S-101 cells, the three with spatial-quality
  records changed in this way and the rest are identical. S-57 cells don't
  change: their translation has no spatial-quality records. See the
  [S-101 README](../src/EncDotNet.S100.Datasets.S101/README.md#portrayal).
- **S-101, S-401 and S-57 on the generic Lua host.** The S-101 Lua pass, which
  S-401 and translated S-57 cells share, now runs on Core's
  `PortrayalLuaDataProvider` over the dataset's `S101PortrayalDataView`, as
  S-131 and the S-125 aids already do. `S101LuaPortrayal` builds the pass:
  `CreateRuleExecutor` returns a `LuaRuleExecutor` with the S-101 anchor
  provider, mask-aware spatial references and `SAFCON` transform, and
  `CreateDataView` applies the legacy feature-name mapping and the water
  level adjustment as a decorator over the view. Lua names features `1` to
  `N`; drawing instructions, pick, alerts and depth-adjustment sessions keep
  using record ids, through the new `ILuaDataProvider.TryGetLuaFeatureId`.
  Associations now match the role a rule names, and spatial records return
  their information associations (S-100 Part 13 §13-8.2.1). Portrayal output
  of every committed fixture is unchanged. `S101LuaRuleExecutor` and
  `S101LuaDataProvider` are removed. See the
  [S-101 README](../src/EncDotNet.S100.Datasets.S101/README.md#portrayal).
- **S-122 draws with its final Lua catalogue.** The bundled S-122 Edition
  2.0.0 feature and portrayal catalogues are now the final ones from the IHO
  repository (tag `ed2.0.0`), copied unchanged. The portrayal catalogue is
  Lua (S-100 Part 9a) and replaces the pre-release XSLT one. It runs on the
  generic Lua host with no S-122-specific portrayal code. Area boundaries
  and symbols draw as before; the rules also draw feature names and add a
  date range (`Date`, `TimeValid`) to features with a `fixedDateRange` or
  `periodicDateRange`. See the
  [S-122 README](../src/EncDotNet.S100.Datasets.S122/README.md#portrayal).
- **S-127 draws with its final Edition 2.0.0 catalogues.** The bundled S-127
  feature catalogue (2026-09-01) and Lua portrayal catalogue come from the
  IHO `ed2.0.0` tag and replace the pre-release XSLT catalogue. They draw
  through the shared Lua host with no S-127 portrayal code. An area's
  information symbol now sits at its centre, and feature names are placed.
  The reader now keeps information types (`Authority`, `ContactDetails`,
  `ServiceHours`, `NauticalInformation` and the rest of FC 2.0.0) as
  information types even when a producer wraps them in `<member>`, and reads
  `<members>` / `<imembers>` containers. Breaking: `S127Authority` is now the
  projection of the `Authority` information type rather than an
  `IS127Feature`, and the typed features' `Authority` comes from the FC 2.0.0
  `controlAuthority` role (`theAuthority` is still read). See the
  [S-127 README](../src/EncDotNet.S100.Datasets.S127/README.md#portrayal).
- **Engine chosen by the portrayal catalogue.** Every vector product (S-101,
  S-401, S-57 and the GML products) now opens its catalogue as one
  `VectorPortrayalCatalogue` and runs the engine its rule files declare:
  all `lua` runs Lua (S-100 Part 9a), all `xslt` runs XSLT (Part 9), and a
  catalogue mixing them fails to load (§9a-10, §9a-13).
  `PortrayalEngineSelector` runs exactly one entry rule: the product's
  default (S-201 `main_PaperChart`, S-421 `main_Simplified`), else `main` or
  `mainRule`, else the only top-level rule. `VectorDatasetProcessor` replaces
  `GmlDatasetProcessorBase` and `S131DatasetProcessor`'s separate Lua path, so
  any GML product draws with a Lua catalogue and S-131 with an XSLT one.
  `ProductRegistration.PortrayalProfile` holds a product's entry rule and
  catalogue adapter, and `LuaContextParameterBindings` is one binding table
  for every Lua catalogue. `GmlPortrayalCatalogueBase`, `S101PortrayalCatalogue`,
  `S131PortrayalCatalogue`, `S131LuaRuleExecutor` and the S-122, S-124, S-125,
  S-127, S-201 and S-421 catalogue classes are removed. Portrayal output of
  the bundled catalogues is unchanged. See
  [Portrayal engine and profiles](../src/EncDotNet.S100.Datasets.Pipelines/README.md#portrayal-engine-and-profiles).
- **Portrayal data view.** `IPortrayalDataView` in Core is a read-only view
  of a dataset's features, information types, attributes, associations and
  spatial objects, in the shape the S-100 Part 9a rules read through the
  Part 13 host functions. `GmlPortrayalDataView` implements it over the shared
  GML model, with geometry shared by reference as one spatial object, and
  `S101PortrayalDataView` over ISO 8211 records without copying them.
  `FeatureCatalogue` implements `IAssociationBindingResolver`, which gives the
  association code for a GML role. `S101LuaDataProvider` now reads S-101 data
  through the view; portrayal output is unchanged. See the
  [Core README](../src/EncDotNet.S100.Core/README.md#portrayal-data-view)
  and the design note
  [Encoding-independent portrayal](design/encoding-independent-portrayal.md).
- **One FeatureXML writer.** `FeatureXmlWriter` in Core writes the S-100
  Part 9 §9-7 FeatureXML that XSLT rules read from any `IPortrayalDataView`,
  once, into a compact store that the XSLT engine navigates directly.
  `IFeatureXmlSource.GetFeatureXml` now returns an `XPathNavigator` instead
  of an `XmlReader`. It writes every product's information types and
  associations (`<role featureRef="…"/>`, `<role informationRef="…"/>`) the
  same way.
  The features a render leaves out (S-124 hidden parts, S-412 warnings not in
  force) are now left out of the data view with `FilteredPortrayalDataView`,
  so a Lua catalogue doesn't see them either. S-201's label-to-code
  translation is the data-view decorator `S201ListedValueDataView` on
  `PortrayalProfiles.S201`. `GmlFeatureXmlSource<TFeature>`, the S-125,
  S-128, S-201 and S-421 FeatureXML sources and `S101FeatureXmlSource` are
  removed. Portrayal output of the bundled catalogues is unchanged, except
  that a GML feature whose only geometry is a dangling reference no longer
  gets instructions that had nothing to draw. See the
  [Core README](../src/EncDotNet.S100.Core/README.md#portrayal-data-view).
- **Generic Lua host for GML products.** `PortrayalLuaDataProvider` in Core
  implements the S-100 Part 13 host functions (§13-8.2) over any
  `IPortrayalDataView`, with type information from the new
  `ITypeInformationResolver`, which `FeatureCatalogue` implements. S-131
  portrayal and the S-125 S-101 AtoN pass now run on it: S-131 over
  `GmlPortrayalDataView`, S-125 over `S125AtonPortrayalView`, a view that
  presents the aids projected onto S-101 types. The standard Lua shims
  (`HostGetSpatial`, `SpatialAssociation`, `HostSpatialRelate`, the
  `contains` guard) are in `PortrayalLuaShims`, and `HostSpatialRelate` is
  evaluated over the view for every product, S-101 included. Portrayal
  output is unchanged. `S131LuaDataProvider`, `S125AtonLuaDataProvider` and
  `S101SpatialRelate` are removed. See the
  [Core README](../src/EncDotNet.S100.Core/README.md#lua-host-over-the-data-view).
- **Full GML attribute trees.** Every GML product reader (S-122, S-124,
  S-125, S-127, S-128, S-129, S-131, S-201, S-411, S-412, S-421) now reads
  features and information types through one shared routine,
  `GmlObjectReader`. `Attributes` is an `S100AttributeSet` that keeps every
  value of a repeated attribute, every level of nested complex attributes and
  attributes the typed models don't know (S-100 Part 3 §3-5.3); `References`
  holds every association as a `GmlReference`; and `SpatialAttributes` keeps
  scale ranges, masks and spatial information associations. The pick report,
  `query_features`, `describe_feature` and FeatureXML show the repeats and
  nesting. This replaces `ComplexAttributes` and the per-product reference
  and complex-attribute types. See
  [Read product data](reading-product-data.md).
- **Catalogue editions for every product.** Every product's bundled
  catalogues are now in an edition folder,
  `content/<SXXX>/<edition>/{fc,pc}` (S-122 `2.0.0`, S-102 `3.0.0`, …), with
  a README per product, so a new edition can sit beside the current one. The
  GML products, S-131, S-102 and S-111 choose their catalogues through
  `CatalogueEditions.Select` from the edition a dataset declares, with the
  policy, pin and custom-catalogue precedence S-101 uses, and report the
  choice through the new `ICatalogueEditionProcessor.CatalogueEdition`. A
  product bundled at one edition draws as before, with no edition shown.
  `CatalogueEditions` takes its own list of `CatalogueEditionBundle`s, and the
  portrayal cache scope of S-131 and the XSLT GML products now names their
  feature and portrayal catalogue hashes. Breaking: the GML processor
  constructors take an optional `CatalogueEditions`, and
  `GmlDatasetProcessorBase` takes a catalogue factory and the managers instead
  of an opened catalogue and decoder.
- **Portrayal snapshots and a performance baseline.** Every vector product's
  test fixtures, and each bundled S-101 catalogue edition, now have a
  committed drawing-instruction snapshot that the tests compare against, so a
  portrayal change shows up as a text diff. `DrawingInstructionTextWriter`
  writes a display list as that text. A new PerfRunner baseline and its
  measured run-to-run noise are committed for the portrayal refactors that
  follow. See [Portrayal snapshots and performance baseline](design/portrayal-safety-net.md).
- **Review of S-98 Edition 3.0.0 and S-164 Edition 2.0.0.** A design note
  compares the October 2026 S-98, which withdraws the Interoperability
  Catalogue and adds S-122, S-123, S-127 and S-131 to the ECDIS products, and
  the published S-164 manual with what the library and SoundCharts do, and
  lists the work that follows. See
  [S-98 Edition 3.0.0 and S-164 Edition 2.0.0 review](design/s98-s164-edition-review.md).
- **Design note: catalogue-driven portrayal for gridded products.**
  [Encoding-independent portrayal for gridded products](design/gridded-portrayal.md)
  plans how S-102 and S-111 portrayal catalogues run through the same engine
  selection and adapters as vector products: one coverage drawing-instruction
  model for Lua and XSLT, mapped onto `ICoverageStyle`, with the S-111
  catalogue driving the existing arrow renderers.
- **S-131 published Edition 2.0.0 catalogues.** The bundled S-131 feature
  and portrayal catalogues are now the published Edition 2.0.0 files
  (tag `ed2.0.0`, feature catalogue of 1 September 2026). S-131 now gets the
  whole **Preferred Languages** list, as S-101 2.1.0 does. The Lua data
  provider now finds information associations that GML encodes by role name
  alone, such as `theInformation` for `AdditionalInformation`. Known defects in the
  published catalogue are listed in
  `src/EncDotNet.S100.Specifications/content/S131/README.md`.

- **Navigational warnings by watch area.** The **Navigational warnings**
  panel can list only the warnings in or crossing one watch area, and each
  area in **Watch** › **Areas** says how many are in force in it and opens the
  panel filtered to it. The new `GeoGeometry.Intersects` in
  `EncDotNet.S100.Core` does the test. See the
  [viewer README](../src/EncDotNet.S100.Viewer/README.md#find-navigational-warnings).

- **Anchor watch.** The **Watch** panel's **Anchored** tab lists the vessels
  at anchor in your watch areas with a swing circle for each, and alerts when
  one drags or is anchored in a fairway or traffic separation scheme. A vessel
  outside every charted anchorage is a notice. You can change a vessel's
  circle or move it to where the vessel is now. In the libraries, `AnchorWatch`
  (`EncDotNet.S100.Tracking.Watch`) does the calculations,
  `ChartWatchFeatureSource.GetAnchorGrounds` reads the anchorages, fairways and
  berths from charts, and `ReportedVessel` gained `SpeedOverGround`,
  `CourseOverGround` and `NavigationStatus`. See the
  [viewer README](../src/EncDotNet.S100.Viewer/README.md#vessels-at-anchor).

- **Reporting lines and reports.** The **Watch** panel's **Reports** tab lists
  the vessels that crossed a reporting line in your sectors and must report,
  with **Reported** and **Not required** for each, and keeps a traffic log you
  can export as CSV. The chart's calling-in points become an area's reporting
  lines; **Areas** lists them with who must report and when a report is
  overdue, and you can draw your own. The map draws the lines grey, amber with
  a count when a report is due, and red when one is overdue. Overdue reports
  count on the **Watch** icon and in **TRAFFIC**, without a notification. In
  the libraries, `ChartWatchFeatureSource.AddReportingLines` adds an area's
  charted lines, `AggregatedAisFeatureSource.GetReportedVessels` gives
  `ReportingMonitor` its vessels, and `ReportingLine.Midpoint` places a line's
  symbol.

- **Encounters between vessels.** The **Watch** panel's **Encounters** tab
  lists pairs of vessels predicted to pass close to each other in a watch
  area, with or without own ship: your sectors first, then other sectors in
  grey. Each pair can be acknowledged, muted or ignored, is ringed on the map
  with a line between the predicted positions, and shares the close approach
  notification and **TRAFFIC** with own ship's alerts. In the libraries,
  `AggregatedAisFeatureSource.GetWatchVessels` gives `AreaEncounterMonitor`
  its vessels, and `VesselPortrayalOptions.Approaches` draws the pairs.

- **Watch areas.** SoundCharts has a **Watch** panel for a shore watch.
  Its **Areas** tab lists the areas you watch, made with **Watch this area**
  on a charted VTS area, ship reporting area or anchorage, or drawn on the map
  with **New area** or **Draw watch area here**. Each area has encounter
  limits, and sectors you can tick as **My sectors**; areas are outlined on
  the map, kept between sessions, and AIS is asked for vessels in them at any
  zoom. `ChartWatchFeatureSource.SuggestLimits` gives a new area's starting
  limits from the chart.

- **AIS without aisstream.io.** aisstream.io stops issuing API keys and shuts
  down on 31 December 2026. The new
  `EncDotNet.S100.DynamicSources.Ais.Drivers.OpenWaters` package streams AIS
  from [Open Waters](https://openwaters.io/ais/) with no key
  (`OpenWatersMessageSource`), and `S100Sources.OpenWaters` (`ais.openwaters`)
  makes it a live source for `s100` and the MCP server. The aisstream.io
  driver now connects to any service that speaks its protocol
  (`AisStreamIoOptions.Endpoint`, `AisFeedOptions.Endpoint`), with the key
  optional. In SoundCharts, **Open Waters** is a new AIS input, and the
  aisstream.io input has an **Endpoint**. Breaking: `IAisStreamIoTransport`
  and `ClientWebSocketTransport` are now `IWebSocketTextTransport` and
  `ClientWebSocketTextTransport` in `EncDotNet.S100.DynamicSources.Ais`, and
  take request headers; `SourceRegistry.Remove` takes a built-in source out of
  a registry.

- **Tags and notes on vessels.** In SoundCharts, **Edit tags and note…** in a
  vessel's detail tags it **Dangerous cargo**, **Watch**, **Deep draught**,
  **Pilot required**, **Tow** or a tag you make, and adds a note. Tags show as
  chips in the **Vessels** panel, which can list only vessels with one tag,
  and as a coloured ring and label on the map. Dangerous cargo, Deep draught
  and Tow are also automatic from AIS, and each can be turned off. Tags and
  notes are kept by MMSI until the end of the shift, for 12 hours or for good.
  In the libraries, `AisShipTypeFacts` gives a ship type's hazard category,
  harbour service craft and towing, and a deep-draught test, and
  `VesselPortrayalOptions.Marks` rings and labels marked vessels.

- **Validation findings from the map.** In SoundCharts, selecting a
  validation marker on the map opens the **Validation** tab at that finding,
  and selecting the same spot again steps through the findings under it.
  **Zoom to** no longer zooms past the cell's compilation scale, and it moves
  into the details pane's header. The new MCP tool `get_validation_groups`
  lists a dataset's findings grouped as the tab groups them, with the same
  search syntax.

- **Own ship follows a route.** Choose **Steer by** > **Track** in the **Own
  ship** panel, **Follow route…** on own ship's context menu, or **Own ship
  follows this route** on a route's **⋯** menu. Own ship joins at the nearest
  point ahead, or asks how to join when it's outside the cross-track limit,
  then follows the legs at their passage speeds, turns at the waypoints and
  stops at the last one. The panel shows the cross-track error, the next
  waypoint and the distance and time to it, and the status bar shows **TRK**
  and the cross-track error. The helm is locked in Track; choose **Heading**
  to take control. Track is saved: after a restart own ship comes back held on
  the same route, and **Resume** carries on along it.

- **Own ship panel.** The **Helm** panel is now **Own ship**, always in the
  activity bar. It has a heading dial with a draggable set-heading bug, a
  port and starboard keypad, an engine telegraph (**STOP** to **FULL**) with
  trim, **Gentle**, **Standard** and **Hard** turns with a rate-of-turn bar,
  **Pick on map**, **Move to**, and **Centre** and **Follow**. Own ship gathers
  way and turns like a ship. The status bar shows own ship's course and speed,
  and picking own ship shows **Simulated position**. Set the order speeds and
  turn rates in **Settings** > **Vessels**.

- **Shadow an AIS vessel.** Besides **Start from this vessel**, which copies
  a vessel once, **Shadow this vessel** keeps own ship on the vessel with each
  of its reports. If the vessel goes quiet, own ship dead-reckons and the
  **Own ship** panel says how long ago it was lost. **Release** is in the
  **Own ship** panel, **Object information**, the **Vessels** panel and the
  map's context menu. While shadowing, the map doesn't move or steer own
  ship either: release the vessel to take control.
- **Place and steer own ship on the map.** An **Own ship** button on the map's
  right rail turns the simulated own ship on and off, and its popover has
  **Centre**, **Follow** and **Open own ship**. Click own ship to select it,
  then drag the hull to move it or the tip of its course vector to set course
  and speed (Shift snaps to 5° and 0.5 kn). While it's selected the arrow keys
  steer it, Space holds or resumes it and Ctrl+Z (⌘Z) undoes the last change.
  Right-click the map for **Put own ship here**, **Steer own ship toward
  here** or **Show own ship here**.
- **Add a live feed works again.** In an empty **Datasets** panel, **Add a live
  feed** didn't open its menu. It now lists the feeds you can add, such as
  **AIS targets** and **Tide stations · predicted**.

- **Close approach alerts.** SoundCharts notifies you when an AIS vessel is
  predicted to pass close to the own ship, with limits in **Settings** >
  **Vessels** and a **TRAFFIC** indicator in the status bar. AIS is followed
  around the own ship as well as in view: `AisSubscriptionRequest.Areas`
  replaces `Area`, `IAisSubscription.TryUpdateAreas` replaces `TryUpdateArea`,
  and the `ais.provider.v1` add-in protocol has a repeated `areas` field.
- **Close approaches and route traffic on the chart.** A vessel with a close
  approach alert has a ring, its name, and the predicted distance and time, and
  a labelled link shows where the two vessels pass. Course vectors follow the
  chosen length for AIS targets and own ship, and are no longer cut off at
  10 NM. Past tracks are drawn for the selected vessel and vessels with an
  alert. **Traffic ahead** in the **Routes** panel lists the vessels predicted
  to pass close along the active route in the next 30 minutes, apart from the
  route check. In the libraries, `VesselPortrayalOptions` holds the portrayal's
  options, replacing `VesselPortrayal.CourseVectorSeconds` and
  `CourseVectorMaxMetres`, and `EncounterAnalyzer.EvaluateAgainstRoute` starts
  from a `RouteProgress` and reports the route's own leg. Live datasets also
  keep a new palette: their next update used to bring the previous one back.
- **Solid course vectors for vessels that are reporting.** On a live map every
  moving AIS vessel's course vector and outline were dashed, however fresh its
  last report. They are now dashed only when the position is an estimate: the
  vessel has stopped reporting, or the map's time is ahead of now. Breaking:
  the `isExtrapolated` attribute of `AggregatedAisFeatureSource` features is
  now `isPrediction` (`AisTargetAttributes.IsPrediction`), which is true only
  for a time more than a minute after now.
- **AIS vessels move smoothly on a live map.** They were drawn where they
  were at the start of each minute, so they stood still and then jumped.
  `AggregatedAisFeatureSource.FeaturesAt` now takes a time up to a minute before
  now as now.

- **Busy live feeds are redrawn.** A live source that changed more often than
  every 250 ms, such as AIS in a busy port, wasn't drawn until it paused.
  `MapsuiDatasetLayerSession` now draws it while it keeps changing.

- **AIS inputs in the Library.** Select **AIS targets** under **Live feeds** to
  manage every input in one list: receivers, aisstream.io, remote endpoints and
  add-ins. Switch each on or off, put them in order, and see which ones are
  receiving and why one isn't. Changes apply without reloading AIS targets,
  which now load without an aisstream.io key. Keys are saved in the computer's
  secret store and deleted with their input. Earlier AIS settings move to the
  list. In the libraries, `AisEndpointProbe` tries a remote endpoint,
  `AisConnectionStatus.Failure` gives the kind of failure,
  `AisProviderEntry.AreaUse` says what a provider does with the area in view,
  `OutOfProcAddinOptions.StableAfter` gives a stable add-in its restarts back,
  and `SourceActivation.BelowViewportSpan` takes a limit that can change.
  `AisAddinManager` is removed: use `OutOfProcAddinHost` with
  `GrpcAisMessageSource`.

- **A Validation tab in SoundCharts.** The bottom dock's new **Validation**
  tab lists the selected dataset's findings, one row per kind of finding (rule,
  severity, object class and attribute), with severity buttons, `rule:`,
  `class:` and `attribute:` search tokens, a details pane, **Zoom to** and
  copying as tab-separated text. While it's shown, the map marks only the
  findings that pass its filters, and the selection's markers are larger. It
  replaces the inspector's Validation tab: the inspector now has a
  **Validation** line with the counts and **Show findings**, and a dataset
  row's findings badge opens the tab. `select_dataset` no longer accepts
  `validation` as a tab; `set_panel Validation` opens the dock tab.
  `S100ValidationFinding` has a `Selected` flag.

- **S-58 check 507 no longer over-reports.** `S58-507` treated every attribute
  S-58 marks mandatory as required on its own. It now accepts either attribute
  where one is enough (CATLND or OBJNAM on LNDRGN, CATSEA or OBJNAM on SEAARE,
  NATSUR or NATQUA on SBDARE, CATREA or RESTRN on RESARE, CATWRK or VALSOU on
  WRECKS, MARSYS or ORIENT on M_NSYS), asks for CATLIT, COLOUR and LITCHR by
  the kind of light, and asks for CATBRG only on a bridge over navigable
  water. On 25 NOAA cells its findings drop from 2,554 to 0.

- **Clearer validation status in SoundCharts.** A dataset's row shows its
  number of Error findings when nothing is Critical; before, only Critical
  findings showed. The **Exchange sets** tab's dataset rows show the same
  badge. The Validation tab no longer says a product has no rules when the
  dataset isn't loaded, is being checked or couldn't be checked, and
  `select_dataset` reports `checking` and `failed`. Findings have a
  `FeatureType` and `Attribute`, and `ValidationReport.Rules` describes the
  rules that had findings.

- **Overscale indication for S-57 cells.** S-57 cells now get the overscale
  pattern and the status bar's **OVERSCALE** indicator, measured against the
  cell's DSPM compilation scale (`CSCL`); before, only cells with a catalogue
  compilation scale had them. Loose S-101 cells use their
  `DataCoverage.maximumDisplayScale`. The indicator now reports a cell only
  where it is drawn, so a coarse cell wholly under finer cells in view no
  longer sets the factor, and it agrees with the pattern.
  `MapsuiMapDatasetSnapshot.EffectiveCompilationScale` gives the scale used,
  `OverscaleCurtainRegionCache.Evaluate` gives the report, and
  `S100OverscaleCurtainLayer` draws every region as one feature, and
  `OverscaleCurtainRenderer` cuts its lines to the regions instead of
  clipping, which took the pattern over 139 NOAA New York cells from 25–80 ms
  a frame to about 1 ms
  ([#694](https://github.com/philliphoff/EncDotNet.S100/issues/694)).

- **S-101 portrayal hides masked curves.** A curve a feature masks (the
  `MASK` field, S-101 PS §4.8.3) is no longer stroked, as S-100 Part 9a
  §9a-11.2.1 requires: neither the cut edges where two cells meet (`MIND` 1,
  truncated by the data limit), which drew false coastline, contour and area
  boundary lines along cell joins, nor the outlines a producer suppressed
  (`MIND` 2). Fills, symbols, text and picking are unchanged, and S-57 cells
  translated to S-101 get the same, since they carry masks now.
  `FeatureGeometry.StrokeParts` and `Feature.StrokeCurves` carry the line work
  left, and `ISpatialReferenceResolver.ResolveCurve` takes the referencing
  feature and returns the runs left to draw
  ([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)).

- **S-57 masking carried into S-101.** `S57ToS101Translator` now fills the
  S-101 feature record's `MASK` field from the S-57 `FSPT` pointers: an edge
  truncated by the data limit (`USAG` 3) is masked `MIND` 1, and a masked edge
  (`MASK` 1) is masked `MIND` 2, suppress portrayal (S-101 PS §4.8.3, S-65
  Annex B §17). Translated NOAA cells drop from 357,181 S-158:101 `101_0017`
  findings to 100. Portrayal doesn't honour masks yet
  ([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)).

- **S-58 measured distance and IALA checks.** `S58Rules` adds 1684 (a
  measured distance mark, CATSPM 17, outside any C_AGGR) and 1729 (a
  lateral, cardinal, isolated danger or safe water beacon or buoy whose
  colours, topmark or light don't fit the IALA system of its MARSYS). Every
  S-58 Error check is now implemented (296 of 296)
  ([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)).

- **S-58 checks against the S-57 object catalogue's attribute sets.**
  `S58Rules` adds 547 (an attribute the object class doesn't allow) and 26b
  (a float or integer attribute that isn't one number of its type, or is
  outside its Appendix A minimum or maximum). The attribute sets and limits
  are generated from S-57 Appendix A and Supplement No. 3 by
  `tools/s57-appendix-a`. S-58 coverage is now Critical 141 of 143 and Error
  294 of 296
  ([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)).

- **S-58 checks on the ISO 8211 subfield encoding.** `S58Rules.EncodingRules`
  adds six S-58 checks that read the file's encoding: coded subfields with
  values S-57 Part 3 doesn't allow (26a), DDR formats that aren't S-57's,
  fields that don't split into their subfields and character subfields
  outside their domain (27), DSSI record counts that don't match the file
  (28), a base or update file's DDR describing fields it doesn't hold (90b,
  90c), and ATTF and NATF terminators at the wrong lexical level (520f).
  They run in `S58Rules.ValidateExchangeSet` and `s100 validate`, not when a
  cell is loaded. S-58 coverage is now Critical 140 of 143, Error 293 of 296
  and Warning 113 of 113
  ([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)).

- **S-158:101 conditional mandatory attributes.** `101_1005`, the last
  S-158:101 Critical check, checks the conditional mandatory attributes of
  S-101 DCEG Table 2-3. Over navigable water means inside a DepthArea,
  DredgedArea or UnsurveyedArea. Each condition and the one row it can't
  decide, a TSS lane part that is a junction, are listed in the S-101 README.
  S-158:101 Critical coverage is now 71 of 71.
- **S-101 masked curves and the last S-158:101 Warnings.** The S-101 reader,
  writer and update applicator keep a feature's `MASK` field
  (`S101FeatureRecord.Masks`, S-100 Part 10a): its curves truncated by the
  dataset limit or with portrayal suppressed. A cell without masks is written
  byte for byte as before. Two new Warning rules use them: `101_0017` (a
  surface's curves on the data limit are masked as truncated) and `101_2002`
  (a surface away from the limit doesn't mask its whole boundary). S-158:101
  Warning coverage is now 106 of 106. Portrayal doesn't honour masks yet.
- **S-58 object catalogue Warnings, UOC §6–§12.** `S58Rules` adds the last
  36 S-58 §3.4 Warning checks: attribute combinations on rocks, wrecks,
  obstructions and marine farms, seabed NATSUR and NATQUA, tracks and
  navigation lines outside a C_AGGR, cables and pipes not in use, bridge
  clearances, navigational aid master–slave relationships, light characters
  and directional sectors, floating aids on land, and intertidal areas on
  mean sea level. S-58 Warning coverage is now 111 of 113; 90b and 90c need
  the DDR, which the reader doesn't keep
  ([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)).

- **S-58 object catalogue Warnings, UOC §2–§5.** `S58Rules` adds 37 S-58
  §3.4 Warning checks on meta objects, natural and cultural features and
  depths: missing PERSTA, PEREND and SORDAT, repeated POSACC and coverage
  meta objects, cable and seabed areas on land, inland waters that repeat a
  SEAARE or lie off land, coastline categories along marsh, salt pan,
  glacier and mangrove, tunnels over other features, empty depth ranges,
  missing 0 m contours, deep soundings that aren't deep and contour values
  between depth areas. S-58 Warning coverage is now 75 of 113
  ([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)).

- **S-58 §3.1 and §3.2 Warnings.** `S58Rules` adds 36 S-58 Warning checks:
  24 of the 26 in §3.1 and all 12 in §3.2. They flag lines that should be
  chained or that share edges with their own class, depth area limits that
  aren't contour values, floating contours, unsupported daymarks and
  buildings, anchorages in prohibited areas, coincident lights with the same
  character, masked and data-limit edges, padded attribute values,
  coincident nodes, shared FOIDs, national text that repeats its twin,
  tidal stream panel values and dense edge vertices. 90b and 90c need the
  DDR, which the reader doesn't keep. S-58 Warning coverage is now 38 of
  113 ([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)).

- **S-57 cells name the S-101 edition that draws them.** Their Datasets row
  reads "S-57 · drawn with S-101 2.1.0". S-57 cells are translated to the
  latest S-101 edition's types, so the Edition setting in **Catalogues**
  doesn't change them; the tooltip says so
  (`S57DatasetProcessor.DrawnWithEdition`).
- **How many values a converted chart leaves out.** When SoundCharts draws a
  2.0.0 chart with S-101 2.1.0, the Datasets row's tooltip and the inspector's
  *Converted from* line say how many of its values 2.1.0 no longer has, such
  as a restricted area's *Dredging Area* category. The library exposes the
  count as `S101DatasetProcessor.ValuesNotInEdition`, and
  `set_catalogue_version` returns it per chart as `valuesNotInEdition`.
- **Air draft in `s100 route check` and `check_route`.** `s100 route check`
  takes `--air-draft` and `--air-gap`, and `check_route`'s `vessel` takes
  `airDraftMeters` and `requiredAirGapMeters`, so bridge spans at or below air
  draft + gap are Must review outside SoundCharts too. `check_route` on a
  SoundCharts route uses the Passage card's air draft unless the request sets
  one.
- **Air draft in route checks.** A `PassagePlan` has an `AirDraft` and a
  `RequiredAirGap`. The chart check portrays with their sum as the S-101
  Safety Height, and a bridge span whose charted clearance is at or below
  it is a Must review `route_check.overhead_on_route` finding; the meta line
  shows the clearance. Without an air draft every span is listed to check.
  SoundCharts' Passage card has **Air draft** and **Required air gap** in
  **Your check settings**, and the viewer's `set_passage` MCP tool takes
  `airDraftMeters` and `requiredAirGapMeters`.

- **Catalogue editions in Object information and the chart reference.** A
  feature's caption names the edition that drew it ("drawn with 2.1.0"). A
  feature whose type the conversion changed says what its chart encodes it
  as, and a value the drawing edition doesn't define is shown muted rather
  than dropped (`FeatureInfo.Edition`, `PickAttribute.IsNotInEdition`). The
  Chart reference activity follows the edition policy.

- **Safety Height and Preferred Languages in SoundCharts.** **Settings** >
  **Chart display** > **Mariner Settings** has a **Safety Height**: with the
  S-101 2.1.0 portrayal, a bridge span whose vertical clearance is missing or
  at or below it raises a navigation hazard alert. **National Language** is
  replaced by **Preferred Languages**, an ordered list sent to S-101 2.1.0 as
  `PreferredLanguage`; S-101 2.0.0, S-401 and S-131 use its first language.
  In the libraries, `MarinerSettings.NationalLanguage` is replaced by
  `MarinerSettings.PreferredLanguages`, and ISO 639-2/B codes such as `fre`
  are read as their /T forms, including by the CLI's `--national-language`.

- **Choose the catalogue edition in SoundCharts.** For a product bundled at
  more than one edition (S-101 2.1.0 and 2.0.0), the product's details in
  **Catalogues** have an **Edition** chooser: **Latest** (the default, which
  converts older charts), **Match each chart's edition**, or a pinned
  version under **Always use**. A change redraws the product's datasets at
  once, with **Undo**, and is kept after restart. Rows are tagged *Pinned*,
  *Matches charts* or *Pin unavailable*. Datasets rows show the edition a
  chart was made for and drawn with, and the inspector has an **Edition**
  field. The viewer's `--catalogue-version` option sets it for one session, and
  the viewer's MCP server has `set_catalogue_version`. Validation, in the
  libraries and `s100 validate`, checks each chart against the feature
  catalogue of its own edition, whichever edition draws it.
- **`Hdf5WriteGroup.RemoveAttribute`.** An HDF5 tree being built can now
  drop an attribute, as well as replace one. The test scenario generator uses
  it to write S-102 surfaces with the public `S102DatasetWriter` in place of
  its own HDF5 code, then applies producer quirks such as a missing vertical
  datum to the encoded file
  ([#1846](https://github.com/philliphoff/EncDotNet.S100/issues/1846)).
- **`Hdf5WriteGroup.RemoveGroup` and `RenameGroup`.** An HDF5 tree being
  built can now drop a child group and rename one in place. The test
  scenario generator now writes its S-104 and S-111 grids and station series
  with the public `S104GriddedWriter`, `S104StationSeriesWriter`,
  `S111GriddedWriter` and `S111StationSeriesWriter`, then takes the steps in
  a record gap out of the encoded S-104 grid and renumbers the rest
  ([#1846](https://github.com/philliphoff/EncDotNet.S100/issues/1846)).
- **S-104 conversion: gridded datum offset.** `s100 s104 convert
  --datum-offset-grid <FILE>` (`S104ConversionOptions.DatumOffsetGrid`,
  `DatumOffsetGrid`) moves model heights to the `--vertical-datum` given by
  an offset that varies over the area, such as a separation grid of mean sea
  level above LAT: a NetCDF-CF file with one variable in length units on a
  regular latitude/longitude grid (`NetCdfDatumOffsetGrid`;
  `--datum-offset-variable` names it when several qualify). The sign
  convention is that of `--datum-offset`, and the offset is interpolated
  bilinearly at each node written, on a regular grid and with `--regrid`.
  A node written with a height outside the offset grid, next to a missing
  offset or with an offset over 20 m either way is refused (exit 2), and
  `--datum-offset` with `--datum-offset-grid` exits 2. The summary and
  `methodWaterLevelProduct` name the file and variable and give the range of
  offsets applied
  ([#1845](https://github.com/philliphoff/EncDotNet.S100/issues/1845)).
- **S-158:101 update, exchange-set and encoding checks.** 17 more
  S-158:101 Critical checks (69 of 71 now): an update against its base cell
  (limits, update number, reference date), a base cell against its exchange
  catalogue bounding box and polygons, the 10 MB file limit, TIFF pictures,
  the ISO 8211 update fields (`FOID`, `CUCO`, `CCOC`, `COCC`) and the record
  order. They read a new `S101DatasetFiles` from `ValidationContext.Services`.
  `s100 validate` passes it for an S-101 cell with its updates and for the
  S-101 cells of an S-100 exchange set (`S101ExchangeSetValidation`).
  `S101DocumentWriter` now writes information records before spatial records,
  as S-101 Annex B-1 orders them
  ([#1827](https://github.com/philliphoff/EncDotNet.S100/issues/1827)).
- **S-158:101 Warning checks on routeing, aids and lights.**
  `S101DatasetRules` adds the 21 IHO S-158:101 Ed 1.1.0 Warning checks of
  S-101 DCEG §15–§27, so 104 of the 106 Warnings are implemented: range
  systems, route components, anchorages, caution areas, speed limits, aid
  equipment and structures, IALA lateral colours, light signal groups,
  ranges and sectors, floating aids, daymarks, small craft facilities,
  construction dates and periodic features. `101_0017` and `101_2002`
  wait for the reader to keep the `MASK` field
  ([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)).
- **S-158:101 Warning checks on hazards, cables and pipelines.**
  `S101DatasetRules` adds the 17 IHO S-158:101 Ed 1.1.0 Warning checks on
  hazards, cables and pipelines (S-101 DCEG §13–§14): the linked-table
  attribute combinations of rocks, wrecks, obstructions and marine farms,
  shoal rocks against their depth area, danger areas against their shoalest
  danger, heights of wrecks and obstructions, mangroves, wellhead products,
  and cables and pipelines on land or out of use
  ([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)).
- **S-158:101 Warning checks on depths and the seabed.** `S101DatasetRules`
  adds the 17 IHO S-158:101 Ed 1.1.0 Warning checks on water turbulence,
  depths and the seabed (S-101 DCEG §10–§12): dredged area ranges and
  edges, 0 m contours at drying lines, contours between depth areas, depth
  ranges against the cell's contours (including isolated shoals and holes),
  seabed curves, layers and qualifying terms, and intertidal seabed areas
  ([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)).
- **S-158:101 Warning checks on features and ports.** `S101DatasetRules`
  adds the 27 IHO S-158:101 Ed 1.1.0 Warning checks on natural features,
  cultural features, landmarks and ports (S-101 DCEG §5–§8): coastlines
  along shoreline constructions, marshes, glaciers and salt pans, rapids and
  waterfalls, land regions, built-up areas, supported buildings, light
  supports, opening bridges and spans over water, clearance decimals,
  disused pipelines, dry surfaces off land, floating structures on the shore
  and port areas that repeat a named sea area
  ([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)).
- **S-158:101 Warning checks on the general encoding rules.**
  `S101DatasetRules` adds 21 of the 22 IHO S-158:101 Ed 1.1.0 Warning checks
  on the general encoding rules (S-101 PS §4.8, DCEG §2–§4): curves that
  repeat other curves or surface boundaries, dense control points, optional
  attributes encoded as unknown, repeated information texts, unneeded
  NauticalInformation, scale minimum values, mean sea level datums on
  intertidal areas, split data coverage, and quality of bathymetric data and
  survey consistency
  ([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)).
- **All S-158:101 Error checks.** `S101DatasetRules` adds the last 18 IHO
  S-158:101 Ed 1.1.0 Error checks, so all 214 are implemented: points in
  surfaces of the same type, zero-padded values, SpatialQuality on surfaces
  and curves, attributes repeated from meta features, uncertainties against
  zones of confidence, slack tidal streams, hazards of unknown depth with an
  uncertainty, radar reflectors on conspicuous features and MRCC stations.
  `S101DocumentReader` and `S101DocumentWriter` now keep the information
  associations of spatial records
  ([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)).
- **S-158:101 Error checks on buoyage and quality of bathymetric data.**
  `S101DatasetRules` adds 20 of the 23 IHO S-158:101 Ed 1.1.0 Error checks
  on local direction of buoyage and quality of bathymetric data (S-101 DCEG
  §3.7–§3.8): overlapping and misplaced buoyage directions, depths and
  unsurveyed areas without quality data, quality layers, uncertainties of
  hazards and dredged areas, unsurveyed and unassessed quality values,
  survey dates, zones of confidence, and uncertainties given twice
  ([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)).
- **S-158:101 Error checks on datums and quality of survey.**
  `S101DatasetRules` adds the 14 IHO S-158:101 Ed 1.1.0 Error checks on
  sounding and vertical datums and quality of survey (S-101 DCEG
  §3.9–§3.11, and `101_1043`): overlapping datum areas, soundings, depths
  and heights across datum boundaries, the sounding datum against the
  vertical CRS, intertidal areas with one datum for both, vertical datums
  without a height, and quality of survey values
  ([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)).
- **S-158:101 Error checks on the general encoding rules.**
  `S101DatasetRules` adds 21 of the 23 IHO S-158:101 Ed 1.1.0 Error checks
  on the general encoding rules (S-101 DCEG §2): multiplicity of features,
  mandatory attribute values (linked table `101_1004`), English information,
  date ranges, colour patterns, updates that move the data coverage,
  heights, feature names, scale minimums of aggregations and against the
  optimum display scale, and service hours intervals. The SpatialQuality
  checks `101_1010` and `101_1011` wait on the reader
  ([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)).
- **S-158:101 Error checks on text placement and information types.**
  `S101DatasetRules` adds the 9 IHO S-158:101 Ed 1.1.0 Error checks on text
  placement and information types (S-101 DCEG §23–§24): text placement scale
  limits and text types, service hours that overlap, are out of order,
  have unpaired times or unknown intervals, and pictures for features that
  don't allow them ([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)).
- **S-104 conversion: constant datum offset.** `s100 s104 convert
  --datum-offset <METRES>` (`S104ConversionOptions.DatumOffset`) moves model
  heights to the `--vertical-datum` given: the offset is the height of the
  model's datum above that datum, and each height written is the model's
  height plus the offset. Fill values and trends don't change, on a regular
  grid and with `--regrid`. Offsets that aren't finite or are over 20 m either
  way are refused (exit 2). The summary and `methodWaterLevelProduct` state
  the offset and its sign convention
  ([#1845](https://github.com/philliphoff/EncDotNet.S100/issues/1845)).
- **S-158:101 Error checks on ports.** `S101DatasetRules` adds the 14 IHO
  S-158:101 Ed 1.1.0 Error checks on ports (S-101 DCEG §8): coastlines
  between finished land areas, pile categories, dykes and dams with their
  shoreline constructions, shoreline construction surfaces on the skin of the
  earth, gate clearances, docks apart from the shoreline, and pontoons in
  the water ([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)).
- **S-104 data coding format check.** `S104-R-1.2` now accepts only data
  coding format 2 (regular grid) for a gridded `S104Dataset` and reports
  format 3 (ungeorectified grid) as an Error, as S-104 Edition 2.0.0
  Table 10-1 and Table 12-2 allow only format 2.
- **S-158:101 Error checks on cultural features and landmarks.**
  `S101DatasetRules` adds the 14 IHO S-158:101 Ed 1.1.0 Error checks on
  cultural features and landmarks (S-101 DCEG §6–§7): built-up areas on land,
  bridge aggregations with their pylons and spans, overhead cable clearances,
  dry pylons, tunnels over canals, wingless windmills, bridge and dam
  landmarks, and the attributes of onshore and offshore wind turbines
  ([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)).
- **S-158:101 Error checks on natural features.** `S101DatasetRules` adds
  the 17 IHO S-158:101 Ed 1.1.0 Error checks on natural features (S-101 DCEG
  §5): coastlines against land areas, inland water and lava flows, land
  areas bounded by coastline or the other features of linked table
  `101_1116`, islands in inland water, island group names, land elevations,
  waterfalls, rivers and lakes, ice areas, slopes and tideways
  ([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)).
- **S-158:101 Error checks on attributes.** `S101DatasetRules` adds the 23
  IHO S-158:101 Ed 1.1.0 Error checks on attributes and their values (S-101
  DCEG §27–§29): colour patterns, date ranges, depth ranges, clearance
  uncertainties without a value, permanent features with periodic dates,
  features whose `waterLevelEffect` disagrees with the land or intertidal
  areas they lie in, `information` file references and texts, and sector
  limits. The `periodicDateRange` and `information` checks also read
  information types
  ([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)).
- **S-158:101 Error checks on areas and lights.** `S101DatasetRules` adds
  the 18 IHO S-158:101 Ed 1.1.0 Error checks on regulated and restricted
  areas (S-101 DCEG §16, §17) and on lights (DCEG §19): territorial seas and
  exclusive economic zones, reported anchorages, dumping grounds, pollution
  regulation areas and restricted areas; and signal periods against their
  sequences, fixed and rhythmic lights, lights on buoys, disposed and
  emergency lights, major lights on land, directional light sectors and
  sector lines
  ([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)).
- **S-158:101 Error checks on tracks and routeing measures.**
  `S101DatasetRules` adds the 15 IHO S-158:101 Ed 1.1.0 Error checks on
  tracks and routeing measures (S-101 DCEG §15): navigation lines and the
  recommended tracks they share geometry with, straight leading lines,
  tracks over land, measured distances in range systems, fairway systems,
  deep water routes over surveyed water, and the parts of a traffic
  separation scheme. The orientation checks `101_1286`, `101_1287` and
  `101_1293`–`101_1296` now read the simple `orientationValue` of
  RecommendedTrack and the route centrelines; they found nothing before
  ([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)).
- **S-158:101 Error checks on depths and hazards.** `S101DatasetRules` now
  implements the first batch of IHO S-158:101 Ed 1.1.0 Error checks: 31 of
  the 34 on depths (S-101 DCEG §11) and on obstructions and hazards (DCEG
  §13). They check soundings against the depth range of the area they lie
  in, repeated sounding positions and survey techniques, swept areas, depth
  contours on land, drying and awash surfaces in depth areas, hazards and
  foul ground in water areas, and each rock, wreck and obstruction sounding
  against its `expositionOfSounding` and the surrounding depth range. Their
  findings are Errors, not Critical; the other Error checks follow by
  section ([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)).
- **S-58 logical-consistency Errors.** `S58Rules` adds the nine S-58 §3.4
  Error checks that cite logical consistency: points repeating an area of
  their class, wingless landmarks, covers-and-uncovers and awash areas over
  depth areas, intertidal areas where the vertical and sounding datums are
  the same, track and navigation line orientations, lights that are all
  restricted, directional lights on floating aids, and major lights on land
  without a structure. S-58 Error coverage is now 291 of 296; the rest need
  data the cell or the reader doesn't give. On NOAA cells most findings are
  drying depth areas in Great Lakes and inland cells (1809a)
  ([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)).
- **S-58 object catalogue Errors, UOC §12–§15.** `S58Rules` adds 37 of the
  38 S-58 §3.4 Error checks on S-57 UOC §12 (aids to navigation) and §15
  (collections): 19 more prohibited attributes, radar reflectors, M_NSYS
  orientation overlaps, MARSYS repeated from M_NSYS, light attributes
  (ORIENT, rhythm, VERDAT, multiplicity, emergency lights), radiobeacon
  orientation and collection members. NOAA cells give one finding
  ([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)).
- **S-58 object catalogue Errors, UOC §7–§11.** `S58Rules` adds 32 of the
  33 S-58 §3.4 Error checks on S-57 UOC §7–§11: 15 more prohibited
  attributes, SBDARE NATSUR separators, mooring buoys, leading lines and
  their tracks, traffic separation scheme boundaries, separation lines and
  zones, crossings and roundabouts, deep water routes on depth areas,
  territorial seas and economic zones, and cable and pipeline categories and
  conditions. NOAA cells give four findings
  ([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)).
- **S-58 object catalogue Errors, UOC §5–§6.** `S58Rules` adds the 34 S-58
  §3.4 Error checks on S-57 UOC §5 and §6 (depths, rocks, wrecks and
  obstructions): eight more prohibited attributes, soundings against the
  DRVAL1 of their depth area, swept areas against their `M_QUAL`, and the
  EXPSOU of WRECKS, OBSTRN and UWTROC against the depth range around them
  ([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)).
- **S-58 object catalogue Errors, UOC §4.** `S58Rules` adds the 48 S-58
  §3.4 Error checks on S-57 UOC §4 (topography, coastline, ports, natural
  and cultural features): 32 attributes an object class may not carry
  (`S58Rules.ProhibitedAttributeRules`), LNDARE edges bounded by a
  coastline, construction or water, shorelines on inland water, structures
  that must lie on land or on Group 1 areas, dyke shorelines, bridge
  pylons, and the encodings ECDIS doesn't display (1797). NOAA cells give
  eight findings in all
  ([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)).
- **S-58 object catalogue Errors, UOC §2–§3.** `S58Rules` adds the 40 S-58
  §3.4 Error checks on S-57 UOC §2 and §3: HORDAT and VERDAT use, `M_VDAT`,
  `M_SDAT` and `M_CSCL` against DSPM and each other, features and soundings
  split by datum areas, SORDAT, SURSTA, SUREND, TIMSTA and TIMEND formats,
  `M_QUAL` accuracy against CATZOC, SOUACC, TECSOU and QUASOU repeated or
  degraded under `M_QUAL` and `M_SREL`, HORACC and VERACC, SCAMIN against
  the compilation scale, tide and tidal stream prediction methods, and text
  attribute limits. On NOAA cells most findings are SORDAT written
  `CCYYMM00` ([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)).
- **S-58 data structure Errors.** `S58Rules` adds 40 of the 42 S-58 §3.1
  Error checks and the last three §3.2 Errors it can run (502, 513, 555b):
  duplicated edges, vertices and soundings, point pointers, masked lines,
  date, sector, scale and depth ranges, straight tracks, features that must
  lie on land or in water (LNDELV, SLOGRD, BUAARE, coastlines, `WATLEV`
  1–5), recommended tracks clear of land and drying features, duplicate
  features and collections, relationship loops and missing related
  features, ASCII comments, meta values repeated on geo objects, and record
  order. 94 (update pointers that change nothing) and 502 (cell files over
  5 MB) run in `S58Rules.ExchangeSetRules`
  ([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)).
- **S-58 product specification Errors.** `S58Rules` adds 43 of the 47 S-58
  §3.2 Error checks, reported as `Error`: rectangular `M_COVR` and `M_QUAL`
  cover of depth areas, COLOUR and COLPAT, empty attributes an object needs
  (509), padded numbers, contradictory STATUS values, PERSTA and PEREND,
  SIGGRP, SIGSEQ and SIGPER, TS_TSP, master and slave geometry, collection
  objects, DSSI lexical levels and national text without its international
  counterpart. On NOAA cells most findings are 509 for DEPARE areas with an
  empty DRVAL1. The S-57 package README lists the checks and S-58 coverage by
  class ([#1826](https://github.com/philliphoff/EncDotNet.S100/issues/1826)).
- **S-58 exchange-set checks.** `S58Rules.ExchangeSetRules` implements the
  IHO S-58 Ed 8.0.0 §3.3 exchange-set checks on an `S58ExchangeSet` (the
  `CATALOG.031`, the files it lists and each base cell with its updates): the
  catalogue's presence, format and `ENC_ROOT` folder, volume names, CRCs, text
  and picture files, update numbers, lexical levels, agencies and FOIDs, and
  catalogue and coverage limits. Each fires on its IHO S-58 Ed 8.0 test cell.
  `s100 validate CATALOG.031` now runs them, and S-58 on every base cell with
  its updates applied, after verifying the CRCs; the JSON report gains a
  `validation` object
  ([#1827](https://github.com/philliphoff/EncDotNet.S100/issues/1827)).
- **Uncertainty from a GeoTIFF band.** `s100 s102 convert --uncertainty-band
  <N>` writes a second band of a GeoTIFF as the S-102 uncertainty of each
  cell, in metres (S-102 Ed 3.0.0 §4.4.2.1, Table 10-3), where it was the
  fill value before. The band has its own GDAL scale, offset and units, and
  `--positive` doesn't negate it; NaN and `GDAL_NODATA` become the fill
  value. A negative uncertainty in a cell that would be written exits `2`
  before anything is written, as do a band the file doesn't have and the
  depth band itself; a multi-band file without `--band` still exits `4`. The
  summary's `Uncertainty:` line names the band. In the library,
  `GeoTiffReader.Read(path, positive, band, uncertaintyBand)` fills
  `SurveyGrid.Uncertainty`, decoding each strip or tile once for both bands
  when they are interleaved, and `GeoTiffGrid` has `UncertaintyBand`,
  `UncertaintyBandDescription`, `UncertaintySampleType` and
  `UncertaintyMetresPerUnit`
  ([#1846](https://github.com/philliphoff/EncDotNet.S100/issues/1846)).
- **NetCDF-4 character text keeps non-ASCII characters.**
  `NetCdfFile.ReadText` decodes a NetCDF-4 character (`NC_CHAR`) variable's
  rows as UTF-8, as it already did for NetCDF-3, so a name such as
  "Göteborg" is no longer read with replacement characters
  ([#1845](https://github.com/philliphoff/EncDotNet.S100/issues/1845)).
- **S-158:100 checks for the GML products.** The rule packs of S-122, S-123,
  S-124, S-125, S-127, S-128, S-129, S-131, S-201, S-411, S-412 and S-421 run
  22 of the 23 generic IHO S-158:100 Ed 1.0.0 checks for S-100 Part 10b: the
  identification header, CRS, coordinates, associations and masks. See
  [GML encoding checks](../src/EncDotNet.S100.Core/README.md#gml-encoding-checks).
  Breaking change: the packs' own coordinate range rules are now
  `S158-100-100_0183`, their curve length rules `S158-100-100_0182` and their
  unresolved reference rules `S158-100-100_0172` and `S158-100-100_0178`. All
  are Critical, as the check list classes them; each product's README lists its
  old ids ([#2192](https://github.com/philliphoff/EncDotNet.S100/issues/2192)).
- **S-158:100 checks for S-101 cells.** `S158Part100Rules` implements the
  generic IHO S-158:100 Ed 1.0.0 checks that S-158:101 applies to S-101 —
  64 Critical data checks from S-100 Parts 5, 5a, 7 and 10a (feature
  catalogue, geometry and ISO 8211 encoding) — over the `S101Document`
  model, so other ISO 8211 products can reuse them. `S101DatasetRules.Default`
  runs them first. The old generic rules are rekeyed: `S101-R-1.1` is
  `S158-100-100_0149`, `S101-R-1.2` is `S158-100-100_0070` and
  `S158-100-100_0004`, `S101-R-3.1` and `S101-R-5.2` are `S158-100-100_0010`,
  `S101-R-3.2` is `S158-100-100_0024`, `S101-R-3.3` is `S158-100-100_0143`,
  `S101-R-4.1` is `S158-100-100_0005` and `S101-R-5.1` is
  `S158-100-100_0066`; all are now Critical, as the check list classes them
  ([#1840](https://github.com/philliphoff/EncDotNet.S100/issues/1840)).
- **S-58 coverage, object and attribute checks; S-57 validation is S-58
  only.** `S58Rules` adds the S-58 §3.2 and §3.4 Critical checks that run on
  the parsed cell: features inside the data coverage, the skin of the earth
  (groups, coverage, overlaps), prohibited and unknown object classes and
  attributes, mandatory attributes, date formats, single values, shared
  FOIDs, NEWOBJ virtual AtoNs, the file name and data structure, track and
  route orientation, aids to navigation and their equipment, and master and
  slave dates. Each fires on its IHO S-58 Ed 8.0 test cell. Breaking change:
  `S57DatasetProcessor.Validate()` no longer runs the S-101 pack on the
  translated cell, so S-57 reports have no `S101-as-S57/*` findings; S-57
  cells are judged by S-58 alone
  ([#1825](https://github.com/philliphoff/EncDotNet.S100/issues/1825)).
- **S-158:101 checks for S-101 cells.** `S101DatasetRules` now implements
  IHO S-158:101 Ed 1.1.0 *ENC Validation Checks*: 52 of the 71 Critical
  checks, among them the skin-of-the-earth topology and coverage checks,
  display scales, structure and equipment, depth contours, hazards and
  route orientations. Rules are keyed to the check (`S158-101-101_1226`),
  take its class and cite it through `SourceCheck`; the other 19 Critical
  checks are listed in `S101DatasetRules.S158Part101Deferred` with why.
  `S101-R-2.1` is now `S158-101-101_0005` and a Warning, as the check list
  classes it. The reader keeps three fields the checks need: a curve's
  interpolation (`SEGH`), a spatial association's `SMIN` and `SMAX`, and a
  point's Z (`C3IT`), and the writer writes them
  ([#1832](https://github.com/philliphoff/EncDotNet.S100/issues/1832)).
- **S-58 structure and topology checks.** `S58Rules` now runs the S-58 §3.1
  Critical checks that need only the parsed cell: record names and
  identifiers, spatial pointer values, edge sequence and direction, area
  boundaries (closure, winding, exterior first, nesting, self-crossing),
  edge and node topology, the skin of the earth, structures on supporting
  objects, depth contours, master/slave links and size limits. Each fires on
  its IHO S-58 Ed 8.0 test cell; `tools/s58-checks/fetch-test-datasets.sh`
  fetches the cells for the test that checks this
  ([#1831](https://github.com/philliphoff/EncDotNet.S100/issues/1831)).
- **Exact FVCOM times.** FVCOM writes `time` as float32 modified Julian
  days, which resolve only 337.5 s in 2026, so `s100 s111 convert` read
  hourly FVCOM output as uneven steps minutes off the hour and stopped.
  NetCDF water level and current reads now take the time from FVCOM's
  integer `Itime` (days) and `Itime2` (milliseconds into the day) when both
  are well formed, even where `time` disagrees, then from the `Times`
  strings, then from `time`. Files without `Itime` or `Itime2` are read as
  before. `NetCdfFile.ReadText` reads character and string variables
- **Curvilinear grids and meshes to S-104, regridded on request.**
  `s100 s104 convert --regrid --cell-size <degrees>` converts water level on a
  curvilinear grid (ROMS) or an unstructured mesh (FVCOM, ADCIRC, UGRID) by
  interpolating it linearly onto a regular grid, since S-104 Edition 2.0.0
  allows only data coding format 2 (Table 10-1). Heights are bilinear within
  the model's grid cells and barycentric within its own mesh triangles (`nv`,
  `element` or `face_node_connectivity`; a mesh without them is refused).
  Grid points are whole multiples of the cell size over the model's extent or
  `--bbox`; points outside the model, and points whose cell has a land
  (`mask_rho`) or missing corner, get the fill value. Trends come from the
  interpolated heights, and `methodWaterLevelProduct` says how the heights
  were interpolated. Without `--regrid` such files are still refused, and
  the message now names the options; `--regrid` needs `--cell-size`, and
  `--cell-size` alone doesn't regrid. In the library, `LinearRegridder` builds
  the weights once and applies them to every time step;
  `NetCdfWaterLevelGrid.Open` takes `NetCdfWaterLevelGridOptions` (variable,
  `RegridCellSize`, `RegridBounds`) in place of a variable name, and a
  curvilinear grid or mesh without a cell size throws
  `RegridRequiredException`
  ([#1845](https://github.com/philliphoff/EncDotNet.S100/issues/1845)).
- **S-104 and S-111 writers write the cell extent.** `S104GriddedWriter`
  and `S111GriddedWriter`, and so `s100 s104 convert` and `s100 s111 convert`
  for regular grids, wrote the root and instance bounding boxes at the outer
  grid points. They now write the cell extent the readers report: half a
  spacing outside the outer grid points, rounded outward and kept within
  latitudes −90 to 90 and longitudes −180 to 180. The writers still write no
  `dataOffsetCode`: S-104 Ed 2.0.0 §7.9.1 and S-111 Ed 2.0.0 §7.9 say not to
  encode it for values at the grid points, and code 5 is for values at the
  centres of the cells between grid points, with one row and one column
  fewer than the points (S-104 §10.2.2.7). The readers now report a declared
  code as `S104Dataset.DataOffsetCode` and `S111Dataset.DataOffsetCode`, but
  read the grid the same way whatever it says, so the S-164 datasets, which
  declare 5 with a value at every grid point, read as before
  ([#1849](https://github.com/philliphoff/EncDotNet.S100/issues/1849)).
- **S-104 and S-111 cell-centre grids.** A grid that declares
  `dataOffsetCode` 5 with a `values` array one row and one column smaller
  than `numPointsLatitudinal` by `numPointsLongitudinal` has its values at
  the cell centres (S-104 Ed 2.0.0 §10.2.2.7, Note; S-111 Ed 2.0.0 §7.9). The
  readers now read it that way: the origin moves half a spacing north-east,
  there's one point fewer each way, and `WaterLevelCoverage` and
  `SurfaceCurrentCoverage` set `PointsAtCellCentres`. Before, its values were
  laid out on the declared grid points, one column short per row, and it
  failed `S104-R-1.1` or `S111-R-1.1`.
  A full-size array with code 5, as in the S-164 datasets and NOAA's S-104
  files, reads as before.
  The readers tell the two apart from the shape of the first time step's
  `values` dataset, which the new `IHdf5Group.TryGetDatasetShape` reads
  without reading the data, so deferred S-111 reads stay deferred. New rules:
  `S104-R-1.3` and `S111-R-1.3` (Warning) report a `dataOffsetCode` other
  than 1 or 5, which Table 12-2 row 14 doesn't allow; `S104-R-1.4` and
  `S111-R-1.4` (Info) report code 5 on a grid read at its grid points,
  including the S-164 datasets and NOAA's S-104 files
  ([#1849](https://github.com/philliphoff/EncDotNet.S100/issues/1849)).
- **GeoTIFF band selection.** `s100 s102 convert --band <n>` reads one band
  of a multi-band GeoTIFF, numbered from 1 as GDAL numbers them, so a file
  with elevation and uncertainty bands, or an alpha band, no longer has to be
  split with `gdal_translate -b` first. Bands can be interleaved or planar,
  with every compression and predictor the reader supports; predictors 2
  and 3 run across an interleaved pixel's samples as libtiff does. Only the
  chosen band's sample type has to be supported, and its own GDAL scale,
  offset, unit type and description are used. A multi-band file without
  `--band` still exits `4`, and now names the option; a band the file
  doesn't have exits `2`, as does `--band` with a BAG, an ESRI ASCII grid or
  an XYZ file. In the library, `GeoTiffReader.Read` takes a `band`,
  `GeoTiffReader.CountBands` counts them, and `GeoTiffGrid` has `Band`,
  `BandCount` and `BandDescription`. The GeoTIFF notes in `docs/cli.md` move
  from `render` to `s102 convert`, where they belong
  ([#1846](https://github.com/philliphoff/EncDotNet.S100/issues/1846)).
- **S-58 checks for S-57 cells.** S-57 cells are now checked against IHO S-58
  Ed 8.0.0 *ENC Validation Checks* on the cell itself. `S58Rules` replaces
  `S57PreTranslationRules`: rules are keyed to the S-58 check (`S58-1504a`),
  take its class (Critical, Error or Warning) and cite it through
  `SourceCheck`. This first set covers check 2000 (the attribute values
  allowed on each object class) and the checks on the `DSID` and `DSPM`
  fields and the mandatory meta objects; the `S57-R-1.1` and `S57-R-1.2` rules
  are gone. `S101ToS57Translator` applies check 2000 as it writes: a value
  S-58 disallows is dropped unless the S-65 Annex C clause for the feature
  type tells producers to keep it, and those kept values are reported as
  expected findings with the clause. `s100 s101 convert --to s57` and
  `s100 nis convert` print the S-58 results and add them to `--report`
  ([#1824](https://github.com/philliphoff/EncDotNet.S100/issues/1824)).
- **S-104, S-111 and weather grid extents match the cells.** An S-104 or
  S-111 grid's extent, and a weather grid's coverage extent, used to run from
  the origin to one spacing past the last grid point, which left out half a
  cell on the south and west and reached half a cell too far on the north and
  east; the catalog's S-104 and S-111 bounds stopped at the grid points. Each grid point stands for the cell around it (S-104 Ed
  2.0.0 §7.9.1, S-111 Ed 2.0.0 §7.9; GRIB2 and CF values are at the grid
  points), so the coverage source's native extent, `ReadMetadata`, the
  catalog's dataset bounds and the S-111 frame used by the S-98 rule that
  hides model current arrows now run half a spacing outside the outer grid
  points, as S-102's do. Picks, the MCP `sample` tool and route checks'
  S-104 and S-111 lookups now find the nearest grid point anywhere in that
  box; before, `sample` and route checks found nothing in the outer half
  cells. A weather grid's isolines are framed on the same box as its fills.
  The new `GridMetadata.CellExtent` and `GridMetadata.GetCellExtent` give the
  extent for any regular grid, and `CoverageExtent.ToWgs84Bounds` is removed:
  use `CoverageMetadata.GetGeographicExtent`
  ([#1849](https://github.com/philliphoff/EncDotNet.S100/issues/1849)).
- **Curvilinear grids and meshes to S-111.** `s100 s111 convert` also reads
  currents on a curvilinear grid (2-D latitude and longitude, as ROMS writes)
  or an unstructured mesh (FVCOM nodes or element centres, or a UGRID
  `mesh_topology`), and writes them in S-111 data coding format 3
  (ungeorectified grid) at the model's own points, without interpolation.
  ROMS `u` and `v` on their staggered points are averaged to the rho points,
  and velocity along the grid's axes is turned to east and north by the grid
  `angle`. Terrain-following levels are read only at s = 0, the sea surface,
  so ROMS `s_rho` and FVCOM `siglay` are still refused. `--bbox` keeps the
  points inside the box, and the summary says which data coding format was
  written and why. S-104 Edition 2.0.0 allows only regular grids, so
  `s100 s104 convert` refuses curvilinear grids and meshes unless asked to
  regrid them (above). In the library, `S111UngeorectifiedGridWriter` writes format 3,
  `NetCdfCurrentGrid` has `Geometry` and `Points`, and
  `S111ConversionResult.Dataset` is an `S111DatasetData` with an `Encode()`
  method
  ([#1845](https://github.com/philliphoff/EncDotNet.S100/issues/1845)).
- **GeoTIFF to S-102.** `s100 s102 convert` reads a single-band GeoTIFF of
  depths or elevations, with a managed reader and no new dependency: classic
  TIFF and BigTIFF, strips or tiles, no compression, LZW, Deflate or
  PackBits, predictors 1 to 3, and float or integer samples with
  `GDAL_NODATA`. The grid origin is the south-west pixel's centre for both
  `PixelIsArea` and `PixelIsPoint`. `--positive` is required; the CRS comes
  from the GeoKeys and is checked against S-102 Table 5-1, and the vertical
  datum comes from `VerticalCSTypeGeoKey` when it names one S-102 datum, else
  `--vertical-datum`. JPEG compression, more than one band and rotated grids
  exit `4`. In the library, `EncDotNet.S100.Datasets.S102.Grids.GeoTiffReader`
  returns a `GeoTiffGrid`
  ([#1846](https://github.com/philliphoff/EncDotNet.S100/issues/1846)).
- **S-102 extents no longer shifted half a cell.** S-102 grid points are
  cell centres, but the reader computed a grid's extent from the origin to
  one spacing past the last point, which put it half a cell north and east
  of the data. `S102DatasetReader.ReadMetadata`, the coverage source's
  native extent and the catalog's dataset bounds now run half a cell outside
  the outer grid points, matching the bounding boxes the writer and NOAA
  write (S-102 Ed 3.0.0 §4.2.1.1.6). A pick or a route check's charted depth
  now finds the cell centred on the nearest grid point, the cell the
  renderers draw, instead of the one whose south-west corner is below the
  position; this also applies to S-104 and S-111 picks. The new
  `BathymetryCoverage.CellExtent` gives a coverage's extent
  ([#1849](https://github.com/philliphoff/EncDotNet.S100/issues/1849)).
- **ESRI ASCII grids and XYZ soundings to S-102.** `s100 s102 convert` also
  reads ESRI ASCII grids and XYZ files, recognised by their content. Points
  that lie on a regular grid are written as that grid; scattered soundings
  are binned into cells of `--cell-size` with `--statistic shoalest` (the
  default), `mean` or `deepest`, and empty cells stay at the fill value.
  These formats don't state a sign, so `--positive up` or `--positive down`
  is required, as is `--vertical-datum`; the CRS comes from a sidecar `.prj`
  file or `--horizontal-crs`. A `.prj` naming a CRS that S-102 Table 5-1
  doesn't list, such as NAD83 / UTM zone 18N, is refused before anything is
  written, with the same `--horizontal-crs` hint as a BAG. In the library, the
  `EncDotNet.S100.Datasets.S102.Grids` namespace has `EsriAsciiGridReader`,
  `XyzReader` and `SoundingBinner`
  ([#1846](https://github.com/philliphoff/EncDotNet.S100/issues/1846)).
- **Convert a BAG to S-102.** `s100 s102 convert` reads a single-resolution
  BAG and writes an S-102 Edition 3.0.0 dataset, with depth as the negated
  elevation. It takes the horizontal CRS and vertical datum from the BAG's
  metadata, or from `--horizontal-crs` and `--vertical-datum` when the
  metadata doesn't identify them, and never guesses either. `--bbox` cuts the
  grid and `--issue-date` sets the date. The output's horizontal CRS must be
  one that S-102 Table 5-1 lists, so a BAG on a NAD83 or ETRS89 UTM zone
  needs `--horizontal-crs` with the WGS 84 zone of the same number, which
  relabels it without a datum shift. In the library,
  `EncDotNet.S100.Datasets.S102.Bag.BagReader` reads the BAG and
  `S102GridCrop` cuts an S-102 grid
  ([#1846](https://github.com/philliphoff/EncDotNet.S100/issues/1846)).
- **NetCDF surface currents to S-111.** `s100 s111 convert` writes surface
  currents on a regular latitude/longitude grid in a NetCDF-CF model file as
  an S-111 regular-grid dataset (data coding format 2). It reads eastward and
  northward velocity, or speed and direction, converts speeds to knots, and
  writes the direction the current flows toward in degrees true. The level is
  never guessed: the shallowest z-level, the one `--depth` names, or the
  file's only level, whose depth must be known. Terrain-following levels,
  curvilinear and unstructured grids are refused. In the library,
  `NetCdfCurrentGrid` (`EncDotNet.S100.Datasets.NetCdf`) reads the grid,
  `NetCdfCurrentConverter.Convert` (`EncDotNet.S100.Datasets.Pipelines`)
  converts it with `S111ConversionOptions`, and `S111GriddedWriter` writes
  data coding format 2. The S-111 station-series writer now writes the
  Edition 2.0.0 vertical reference (`depthTypeIndex` 1 from vertical datum
  48, sea surface, instead of the Edition 1 code 2), the `Group_F` units
  `knot` and `degree`, and `dataDynamicity`; the reader reads
  `dataDynamicity`, `depthTypeIndex` and `verticalDatum`
  ([#1845](https://github.com/philliphoff/EncDotNet.S100/issues/1845)).
- **NetCDF water level to S-104.** `s100 s104 convert` writes water level on
  a regular latitude/longitude grid in a NetCDF-CF model file, such as
  Copernicus Marine `zos`, as an S-104 regular-grid dataset (data coding
  format 2). `--vertical-datum` is required and never guessed; heights are
  converted to metres but not shifted. `--bbox`, `--from`, `--to` and
  `--step` cut the grid and times, trends are derived from neighbouring
  heights, and the dataset says it's model output, not for navigation.
  Curvilinear and unstructured grids (ROMS, FVCOM) are refused. The
  conversion is in the library, for any host:
  `NetCdfWaterLevelConverter.Convert` (`EncDotNet.S100.Datasets.Pipelines`)
  takes a `NetCdfWaterLevelGrid` and `S104ConversionOptions` and returns the
  dataset with the times, grid and issue-time source it chose, or throws
  `GridConversionException`; `S104WaterLevelTrends` derives the trends and
  `S104GriddedWriter` encodes the result. Grids neither NetCDF reader can
  handle throw `UnsupportedGridException` (in `EncDotNet.S100.Core`), which
  `UnsupportedWeatherGridException` now derives from; the water level reader
  throws it directly, and the grid messages no longer say "weather grid"
  ([#1845](https://github.com/philliphoff/EncDotNet.S100/issues/1845)).

## November 2026

- **Critical validation findings and expected findings.** Validation has a
  fourth severity, **Critical**, above Error, matching the S-58 and S-158
  check classes. `s100 validate` fails on critical findings as it does on
  errors, and its summary and JSON `counts` give critical and expected
  findings. A finding with `ExpectedBy` set, such as an S-58 Check 2000 error
  that S-65 Annex C says to ignore in a converted cell, is reported but
  counted apart and never fails. A rule can name the published check it
  implements (`IValidationRule.SourceCheck`, set with
  `ValidationRuleBuilder.WithSourceCheck`). In SoundCharts a dataset with
  critical findings loads and draws as normal; its row shows a Critical badge
  with their count, the Validation tab counts them, and the map overlay draws
  them in dark red and expected findings in grey. `select_dataset` reports
  `criticals` and `expected`
  ([#1828](https://github.com/philliphoff/EncDotNet.S100/issues/1828)).

- **A time per split map.** Each map of a split now has its own time, so one
  map can show low water and the other high water. Each map's header shows
  its time in a chip (**Live +6 h** for a map following now at an offset,
  with **LW** or **HW** near a low or high water), whose menu jumps that map
  to the next low or high water at its tide station. The Timeline has a
  cursor per map: drag one to move that map, Alt-drag (Option-drag) to move
  it alone, and **Link times** keeps the maps' offsets as any of them moves.
  Water level adjustment, picks, overlays and tide stations follow each
  map's time. Times aren't saved: a restored split starts linked at the
  start-up time. Over MCP, `set_view_time` and `step_time` take `map`
  (without it they move the active map, and the link moves the others);
  `set_view_time` takes `live: true` and `tide: "next_low_water"` or
  `"next_high_water"`; the new `set_time_link` links or unlinks the times
  and sets `offsets` from the active map as ISO 8601 durations. `list_maps`
  reports each map's `time`, `live`, `liveOffset` and `timeLinked`, and
  `get_timeline_state` adds `timeLinked` and `maps`. `identify_features`,
  `pick_features` and `sample` without a time use the named map's time, and
  a pick's `shownIn` reports `not_at_time`. `s100 mcp serve` still refuses
  `map`
  ([#1794](https://github.com/philliphoff/EncDotNet.S100/issues/1794),
  [#1804](https://github.com/philliphoff/EncDotNet.S100/issues/1804)).

- **Before/after pairs belong to one setting.** The rule probe holds Safety
  contour, Safety depth and Deep contour at different values (30 m, 40 m and
  50 m) instead of their shared 30 m default, and records them in
  `rule-probes.json` (format 2, `RuleProbeSet.SettingValues`). Each depth
  setting's entry in the Reference tab, and its page in `s100 reference
  export`, now shows only the pairs either side of its own value: Safety
  depth shows a wreck deeper than the safety contour turning from DANGER01 to
  DANGER02, Deep contour the depth areas either side of it, and Safety
  contour the rocks, wrecks and depth areas that change at it. Captions give
  the value the setting was probed at, "… with Safety depth 40 m", rather than
  the value set now, and the note under the pairs reads "Either side of 40 m,
  the value it was probed at". The note that these settings share a default
  is gone. The export, which listed pairs only for on/off settings, now
  lists them for depth settings too
  ([#1788](https://github.com/philliphoff/EncDotNet.S100/issues/1788)).

- **Key line for S-102 picks.** Picking an S-102 surface in Object
  information now shows the depth band the value falls in, such as
  "Shallow Water, 0–30 m", with its **In legend** link. It had shown
  neither, because the Legend labels the band with its range. Picks of
  S-111 speed bands and weather fields find their band the same way,
  south of the equator too
  ([#1697](https://github.com/philliphoff/EncDotNet.S100/issues/1697)).

- **Patterned areas in the chart reference match colour areas.** A feature
  type led by an area fill pattern, such as Seabed Area or Quality of
  Bathymetric Data, now shows the pattern inside the same inset, edged
  rounded patch as a colour-fill area such as Depth Area, instead of filling
  the whole tile. This applies in the Chart reference activity, its study
  page, the Reference tab's entries and variant tables, and
  `s100 reference export`. The Legend tab's fill rows are unchanged
  ([#1682](https://github.com/philliphoff/EncDotNet.S100/issues/1682)).

- **Drawn with folds the style you aren't using.** In a feature type's
  entry, **Drawn with** now lists the symbols the chart draws with your
  **Simplified symbols** setting and folds the others: **Paper chart
  symbols (n)** while it is on, as before, and **Simplified symbols (n)**
  while it is off. The fold follows the setting when you change it with the
  entry open, as the variant table's **Simplified / Paper chart** switch
  starts on the style in use
  ([#1683](https://github.com/philliphoff/EncDotNet.S100/issues/1683)).

- **Chart reference lead glyphs.** Depth Contour now shows its line instead
  of a "0" safety contour label, Dredged Area its depth shade, and Cable
  Overhead and Pipeline Overhead their line. Feature types whose rules draw
  no symbol, line or fill no longer show an empty tile: the Chart reference
  activity, its study page, the Reference tab and `s100 reference export`
  say **Text only** when the rules draw the feature's name, as for Deep
  Water Route, and **Not drawn** otherwise, as for Data Coverage. In the
  variant tables, a plain line is a line sample named by its colour, such
  as **Line: Depth contour**, instead of `_simple_` over an empty tile
  ([#1750](https://github.com/philliphoff/EncDotNet.S100/issues/1750)).

- **Before/after captions say what changes.** In a depth setting's entry,
  such as **Safety contour**, each pair is captioned by the attribute that
  differs between its two glyphs, below the setting then above it, with the
  setting's value and units: "Surrounding Depth 29.9 m → 30.1 m, with Safety
  contour 30 m". So a rock that becomes an isolated danger reads as its
  surroundings getting deeper, not the safety contour moving
  ([#1748](https://github.com/philliphoff/EncDotNet.S100/issues/1748)).

- **Shorter feature type pages in the exported chart reference.**
  `s100 reference export` now splits a feature type's variant tables into
  Simplified and Paper chart blocks, merges the tables that draw the same,
  and names an input that changes nothing once instead of repeating it on
  every table. Selectors above each block show one table at a time; without
  scripts, the merged tables show with the combinations each covers
  ([#1749](https://github.com/philliphoff/EncDotNet.S100/issues/1749)).

- **Open an ArcGIS Maritime NIS directly.** `tiles serve`, `tiles export`,
  `render`, `identify`, `info` and `mcp serve` take an S-57 NIS file
  geodatabase: a `.gdb` is one S-57 dataset per cell, and
  `<path>.gdb/<DSNM>` names one cell. The cells are translated once and
  cached until the geodatabase changes. `nis convert --to s101` writes a cell
  as S-101. See [Open an NIS directly](nis-to-s57.md#open-an-nis-directly)
  ([#1777](https://github.com/philliphoff/EncDotNet.S100/issues/1777)).

- **A dataset subset per split map.** Each map of a split shows its own
  subset of the loaded datasets, such as S-57 in one map and S-101 in the
  other. While split, each Datasets row, exchange-set header and Layer stack
  row has a number chip per map in place of its eye: click to show or hide
  it in that map, Alt-click (Option-click) to show it only there, or use the
  row menu's **Show in**. Each map's header shows its count, such as **2 of
  4 datasets**, which opens that map's checklist. Over MCP, `set_dataset_state` takes `map` to show or hide a
  dataset in one map (without it, `visible` applies to every map; `opacity`
  and `order` stay global and refuse `map`). `list_maps` reports each map's
  `datasets` (`shown`, `total` and the `hidden` ids), and `list_datasets` and
  `set_dataset_state` report `shownIn`. `get_legend` and `get_depth_basis`
  take `map`, and a pick's `shownIn` reports `dataset_hidden` for a map that
  hides the dataset. `s100 mcp serve` still refuses `map`
  ([#1773](https://github.com/philliphoff/EncDotNet.S100/issues/1773)).

- **Rename a split map.** Double-click a map's name in its header, or choose
  **Rename map…** in the **Split map** menu, to name it, such as **S-57** or
  **Low water**. Enter saves it, Esc cancels, and an empty name goes
  back to **Map 1** or **Map 2**. Names are saved with the split
  ([#1761](https://github.com/philliphoff/EncDotNet.S100/issues/1761)).

- **Drive split maps over MCP.** New tools split the map
  (`set_split_map`), list the maps with their views (`list_maps`), make one
  active (`set_active_map`), link their views (`set_map_link`) and name a
  pane (`set_map_name`). `set_viewport`, `fling`, `pick_features`,
  `render_to_image`, `identify_features`, `await_settled`,
  `await_render_idle` and `get_render_stats` take a `map` id to act on a map
  other than the active one, so an agent can wait for one pane to settle.
  Picks report `shownIn`: which maps show the picked feature, and why not
  ([#1735](https://github.com/philliphoff/EncDotNet.S100/issues/1735)).

- **Convert an ArcGIS Maritime NIS to S-57.** `s100 nis convert` reads an
  Esri ArcGIS Maritime S-57 Nautical Information System from a file
  geodatabase, with a managed reader that needs no Esri software, and writes
  one of its cells as an S-57 base cell or exchange set. The new
  EncDotNet.S100.Datasets.Nis library does the work from a source-neutral NIS
  model, so an ArcGIS Pro add-in can feed it from Pro's own geodatabase API.
  See [Converting an NIS to S-57](nis-to-s57.md)
  ([#1758](https://github.com/philliphoff/EncDotNet.S100/issues/1758)).

- **Split the map.** SoundCharts can show two maps side by side, each
  panned and zoomed on its own, from the title bar's **Split map** button or
  **View** > **Split Map** (⌘\). Each map has a header with its number and
  a close button, the map last used is the active one, and a map that
  doesn't fit a narrow window, or whose splitter you drag past its minimum,
  folds to a strip. Both maps show the same
  datasets and time, and share their tiles and textures, so a second map on
  the same view costs little memory
  ([#1732](https://github.com/philliphoff/EncDotNet.S100/issues/1732)).

- **Picks, tools and the pointer across split maps.** A pick is outlined in
  every map that shows it, and Object information says which maps show it.
  Measure, Range & bearing and route editing work in either map, so a
  measurement can start in one map and end in the other, and the result is
  drawn in both. A map outlines the area of a much smaller map with its
  number, and the pointer's position is echoed as a faint crosshair in the
  other map
  ([#1733](https://github.com/philliphoff/EncDotNet.S100/issues/1733)).

- **Reference entries show the symbol each value and setting gives.** Open an
  attribute from a pick in Object information, or from a feature type's entry,
  and each of its values shows the symbol that feature type gets with it, in
  both Simplified and Paper chart styles. For a pick, the feature's own value
  is highlighted. A display setting's entry shows before/after pairs, grouped
  by feature type: Simplified symbols shows each paper-chart symbol beside
  its simplified form, such as BCNSTK02 and BCNLAT21 for a red stake beacon.
  Safety contour and safety depth show a pair from either side of the value
  set now, such as a wreck just shallower and just deeper than the safety
  contour. Each feature type shows its first six pairs, with **Show all**
  for the rest. Each glyph opens its symbol's entry and is drawn in the
  current palette. The pairs come from the probe results committed with the
  S-101 catalogue; without them, the entries list values and feature types
  as before ([#1722](https://github.com/philliphoff/EncDotNet.S100/issues/1722)).

- **How a feature type is drawn, as a table.** In the Reference tab, a
  feature type's **How it is drawn** is now a table of what its rule draws
  for each combination of values. Its rows and columns are the two
  attributes that change the symbol most, such as Lateral Beacon's beacon
  shape × colour, and any other attribute that changes it is a filter above
  the table. Each cell is the drawn glyph: hover it for a peek, or click it
  to open the symbol. A **Simplified / Paper chart** switch shows the other
  style without changing the chart's setting. Opened from a pick with
  **Open in reference** or F1, the filters start on the feature's values
  and its cell is ringed. Parts drawn by shared rules (topmarks, lights)
  are still links under the table, and the fallback symbol keeps its own
  line. A table whose probe stopped at the cap says "Partial: the first 512
  combinations". Products whose rules are XSLT keep the list of symbols
  with their cases. So does a user-added catalogue while its rules are
  probed in the background, which says "Working out variants…"
  ([#1721](https://github.com/philliphoff/EncDotNet.S100/issues/1721)).

- **The chart reference as a web page.** `s100 reference export --spec S-101
  --palette day --out <folder>` writes the chart reference as a static HTML
  site that works offline: an index with a search box, and a page for each
  feature type, symbol, line style, area fill, attribute and display
  setting, with the Reference tab's sections, links between them, and
  glyphs in the chosen palette. With the committed probe results, feature
  types show their variant tables, attributes what each value draws, and
  display settings before and after pairs. Exporting the same catalogues
  again writes the same files
  ([#1723](https://github.com/philliphoff/EncDotNet.S100/issues/1723)).

- **`s100 --version` prints one line.** A nightly build's version, with its
  "(nightly build, unsupported)" note, is longer than 80 columns, and when
  the output was redirected it wrapped onto a second line, which broke
  scripts that read it, such as the container image's smoke test. `--version`
  and `-v` now print the version as one line whatever the width.

- **Why this symbol says the case the rule took.** For S-101 datasets and
  S-57 cells, Object information now runs the picked feature's portrayal rule
  again in the background, with the display settings the map is drawn with,
  and records which lines of the rule ran. Each drawn part's reason is then
  the case the rule actually took, in the same words and with the same values
  as before, such as "Shallow water dangers is on · Surrounding depth (10 m)
  is less than the safety contour (30 m) · Water level effect is always under
  water/submerged". It never says "Likely", and the note that the reason also
  depends on values the rule works out is gone: tests of those values are
  left out. The match shows at once and is replaced when the trace is done; a
  new pick cancels a trace still running. Products whose rules are XSLT, and
  any part the trace can't account for, keep the match
  ([#1719](https://github.com/philliphoff/EncDotNet.S100/issues/1719)).

- **SoundCharts keeps its files in your profile on a new Linux account.**
  When `~/.config` or `~/.local/share` didn't exist yet, or `XDG_CONFIG_HOME`
  or `XDG_DATA_HOME` named a new folder, SoundCharts' settings, Library,
  caches, crash markers and basemap tiles were kept under the folder it was
  started from. They now go in your profile's folders, which are created
  when needed, as the `s100` CLI's files already do.

- **Datasets from a list file.** `render`, `tiles export`, `tiles serve`,
  `identify` and `mcp serve` take `--layers-from <file>`: a text file with one
  dataset path per line, read as if each were given with `--layer`. Use it
  when there are more datasets than fit on a Windows command line, which
  stops at 32,767 characters
  ([#1713](https://github.com/philliphoff/EncDotNet.S100/issues/1713)).

- **The `s100` CLI keeps its files in your data folder on a new Linux
  account.** When the local application data folder didn't exist yet, such
  as `~/.local/share` for a new Linux user or in a container, the tide
  station catalogue and the update check's cache were written under the
  folder `s100` was run from, and a run from another folder didn't find
  them. They now go in that data folder, which is created when needed.

- **Tide predictions work on first launch.** SoundCharts and the `s100` CLI
  now ship a copy of NOAA's tide and current station list, taken from the
  mirror when they're built. When there's no list yet, or the one there is
  older, they use the copy, so predictions and the `tides` commands work with
  no network and no download. A newer list, an undated one or your own
  stations are never replaced. In `EncDotNet.S100.Tides.Stations`,
  `TideCatalogueSnapshot.SeedAsync` does the same for any app
  ([#1674](https://github.com/philliphoff/EncDotNet.S100/issues/1674)).

- **Chart reference names its catalogues.** Under the product, Chart
  reference (and its Open-as-page view) shows which catalogues it reads,
  for example "S-101 · Feature 2.0.0 · Portrayal 2.1.0-draft (custom)", or
  "· Built-in" when both are built in. The line updates as soon as a
  catalogue is added, replaced or reverted. **Catalogues…** opens the
  Catalogues activity at that product. Where the eXaminer is on and hosts
  the product, an **eXaminer** link opens its feature catalogue there. When
  the feature catalogue in use is custom, the link reads **Published edition
  in eXaminer**, because the website has only the published edition.

- **SoundCharts downloads the tide station list from the mirror.** The NOAA
  station list that tide predictions and the predicted tide and current
  station feeds use now comes from the EncDotNet.S100 mirror as one file of
  about 1.2 MB, in a few seconds instead of about 10 minutes. When the mirror
  can't be used, SoundCharts downloads the list from NOAA itself, as before.
  **Refresh** keeps the list when the mirror has nothing newer and says it's
  up to date, and the stale notice checks the mirror first.
  `get_tide_display` adds `downloadingFrom` and `upToDate`, and
  `TideStationMirrorUrl` in `settings.json` sets another mirror
  ([#1674](https://github.com/philliphoff/EncDotNet.S100/issues/1674)).

- **Why this symbol in Object information.** Under **Drawn as**, a folded
  **Why this symbol** says why the map drew each part, from the rule's cases
  for it that hold for the picked feature's values and the current display
  settings: "Simplified symbols is on · Colour is red · Beacon shape is a
  stake, pole, perch or post". The names of settings, attributes and values
  are terms, and each display setting the reason depends on has a link that
  opens Settings › Chart at its switch. The main symbol's reason is given in full;
  each other part, such as a topmark or text, is a line of its own with its
  reason folded underneath. Each condition is checked against the feature's
  values and the display settings, and what held is said with the values:
  "Surrounding depth (10 m) is less than the safety contour (30 m) · Water
  level effect is always under water/submerged". This is a match, not a trace
  of the rule: tests of values the rule works out itself are left out, with a
  note that the reason also depends on them; when more than one case is still
  possible, the reason says "Likely" and lists them; when no case holds, it
  says so. A fallback symbol says that nothing else matched and
  names the attributes the rule tests that the feature doesn't have. The
  Reference tab's **Change in Display settings** now opens Settings at the
  switch too ([#1680](https://github.com/philliphoff/EncDotNet.S100/issues/1680)).

- **`s100 tides update` downloads from the mirror.** With no `--from`, the
  command now downloads NOAA's tide and current station catalogue from the
  EncDotNet.S100 mirror as one file of about 1.2 MB, in a few seconds instead
  of about 10 minutes, and `--check` reads the mirror's manifest. When the
  mirror can't be used, it says so and downloads from, or checks, NOAA
  instead. `--from noaa` still reads NOAA's metadata API directly, and a
  `--from` value never falls back
  ([#1674](https://github.com/philliphoff/EncDotNet.S100/issues/1674)).

- **Look up in reference from the map, Feature search and the Legend.**
  Right-click a feature on the map, or press Shift+F10 with the map
  focused, and choose **Look up in reference** to open its feature type in
  the Reference tab; where several features are under the pointer, it lists
  each feature type, as the pick does. In Feature search, the feature type of
  each hit is a term, and a hit's context menu has **Open in reference**.
  The Legend rows of a product's own legend, such as an S-124 warning's,
  are terms where they name a feature type, symbol, line style or area
  fill. A type the Chart reference doesn't hold stays plain text, with no
  menu item.

- **Drawn as in Object information.** A picked feature of a chart drawn from
  a portrayal catalogue (S-101, or an S-57 cell drawn with S-101's) shows what
  the map drew for it. The header shows its main symbol on the chart's
  background, in the current palette, in place of the generic icon: a line
  sample for a line, a colour patch for an area. A new **Drawn as** section
  lists each part drawn, the symbols, line styles, fills and text, such as
  "BCNLAT21 · Minor lateral beacon, red, simplified", each a term that opens
  its Reference entry. A colour fill or line is named by its colour in the
  catalogue's colour profile, "Colour fill: Very shallow water", with the
  token (`DEPVS`) in its tooltip. When a part is the catalogue's fallback symbol, the
  magenta ?, it says so. Products drawn without a portrayal catalogue, such
  as S-102 and weather fields, keep their key line
  ([#1679](https://github.com/philliphoff/EncDotNet.S100/issues/1679)).

- **The packages restore from nuget.org again.** Since 0.28.0,
  `EncDotNet.S100.Datasets.Pipelines`, and so `EncDotNet.S100`, have listed
  dependencies on packages that were never published, so restoring them
  from nuget.org failed with NU1101. Those five libraries are now published
  too: `EncDotNet.S100.DynamicSources.Ais`,
  `EncDotNet.S100.DynamicSources.Ais.Drivers.AisStreamIo`,
  `EncDotNet.S100.DynamicSources.Ndbc`, `EncDotNet.S100.DynamicSources.Nmea`
  and `EncDotNet.S100.Nmea`, with their READMEs and XML documentation. The
  aisstream.io driver needs your own aisstream.io API key. CI now restores a
  consumer of the freshly packed packages before a release can publish them
  ([#1702](https://github.com/philliphoff/EncDotNet.S100/issues/1702)).

- **Tropical cyclone advisories in Library folders.** A Library folder or
  exchange-set source now lists the NHC advisories it holds. A storm's folder
  of zips is one `TC` dataset, and a forecast zip
  (`al092022_5day_020.zip`) beside a GRIB2 run or other data is one dataset,
  read with its wind radii and best track zips. Those two zips aren't listed
  on their own, but replacing either refreshes the advisory. Zipped S-100 and
  S-57 exchange sets are listed as before, and sources that hold no advisory
  aren't re-indexed. Previously every `.zip` was read as an exchange set, so
  an advisory listed nothing. This works in SoundCharts and in `s100 mcp
  serve`'s Library tools.

- **`tiles serve` draws each dataset at a time as the viewer does.** A
  time asked for with `t`, WMS `TIME` or the WMTS `Time` dimension no longer
  snaps to the nearest listed step. Each time-varying dataset picks what it
  draws by its own time selection: a tropical cyclone draws the storm at the
  time itself, to the minute, so it moves smoothly between forecast points and
  can be seen on its past track; S-104, S-411, S-412, CAP warnings and surface
  analyses draw their step at or before the time, never a later one, and
  nothing before their first step; others draw their nearest step.
  `--strict-time` now uses each dataset's validity, as the viewer does, rather
  than half a step. `/datasets` gives each time-varying dataset's
  `timeSelection` and `timeRange`, and TileJSON's `s100.datasets` lists each
  one's `timeSelection` with or without `--strict-time`. The WMTS capabilities
  still list the steps as `Value`s. For library users, the time rule moved
  from `MapsuiTimeSelection` to `TimeStepSelector` in Core, which
  `MapsuiTimeSelection` now wraps
  ([#1676](https://github.com/philliphoff/EncDotNet.S100/issues/1676)).

- **Advisories beside a model run in a folder.** A folder holding GRIB2
  files and a storm's NHC advisory zips now opens as two datasets, a model
  run and the advisory, in `tiles serve`, `tiles export`, `mcp serve` and the
  other commands that take a folder. The advisory used to be dropped without
  a word. A `.zip` in a folder that isn't the advisory's is skipped with a
  warning, as before
  ([#1677](https://github.com/philliphoff/EncDotNet.S100/issues/1677)).

- **Catalogue warnings lead to Catalogues.** A dataset whose product edition
  doesn't match its feature catalogue now says why on its Datasets row, with
  **Catalogues…**, which opens the Catalogues activity at that product. The
  row menu has **Catalogues…** too. The dataset inspector's Dataset tab has a
  **Drawn with** line naming both catalogues and any that aren't built in,
  such as "Feature 2.0.0 · Portrayal 2.1.0-draft (custom)", or "Drawn by
  SoundCharts" for S-104; an S-57 cell names the S-101 portrayal it's drawn
  with. The toast for a missing portrayal catalogue has **Choose
  catalogue…**, which opens Add catalogue… for the product. Help › About
  lists every product's feature and portrayal catalogue versions and where
  each comes from (built-in, custom, command line or missing), and each
  product opens Catalogues. Feedback reports include the same table.

- **One Catalogues activity.** The Feature Catalogues and Portrayal
  Catalogues activities are replaced by **Catalogues**, which lists every
  product with both its catalogues: "Feature 2.0.0 · Portrayal 2.1.0", how
  many of its datasets are loaded, and tags only when something isn't the
  default (*Custom*, *Command line*, *Not built in*, a problem count,
  *Missing*). Filter by product or name, or use the **All**, **Loaded**,
  **Changed** and **Problems** pills. The details pane shows each
  catalogue's version, source, path and what it overrides, and a catalogue
  that failed to load shows why, with **Show in Logs**. **Add catalogue…**
  takes a feature catalogue, a portrayal catalogue's
  `portrayal_catalogue.xml` or a ZIP package, reads its product from the
  content and confirms what it replaces and how many datasets it redraws,
  with **Keep using it after restart** (cleared, it lasts for the session).
  Changes apply at once with a toast that can **Undo** them. A custom
  catalogue has **Reload**, **Revert to built-in** and **Show in Finder**,
  and a product SoundCharts doesn't include can be added and removed. The
  activity's badge counts catalogue problems. Lazily loaded cells no longer
  reuse a stored scene drawn with a catalogue that has since changed.

- **A mirror of NOAA's tide station catalogue.** A scheduled workflow now
  checks NOAA CO-OPS every week and publishes its tide and current station
  catalogue as one file, `tide-stations.json.gz`, with a manifest giving its
  size, SHA-256 and NOAA's retrieval date, on a rolling `tide-stations`
  release. It publishes a new file only when NOAA's data changed, and refuses
  one that lost stations. In `EncDotNet.S100.Tides.Stations`,
  `TideCatalogueMirrorClient` downloads it in one request of about 1.2 MB,
  checked against the manifest, and checks for newer data with one small
  request, where a download from NOAA is some 3,400 paced requests.
  `TideCatalogueComparison` compares two catalogues station by station.
  `s100 tides update --from mirror` downloads from the mirror; `--from noaa`
  is still the default. The new `s100 tides publish` prepares a mirror's
  files and exits with code `9` when a catalogue fails its check
  ([#1674](https://github.com/philliphoff/EncDotNet.S100/issues/1674)).

- **Terms in Object information.** The picked feature type's name, each
  attribute's name and each listed value in Object information are now chart
  reference terms, named as the feature catalogue names them, with a peek on
  hover or focus and a click that opens the entry. A cell from an S-57
  product, drawn with the S-101 catalogue, reads the S-101 chart reference,
  and a code left as an S-57 acronym maps to its S-101 entry through the
  catalogue's aliases: `BCNLAT` to Lateral Beacon, `COLOUR` to Colour, and
  `3,1` to Red, White. A code with no entry stays plain text. Codes and S-57
  acronyms no longer show in the rows; **Copy identity** copies them. A new
  **Open in reference** action, and F1 in Object information, open the
  feature type's entry in the Reference tab, keeping the pick. The
  per-attribute eXaminer buttons are gone: the eXaminer link is in each
  term's peek and entry, and **Open in eXaminer** still opens the feature
  type. In `EncDotNet.S100.Datasets.Pipelines`,
  `ChartReferenceIndex.S57Aliases` maps S-57 acronyms to entries
  ([#1678](https://github.com/philliphoff/EncDotNet.S100/issues/1678)).

- **Chart reference terms and peeks.** Names in Reference entries are now
  terms: text with a dotted underline in the text colour. Rest the pointer on
  a term, or move keyboard focus to it, and after half a second a peek shows
  its kind, name, glyph and definition, with **Open in reference** and, when
  eXaminer links are on, the S-100 eXaminer. Space pins the peek so Tab can
  reach its links, Escape closes it, and a click opens the entry. The words in
  Drawn with are terms too: in "Colour is red", both Colour and red. The
  Legend tab's catalogue key rows and the mariner settings' names in
  **Settings › Chart** are terms as well. A Legend row still rings its
  features on the map while its peek shows.

- **The Reference tab.** The right dock has a third tab, **Reference**,
  after Object information and the Legend. Selecting a row in Chart reference
  opens its entry there: a feature type with its codes, display categories,
  Chart 1 section, how many are drawn in view with **Find**, and what it is
  drawn with; a symbol in Day, Dusk and Night with the setting that chooses
  it, where it came from and the feature types that use it; an attribute with
  its values; or a display setting with its current state and **Change in
  Display settings**. Links inside an entry open their entries in the tab,
  with **Back**, **Forward** (Alt+Left, Alt+Right) and a breadcrumb. The
  study page's entry pane uses the same entry view, and the activity's rows
  no longer expand in place. A new MCP tool, `open_chart_reference`, opens an
  entry and reports the one shown.

- **Chart reference counts symbols inside line styles and fills.** A symbol
  that a line style places along its line, such as `EMACHAR1` on the
  anchorage boundary `ACHARE51`, or that an area fill tiles, such as
  `AIRARE02P` in `AIRARE02`, is no longer listed under **Not used by a
  rule**. Its entry in the Reference tab lists those line styles and fills
  under **Used inside**, a line style's or fill's entry lists its symbols
  under **Places**, and `get_chart_reference_entry` gives them as `usedIn` with
  `used_in` links, and a line style's or fill's symbols as `places` with
  `places` links. In S-101, 58 of the 130 items no rule names are drawn
  this way.

- **Chart reference In view lists line styles and area fills.** With
  **In view** on, Chart reference's Symbols list now includes the line styles
  and area fills drawn in the map view, such as `ACHARE51` around an
  anchorage area and `DRGARE01` in a dredged area, and hovering one rings the
  curves and areas drawn with it. Items are matched by kind as well as name,
  so a drawn `CTNARE51` point symbol no longer lists the `CTNARE51` line style
  too. The Legend tab's catalogue key still lists point symbols only.

- **Chart reference hover rings clear with the panel.** The rings a hovered
  Chart reference row draws on the map now clear when the left dock closes,
  another activity is selected, the Chart reference page opens, or the list
  changes with a new product, mode, search or In view. Before, they stayed
  until the next map move or hover.

- **The same UI font on every platform.** SoundCharts now uses its bundled
  Inter font on macOS, Windows and Linux. Before, it used each platform's
  default: San Francisco on macOS, Segoe UI on Windows, and on Linux often a
  serif such as DejaVu Serif. The **View** pill's arrow is now an icon, since
  Inter has no small down triangle, and the Timeline's gap labels use "…".

- **Catalogue changes apply live.** Adding or removing a feature or
  portrayal catalogue now takes effect at once, without a restart: the loaded
  datasets of that product are redrawn with it, and removing a custom
  catalogue goes back to the built-in one. A catalogue's product is read from
  its content, so a feature catalogue is no longer always filed as S-101, and
  one that can't be used says why. Each row says where its catalogue comes
  from (built-in, custom, or the command line) and what it overrides, and a
  catalogue that fails to load is drawn with the built-in one instead, with
  the reason on the row and in Logs under **Catalogues**.
  `--portrayal-catalogue` also takes a ZIP package. A new MCP tool,
  `list_catalogues`, lists the catalogues in effect for every product. The
  settings key for custom portrayal catalogues is now
  `PortrayalCataloguePaths`.

- **HYCOM current forecast in the Library.** A new weather source,
  **Surface currents, forecast — HYCOM**, fetches the global HYCOM
  ESPC-D-V02 surface current forecast for the map view from HYCOM's THREDDS
  NetCDF Subset Service. The current arrows step through the Timeline and
  give way to S-111 where an S-111 grid is loaded. An area across 0° comes as two
  downloads, as the server cuts it at 0°. In `EncDotNet.S100.Collections`,
  `WeatherServiceKind.ThreddsNcss` is the new service kind,
  `NcssDatasetInfo` reads a dataset's `dataset.xml`, and `WeatherRequests`
  has `NcssGridUri` and `SplitAtGreenwich`. See
  [Get the data](weather.md#netcdf).

- **Chart reference polish.** The Chart reference list now selects rows as
  the viewer's other lists do, with the accent bar and tint. Glyphs keep a
  margin inside their tiles, while fills still fill them. **In view** is an
  icon toggle, like the Library's **Show coverage**. **Open** is a pill
  beside the product id. An expanded row wraps to the panel's width.
  Symbols, line styles and fills are listed by their description, with the
  code beneath and a space after each comma. The study page's entry pane
  doesn't repeat a description that is already its heading. A new mode,
  product or search starts the list and the page's grid at the top, or at
  the selected entry. The footer says "1 match". The Legend tab no longer covers
  the Chart reference page or Settings in a narrow window. In
  `EncDotNet.S100.Renderers.Skia`, `LegendGlyphRenderer.RenderFitted` and
  `DrawFitted` take an optional `padding` (#1657).

- **Chart reference as a page.** **Open as page** in the Chart reference
  activity shows the reference over the map, as Settings is, for study and
  training: a chip per product, search, **Features** / **Symbols**, a grid of
  tiles by Chart 1 section, each with its glyph and display category, and the
  selected entry on the right with its glyph drawn large. **Day / Dusk /
  Night** and **Simplified / Paper chart** preview the glyphs only; they
  start at the chart's palette and symbol style and never change the chart.
  The page and the activity share the product, search and selection, and
  closing the page returns to the activity (#1639).

- **Chart reference in SoundCharts.** A new **Chart reference** activity,
  after Feature search in the activity bar (also **Help › Chart reference**,
  Ctrl+Shift+K), lists every feature type or symbol of a product's
  catalogues, grouped by Chart 1 section, each with its glyph on the
  palette's chart background, its S-57 acronym or code and its display
  category. Pick a product (open ones first, every bundled catalogue,
  S-401 included), search by name, acronym or code, and switch between
  **Features** and **Symbols**; symbols no rule draws are listed last under
  **Not used by a rule**. Select a row to see its definition, display
  categories, Chart 1 section and viewing group, and what it is **Drawn
  with**, each symbol with its conditions in words ("Simplified symbols is
  on · Colour is red · Beacon shape is a stake, pole, perch or post"); each
  symbol links to its own row, which links back to the feature types that
  use it (#1637).

- **Chart reference follows the map.** Chart reference's new **In view**
  toggle lists only what the chart draws in the map view at the current
  scale: the symbols the Legend tab's key counts and the feature types of the
  features drawn. It follows the map when it stops moving. Resting the
  pointer on a row, or focusing it, rings its features on the map, as a
  Legend row does. A Legend key that lists only some of the symbols drawn
  now has **Show all in Chart reference**, which opens the activity at that
  product's symbols with In view on (#1638).

- **Search the chart reference over MCP.** SoundCharts' new
  `search_chart_reference` tool finds feature types, symbols, line styles,
  area fills, attributes and display settings in any product's catalogues,
  S-401 included, ranked by code or S-57 acronym, then name, then other text.
  `get_chart_reference_entry` returns one entry: what a feature type's rule
  draws and when, the feature types that use a symbol, an attribute's values,
  with links to the related entries. The viewer builds each product's index
  on first use and rebuilds it when you add or replace a catalogue. For
  library users, `FeatureCatalogueManager` and `PortrayalCatalogueManager`
  now raise `CataloguesChanged` when `SetSource` (and, for portrayal
  catalogues, `SetPath`) replaces a product's catalogue (#1635).

- **Area fill legend rows and fitted glyphs.** `CatalogueLegendBuilder.Fill`
  builds a legend row from a portrayal catalogue's area fill, such as S-101's
  dredged area pattern (`DRGARE01`), as a new `FillLegendEntry`;
  `LegendGlyphRenderer` draws it as the pattern tiled in a swatch, and the
  viewer's Legend tab and MCP `get_legend` (kind `fill`) show it.
  `LegendGlyphRenderer.RenderFitted` draws any row fitted to a box of the
  caller's size, for Chart reference's tiles. Breaking change:
  `CatalogueLegendBuilder`'s constructor takes an optional `areaFills`
  resolver as a fourth parameter.

- **Chart reference index.** `ChartReferenceIndex`, in
  `EncDotNet.S100.Datasets.Pipelines`, describes every feature type, symbol,
  line style, area fill, attribute and display setting of a product's
  catalogues, and links each feature type to the symbols and fills its
  portrayal rule draws, with the conditions that choose them. It reads Lua
  and XSLT rules statically and follows shared rules, so S-101 links 174 of
  its 190 feature types. It ranks search results by code or S-57 acronym,
  then name, then other text. It is the base of the coming Chart reference
  activity (#1633).

- **Accumulated precipitation with its period.** GRIB2 weather grids read
  GFS's APCP as `precipitation.amount` (kg m⁻², shown in millimetres; CF
  `precipitation_amount`). A total isn't readable without the period it fell
  in, so each time step now carries one (`WeatherTimeStep.Interval`, a
  `WeatherInterval` of start, end and `WeatherStatistic`), and a pick says
  "4.2 mm in the 3 h to 12:00Z". GFS writes two periods at most forecast hours
  (the 6-hourly bucket and the run total); the reader keeps the period since
  the step before, from either message or the difference of two that share a
  start, so on a 3-hourly GFS file every step is the 3 hours to its valid
  time. A **Precipitation amount** switch in **Display controls** (off by
  default; `precipitationAmount` in `get_weather_display` and
  `set_weather_display`; `--show-layer weather.precipitation.amount`) draws it
  on the precipitation rate's colours from 0.2 mm. The `sample` tool's fields
  gain a `period` for any value over a time interval, such as an ECMWF
  maximum gust, and `s100 identify` prints it. The Library's GFS sources offer
  APCP. See [Weather](weather.md#grids). Not for navigation.

- **Fewer, broader MCP tools.** Four tools fold into tools that nearly had
  their capability, so an agent's tool list is smaller (`s100 mcp serve`: 42
  tools and 84.5 KB of `tools/list` down to 38 and 79.0 KB). `list_datasets`
  takes `find_at`'s point (`latitude` and `longitude`) and spatial `query`,
  in place of its `south`, `west`, `north` and `east`. `query_features` takes
  `countOnly`, which returns `counts` per dataset and feature type instead of
  `count_features`' tallies, with every `query_features` filter, and may then
  leave out `query`. `list_tide_stations` and `list_current_stations` are
  `list_stations` with a `kind` of `tide` or `current`; `predict_tide` and
  `predict_current` are `predict` with a `kind`. Breaking changes: the old
  names are gone, `FindAtTool` and `CountFeaturesTool` are removed,
  `ListDatasetsRequest.IntersectsBounds` is replaced by `Query`, and the tide
  tools' `Name` constants move to `TideMcpTools`. See the
  [MCP server](mcp-server.md).

- **Navigability grids for remote MCP clients.** `get_navigability_grid`
  serves each grid file as an `s100://grids/{id}` resource and returns a
  `resource_link` beside its summary, so a client on another machine
  (`s100 mcp serve --transport http`) fetches it with `resources/read`. Grids
  are kept for 24 hours, up to the 50 newest; before, nothing cleaned the
  folder up. `ResultFileStore` in `EncDotNet.S100.Mcp.Tools` is the store,
  and `NavigabilityGridTool` now takes one in place of a folder path.

- **One MCP `sample` tool, with charted depth.** `sample` replaces
  `sample_coverage` and `sample_coverage_along`: it takes a `quantity`
  (`depth`, `water_level`, `current` or `weather`, or a `spec` to pin one
  product) at a point or along a polyline, with `spacingMeters` to add points
  between the vertices. `depth` is the charted depth the route check reads:
  S-102 first, otherwise the finest S-101, S-401 or translated S-57 cell, with
  its kind, source feature, an area's depth range and the water mask; with a
  time, also the water level and the available depth, as `check_route`
  computes clearance. A polyline's depth profile names its shoalest sample.
  Breaking changes: the two old tools are gone, and `SampleCoverageTool` and
  `SampleCoverageAlongTool` are replaced by `SampleTool`, which needs the
  host's `RouteCheckSourceCache`. `ChartedDepth` gains
  `DepthRangeMaximumMeters`. See the [MCP server](mcp-server.md).

- **Navigability over an area.** The MCP tool `get_navigability_grid` says
  where a boat can go over a whole box: each cell is navigable, shoal,
  hazard, land, uncharted or without depth, from the finest chart cell and
  S-102, as `check_route` resolves them. The reply is a summary (counts, the
  shoalest navigable cell, the largest connected area, and whether two
  positions join); the grid goes to a NumPy or raw file, with an optional
  PNG. The engine is `NavigabilityGrid` in `EncDotNet.S100.Navigation`, and
  `IChartedDepthSource` can now fill a whole grid at once.

- **Departure windows from tidal gates and currents.** `check_route`'s
  `window.constraints` adds a timing check: tidal gates (slack within N
  minutes at a current station, a current limit, or fair only), limits on
  the current against each leg, the latest and earliest arrival, and the
  water level at the arrival. With `applyCurrents`, speeds are through the
  water and the check's ETAs and running times include the predicted
  current along the track. It returns each departure's running time and
  constraints, and the windows that meet them all with the best departure
  in each. Currents come from current-station predictions
  (`--tide-predictions`). In Navigation: `TimingCheck`,
  `PassageTimingSettings` and `IRouteCurrentSource`
  (`RouteCheckSources.Currents`).

- **MCP toolsets.** Every MCP tool now belongs to a toolset, such as `query`,
  `routes`, `tides` or `library`, and a server can offer only some of them, so
  an agent's context holds only the tools its task needs.
  `s100 mcp serve --toolsets` and SoundCharts' `--mcp-toolsets` take toolset
  names or a profile (`route-planning`, `visual-check`), and SoundCharts has a
  switch per toolset under **Settings > Integrations**. Hosts that compose
  their own tools declare each one's toolset with `McpToolsets.Assign`;
  `S100McpServerOptions.Toolsets` selects them. See
  [Choose toolsets](mcp-server.md#choose-toolsets).

- **`check_route` takes grouped arguments.** Its 25 flat arguments are now
  nine: `routeId`, `polyline`, `greatCircle`, `departure`, and the groups
  `vessel` (draft, squat, required UKC, safety contour and depth, speed),
  `window` (the departure sweep: `from`, `to`, `stepMinutes`; `{}` sweeps the
  S-104 range, replacing `includeWindow`), `weather` (wind and wave limits,
  and `cyclones`), `limits` (corridor, track clearance, nearby distance,
  berth radius, area kinds off) and `samples` (`spacingMeters`, `include`,
  `max`). Errors name the argument by its path, such as
  `vessel.draftMeters`. This is a breaking change for MCP clients. The
  `VesselArguments` type is meant for the route tools to share.

- **`--source` and `s100 sources`.** `s100 identify --source ndbc.realtime`
  picks from a live data source, alone or with datasets: it's started for the
  area around the point, and left out with a warning if it has no data within
  `--source-timeout`. `s100 mcp serve --source` adds sources at startup, and
  `s100 sources` lists them with their options and what each still needs.
  Options follow the id (`nmea.weather:Input=udp:10110`); keys come from
  environment variables only. `s100 render --layer … --bbox … --source` draws
  live sources over a composite, through a new
  `PngS100DatasetRenderer.RenderAsync(layers, overlays, …)` overload.

- **Live sources in `s100 mcp serve`.** `list_data_sources` and
  `add_data_source` add NDBC observations, own-ship weather from NMEA or AIS
  targets to the session's catalog, where they answer the query tools and
  render like datasets. A source runs for the area set with `set_viewport`,
  within its range. Keys come from environment variables, never arguments.
  `--live-feeds` with `--collections` adds the live feeds subscribed to in
  SoundCharts' Library.
- **Live sources are queryable in a catalog.** A `DynamicSourceProcessor`
  now projects to a `LoadedDataset` (`LiveSourceDatasetData`) whose features
  the query tools read as they are when asked, so a live source added to a
  headless catalog answers `identify_features` and the other queries like a
  file. The MCP tools and `--source` that add one come next.
- **AIS targets are a library source.** `S100Sources.AisStream`
  (`ais.aisstream`, with `AisFeedOptions`) joins NDBC observations and NMEA
  weather in `SourceRegistry.CreateDefault()`, so any host can add it.
  `SourceRegistry.AddDataSource(registration, replace: true)` lets a host
  put its own wrapper in place of a built-in source, and
  `SourceOptionsForm.MissingRequired` says which required option, such as a
  key, is unset.
- **`tiles serve` serves a PMTiles archive whole.** When it serves a
  `.pmtiles` archive, `tiles serve` also serves the file at `archive.pmtiles`
  with range requests, so you can check an archive with MapLibre's
  `pmtiles://` protocol before publishing it. The TileJSON
  (`s100.pmtilesUrl`), the `--ready-json` line (`pmtiles`) and the start-up
  text name the URL.
- **AIS targets are a live feed.** Add **AIS targets** with **Add a live
  feed** in the Datasets panel instead of turning on a Settings switch, and
  without restarting; if the switch was on, they're added for you. Selecting a target shows a
  vessel section and a **Take helm** action in the Pick report, the Vessels
  tab appears while AIS targets are added, and removing them stops pirate
  mode. `AisDynamicFeatureSource` can defer its subscription until it's
  started (`deferSubscription`), and follows the area through
  `IAreaFilteredDynamicSource`.
- **Pick actions and a vessel section.** A host can offer actions on a
  picked feature, such as "Take helm", through `PickActionRegistry`; each
  `PickAction` decides from the pick's `PickContext`, which now carries the
  feature's sections. A live source's vessel features get a `VesselSection`
  (name, MMSI, course, speed, heading, length and beam), which MCP's
  `identify_features` and `describe_feature` include. SoundCharts shows a
  pick's actions as buttons, and offers "Take helm" on any picked vessel
  with an MMSI.
- **Feeds say when they need a key.** A live feed that can't start without
  a setting, such as AIS targets without an aisstream.io key or own-ship
  weather without an NMEA input, is listed with **Key needed** or **Needs
  settings** on its row (the tooltip says where to set it) instead of
  failing to load, and starts once the setting is saved in the Library.
- **Own ship is picked like any feature.** Picking own ship shows it in
  Object information like a chart feature or an AIS target, first in the
  list (it's drawn on top), with its size and motion in a vessel section,
  rather than in a separate "live" block above the list. The separate block
  is gone, since every live feed is now a dataset.
- **Tide and current stations are live feeds.** **Tide stations ·
  predicted** and **Current stations · predicted** move from their Layer
  stack rows to the Library's **Live feeds**, and show as Datasets rows
  under **Predictions**; a row that was on is subscribed for you. Picking a
  station still shows its card with the predicted curve. MCP's
  `set_tide_display` subscribes and unsubscribes them. For developers, a
  `DynamicFeatureDescription` can now carry pick `Sections`.
- **Live feed settings in the Library.** Select a live feed in the Library's
  **Live feeds** collection to set it up: the aisstream.io key and zoom
  threshold for AIS targets (moved from Settings › Vessels, with a key you'd
  entered carried over), or the input for own-ship weather (NMEA), which no
  longer needs an environment variable. Keys go to the computer's secret
  store. Saving restarts the feed. For developers, `[SourceOption]` marks
  the options a host shows, `SourceOptionsForm` reads and builds them, and
  `SourceRegistration.ActivationFromOptions` lets the options set when a
  source runs.
- **Live feeds live in the Library.** The Library's **Add** menu lists live
  feeds such as NDBC observations and AIS targets under **Live feeds**;
  choosing one subscribes to it, in a **Live feeds** collection, and puts it
  on the map. Removing a feed's row in the Datasets panel takes it off the
  map until SoundCharts next starts; removing it from the Library
  unsubscribes. Feeds you'd added before move into the Library, and the
  Datasets panel's plug button is gone. `LiveFeedSource` is the new
  collection source kind.
- **Live feed rows say what they're doing.** In the Datasets panel, a live
  feed such as NDBC observations shows its status instead of a product
  name: waiting for zoom, paused while hidden, live with the time of its
  last update, stale or not connecting (with the error in the tooltip). Its
  row is labelled with what it shows, such as **Observations**, and has no
  move buttons or Validation tab. **Add a live feed** is also offered when
  the panel is empty. `IHostedDatasetProcessor` gains `LastUpdated` and `LastError`,
  and `SourceRegistration` gains `Group` and `StaleAfter`; NDBC now waits
  for a view narrower than 25° through its activation range.
- **Faster `tiles serve` with S-102.** Tiles that include S-102 bathymetry
  now render in tens of milliseconds a block instead of around 14 seconds,
  and the first tile at each zoom level no longer lowers every chart again.
  A WMTS layer that holds every dataset, such as `chart` from
  `--layers-by product` over S-57 and S-102, now shares the tiles of the
  `s100` layer instead of rendering its own. With `--verbose`, the server
  prints where each block's time went.
- **The drawn chart as JSON.** `s100 render --format json` now writes what
  the renderer draws rather than a summary of the display list: every line
  edge, area ring, pattern fill, symbol and label with its full geometry in
  longitude and latitude, resolved colours, sizes in display pixels, font
  fields, offsets, rotation, drawing priority, viewing groups, scale limits,
  and the anchor each symbol and label is placed at. Line suppression, pattern
  clipping and multi-part splitting are already applied, so a GIS or vector
  renderer in another process can draw the chart the way the viewer does. The
  document has a `schemaVersion` (now 2) and its entries are in `ops`, which
  replaces `instructions`. See [Display-list output](cli.md#display-list-output).
- **An overview below the minimum zoom.** With `--overview`,
  `s100 tiles serve` draws each dataset's coverage outline and name where the
  chart's zoom levels end, on XYZ and WMTS tiles and WMS GetMap, and the WMS
  and WMTS capabilities reach zoom 0, so a GIS layer no longer disappears when
  zoomed out. Without it, tiles below the minimum zoom stay empty, as before.
  See [Overview below the minimum zoom](cli.md#overview-below-the-minimum-zoom).
- **Several WMTS layers from one `tiles serve`.** With `--layers-by product`,
  `s100 tiles serve` also serves its datasets as a WMTS layer per product
  (`chart` for S-57, S-101 and S-102; `S104`, `S111`, `S124`, … for the
  rest), each with its own time steps and extent, so a GIS client can show
  the chart, water levels and currents as separate layers from one server.
  With `--manage-datasets`, a client can put the datasets it adds in a layer
  it names. Each layer also has its own TileJSON, listed in `tiles.json`, and
  the dataset metadata says which layer each dataset is in. The `s100` layer
  is unchanged, and without the option the server is as before. Each layer's
  styles link the same legends as `s100`'s. See
  [WMTS layers](cli.md#wmts-layers).
- **Legends for GIS clients.** When it renders datasets, `s100 tiles serve`
  draws the key of each style as a PNG, from the rows the viewer's Legend tab
  shows: WMS `GetLegendGraphic`, linked from a `LegendURL` on each WMS and
  WMTS style, so ArcGIS Pro and QGIS show the S-102 shades, S-111 speed bands
  and the rest next to the layer. Each style's key is in its palette and with
  its mariner settings. The grouping of sub-layer legends into product
  sections moved from the viewer into `EncDotNet.S100.Core`
  (`ProductLegends`), and `EncDotNet.S100.Renderers.Skia` draws the image
  (`LegendSheetRenderer`). See [Legends](cli.md#legends).
- **WMS and WMTS agree on the zoom level.** `s100 tiles serve` WMS GetMap
  draws the zoom level a WMTS client such as ArcGIS Pro shows at the same
  scale: the finest one no finer than the view, rather than the nearest. At
  1:23,374, for example, both draw zoom 14, so WMS no longer shows soundings
  and other features that WMTS hides there. The layer's
  `MaxScaleDenominator` is now the minimum zoom's scale. See [WMS](cli.md#wms).
- **Add and remove datasets while serving.** With `--manage-datasets`,
  `s100 tiles serve` adds and removes datasets on a `POST` or `DELETE` of
  `datasets`, without restarting. The new set serves once it's portrayed,
  and the TileJSON, WMTS, WMS and dataset metadata documents and the data
  revision follow it.
  Tiles are cached under the datasets that reach them, so adding a cell
  renders only its own tiles. Without the option nothing changes. See
  [Add and remove datasets](cli.md#add-and-remove-datasets).
- **Navigational warnings by validity in served tiles.** `s100 tiles serve`
  draws only the S-124 warnings in force at the time a client asks for, with
  `t`, WMS `TIME` or the WMTS `Time` dimension, as the viewer's map does at its
  view time: ended, cancelled and not-yet-in-force warnings are left out.
  Without a time every warning draws, as before. See
  [`tiles serve`](cli.md#tiles-serve).
- **Dataset metadata from `tiles serve`.** When it renders datasets,
  `s100 tiles serve` describes each one as JSON under `datasets`, and
  `tiles.json` points to it in `s100.datasetsUrl`: the file, product and
  edition, producer, the dataset's own bounds and coverage polygon, its time
  steps and issue time, and its data dynamicity with the viewer's label. A GIS
  client can zoom to one dataset instead of the union of all of them, without
  opening the datasets itself. See [Dataset metadata](cli.md#dataset-metadata).
- **The data revision of served tiles.** When `s100 tiles serve` renders
  datasets, it publishes the fingerprint of the data and settings as
  `s100.revision` in the TileJSON, as `updateSequence` in the WMS and WMTS
  capabilities and in an `S100-Revision` header on `/healthz`. It changes when
  `--refresh` reloads changed datasets, so a GIS client can put it in its tile
  URLs to bust its own tile cache. See [`tiles serve`](cli.md#tiles-serve).
- **Print from WMS at layout DPI.** `s100 tiles serve` WMS GetMap reads the
  `DPI`, `MAP_RESOLUTION` and `FORMAT_OPTIONS=dpi:N` parameters that ArcGIS
  Pro and QGIS send when they export a layout. A 300 DPI map shows the same
  features as the screen, with symbols and text at the same printed size,
  drawn directly at the print resolution, and may be larger than 4096 pixels.
  Requests without them are drawn as before. See
  [WMS](cli.md#wms).
- **Mariner settings in served and exported tiles.** `s100 tiles serve` and
  `s100 tiles export` take the viewer's mariner settings as options: the
  display category, safety contour and depth, shallow and deep contours, four
  shades, soundings, shallow-water dangers, plain boundaries, simplified
  symbols, full light lines, ignoring SCAMIN and the depth unit. A
  `tiles serve` client can also register more sets of settings under
  `settings/{hash}` and ask for each as the WMTS or WMS style
  `{palette}-{hash}`, so one server serves the chart as several mariners set
  it. Without them the tiles are as before. See
  [Mariner settings](cli.md#mariner-settings).
- **Observed, predicted or forecast.** The viewer labels S-104 water levels
  and S-111 currents by how they were produced, from S-104 `dataDynamicity`
  and S-111 `typeOfCurrentData`: **Observed**, **Predicted · astronomical
  tide only, not a forecast**, **Analysis**, **Hindcast** or **Forecast, run
  {time}**, the run from the dataset's issue time. Object information shows it
  in a **Data** row and the Legend after the section's source. A dataset that
  doesn't say gets no label. SoundCharts for ArcGIS uses the same words.
  Processors report it as `ITimeAwareDatasetProcessor.DataDynamicity`.
- **`s100` as a container image.** `ghcr.io/philliphoff/s100` runs `s100`
  on Linux x64 and arm64 with nothing else to install. It runs as a non-root
  user, reads datasets from `/data`, and keeps tiles in `/cache` and the tide
  station catalogue and MCP Library in `/state`. Releases publish the version
  tags and `latest`; nightly builds publish `nightly`. `tiles serve`,
  `feed serve` and `mcp serve --transport http` answer `GET /healthz` without
  a token, and the new `s100 health` command checks it, for health checks in
  an image with no shell. `S100_NO_UPDATE_CHECK` turns off the update check.
  See [Run s100 in Docker](docker.md).
- **Serve and export a folder of charts.** `s100 tiles serve` and
  `s100 tiles export` take a folder and render every dataset in it and its
  subfolders: S-57 cells, an S-57 `ENC_ROOT` with its `CATALOG.031`, S-100
  exchange sets and loose datasets. `--only` keeps some product
  specifications. A folder is a built tile set only when it holds a
  `tiles.json` or numbered `{z}/{x}` subfolders. A cell copied into a served
  folder, or removed from it, is picked up at the next check.
- **`--bbox` portrays less.** `s100 tiles export` and `s100 tiles serve` leave
  out datasets that can't draw in the `--bbox` tiles before portraying them,
  so a small area of a large folder needs much less memory. The tiles written
  are the same.
- **Re-export a served archive.** `tiles export` writes a PMTiles or MBTiles
  archive beside the old one and moves it into place when it's finished, so
  `tiles serve` keeps serving the old tiles during an export, and a failed
  export leaves the old archive as it was. A Compose example renders tiles in
  advance for a small computer; see
  [Serve prebuilt tiles](docker.md#serve-prebuilt-tiles).
- **MCP over HTTP.** `s100 mcp serve --transport http` serves the MCP tools
  at `http://127.0.0.1:8300/mcp`, so agents on other computers or in other
  containers can connect. On an address other than loopback it requires a
  bearer token, it refuses requests from web pages on other origins, and it
  leaves out the tools that open files by path or change the Library unless
  you pass `--allow-changes`. See [MCP over HTTP](cli.md#mcp-over-http).
- **A start-up line for programs.** `s100 tiles serve --ready-json` prints
  one line of JSON when the server is listening, with the bound port, the
  token and the tile, TileJSON, WMTS, WMS and health check URLs, so a program
  that starts it with `--port 0` needn't read the start-up text. See
  [Run under a supervising process](cli.md#run-under-a-supervising-process).
- **Serve charts to a web map or GIS.** A new task page walks through
  `tiles serve` with QGIS, MapLibre and Leaflet; see
  [Serve charts to a web map or GIS](scenarios/serve-chart-tiles.md).
- **A display plane for vessels.** `S98DisplayPlane.Vessels` (75) sits
  between the mariner's data and ECDIS alerts, so AIS targets drawn as a
  dataset stay above the chart. It's a stopgap until the layer order is
  derived from information categories. The Layer stack lists it as
  **Vessels**.
- **Own-ship weather in the Datasets panel.** With `SOUNDCHARTS_NMEA_INPUT`
  set, SoundCharts adds **Own-ship weather (NMEA)** to the Datasets panel at
  each start, instead of a Layer stack row; the barb still follows the own
  ship while it's shown.
- **API keys in the secret store.** SoundCharts saves the aisstream.io key
  in the computer's secret store (Credential Manager, the macOS Keychain or
  the Linux Secret Service) instead of `settings.json`, which keeps only a
  reference; a key already in `settings.json` moves there at the next start.
  Sources mark secret options with `[Secret]`, and
  `SourceCreationContext.ResolveSecret` reads the environment variable, then
  the store.
- **Data sources in the Datasets panel.** SoundCharts lists a live source
  with your datasets: **Add a data source** in the Datasets panel adds it,
  and you show, hide, reorder and remove it like a file. Sources you add are
  added again the next time SoundCharts starts. NDBC observations are the
  first: they've moved from the Layer stack to the Datasets panel, and if you
  had them turned on they're added for you. A source runs only while it's
  shown, and fetches only the area in view.
- **Sources that aren't files.** A `SourceRegistration` describes a live feed
  or polled service: its id, name, spec, options and when a host runs it,
  and `Create` builds its processor from the saved options, loggers, a clock
  and an HTTP client factory. `SourceRegistry.Default` holds the NDBC
  observations (`ndbc.realtime`) and own-ship weather from NMEA
  (`nmea.weather`). A host starts, pauses and points the processor at the
  area in view through `IHostedDatasetProcessor`, and disposing it stops the
  source. `NmeaInput.Parse` turns an input spec such as `udp:10110` or
  `tcp://host:10110` into an NMEA input.
- **Vessel symbology as a portrayal.** Own-ship and AIS targets are drawn by
  `VesselPortrayal`, a code-defined portrayal of S-100 Part 9 drawing
  instructions, so they render headless and in any backend, not only on the
  Mapsui map. The symbology is the same: course vector and arrowhead, and a
  disc or the true-scale outline with the antenna cross. The outline is now a
  line without the translucent fill, as S-52 draws it, and it switches with
  the disc at the same scale at every latitude. `InstructionBuilder` gains
  `PointAt` and `Path` for augmented geometry. `OwnShipRenderer` and
  `AisVesselRenderer` are obsolete.
- **Live sources as datasets.** `DynamicSourceProcessor` wraps any
  `IDynamicFeatureSource` and its `IDynamicFeaturePortrayal` as a dataset
  processor, so a live source can be picked, described, rendered headless and
  ordered by S-98 plane like a file, and is drawn again when it changes. The
  NDBC observations and own-ship weather from NMEA work through it, under the
  new `SpecName.Ndbc` and `SpecName.Nmea` format names. SoundCharts still
  draws them as overlays for now.
- **Datasets that change after loading.** A processor that implements
  `ILiveDatasetProcessor` raises `Changed` when its data changes, such as a
  feed polled on a timer, and the Mapsui map session draws the dataset again:
  it waits 250 ms for more changes, picks up new available times for the
  timeline, and renders with the presentation the dataset was last drawn
  with. Failures are reported through `DatasetRenderFailed` with the new
  `MapSessionRenderKind.LiveRefresh`.
- **Station series and warnings are pick sections.** An S-104 or S-111
  station's time series is now a `StationSeriesSection`, and an S-124
  warning part's message a `NavigationalWarningSection`, both in
  `FeatureInfo.Sections`. SoundCharts chooses a station's chart from the
  series' channels rather than the product name, so a station from another
  source with a water level height, or a current speed and direction, gets
  the same chart, and a series with other channels shows its rows.
  `FeatureInfo.StationSeries` and `FeatureInfo.NavigationalWarning` are
  obsolete and read the sections.
- **GeoPackage tiles.** `s100 tiles export -o chart.gpkg` writes the tiles as
  an OGC GeoPackage 1.4 tile pyramid in Web Mercator, a single file that QGIS,
  ArcGIS Pro, GDAL and field apps such as QField open offline.
  `s100 tiles serve` serves a GeoPackage too, including Web Mercator ones that
  GDAL writes. See [Tiles export](cli.md#tiles-export).
- **GeoTIFF export.** `s100 tiles export -o chart.tif` writes one
  Cloud-Optimized GeoTIFF in Web Mercator for tools that take a single
  georeferenced image: the maximum zoom at full resolution, lower zooms as
  overviews. See [Tiles export](cli.md#tiles-export).
- **`s100 tiles serve` is a WMS service.** `tiles serve` now also answers
  OGC WMS 1.3.0 (and 1.1.1) requests at `wms`. GetMap draws any area in
  EPSG:3857, EPSG:4326 or CRS:84 from the served tiles. GetFeatureInfo
  reports the features and coverage values at a clicked point, as
  `s100 identify` does, in HTML, GeoJSON or plain text, so the QGIS
  Identify Features tool works on the chart. See [WMS](cli.md#wms).
- **Pick sections.** Object Information content that isn't attribute rows
  now comes through one extension point. `FeatureInfo.Sections` holds a
  feature's sections; `IPickContributor`s registered in
  `PickContributorRegistry` add them for any product or source, and each kind
  is registered in `PickSectionKindRegistry` so MCP can serialize it. The ice
  egg code is the first: `IceEggCodeContributor` gives an egg code to an S-411
  sea-ice or lake-ice feature, or to a feature from any other source that
  carries S-411 concentration codes. `identify_features`, `pick_features` and
  `describe_feature` now report a feature's `sections`, so agents get the egg
  code too. `FeatureInfo.EggCode` is obsolete, and
  `GmlDatasetProcessorBase.BuildEggCode` is gone.
- **Tide stations in SoundCharts.** A **Tide stations · predicted** row
  under *Other chart overlays* draws NOAA's tide stations from 1:500,000 as
  S-104 gauges with a dashed frame: rising, falling or turning at the view
  time, with the height from 1:150,000 and the name from 1:50,000. Stations
  are thinned to 40 px and hidden where S-104 covers them. Their key is a
  section in the Legend tab. A station's Object Information card has the
  predicted height now, the curve 12 hours each side of the view time, the
  last high or low and the next four, the reference station and offsets of a
  subordinate station, whether depths use it, and the "not a forecast" note.
  The station list's date and **Refresh** sit under the tide predictions
  setting, and it's downloaded from NOAA on first use. The MCP tools
  `get_tide_display` and `set_tide_display` read and set it, and
  `pick_features` with `select` now shows live overlay features such as a
  station.
- **Current stations in SoundCharts.** A **Current stations · predicted**
  row draws NOAA's tidal current stations from 1:500,000: S-111's arrow in
  its speed band's colour rising from a dashed station frame, with the speed,
  or a slack bar and the turn time. Stations are hidden where S-111 covers
  them, and the Legend tab has their speed bands. A station's card has the
  current now, the speed 12 hours each side of the view time, the slacks and
  maxima, the flood and ebb directions and the depth; currents are for
  display only, not route checks. `set_tide_display` turns them on with
  `currentStations`.
- **Predicted water level on the chart and the Timeline.** The DEPTHS pill
  says when depths are adjusted by a prediction ("+ water level 14:20 ·
  predicted", or "partly predicted" beside S-104), its flyout lists the
  predicted stations, offers **Use tide predictions** where no S-104 meets the
  view, and says when NOAA has revised the station list. The adjusted-area
  edge and the new seam where S-104 hands over to predictions are clipped to
  the loaded charts' water, and a picked station outlines its cell. With
  predictions on, the Timeline and its time HUD show even with nothing timed
  loaded: a **Tide predictions** lane follows the station nearest the map
  centre, and *All loaded* shows the next 48 hours. `get_depth_basis` reports
  `predicted` and the stations.
- **`s100 tiles serve` is a WMTS service.** Besides its XYZ URLs and
  TileJSON, `tiles serve` now answers OGC WMTS 1.0.0 requests: a
  capabilities document at `wmts/1.0.0/WMTSCapabilities.xml`, and GetTile in
  the KVP and RESTful encodings, with palettes as styles and S-104 and S-111
  time steps as a `Time` dimension. QGIS, ArcGIS Pro and GDAL can add the
  tiles from that one URL. See [WMTS](cli.md#wmts).
- **Tide predictions from the shell and for agents.** `s100 tides stations`
  lists tide stations near a point, `s100 tides predict` predicts a station's
  heights or highs and lows as a table, CSV, JSON or an S-104 file, and
  `s100 tides update` downloads NOAA's stations into an offline catalogue.
  The MCP tools `list_tide_stations` and `predict_tide` do the same for
  agents, in SoundCharts and `s100 mcp serve`, and with tide predictions on,
  `sample_coverage` fills S-104 gaps with a prediction whose `source` names
  the station and carries the caveat. See
  [`tides predict`](cli.md#tides-predict) and
  [Find when the tide is above a height](scenarios/tide-above-a-height.md).
- **Tidal current predictions from the shell and for agents.**
  `s100 tides currents stations` lists current stations near a point, and
  `s100 tides currents predict` predicts a station's speeds and directions or
  its slacks and maxima as a table, CSV, JSON or an S-111 file. The MCP tools
  `list_current_stations` and `predict_current` do the same for agents, and
  with tide predictions on, `sample_coverage` fills S-111 gaps with a
  predicted current. See
  [`tides currents predict`](cli.md#tides-currents-predict) and
  [Find slack water in a pass](scenarios/slack-water-in-a-pass.md).
- **Tidal current predictions.** `EncDotNet.S100.Tides` predicts tidal
  currents: `CurrentPredictor` for a harmonic current station (major axis,
  or both axes for a rotary current) and `SubordinateCurrentPredictor` for a
  subordinate one by NOAA's method. Each gives the current at a time, a
  velocity series, and slack waters and maximum floods and ebbs, matching
  NOAA's own 2026 predictions to a minute and a few mm/s. The
  `EncDotNet.S100.Tides.Stations` catalogue now holds NOAA's current
  stations too, per depth bin, with subordinate stations' differences and
  ratios. See the [Tides README](../src/EncDotNet.S100.Tides/README.md#predict-tidal-currents).
- **Current predictions as S-111.** `EncDotNet.S100.Datasets.S111` writes
  station series as S-111 Edition 2.0.0 files (data coding format 8), and
  `S111CurrentPredictions` turns a station's current predictions into one,
  marked as a non-authoritative astronomical prediction (producer `ZZ01`).
  See the [S-111 README](../src/EncDotNet.S100.Datasets.S111/README.md#write-a-station-series).
- **Tide predictions as S-104.** `EncDotNet.S100.Datasets.S104` writes
  station series as S-104 Edition 2.0.0 files (data coding format 8), and
  `S104TidePredictions` turns a station's harmonic predictions into one, on
  the station's chart datum. Predicted files carry the producer code `ZZ01`
  and say they're astronomical predictions, not an official product and not
  for navigation. They read back through `S104DatasetReader` unchanged and
  pass the S-104 validation pack. The HDF5 tree they're built from,
  `Hdf5WriteGroup`, and `PureHdfWriter` are the project's first HDF5 writers.
  See the [S-104 README](../src/EncDotNet.S100.Datasets.S104/README.md#write-a-station-series).
- **Tide predictions.** The new `EncDotNet.S100.Tides` package predicts the
  astronomical tide at a station from its harmonic constituents: the height
  at a time, a series at a fixed step without allocating per sample, and the
  high and low waters in a period. It knows NOAA's 37 standard constituents
  and the 83 further ones NOAA lists at some stations, and gives heights on
  mean sea level or a chart datum such as MLLW. Against NOAA's published
  predictions at five stations it agrees to under a millimetre RMS. See the
  [package README](../src/EncDotNet.S100.Tides/README.md).
- **Tide stations.** The new `EncDotNet.S100.Tides.Stations` package is the
  catalogue the predictions come from. It reads NOAA CO-OPS's tide stations,
  harmonic constants, datums and subordinate-station offsets, keeps them in
  a JSON file that works offline, finds stations near a point or in a box,
  and predicts a station on a chart datum such as MLLW or LAT with its
  provenance ("from Seattle 9447130, with offsets"). A cheap check says when
  NOAA has newer data, such as a new tidal datum epoch. The same JSON format
  lets you bring your own stations. `EncDotNet.S100.Tides` gains
  `SubordinateTidePredictor`, which predicts a subordinate station by NOAA's
  method; its highs and lows match NOAA's at three Puget Sound stations to
  under a minute and a millimetre. See the
  [package README](../src/EncDotNet.S100.Tides.Stations/README.md).
- **Relief shading strength.** The S-102 Relief shading switch in Display
  controls gains a **Strength** control while it is on: Subtle, Medium (the
  default) or Strong. It is kept with the display settings and saved with
  display combinations, and the MCP tool `set_bathymetry_display` takes
  `reliefStrength`. At Dusk and Night, slopes facing the light are lightened
  less (half and 30 %), so they don't glare on a dark display. The new
  `EcdisDisplaySettings.LayerOptions` carries map-wide layer settings that
  are more than on or off.
- **Relief shading is marked on the map.** While S-102 relief shading is on
  and S-102 is in view, the status bar's `DEPTHS` pill reads
  `Charted · Relief`, and its popup says relief is on, as a display aid that
  leaves depth colours and values unchanged, with an **Off** button. The
  S-102 legend ends with a *Relief shading (display aid)* row.
- **Neighbouring S-102 cells join up.** Where two loaded S-102 cells meet,
  the dashed "limit of S-102 data" line no longer runs through the water
  between them, and SoundCharts no longer shows a light seam along the
  join. The limit line stays wherever S-102 data ends and S-101 takes over.
  A new S-98 rule, R-102-102-A, does this. It reads where each cell has
  data from the new `CoveragePortrayalResult.DataArea`.
- **Legend tab.** SoundCharts' right dock gains a tab strip, **Object
  information** · **Legend**, and the legends of what the map draws move to
  the Legend tab: one collapsible section per product or overlay (weather
  fields, tropical cyclones, fronts, AML), in draw order, with **In view |
  All loaded**, a filter and **Collapse all**. Swatches sit on the chart
  background of the current palette. Open it with **View** > **Legend**
  (Ctrl+Shift+L) or the **Legend** link under a Layer stack entry, which
  replaces the entry's inline legend. It never opens by itself, and a pick
  switches the dock back to Object information. When the dock is too narrow
  for the tab labels, the tabs show icons only.
- **Route check in the Legend tab.** While Check route is on, the route
  check's legend (UKC at ETA, findings, storm at ETA) is the top section of
  the Legend tab. The compact card at the map's bottom left shows the same
  rows while the tab isn't shown, and hides when it is. The MCP tool
  `set_legend` opens or closes the tab, sets In view and expands or collapses
  a section; it and `get_legend` replace `get_map_legend` and
  `set_map_legend`, which are removed.
- **Hover to find in the Legend tab.** Resting the pointer on a Legend row,
  or moving keyboard focus to it, rings the features that row describes on
  the map, in the pick highlight's accent: a catalogue symbol (S-101, S-57),
  a front, a warning area or an AML class, up to 100 features drawn in the
  current view. A band of a colour or arrow ramp (S-102 depths, a weather
  field, S-111 speeds) tints its area in view instead
  ([#1433](https://github.com/philliphoff/EncDotNet.S100/issues/1433)). The
  rings and tint clear when you leave the row or move the map. The MCP tool
  `set_legend` takes `findRow` to ring a row and returns what is ringed, or
  tinted, as `find`.
- **S-102 relief shading.** An optional hillshade over the S-102 depth bands
  shows the shape of the seabed (dredged pits, sand waves, berth toes) in
  high-resolution bathymetry. It lights the depth surface from the north-west
  and darkens or lightens each band colour by slope, so the bands and the
  safety contour keep their meaning. It isn't part of the S-102 portrayal, so
  it's off by default. In SoundCharts, switch it on in the new **Bathymetry**
  section of Display controls, shown while an S-102 dataset is loaded, or with
  the `get_bathymetry_display` and `set_bathymetry_display` MCP tools.
  `s100 render --show-layer s102.relief` draws it. `ReliefShading` and
  `S102Relief` are the library types, and `StyledCoverageLayer.ReliefShade`
  carries the shading to the coverage renderers. Zoomed out, SoundCharts draws
  the shaded surface with mipmaps (`SmoothRasterStyle`), so the shading
  averages out smoothly instead of turning into a speckled pattern. The shaded
  surface goes to the map as an image, without a PNG round trip, so relief
  costs about the same as the flat surface: on six 1 m BSH cells, portrayal
  takes 7.1 s with relief against 9.2 s without (it was 16.8 s).
- **Additional Military Layers portrayal.** The new
  `EncDotNet.S100.Datasets.Aml` package draws NATO AML cells with
  SoundCharts' own portrayal (not the restricted official one): dash-dot lines
  on a halo, unfilled areas with inward ticks, framed point symbols and italic
  labels, in air, operational, seabed and environmental colour families for
  Day, Dusk and Night. It covers the RAL air and operational classes, which
  the AML 3.0 air trials share; airspace shows its limits as a stacked
  fraction. Styles are data in modules, and the legend is built from them. A
  new S-98 plane, `S98DisplayPlane.AdditionalMilitaryLayers` (45), sits
  between the chart overlays and the cautions. Text instructions gain
  `FontSlant` for italic labels. See the
  [Datasets.Aml README](../src/EncDotNet.S100.Datasets.Aml/README.md).
- **Additional Military Layers display controls.** SoundCharts' display
  panel gains an **Additional Military Layers** section while an AML cell is
  loaded: a switch per AML product with its cell count, **Follow AML scale
  bands** (on by default) and a **Legend** flyout built from the AML styles.
  With the bands followed, each AML cell shows out to its scale band's
  coarsest display scale, and a finer band of the same product wins where its
  cells cover a coarser cell (`AmlScaleBandVisibility`). A corner chip says
  CLB isn't used for depth checks while CLB is drawn. The switches are kept
  after a restart, and the `get_aml_display` and `set_aml_display` MCP tools
  read and set them.
- **S-412 Marine Weather Warnings (draft).** The new
  `EncDotNet.S100.Datasets.S412` package reads S-412 GML datasets (wind,
  significant wave height, restricted visibility, thunderstorm and ice
  accretion warnings) and portrays them with the draft WMO portrayal
  catalogue, now bundled with the feature catalogue in
  `EncDotNet.S100.Specifications`. `s100 render` and the other
  hosts detect S-412 and draw it on the S-98 cautions and warnings plane, with
  S-124. `S412MarineWeatherWarnings` is the typed model. S-412 isn't
  approved yet, so expect its catalogues to change. Its validation pack
  (`S412MarineWeatherWarningRules`, 14 rules, all warnings while the
  specification is a draft) checks the feature catalogue's mandatory
  attributes and listed values, times, references and geometry.
  Warnings follow the Timeline: each is drawn only from the start to the end
  of its date range and until its cancellation date, by the rule S-124 and
  CAP warnings use, and `s100 render --time-step` draws a step.
  `describe_feature` decodes a warning's threshold, Beaufort force and
  message in each language. See the
  [S-412 README](../src/EncDotNet.S100.Datasets.S412/README.md).
- **Picks match the map's time.** MCP `identify_features` takes an optional
  `time` and returns only the S-412 and CAP warnings in force then, the
  surface analysis valid then and a tropical cyclone's position then. In
  SoundCharts, `identify_features` without a time and `pick_features` follow
  the map: its view time and the S-124 parts it hides. Hosts supply what
  their map draws through `IMapDrawState` (`S100McpServerOptions.MapDrawState`),
  and `FeatureAccessor.GetFeatures` has an overload that takes the time.
  `PickFeaturesTool` now takes the `IdentifyFeaturesTool` it uses.
- **Faster multi-cell `s100 render` and `s100 tiles`, and HiDPI captures.**
  The CLI and `s100 mcp serve` now render through the chart engine
  (`EncDotNet.S100.Rendering.Engine`): cells parse, portray and build their
  scenes in parallel, so a 17-cell composite renders in about 10 s instead of
  14 s, and tile blocks render as scheduled jobs in the order they're written.
  `render_to_image`'s `pixelDensity` now applies in `mcp serve`, as in
  SoundCharts. Finer cells hide coarser ones by their coverage footprint, not
  its bounding box, so composites where a coarse cell's coverage isn't
  rectangular can change slightly. Breaking changes: `HeadlessCompositor`,
  `HeadlessCompositeScene`, `HeadlessCompositeInput`, `HeadlessCompositeOptions`,
  `HeadlessTileRenderer`, `HeadlessTileOptions`, `HeadlessTile` and `TileBlock`
  leave `EncDotNet.S100.Datasets.Pipelines`; use `ChartCompositor`,
  `ChartComposition`, `ChartCompositeInput`, `ChartCompositeOptions`,
  `ChartTileRenderer`, `ChartTileOptions`, `ChartTile` and `TileBlock` in
  `EncDotNet.S100.Rendering.Engine`, where `ChartCompositor` now takes its S-98
  authority explicitly. `S100CompositeOptions.PixelDensity` is new. See the
  [Rendering.Engine README](../src/EncDotNet.S100.Rendering.Engine/README.md#render-images-and-tile-sets).
- **Tropical cyclones on a route.** With an NHC advisory loaded, Check
  route, `check_route` and `s100 route check` test the route against the
  storm at each ETA: stretches inside its 34, 50 or 64 kt wind radius (in the
  quadrant the vessel is in) and inside the forecast cone, the closest
  approach to its centre, and stretches reached after the forecast ends (not
  checked). By default the 34 kt radius is tested, the 50 and 64 kt radii are
  Must review, and the 34 kt radius and the cone are Check; SoundCharts sets
  these in **Settings** > **Chart display** > **Mariner Settings** >
  **Tropical cyclones on a route**, MCP with `set_route_weather_settings` and
  `check_route`'s `cyclone*` arguments, and the CLI with `--cyclone-radius`,
  `--cyclone-must-review` and `--no-cyclone-cpa`. The verdict card's
  **Weather** row counts the storm's findings and gives the closest approach,
  and the map draws the storm at that ETA. In the libraries,
  `RouteCheckSources.Cyclones` (`IRouteCyclone`),
  `RouteCheckSettings.TropicalCyclones` (`TropicalCycloneCheckSettings`),
  `WeatherCheckResult.Cyclones`, `TropicalCycloneDetails` and the
  `weather.tc_*` codes are new. Breaking changes: `WeatherVerdict` gains
  `InsideCycloneRadius` as its first value, `CycloneCheckStorm` and
  `WeatherSample.Cyclones` are new, and the weather check runs, rather than
  being skipped, when only an advisory is loaded. See
  [Tropical cyclones](route-checks.md#tropical-cyclones).

- **Weather along a route.** Check route, `check_route` and
  `s100 route check` gain a weather check: with a GRIB2 or NetCDF forecast
  loaded, they sample the route every nautical mile at the ETA and compare
  the wind at 10 m and the significant wave height with the vessel's limits.
  Stretches above a limit are Check findings with their time window ("Wind
  above 25 kn for 3 h", `weather.wind_above_limit`,
  `weather.waves_above_limit`); where the forecast ends before the vessel
  gets there, or a grid doesn't cover it, the stretch is reported as not
  checked (`weather.forecast_ends` and others), never passed. Each sample
  reads the nearest grid node and time step, and the finest grid with the
  newest run wins where grids overlap. In SoundCharts the limits are in
  **Settings** > **Chart display** > **Mariner Settings** > **Weather on a
  route** (`get_route_weather_settings`, `set_route_weather_settings`), the
  verdict card gains a **Weather** row whose tooltip names the limits in use,
  and **Findings** gains a **Weather** chip. An RTZ route's `vesselMaxWind`
  (knots) and `vesselMaxWave` are used where no limit is set. `check_route`
  takes `maxWindKnots` and `maxWaveHeightMeters` and returns a `weather`
  section with an optional departure sweep; the CLI takes `--max-wind` and
  `--max-wave`. In the libraries, `WeatherCheck` joins the built-in checks,
  with `IRouteWeatherSource` (on `RouteCheckSources.Weather`), `WeatherLimits`
  on `RouteCheckSettings` and `PassagePlan.VesselLimits`, `WeatherDetails`,
  `WeatherFindings`, `RouteFindingCategory.Weather` and
  `RtzPassagePlan.VesselLimits`. Breaking changes: `RouteChecker` runs five
  built-in checks, so `RouteCheckReport.Checks` has a `weather` entry; the
  `PassageRouteSnapshot` record has a new last positional parameter. See
  [Weather along the route](route-checks.md#weather-along-the-route).

- **Precipitation, thunderstorm risk and cloud cover on the chart.** GRIB2
  and NetCDF files with a precipitation rate, CAPE or total cloud cover,
  such as GFS, can now draw them: precipitation in rain radar colours from
  0.1 mm/h, thunderstorm risk in ochre where CAPE is 1000 J/kg or more
  (moderate, high and extreme), and cloud cover as a light grey veil from
  25 %. All three are off by default, behind new **Precipitation**,
  **Thunderstorm risk** and **Cloud cover** switches in Display controls
  (and in `set_weather_display`), and each has a legend. Picks give the rate
  in mm/h, CAPE in J/kg with its risk, and cloud cover in percent, and the
  Library's GFS sources can fetch PRATE, CAPE and TCDC. `s100 render` gains
  `--show-layer` to draw layers that are off by default. In the libraries,
  `WeatherParameters` gains `PrecipitationRate`, `Cape` and `CloudCover`,
  `WeatherUnit` gains `KilogramsPerSquareMetrePerSecond`, `JoulesPerKilogram`
  and `Percent`, `WeatherLevel` gains `EntireAtmosphere` (GRIB2 fixed
  surface 10), and the new styles are `PrecipitationStyle`,
  `ThunderstormRiskStyle` and `CloudCoverStyle`. `WeatherCoverageStyle.Opacity`
  is now set per style, and `StyleVersion` is 7. See
  [Show wind and waves on the chart](weather.md).

- **Tropical cyclones from the Library.** A new Library source,
  **Tropical cyclones — NHC** (`FEED`), lists every storm NHC is issuing
  advisories for in the Atlantic, East and Central Pacific, one item each,
  named by the storm with its class symbol. An item downloads the advisory's
  forecast, wind radii and best track zips, and NHC's next advisory replaces
  it in place. While a storm is loaded, the Library reads NHC's list every
  hour and announces a new advisory for it, with **Load latest run**; nothing
  is loaded on its own, and a storm newly active doesn't notify. An advisory
  is stale 7 hours after it's issued ("Advisory 17 is over 7 hours old"); a
  stale storm isn't faded but says its age on its label and in Object
  information. A loaded storm NHC stops listing is drawn as its final
  advisory: past track and a post-tropical storm, "Final advisory issued".
  **Display controls** shows its **Weather** section for cyclones and surface
  analyses too, and ends it with **Wind radii**, **Past track** and
  **Forecast times** switches while a cyclone is loaded; the new
  `get_weather_display` and `set_weather_display` MCP tools read and set every
  Weather switch. In the libraries, `WeatherServiceKind` gains `NhcStorms`
  (`NhcActiveStorms` reads `CurrentStorms.json`), `RemotePart` gains
  `FileName` (a download's parts saved side by side), `TimeSemantics` gains
  `StaleAfterIssue`, `TropicalCycloneAdvisory` gains `IsFinal`,
  `NhcAdvisoryFiles` gains `IsFinal` and `FinalMarkerName`, and
  `TropicalCycloneStyle` gains the switch keys. Breaking changes:
  `MapsuiMapTimedDataset.StaleAgeAt` takes an optional clock, and
  `TimeSemantics` has a new last positional parameter. See
  [Get active storms from the Library](weather.md#get-active-storms-from-the-library).

- **Tropical cyclones follow the Timeline.** The cone and forecast always
  draw; the storm and its wind radii are drawn at the view time, so
  scrubbing moves them smoothly along the track. Between forecast points the
  storm is an estimate, in a dashed ring labelled "est.", with its position
  on the great circle and its wind and radii in between; before the advisory
  it follows the best track; beyond the forecast the cone stays and the
  Datasets row has a **Beyond forecast** tag. Object information gives the storm at the view
  time and says when it's an estimate. The Timeline groups storms under
  **Tropical cyclones**, in a lane named for the storm with a tick at each
  forecast point and diamonds at the issue time and the next advisory due;
  the step menu lists the storm, so ‹ › step its forecast points. In Live
  mode the storm follows the clock. In the libraries:
  `TropicalCycloneAdvisory.StormAt` and `TropicalCycloneStormAt`,
  `TimeStepSelection.Continuous` (and `MapsuiTimeSelectionKind.Continuous`),
  `ITimeAwareDatasetProcessor.NextIssueTime`, `TimelineLabel` and
  `TimelineDetail` (on `MapsuiMapTimedDataset` too), and
  `TropicalCycloneStyle.StormDetailLabel`; `TropicalCycloneDatasetProcessor`
  is time-aware. `get_timeline_state` reports a lane's `sub`, `issued`,
  `nextIssue` and `stepTicks` and a layer's warning `tag`. Breaking
  change: a storm's own parts (the storm and its radii) now come after the
  advisory's other parts in `EnumerateFeatures`. See
  [Show tropical cyclones](weather.md#storm-at-the-view-time).

- **Surface analyses follow the Timeline, from the Library.** A WPC
  bulletin's analysis or forecast is now drawn from its valid time for 12
  hours: after 6 it's stale, at half opacity with its age on each **H** and
  **L**, a **Stale** tag in the Datasets panel and a warning line in Object
  information; beyond 12 hours the Datasets row says "No analysis at view
  time". Of several loaded bulletins, the one valid latest at or before the
  view time draws, so a newer analysis or a nearer forecast takes over. The
  Timeline groups them under **Surface analysis** in a **WPC** lane. A new
  Library source, **Surface analysis — WPC** (`FEED`), lists the latest
  analysis and, when chosen, the forecast fronts; a loaded analysis is
  replaced by the next every 3 hours, and is stale after 6. In the
  libraries, `TimeSemantics` gains `StaleAfter` and `Supersession`,
  `RenderContext` gains `TimeStepAge`, `VectorSubLayer` gains `Opacity`,
  `PickAttribute` gains `StaleNotice`, and `WeatherServiceKind` gains
  `WpcBulletins`, with `WeatherService.StaleAfterHours` and `RefreshHours`
  and `WeatherServiceDataset.File`. `get_timeline_state` reports a stale
  layer's `staleHours`. Breaking changes:
  `SurfaceAnalysisDatasetProcessor.DrawnAnalysisOf` takes a time step, and
  `SurfaceAnalysisStyle.BuildCentre` takes the analysis's stale age. See
  [Show a surface analysis](weather.md#show-a-surface-analysis).

- **Tropical cyclones on the chart.** SoundCharts and `s100 render` now draw
  an NHC advisory in one plum-grey storm ink: the cone, tinted and stippled
  beyond 72 hours, the 34, 50 and 64 kt wind radii, the forecast and past
  tracks, a WMO weather-map symbol at each forecast point (mirrored south of
  the equator), and the storm with its name, wind, pressure, advisory and
  motion. Times on the chart follow the Local or UTC setting. In the Layer
  stack a storm has two entries, one for its lines and symbols and one for
  its cone and radii, each with a legend. Picking any part shows one storm in
  Object information, with the advisory, the next advisory due, the
  intensity, the part picked and the radii by quadrant. Not for navigation.
  New in the libraries: `TropicalCycloneStyle` and the `WXTC*` tokens in
  `EncDotNet.S100.Datasets.Weather`, `RenderContext.DisplayTimeZone`,
  `MapPresentationState.DisplayTimeZone`, `InstructionBuilder.Point`'s
  `symbolScale` and `TropicalCycloneWindRadii.QuadrantSurface`. Breaking
  changes: `EncDotNet.S100.Datasets.Weather` now depends on
  `EncDotNet.S100.Datasets.TropicalCyclones`, and
  `TropicalCycloneDatasetProcessor.NotForNavigationNotice` reads "Tropical
  cyclone forecast, not for navigation. Follow official NHC advisories." See
  [Show tropical cyclones](weather.md#show-tropical-cyclones).

- **Fronts and pressure centres on the chart.** A WPC coded surface
  bulletin now draws its cold, warm, occluded and stationary fronts and its
  troughs with the triangles and semicircles of a printed weather map, on
  the side each front moves towards, and its highs and lows as a bold **H**
  or **L** with the pressure. Everything is in one dark ink (`WXFRONT`) over
  the isobars, with a Layer stack legend and a pick in Object information.
  `s100 render` draws bulletins too. Feature ids are now the bulletin's code
  and number, such as `COLD 3`, and the pick notice is "Weather analysis,
  not for navigation." See
  [Show a surface analysis](weather.md#show-a-surface-analysis).
- **Tropical cyclone advisories.** A new
  `EncDotNet.S100.Datasets.TropicalCyclones` package reads the National
  Hurricane Center's GIS shapefile zips for an advisory: the forecast track
  and cone (`al092022_5day_020.zip`), the wind radii (`_fcst_`) and the best
  track (`_best_track`). `NhcAdvisoryReader` gives a `TropicalCycloneAdvisory`
  with the storm, the advisory number and issue time, every forecast point
  with its wind, gusts, pressure and class, the 34, 50 and 64 kt radii by
  quadrant, the cone split at 72 hours, and the past track with observed
  radii. The default registry recognises a forecast zip, or a folder of one
  storm's zips, as `TC/1.0.0`, and `s100 info` describes the storm, the
  advisory, the forecast and every forecast point. Tropical cyclones aren't
  drawn on the chart yet. Not for navigation. Breaking changes:
  `SpecName.NonS100Formats`, `S100Products.CreateDefaultRegistry()` (and so
  `ProductRegistry.Default`) and `WeatherProducts.All` now also hold `TC`.
  See the
  [Datasets.TropicalCyclones README](../src/EncDotNet.S100.Datasets.TropicalCyclones/README.md).

- **Lines with symbols along them, and legends with pictures.** Code-defined
  portrayals can now draw a line with a symbol repeated along it, such as a
  weather front's triangles: `ComplexLineStyle` sets the pen, the symbols,
  their spacing and the side of the line they go on, optionally alternating,
  and `InstructionBuilder.ComplexLine` draws it. The spacing is in
  millimetres on the display, so it holds at every zoom. Layer stack legends
  can now show a symbol, a line sample or an outlined area beside each label,
  built with `LegendBuilder`. `CoverageLegendEntry` is replaced by
  `LegendEntry` and its `SwatchLegendEntry`, `SymbolLegendEntry` and
  `LineLegendEntry` rows. See
  [EncDotNet.S100.Portrayals](../src/EncDotNet.S100.Portrayals/README.md#code-defined-portrayal).

- **Surface analyses: fronts and pressure centres.** `s100` and the
  libraries now read the Weather Prediction Center's coded surface
  bulletins, the 3-hourly analysis at standard and high resolution and the
  coded forecast bulletins, into a surface analysis model of fronts, troughs,
  highs and lows. `s100 info` gives each bulletin's valid times and what it
  holds. Drawing them on the chart comes next. See
  [Show wind and waves on the chart](weather.md).

- **Air temperature and freezing spray on the chart.** GRIB2 and NetCDF
  files with 2 m air temperature now draw it as dashed isotherms every 5 °C,
  off by default, behind a new **Air temperature** switch in Display
  controls. Where a file also has the 10 m wind and a sea temperature, or
  GFS's surface temperature and land mask, SoundCharts works out the
  freezing spray (vessel icing) risk with Overland's predictor and draws it
  in four classes, from light to extreme. Picks give the air temperature and
  the icing class, and the Library's GFS sources can fetch the inputs. See
  [Show wind and waves on the chart](weather.md).

- **Restricted visibility on the chart.** GRIB2 and NetCDF files with
  visibility, such as GFS, now draw fog and poor visibility as a grey fill
  in the marine forecast bands: very poor (under 1000 m), poor (to 2 nautical
  miles) and moderate (to 5 nautical miles). Good visibility isn't drawn.
  The Library's GFS sources can now fetch visibility, and picks give it in
  nautical miles. See [Show wind and waves on the chart](weather.md).

- **Charts get ready for panning in the background.** When a Library source
  or a large exchange set loads as you pan, SoundCharts now portrays its
  not-yet-loaded cells one at a time while the map is idle, so panning to
  them later takes about a second instead of many seconds. It stops whenever
  the map is loading or drawing, picks up where it left off after a restart,
  and shows its progress under the Library's bulk bar. Turn it off with
  **Prepare charts in the background** in Settings → Advanced. The portrayal
  cache is now capped at 1 GB, and background work fills at most three
  quarters of it.

- **S-57 updates are checked before they apply.** An S-57 update now applies
  only when it's for the cell's edition and follows on from the updates
  before it, record by record. Updates a re-issue already holds are skipped,
  and an update of edition 0 is reported as cancelling the cell. SoundCharts
  warns when an update is refused or cancels a cell, `s100 s57 convert` prints
  what applied, and `S57Dataset.UpdateReport` gives the details. Exchange sets
  that hold only updates are now CRC-checked too. See
  [Apply update cells](s57-to-s101.md#apply-update-cells).

- **.NET 10 only.** The packages no longer target .NET 8, which reached end
  of support in November 2026; they target .NET 10 and run on later
  versions. CI also runs the tests on .NET 11. The packages now build on
  EncDotNet 0.11.0, which made the same change.

- **Surface currents on the chart.** GRIB2 and NetCDF files with currents
  now draw them as arrows in S-111's speed bands and colours, from ocean
  models such as HYCOM and Copernicus Marine, satellite altimetry or HF
  radar. Where an S-111 grid is loaded, only its arrows are drawn inside its
  area. A **Currents** switch in Display controls turns them off. The Library
  has two new sources: **Surface currents, altimetry — NOAA AOML ERDDAP**
  (worldwide, daily) and **Surface currents, HF radar — NOAA ERDDAP** (US
  coasts, hourly). Picks and `sample_coverage` give speed in knots and the
  direction the current sets to. See
  [Show wind and waves on the chart](weather.md).

- **Sea surface temperature on the chart.** GRIB2 and NetCDF files with sea
  surface temperature now draw it as a colour fill with a band for each
  degree from 0 °C to 30 °C, so fronts such as the edge of the Gulf Stream
  stand out; the fill is clipped to water. An **Isotherms** switch in
  Display controls adds labelled lines every 2 °C. The Library has a new
  **Sea surface temperature — NOAA ERDDAP** source with the NASA MUR, NOAA
  OISST and NOAA Geo-polar Blended daily analyses, and picks and
  `sample_coverage` give the temperature in degrees Celsius. See
  [Show wind and waves on the chart](weather.md).

- **Convert S-101 to S-57.** `s100 s101 convert --to s57` writes an S-101
  dataset as an S-57 Edition 3.1 base cell, following S-65 Annex C, and
  prints what Annex C dropped or folded into `INFORM`. `--exchange-set`
  writes an `ENC_ROOT` with a `CATALOG.031`, and options cover the choices
  Annex C leaves to the converter. It's for testing the S-57 → S-101
  translation and for tools that read only S-57, not for producing ENCs. See
  [Converting S-101 to S-57](s101-to-s57.md).

- **`tiles serve` no longer exits on a file rename.** `tiles serve`,
  `feed serve` and `mcp serve --transport http` no longer watch the working
  directory for configuration changes. On Windows, a server started from a
  short (8.3) path could end with an `ArgumentOutOfRangeException` when a
  file under that folder was renamed.

## October 2026

- **One time readout on the map, and step buttons that stay put.**
  SoundCharts shows the view time once on the map: the stamp at the top left
  while the dock shows the **Timeline** tab, otherwise the time bar at the
  bottom. With the dock on **Logs** or **Clearance**, both used to show. The
  time bar and the Timeline's own readout now have fixed-width slots and an
  always-present **Live** / **Go live** button, so ‹ and › no longer move
  when you step and a second click can't land on the button that undoes it.
  The words LIVE and PINNED are gone: a green dot and a muted "now" mean
  live, an accent dot and an offset such as "in 23 min" mean you chose a
  time. With navigational warnings or dated chart features loaded, the time
  bar says "Display Not Real Time" on its own line. The step buttons' tooltips
  name the step ("Next step: 1 h (→)"), screen readers hear the time in full
  ("…, in 23 min, pinned"), the time bar's dock button says **Show timeline**
  when the dock is open on another tab and is hidden in a narrow window, and
  its message colours follow the dark theme.

- **A measure card.** SoundCharts' Measure tool now shows a card at the
  map's top left. It measures along rhumb lines or great circles (press `G`
  to switch; the choice is remembered), takes typed or pasted From and To
  positions, and shows the distance in your Distance unit with the other
  unit system under it, the forward and reverse bearings to 0.1°, and the
  total. Great-circle legs draw as curves, the earth model is named, and Copy
  (Ctrl+C or ⌘C) puts the measurement on the clipboard. A great-circle
  measurement promoted to a route keeps geodesic legs. The `set_measure` and
  `get_measure` MCP tools drive and read it with unrounded values (#1130).
- **Range & bearing tool.** SoundCharts has a new map tool next to Measure:
  an EBL/VRM pair from an origin you choose (⌘R or Ctrl+R). Click the
  origin, then the end, or type the origin, range and bearing on its card to
  read the end position and the reverse bearing; a typed range or bearing is
  locked. It works along a rhumb line or a great circle (`G` switches), draws
  the range as a geodesic circle and can add range rings. MCP's
  `set_range_bearing` and `get_range_bearing` drive and read it with
  unrounded values, for the S-164 Accuracy4–6 and Accuracy12 tests (#1130).
- **What the chart's depths are relative to.** SoundCharts' status bar now
  shows **DEPTHS** next to **OVERSCALE** whenever an S-101, S-57 or S-102
  dataset is loaded: **Charted**, or **Charted · water level not applied**
  when S-104 water level covers the view but isn't added to the chart. Select
  it for the vertical datum and sources in view, the S-104 datasets, and where
  water level is applied (the Depth card and the route check). On a narrow
  window it shortens to whole words, never an ellipsis. The Depth card, the
  Clearance readout and route findings now share one vocabulary: **Charted
  depth**, **Water level**, **Adjusted depth** and "water level not applied"
  replace Base, Tide, "tide-adjusted" and "tide not applied", in the CLI's
  route-check findings too. The Depth card reads the S-101 `SoundingDatum` at
  the point, so it warns when an S-101 depth and the water level can't be
  confirmed on the same datum. A new MCP tool, `get_depth_basis`, returns the
  indicator's state, and `get_check_state` adds it as `depthBasis` (#1191).
- **S-101 features follow their dates.** A buoy, traffic separation scheme or
  other S-101 feature with a fixed or periodic date range is now drawn only
  at the dates it applies, as S-100 Part 9 asks. The parser turns the
  portrayal's `Date`, `Time`, `DateTime`, `TimeValid` and `ClearTime`
  commands into `DrawingInstruction.TimeValid` intervals, and S-101 and S-401
  draw at `RenderContext.PortrayalTime` (an instant, or a viewing range)
  without running the portrayal rules again. With no time set, every feature
  is drawn as before. SoundCharts draws them at the view time, with dates
  read in your Local/UTC setting, and a pinned view time says "Display Not
  Real Time" for these charts as it does for S-124 warnings. The S-164
  FixedDateRange and PeriodicDateRange tests now pass (#1126).
- **Why an HDF5 file wasn't opened.** An HDF5 file is detected only from its
  root `productSpecification` attribute, which S-100 Part 10c requires, and
  one that doesn't have it is no longer read as S-102. When no product
  recognises an HDF5 file, SoundCharts' warning, `s100 info`, `validate`,
  `render`, `tiles` and `identify`, and MCP's `open_dataset` now say why: the
  file has no `productSpecification`, it names a product that isn't
  supported, or it can't be read as HDF5 (for example an encrypted S-100
  dataset opened outside its exchange set). The new
  `DatasetPipelineFactory.DescribeUnrecognizedDataset` gives the same sentence
  to library hosts, and `CreateProcessor` and `S100Dataset.Open` include it in
  their errors. To open a file that omits the attribute, pass `open_dataset`'s
  `spec`. Every real S-102 file checked, including NOAA's published tiles,
  declares it (#1092).
- **One not-for-navigation notice per pick.** SoundCharts' pick report on a
  GRIB2 or NetCDF weather grid or a CAP warning no longer repeats the notice
  it leads with as the first attribute row. The processors still put the
  notice first in their feature info for other callers (MCP, the Mapsui pick
  query), now marked by `PickAttribute.IsNavigationNotice`; build one with
  `PickAttribute.NavigationNotice(text)`.
- **Wind and waves in the CLI, MCP and docs.** A new guide,
  [Show wind and waves on the chart](weather.md), covers the GRIB2, NetCDF
  and CAP formats, where to get the data, NDBC buoys, own-ship wind and what
  isn't supported. `s100 identify` now samples GRIB2 and NetCDF grids (a
  `fields` sample with units) and finds CAP warning areas, and prints a
  not-for-navigation notice (`notices` in JSON) for weather data; `--spec`
  accepts `grib2`, `netcdf` and `cap`. `s100 info` adds the model, run, grid,
  extent and layers of a weather grid, the alert count of a CAP file and a
  **Notice** row, and `s100 list-specs` lists the weather formats. Over MCP,
  `list_time_steps` lists GRIB2 and NetCDF valid times and CAP warning starts
  and ends (through a new `ITimeSteppedDatasetData` on the catalog payload),
  `list_specs` flags GRIB2 and NetCDF as sampleable and CAP as queryable, and
  `identify_features`, `query_features` and `describe_feature` read CAP
  warning areas, whose features now carry the pick report's attributes.
  SoundCharts' **About** box and the site footer credit the weather data
  providers (NOAA, ECMWF under CC BY 4.0, Copernicus Marine, DWD), and
  **Open Dataset...** has a **Weather Data (GRIB2, NetCDF, CAP)** file type.
- **Weather sources in the Library.** The known catalogues list six weather
  services, not S-100 data and not for navigation: GFS-Wave and GFS from the
  NOMADS GRIB filter (cut to the map view) and from NOAA's GFS bucket on AWS
  (the whole globe, only the chosen fields read from each file by byte range,
  driven by its `.idx` inventory), `api.weather.gov` marine alerts for the
  map view's marine zones, and WAVEWATCH III from NOAA's ERDDAP as a NetCDF
  subset. A new `WeatherFeedSource` and `WeatherFeedIndexer` in
  `EncDotNet.S100.Collections` list each service's latest run as one item
  that downloads as one file (`RemoteItemLocation.Parts`). A run more than 12
  hours old is tagged **Stale**, with **Load latest run**
  (`LibraryOperations.LoadLatestRunAsync`); a newer run replaces the last
  unless it's pinned (`LibraryDownloads.Pin`). Each source's licence and
  attribution go with its items, the loaded layer in the **Datasets** panel
  and its pick reports. Every request sends an identifying `User-Agent`, as
  the NWS API asks. A folder holding one model run in hourly GRIB2 files is
  listed and loads as one dataset (`GribRunFolder`,
  `ProductRegistration.MatchFolder`). See the
  [Collections README](../src/EncDotNet.S100.Collections/README.md#weather-services)
  and the [SoundCharts README](../src/EncDotNet.S100.Viewer/README.md#weather-services).
- **Own-ship wind from NMEA 0183.** A new `EncDotNet.S100.Nmea` library is a
  minimal NMEA 0183 reader, kept apart so an own-ship NMEA driver can share
  it: checksum validation, talker-agnostic decoding of `MWV`, `MWD`, `MTW`,
  `XDR` (air temperature and pressure), `HDT`, `HDG`, `VHW`, `RMC` and
  `VTG`, true wind from apparent wind, and line sources over a stream, a
  replay file, TCP and UDP. A new `EncDotNet.S100.DynamicSources.Nmea`
  library builds `NmeaWeatherSource` on it: one feature at own ship with
  true wind from `MWD`, or derived from relative wind, heading and motion
  over the ground (falling back to `MWV` T and to motion through the water),
  drawn as the weather wind barb (southern-hemisphere barbs south of the
  equator, by `WindBarbSymbols.For`) next to the own-ship symbol on S-98
  `OtherChartOverlays` at priority 110. Without a heading or speed it shows
  the relative wind, grey and labelled so. A pick lists true and relative
  wind, how true wind was found, heading, water and air temperature and
  pressure. In the viewer, set `SOUNDCHARTS_NMEA_INPUT` (`udp`,
  `tcp://host:port` or a recording's path) to get its Layer Stack row. Not
  for navigation. See the
  [DynamicSources.Nmea README](../src/EncDotNet.S100.DynamicSources.Nmea/README.md).
- **Weather drawing polish.** Wind barbs south of the equator are now the
  mirrored southern-hemisphere barbs (`WXBARBS005` to `WXBARBS200`), chosen
  by each cell's latitude; `WindBarbSymbols.For(knots, latitude)` applies the
  same rule to a single barb, and NDBC stations south of the equator use it.
  The wave height fill is clipped to water when an S-101 chart is loaded, by
  a new S-98 rule, `R-101-WX-B`, that shares its effect with the S-104
  `R-101-104-B` clip and applies to any `GridCoverageSubLayer` with the new
  `ClipToWater` flag; wind isn't clipped. A new `PressureIsobarStyle` draws
  `pressure.msl` as isobars every 4 hPa, labelled in hPa, on
  `OtherChartOverlays` at priority 90, on by default wherever the data has
  pressure: `CoverageContours` traces an `ICoverageStyle`'s value-based
  `ContourStyle`s into an `IsolineCoverageSubLayer`, which both renderers
  already draw. In the viewer, each weather fill in the **Layer stack** shows
  a colour legend of its bands (`GridCoverageSubLayer.Legend`); the headless
  renderer doesn't draw legends. A new **Weather** section in **Display
  controls**, shown while a GRIB2 or NetCDF dataset is loaded, switches
  **Isobars** (on), **Wind speed fill** and **Wave arrows** (off) for every
  weather dataset and keeps them between sessions; the switches reach the
  processors as the new `EcdisDisplaySettings.LayerVisibility`
  (`WeatherCoverageStyle.IsDrawnWith`), and `s100 render` draws the defaults.
  Not for navigation. Breaking changes: the GRIB2 and NetCDF processors now
  draw isobars for a file with `pressure.msl` and offer every applicable
  style in `LayerKeys`, and their content scope names the drawn layers;
  `WeatherLayerKind` gains `Isolines`; `WeatherCoverageStyle.CreateAll()` and,
  for a pressure grid, `CreateFor` also return `PressureIsobarStyle`;
  `WeatherCoverageStyle.Contours` is virtual; `WeatherPalette.Palette` has two
  more tokens; `WeatherCoverageStyle.StyleVersion` is 2, so cached weather
  tiles are redrawn; `S98DefaultRules.Default` has a seventh rule; an
  `Isoline` with an empty label is drawn unlabelled. See the
  [Datasets.Weather README](../src/EncDotNet.S100.Datasets.Weather/README.md).
- **Headless renders frame small coverages on their true extent.** With no
  viewport or `--bbox`, `HeadlessCompositor` (and so `s100 render`) now fits
  the view to each coverage layer's own extent plus its usual 10 % margin.
  Before, `SeamAwareBoundsAccumulator.AddLonLatBox` widened a coverage's
  longitudes out to its 0.5° occupancy bins, so a 0.2° grid composited with a
  chart cell drew as a small patch. The bins still drive antimeridian
  detection, and a box whose eastern edge runs past +180° (a 0°–360° grid) is
  now split across the seam instead of clamped.
- **NDBC buoy observations.** A new `EncDotNet.S100.DynamicSources.Ndbc`
  library shows NOAA National Data Buoy Center observations as a dynamic
  feature source. `NdbcObservationSource` reads the `activestations.xml`
  station table and the head of each `realtime2` standard meteorological
  file for the stations in view plus a margin, every 10 minutes, with
  backoff on errors, and nothing while the view is wider than 25° or the
  layer is hidden. Observations older than 3 hours are drawn grey and
  dropped after 12. Each station is a station-model glyph (the weather
  wind barb into the wind and the wave height) built with the portrayal
  toolkit, on S-98 `OtherChartOverlays` at priority 100; a pick lists every
  value with its unit and the observation time. In the viewer, NDBC buoy
  observations is a Layer Stack row, off by default. Supporting additions:
  `DynamicSourceMetadata.Plane` and `WithinPlanePriority` (the Layer Stack
  now groups a dynamic source by its plane), `IDynamicFeatureDescriber`,
  `DynamicFeatureGeometryProvider`, `IDynamicFeaturePortrayal`,
  `PortrayedDynamicFeatureRenderer` and
  `MapsuiDisplayListRenderer.RenderFeatures`. Not for navigation. See the
  [DynamicSources.Ndbc README](../src/EncDotNet.S100.DynamicSources.Ndbc/README.md).
- **CAP marine weather warnings.** A new `EncDotNet.S100.Datasets.Cap`
  package reads CAP 1.2 alerts: one CAP XML alert, an Atom feed of them, or
  the NWS GeoJSON from `api.weather.gov/alerts`. Polygons are drawn as given,
  circles as 64-vertex polygons, and an area with only NWS zone codes (such
  as `ANZ535`) as the zones from a bundled, simplified copy of the NWS coastal
  and offshore marine zone layer; codes it doesn't have are listed in the pick
  report and `s100 info`, not dropped. `CapDatasetProcessor` draws each
  warning only while it's in force at the view time, by the rule S-124 warnings
  use, hatched and outlined by severity and labelled with its event, on the
  cautions and warnings plane above S-124, in the viewer, `s100 render` and
  `s100 info` (which lists every alert), and the MCP tools. The default
  registry recognises CAP files as `CAP/1.2.0` by their first bytes, whatever
  their extension. CAP alerts aren't listed in the Navigational warnings panel.
  Not for navigation. Breaking changes: `S100Products.CreateDefaultRegistry()`
  (and so `ProductRegistry.Default`) and `WeatherProducts.All` now also hold
  `CAP`; the S-124 in-force rule moved from `NavigationalWarningInfo.StatusAt`
  to the new `WarningValidity` (same behaviour); `InstructionBuilder` gains
  `AreaPattern`. See the
  [Datasets.Cap README](../src/EncDotNet.S100.Datasets.Cap/README.md).
- **GRIB2 wind and wave files.** `GribDatasetProcessor` draws GRIB2 grids
  from NOAA's GFS and GFS-Wave and ECMWF open data: the wave height fill and
  wind barbs, time steps, picks, `sample_coverage` and headless rendering, in
  the viewer, `s100 render` and the MCP tools. `GribWeatherDataset` (in
  `EncDotNet.S100.Datasets.Grib`) reads one file of many messages or several
  appended, such as a NOMADS GRIB filter download, orders steps by valid time,
  decodes a field only when its step is needed, and lists fields it can't use
  (CCSDS, another grid, an older run) and parameters it doesn't draw, with
  why; `s100 info` prints them. The model name comes from NCEP's generating
  process or the file name. The default registry recognises GRIB2 files as
  `GRIB2/2.0.0` by their first bytes, whatever their extension. The parameter
  table gains `wave.wind_sea.dir` (NCEP's WVDIR) and ECMWF's `msl` code for
  `pressure.msl`. Not for navigation. Breaking changes:
  `S100Products.CreateDefaultRegistry()` (and so `ProductRegistry.Default`)
  now also holds `GRIB2`, and `WeatherParameters.All` has a twelfth row. See
  the [Datasets.Pipelines README](../src/EncDotNet.S100.Datasets.Pipelines/README.md#weather-grids).
- **JPEG 2000 in the GRIB2 decoder.** `EncDotNet.S100.Datasets.Grib` now
  decodes data template 5.40, so GFS-Wave as NOAA serves it on AWS reads
  directly. It has its own managed JPEG 2000 Part 1 codestream decoder,
  written from ITU-T T.800 and limited to one greyscale component: all
  progression orders, tiles and tile-parts, precincts, quality layers, every
  code-block style, and the 5/3 and 9/7 transforms. Regions of interest,
  progression order changes, packed packet headers, several components,
  Part 2 and HTJ2K fail with a message naming them.
  `GribDataRepresentation` gains `CompressionType` and
  `TargetCompressionRatio`. A field packed in 0 bits now decodes to its
  reference value unscaled, as ecCodes reads it, in every template.
- **NetCDF wind and wave files.** A new `EncDotNet.S100.Datasets.NetCdf`
  package reads NetCDF-CF grids with no native code: NetCDF-3 (classic and
  64-bit offset, ERDDAP's `.nc` output) with a managed reader, and NetCDF-4
  on PureHDF (deflate and shuffle). It finds the coordinates, decodes CF time
  units, applies packing and missing values, and matches variables to the
  weather parameter table by `standard_name`; files it can't use fail with a
  message listing their variables or naming the grid type.
  `NetCdfDatasetProcessor` (on a new `WeatherGridProcessorBase` that the
  GRIB2 processor will share) draws the wave height fill and wind barbs,
  steps through time, picks and samples with units, and renders headlessly,
  and the default registry recognises the files as `NetCDF/4.0.0` or
  `NetCDF/3.0.0`, so they open in the viewer, `s100 render` and the MCP
  `sample_coverage` tools. Not for navigation. Breaking changes:
  `S100Products.CreateDefaultRegistry()` (and so `ProductRegistry.Default`)
  now also holds `NetCDF`, which `AddAllS100Products()` leaves out (use
  `AddWeatherProducts()`), and `UnsupportedWeatherGridException` now derives
  from `NotSupportedException`. See its
  [README](../src/EncDotNet.S100.Datasets.NetCdf/README.md).
- **GRIB2 decoder.** A new `EncDotNet.S100.Datasets.Grib` package decodes
  GRIB2 in managed code, with no native dependencies: several messages per
  file and repeated sections, the regular latitude/longitude grid (template
  3.0) in any scanning mode, analysis, forecast and time-interval products
  (4.0 and 4.8), and simple, complex, spatially differenced and PNG packing
  (5.0, 5.2, 5.3 and 5.41) with bitmaps. `GribFile` indexes the fields when
  it opens and decodes values only when asked, and each `GribField` maps onto
  the weather grid model (native grid, level, canonical parameter and a lazy
  `WeatherStepDecoder`). GRIB1, JPEG 2000 (5.40), CCSDS (5.42) and other
  templates fail with a message naming them. See its
  [README](../src/EncDotNet.S100.Datasets.Grib/README.md).
- **Coverage sampling is a processor capability.** `ICoverageSampler` (in
  `EncDotNet.S100.Core`) finds where a dataset can answer a point, and
  `CoverageSampling` chooses the dataset and applies the time handling
  (nearest step, one step of tolerance, `time_out_of_range` or the nearest
  step, range and series windows) for every product. The S-102, S-104 and
  S-111 processors and catalog payloads implement it, and
  `SampleCoverageService` no longer names a product: any coverage whose
  catalog payload samples (a `ProductDatasetData` that implements
  `ICoverageSampler`, for example) answers `sample_coverage` and `sample_coverage_along`, with its
  values as `$kind` `"fields"` entries that carry their quantity and unit.
  The S-102, S-104 and S-111 results are unchanged. Breaking changes:
  `SampledValue` and `SampleTimeStatus` moved to `EncDotNet.S100.Core` (same
  namespace), and `SampledValue` declares the abstract `GetFields()`, so a
  subtype outside the library must implement it. See the
  [Datasets.Pipelines README](../src/EncDotNet.S100.Datasets.Pipelines/README.md#coverage-sampling).
- **Weather grid model.** A new `EncDotNet.S100.Datasets.Weather` package
  holds the in-memory model the GRIB2 and NetCDF readers will share: a
  `WeatherGridSet` (model and run time, a regular latitude/longitude grid,
  and parameters with time steps), the canonical parameter table with its
  GRIB2 codes and CF standard names, normalisation to the coverage grid order
  (rows running north, longitudes in −180 to 180, missing values as `NaN`),
  and `WeatherCoverageSource`, which decodes time steps only when they're
  sampled, offers 2× and 4× overview levels, and derives wind speed and
  direction from U and V. See its
  [README](../src/EncDotNet.S100.Datasets.Weather/README.md).
- **Weather styles.** `EncDotNet.S100.Datasets.Weather` now draws its
  grids with code-defined coverage styles built on the portrayal toolkit: a
  wave height fill and WMO wind barbs (on by default), and a Beaufort wind
  speed fill and wave direction arrows (off by default), in Day, Dusk and
  Night palettes. Fills go on the on-demand surface plane under S-104 at
  half opacity; barbs and arrows go on the dynamic arrows plane above S-111.
  `WeatherPortrayal` builds the coverage sub-layers from a
  `WeatherCoverageSource`, so the Skia and Mapsui renderers draw them with no
  weather-specific code. The package now depends on
  `EncDotNet.S100.Portrayals` too.
- **One `RenderContext` for every product.** `RenderContext` is now a sealed
  record with a `TimeStep` property, and its per-product subclasses
  (`S101RenderContext`, `S102RenderContext`, `S104RenderContext`,
  `S111RenderContext`, `S122RenderContext`, `S124RenderContext`,
  `S125RenderContext`, `S127RenderContext`, `S129RenderContext`,
  `S201RenderContext` and `S411RenderContext`) are gone (a breaking change).
  Write `new RenderContext { TimeStep = t }` where you wrote
  `new S104RenderContext(t)`. `MapPresentationState.CreateRenderContext` no
  longer picks a type by product, so a new time-aware product sees the
  selected time without a context of its own.
- **Route checks: the engines are the checks.** In
  `EncDotNet.S100.Navigation`, `RouteCheckEngine`, `RouteAreaCheck`,
  `RouteWarningCheck` and `PassageCheckEngine` are gone (a breaking
  change): `ChartCheck`, `AreaCheck`, `WarningCheck` and `ClearanceCheck`
  hold their code. Run one check with `Run` on a `RouteCheckContext`, or
  all of them with `RouteChecker`. Each check is an `IRouteCheck<TDetail>`
  whose `RouteCheckOutcome<TDetail>.Detail` is typed: `ChartCheckResult`
  (was `RouteCheckResult`), `AreaCheckResult` (was `RouteAreaResult`),
  `WarningCheckResult` (was `RouteWarningResult`) and `ClearanceCheckResult`
  (was `ClearanceOutcome`). The findings are on the outcome only. The
  incremental clearance API (`SampleDepths`, `Evaluate`, `SweepDepartures`,
  `SweepWaterLevelRange` and `PassageDepthProfile`) is internal to
  `ClearanceCheck`; departure sweeps come from
  `RouteCheckSettings.DepartureWindow`. The per-check `DefaultHalfWidthMeters`
  and `Formatter` options are gone; set `RouteCheckOptions.DefaultLimit` and
  `Formatter` once. Codes and finding ids are unchanged. See
  [Run one check](../src/EncDotNet.S100.Navigation/README.md#run-one-check).
- **How a route check works.** A new page,
  [How a route check works](how-a-route-check-works.md), explains which
  dataset feeds each check, the time and keel rules, the verdict and each
  check's status. [Route checks and under-keel clearance](route-checks.md)
  now lists every finding code, the clearance ones included. The
  [route check sample](../samples/EncDotNet.S100.Samples.RouteCheck/README.md)
  checks a passage end to end on synthetic data.
- **One `check_route` for the whole route check.** The MCP `check_route`
  tool now runs `RouteChecker` and returns the whole report: the `verdict`
  (`must_review`, `water_level_ends_before_arrival`, `check` or `clear`,
  with the finding that names it), each check's status (`checks`), every
  finding, the clearance ones included, and the under-keel `clearance`.
  `includeSamples` adds per-leg results and samples, and `includeWindow`
  (with `windowFrom` and `windowTo`, or the S-104 range) adds the departure
  sweep. `get_passage_result` is gone (a breaking change): its arguments
  and result are now `check_route`'s, and `time` is now `departure`.
  `s100 route check` runs `RouteChecker` itself: its JSON `check` is the
  `check_route` result and `passage` is gone, and the exit code follows the
  verdict, so `--fail-on check` also fails on a tight clearance. See
  [Check a route](mcp-server.md#check-a-route).
- **Route checks: one plan for every check.** In
  `EncDotNet.S100.Navigation`, the chart, area, S-124 and clearance checks
  all take a `PassagePlan` of `PassageLeg`s and a `RouteCheckSettings`.
  `RouteCheckLeg`, `RouteCheckDepths` and `RouteWarningTiming` are gone.
  Legs carry `Length`, `Depth` and `Speed` values, and a leg without a draft
  has none rather than 0. Each leg's dangers are judged against that leg's
  own draft + squat + required UKC, rather than the deepest keel on the
  route. Where a leg has no ETA, areas and warnings are judged at the
  route's departure, and only without one at the view time (SoundCharts)
  or `time` (MCP).
- **Route checks: one set of sources.** `CatalogRouteCheckSources` builds a
  `RouteCheckSources` bundle (charts, depth, water level, areas and
  warnings) that every check reads, and `RouteCheckSourceCache` keeps one
  per set of loaded datasets. It replaces `RouteCheckDataSources` and
  `PassageDataSources`. One depth source serves both the clearance check
  and the chart check's S-102 test (`SampleBathymetry`). The warning check
  reads an `IRouteWarningSource`; `RouteWarningList` wraps a list. The
  source interfaces take `GeoPosition` and `BoundingBox`, and every source,
  and `ICrsTransform`, is safe to call from several threads at once.
  SoundCharts, the MCP tools and `s100 route check` each share one cache.
- **Route checks: structured findings.** Every finding code is in one
  catalogue, `RouteFindingCodes`, as a `RouteFindingCode` with its
  category, default group and headline rank; it replaces `RouteCheckCodes`,
  `RouteAreaCodes` and `RouteWarningCodes`. A finding's `Category` (`Chart`,
  `Depth`, `Area`, `Warning`, `Clearance`, `Confidence` or `Data`) replaces
  `Source`, and its typed `Details` (`DangerDetails`, `ShoalDetails`,
  `AreaDetails`, `WarningDetails`, `ClearanceDetails`) carry the numbers
  behind it. A `RouteFindingFormatter` renders titles and meta lines in one
  culture, depth unit and time zone, and replaces `RouteCheckText`,
  `RouteAreaText` and `RouteWarningText`. `ClearanceFindings.Build` turns a
  clearance result into findings. `check_route`, `get_findings` and
  `s100 route check --format json` add `details` to each finding and report its
  `category` instead of `source`. Codes and ids are unchanged. The expired
  S-111 forecast notice (`data.s111_forecast_expired`) is gone: currents
  aren't applied to ETAs (#1033).

- **From a warning to its route finding.** While SoundCharts checks a
  route, the Warning card of a warning that crosses or is near it, in
  **Object Information** or opened from the **Navigational warnings**
  panel, shows where: "Crosses route · leg 3 → 4", "Near route · leg 1 →
  2", or "Crosses route on 2 legs". Selecting the row selects that finding
  in the Routes panel's **Findings** list. `get_warning_cards` reports the
  row as each card's `route`, and `list_navigational_warnings` adds the
  legs to each warning's `route`.

- **S-421 datasets become routes only when you open them as routes.**
  Loading an S-421 dataset in SoundCharts no longer adds it to the
  **Routes** panel, however it's loaded, so the panel lists only the routes
  you chose. Select an S-421 dataset in the **Library** and choose **Open as
  route** (it loads the dataset if it isn't loaded), or use **Import route…**
  for a file. An explicit Library load now also keeps a dataset that was
  loaded as you panned, rather than unloading it when you pan away.
  `import_route` gains `datasetId`, which opens a loaded S-421 dataset as a
  route.

- **Route check tones for Day, Dusk and Night.** In SoundCharts' Check
  route, the findings' markers, sleeves and legend use the route's state
  tones: Must review in the Below red, Check in the Tight amber and Info in
  the low-confidence grey. Red is used only for Below and Must review. On
  Night, every state is dimmed to about 0.10 relative luminance (from
  0.15–0.22) so it doesn't spoil night vision, while keeping 3:1 against its
  black casing. Day's Tight is darker (`#B07D00`, 3.6:1 on its white
  casing), No data is now dotted rather than dashed, so it can't be mistaken
  for lower confidence, and Night edits routes in a fixed blue (`#3F64A6`)
  instead of a toned-down accent. Dusk keeps its colours.

- **Warnings in place while checking a route.** In SoundCharts' Check
  route, selecting an S-124 finding opens the warning's card right in the
  findings list, with its status judged when you get there ("In force at
  06:08", "Not in force at 06:15" or "Cancelled") and a link to **Open in
  Navigational warnings**. Moving the departure or changing speed re-judges
  the open card. While checking, the **Navigational warnings** panel offers
  **All | On {route}**, and each warning on or near the route shows "On
  route · 06:08" or "Near route · 06:19". `get_findings` reports the open
  card and each warning's status text, and `list_navigational_warnings`
  gains a `scope` and each warning's `route` relation.

- **Classify navigational warnings on chart, off chart or information.**
  S-98 Ed 2.0.0 §12.12.2 asks that the mariner can classify each warning's
  relevance to the route. In SoundCharts' **Navigational warnings** panel,
  each row now ends with a glyph you select to choose **On chart** (the
  default), **Off chart** or **Information**; the Warning card has the same
  choice. Off-chart and information warnings aren't drawn, nor are their
  affected areas and texts, except while their card is open. They stay in
  the list, marked, and route checks still report them, tagged with the
  classification. **Classification** in the order menu lists on-chart
  warnings first. The classification is kept across restarts and refreshes,
  keyed by series and number with the year. `list_navigational_warnings`
  and `get_warning_cards` report `classification`, and the new
  `set_navigational_warning_classification` tool sets it.

- **Route findings on the map.** In SoundCharts' Check route, the route's
  line keeps its clearance colours and the route checks draw on top: a
  stretch of the route (drying ground, an area, a warning crossed) is a
  translucent sleeve along the route, and a point (a wreck, a nearby warning)
  is a marker above the route, an octagon for Must review, a triangle for
  Check and a circle for Info, with a dotted leader to a feature off the
  track. Info markers show only when selected, markers closer than 24 px
  merge into a counted cluster (click to zoom in), and the cross-track
  corridor's edges are dotted, filled only on the selected finding's leg.
  The selected finding gets a ring and one pill with its ETA. A legend at
  the map's bottom left folds to a chip; `get_map_legend` and
  `set_map_legend` read and set it, and `select_finding` reports what the
  map highlights.

- **Check routes from the command line.** The new `s100 route check` checks
  an RTZ (1.0, 1.1, 1.2) or S-421 route against dataset files, an exchange set
  or a folder, without SoundCharts: land, drying ground, chart coverage, the
  safety contour, charted dangers, regulated and S-122 protected areas, S-124
  warnings and, when the route has a draft, under-keel clearance. Options
  replace the file's draft, squat, speed, departure, required UKC and corridor,
  and set the safety contour and depth. `--format json` gives the
  `check_route` and `get_passage_result` results, and the command exits with
  code 7 on Must review findings (`--fail-on`), for CI. The MCP `check_route`
  tool now also checks S-124 warnings (`s124.on_route`, `s124.near_route`,
  `s124.not_in_force`, `s124.cancelled`, with the warning on each finding). A
  new guide, [Route checks and under-keel clearance](route-checks.md),
  explains every finding, threshold and confidence reason, received routes
  and the route formats. In the libraries, `S421Route.GetPlanningSchedule`
  returns the schedule a passage reads its speeds and departure from.

- **One switch for navigational warnings on the chart.** SoundCharts'
  **Display controls** panel has a new **Overlays** › **Navigational
  warnings** switch, on by default and kept after a restart (S-98 Ed 2.0.0
  §6.1.1, §12.12.2). Off, the map draws no S-124 warning, affected area, text
  or warning pick highlight, even for an open Warning card; each dataset's own
  visibility keeps its state. The Navigational warnings panel, the cards and
  route checks keep working, and the panel says "Not drawn: Navigational
  warnings are off in Display controls" with a **Turn on** button.
  `list_navigational_warnings` reports `showNavigationalWarnings`, and
  `set_navigational_warning_display` sets it; both of its arguments are now
  optional.

- **NEW warnings follow S-98.** In SoundCharts' **Navigational warnings**
  panel, a newly received warning now shows NEW until you open its card or
  24 hours have passed since it was received (S-98 Ed 2.0.0 §12.12.1). A
  later refresh no longer clears it, and NEW expires on its own. New
  **NEW options** limit the indication to warnings received within some
  hours, or within some nautical miles of own ship or the active route (both
  off by default), and **Mark new since** marks everything received in the
  last few hours NEW again for a watch handover. `list_navigational_warnings`
  reports each warning's `receivedAt`, `newUntil`, `openedAt` and
  `newReason`, and the new `mark_navigational_warnings_new` tool does the
  handover. The seen-warnings file moves to format 2: an older file is
  discarded, so each source sets a new baseline.

- **A shorter findings list.** In SoundCharts' Check route, Check and Info
  findings with the same code now share one row with a count ("Charted depth
  from S-101 only ×9 · Legs 7 → 9 · 9 stretches") that expands into each
  finding; Must review findings are always listed one by one. INFO is folded
  until you open it, and the Legs tab marks each leg's route-check findings
  with a badge, with or without a draft. `get_findings` reports the filter,
  per-chip counts, merged rows (with every member id), the INFO fold and the
  expanded row; `set_findings_view` changes them.

- **Open and export RTZ routes.** SoundCharts' **Import route…** now opens
  RTZ route plans (IEC 61174 Annex S, versions 1.0, 1.1 and 1.2) as
  read-only received routes in Planning mode, and **Export…** writes any
  route as RTZ, with a version select (1.2, 1.1, 1.0). Speeds, the
  departure, cross-track limits (nautical miles in RTZ), draughts and UKC map
  onto the route's passage; a copy keeps further schedules, schedule details,
  vendor extensions and unknown attributes and writes them back. Open RTZ
  files reopen after a restart. The MCP tools `import_route` and
  `export_route` take RTZ (`format: "RTZ"`, `version`). The new
  `EncDotNet.S100.Routes.Rtz` package reads and writes RTZ in your own code.

- **The map draws S-124 warnings only while they're in force.** SoundCharts
  used to draw every loaded navigational warning; now the map follows the
  same status as the Navigational warnings panel and the Warning card (S-98
  Edition 2.0.0 §12.12). Ended and cancelled warnings, including those left
  out of the latest in-force bulletin, are never drawn. A new display
  setting, **Show warnings not yet in force** (off by default, kept after a
  restart), also draws a warning from its publication time until it starts.
  Each part is judged on its own dates, and a hidden part takes its affected
  area and text with it. The warning on an open Warning card stays drawn. When
  the view time is pinned with S-124 data loaded, the map's time stamp starts
  "Display Not Real Time" and stays shown (§12.7.2). The panel's **Not in
  force** group says what isn't drawn. MCP: `list_navigational_warnings` adds
  `drawn`, `drawnForCard`, `showNotYetInForce` and `drawTime`, and
  `set_navigational_warning_display` sets the setting. In the libraries,
  `NavigationalWarningSet.IsDrawnAt` holds the rule, and
  `RenderContext.HiddenFeatures` / `MapDataset.HiddenFeatures` let a host
  hide features; S-124 leaves them out before portrayal, and they aren't
  picked.

- **Check route: one verdict for every check.** SoundCharts' footer toggle
  is now **Check route**, on for any route with two or more waypoints. The
  verdict card gives one answer for the clearance check, the route checks and
  S-124 warnings, worst first: its title names the worst finding ("Crosses
  drying ground", "Below your UKC setting in 2 places", "Inside navigational
  warning 001/26"), or without a draft counts them ("2 to review", "1 to
  check"). Under it, Clearance, Route and Warnings rows sum up each check; the
  minimum UKC is in the Clearance row, and clicking a row filters the
  Findings list, which has All, Clearance, Route and Warnings chips. Without a
  draft the Clearance row reads "Not checked · + Add draft", which opens the
  Passage card at Draft; there is no Clearance tab and the route keeps its
  normal colour. `get_check_state` adds `verdictKind`, `verdictSubtitle`, the
  `summary` rows and the `footer`; `verdictTitle` is now the card's overall
  title.

- **Warnings left out of the latest in-force bulletin are cancelled.** S-124
  Edition 2.0.0 §9.2.1 says a warning published before the latest in-force
  bulletin for its series, and not listed in it, is no longer valid; S-98
  §12.12 has ECDIS mark it cancelled. SoundCharts now applies this, and
  cancellation datasets, everywhere a warning's status shows. The Warning
  card adds a reason line ("Cancelled — not in in-force bulletin NAVAREA X
  110/26" or "Cancelled by …"). The Navigational warnings panel's groups,
  summary count and rail badge, MCP `list_navigational_warnings` and
  `get_warning_cards` (new `statusReason`, `endedBy` and `statusReasonText`)
  and route-check findings agree. A series group also says what its latest
  bulletin lists but isn't loaded ("Listed in NAVAREA X 110/26 but not
  received: 103/26, 107/26", §9.2.2); `list_navigational_warnings` returns
  it in `bulletins`. In the libraries, `NavigationalWarningSet` (Core) judges
  all loaded warnings together and reports each series' latest bulletin
  (`LatestBulletins`); `NavigationalWarningInfo` gains `InForceBulletin`,
  `NavigationalWarningReference` an `InteroperabilityIdentifier`, and
  `IDatasetProcessor` a `GetNavigationalWarningMessage` for datasets with no
  parts. `RouteWarningCheck.Check` takes the set, and `StatusOver` now takes
  it and returns the withdrawal too (a breaking change).

- **Routes are checked against the chart.** With **Check route** on,
  SoundCharts' findings list shows where a route's track crosses land or
  drying ground (Must review), where either reaches inside the leg's
  cross-track limits, and where the route leaves the loaded charts (Check).
  It runs with or without a draft, and again as you drag a waypoint. Where
  cells overlap, only the finest one counts. The MCP tool `check_route`
  returns the same findings for a route or a polyline. In the libraries,
  `RouteCheckEngine` (`EncDotNet.S100.Navigation`) and
  `RouteCheckDataSources` (`EncDotNet.S100.Datasets.Pipelines`) do the
  check.

- **Check route on a received route shows only its action points.** While
  Check route is on for a received S-421 route, its dataset now draws only
  its action points (viewing group 52270) under the Planning-mode route line,
  not its own waypoints and legs as well. `set_dataset_state` reports this as
  the dataset's `viewingGroups`. In the libraries, `ViewingGroupFilter` on
  `MapDataset.ViewingGroups` and `RenderContext.ViewingGroups` narrows the
  viewing groups of one dataset; the XSLT (GML) vector products honour it.
  The `MapDataset` constructor has a new optional `viewingGroups` parameter.

- **Read long attribute text in full.** In SoundCharts' Object Information,
  S-101 referenced text files (`TXTDSC` / `NTXTDS`) and any other text value
  with a line break or over 120 characters, such as S-122 and S-127
  regulation text, show as cards under **TEXT** instead of being cut off in
  the attribute table. They share the Warning card's body: the whole text,
  **Show all** past 22 lines, **Copy** and **Examiner**. Cards for data whose
  exchange-set catalogue says `notForNavigation` show **NOT FOR NAVIGATION**
  in the footer; `get_warning_cards` reports it as `notForNavigation`. The
  card's text, Show all, Copy, Zoom to and Examiner controls now have
  `PickReport.TextCard.*` automation ids (`PickReport.WarningCard.ZoomTo` is
  now `PickReport.TextCard.ZoomTo`).

- **See how fresh the navigational warnings are.** In SoundCharts'
  **Navigational warnings** panel, each group header names the SECOM service
  or feed the warnings came from and when it last answered ("AMSA · 07:40").
  **Refresh** asks those sources again through the Library. A source whose
  latest refresh failed says so at the top of its group, with **Retry**. A
  warning that first appeared in the latest refresh shows **NEW** until you
  open its card, the summary counts them, and the Warnings button shows a
  badge. `list_navigational_warnings` reports `new`, `sources` and `stale`,
  and `refresh_navigational_warnings` refreshes. In the libraries,
  `SecomSourceIndexer.HealthOf` reports when a SECOM service last answered,
  as the feed indexers' `HealthOf` does.

- **Warning numbers in a navigational warning link to those warnings.** In a
  Warning card, a number such as "106/26" that names a warning in the
  **Navigational warnings** list opens it, so a weekly "warnings in force"
  bulletin works as an index; the text stays selectable and monospaced. When
  a pick hits several S-124 warnings, they show as Warning cards, points
  before lines before areas, with one open at a time and highlighted on the
  map; pointing at a card previews its warning. **Zoom to** on the card
  frames a warning that has a location. The MCP tools `get_warning_cards`,
  `follow_warning_link` and `preview_warning_card` do the same.

- **Check passage without a draft.** SoundCharts' Check passage now turns on
  for any route with two or more waypoints. Without a draft the clearance
  parts are hidden ("Add a draft to check clearance") and the verdict card is
  titled from the findings. A small marker shows each finding on the map. The
  findings list now merges findings from several checks, ready for the route
  checks in #888; `set_check_mode` and `get_findings` accept routes without a
  draft.

- **Find every navigational warning in one list, even the ones with no
  location.** SoundCharts has a **Navigational warnings** panel beside
  **Library**. It lists each S-124 warning part in the loaded datasets,
  grouped by series with the newest number first, and counts those in force
  and those that are text-only. Search by number, type or area, and read
  status at the view time or now; warnings not in force drop into a dimmed
  group at the bottom. Selecting a row opens its Warning card and frames it on
  the map, or, for a part with no location, says so over the map. The MCP
  tools `list_navigational_warnings` and `select_navigational_warning` do the
  same, and `IDatasetProcessor.GetNavigationalWarnings` lists the parts in the
  libraries.

- **Read a navigational warning's whole message in Object Information.**
  Picking an S-124 warning part in SoundCharts now shows a Warning card: the
  series and number, the warning type, whether it is in force at the view
  time, its validity, area and issue time, and the full message text in a
  monospaced block. A part with text in several languages has a tab per
  language, the UI language first. Messages over 22 lines stop at 20 behind
  **Show all**, and the attribute rows fold beneath the card. In the
  libraries, `S124NavwarnPart.Information` keeps every language,
  `S124ComplexAttribute.Groups` keeps each repeated nested attribute, and
  `FeatureInfo.NavigationalWarning` carries the message for any pick report.

- **Passage checks read quirky S-102 and S-104 grids.** Passage depth and
  water level now read grids whose georeferencing is longitude first, grids
  declaring a geographic CRS other than WGS 84 (such as ETRS89), and grids in
  the 0…360° longitude frame, instead of skipping them and falling back to
  S-101 depths. The S-102, S-104 and S-111 readers now check the axis order
  of a grid in any geographic CRS. `PassageDataSources.FromDatasets` uses its
  transform factory for projected S-104 grids too.
- **The pick report and `sample_coverage` read quirky grids.** They now find
  the cell in S-102, S-104 and S-111 grids that are longitude first, declare
  another geographic CRS, or use the 0…360° frame, using the same lookup as
  passage checks. `sample_coverage` also reprojects projected S-104 and S-111
  grids. For a swapped grid, `CoveragePickHelper.SamplePoint.Row` and `Col`
  run along latitude and longitude, and `Native` is the click in the grid's
  own axes.
- **Producer quirks and protected sets in the scenario generator.** The test
  scenario generator can now reproduce producer quirks per dataset (swapped
  axes, missing or different datums, unusual CRS declarations, 0…360°
  longitudes, inverted display scales, no-data holes, gaps and expired runs,
  conflicting same-band cells, spiked areas), with tests that pin how the
  library handles each one today. It also writes Part 15 protected exchange
  sets deterministically, with a permit outcome for every case the reader
  reports, and five small synthetic sets are checked in under
  `tests/datasets/ExchangeSets/Protected-*`. Two additions support this:
  `S100Cipher.EncryptDataset` takes a fixed prefix block and IV (for test
  data only), and `Part15Signer` takes a signing key separate from its
  certificate. See [Test scenario generator](scenario-generator.md#producer-quirks).

- **Confidence alongside the clearance.** Check passage no longer hides
  "meets" and "tight" where confidence is lower. A stretch on S-101 depth, or
  where the depth and water-level datums can't be confirmed to agree, keeps
  its clearance colour and is drawn dashed; only no data is grey. The verdict
  follows the clearance, with a line that explains the confidence, and
  departures that meet your settings with lower confidence still count, with
  a caveat. In `EncDotNet.S100.Navigation`, `UkcState.LowConfidence` is
  replaced by `ConfidenceReasons` on each sample, leg, minimum, result and
  departure (a breaking change). `get_passage_result`, `get_check_state` and
  `get_clearance_state` report the state and a `confidence` list separately.
- **One axis-order check for every reader.** The GML, S-102, S-104 and
  S-111 readers share one dataset-level check for swapped latitude and
  longitude, anchored on physical bounds and the declared extent. It replaces
  the separate S-122, S-128 and S-411 rules, and it swaps back the UKHO S-104
  Solent station file, which used to draw in the Indian Ocean, so Check
  passage now applies its tide. The result is each dataset's `AxisOrder`, a
  `{product}-PROJ-AXIS` validation finding, an **Axis order** row in
  `s100 info`, and the dataset warning badge in SoundCharts. See
  [Check the axis order](reading-product-data.md#check-the-axis-order).
- **Route colours on Dusk and Night.** The route's check-mode colours, editing
  line, labels and markers are tuned for the Dusk and Night chart palettes
  and checked for contrast against the S-101 depth shades. On Night, the
  editing accent loses most of its colour.
- **Passage on the Timeline.** While Check passage is on, the Timeline shows
  the passage (departure to arrival, with a tick at the minimum UKC) and its
  departure window, which you can drag to set the departure. **Follow
  passage** pins the view time to the ETA at the Clearance cursor, so S-104
  and S-111 show what the ship meets. The MCP tool `set_follow_passage`
  turns it on, and `get_timeline_state` reports the lanes.
- **Departure window.** The Clearance tab has a departure band under the
  profile. It shows which departures across the loaded S-104 range meet your
  settings, and which arrive after the data ends. Drag it to set the
  departure. The verdict card lists the window, such as "Departures
  05:35–06:40 meet your settings", and **Depart {HH:MM}** jumps to the nearest
  departure in it. The new MCP tool `set_departure` sets the departure, and
  `get_check_state`, `get_clearance_state` and `get_passage_result`
  (`includeWindow`) report the window.
- **Findings for a route.** In Check passage mode, the Routes panel's
  **Findings** tab lists what to review along the route, grouped **MUST
  REVIEW**, **CHECK** and **INFO**: stretches below your UKC setting,
  S-101-only depths, water-level gaps and expired S-111 runs. Clicking one
  zooms the map to it and moves the Clearance cursor there. The shared
  `RouteFinding` model in `EncDotNet.S100.Navigation` is ready for the route
  checks in #888. The MCP tools `get_findings` and `select_finding` read and
  select findings.
- **Clearance profile.** While Check passage is on, the bottom dock gains a
  **Clearance** tab next to the Timeline. It shows the seabed, the
  required-UKC band, the water level and the keel along the route, against
  distance or ETA. A readout traces each number to its S-102 cell or S-101
  area, and to its S-104 station and time step. The MCP tools
  `get_clearance_state` and `set_clearance_view` read and set the tab.
- **Check passage.** In SoundCharts, the Routes panel's **Check passage**
  toggle colours the active route by under-keel clearance at ETA. It shows a
  verdict card with the minimum UKC and where it occurs, and a min-UKC chip on
  each leg. Edits recompute live. The MCP tools `set_check_mode`,
  `get_check_state` and `set_passage_cursor` drive it. See the
  [viewer README](../src/EncDotNet.S100.Viewer/README.md) and the
  [route tools](mcp-server.md#route-tools).
- **Under-keel clearance along a route.** The new
  `EncDotNet.S100.Navigation` package computes leg ETAs and checks UKC along a
  passage. It adds S-104 water level to S-102 charted depth at each sample's
  ETA, falls back to S-101 depths as low confidence, and reports datum
  mismatches instead of mixing datums. The new MCP tool `get_passage_result`
  checks a SoundCharts route or a polyline and draft, and can sweep departures
  to find a window. See the
  [package README](../src/EncDotNet.S100.Navigation/README.md) and
  [Under-keel clearance](mcp-server.md#under-keel-clearance).
- **Raster tiles.** The new `s100 tiles export` command renders a dataset, a
  composite or an exchange set as XYZ Web Mercator tiles for MapLibre,
  Leaflet and OpenLayers, written as a `{z}/{x}/{y}` folder, a PMTiles
  archive or an MBTiles database. Each zoom level draws only what's visible at its scale. See
  [`tiles export`](cli.md#tiles-export).
- **Serving tiles.** `s100 tiles serve` serves tiles on XYZ URLs with a
  TileJSON document and a preview page, so a web map on your computer can use
  them as a tile source. It serves a built folder, PMTiles or MBTiles tile set,
  or renders datasets as their tiles are asked for, in the day, dusk and night
  palettes and, for S-104 and S-111, at any time step chosen in the URL. It reopens the datasets when their files change, and with
  `--cache-dir`, rendered tiles are kept on disk across restarts, reused only
  while the data and settings are unchanged. See
  [`tiles serve`](cli.md#tiles-serve).
- **Overlapping chart cells.** In `s100 tiles export`, `s100 tiles serve`,
  composite `s100 render` and the library's headless compositor, a finer
  chart cell now hides the coarser cell it overlaps, as SoundCharts does, so
  overlapping cells of different scales no longer draw on top of each other.
- **Signing and permits.** S-100 Part 15 support now covers the data
  server's side. `Part15Signer` produces ECDSA P-384 signatures, and
  `PermitFileWriter` writes a `PERMIT.XML` and its `PERMIT.SIGN`, using cell
  keys wrapped by `DataPermit.Create`. The existing readers verify everything
  these types write. See
  [Reading protected exchange sets](protected-exchange-sets.md#create-a-test-exchange-set).
- **S-57 validation reports the source data.** Validating a NOAA cell no
  longer reports thousands of `S101-as-S57/*` errors caused by the S-57 to
  S-101 translation. Complex sub-attributes now carry their parent index, ring
  checks follow edge orientation, and bridge spans get their own feature
  identifier. Findings now carry a location, so the viewer's validation
  overlay marks them. See [Bringing S-57 into the pipeline](s57-to-s101.md).
- **Documentation.** [Getting started](getting-started.md) now has a
  quickstart for each of the desktop app, the .NET library and the
  command-line tool, and the [documentation home](index.md) replaces the
  Start here page. A [documentation style guide](docs-style.md) sets the
  structure and tone for these pages.

## September 2026

- **Local collection manifests.** A hand-written `*.s100collection.json`
  file names groups of local folders, such as one per producing country. Add
  it to the viewer's Library, pick groups as you would an online catalogue's
  facets, and browse, load or change each group on its own. See
  [Local collection manifests](local-collection-manifest.md).
- **Developer guides** for the library:
  [Loading datasets](loading-datasets.md),
  [Reading protected exchange sets](protected-exchange-sets.md),
  [Reading product data](reading-product-data.md) and
  [Custom catalogues and validation](catalogues-and-validation.md). Their code
  samples were run against the repository's test data.
- **Facade additions.** The `EncDotNet.S100` package gained
  `S100Dataset.OpenAsync(IAssetSource, …)`, `S100ExchangeSet` (folders,
  `CATALOG.XML` or ZIPs, with S-101 updates applied), and the
  `WithDecryption` and `Validate` extensions.
- **XML documentation.** Every public API in the NuGet packages has XML
  documentation, and the packages include it for IntelliSense.
- **Docs site.** The API reference covers every package, the package READMEs
  are published under **Packages**, and the site is built on every pull
  request.
- **S-401 (IEHG inland ENC).** The IEHG feature and portrayal catalogues are
  bundled, and content-based detection tells S-401, S-101 and S-57 apart
  inside the shared `.000` extension. S-401 datasets support render,
  identify, query and describe. No validation rule pack ships yet, so
  `s100 validate` reports that no rules are available for S-401.
- **S-57 inland ENCs.** Cells that declare `DSID`/`PRSP` = 10, such as USACE
  river charts, are portrayed with the S-401 catalogues and keep their S-57
  identity. Large inland cells that couldn't be opened before now load,
  because of a fix in the ISO 8211 reader in `EncDotNet.Iso8211` 0.6.1. The
  inland object classes and attributes of the IENC Feature Catalogue 2.4 are
  translated to S-401, so inland bridges, distance marks, notice marks and
  waterway gauges appear.
- **`s100 s57 convert` and inland cells.** The command writes an inland ENC
  cell as an S-401 dataset, so its inland features are kept.
  `--target s101|s401` overrides the choice, and the summary and the
  `--report` JSON name the product written.

## July 2026

- **Docs site.** Added the Start here page, the task guides
  ([Render S-102 to PNG](scenarios/render-s102-to-png.md),
  [Inspect S-124 warnings](scenarios/inspect-s124-warnings.md) and
  [Compose S-101 and S-102](scenarios/compose-s101-s102.md)), the
  [Top APIs](top-apis.md) page, architecture and workflow diagrams, and a
  site theme.
- **S-57 guide.** Added [Bringing S-57 into the pipeline](s57-to-s101.md),
  which covers converting, viewing and validating S-57 cells, folding in
  sibling updates, and the `s100 s57 convert` diagnostics summary
  (`--report`).
