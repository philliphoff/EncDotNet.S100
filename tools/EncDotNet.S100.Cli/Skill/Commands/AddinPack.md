#### Agent guidance

Needs the .NET SDK on the path (or `DOTNET_HOST_PATH`). The project must
reference `EncDotNet.S100.Addins.Sdk` and set `AddinId`; otherwise it exits
with `2` before building. `dotnet publish` output passes through; the last
lines of standard output give the add-in folder and, with `--zip`, the zip.
Validate the folder afterwards with `s100 addin validate`.
