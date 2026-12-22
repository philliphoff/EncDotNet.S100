# EncDotNet.S100.DynamicSources.Position

UI-free own-ship position source abstractions, built-in drivers, and multi-source priority failover for `EncDotNet.S100`.

## Components

- **Contracts (`IPositionSource`, `IPositionSubscription`, `PositionFix`, `HeadingReading`, `PositionConnectionStatus`):**
  Streaming and one-shot (`GetCurrentPositionAsync`) abstractions carrying WGS-84 coordinates, strongly typed kinematics (`Angle`, `Speed`, `Length`), fix quality (`Autonomous`, `Differential`, `RtkFixed`, `Network`, etc.), horizontal/vertical accuracy, HDOP, satellites in use, and dual timestamps (`Timestamp` sensor clock vs `ReceivedAt` host clock).
  `Subscribe` returns the subscription idle: attach its event handlers, then call `Start()`, so no fix is raised before a handler can receive it. `AggregatedPositionProvider` and the default `GetCurrentPositionAsync` do this for you.
- **Built-in NMEA 0183 driver (`NmeaPositionSource`):**
  Reads any `INmeaLineSource` (including a shared `NmeaLineHub`), coalescing `RMC`, `GGA`, `GLL`, `VTG`, `HDT`, `HDG`, `GST`, `ROT`, `GSA`, and `ZDA` sentences into rich `PositionFix` and standalone `HeadingReading` updates.
- **Built-in `gpsd` driver (`GpsdPositionSource`):**
  Cross-platform TCP JSON client speaking `?WATCH={"enable":true,"json":true}` to `gpsd` (default port 2947), decoding `TPV` and `SKY` reports with zero native dependencies.
- **Multi-source aggregator (`AggregatedPositionProvider`):**
  Arbitrates `0..N` prioritized position providers with hybrid standby (`HotStandby` vs `WakeOnFailover`), automatic failover on disconnect/`NoFix`/staleness, failback hysteresis, release cooldown for woken providers, optional heading/ROT supplementation, and freeze-at-last-fix stale reporting when all sources are lost.
