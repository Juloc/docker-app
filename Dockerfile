# The image of the app: one container (OPS-01). Built from the root of the repository (the Compose file does that):
#   docker build .
# APP_DIR is the folder of the app, BASE_DIR the folder that holds the copy of the base (src/, VERSION; ui/ while a module still embeds it).
ARG APP_DIR=src/DockerApp
ARG BASE_DIR=base

# The Docker CLI and the Compose plugin, from the official images, as static binaries (decision 66: the app runs `docker compose` itself). Versions looked up live on 2026-12-04 (C-17): Docker CLI 29.10.1, Compose 5.8.1;
# on 2026-12-07 the registry could not be asked from the build chat (the proxy refused), so the pins stand. The Debian packages are NOT used: trixie's Compose is 2.26.1, which has no `config --no-env-resolution`, which the check of
# a Compose file needs (docs/LESSONS.md 1).
FROM docker:29.10.1-cli AS dockercli
FROM docker/compose-bin:v5.8.1 AS compose

# The SDK always runs on the platform of the builder, also when the image is built for arm64: the output is plain .NET.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG APP_DIR
ARG BASE_DIR
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY ${BASE_DIR}/VERSION ${BASE_DIR}/VERSION
COPY ${BASE_DIR}/src ${BASE_DIR}/src
COPY ${APP_DIR} ${APP_DIR}
# The commit comes from the caller (CI); it only shows in "About". The version stands in Directory.Build.props.
ARG COMMIT=
RUN dotnet publish ${APP_DIR}/DockerApp.csproj -c Release -o /app -p:SourceRevisionId=${COMMIT}

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS app
WORKDIR /app
COPY --from=build /app .
# the sources of the store catalog (decision 171): the app builds and publishes the catalog itself
COPY catalog/sources.json /app/catalog/sources.json
COPY --from=dockercli /usr/local/bin/docker /usr/local/bin/docker
COPY --from=compose /docker-compose /usr/libexec/docker/cli-plugins/docker-compose
# the build stops if the plugin is not Compose 2.30 or newer or lacks the flag the check of a Compose file needs
RUN docker compose version | grep -qE 'version v?(2\.(3[0-9]|[4-9][0-9])|[3-9])\.' && docker compose config --help | grep -q -- '--no-env-resolution'
# BASE_DATA: the folder for the server's own key file; the volume data in the Compose file, so it survives an update (AUTH-04)
ENV ASPNETCORE_HTTP_PORTS=8080 BASE_DATA=/data
# Little memory (0.4, measured on caddy: an idle app around 50-65 MB of its own memory): the workstation collector without a background thread,
# conserve memory, a hard heap ceiling of 192 MB (an app that needs more raises it here, with the reason in its DECISIONS.md), a small first generation,
# no dynamic profile-guided optimisation (it keeps extra code and counters for a CPU gain an admin app does not need).
ENV DOTNET_gcServer=0 DOTNET_gcConcurrent=0 DOTNET_GCConserveMemory=7 DOTNET_GCHeapHardLimit=0xC000000 DOTNET_GCgen0size=0x400000 DOTNET_TieredPGO=0
# What the Compose file does not say lives here (OPS-02): the user, the rights, the health check, the start command.
# root: decision 140
# The app runs as root (owner, 2026-12-13, decision 140): it must read the stack files of the machine that only root may read. Root keeps one right only:
# DAC_OVERRIDE (read and write any file, so a root-only .env can be taken over, and the files an older version wrote as uid 10020);
# setpriv (util-linux, already in the runtime image) empties the bounding set to that one and sets no-new-privileges before the server starts.
# /data/stacks: the files of every stack's version (compose.yml and .env, 0600), written before each `docker compose` call
RUN mkdir -p /data/stacks
EXPOSE 8080
# healthy means the server answers /api/health with 200, which needs the database too (OPS-04). The runtime image has no curl or wget, so bash asks over
# its /dev/tcp: a few milliseconds of CPU, where starting a whole runtime every 30 seconds costs far more when idle.
HEALTHCHECK --interval=30s --timeout=10s --start-period=40s --retries=3 CMD ["bash", "-c", "exec 3<>/dev/tcp/127.0.0.1/8080 && printf 'GET /api/health HTTP/1.0\\r\\nHost: localhost\\r\\n\\r\\n' >&3 && read -r -t 5 _ status _ <&3 && [ \"$status\" = 200 ]"]
ENTRYPOINT ["setpriv", "--bounding-set=-all,+dac_override", "--inh-caps=-all", "--no-new-privs", "--", "dotnet", "DockerApp.dll"]

# The app on an invented machine (demo/README.md, decision 235): built only when asked for (`--target demo`). Python is for the fake Docker.
FROM app AS demo
RUN apt-get update && apt-get install -y --no-install-recommends python3 && rm -rf /var/lib/apt/lists/*
COPY dev/fake_docker.py dev/machine.sh demo/entry.sh scripts/walkthrough-seed.sql tests/DockerApp.Tests/fake-compose.sh /demo/
ENTRYPOINT ["bash", "/demo/entry.sh"]

# the default target stays the app
FROM app
