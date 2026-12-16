#!/usr/bin/env bash
# Builds Essentials, runs the unit tests and the static checks.
#
#   ./scripts/test.sh [--release]
#
# Needs the Space Engineers Dedicated Server and Magnetar, found automatically or set in
# Directory.Build.props.user (see README.md).
set -euo pipefail

export DOTNET_CLI_TELEMETRY_OPTOUT=1 TESTINGPLATFORM_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
cd "$(dirname "$0")/.."

# python3 on Linux and macOS, python where that is the name (Windows)
python_cmd=python3
"$python_cmd" --version >/dev/null 2>&1 || python_cmd=python

configuration=Debug
while [ $# -gt 0 ]; do
    case "$1" in
        --release) configuration=Release ;;
        *)
            echo "unknown option: $1" >&2
            exit 2
            ;;
    esac
    shift
done

step() {
    echo "== $1"
    shift
    "$@"
}

# The shell lint: the installed tool, else the public koalaman/shellcheck-alpine image through
# Docker, else a warning that it was skipped (scripts/shellcheck.sh)
step shellcheck bash scripts/shellcheck.sh
step build dotnet build Essentials.sln -c "$configuration"
# net48 only runs on Windows, so the Linux run is the net10 target
step "unit tests" dotnet test tests/Essentials.Tests/Essentials.Tests.csproj -c "$configuration" --no-build \
    -f net10.0
step "region tests" dotnet test tests/regions/Regions.Tests.csproj -c "$configuration"
step "static checks" "$python_cmd" scripts/static_checks.py

if command -v ruff >/dev/null 2>&1; then
    step ruff ruff check tests scripts setup.py
else
    echo "warning: ruff is not installed; the Python lint was skipped" >&2
fi

echo "All steps passed."
