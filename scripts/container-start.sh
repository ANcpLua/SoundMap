#!/bin/sh
set -eu
# Railway mounts volumes as root. Prepare only the inbox directory, then drop privileges.
if [ "$(id -u)" = 0 ]; then
    if [ -n "${SOUNDMAP_FEEDBACK_PATH:-}" ]; then
        mkdir -p "$SOUNDMAP_FEEDBACK_PATH"
        chown 10001:10001 "$SOUNDMAP_FEEDBACK_PATH"
        chmod 700 "$SOUNDMAP_FEEDBACK_PATH"
    fi
    exec setpriv --reuid=10001 --regid=10001 --clear-groups /app/SoundMap.App
fi
exec /app/SoundMap.App
