#### Agent guidance

Use this as the low-cost discovery step before rendering or querying an
unfamiliar dataset. It reports the detected specification, declared and
supported editions, headless-render capability, display modes, and indexed UTC
time steps where available. The command is human-readable only.

For S-101, the **Drawn with** row names the bundled catalogue edition that
draws the chart, e.g. `S-101 2.1.0 (converted from 2.0.0)` or
`S-101 2.0.0 (made for 2.1.0)`. Pass the same `--catalogue-version` as a later
`render` to see what it will use.
