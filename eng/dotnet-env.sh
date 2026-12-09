#!/usr/bin/env bash
# Locates the .NET SDK: PATH first, then the per-user install from dotnet-install.sh (~/.dotnet).
if command -v dotnet >/dev/null 2>&1; then
  DOTNET="dotnet"
elif [[ -x "$HOME/.dotnet/dotnet" ]]; then
  export DOTNET_ROOT="$HOME/.dotnet"
  DOTNET="$DOTNET_ROOT/dotnet"
else
  echo "error: .NET SDK not found. Install the version in global.json (https://dot.net/v1/dotnet-install.sh)." >&2
  exit 1
fi
export DOTNET DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
