#!/bin/bash
set -euo pipefail
source "$(dirname "$0")/env.sh"
cd "$SOUNDMAP_ROOT"
if lsof -nP -iTCP:5274 -sTCP:LISTEN >/dev/null 2>&1; then
 echo 'SoundMap: http://127.0.0.1:5274 is occupied. Stop the existing process and retry. No automatic origin change; export/import saved data before a deliberate change.' >&2
 exit 1
fi
(cd src/SoundMap.Web && bun run build)
dotnet build src/SoundMap.App --no-restore
exec dotnet run --no-build --project src/SoundMap.App
