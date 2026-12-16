#!/usr/bin/env bash
# Starts Quasar with Essentials from this working copy in Docker, so the
# Essentials page can be opened in your own browser. Uses the images and
# volumes of the end-to-end suite with compose.preview.yaml, which publishes
# Quasar's UI on http://127.0.0.1:PORT. The test runner is not started.
#
#   ./tests/docker/preview.sh [--port PORT] [--fresh] [--pull] [--stop]
#
#   --port PORT   host port of Quasar's UI, default 8090
#   --fresh       remove the data volume first (fresh world, default config)
#   --pull        fetch the newest Quasar and Magnetar and clone the Quasar
#                 source again before the build
#   --stop        stop and remove the containers (the volumes stay)
#
# Run it again after a change to the page to rebuild and restart.
set -euo pipefail

data_volume=essentials-e2e-data
stop_seconds=180
health_timeout=900
port=8090
fresh=0
pull=0
stop=0

while [ $# -gt 0 ]; do
    case "$1" in
        --fresh) fresh=1 ;;
        --pull) pull=1 ;;
        --stop) stop=1 ;;
        --port)
            if [ $# -lt 2 ]; then
                echo "--port needs a port number" >&2
                exit 2
            fi
            port="$2"
            shift
            ;;
        -h | --help)
            sed -n '2,15p' "$0"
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

if ! command -v docker >/dev/null 2>&1; then
    echo "Docker is not installed. Get Docker Engine or Docker Desktop from https://docs.docker.com/get-docker/" >&2
    exit 1
fi
if ! docker version >/dev/null 2>&1; then
    echo "The Docker daemon does not answer. Start Docker (and check that your user may use it)." >&2
    exit 1
fi

compose() {
    docker compose -f "$here/compose.yaml" -f "$here/compose.preview.yaml" "$@"
}

export E2E_PREVIEW_PORT="$port"

if [ "$stop" -eq 1 ]; then
    echo "== stop and remove the containers (the volumes stay)"
    compose down -t "$stop_seconds"
    exit 0
fi

mkdir -p "$artifacts"
export E2E_DS_UPDATE=0

if [ "$pull" -eq 1 ]; then
    E2E_SOURCE_STAMP="$(date +%s)"
    export E2E_SOURCE_STAMP
    echo "== build the Quasar image from the working copy (newest Quasar and Magnetar, pulled)"
    compose build --pull prepare
else
    echo "== build the Quasar image from the working copy"
    compose build prepare
fi

echo "== stop a running preview or suite"
compose down -t "$stop_seconds" || true

if [ "$fresh" -eq 1 ]; then
    echo "== remove the data volume $data_volume for a fresh world"
    docker volume rm "$data_volume" >/dev/null 2>&1 || true
fi

echo "== prepare the volumes (the first run downloads SteamCMD and the Dedicated Server)"
compose run --rm --no-deps prepare 2>&1 | tee "$artifacts/prepare.log"

echo "== start Quasar"
compose up -d --no-deps quasar

base="http://127.0.0.1:$port"
echo "== wait for $base/api/health"
deadline=$(($(date +%s) + health_timeout))
until curl --fail --silent --max-time 5 "$base/api/health" >/dev/null; do
    if [ "$(date +%s)" -ge "$deadline" ]; then
        echo "Quasar did not answer on $base within $health_timeout seconds. See: docker compose -f tests/docker/compose.yaml logs quasar" >&2
        exit 1
    fi
    sleep 5
done

echo
echo "Quasar is up. Open the Essentials page: $base/essentials-test"
echo "The Dedicated Server may need a few more minutes before the page shows the server state."
echo "Rebuild after a change: ./tests/docker/preview.sh   Stop: ./tests/docker/preview.sh --stop"
