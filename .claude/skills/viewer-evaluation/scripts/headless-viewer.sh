#!/usr/bin/env bash
# Runs the viewer on a virtual X display (Xvfb) with its MCP server, for an
# agent to drive in a Linux container or CI. See ../SKILL.md, "Headless on
# Linux".
#
#   headless-viewer.sh start [WORKDIR] [-- VIEWER ARGS...]   prints the MCP URL
#   headless-viewer.sh stop  [WORKDIR]
#
# WORKDIR (default ${TMPDIR:-/tmp}/s100-eval) holds the isolated data dir,
# mcp.url, viewer.log and the pids. Environment:
#   S100_EVAL_DISPLAY  X display to use (default :99)
#   S100_EVAL_SCREEN   virtual screen, WxHxDepth (default 1600x1000x24)
#   S100_VIEWER_BIN    viewer binary (default: the Release build in this repo)
set -euo pipefail

cmd=${1:-}
shift || true
workdir=${TMPDIR:-/tmp}/s100-eval
if [[ $# -gt 0 && $1 != -- ]]; then workdir=$1; shift; fi
[[ ${1:-} == -- ]] && shift
display=${S100_EVAL_DISPLAY:-:99}
screen=${S100_EVAL_SCREEN:-1600x1000x24}
repo=$(cd "$(dirname "$0")/../../../.." && pwd)
bin=${S100_VIEWER_BIN:-$repo/src/EncDotNet.S100.Viewer/bin/Release/net10.0/linux-x64/SoundCharts}

case $cmd in
start)
  [[ -x $bin ]] || { echo "No viewer at $bin; run: dotnet build -c Release src/EncDotNet.S100.Viewer" >&2; exit 1; }
  command -v Xvfb >/dev/null || { echo "Xvfb is not installed (apt-get install -y xvfb)" >&2; exit 1; }
  mkdir -p "$workdir"
  rm -f "$workdir/mcp.url" "$workdir/pids"
  if ! xdpyinfo -display "$display" >/dev/null 2>&1 && ! pgrep -f "Xvfb $display" >/dev/null; then
    setsid nohup Xvfb "$display" -screen 0 "$screen" >"$workdir/xvfb.log" 2>&1 &
    sleep 1
    # setsid may fork, so $! isn't the process to stop later: look it up.
    pgrep -f "^Xvfb $display " >>"$workdir/pids" || true
  fi
  # A window manager makes maximize and full screen behave as on a desktop;
  # without one the window keeps its size.
  if command -v openbox >/dev/null && ! pgrep -x openbox >/dev/null; then
    DISPLAY=$display setsid nohup openbox >"$workdir/openbox.log" 2>&1 &
    sleep 0.5
    pgrep -nx openbox >>"$workdir/pids" || true
  fi
  DISPLAY=$display setsid nohup "$bin" --data-dir "$workdir/data" --mcp --mcp-test-hooks \
    --mcp-port-file "$workdir/mcp.url" "$@" >"$workdir/viewer.log" 2>&1 &
  for _ in $(seq 90); do [[ -s $workdir/mcp.url ]] && break; sleep 1; done
  [[ -s $workdir/mcp.url ]] || { echo "The viewer didn't start; see $workdir/viewer.log" >&2; exit 1; }
  pgrep -f -- "--data-dir $workdir/data" >>"$workdir/pids" || true
  # The server listens before the window is up; wait until the UI answers.
  for _ in $(seq 60); do
    python3 "$(dirname "$0")/mcp_call.py" "$(cat "$workdir/mcp.url")" list_panels 2>/dev/null \
      | grep -q '"panels"' && break
    sleep 1
  done
  echo "DISPLAY=$display"
  echo "$(cat "$workdir/mcp.url")"
  ;;
stop)
  if [[ -f $workdir/pids ]]; then
    xargs -r kill -9 <"$workdir/pids" 2>/dev/null || true
    for _ in $(seq 20); do
      alive=0
      while read -r pid; do kill -0 "$pid" 2>/dev/null && alive=1; done <"$workdir/pids"
      [[ $alive == 0 ]] && break
      sleep 0.25
    done
  fi
  rm -f "$workdir/pids" "$workdir/mcp.url"
  ;;
*)
  sed -n '2,15p' "$0" >&2
  exit 2
  ;;
esac
