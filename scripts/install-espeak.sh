#!/bin/bash
set -euo pipefail
source "$(dirname "$0")/env.sh"
cd "$SOUNDMAP_ROOT"
command -v cmake >/dev/null || { command -v brew >/dev/null && HOMEBREW_NO_AUTO_UPDATE=1 brew install cmake; }
mkdir -p .tools/espeak-source
curl -fL --retry 3 https://github.com/espeak-ng/espeak-ng/archive/refs/tags/1.52.0.tar.gz -o .tools/espeak-source.tar.gz
echo 'bb4338102ff3b49a81423da8a1a158b420124b055b60fa76cfb4b18677130a23  .tools/espeak-source.tar.gz' | shasum -a 256 -c -
tar -xzf .tools/espeak-source.tar.gz -C .tools/espeak-source --strip-components=1
cmake -S .tools/espeak-source -B .tools/espeak-build -DCMAKE_BUILD_TYPE=Release -DCMAKE_INSTALL_PREFIX="$SOUNDMAP_ROOT/.tools/espeak" -DUSE_LIBPCAUDIO=OFF -DUSE_LIBSONIC=OFF -DUSE_MBROLA=OFF -DUSE_ASYNC=OFF
cmake --build .tools/espeak-build --parallel 4
cmake --install .tools/espeak-build
"$SOUNDMAP_ROOT/.tools/espeak/bin/espeak-ng" --version
