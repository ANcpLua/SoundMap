#!/bin/bash
set -euo pipefail
source "$(dirname "$0")/env.sh"
cd "$SOUNDMAP_ROOT"
mkdir -p tests/evidence
if lsof -nP -iTCP:5274 -sTCP:LISTEN >/dev/null 2>&1; then echo 'Stop the running app before verify.sh; verification starts its own build at the fixed origin.' >&2; exit 1; fi
(cd src/SoundMap.Web && bun install --frozen-lockfile && bun run build)
dotnet build SoundMap.slnx --no-restore
dotnet tests/SoundMap.Tests/bin/Debug/net11.0/SoundMap.Tests.dll
STARTED_PID=''
cleanup(){ if [[ -n "$STARTED_PID" ]]; then kill "$STARTED_PID" 2>/dev/null || true; wait "$STARTED_PID" 2>/dev/null || true; STARTED_PID=''; fi; }
trap cleanup EXIT
if ! curl -fsS http://127.0.0.1:5274/health >/dev/null 2>&1; then
 (cd src/SoundMap.App && exec "$DOTNET_ROOT/dotnet" bin/Debug/net11.0/SoundMap.App.dll) >tests/evidence/verify-server.log 2>&1 &
 STARTED_PID=$!
 for attempt in {1..50}; do if curl -fsS http://127.0.0.1:5274/health >/dev/null 2>&1; then break; fi; sleep .1; done
fi
node tests/api.mjs
node tests/browser.mjs
node tests/mobile.mjs
node tests/storage-faults.mjs
node tests/adversarial.mjs
node tests/feedback.mjs
cleanup
./scripts/package.sh
node tests/lifecycle.mjs
python3 scripts/coverage-report.py
printf 'Core, real-engine, API and Chromium/WebKit checks completed. Inspect tests/evidence.\n'
