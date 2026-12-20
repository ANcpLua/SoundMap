#!/bin/bash
set -euo pipefail
source "$(dirname "$0")/env.sh"
cd "$SOUNDMAP_ROOT"
(cd src/SoundMap.Web && bun install --frozen-lockfile && bun run build)
PACKAGE="$SOUNDMAP_ROOT/artifacts/SoundMap-0.1.2-osx-arm64"
mkdir -p "$PACKAGE"
dotnet publish src/SoundMap.App -c Release -r osx-arm64 --self-contained true -o "$PACKAGE/app" -p:PublishSingleFile=false -p:RestoreLockedMode=true
cp README.md THIRD-PARTY-NOTICES.md LICENSE "$PACKAGE/"
cp -R data/sources "$PACKAGE/"
[ -d tests/evidence ] && cp -R tests/evidence "$PACKAGE/" || true
mkdir -p "$PACKAGE/licenses"
cp src/SoundMap.Web/node_modules/react/LICENSE "$PACKAGE/licenses/React-MIT.txt"
cp src/SoundMap.Web/node_modules/react-dom/LICENSE "$PACKAGE/licenses/ReactDOM-MIT.txt"
cat > "$PACKAGE/Launch.command" <<'LAUNCH'
#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
if lsof -nP -iTCP:5274 -sTCP:LISTEN >/dev/null 2>&1; then echo 'SoundMap: http://127.0.0.1:5274 is occupied. Stop the other process; no origin is changed automatically.' >&2; exit 1; fi
if [[ ! -x /opt/homebrew/bin/espeak-ng ]]; then echo 'Install external eSpeak NG 1.52.0: brew install espeak-ng. Explorers and saved results will still open.' >&2; fi
(sleep 2; open http://127.0.0.1:5274) &
cd app
exec ./SoundMap.App
LAUNCH
chmod +x "$PACKAGE/Launch.command"
(cd "$PACKAGE/app" && shasum -a 256 SoundMap.App > ../APP-SHA256.txt)
tar -czf "$SOUNDMAP_ROOT/artifacts/SoundMap-0.1.2-osx-arm64.tar.gz" -C "$SOUNDMAP_ROOT/artifacts" SoundMap-0.1.2-osx-arm64
printf 'Package: %s\nLaunch: %s/Launch.command\n' "$PACKAGE" "$PACKAGE"
