#### Agent guidance

Prefer `--format json`: it's the `check_fleet_risks` MCP result, worst vessel
first. Findings have `s100 route check`'s codes. Info findings are left out and
counted in `summary`.

Routes are matched by the vessel identity inside the file (RTZ `vesselIMO` and
`vesselMMSI`, S-421 vessel information), not its name. Files that match no
vessel are named on stderr; a vessel without one has state `no_voyage`.

Without `--source` each whole route is checked from its departure. With it, a
vessel that is heard is checked from its position at the present time;
`checkedFrom` says which was used. Read `checks` before calling a vessel clear:
it says what was skipped, such as clearance without a draft.

Land, depth contours and charted dangers aren't checked: run `s100 route check`
on the route for those. Exit code 7 means findings at or above `--fail-on`;
treat it as a result, not an error. Results are not for navigation.
