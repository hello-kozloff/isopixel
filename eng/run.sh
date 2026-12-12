#!/usr/bin/env bash
# Builds and runs the client. Extra arguments go to the game, e.g. eng/run.sh --smoke-frames 600 --validation
set -euo pipefail
cd "$(dirname "$0")/.."
source eng/dotnet-env.sh

CONFIG="${CONFIG:-Debug}"
if [[ "$(uname -s)" == "Darwin" ]]; then
  # Homebrew's Vulkan layer manifests name their dylibs without a path; dyld must be able to find them.
  export DYLD_FALLBACK_LIBRARY_PATH="/opt/homebrew/lib:/usr/local/lib:/usr/lib"
fi

"$DOTNET" build samples/Sample.Character/Sample.Character/Sample.Character.csproj -c "$CONFIG" --nologo -v quiet
exec "samples/Sample.Character/Sample.Character/bin/$CONFIG/net10.0/Sample.Character" "$@"
