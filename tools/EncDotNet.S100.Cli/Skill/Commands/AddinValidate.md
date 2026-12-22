#### Agent guidance

Run it after building an add-in, before installing it. The folder may be an
add-in's own folder (with `addin.json`, such as `bin/Debug/net10.0` after a
build) or a folder of add-in folders. It runs each add-in's program, so only
validate add-ins the user trusts.

Errors are what SoundCharts refuses: an unreadable `addin.json`, an add-in
that doesn't start or answer, reports another id, offers a capability or
secret option `addin.json` doesn't declare, or reports different host services
(`hostServices`). s100 serves an add-in no host services, only `HostInfo`,
which reports each as not in this host. Warnings are other differences
between `addin.json` and the add-in's own manifest (version, name,
description, capabilities, option kinds); they usually mean `addin.json` is
stale and the project should be built again.

With `--format json`, standard output is one object: `valid`, and `addins`,
each with `manifestPath`, `id`, `version`, `valid`, `fingerprint` (what
SoundCharts shows for review; any file change alters it), `health`,
`capabilities`, `hostServices` (what the add-in reads from the host, such as
`host.ownship.v1`), `errors` and `warnings`.
