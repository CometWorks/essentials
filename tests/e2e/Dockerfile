# syntax=docker/dockerfile:1

# The runner of the Docker end-to-end suite: Python, pytest, and a headless
# Chromium (Playwright) with axe-core for the tests of the Essentials page. It
# shares the network of the Quasar container (network_mode in
# tests/docker/compose.yaml) and talks to it over HTTP on 127.0.0.1:8080; the
# browser opens http://127.0.0.1:8080/essentials-test from the same network
# namespace, so Quasar's trusted-network sign-in applies to it too.
# Build context: the repository root.
#
#   PLAYWRIGHT_VERSION  the version of the public Playwright image and of the
#                       playwright package. They must be the same: the image
#                       carries the browsers that this version of the package
#                       drives. 1.64.1 is a release that PyPI lists (uploaded
#                       2026-10-22) and whose "-noble" image tag Microsoft's
#                       registry lists; pin another with PLAYWRIGHT_VERSION.
#   AXE_CORE_VERSION    the axe-core release from npm whose axe.min.js is
#                       injected into the page (it supports the wcag22aa tag).

ARG PLAYWRIGHT_VERSION=1.64.1
ARG AXE_CORE_VERSION=4.10.2

# axe-core from npm. Only its axe.min.js reaches the runner image; Node itself
# does not.
FROM node:22-bookworm-slim AS axe
ARG AXE_CORE_VERSION
WORKDIR /axe
RUN npm install --no-audit --no-fund --ignore-scripts "axe-core@${AXE_CORE_VERSION}" \
    && test -f node_modules/axe-core/axe.min.js

FROM mcr.microsoft.com/playwright/python:v${PLAYWRIGHT_VERSION}-noble
ARG PLAYWRIGHT_VERSION

ENV PYTHONDONTWRITEBYTECODE=1 \
    PYTHONUNBUFFERED=1 \
    PIP_DISABLE_PIP_VERSION_CHECK=1 \
    PIP_NO_CACHE_DIR=1 \
    HOME=/tmp \
    E2E_AXE_PATH=/opt/axe/axe.min.js

# The system Python of this image is externally managed (PEP 668); the image is
# a throwaway container, so the packages go into it directly. The playwright
# package is the version of the image, which carries its browsers.
RUN pip install --break-system-packages "pytest==8.3.5" "playwright==${PLAYWRIGHT_VERSION}"

COPY --from=axe /axe/node_modules/axe-core/axe.min.js /opt/axe/axe.min.js

WORKDIR /app
COPY tests/__init__.py tests/expect.py ./tests/
COPY tests/e2e ./tests/e2e
COPY Docs/Commands.md ./Docs/Commands.md

# The repository's pyproject.toml ignores tests/e2e by default; this image is
# not the repository, so no configuration file is copied. The markers e2e and
# ui are registered by tests/e2e/conftest.py.
CMD ["python", "-m", "pytest", "tests/e2e", "-p", "no:cacheprovider", "-ra"]
