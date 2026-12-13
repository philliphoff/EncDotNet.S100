# Steerable own-ship and "pirate mode"

## Motivation

The own-ship overlay was originally driven by a fixed dead-reckoning
provider (Solent start, course 090° T, 5 m/s) with **no way to influence
it**. That is poor for demos and unusable for testing the safety features
on the roadmap (CPA/TCPA, anti-grounding guardian, route monitoring), all
of which need own-ship to be *somewhere specific on purpose*.

Two complementary controls close the gap:

- **Steerable mock ("helm mode")** — keep dead-reckoning, but expose
  position / course / speed / heading / turn-rate as mutable state driven
  by a helm panel, the `set_own_ship` MCP tool, and CLI flags.
- **"Pirate mode"** — own ship uses a live AIS vessel, in one of two
  `HelmVesselMode`s ([Own ship without GPS](own-ship-ux.md) P7):
  **Start from this vessel** copies the vessel's position, COG, SOG and
  dimensions once, then dead-reckons on its own: later reports are ignored.
  **Shadow this vessel** applies each new report until released, and
  dead-reckons while the vessel is lost. Both are realised *as* helm mode:
  each report is one `SetState` correction into the same dead-reckoning
  integrator.

## The seam

Everything hangs off three internal interfaces in
`Services/DynamicSources/OwnShip/`:

| Interface | Role |
|---|---|
| `IOwnShipPositionProvider` | Read side: `Current` fix + `Updated` event. `OwnShipSource` (an `IDynamicFeatureSource`) subscribes and republishes. |
| `IOwnShipHelm` | Write side: `SetState`, `SetCourse`/`NudgeCourse`, `SetSpeed`/`NudgeSpeed`, `SetTurnRate`, `SteerToward`, `Hold`/`Resume`. |
| `IOwnShipHelmState` | Read-side control state for the helm panel: ordered course and speed, the speed Resume restores, the turn rate, and whether own ship is held. |

A single `SteerableOwnShipPositionProvider` singleton implements all
three. Every helm mutation publishes a fresh fix via `Updated`.
`SetState(lat, lon, cog?, sog?, heading?)` replaces only the non-null
components (null = "keep current"). **No renderer, overlay-host, or
layer-stack change is needed** — every piece is a new implementation
behind the seam plus new control surfaces.

The helm holds **ordered** values (own-ship UX design P5, P5a). Speed is
an engine order (`EngineOrder`: STOP, DEAD SLOW, SLOW, HALF, FULL ahead)
plus a trim in knots; the vessel's `EngineOrderSpeeds` (default 3/6/9/12
kn, decision Q7) give each order its speed. `SetEngineOrder`,
`StepEngineOrder` and `TrimSpeed` order it; `SetSpeed` maps a speed to the
nearest order and a trim. The actual speed ramps toward the ordered one at
0.15 m/s²; `SetState` with a speed sets both at once. `SetCourse`, `NudgeCourse` and
`SteerToward` order a course, and the actual course turns toward it the
shorter way round at the turn rate (`SetTurnRate`, 0.1–30 °/s, default
3 °/s). `SetState` places the vessel, so its course applies at once. `Hold`
is STOP and remembers the order and trim; `Resume` restores them, and
ordering any speed ends the hold. `IsHeld` is explicit state, not inferred
from a zero speed. `RateOfTurnDegPerMin` is the signed rate of turn now.

`OwnShipStatePersistence` saves position, ordered course, the speed to
resume and the turn rate to `ViewerSettings.OwnShipState` when an ordered
value changes, every 30 s while moving, and on shutdown. At launch the
provider is restored **held** there (decision Q2); the Solent seed is used
only on a first run.

Track is saved too (#2032): `OwnShipStateSettings.SteerBy` (`Heading` or
`Track`) and `RouteId`, from the helm snapshot's `TrackRouteId`. The helm
can't build a track from an id, so after the routes load the app hands
`OwnShipStatePersistence.SavedTrackRouteId` to
`OwnShipRouteFollower.RestoreTrack`, which calls `IOwnShipHelm.FollowTrackHeld`:
Track on that route from the nearest point ahead, still held. Held in Track,
the provider keeps the hold and the course; `Resume` sets off along the track
at the leg's speed instead of handing back to Heading. The panel's Resume goes
through `OwnShipRouteFollower.Resume`, which raises the join prompt when own
ship is outside the cross-track limit. A route that isn't loaded yet (an S-421
dataset route) is waited for while own ship stays held by Heading
(`RestoringRouteId`, also what persistence saves meanwhile); any other order
ends the wait, and a route that never comes leaves Heading without a message.

Heading is first-class: `OwnShipPosition` carries a nullable
`HeadingDeg`, and `OwnShipSource` publishes it separately rather than
always mirroring COG → heading (the mirror remains the fallback when
heading is null). Without this, pirate-mode hull orientation is wrong for
targets whose heading differs from their course made good.

