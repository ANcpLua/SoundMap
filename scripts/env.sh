#!/bin/bash
SOUNDMAP_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
export DOTNET_ROOT="$SOUNDMAP_ROOT/.tools/dotnet"
export DOTNET_ROOT_ARM64="$DOTNET_ROOT"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1
export PATH="$DOTNET_ROOT:$SOUNDMAP_ROOT/.tools/node/bin:$SOUNDMAP_ROOT/.tools/espeak/bin:$SOUNDMAP_ROOT/.tools/bun/bun-darwin-aarch64:/opt/homebrew/bin:$PATH"

if [[ -x "$SOUNDMAP_ROOT/.tools/espeak/bin/espeak-ng" ]]; then export SOUNDMAP_ESPEAK="$SOUNDMAP_ROOT/.tools/espeak/bin/espeak-ng"; fi
