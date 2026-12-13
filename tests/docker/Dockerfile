# syntax=docker/dockerfile:1

# Image of the Docker end-to-end suite: Quasar (which supervises a real Magnetar
# and the Dedicated Server), the Essentials sources and the E2E helper plugin.
# See tests/docker/README.md. Nothing in this image automates a game client.
#
# The suite always tests the newest published Quasar and Magnetar. What is
# fetched fresh on every build, and what comes from the working copy:
#
#   from the working copy   the Essentials plugin source (ServerPlugin, Shared,
#                           QuasarPlugin, Contracts) and the helper: this is
#                           the code under test
#   fetched fresh           the Quasar and Magnetar images (run.ps1 / run.sh
#                           build with --pull), the Quasar source that the
#                           Essentials Quasar plugin is compiled against, and
#                           the NuGet packages
#
# Build arguments (pin one with the environment variable of the same name when
# you run tests/docker/run.ps1 or run.sh, or with docker compose build):
#
#   QUASAR_VERSION    tag of ghcr.io/cometworks/quasar, default latest. Essentials
#                     needs the version in quasar-plugin.json (">=1.8.15"); the
#                     build stops with a message when the image is older.
#   MAGNETAR_VERSION  tag of ghcr.io/cometworks/magnetar, default latest. That
#                     image is only a source for /opt/magnetar (the install
#                     tree with Libraries/MagnetarInterim/PluginSdk.dll) and
#                     /opt/steamcmd; it is not run. The PluginSdk comes from
#                     that tree, so Magnetar's source is not needed. Magnetar
#                     compiles the Essentials and helper sources itself at
#                     server start.
#   QUASAR_REF        branch or tag of https://github.com/CometWorks/quasar
#                     that is cloned (depth 1) and used as the contract the
#                     Essentials Quasar plugin is compiled against. The default,
#                     auto, takes the tag of the Quasar image's version
#                     (v<version> from /opt/quasar/release.json), so the plugin
#                     is built against the libraries the running Quasar ships
#                     (SimpleDiscordDotNet among them); main when that tag does
#                     not exist. Set main to compile against the newest source.
#   SOURCE_STAMP      changes on every run (the run scripts set it), so Docker
#                     does not reuse an old clone of the Quasar source.
#   QUASAR_FROM       release (default): the Quasar of the image runs, and the
#                     plugin is compiled against the source of QUASAR_REF.
#                     local: a local Quasar checkout is used for both. The
#                     plugin is compiled against it, and the image's Quasar,
#                     Host, Updater and wwwroot are replaced by a build of it,
#                     so the host ships the same libraries (SimpleDiscordDotNet)
#                     as the contract. The Go peer stays the image's. The run
#                     and preview scripts set this with -QuasarSource /
#                     QUASAR_SOURCE; see tests/docker/README.md.
#
# Build context: the repository root (tests/docker/compose.yaml sets it). The
# context holds only what tests/docker/Dockerfile.dockerignore lets in. The
# named context quasar-local holds the local Quasar (quasar/) and its local
# NuGet packages (diagnostics-artifacts/packages/); it is only read when
# QUASAR_FROM is local.
ARG QUASAR_VERSION=latest
ARG MAGNETAR_VERSION=latest
ARG QUASAR_REF=auto
ARG QUASAR_FROM=release

FROM ghcr.io/cometworks/magnetar:${MAGNETAR_VERSION} AS magnetar

FROM ghcr.io/cometworks/quasar:${QUASAR_VERSION} AS quasar-image

# The Quasar source, for Quasar.Plugin.Abstractions: the plugin is compiled
# against the source's contract, not against a DLL of the image.
FROM debian:bookworm-slim AS quasar-src-release
ARG QUASAR_REF
ARG SOURCE_STAMP=0
RUN apt-get update \
    && apt-get install -y --no-install-recommends ca-certificates git \
    && rm -rf /var/lib/apt/lists/*
COPY --from=quasar-image /opt/quasar/release.json /quasar-release.json
RUN set -eu; \
    ref="$QUASAR_REF"; \
    if [ "$ref" = auto ]; then \
        image_version="$(sed -n 's/.*"version": *"\([0-9][0-9.]*\)".*/\1/p' /quasar-release.json | head -n 1)"; \
        if [ -n "$image_version" ] && git ls-remote --exit-code --tags https://github.com/CometWorks/quasar "refs/tags/v$image_version" >/dev/null; then \
            ref="v$image_version"; \
        else \
            echo "WARNING: no Quasar source tag for the image version '${image_version:-unknown}'; compiling against main" >&2; \
            ref=main; \
        fi; \
    fi; \
    echo "Fetching the Quasar source (ref $ref, stamp $SOURCE_STAMP)"; \
    git clone --depth 1 --branch "$ref" https://github.com/CometWorks/quasar /quasar-src; \
    echo "Quasar source commit: $(git -C /quasar-src rev-parse HEAD)"; \
    test -f /quasar-src/Quasar.Plugin.Abstractions/Quasar.Plugin.Abstractions.csproj; \
    rm -rf /quasar-src/.git