## Control surfaces

- **Own ship panel** (`OwnShipPanelView` / `OwnShipPanelViewModel`, own-ship
  UX design P4, P5a) — an activity-bar panel that is always there; with own
  ship off it offers Show own ship. Heading dial (`HeadingDial`), keypad,
  engine telegraph with trim, turn presets and rate-of-turn bar
  (`RateOfTurnBar`), Pick on map (`OwnShipMapPicker` / `OwnShipPlaceTool`),
  Move to, and Centre/Follow (shared with the map through `OwnShipMapEditor`). The order speeds and turn
  rates (`OwnShipHandling`) are set in Settings › Vessels.
- **Status cell** (`OwnShipStatusView` / `OwnShipStatusViewModel`, Q5) — glyph,
  SIM/AIS tag and course and speed (or STOP and the set heading) in the status
  bar; it opens the panel.
- **Pick card** — own ship's pick hit carries an `OwnShipSection` (spec
  `SpecName.OwnShip`), presented as "Simulated position" with Open own ship
  and Centre (P8).
- **One gate** — `ViewerSettings.OwnShipOverlayEnabled` (Settings ›
  Vessels › "Show simulated own-ship position") turns own ship on.
  `OwnShipLayerMirror` makes the Layer Stack's `ownship` row mirror it, and
  `OwnShipPlacement` puts own ship at the centre of the view, held, course
  000°, when it is turned on out of view.
- **MCP** — the `set_own_ship` tool (`{ lat?, lon?, cog?, sog?, heading?,
  hold? }`) drives the helm independently of overlay visibility, so an
  agent can pre-position own-ship before enabling the overlay or taking a
  screenshot.
- **CLI** — `--own-ship-pos` (which also turns own ship on),
  `--own-ship-cog`, `--own-ship-sog` flags.

## Pirate mode

```mermaid
flowchart LR
    raw[Raw AIS source<br/>AisDynamicFeatureSource] --> excl[ExcludingAisFeatureSource<br/>public IDynamicFeatureSource]
    raw -- Changed --> ctl[PirateModeController]
    excl --> overlay[AIS overlay / list / pick]
    ctl -- SetState --> helm[SteerableOwnShipPositionProvider]
    ctl -- SetOverride --> geom[OverridableOwnShipVesselGeometryProvider]
    ctl -- ExcludedId --> excl
    helm --> own[OwnShipSource]
```

### Two AIS surfaces

The controller must see the very target it is following, so it subscribes
to the **raw, undecorated** AIS source. Everything user-facing (overlay,
vessel list, pick) reads the **`ExcludingAisFeatureSource`** decorator,
which hides the followed target so it is not drawn twice. To guarantee a
matched pair, only the decorator is registered as `IDynamicFeatureSource`;
the controller takes the decorator and derives its raw partner from
`ExcludingAisFeatureSource.Inner`. The decorator raises `Reset`/`Changed`
whenever `ExcludedId` changes so the overlay re-reads immediately rather
than lagging to the next AIS event.

### Geometry override

`OverridableOwnShipVesselGeometryProvider` wraps the settings-backed
provider. While pirate mode is active it serves the target's
`DynamicVesselGeometry`; a separate `_hasOverride` flag distinguishes
"no override → user's configured size" from "override active but the
target reported no dimensions → pictogram fallback", so impersonating an
unknown-size target does **not** fall back to the user's own dimensions.
Adopted dimensions are never written into `ViewerSettings`.

### Controller correctness

All of `Follow`, `Stop`, and each fix application run under a single lock
**including** their side effects (`helm.SetState`, `exclusion.ExcludedId`,
geometry override). This closes the re-target / stop races where a stale
fix or a stuck geometry override could land after the user moved on.
Geometry is set *before* the helm fix. The helm and geometry services
never call back into the controller, so holding the lock across them
cannot deadlock.

- `Follow` returns `AppliedFix` when the target is already present, or
  `ArmedWaiting` when the AIS source has not yet reported it (e.g. a
  zoom-gated `DeferredAisFeatureSource` that has not activated).
- `Stop` leaves the helm at the last adopted fix — the steerable provider
  keeps dead-reckoning from there (no teleport back to the Solent seed).
- Target loss (AIS sweep / `TargetLost`) keeps dead-reckoning rather than
  freezing or jumping.

### Start from and Shadow

`Follow(mmsi, mode)` takes a `HelmVesselMode`:

- **StartFrom** applies the first report, then ignores the vessel's
  reports (only its name is still read, for display), so the user's helm
  orders aren't overwritten.
- **Shadow** applies each *new* report: one whose `LastUpdated` differs from
  the last one taken. A change event that carries no new report (a source
  re-publishing predictions) is ignored, so own ship dead-reckons smoothly
  between reports instead of jumping back to the last one.

