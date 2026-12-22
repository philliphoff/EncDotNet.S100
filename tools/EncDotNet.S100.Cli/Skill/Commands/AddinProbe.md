#### Agent guidance

Standard output holds only the messages, one compact protobuf-JSON object a
line, with the protocol's camelCase field names (`positions`, `staticData`,
`fixes`, `pings`, `status`); 64-bit integers such as `timestampUnixMs` are
strings. Standard error holds the add-in's id, version and capability, and the
capability's description. The first message is often a `status` object.

`--count` counts messages, not vessels or fixes. Options are sent as given,
without the defaults or secrets SoundCharts would fill in, so pass any
required option with `--option`. A folder target starts the add-in's
program; an address target must be on this computer or use `https`.