FROM scratch AS quasar-src-local
COPY --from=quasar-local /quasar /quasar-src

FROM quasar-src-${QUASAR_FROM} AS quasar-src

# The Quasar that runs. release: the image as published. local: the image with
# Quasar, Host, Updater and wwwroot built from the local source, the way
# Quasar's scripts/package-linux-release.sh builds them. Quasar.Agent is not
# rebuilt: it compiles against the Dedicated Server's assemblies, which only
# exist in the data volume, so its targets are emptied and the image's
# Agent folder stays.
FROM quasar-image AS quasar-host-release

FROM quasar-image AS quasar-host-build
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1
COPY --from=quasar-local / /q
RUN set -eu; \
    cd /q/quasar; \
    test -f Quasar/Quasar.csproj; \
    printf '%s\n' '<Project>' '  <Target Name="BuildQuasarAgent" />' '  <Target Name="StageQuasarAgent" />' '  <Target Name="StageQuasarAgentForPublish" />' '</Project>' > /q/skip-agent.targets; \
    publish='-c Release -r linux-x64 -p:SelfContained=true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:CustomAfterMicrosoftCommonTargets=/q/skip-agent.targets -v minimal'; \
    dotnet publish Quasar/Quasar.csproj $publish -o /q/out; \
    dotnet publish Quasar.Host/Quasar.Host.csproj $publish -o /q/out/Host; \
    dotnet publish Quasar.Updater/Quasar.Updater.csproj $publish -o /q/out/Updater; \
    cp -a Quasar/wwwroot/. /q/out/wwwroot/; \
    find /q/out -type f -name '*.pdb' -delete; \
    version="$(/q/out/Quasar --version)"; \
    printf '{"version":"%s","updaterProtocol":1,"browserTransport":1,"webUi":1}\n' "$version" > /q/out/release.json; \
    echo "Local Quasar build: $version"

FROM quasar-image AS quasar-host-local
RUN rm -rf /opt/quasar/wwwroot
COPY --from=quasar-host-build /q/out/ /opt/quasar/

FROM quasar-host-${QUASAR_FROM} AS quasar-host

# The Quasar image is built on the .NET 10 SDK, so it can build the Essentials
# Quasar plugin itself.
FROM quasar-host AS plugin-build

ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    TESTINGPLATFORM_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1

COPY --from=quasar-src /quasar-src /quasar-src

WORKDIR /src
COPY Directory.Build.props Version.Build.props quasar-plugin.test.json ./
COPY Contracts ./Contracts
COPY QuasarPlugin ./QuasarPlugin

# The Quasar version of the image must satisfy the plugin's manifest
# ("quasarVersion": ">=x.y.z"). The installed version is read from Quasar's
# release.json. The version of the source is only reported: a source ref newer
# than the image is allowed, but then the contract may be ahead of the runtime,
# and the line says so.
RUN set -eu; \
    minimum="$(sed -n 's/.*"quasarVersion": *">=\([0-9][0-9.]*\)".*/\1/p' quasar-plugin.test.json | head -n 1)"; \
    installed="$(sed -n 's/.*"version": *"\([0-9][0-9.]*\).*/\1/p' /opt/quasar/release.json | head -n 1)"; \
    source_version="$(sed -n 's:.*<Version>\([0-9][0-9.]*\)</Version>.*:\1:p' /quasar-src/Directory.Build.props | head -n 1)"; \
    echo "Quasar image version: ${installed:-unknown}; source version: ${source_version:-unknown}; Essentials needs >= ${minimum:-unknown}"; \
    if [ -z "$minimum" ]; then \
        echo "ERROR: quasar-plugin.test.json has no quasarVersion of the form >=x.y.z" >&2; exit 1; \
    fi; \
    if [ -z "$installed" ]; then \
        echo "WARNING: the Quasar version could not be read from /opt/quasar/release.json; the version check was skipped" >&2; \
    elif [ "$(printf '%s\n%s\n' "$minimum" "$installed" | sort -V | head -n 1)" != "$minimum" ]; then \
        echo "ERROR: the Quasar image is $installed but Essentials needs Quasar >= $minimum (quasar-plugin.json). Use a newer QUASAR_VERSION." >&2; \
        exit 1; \
    fi; \
    case "${installed:-}" in \
        "") ;; \
        "$source_version"|"$source_version".*) ;; \
        *) echo "WARNING: the Quasar source ($source_version) and the Quasar image ($installed) differ; the plugin is compiled against the source's contract" >&2 ;; \
    esac

