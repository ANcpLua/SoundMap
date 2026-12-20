# SoundMap

Hear how words are pronounced, get reading guides in English or German, and explore alphabets and IPA sounds. Save results locally or export them as JSON and Markdown.

[Open SoundMap](https://soundmap-production-6ce5.up.railway.app)

## Local launch

```sh
./scripts/bootstrap.sh
./scripts/dev.sh
```

Open **http://127.0.0.1:5274**. The origin is fixed in development and the local package. If the port is occupied, startup exits with an explanation instead of choosing another port. Saved data is scoped to the browser and origin; export JSON before changing origin.

`bootstrap.sh` installs the pinned .NET 11 SDK locally, restores locked dependencies, installs Chromium/WebKit for testing, and checks eSpeak NG 1.52.0. If the pinned eSpeak is missing, `install-espeak.sh` builds its checksum-verified source locally using CMake and Xcode command-line tools. Network access is needed during setup only; fonts and pack assets live in the repository.

## Verify and package

```sh
./scripts/verify.sh  # stop any running SoundMap first
./scripts/package.sh
./artifacts/SoundMap-0.1.2-osx-arm64/Launch.command
```

The macOS package contains a self-contained .NET runtime and built React UI; no production Node/Bun server is required. **External eSpeak NG 1.52.0 remains required** for analysis/audio (`/opt/homebrew/bin/espeak-ng`, or `SOUNDMAP_ESPEAK`). Without eSpeak, explorers, direct IPA rendering and saved data remain usable.

## Behavior and limits

- Explicit source profiles: Russian, US English, German, fully vowel-marked Arabic, Mandarin, Turkish, and Serbian (Latin script). Arabic requires user qualification and retains a completeness warning. Serbian accepts Latin script only; Cyrillic input is rejected with a clear message, and pitch accent is not rendered by the engine. Mixed scripts and out-of-corpus characters produce warnings.
- Playback voices: Russian and Turkish use Piper neural voices (offline, CPU, pinned `ru_RU-dmitri-medium` and `tr_TR-fahrettin-medium`); the other profiles use the eSpeak NG formant voice. eSpeak NG always produces the phonetic analysis and reading guide, so the IPA shown is not derived from the Piper voice. The interface names the voice under the playback controls, and `/api/audio` reports it in the `X-SoundMap-Voice` header. Local setup: `scripts/piper-setup.sh`; without it, playback falls back to eSpeak NG.
- Latin letters under the Russian profile are treated as romanized input and converted to Cyrillic candidates, whatever the input mode. If the engine still switches language inside a word (for example mixed Cyrillic and Latin), the switch markers are shown as a warning rather than as sounds, and audio is disabled because it would not sound like the selected language.
- Ordinary text accepts 1–200 Unicode scalar values, at most 4 KiB, with input preserved. Reserved eSpeak control syntax is rejected. IPA uses a separate path; unknown symbols remain visible.
- The reading guide groups sounds around each vowel, joins the groups with hyphens and writes the stressed group in capitals (for example `хорошо` → `khuh-ruh-SHOH` for English readers, `cha-ra-SCHO` for German readers); a soft consonant before a vowel reads as `y`/`j`. Groups are reading aids, not proven syllables; the sound list underneath keeps every mark.
- Reading cues are approximate. Both readers include articulation-only treatments where a familiar cue would be misleading. IPA, stress, length, ties, palatalization, nasalization and other modifiers remain inspectable.
- eSpeak estimates can be wrong. Independent references found omitted final palatalization in `конь` and ambiguous raw `y` notation for `сыр` in this pinned release.
- JSON import accepts `{schemaVersion:1,items:[...]}`, maximum 2 MiB, validates before merging, skips duplicate IDs with a report, and rejects over-capacity merges atomically. Storage failure retains results in memory with export options. Clipboard failure offers manual copy.
- Engine processes use argument arrays, UTF-8 stdin with a terminating newline, concurrent bounded stream drains, two slots, five-second process timeout and twelve-second total timeout. Canceled processes and descendants are terminated. Streaming WAV headers are validated then normalized to actual payload lengths for browser transport.

## Source layout

`src/SoundMap.Core` owns Unicode validation, lossless IPA structure, pack validation, cues and romanization. `src/SoundMap.Engine` owns eSpeak and Piper process execution and WAV validation. `src/SoundMap.App` serves static assets and JSON/audio routes. `src/SoundMap.Web` contains the React interface and IndexedDB snapshots. `data` contains versioned hashed packs. `scripts/build-packs.py` reproduces authored pack data; independent inventory and linguistic fixtures live under `tests`.

Pack schemas are version 1. Hashes cover the entries array serialized as compact Unicode JSON with preserved property order. Unsupported major schemas, hash mismatches, missing reader treatments and unresolved links fail validation. `SOUNDMAP_DATA` can select a trusted local alternative pack directory for testing; snapshots retain their original pack versions. `data/examples.json` and `data/exceptions.json` are empty optional content, and the production pipeline does not load them.

No telemetry, microphone, external text lookup, remote assets or paid inference dependency. Local mode works offline; the hosted app processes pronunciation on Railway and collects only explicitly submitted feedback. Licensing and provenance are in `THIRD-PARTY-NOTICES.md`.

## Railway hosting

The Dockerfile builds the pinned eSpeak NG 1.52.0 engine, Piper neural voices, and .NET application on Linux. `.railway/railway.ts` defines the Railway infrastructure as code; its SDK is pinned in `.railway/package-lock.json` (`npm ci --prefix .railway`), and secrets stay `preserve()` references.

Deploy to Railway:

```sh
railway up --project <project-id> --environment <env-id> --service <service-id> --detach
```

Then run `node tests/hosting.mjs https://soundmap-production-6ce5.up.railway.app` once the deployment reaches `SUCCESS`.

Railway supplies `PORT`, the public HTTPS domain and the `/feedback` persistent volume. The service validates its public origin, limits hosted API concurrency to eight and engine processes to two. `RAILWAY_PUBLIC_DOMAIN` sets the origin; `SOUNDMAP_PUBLIC_ORIGIN` can explicitly override it. Health probes use `/health`.

Local launch remains **http://127.0.0.1:5274**, with feedback disabled by default. Saved pronunciation snapshots are browser-local at each origin; JSON export/import moves them between local and hosted use.

## Feedback inbox

When `SOUNDMAP_FEEDBACK_KEY` and `SOUNDMAP_FEEDBACK_PATH` are configured on the hosted service, `/feedback` provides an authenticated inbox supporting JSON export, marking messages reviewed, and clearing reviewed messages. Messages expire after 30 days, with cleanup on access and hourly. No names, emails, IP addresses or recordings are collected by the app.

Storage uses atomic individual records, a 1000-message cap and a global limit of 20 submissions per minute. One replica owns the volume; scaling beyond one requires replacing the store with a transactional shared service. `RAILWAY_RUN_UID=0` initializes the inbox directory and drops to UID/GID 10001 before starting the app.
