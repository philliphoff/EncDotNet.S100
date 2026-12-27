#### Agent guidance

Prefer `--format json`: it's the `get_fleet_status` MCP result. Every vessel of
the file is listed; `presence` is `unheard` for one that wasn't heard while
listening, which doesn't mean it isn't transmitting. Raise `--wait` before
concluding that: a vessel at anchor reports every 3 minutes, and satellite and
shore coverage have gaps.

Each run starts afresh, so nothing is `silent` unless it stopped while
listening. For a status that builds up over time, run `s100 mcp serve --fleet`.

Online feeds are asked for the fleet's MMSIs only, so a vessel with only an IMO
number stays `unbound` there. A receiver or recording
(`ais.aisstream:NmeaInput=...`) binds it from its static data. A recording is
replayed as if received now.

Keys come from the environment variables `s100 sources` lists. A missing vessel
isn't an error: the exit code is 0.

Pass `--compliance --charts <path>` (or `--dataset` / `-d`) to also evaluate
active chart-driven compliance violations (TSS lanes, separation zones, speed
limits, restricted areas, MPAs, S-124 warnings) for the fleet against loaded
S-101/S-122/S-124 datasets. With `--format json`, violations appear under the
`compliance` key using the same shape as `get_compliance_violations`.
