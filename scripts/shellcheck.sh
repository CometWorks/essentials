#!/usr/bin/env bash
# Runs shellcheck on every shell script of the repository: each *.sh file and the extensionless
# scripts listed below.
#
#   bash scripts/shellcheck.sh
#
# Uses shellcheck from PATH when it is installed. Otherwise it runs the public image
# koalaman/shellcheck-alpine through Docker (the repository is mounted read-write at /mnt, and the
# image only reads it). When neither is available it prints a warning that the check was skipped
# and exits with 0, so the skip is visible and does not block a developer without Docker.
set -euo pipefail

cd "$(dirname "$0")/.." || exit 1

# Scripts without the .sh extension.
extensionless=(tests/docker/scripts/e2e-prepare)

files=()
while IFS= read -r file; do
    files+=("$file")
done < <(find . \( -name .git -o -name node_modules -o -name bin -o -name obj -o -name artifacts \) -prune \
    -o -type f -name '*.sh' -print | sort)
files+=("${extensionless[@]}")

if command -v shellcheck >/dev/null 2>&1; then
    shellcheck "${files[@]}"
elif command -v docker >/dev/null 2>&1 && docker version >/dev/null 2>&1; then
    docker run --rm -v "$PWD:/mnt" -w /mnt koalaman/shellcheck-alpine:v0.11.0 shellcheck "${files[@]}"
else
    echo "warning: shellcheck is not installed and Docker is not available; the shell lint was SKIPPED" >&2
    exit 0
fi
echo "shellcheck: ${#files[@]} files, no findings"
