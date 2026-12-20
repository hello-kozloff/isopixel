#!/usr/bin/env bash
# Client of the engine's debug probe (ADR 0012, docs/engine/runtime/probe.md). Builds tools/Isopixel.Probe when its sources changed (build
# output goes to stderr, so stdout stays clean for "mcp"), then runs it:
#   eng/probe.sh call help | eng/probe.sh stats | eng/probe.sh world.tile x=20 y=39 | eng/probe.sh shot --ui | eng/probe.sh mcp
# The game must run with --probe (eng/run.sh --town --probe) or be started by "eng/probe.sh launch [args]".
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
source "$root/eng/dotnet-env.sh"

project="$root/tools/Isopixel.Probe"
bin="$project/bin/Release/net10.0/isopixel-probe"
if [[ ! -x "$bin" ]] || [[ -n "$(find "$project" -path "$project/bin" -prune -o -path "$project/obj" -prune -o \( -name '*.cs' -o -name '*.csproj' \) -newer "$bin" -print -quit)" ]]; then
  "$DOTNET" build "$project/Isopixel.Probe.csproj" -c Release --nologo -v quiet >&2
fi
export ISOPIXEL_ROOT="$root"
exec "$bin" "$@"
