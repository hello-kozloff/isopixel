#!/usr/bin/env bash
# Captures every view scenario (Sample.Character.Sim ViewScenarios) as PNG and prints the occlusion metrics of each.
# Usage: eng/capture-scenarios.sh OUTDIR [extra game args]   (Release build; frame 120 unless --capture-frame is given)
set -euo pipefail
cd "$(dirname "$0")/.."
out="${1:?usage: eng/capture-scenarios.sh OUTDIR [args]}"
shift
mkdir -p "$out"
for name in inside upper behind4 street doorway stairs peek; do
  CONFIG=Release eng/run.sh --scenario "$name" --capture "$out/$name.png" "$@" | grep '^audit'
done
