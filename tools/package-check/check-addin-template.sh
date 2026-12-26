#!/usr/bin/env bash
# Checks the s100-addin template (issue #2167) against a folder of freshly
# packed .nupkg files, as an add-in author would use them:
#
#   1. Installs EncDotNet.S100.Addins.Templates into a private template hive.
#   2. For each capability (ais, position, sonar, alerts, fleet), creates a project, builds
#      it with warnings as errors against the feed plus nuget.org, and checks
#      the addin.json the build wrote: the identity and the capability.
#   3. Starts each add-in with --port 0, waits for its READY line, and
#      checks it exits when its input closes.
#   4. Publishes the AIS add-in with -p:AddinPack=true, rebuilds it from
#      clean and publishes it again, and checks that the add-in folder is the
#      same, so that SoundCharts doesn't ask for a new review.
#
# Usage: tools/package-check/check-addin-template.sh <feed-dir> <version>
#   e.g. dotnet pack EncDotNet.S100.slnx -c Release -o nupkgs -p:Version=0.0.0-dev
#        tools/package-check/check-addin-template.sh nupkgs 0.0.0-dev
set -euo pipefail

if [ $# -ne 2 ]; then
    echo "usage: $0 <feed-dir> <version>" >&2
    exit 2
fi

FEED="$(cd "$1" && pwd)"
VERSION="$2"
TEMPLATE="$FEED/EncDotNet.S100.Addins.Templates.$VERSION.nupkg"
if [ ! -f "$TEMPLATE" ]; then
    echo "::error::$TEMPLATE isn't in the feed."
    exit 1
fi

# Outside the repository, so none of its Directory.Build.* or
# Directory.Packages.props apply.
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
hive="$work/hive"
cat > "$work/nuget.config" <<NUGET
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="local" value="$FEED" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="local">
      <package pattern="EncDotNet.S100" />
      <package pattern="EncDotNet.S100.*" />
    </packageSource>
    <packageSource key="nuget.org">
      <package pattern="*" />
    </packageSource>
  </packageSourceMapping>
</configuration>
NUGET
export NUGET_PACKAGES="$work/packages"

run() {
    local log="$work/last.log"
    if ! "$@" >"$log" 2>&1; then
        cat "$log"
        echo "::error::Failed: $*"
        exit 1
    fi
}

run dotnet new install "$TEMPLATE" --debug:custom-hive "$hive"

for capability in ais position sonar alerts fleet; do
    name="Harbour${capability^}"
    id="example.harbour-$capability"
    dir="$work/$name"
    run dotnet new s100-addin -n "$name" -o "$dir" --capability "$capability" \
        --addin-id "$id" --publisher "Example Marine" --debug:custom-hive "$hive"
    run dotnet build "$dir" -c Release -warnaserror

    manifest="$dir/bin/Release/net10.0/addin.json"
    if [ ! -f "$manifest" ]; then
        echo "::error::The $capability add-in's build didn't write addin.json."
        exit 1
    fi
    expectations=("\"id\": \"$id\"" "\"$capability.provider.v1\"" '"publisher": "Example Marine"' "\"$name.dll\"")
    if [ "$capability" = alerts ]; then
        # The alerts add-in reads own ship and the depths, so it declares them.
        expectations+=('"host.ownship.v1"' '"host.environment.v1"')
    fi
    for expected in "${expectations[@]}"; do
        if ! grep -qF "$expected" "$manifest"; then
            cat "$manifest"
            echo "::error::The $capability add-in's addin.json doesn't have $expected."
            exit 1
        fi
    done

    if ! grep -qF -- "--allow-addin $id" "$dir/Properties/launchSettings.json"; then
        echo "::error::The $capability add-in's SoundCharts launch profile doesn't allow $id."
        exit 1
    fi

    # The add-in prints READY once it listens, and exits when its input closes.
    coproc ADDIN { exec dotnet "$dir/bin/Release/net10.0/$name.dll" --port 0 2>/dev/null; }
    addin_pid=$ADDIN_PID
    ready=""
    read -t 60 -r ready <&"${ADDIN[0]}" || true
    exec {ADDIN[1]}>&-
    if ! timeout 30 tail --pid="$addin_pid" -f /dev/null; then
        kill "$addin_pid" 2>/dev/null || true
        echo "::error::The $capability add-in didn't exit when its input closed."
        exit 1
    fi
    if [[ "$ready" != READY\ http://* ]]; then
        echo "::error::The $capability add-in didn't print READY: '$ready'."
        exit 1
    fi
    echo "$capability: built, addin.json checked, $ready"
done

# A rebuild of unchanged sources publishes the same files.
dir="$work/HarbourAis"
folder="$dir/bin/addin/any/example.harbour-ais"
hash_folder() { (cd "$folder" && find . -type f | LC_ALL=C sort | xargs sha256sum | sha256sum); }
run dotnet publish "$dir" -c Release -p:AddinPack=true -p:AddinPackZip=true
first="$(hash_folder)"
if [ ! -f "$folder/addin.json" ] || [ ! -f "$dir/bin/addin/example.harbour-ais-0.1.0-any.zip" ]; then
    echo "::error::dotnet publish -p:AddinPack=true didn't write the add-in folder and zip."
    exit 1
fi
rm -rf "$dir/bin/Release" "$dir/obj/Release"
run dotnet publish "$dir" -c Release -p:AddinPack=true
second="$(hash_folder)"
if [ "$first" != "$second" ]; then
    echo "::error::Publishing the unchanged add-in again changed its files, and so its fingerprint."
    exit 1
fi
echo "AddinPack: the add-in folder is the same after a clean rebuild."
