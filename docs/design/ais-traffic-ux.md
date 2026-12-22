# AIS inputs, vessels and close approaches in SoundCharts

Status: in progress. Builds on [AIS tracking and add-ins](ais-tracking-and-addins.md).

SoundCharts draws one AIS layer, fused from several inputs. This note records
how the user manages the inputs, reads the traffic, and is alerted to close
approaches, and which types the parts share.

## Decisions

1. **Input** is the word for a receiver, service, endpoint or add-in that
   feeds the layer. Inputs are managed in Library › Live feeds › AIS targets.
   Their order is their priority; priority numbers aren't shown.
2. **Alerts work with a simulated own ship.** Every place that shows a
   prediction says when own ship is simulated.
3. **Limits** are a preset or custom, and never switch by themselves. An alert
   clears beyond 1.3 times the distance or 1.2 times the time. The distance is
   also the limit for crossing ahead.

   | Preset | Distance | Time |
   |---|---|---|
   | Harbour | 0.2 NM | 6 min |
   | Standard (default) | 0.5 NM | 15 min |
   | Coastal | 1.0 NM | 20 min |

   Changing a number selects Custom, which is kept when a preset is chosen.
4. **Remote endpoints need https**, except on this computer (`localhost`,
   `127.0.0.1`, `[::1]`). `AddinChannelFactory` enforces it, so no caller can
   skip it, and there is no option to ignore certificate errors. NMEA 0183 over
   the boat's network has no encrypted form and stays allowed.
5. **Geometry, not rules.** Text says "Crossing from starboard", never
   "give way" or "stand on": AIS doesn't carry enough to say which rule applies.
6. **One list of alerts.** `ITrafficAlertService` owns it. Closing the toast
   isn't acknowledging. An acknowledged alert is quiet until it clears, and is
   new again if the predicted distance halves. A mute lasts 30 minutes, 1 hour
   or 2 hours. Both stay counted and drawn, and neither survives a restart.
7. **Nothing found isn't silence.** The TRAFFIC cell says "None within limits"
   while watching and why not when it isn't.
8. **Vessels at anchor, moored or stopped** don't alert unless asked for. The
   vessel own ship is following and the boat's own transponder never do.
9. **Route traffic is live**, separate from the route check: it's never a
   finding, never changes the verdict and shows no toast. Own ship is on a route
   when it's within the leg's cross-track limit, or 0.25 NM where none is set.
10. **Course vectors** are off, 6, 12 or 30 minutes (default 6). They have no
    maximum length: a vector cut short would show the wrong time.
11. **No sound** until own ship has a real position source.

When add-ins may run, the consent prompt, the scope of their secrets and
signing are [a separate decision](https://github.com/philliphoff/EncDotNet.S100/issues/1999).

## Alert states

`TrafficAlertService` reads the layer's active alerts once a second and adds
the user's responses. Its choices where the decisions leave room:

- **Closer than acknowledged.** The predicted distance must stay at or below
  half the smallest distance acknowledged for 5 seconds. Once an alert is
  acknowledged at 0.05 NM or less it can't become new again: AIS positions
  aren't good enough to halve that.
- **Cleared or silent.** An alert that ends while its vessel is still heard has
  cleared. If the tracker has lost or forgotten the vessel, the alert stays,
  marked as lost, with its last prediction. It goes when it's acknowledged, or
  3 minutes after the predicted closest approach. If the vessel is heard again
  first, the alert carries on.
- **Nothing to measure from.** Removing the layer, turning own ship off or
  turning alerts off drops the alerts and acknowledgements. Mutes run on until
  they end.

## Watch area

Inputs are asked for the area in view. While own ship is on, and
alerts are enabled or a route is active, they're also asked for the water
around own ship, so panning away stops neither the watch nor Traffic ahead.

- The box reaches 27.5 NM each way: the 25 NM of
  `EncounterThresholds.BroadPhaseRange`, and 2.5 NM that own ship can move
  before the box is centred on it again.
- The two areas stay separate. `AisSubscriptionRequest.Areas` takes several
  boxes, and splits one that crosses the antimeridian.
- When the view is too wide or the layer is hidden, only the watch area is
  requested. The layer's run state is then `SourceRunState.WatchOnly`, shown as
  "Around own ship only".

`ISourceWatchArea` is the seam: an attachment made by a source's
`ISourceHostExtension` implements it, and `HostedSourceActivator` adds its
areas to the view's. The activator knows nothing about own ship or alerts.

## Shared types

| Type | Role |
|---|---|
| `AisConnectionStatus`, `IAisSubscription.ConnectionStatus` | What an input's connection is doing, its last error and next try |
| `AggregatedAisFeatureSource.ProviderStatuses` | Connection, rate over 60 seconds and last arrival of each input |
| `AisTargetAttributes` | The attributes each target carries |
| `AisTrafficOptions` | Limits, whether stationary vessels alert, vector and track length; changed live |
| `VesselTrafficSettings`, `VesselTrafficState` | The user's choices, saved, with a change event |
| `AisLayerSession` | The loaded layer, kept on those choices |
| `SelectedVessel` | The vessel selected in the Vessels panel |
| `IAisInputMonitor` | How many inputs receive and which one fails |
| `ITrafficAlertService` | The alerts, the user's responses and whether anything is watched |
| `ISourceWatchArea` | Areas a live source needs besides the one in view |

`isDangerous` follows `EncounterAlertTracker`: an approach must last 5 seconds
to alert and be outside the clearing limits for 5 seconds to clear, so it
doesn't flicker as reports jitter.
