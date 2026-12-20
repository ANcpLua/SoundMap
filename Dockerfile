# Linux hosting keeps the same pinned engine, SDK and UI dependencies as the Mac release.
FROM oven/bun:1.4.0 AS web
WORKDIR /src/src/SoundMap.Web
COPY src/SoundMap.Web/package.json src/SoundMap.Web/bun.lock ./
RUN bun install --frozen-lockfile
COPY src/SoundMap.Web/ ./
RUN bun run build

FROM ubuntu:24.04 AS build
ARG TARGETARCH
ENV DEBIAN_FRONTEND=noninteractive DOTNET_ROOT=/opt/dotnet PATH=/opt/dotnet:$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1
RUN apt-get update && apt-get install -y --no-install-recommends ca-certificates curl build-essential cmake pkg-config libsonic-dev libicu74 libssl3t64 zlib1g && rm -rf /var/lib/apt/lists/*
RUN set -eu; case "$TARGETARCH" in \
    amd64) arch=x64; hash=608518577aab9db33db92ebd74f0fc9bfbcc7b3d473619f4731aca2edba80af6c571a38d5be6994862fc4679f6f3d13db767712fcb6f70a7683974a18824a0cc ;; \
    arm64) arch=arm64; hash=59e3c8c1937f12219f437a05ffae6febad7e88155eac83c2bc97bdb590a70929dfdd0b585898e023cd3883ff44865bfb8cde9e9d265d3e4f1ba49db7720c95e7 ;; \
    *) exit 1 ;; esac; \
    curl -fL --retry 3 "https://builds.dotnet.microsoft.com/dotnet/Sdk/11.0.100-rc.1.26425.128/dotnet-sdk-11.0.100-rc.1.26425.128-linux-$arch.tar.gz" -o /tmp/sdk.tar.gz; \
    echo "$hash  /tmp/sdk.tar.gz" | sha512sum -c -; mkdir -p /opt/dotnet; tar -xzf /tmp/sdk.tar.gz -C /opt/dotnet; rm /tmp/sdk.tar.gz
RUN curl -fL --retry 3 https://github.com/espeak-ng/espeak-ng/archive/refs/tags/1.52.0.tar.gz -o /tmp/espeak.tar.gz \
    && echo 'bb4338102ff3b49a81423da8a1a158b420124b055b60fa76cfb4b18677130a23  /tmp/espeak.tar.gz' | sha256sum -c - \
    && mkdir /tmp/espeak && tar -xzf /tmp/espeak.tar.gz -C /tmp/espeak --strip-components=1 \
    && cmake -S /tmp/espeak -B /tmp/espeak-build -DCMAKE_BUILD_TYPE=Release -DCMAKE_INSTALL_PREFIX=/opt/espeak -DUSE_LIBPCAUDIO=OFF -DUSE_LIBSONIC=OFF -DUSE_MBROLA=OFF -DUSE_ASYNC=OFF \
    && cmake --build /tmp/espeak-build --parallel 4 && cmake --install /tmp/espeak-build
WORKDIR /src
COPY global.json Directory.Build.props ./
COPY src/SoundMap.Core/ src/SoundMap.Core/
COPY src/SoundMap.Engine/ src/SoundMap.Engine/
COPY src/SoundMap.App/ src/SoundMap.App/
COPY data/ data/
COPY --from=web /src/src/SoundMap.App/wwwroot/ src/SoundMap.App/wwwroot/
RUN set -eu; case "$TARGETARCH" in amd64) rid=linux-x64 ;; arm64) rid=linux-arm64 ;; esac; \
    dotnet publish src/SoundMap.App -c Release -r "$rid" --self-contained true -p:RestoreLockedMode=true -o /app

FROM ubuntu:24.04 AS piper
ARG TARGETARCH
RUN apt-get update && apt-get install -y --no-install-recommends ca-certificates curl && rm -rf /var/lib/apt/lists/*
# Piper 2023.11.14-2 (MIT) native release: binary, onnxruntime, phonemizer and its espeak-ng-data. Same arguments as the local piper-tts CLI.
RUN set -eu; case "$TARGETARCH" in \
    amd64) arch=x86_64; hash=a50cb45f355b7af1f6d758c1b360717877ba0a398cc8cbe6d2a7a3a26e225992 ;; \
    arm64) arch=aarch64; hash=fea0fd2d87c54dbc7078d0f878289f404bd4d6eea6e7444a77835d1537ab88eb ;; \
    *) exit 1 ;; esac; \
    curl -fL --retry 3 "https://github.com/rhasspy/piper/releases/download/2023.11.14-2/piper_linux_$arch.tar.gz" -o /tmp/piper.tar.gz; \
    echo "$hash  /tmp/piper.tar.gz" | sha256sum -c -; tar -xzf /tmp/piper.tar.gz -C /opt; rm /tmp/piper.tar.gz; test -x /opt/piper/piper
# Voices (piper-voices v1.0.0, CC0 datasets): pins must match scripts/piper-setup.sh and PiperEngine.Voices.
RUN set -eu; mkdir -p /opt/piper/voices; cd /opt/piper/voices; \
    for spec in \
      "ru/ru_RU/dmitri/medium/ru_RU-dmitri-medium.onnx f073356ebc4bd0f80c5af58df2953a5988bd5bdab1eb38635ce960b071fbefcb" \
      "ru/ru_RU/dmitri/medium/ru_RU-dmitri-medium.onnx.json 667ef3117bc642c2892dff7690d8bdc8ca4228aeaa783b2dc1416df632855e0d" \
      "tr/tr_TR/fahrettin/medium/tr_TR-fahrettin-medium.onnx 39081c47270180e8a0dfac69b07bf329fb6d039fcc1279dbe26c2daf2848b190" \
      "tr/tr_TR/fahrettin/medium/tr_TR-fahrettin-medium.onnx.json 93741b234acc5f123430a0e343f619e01cfda6b1dc0970ee80bce7da22b1a09b"; do \
      set -- $spec; curl -fL --retry 3 "https://huggingface.co/rhasspy/piper-voices/resolve/v1.0.0/$1" -o "$(basename "$1")"; echo "$2  $(basename "$1")" | sha256sum -c -; done

FROM ubuntu:24.04
RUN apt-get update && apt-get install -y --no-install-recommends ca-certificates libicu74 libssl3t64 zlib1g libstdc++6 libgcc-s1 util-linux \
    && rm -rf /var/lib/apt/lists/* && useradd --system --uid 10001 soundmap
COPY --from=build /app /app
COPY --from=build /opt/espeak /opt/espeak
COPY --from=piper /opt/piper /opt/piper
COPY LICENSE THIRD-PARTY-NOTICES.md /app/
COPY --chmod=755 scripts/container-start.sh /app/container-start.sh
COPY --from=build /tmp/espeak/COPYING /app/licenses/eSpeak-NG-GPL.txt
COPY --from=build /tmp/espeak.tar.gz /app/licenses/espeak-ng-1.52.0-source.tar.gz
COPY --from=web /src/src/SoundMap.Web/node_modules/react/LICENSE /app/licenses/React-MIT.txt
COPY --from=web /src/src/SoundMap.Web/node_modules/react-dom/LICENSE /app/licenses/ReactDOM-MIT.txt
ENV SOUNDMAP_HOSTED=1 SOUNDMAP_ESPEAK=/opt/espeak/bin/espeak-ng SOUNDMAP_PIPER=/opt/piper/piper SOUNDMAP_PIPER_VOICES=/opt/piper/voices PORT=8080 LD_LIBRARY_PATH=/opt/espeak/lib:/opt/piper
WORKDIR /app
USER soundmap
EXPOSE 8080
ENTRYPOINT ["./container-start.sh"]
