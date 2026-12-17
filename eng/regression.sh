#!/usr/bin/env bash
# Regression gate (docs/plans/E0-engine-sample-split.md, section 4): runs the build, the tour, the scenario captures and
# the smoke runs, and diffs them against $BASELINE (default docs/milestones/vis-baseline/). Prints PASS or the first difference; exits 1 on failure.
# Usage: eng/regression.sh [--quick]   (quick: build, tour, scenarios). Logs stay in a temporary directory (named in the output) for the timing comparison.
# Needs the display awake (vsync) and a window; never run two at once.
set -uo pipefail
cd "$(dirname "$0")/.."

quick=false
[[ "${1:-}" == "--quick" ]] && quick=true
base="${BASELINE:-docs/milestones/vis-baseline}"
min_tests="${MIN_TESTS:-272}"
out="$(mktemp -d "${TMPDIR:-/tmp}/isopixel-regression.XXXXXX")"

fail() {
  echo "FAIL: $1"
  [[ $# -gt 1 ]] && printf '%s\n' "${@:2}"
  echo "logs: $out"
  exit 1
}

# 1. Build, text rules, tests.
./build.sh </dev/null >"$out/build.log" 2>&1 || fail "./build.sh failed" "$(tail -n 20 "$out/build.log")"
total="$(sed -n 's/^ *total: \([0-9]*\)$/\1/p' "$out/build.log" | tail -n 1)"
failed="$(sed -n 's/^ *failed: \([0-9]*\)$/\1/p' "$out/build.log" | tail -n 1)"
[[ -n "$total" && "$total" -ge "$min_tests" ]] || fail "test count ${total:-?}, expected at least $min_tests"
[[ "$failed" == "0" ]] || fail "${failed:-?} tests failed"

# 2. Tour, twice: tour and motion lines byte-identical to the baseline.
/usr/bin/grep -E '^(tour|motion):' "$base/tour.log" | tail -n 2 >"$out/tour.expected"
for run in 1 2; do
  CONFIG=Release eng/run.sh --tour </dev/null >"$out/tour$run.log" 2>&1 || fail "tour run $run exited non-zero" "$(tail -n 5 "$out/tour$run.log")"
  /usr/bin/grep -E '^(tour|motion):' "$out/tour$run.log" >"$out/tour$run.actual"
  d="$(diff "$out/tour.expected" "$out/tour$run.actual")" || fail "tour run $run differs from the baseline" "$d"
done

# 3. Scenario captures: audit lines and PNG hashes.
eng/capture-scenarios.sh "$out/captures" </dev/null >"$out/scenarios.log" 2>&1 || fail "capture-scenarios.sh failed" "$(tail -n 5 "$out/scenarios.log")"
d="$(diff <(/usr/bin/grep '^audit' "$base/scenarios.log") <(/usr/bin/grep '^audit' "$out/scenarios.log"))" || fail "audit lines differ" "$d"
d="$(diff "$base/captures.sha256" <(cd "$out/captures" && shasum -a 256 ./*.png | sed 's| \./| |'))" || fail "capture hashes differ" "$d"

# 4. Smoke runs: validation clean and steady allocations equal to the baseline (Debug: validation only).
# Bytes and the number of allocating frames; which frames and the window length vary with timing.
strip='s/ over [0-9]* frames//; s/ (first:.*//'
smoke() { # name, config, check allocations (true/false), args...
  local name="$1" config="$2" allocs="$3"
  shift 3
  CONFIG="$config" eng/run.sh "$@" </dev/null >"$out/$name.log" 2>&1 || fail "smoke $name exited non-zero" "$(tail -n 5 "$out/$name.log")"
  local line
  line="$(/usr/bin/grep '^validation:' "$out/$name.log")"
  [[ "$line" == *"errors 0, warnings 0" ]] || fail "smoke $name: $line"
  if $allocs; then
    d="$(diff <(/usr/bin/grep '^steady-state allocations:' "$base/$name.log" | sed "$strip") \
              <(/usr/bin/grep '^steady-state allocations:' "$out/$name.log" | sed "$strip"))" || fail "smoke $name allocations differ" "$d"
  fi
}

if ! $quick; then
  smoke smoke-relTownWalk Release true --smoke-frames 900 --town --walk --validation
  smoke smoke-rel Release true --smoke-frames 600 --smoke-resize --validation
  smoke smoke-relFly Release true --smoke-frames 900 --fly --no-validation
  smoke smoke-debug Debug false --smoke-frames 600 --smoke-resize --validation
fi

echo "PASS (logs: $out)"