# The test identity (tests/test-identity/README.md): plugin id
# essentials.quasar.test, companion EssentialsTest, browser assembly
# Essentials.Quasar.Browser.Test.dll. Its manifest and its assemblies must come
# from the same build, so quasar-plugin.test.json is installed as
# quasar-plugin.json. Quasar finds the entry assembly under a "bin" folder of
# the package and serves the static assets of "staticAssets". The abstractions
# assembly is the host's: the copy the project reference puts next to the
# plugin is removed, as the Private=false reference of a hub build would.
RUN set -eu; \
    dotnet build QuasarPlugin/Essentials.Quasar/Essentials.Quasar.csproj \
        -c Release \
        -p:EssentialsTestIdentity=true \
        -p:QuasarPluginAbstractionsProject=/quasar-src/Quasar.Plugin.Abstractions/Quasar.Plugin.Abstractions.csproj \
        -p:QuasarUiAbstractionsProject=/quasar-src/Quasar.Ui.Abstractions/Quasar.Ui.Abstractions.csproj; \
    test -f QuasarPlugin/Essentials.Quasar/bin/Release/net10.0/EssentialsQuasarTest.dll; \
    test -f QuasarPlugin/Essentials.Quasar/bin/Release/net10.0/Essentials.Quasar.Browser.Test.dll; \
    find QuasarPlugin/Essentials.Quasar/bin -name 'Quasar.Plugin.Abstractions.*' -delete; \
    plugin=/out/plugin; \
    mkdir -p "$plugin/QuasarPlugin/Essentials.Quasar" "$plugin/QuasarPlugin/Essentials.Quasar.Browser"; \
    cp quasar-plugin.test.json "$plugin/quasar-plugin.json"; \
    cp -a QuasarPlugin/Essentials.Quasar/bin "$plugin/QuasarPlugin/Essentials.Quasar/bin"; \
    cp -a QuasarPlugin/Essentials.Quasar.Browser/wwwroot "$plugin/QuasarPlugin/Essentials.Quasar.Browser/wwwroot"

FROM quasar-host

LABEL org.opencontainers.image.title="Essentials end-to-end suite: Quasar" \
      org.opencontainers.image.description="Quasar with Magnetar, Essentials (test identity) and the E2E helper"

# The Magnetar install tree and SteamCMD, taken from the Magnetar image. Quasar
# is pointed at /opt/magnetar (QUASAR_MAGNETAR_INSTALL_DIR) so it does not
# download one. SteamCMD is copied into its volume by e2e-prepare, which keeps
# its self-update there.
COPY --from=magnetar /opt/magnetar /opt/magnetar
COPY --from=magnetar /opt/steamcmd /opt/steamcmd-seed

# What e2e-prepare puts into the data volume: the built Quasar plugin package,
# the Essentials sources as a Magnetar dev folder, the helper plugin and the
# seed templates. build-root holds the repository's MSBuild props, so that
# e2e-prepare can compile ServerPlugin with the same properties as a developer.
COPY --from=plugin-build /out/plugin /opt/e2e/quasar-plugin
COPY Directory.Build.props Version.Build.props /opt/e2e/build-root/
COPY ServerPlugin /opt/e2e/src/ServerPlugin
COPY Shared /opt/e2e/src/Shared
COPY tests/test-identity/EssentialsTest.xml /opt/e2e/src/EssentialsTest.xml
COPY tests/docker/helper /opt/e2e/helper
COPY tests/docker/seed /opt/e2e/seed
COPY --chmod=755 tests/docker/scripts/e2e-prepare /usr/local/bin/e2e-prepare

# Quasar's own configuration (see Quasar's Docs/Configuration.md). The image
# already sets QUASAR_INSTALL_DIR=/data, QUASAR_MODE=service and
# QUASAR_UPDATES_ENABLED=false. Telemetry consent is never given: Quasar
# starts Magnetar with "-consent deny" while no decision is stored.
ENV QUASAR_ADMIN_STEAM_ID=76561198000000000 \
    QUASAR_PUBLIC_BASE_URL=http://127.0.0.1:8080 \
    QUASAR_STEAMCMD_INSTALL_DIR=/steamcmd/SteamCMD \
    QUASAR_STEAMCMD_HOME_DIR=/steamcmd/Home \
    QUASAR_DS_INSTALL_DIR=/ds \
    QUASAR_DS_LAUNCH_UPDATE_MODE=Skip \
    QUASAR_MAGNETAR_INSTALL_DIR=/opt/magnetar \
    QUASAR_MAGNETAR_RELEASE_API_URL=http://127.0.0.1:9/magnetar-release-is-pinned \
    QUASAR_LOG_MIN_LEVEL=Info \
    E2E_HELPER_DIR=/data/dev/e2e-helper \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    TESTINGPLATFORM_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1
