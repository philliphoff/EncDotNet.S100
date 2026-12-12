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
- **"Pirate mode"** (shown as **Start from this vessel**) — own-ship copies
  a live AIS target's position, COG, SOG and dimensions once, then
  dead-reckons on its own: later reports from the target are ignored. It is
  realised *as* helm mode: the copy is one `SetState` correction into the
  same dead-reckoning integrator. Following each report ("Shadow") is
  #2016 in [Own ship without GPS](own-ship-ux.md).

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

The helm holds **ordered** values (own-ship UX design P5). `SetSpeed`
orders a speed, which takes effect at once. `SetCourse`, `NudgeCourse` and
`SteerToward` order a course, and the actual course turns toward it the
shorter way round at the turn rate (`SetTurnRate`, 0.1–30 °/s, default
3 °/s). `SetState` places the vessel, so its course applies at once. `Hold`
orders speed 0 and remembers the last speed; `Resume` restores it, and
ordering any speed ends the hold. `IsHeld` is explicit state, not inferred
from a zero speed.

`OwnShipStatePersistence` saves position, ordered course, the speed to
resume and the turn rate to `ViewerSettings.OwnShipState` when an ordered
value changes, every 30 s while moving, and on shutdown. At launch the
provider is restored **held** there (decision Q2); the Solent seed is used
only on a first run.

Heading is first-class: `OwnShipPosition` carries a nullable
`HeadingDeg`, and `OwnShipSource` publishes it separately rather than
always mirroring COG → heading (the mirror remains the fallback when
heading is null). Without this, pirate-mode hull orientation is wrong for
targets whose heading differs from their course made good.

## Control surfaces

- **Helm panel** (`HelmView` / `HelmViewModel`) — an activity-bar panel,
  visible only while own ship is on (`OwnShipTrackingVisibilitySource`
  bridges the settings flag to tab visibility). Binds to `IOwnShipHelm` /
  `IOwnShipHelmState`; the fields show ordered values, speed in knots, and
  the readout shows the live fix.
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

### Application glue

`PirateModeCoordinator` holds the app-level side effects that don't belong
in the controller:

- **Engage(mmsi)** — persist `OwnShipPositionSource = FollowAisTarget` +
  `OwnShipFollowMmsi`; `controller.Follow`; then turn own ship on through
  the one gate. Copying first keeps the placement from moving own ship to
  the view centre.
- **Disengage()** — `controller.Stop()` and revert the source to
  `Simulated`. Wired to fire automatically when the user turns the
  own-ship overlay off, so the followed (hidden) AIS target can never be
  left invisible with no own-ship drawn in its place.
- **RestoreFromSettings()** — at launch, when own ship is on and the saved
  source is `FollowAisTarget`, `controller.Reattach` hides the vessel again
  without copying it: own ship stays where it was restored, held.

### Entry point

`TakeHelmPickAction` is a pick action on any picked vessel with an MMSI
(the `"ais:{mmsi}"` feature-id convention from
`AisDynamicFeatureSource.FeatureIdForMmsi`), and the Vessels panel's
detail raises `TakeHelmRequested(mmsi)`. The app routes both to
`PirateModeCoordinator.Engage`. The button reads **Start from this
vessel**.

## Known limitations / follow-ups

- **Waiting / error state.** When the AIS source is disabled or not yet
  active, `Follow` returns `ArmedWaiting` and own-ship stays where it was
  until the first fix arrives. There is no explicit "waiting for
  target" indicator yet; a helm-panel status line is a natural follow-up.
- **Map gestures.** "Steer here" / "place own-ship here" right-click
  gestures and a draggable heading vector are own-ship UX slice 2 (#2013).
- **CLI `--own-ship-follow MMSI`.** Pirate mode from the command line
  needs a first-fix wait/timeout policy so a screenshot run does not
  capture the seed before the AIS fix lands; deferred.