`Status` (a `HelmVesselStatus`) gives the MMSI, the vessel's name once
known, the mode, when the last report was taken and, while shadowing,
`LostFor`.

**Lost.** A shadowed vessel is lost once it has been silent for
`LostAfter(lastSog)`: 1 minute when its last report had it above 2 kn, else
6 minutes. ITU-R M.1371-5 has Class A report every 2–10 s under way and
Class B "CS" every 30 s above 2 kn, so a minute is two missed Class B
reports; slow, anchored and moored vessels report every 3 minutes, and 6
minutes is two of those, the same as `AisDynamicFeatureSource`'s retention
window. Silence is measured on the injected `TimeProvider` from when the
report *arrived*, not from its time stamp, so a replayed feed isn't lost at
once. While lost, own ship keeps dead-reckoning on the last course and
speed; the next report recovers it. A `TimeProvider` timer
(`LostCheckInterval`, 5 s) raises `StatusChanged` when the vessel becomes
lost and on each check while it stays lost, so "Lost N min ago" counts up
without a report. A shadow still waiting for its first report is never lost.

**Track.** A report's `SetState` carries course and speed, so taking one
(Start from or Shadow) ends Track and hands back to Heading. While
shadowing, the Own ship panel greys **Track** with the rest of the helm
(`IsHelmEnabled`, `CanSteerByTrack`), so the user can't start following a
route that the next report would cancel. The map does the same:
`OwnShipMapEditor.IsShadowing` (from `IOwnShipVesselLink.Status`, also while
waiting or lost) hides the vector handle, refuses hull drags, takes the
steering keys and undo, and `OwnShipMapMenu` offers only Centre, Follow,
Release and Open own ship.

**Release.** `Stop` shows the vessel again and drops the geometry
override. The helm is left where the last report or dead-reckoning put it,
on its course and speed: own ship is simulated from there, at the user's
configured size.

### Application glue

`PirateModeCoordinator` holds the app-level side effects that don't belong
in the controller:

- **Engage(mmsi, mode)** — persist `OwnShipPositionSource`
  (`FollowAisTarget` for Start from, `ShadowAisTarget` for Shadow) +
  `OwnShipFollowMmsi`; `controller.Follow`; then turn own ship on through
  the one gate. Taking the report first keeps the placement from moving own
  ship to the view centre.
- **Release()** — `controller.Stop()` and revert the source to
  `Simulated`. Wired to fire automatically when the user turns the
  own-ship overlay off, so the linked (hidden) AIS vessel can never be
  left invisible with no own-ship drawn in its place.
- **RestoreFromSettings()** — at launch, when own ship is on and the saved
  source is `FollowAisTarget` or `ShadowAisTarget`, `controller.Reattach`
  hides the vessel again. Own ship stays where it was restored, held; a
  shadowed vessel's next report moves it onto the vessel, a vessel own ship
  started from isn't copied again.

The coordinator is the app's `IOwnShipVesselLink` (a DI singleton): every
Start from, Shadow and Release goes through it, and its `Changed` event
(forwarded from `PirateModeController.StatusChanged`, any thread) refreshes
the Own ship panel, the status cell and the Vessels panel.

### Entry point

`TakeHelmPickAction` registers two pick actions on any picked vessel with
an MMSI (the `"ais:{mmsi}"` feature-id convention from
`AisDynamicFeatureSource.FeatureIdForMmsi`): **Start from this vessel**
(`own-ship.take-helm`) and **Shadow this vessel** (`own-ship.shadow`). The
Vessels panel's detail has the same two buttons and raises
`HelmRequested(mmsi, mode)`. The app routes all of them to
`IOwnShipVesselLink.Engage`.

Release is offered wherever own ship or the vessel is shown, all through
`IOwnShipVesselLink.Release`:

| Place | How |
|---|---|
| Own ship panel | **Release**, or choosing **Simulated**, in **Source** |
| Object information on own ship | **Release** on `OwnShipPickCardViewModel` |
| Vessels panel | **Release** on own ship's detail (and on the vessel's pick card, which own ship replaces) |
| Map context menu on own ship | **Release NAME** (`OwnShipMapMenu.ReleaseId`, via `OwnShipMapEditor.VesselLink`) |

## Known limitations / follow-ups

- **Waiting state.** When the AIS source is disabled or not yet active,
  `Follow` returns `ArmedWaiting` and own ship stays where it was until the
  first report arrives; the Own ship panel and Vessels row say so.
- **Steering while shadowing.** The Own ship panel greys its helm while
  shadowing, but the map's drag handles and keys still act on the helm;
  the next report overrides them.
- **Map gestures.** "Steer here" / "place own-ship here" right-click
  gestures and a draggable heading vector are own-ship UX slice 2 (#2013).
- **CLI `--own-ship-follow MMSI`.** Pirate mode from the command line
  needs a first-fix wait/timeout policy so a screenshot run does not
  capture the seed before the AIS fix lands; deferred.
