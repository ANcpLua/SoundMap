#!/bin/bash
set -euo pipefail
source "$(dirname "$0")/env.sh"
cd "$SOUNDMAP_ROOT"
if [[ "$(uname -s)" != Darwin || "$(uname -m)" != arm64 ]]; then echo 'SoundMap v0.1 targets macOS arm64.' >&2; exit 1; fi
if [[ ! -x "$DOTNET_ROOT/dotnet" ]]; then
 mkdir -p "$DOTNET_ROOT"
 SDK_ARCHIVE="$(mktemp -t soundmap-sdk).tar.gz"
 trap 'rm -f "$SDK_ARCHIVE"' EXIT
 curl -fL --retry 3 'https://builds.dotnet.microsoft.com/dotnet/Sdk/11.0.100-rc.1.26425.128/dotnet-sdk-11.0.100-rc.1.26425.128-osx-arm64.tar.gz' -o "$SDK_ARCHIVE"
 echo "969b6f38a0ebe853dd632dc9ef07dd0690cc96bfe51d6379d09d7a405f471602ab5e5e09c505f937836fa9ee9717a0807a8c828599c87865528fd952c8c6958b  $SDK_ARCHIVE" | shasum -a 512 -c -
 tar -xzf "$SDK_ARCHIVE" -C "$DOTNET_ROOT"
fi
[[ "$(dotnet --version)" == '11.0.100-rc.1.26425.128' ]] || { echo 'Pinned .NET SDK mismatch.' >&2; exit 1; }
if ! command -v node >/dev/null || [[ "$(node --version)" != 'v24.18.0' ]]; then
 mkdir -p .tools/node
 curl -fL --retry 3 https://nodejs.org/dist/v24.18.0/node-v24.18.0-darwin-arm64.tar.gz -o .tools/node.tar.gz
 echo 'e1a97e14c99c803e96c7339403282ea05a499c32f8d83defe9ef5ec66f979ed1  .tools/node.tar.gz' | shasum -a 256 -c -
 tar -xzf .tools/node.tar.gz -C .tools/node --strip-components=1
fi
if ! command -v bun >/dev/null || [[ "$(bun --version)" != '1.4.0' ]]; then
 mkdir -p .tools/bun
 curl -fL --retry 3 https://github.com/oven-sh/bun/releases/download/bun-v1.4.0/bun-darwin-aarch64.zip -o .tools/bun.zip
 unzip -o .tools/bun.zip -d .tools/bun
 export PATH="$SOUNDMAP_ROOT/.tools/bun/bun-darwin-aarch64:$PATH"
fi
if ! command -v espeak-ng >/dev/null || ! espeak-ng --version | head -1 | /usr/bin/grep -q '1.52.0'; then
 ./scripts/install-espeak.sh
 source scripts/env.sh
fi
espeak-ng --version | head -1 | tee .tools/espeak-version.txt
(cd src/SoundMap.Web && bun install --frozen-lockfile && bunx playwright install chromium webkit && bun run build)
dotnet restore SoundMap.slnx --locked-mode
dotnet build SoundMap.slnx --no-restore
printf 'Setup complete. Launch with ./scripts/dev.sh at http://127.0.0.1:5274\n'
