#!/bin/sh
# Installs the pinned Piper neural voice engine for local use into .tools/piper (gitignored):
# a Python venv with piper-tts 1.8.0 and the SHA-256-pinned voice files used by src/SoundMap.Engine/PiperEngine.cs.
# The Linux container uses the native piper 2023.11.14-2 release instead (see Dockerfile); both accept the same arguments.
set -eu
root="$(cd "$(dirname "$0")/.." && pwd)"
tools="$root/.tools/piper"
mkdir -p "$tools/voices"
if [ ! -x "$tools/venv/bin/piper" ]; then
    python3 -m venv "$tools/venv"
    "$tools/venv/bin/pip" install --quiet "piper-tts==1.8.0"
fi
sha() { if command -v sha256sum >/dev/null 2>&1; then sha256sum "$1" | cut -d' ' -f1; else shasum -a 256 "$1" | cut -d' ' -f1; fi; }
# path-in-piper-voices-v1.0.0  sha256
for spec in \
    "ru/ru_RU/dmitri/medium/ru_RU-dmitri-medium.onnx f073356ebc4bd0f80c5af58df2953a5988bd5bdab1eb38635ce960b071fbefcb" \
    "ru/ru_RU/dmitri/medium/ru_RU-dmitri-medium.onnx.json 667ef3117bc642c2892dff7690d8bdc8ca4228aeaa783b2dc1416df632855e0d" \
    "tr/tr_TR/fahrettin/medium/tr_TR-fahrettin-medium.onnx 39081c47270180e8a0dfac69b07bf329fb6d039fcc1279dbe26c2daf2848b190" \
    "tr/tr_TR/fahrettin/medium/tr_TR-fahrettin-medium.onnx.json 93741b234acc5f123430a0e343f619e01cfda6b1dc0970ee80bce7da22b1a09b"; do
    set -- $spec
    file="$tools/voices/$(basename "$1")"
    if [ ! -f "$file" ] || [ "$(sha "$file")" != "$2" ]; then
        curl -fL --retry 3 "https://huggingface.co/rhasspy/piper-voices/resolve/v1.0.0/$1" -o "$file"
    fi
    [ "$(sha "$file")" = "$2" ] || { echo "checksum mismatch: $file" >&2; exit 1; }
done
printf 'Проверка.\n' | "$tools/venv/bin/piper" -m "$tools/voices/ru_RU-dmitri-medium.onnx" --output_raw 2>/dev/null | head -c 4 >/dev/null
echo "ok: piper at $tools/venv/bin/piper, voices in $tools/voices"
