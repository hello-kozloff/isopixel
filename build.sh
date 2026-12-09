#!/usr/bin/env bash
# CI-style build: text rules, restore (locked in CI), build with warnings as errors, headless tests.
# Usage: ./build.sh            (Release)
#        CONFIG=Debug ./build.sh
set -euo pipefail
cd "$(dirname "$0")"
source eng/dotnet-env.sh

CONFIG="${CONFIG:-Release}"

echo "== text rules"
eng/check-text.sh

echo "== restore"
if [[ "${CI:-}" == "true" ]]; then
  "$DOTNET" restore Isopixel.slnx --locked-mode
else
  "$DOTNET" restore Isopixel.slnx
fi

echo "== build ($CONFIG)"
"$DOTNET" build Isopixel.slnx -c "$CONFIG" --no-restore

echo "== format (whitespace)"
"$DOTNET" format whitespace Isopixel.slnx --verify-no-changes

echo "== test"
"$DOTNET" test --solution Isopixel.slnx -c "$CONFIG" --no-build
