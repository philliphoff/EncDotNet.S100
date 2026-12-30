# EncDotNet.S100.Addins.Templates

`dotnet new` templates for EncDotNet.S100 out-of-process add-ins.

## Install

```bash
dotnet new install EncDotNet.S100.Addins.Templates
```

## Create an add-in

```bash
dotnet new s100-addin -n HarbourAis --capability ais --addin-id example.harbour-ais --publisher "Example Marine"
cd HarbourAis
dotnet build
```

The project serves one capability with a synthetic source to replace. The
`alerts` project reads own ship and the charted depths from SoundCharts, and
raises an alarm in shallow water. The
build writes `addin.json` beside the program, from the project's identity and
the add-in's capabilities and options.

| Option | Values | Default |
|---|---|---|
| `--capability` | `ais`, `position`, `sonar`, `alerts`, `fleet` or `routes` | `ais` |
| `--addin-id` | The add-in's identifier: ASCII letters, digits, `.`, `-` and `_` | The project name in lower case |
| `--publisher` | Who publishes the add-in, as SoundCharts shows it | `Example` |

`Properties/launchSettings.json` has two launch profiles. **Remote endpoint**
runs the add-in with `--port 0`, to add its address in SoundCharts while you
debug it. **SoundCharts** starts the program that `SOUNDCHARTS_PATH` names
with `--addin-dir` set to the build output and `--allow-addin` set to the
add-in's id.

To publish a folder to copy into SoundCharts' add-ins folder:

```bash
dotnet publish -c Release -p:AddinPack=true
```

For the rest, see [Create an add-in](../../docs/create-an-addin.md).

## Versions

The template's projects reference the add-in SDK packages of the same
version as the template package. It's released with the repository's other
packages.
