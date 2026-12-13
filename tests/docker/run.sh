#!/usr/bin/env bash
# Runs the Docker end-to-end suite of Essentials: a headless Dedicated Server
# under Quasar and Magnetar, driven through Quasar's HTTP API, the server
# console and a headless browser on the Essentials page.
#
#   ./tests/docker/run.sh [--update] [--filter EXPRESSION] [--keep-data] [--no-pull] [--no-ui]
#
#   --update          install or update the Dedicated Server in its volume first
#   --filter EXPR     a pytest -k expression, for example 'economy or permissions'
#   --keep-data       keep the data volume of the previous run (a fresh world is
#                     the default)
#   --no-pull         do not fetch the newest Quasar and Magnetar images and the
#                     Quasar source: build from what is installed (offline use)
#   --no-ui           skip the browser tests of the Essentials page (pytest -m "not ui")
#
# By default every run tests the newest published Quasar and Magnetar. Pin one
# with QUASAR_VERSION, MAGNETAR_VERSION or QUASAR_REF in the environment.
# E2E_WORLD names the world template ("Empty World" by default).
#
# Needs only Docker (Engine or Desktop) with Linux containers and the compose
# plugin. Logs and results go to artifacts/e2e. Nothing here starts a game
# client, opens a window on your desktop or sends input to it. See
# tests/docker/README.md.
set -euo pipefail

data_volume=essentials-e2e-data
stop_seconds=180
update=0
keep_data=0
pull=1
ui=1
filter=

while [ $# -gt 0 ]; do
    case "$1" in
        --update) update=1 ;;
        --keep-data) keep_data=1 ;;
        --no-pull) pull=0 ;;
        --no-ui) ui=0 ;;
        --filter)
            if [ $# -lt 2 ]; then
                echo "--filter needs a pytest -k expression" >&2
                exit 2
            fi
            filter="$2"
            shift
            ;;
        -h | --help)
            sed -n '2,23p' "$0"
            exit 0
            ;;
        *)
            echo "unknown option: $1" >&2
            exit 2
            ;;
    esac
    shift
done

here="$(cd "$(dirname "$0")" && pwd)"
repository_root="$(cd "$here/../.." && pwd)"
artifacts="$repository_root/artifacts/e2e"
compose_file="$here/compose.yaml"

if ! command -v docker >/dev/null 2>&1; then
    echo "Docker is not installed. Get Docker Engine or Docker Desktop from https://docs.docker.com/get-docker/" >&2
    exit 1
fi
if ! docker version >/dev/null 2>&1; then
    echo "The Docker daemon does not answer. Start Docker (and check that your user may use it)." >&2
    exit 1
fi
if [ "$(docker version --format '{{.Server.Os}}')" != linux ]; then
    echo "Docker runs a different container type. Switch Docker Desktop to Linux containers." >&2
    exit 1
fi
if ! docker compose version >/dev/null 2>&1; then
    echo "Docker Compose v2 is missing. See https://docs.docker.com/compose/install/" >&2
    exit 1
fi

compose() {
    docker compose -f "$compose_file" "$@"
}

mkdir -p "$artifacts"

# The runner writes the junit file and the logs as the invoking user.
E2E_UID="$(id -u)"
E2E_GID="$(id -g)"
export E2E_UID E2E_GID
export E2E_FILTER="$filter"
export E2E_DS_UPDATE="$update"
if [ "$ui" -eq 0 ]; then
    export E2E_MARKERS="not ui"
fi

if [ "$pull" -eq 1 ]; then
    # A new stamp makes Docker clone the Quasar source again instead of
    # reusing the layer of an earlier build.
    E2E_SOURCE_STAMP="$(date +%s)"
    export E2E_SOURCE_STAMP
    echo "== build the images (newest Quasar ${QUASAR_VERSION:-latest} and Magnetar ${MAGNETAR_VERSION:-latest}, pulled)"
    compose build --pull
else
    echo "== build the images from what is installed (--no-pull)"
    compose build
fi

if [ "$keep_data" -eq 0 ]; then
    echo "== remove the data volume $data_volume for a fresh world"
    compose down -t "$stop_seconds" || true
    docker volume rm "$data_volume" >/dev/null 2>&1 || true
fi

echo "== prepare the volumes (the first run downloads SteamCMD and the Dedicated Server)"
compose run --rm --no-deps prepare 2>&1 | tee "$artifacts/prepare.log"

echo "== run the suite"
status=0
compose up --no-deps --abort-on-container-exit --exit-code-from tests quasar tests || status=$?

echo "== collect the container logs"
compose logs --no-color quasar >"$artifacts/quasar-container.log" 2>&1 || true
compose logs --no-color tests >"$artifacts/tests-container.log" 2>&1 || true

echo "== stop and remove the containers (the volumes stay)"
compose down -t "$stop_seconds" || true

if [ "$status" -ne 0 ]; then
    echo "The suite failed (exit code $status). Logs and results are in $artifacts."
else
    echo "The suite passed. Logs and results are in $artifacts."
fi
exit "$status"
